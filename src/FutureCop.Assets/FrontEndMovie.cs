namespace FutureCop.Assets;

/// <summary>
/// One gPlayMovieClip (func_80082DDC) request and what the player made of it: the draw it issued and
/// the playback result. <see cref="Path"/> is null when the resource is not on the disc
/// (gPlayVideoFile.c:149-153 returns 0 and nothing is decoded), <see cref="Result"/> is null then too.
/// </summary>
public sealed record FrontEndMoviePlay(string Name, int Layout, MovieDrawRequest Draw, string? Path, MoviePlaybackResult? Result);

/// <summary>
/// gPlayMovieClip (func_80082DDC, gPlayMovieClip.c:39-62): the "%s%s" of D_8009F4AC over the movie
/// path prefix D_8009F3D0 and the resource name, drawn through gDrawImageResource (func_80089D44) and
/// so played by gPlayVideoFile. Layout 1 is the small clip at (0x20, 0x31) with mode 0x26 (:52-55);
/// layouts 0 and 2 are the wide clip at (0, 0x18) with mode 4 (:56-60), the boot draw's geometry.
/// </summary>
public static class FrontEndMovie
{
    /// <summary>D_8009F3D0 (gPlayMovieClip.c:17), the prefix the boot path builds its intro from too.</summary>
    public const string MoviePathPrefix = BootMovieSequence.MoviePathPrefix;

    /// <summary>arg1 == 1 (gPlayMovieClip.c:52-55): mode 0x26, x 0x20, y 0x31, 0x100 x 0x90.</summary>
    public const int SmallLayout = 1;
    public const int SmallLayoutMode = 0x26, SmallLayoutX = 0x20, SmallLayoutY = 0x31,
        SmallLayoutWidth = 0x100, SmallLayoutHeight = 0x90;

    /// <summary>arg1 0 or 2 (gPlayMovieClip.c:56-60): mode 4, x 0, y 0x18, 0x140 x 0xC0.</summary>
    public const int WideLayoutMode = 4, WideLayoutX = 0, WideLayoutY = 0x18,
        WideLayoutWidth = 0x140, WideLayoutHeight = 0xC0;

    /// <summary>
    /// gMovieDisplayMode bit 0x04: with 0x20 it selects the page-conversion path of gPlayVideoFile
    /// (:156-227,245-309), which reads and restores the host's framebuffer pages.
    /// </summary>
    public const int PageConversionBit = 0x04;

    /// <summary>The gDrawImageResource request of one gPlayMovieClip call.</summary>
    public static MovieDrawRequest Request(string name, int layout)
    {
        ArgumentNullException.ThrowIfNull(name);
        return layout == SmallLayout
            ? new MovieDrawRequest(MoviePathPrefix + name, SmallLayoutMode, SmallLayoutX, SmallLayoutY,
                SmallLayoutWidth, SmallLayoutHeight)
            : new MovieDrawRequest(MoviePathPrefix + name, WideLayoutMode, WideLayoutX, WideLayoutY,
                WideLayoutWidth, WideLayoutHeight);
    }

