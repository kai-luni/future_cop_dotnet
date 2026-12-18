namespace FutureCop.Assets;

/// <summary>
/// One gDrawImageResource (func_80089D44) request as the boot path issues it: resource name and the
/// mode and coordinates of gOpenVideoLayer(arg1) / gPlayVideoFile(arg0, arg2, arg3). The trailing
/// width/height arguments are the ones the caller passes at gGameMain.c:237/240; gDrawImageResource
/// never reads them (gDrawImageResource.c:19-22), they are carried for the test's framing assertion.
/// </summary>
public readonly record struct MovieDrawRequest(string Name, int Mode, int X, int Y, int WidthArg, int HeightArg);

/// <summary>
/// Receiver of the boot image/movie draws: <see cref="Begin"/> when gDrawImageResource starts the
/// resource, <see cref="Present"/> for every decoded frame (after the frame deadline, gMovieStreamDemux.c:185-188)
/// and <see cref="End"/> when gPlayVideoFile returns and the layer closes.
/// </summary>
public interface IMovieFrameSink
{
    void Begin(MovieDrawRequest draw);
    void Present(MdecFrame frame);
    void End(MovieDrawRequest draw);
}

/// <summary>What <see cref="BootMovieSequence.Run"/> issued: the draw requests in order and each playback's result.</summary>
public sealed record BootMovieReport(IReadOnlyList<MovieDrawRequest> Requests, IReadOnlyList<MoviePlaybackResult> Playbacks);

/// <summary>
/// Boot image sequence of func_80076A2C, gGameMain.c:237-240: gDrawImageResource(gEaLogoName, 4, 0, 0, 0x140, 0xF0)
/// then gDrawImageResource("Movies\\" + "Intro.wve", 4, 0, 0x18, 0x140, 0xC0), both played through
/// gDrawImageResource -> gPlayVideoFile (gDrawImageResource.c:46-61, gPlayVideoFile.c:113). Both disc
/// files are .WVE streams (the FSV logo is the same chunk container), so both use the one player.
/// </summary>
public static class BootMovieSequence
{
    /// <summary>D_80011E3C (asm/us/main.s:2419-2424): "Ea_logo.fsv".</summary>
    public const string EaLogoName = "Ea_logo.fsv";

    /// <summary>D_8009F3D0 (gGameMain.c:39): path prefix "Movies\\".</summary>
    public const string MoviePathPrefix = "Movies\\";

    /// <summary>D_80011E48 (asm/us/main.s:2426-2431): "Intro.wve".</summary>
    public const string IntroMovieFilename = "Intro.wve";

    /// <summary>Mode passed to gDrawImageResource at gGameMain.c:237 and :240.</summary>
    public const int BootMode = 4;

    /// <summary>y of the logo draw (gGameMain.c:237) and of the intro draw (gGameMain.c:240).</summary>
    public const int LogoY = 0, IntroY = 0x18;

    /// <summary>Trailing width/height arguments of the two retail calls (unused by gDrawImageResource).</summary>
    public const int LogoScreenWidthArg = 0x140, LogoHeightArg = 0xF0, IntroWidthArg = 0x140, IntroHeightArg = 0xC0;

    /// <summary>The intro path the format at gGameMain.c:239 builds: prefix + filename.</summary>
    public static string IntroPath => MoviePathPrefix + IntroMovieFilename;

    /// <summary>The two boot draws in retail order (gGameMain.c:237 then 239-240).</summary>
    public static MovieDrawRequest[] Requests() => new[]
    {
        new MovieDrawRequest(EaLogoName, BootMode, 0, LogoY, LogoScreenWidthArg, LogoHeightArg),
        new MovieDrawRequest(IntroPath, BootMode, 0, IntroY, IntroWidthArg, IntroHeightArg),
    };

    /// <summary>Pad status bit the movie demux watches for Cross: the 0x80000 arm of the
    /// 0x40080000 mask at gMovieStreamDemux.c:102-113, which ends the stream and sets
    /// gMovieAbortFlag (gOpenVideoLayer.c:100 clears it again per layer open).</summary>
    public const uint SkipPadWord = 0x80000u;

    /// <summary>
    /// Pad poll (gPollPadButtons func_8001EF8C) for <see cref="Run"/>: port 0 reports
    /// <see cref="SkipPadWord"/> while <paramref name="skipPressed"/> returns true, every other poll
    /// reports 0. The demux only looks at the poll while a frame chunk has not yet been counted four
    /// times (gMovieStreamDemux.c:106-113); a press before that is recorded in the pad mask and lost,
    /// exactly like retail.
    /// </summary>
    public static Func<int, uint> SkipPadPoll(Func<bool> skipPressed)
    {
        ArgumentNullException.ThrowIfNull(skipPressed);
        return port => port == 0 && skipPressed() ? SkipPadWord : 0u;
    }

    /// <summary>
    /// Runs the boot sequence from <paramref name="filesDirectory"/> (the extracted disc root, case-insensitive
    /// like <see cref="ModulePath.Resolve"/> because ISO names are upper case). Each draw opens the
    /// video layer for its mode, plays the resource to its end and closes the layer again
    /// (gDrawImageResource.c:51-59); a missing resource is skipped the way gPlayVideoFile.c:149-153
    /// returns 0.
    /// </summary>
    public static BootMovieReport Run(string filesDirectory, IMovieFrameSink sink, IMovieClock clock, Func<int, uint>? pollPad = null)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(clock);
        MovieDrawRequest[] requests = Requests();
        var playbacks = new List<MoviePlaybackResult>();
        foreach (MovieDrawRequest request in requests)
        {
            sink.Begin(request);
            string? path = Resolve(filesDirectory, request.Name);
            if (path != null)
            {
                // gDrawImageResource.c:52 gOpenVideoLayer(mode 4) -> gPlayVideoFile -> gCloseVideoLayer.
                WveMoviePlayer player = WveMoviePlayer.Open(path);
                playbacks.Add(player.Play(clock, sink.Present, WveMoviePlayer.WideLayerStrideWord, pollPad, WveMoviePlayer.Mode4DisplayMode));
            }
            sink.End(request);
        }

        return new BootMovieReport(requests, playbacks);
    }

    /// <summary>
    /// The extracted disc root <see cref="Run"/> reads (<c>build/disc/files</c>) as derived from a
    /// front-end archive: the archive sits in the <c>CW</c> subdirectory of that root
    /// (<c>build/disc/files/CW/FE.MIS</c>, tools/FcMainMenu/MenuArchive.cs DefaultPath), so exactly one
    /// directory is ascended from the archive's directory. <c>null</c> when there is no archive path.
    /// </summary>
    public static string? DiscFilesDirectory(string? archivePath)
    {
        if (string.IsNullOrEmpty(archivePath)) return null;
        string? archiveDirectory = Path.GetDirectoryName(Path.GetFullPath(archivePath));
        return archiveDirectory == null ? null : Path.GetFullPath(Path.Combine(archiveDirectory, ".."));
    }

    /// <summary>Resolves a retail (mixed-case, backslash) resource name under the extracted disc, case-insensitively.</summary>
    public static string? Resolve(string filesDirectory, string name)
    {
        string current = filesDirectory;
        foreach (string part in name.Split('\\'))
        {
            if (!Directory.Exists(current)) return null;
            string? match = Directory.EnumerateFileSystemEntries(current)
                .FirstOrDefault(e => string.Equals(Path.GetFileName(e), part, StringComparison.OrdinalIgnoreCase));
            if (match == null) return null;
            current = match;
        }

        return File.Exists(current) ? current : null;
    }
}