    /// <summary>
    /// Plays one named clip from <paramref name="filesDirectory"/> (the extracted disc root, resolved
    /// case-insensitively because ISO names are upper case) through the shared timed player, exactly as
    /// gDrawImageResource -> gPlayVideoFile does for the boot sequence.
    /// </summary>
    /// <param name="videoSurface">
    /// Host framebuffer pages for the 0x24 conversion path (gPlayVideoFile.c:156-227,245-309). When
    /// omitted for a conversion mode such as layout 1 (mode 0x26), the port uses <paramref name="sink"/>
    /// if it implements <see cref="IMovieVideoSurface"/> or a <see cref="MovieVideoPageSurface"/> so
    /// the retail page-conversion bit (0x04) is kept instead of cleared.
    /// </param>
    public static FrontEndMoviePlay Play(string filesDirectory, string name, int layout, IMovieFrameSink sink,
        IMovieClock clock, Func<int, uint>? pollPad = null, IMovieVideoSurface? videoSurface = null)
    {
        ArgumentNullException.ThrowIfNull(filesDirectory);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(clock);
        MovieDrawRequest draw = Request(name, layout);
        // gDrawImageResource.c:46-61 opens the layer for the draw and closes it again afterwards, even
        // when gPlayVideoFile found no resource to play.
        sink.Begin(draw);
        string? path = BootMovieSequence.Resolve(filesDirectory, draw.Name);
        MoviePlaybackResult? result = null;
        if (path != null)
        {
            WveMoviePlayer player = WveMoviePlayer.Open(path);
            // gPlayMovieClip.c:52-60 -> gOpenVideoLayer.c:126-134: keep the retail display mode
            // verbatim (mode 0x26 keeps PageConversionBit so gPlayVideoFile.c:156-227,245-309 runs
            // the host page-conversion path; wide mode 4 leaves the surface untouched).
            int displayMode = draw.Mode;
            bool convert = (displayMode & (0x20 | PageConversionBit)) == (0x20 | PageConversionBit);
            IMovieVideoSurface? surface = videoSurface ?? sink as IMovieVideoSurface
                ?? (convert ? new MovieVideoPageSurface() : null);
            MovieVideoPageSurface? pageSurface = convert ? surface as MovieVideoPageSurface : null;
            Action<MdecFrame> present = pageSurface != null
                ? frame =>
                {
                    pageSurface.PresentMovieFrame(frame, draw.X, draw.Y);
                    sink.Present(frame);
                }
                : sink.Present;
            try
            {
                result = player.Play(clock, present, WveMoviePlayer.WideLayerStrideWord, pollPad, displayMode,
                    surface);
            }
            finally
            {
                pageSurface?.EndConversion();
            }
        }

        sink.End(draw);
        return new FrontEndMoviePlay(name, layout, draw, path, result);
    }
}

/// <summary>
/// gPlayMovieClip (func_80082DDC) as the front-end loop calls it: gUpdateAndDrawFrontEndMenu.c:376-382
/// runs it over the captured movie name with layout 1 before the deferred-transition switch, and
/// :421-422 clears the capture afterwards. One instance serves a whole menu session and records every
/// request in <see cref="Plays"/>, so a caller can tell a played clip from a missing one.
/// </summary>
public sealed class FrontEndMoviePlayer
{
    private readonly List<FrontEndMoviePlay> _plays = new();
    private IMovieVideoSurface? _videoSurface;

    /// <param name="filesDirectory">Extracted disc root (BootMovieSequence.DiscFilesDirectory).</param>
    /// <param name="sink">Frame receiver, usually the host window.</param>
    /// <param name="clock">Movie clock / vsync wait, reset per playback like gInitMovieAudio.</param>
    public FrontEndMoviePlayer(string filesDirectory, IMovieFrameSink sink, IMovieClock clock)
    {
        ArgumentNullException.ThrowIfNull(filesDirectory);
        FilesDirectory = filesDirectory;
        Sink = sink ?? throw new ArgumentNullException(nameof(sink));
        Clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public string FilesDirectory { get; }
    public IMovieFrameSink Sink { get; }
    public IMovieClock Clock { get; }

    /// <summary>
    /// Host framebuffer pages for the 0x24 conversion path of gPlayVideoFile. Defaults to
    /// <see cref="Sink"/> when it implements <see cref="IMovieVideoSurface"/> or a real
    /// <see cref="MovieVideoPageSurface"/> so narrow mode-0x26 clips always keep the retail
    /// page-conversion bit.
    /// </summary>
    public IMovieVideoSurface VideoSurface
    {
        get => _videoSurface ??= Sink as IMovieVideoSurface ?? new MovieVideoPageSurface();
        init => _videoSurface = value;
    }

    /// <summary>Pad poll of the demux (gMovieStreamDemux.c:102-113); null means no pad is pressed.</summary>
    public Func<int, uint>? PollPad { get; init; }

    /// <summary>Every gPlayMovieClip request of this session, in the order the menu issued them.</summary>
    public IReadOnlyList<FrontEndMoviePlay> Plays => _plays;

    /// <summary>gPlayMovieClip(arg0, arg1) of gUpdateAndDrawFrontEndMenu.c:381.</summary>
    public FrontEndMoviePlay Play(string name, int layout)
    {
        FrontEndMoviePlay play = FrontEndMovie.Play(FilesDirectory, name, layout, Sink, Clock, PollPad, VideoSurface);
        _plays.Add(play);
        return play;
    }
}
