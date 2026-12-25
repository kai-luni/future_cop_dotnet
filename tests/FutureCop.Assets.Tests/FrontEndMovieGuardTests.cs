using System.Buffers.Binary;
using System.Text;
using FcMainMenu;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The gPlayMovieClip guards (func_80082DDC, gPlayMovieClip.c:44-59) as the front-end loop drives
/// them (gUpdateAndDrawFrontEndMenu.c:376-382): audio playback disabled before the draw and
/// re-enabled at :57, the composed-slice cache dropped at :58 and the idle deadline extended by the
/// playback's elapsed frame ticks at :59, with the clip's audio chunks mixed through the launcher's
/// SoundMixer transport instead of only counted. The menu-path checks run against a nonexistent
/// archive so the pending name resolves to nothing and the guards must still run around the failed
/// draw; the disc checks play the shipped cwrules.wve through the live menu.
/// </summary>
public class FrontEndMovieGuardTests
{
    private const uint Down = 116, Enter = 36;

    /// <summary>Frame sink that appends to a shared event log so guard ordering can be asserted.</summary>
    private sealed class LogSink : IMovieFrameSink
    {
        private readonly List<string> _log;
        public LogSink(List<string> log) => _log = log;
        public void Begin(MovieDrawRequest draw) => _log.Add("begin");
        public void Present(MdecFrame frame) => _log.Add("present");
        public void End(MovieDrawRequest draw) => _log.Add("end");
    }

    /// <summary>
    /// Deterministic transport clock: each wait advances the audio clock by one frame deadline
    /// interval (1024 ticks, gMovieFrameDeadline index &lt;&lt; 10), so the demux deadline spin of
    /// gMovieStreamDemux.c:185-187 stops exactly on the deadline and the wait count is exact.
    /// </summary>
    private sealed class VirtualAudioClock : IMovieAudioClock
    {
        private readonly List<string>? _log;
        public uint Now;
        public int Waits, Resets, Starts, Enables, Stops;
        public readonly List<byte[]> Pushed = new();
        public VirtualAudioClock(List<string>? log = null) => _log = log;
        public uint Read() => Now;
        public void Wait() { Now += 1024; Waits++; }
        public void Reset() { Now = 0; Resets++; }
        public void PushAudio(ReadOnlyMemory<byte> chunk) => Pushed.Add(chunk.ToArray());
        public void PushSplitAudio(ReadOnlyMemory<byte> chunk) => Pushed.Add(chunk.ToArray());
        public void StartAudio() { Starts++; _log?.Add("start"); }
        public void EnableClock() => Enables++;
        public void StopAudio() => Stops++;
    }

    /// <summary>Recording decorator around a real mixer transport: counts and captures what the
    /// demux pushes while delegating everything to the inner clock.</summary>
    private sealed class RecordingAudioClock : IMovieAudioClock
    {
        private readonly IMovieAudioClock _inner;
        public readonly List<byte[]> Pushed = new();
        public int Waits, Starts, Enables, Stops;
        public RecordingAudioClock(IMovieAudioClock inner) => _inner = inner;
        public uint Read() => _inner.Read();
        public void Reset() => _inner.Reset();
        public void Wait() { Waits++; _inner.Wait(); }
        public void PushAudio(ReadOnlyMemory<byte> chunk) { Pushed.Add(chunk.ToArray()); _inner.PushAudio(chunk); }
        public void PushSplitAudio(ReadOnlyMemory<byte> chunk) { Pushed.Add(chunk.ToArray()); _inner.PushSplitAudio(chunk); }
        public void StartAudio() { Starts++; _inner.StartAudio(); }
        public void EnableClock() { Enables++; _inner.EnableClock(); }
        public void StopAudio() { Stops++; _inner.StopAudio(); }
    }

    private static MenuFlow NewFlow(TextWriter output) =>
        new("/nonexistent/CW/FE.MIS", SceneKind.Level, output, TextWriter.Null, enableLevelMovement: true);

    private static byte[] Chunk(string tag, int headerSize, byte[] payload)
    {
        byte[] bytes = new byte[headerSize + payload.Length];
        Encoding.ASCII.GetBytes(tag).CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4), bytes.Length);
        payload.CopyTo(bytes, headerSize);
        return bytes;
    }

    // gPlayMovieClip.c:45 disables audio playback before the draw and :57 re-enables it after; :58
    // and :59 run only after the re-enable. A missing resource still runs the whole guard sequence
    // around the empty draw (gPlayVideoFile.c:149-153 returns 0 inside gDrawImageResource).
    [Fact]
    public void AudioGuardBracketsTheClipAtTheRetailPoints()
    {
        using var output = new StringWriter();
        var flow = NewFlow(output);
        var log = new List<string>();
        var clock = new VirtualAudioClock();
        flow.FrontEndMovies = new FrontEndMoviePlayer("/nonexistent", new LogSink(log),
            new FrameTickMovieClock(flow, clock));
        sbyte overlayAtEnable = 0;
        int deadlineAtEnable = 0, counterAtEnable = -1;
        flow.AudioPlaybackEnabledChanged += enabled =>
        {
            log.Add(enabled ? "audio:True" : "audio:False");
            if (enabled)
            {
                overlayAtEnable = flow.OverlayDelay;
                deadlineAtEnable = flow.IdleDeadline;
                counterAtEnable = flow.FrameTickCounter;
            }
        };
        flow.OverlayDelay = 7;
        // A sentinel the gUpdateAndDrawFrontEndMenu.c:166 button-change reset must overwrite:
        // both driving keys reset D_8009F870 to the frame counter + 9000 before the clip runs.
        flow.IdleDeadline = 4242;

        flow.HandleKey(Down);
        flow.HandleKey(Enter);

        // Disable before the draw opens (:45 precedes the switch), re-enable after it closes (:57).
        Assert.Equal(new[] { "audio:False", "begin", "end", "audio:True" }, log);
        // At the :57 re-enable the :58/:59 writes have not run yet.
        Assert.Equal(7, overlayAtEnable);
        // The button changes that drove the menu took the gUpdateAndDrawFrontEndMenu.c:166 reset
        // first (counter 0 + 9000), so the 4242 sentinel was already overwritten at the re-enable;
        // :59 still pending there is proven by the shipped-clip test below, where the playback
        // actually waited through vblanks.
        Assert.Equal(9000, deadlineAtEnable);
        Assert.Equal(0, counterAtEnable);
        // :58 drops the composed-slice cache; :59 adds the elapsed frame ticks (none: a missing
        // resource decodes nothing, so no vblank was waited through).
        Assert.Equal(-1, flow.OverlayDelay);
        Assert.Equal(9000, flow.IdleDeadline);
        Assert.True(flow.AudioPlaybackEnabled);
        Assert.Equal(0, flow.FrameTickCounter);
        Assert.Equal(0, clock.Waits);
        Assert.Single(flow.FrontEndMovies.Plays);
        Assert.Null(flow.FrontEndMovies.Plays[0].Path);
    }

    // gFrameCallback.c:60 adds 5 to D_8009FA2C on every frame callback, so each front-end frame
    // advances the counter by FrameTickStep.
    [Fact]
    public void FrontEndFramesAdvanceTheFrameTickCounter()
    {
        using var output = new StringWriter();
        var flow = NewFlow(output);
        Assert.Equal(0, flow.FrameTickCounter);
        flow.AdvanceFrontEnd(1.0 / 60.0);
        Assert.Equal(MenuFlow.FrameTickStep, flow.FrameTickCounter);
        flow.AdvanceFrontEnd(1.0 / 60.0);
        Assert.Equal(2 * MenuFlow.FrameTickStep, flow.FrameTickCounter);
    }

    // The demux hands every audio chunk to the clock transport in file order (gMovieStreamDemux.c:
    // 164-183); through the production chain (FrameTickMovieClock -> SoundMixerMovieClock) the
    // chunks reach the real SoundMixer movie voices instead of only being counted.
    [Fact]
    public void ClipAudioChunksReachTheMixerAtTheirRetailOffsets()
    {
        // Synthetic audio-only clip on the ordinary Ad10/Ad11 arm (MovieAudioTests' chunk shape).
        byte[] block = new byte[16];
        block[0] = 12; block[2] = 0x71;
        byte[] first = Chunk("Ad10", 12, block);
        byte[] second = Chunk("Ad11", 12, block);
        byte[] file = first.Concat(second).ToArray();
        string dir = Path.Combine(Path.GetTempPath(), "fc-270-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "Movies"));
        File.WriteAllBytes(Path.Combine(dir, "Movies", "cwrules.wve"), file);
        try
        {
            using var output = new StringWriter();
            var flow = NewFlow(output);
            var mixer = new SoundMixer(SoundMixer.DefaultOutputSampleRate);
            var recording = new RecordingAudioClock(mixer.CreateMovieAudioClock());
            flow.FrontEndMovies = new FrontEndMoviePlayer(dir, new LogSink(new List<string>()),
                new FrameTickMovieClock(flow, recording));

            flow.HandleKey(Down);
            flow.HandleKey(Enter);

            FrontEndMoviePlay play = Assert.Single(flow.FrontEndMovies.Plays);
            Assert.NotNull(play.Path);
            Assert.Equal(2, play.Result!.AudioChunks);
            // Both chunks reached the real mixer through the production clock chain.
            Assert.Equal(2, mixer.TotalMovieChunksReceived);
            // Each push carries the file bytes at that chunk's own retail offset, in file order.
            Assert.Equal(2, recording.Pushed.Count);
            Assert.Equal(file.AsSpan(0, first.Length).ToArray(), recording.Pushed[0]);
            Assert.Equal(file.AsSpan(first.Length, second.Length).ToArray(), recording.Pushed[1]);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // The shipped cwrules.wve through the live menu path with a deterministic transport clock: the
    // guards bracket the real frames and the idle deadline grows by exactly the waited frame ticks
    // (5 per gVSyncWait(0) of the deadline spin, +5 per frame callback of gFrameCallback.c:60).
    [RetailFact]
    public void ShippedClipRunsTheGuardsOnTheWaitedFrameTicks()
    {
        string? archive = LevelTerrainTests.FindDisc() is { } root ? Path.Combine(root, "CW", "FE.MIS") : null;
        string? disc = BootMovieSequence.DiscFilesDirectory(archive);
        if (disc == null || !Directory.Exists(disc)) return;
        string clipPath = BootMovieSequence.Resolve(disc, "Movies\\cwrules.wve")!;
        byte[] file = File.ReadAllBytes(clipPath);
        // Disc census of MOVIES/CWRULES.WVE: 1 VLC0, 325 au00 + 1 au01, 1303 MDEC chunks.
        WveChunk[] audioChunks = WveMovieReader.Open(clipPath).Chunks
            .Where(c => c.Tag is "au00" or "au01").ToArray();
        Assert.Equal(326, audioChunks.Length);
        Assert.Equal(456, audioChunks[0].Offset);

        using var output = new StringWriter();
        var flow = NewFlow(output);
        var log = new List<string>();
        var clock = new VirtualAudioClock(log);
        flow.FrontEndMovies = new FrontEndMoviePlayer(disc, new LogSink(log),
            new FrameTickMovieClock(flow, clock));
        sbyte overlayAtEnable = 0;
        int deadlineAtEnable = 0;
        flow.AudioPlaybackEnabledChanged += enabled =>
        {
            log.Add(enabled ? "audio:True" : "audio:False");
            if (enabled) { overlayAtEnable = flow.OverlayDelay; deadlineAtEnable = flow.IdleDeadline; }
        };
        flow.OverlayDelay = 7;
        // A sentinel the gUpdateAndDrawFrontEndMenu.c:166 button-change reset must overwrite:
        // the driving keys reset D_8009F870 to the frame counter + 9000 before the clip runs.
        flow.IdleDeadline = 100000;

        flow.HandleKey(Down);
        int counterBefore = flow.FrameTickCounter;
        flow.HandleKey(Enter);

        FrontEndMoviePlay play = Assert.Single(flow.FrontEndMovies.Plays);
        Assert.NotNull(play.Path);
        Assert.Equal(WveDemuxResult.Complete, play.Result!.Result);
        Assert.Equal(1303, play.Result.FramesPresented);
        Assert.Equal(326, play.Result.AudioChunks);

        // Every audio chunk was pushed in file order with the bytes at its retail offset.
        Assert.Equal(326, clock.Pushed.Count);
        for (int i = 0; i < audioChunks.Length; i++)
            Assert.Equal(file.AsSpan(audioChunks[i].Offset, audioChunks[i].Size).ToArray(), clock.Pushed[i]);

        // gMovieAudioStart fires once at video counter 1 (gMovieStreamDemux.c:178-181), i.e. between
        // the first and the second presented frame; the clock is enabled per video chunk (:181).
        Assert.Equal(1, clock.Starts);
        Assert.Equal(1303, clock.Enables);
        Assert.Equal(1, clock.Stops);
        int firstPresent = log.IndexOf("present");
        int start = log.IndexOf("start");
        int secondPresent = log.IndexOf("present", firstPresent + 1);
        Assert.True(firstPresent >= 0 && firstPresent < start && start < secondPresent,
            $"start ordering wrong: firstPresent={firstPresent} start={start} secondPresent={secondPresent}");

        // The guards bracket the real frames: disabled before the first present, re-enabled after
        // the last, with the :58/:59 writes still pending at the re-enable. The deadline at the
        // re-enable is the :166 reset value (counter + 9000), not the 100000 sentinel.
        Assert.Equal("audio:False", log[0]);
        Assert.Equal("audio:True", log[^1]);
        Assert.Equal(7, overlayAtEnable);
        Assert.Equal(counterBefore + 9000, deadlineAtEnable);
        Assert.Equal(-1, flow.OverlayDelay);
        Assert.True(flow.AudioPlaybackEnabled);

        // :59 extends the idle deadline by the elapsed frame ticks, on top of the :166 reset the
        // Enter press took. Frame 0's deadline is 0, so it presents without a wait; each of the
        // 1302 later frames waits exactly once (the virtual clock advances one 1024-tick deadline
        // interval per wait).
        Assert.Equal(1302, clock.Waits);
        Assert.Equal(counterBefore + 5 * clock.Waits, flow.FrameTickCounter);
        Assert.Equal(counterBefore + 9000 + 5 * clock.Waits, flow.IdleDeadline);
    }

    // The same clip through the real mixer transport (SoundMixerMovieClock) with a hot mixing
    // consumer, like the launcher's pw-play writer: every split-format au00/au01 chunk reaches the
    // real movie voices. The mixer clock now advances only for frames that actually mixed decoded
    // samples (gServiceMovieAudioIrq.c:102-106), so the hot consumer can no longer free-run it ahead
    // of the demux: the demux paces off really mixed audio and waits whenever the consumer has
    // drained the ring. The file's audio leads its video at every frame, so the clock always
    // reaches each deadline and the playback completes; the exact wait-tick budget is proven
    // deterministically by ShippedClipRunsTheGuardsOnTheWaitedFrameTicks.
    [RetailFact]
    public void ShippedClipFeedsEveryAudioChunkToTheRealMixer()
    {
        string? archive = LevelTerrainTests.FindDisc() is { } root ? Path.Combine(root, "CW", "FE.MIS") : null;
        string? disc = BootMovieSequence.DiscFilesDirectory(archive);
        if (disc == null || !Directory.Exists(disc)) return;
        string clipPath = BootMovieSequence.Resolve(disc, "Movies\\cwrules.wve")!;
        byte[] file = File.ReadAllBytes(clipPath);
        WveChunk[] audioChunks = WveMovieReader.Open(clipPath).Chunks
            .Where(c => c.Tag is "au00" or "au01").ToArray();

        using var output = new StringWriter();
        var flow = NewFlow(output);
        var mixer = new SoundMixer(SoundMixer.DefaultOutputSampleRate);
        var recording = new RecordingAudioClock(mixer.CreateMovieAudioClock());
        flow.FrontEndMovies = new FrontEndMoviePlayer(disc, new LogSink(new List<string>()),
            new FrameTickMovieClock(flow, recording));

        var pcm = new short[441 * 2];
        using var cts = new CancellationTokenSource();
        var consumer = Task.Run(() => { while (!cts.IsCancellationRequested) mixer.MixInto(pcm); });
        try
        {
            flow.HandleKey(Down);
            flow.HandleKey(Enter);
        }
        finally
        {
            cts.Cancel();
            consumer.Wait();
        }

        FrontEndMoviePlay play = Assert.Single(flow.FrontEndMovies.Plays);
        Assert.NotNull(play.Path);
        Assert.Equal(WveDemuxResult.Complete, play.Result!.Result);
        Assert.Equal(1303, play.Result.FramesPresented);
        Assert.Equal(326, play.Result.AudioChunks);
        Assert.Equal(326, mixer.TotalMovieChunksReceived);
        Assert.Equal(326, recording.Pushed.Count);
        for (int i = 0; i < audioChunks.Length; i++)
            Assert.Equal(file.AsSpan(audioChunks[i].Offset, audioChunks[i].Size).ToArray(), recording.Pushed[i]);
        Assert.Equal(1, recording.Starts);
    }

    // Production binding without an explicit VideoSurface: FrontEndMoviePlayer creates a real host
    // MovieVideoPageSurface and FrontEndMovie.Play keeps mode 0x26's PageConversionBit (0x04)
    // instead of clearing it (gPlayVideoFile.c:156-227,245-309). Clearing PageConversionBit fails
    // every conversion, prepared-mask, and restore assertion below.
    [Fact]
    public void DefaultFrontEndMoviePlayerKeepsConversionBitAndRoundTripsNarrowClip()
    {
        string[] lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "golden", "wve-block.vectors"));
        byte[] symbols = Convert.FromHexString(lines.Single(s => s.StartsWith("SYMBOLS ")).Split(' ')[1]);
        byte[] block = Convert.FromHexString(lines.Single(s => s.StartsWith("CASE frame1 ")).Split(' ')[2]);
        byte[] video = new byte[8 + block.Length];
        BinaryPrimitives.WriteUInt16BigEndian(video.AsSpan(0, 2), 320);
        BinaryPrimitives.WriteUInt16BigEndian(video.AsSpan(2, 2), 192);
        block.CopyTo(video, 8);
        byte[] movie = Chunk("VLC0", 8, symbols).Concat(Chunk("MDEC", 8, video)).ToArray();

        string dir = Path.Combine(Path.GetTempPath(), "fc-276-default-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "Movies"));
        File.WriteAllBytes(Path.Combine(dir, "Movies", "cwrules.wve"), movie);
        try
        {
            using var output = new StringWriter();
            var flow = NewFlow(output);
            var frames = new List<MdecFrame>();
            var sink = new FrameCaptureSink(frames);
            var clock = new VirtualAudioClock();
            var player = new FrontEndMoviePlayer(dir, sink, new FrameTickMovieClock(flow, clock));
            var surface = Assert.IsType<MovieVideoPageSurface>(player.VideoSurface);

            // Feed the launcher's no-backdrop flat fill (0x10182e) via MenuWindow's exact path.
            var menuRgb = new byte[FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight * 3];
            FrontEndBackdrop.RenderMenuFrame(menuRgb, null);
            surface.CaptureFromRgb24(menuRgb, FrontEndBackdrop.DisplayWidth, FrontEndBackdrop.DisplayHeight, 2);
            ushort flatRgb555 = (ushort)((0x10 >> 3) | ((0x18 >> 3) << 5) | ((0x2e >> 3) << 10));
            Assert.Equal(flatRgb555, surface.DisplayedRgb555Page[10 * MovieVideoModes.Width + 10]);

            flow.FrontEndMovies = player;
            flow.HandleKey(Down);
            flow.HandleKey(Enter);

            FrontEndMoviePlay play = Assert.Single(player.Plays);
            Assert.Equal(FrontEndMovie.SmallLayoutMode, play.Draw.Mode);
            Assert.Equal(1, play.Result!.FramesPresented);
            MdecFrame decoded = Assert.Single(frames);

            // Retail 0x24 conversion bridge ran: capture -> prepare -> frame composite -> capture active -> restore.
            Assert.Equal((1, 1, 1, 1, 1),
                (surface.SelectedCaptures, surface.PreparedPresents, surface.MovieFramePresents,
                    surface.ActiveCaptures, surface.Restores));
            Assert.False(surface.IsConversionActive);

            // Both restored 320x256 RGB555 pages are identical (gPlayVideoFile.c:292-304 gMoveImage)
            // and keep the flat-fill border outside the frame plus the decoded pixel at (0x20, 0x31).
            ushort[] page0 = surface.Rgb555Page(0).ToArray();
            ushort[] page1 = surface.Rgb555Page(1).ToArray();
            Assert.Equal(page0, page1);
            Assert.Equal(flatRgb555, page0[10 * MovieVideoModes.Width + 10]);
            int argb0 = decoded.Argb[0];
            ushort expectedMoviePixel = (ushort)(((argb0 >> 19) & 0x1F) | (((argb0 >> 11) & 0x1F) << 5) | (((argb0 >> 3) & 0x1F) << 10));
            Assert.Equal(expectedMoviePixel, page0[0x31 * MovieVideoModes.Width + 0x20]);
            Assert.Equal(1 - surface.ActiveMoviePage, surface.SelectedLayer);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // Production-path retail round-trip: real CW/FE.MIS main-menu backdrop -> RenderMenuFrame ->
    // MovieVideoPageSurface.CaptureFromRgb24 -> MenuFlow deferred transition -> FrontEndMovie.Play
    // (mode 0x26) on shipped MOVIES/CWRULES.WVE (256x144) -> prepared RGB888 surround with cleared
    // cutout -> composited RGB888 movie pages + 640x480 BGRX host blit -> duplicated RGB555 restore.
    [RetailFact]
    public void ShippedNarrowClipRoundTripsRetailBackdropThroughHostPageSurface()
    {
        string? disc = LevelTerrainTests.FindDisc();
        if (disc == null || !Directory.Exists(disc)) return;
        string archive = Path.Combine(disc, "CW", "FE.MIS");
        FrontEndBackdrop? backdrop = FrontEndBackdrop.TryLoad(archive, FrontEndBackdrop.MainMenuDescriptor);
        Assert.NotNull(backdrop);

        var menuRgb = new byte[FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight * 3];
        FrontEndBackdrop.RenderMenuFrame(menuRgb, backdrop);

        var presentedRgb888 = new List<byte[]>();
        ushort[]? restoredFromCallback = null;
        var hostBgrx = new byte[FrontEndBackdrop.DisplayWidth * FrontEndBackdrop.DisplayHeight * 4];
        byte[]? lastMovieBgrx = null;
        var surface = new MovieVideoPageSurface(
            onPresentRgb888: page =>
            {
                presentedRgb888.Add((byte[])page.Clone());
                FrameBlit.RgbToBgrx(page, MovieVideoModes.Width, FrontEndBackdrop.Height, hostBgrx, 2);
                lastMovieBgrx = (byte[])hostBgrx.Clone();
            },
            onRestoreRgb555: page =>
            {
                restoredFromCallback = (ushort[])page.Clone();
                FrameBlit.RgbToBgrx(MovieVideoModes.Prepare(page, 0), MovieVideoModes.Width, FrontEndBackdrop.Height, hostBgrx, 2);
            });
        surface.CaptureFromRgb24(menuRgb, FrontEndBackdrop.DisplayWidth, FrontEndBackdrop.DisplayHeight, 2);
        ushort[] beforeRgb555 = surface.DisplayedRgb555Page.ToArray();

        using var output = new StringWriter();
        var flow = NewFlow(output);
        var frames = new List<MdecFrame>();
        var sink = new FrameCaptureSink(frames);
        var clock = new VirtualAudioClock();
        // Abort after 5 frames so both double-buffer pages (0, 1, 0, 1, 0) are exercised quickly.
        flow.FrontEndMovies = new FrontEndMoviePlayer(disc, sink, new FrameTickMovieClock(flow, clock))
        {
            VideoSurface = surface,
            PollPad = port => port == 0 && frames.Count >= 5 ? BootMovieSequence.SkipPadWord : 0u,
        };

        flow.HandleKey(Down);
        flow.HandleKey(Enter);

        FrontEndMoviePlay play = Assert.Single(flow.FrontEndMovies.Plays);
        Assert.NotNull(play.Path);
        Assert.Equal(FrontEndMovie.SmallLayoutMode, play.Draw.Mode);
        Assert.Equal(5, play.Result!.FramesPresented);
        Assert.Equal(5, frames.Count);
        Assert.All(frames, f => Assert.Equal((256, 144), (f.Width, f.Height)));

        // Every stage of gPlayVideoFile.c:156-227,245-309 ran on the host surface.
        Assert.Equal((1, 1, 5, 1, 1),
            (surface.SelectedCaptures, surface.PreparedPresents, surface.MovieFramePresents,
                surface.ActiveCaptures, surface.Restores));
        Assert.False(surface.IsConversionActive);
        // 1 prepared surround presentation + 5 decoded narrow frames.
        Assert.Equal(6, presentedRgb888.Count);

        // 1. Prepared page: menu surround expanded verbatim, central 256x144 cutout cleared to black.
        byte[] prepared = presentedRgb888[0];
        int nonBlackBorderPixels = 0;
        for (int y = 0; y < MovieVideoModes.Height; y++)
        for (int x = 0; x < MovieVideoModes.Width; x++)
        {
            int idx = y * MovieVideoModes.Width + x;
            int p = idx * 3;
            bool inCutout = (uint)(x - 0x20) < 0x100 && y >= 0x31 && y < 0xC1;
            if (inCutout)
            {
                Assert.Equal(0, prepared[p]);
                Assert.Equal(0, prepared[p + 1]);
                Assert.Equal(0, prepared[p + 2]);
            }
            else
            {
                int c = beforeRgb555[idx];
                int r5 = c & 31, g5 = (c >> 5) & 31, b5 = (c >> 10) & 31;
                Assert.Equal((byte)((r5 << 3) | (r5 >> 2)), prepared[p]);
                Assert.Equal((byte)((g5 << 3) | (g5 >> 2)), prepared[p + 1]);
                Assert.Equal((byte)((b5 << 3) | (b5 >> 2)), prepared[p + 2]);
                if (c != 0) nonBlackBorderPixels++;
            }
        }
        Assert.True(nonBlackBorderPixels > 10000, "retail main-menu backdrop border should be non-black");

        // 2. Last presented movie page: border keeps the prepared retail backdrop; cutout carries the
        // decoded 256x144 MDEC frame; the host 640x480 BGRX blit matches both regions at 2x.
        byte[] lastPresented = presentedRgb888[^1];
        MdecFrame lastFrame = frames[^1];
        int sampleBorderX = -1, sampleBorderY = -1;
        for (int y = 0; y < MovieVideoModes.Height; y++)
        for (int x = 0; x < MovieVideoModes.Width; x++)
        {
            int idx = y * MovieVideoModes.Width + x;
            int p = idx * 3;
            bool inCutout = (uint)(x - 0x20) < 0x100 && y >= 0x31 && y < 0xC1;
            if (inCutout)
            {
                int argb = lastFrame.Argb[(y - 0x31) * lastFrame.Width + (x - 0x20)];
                Assert.Equal((byte)(argb >> 16), lastPresented[p]);
                Assert.Equal((byte)(argb >> 8), lastPresented[p + 1]);
                Assert.Equal((byte)argb, lastPresented[p + 2]);
            }
            else
            {
                Assert.Equal(prepared[p], lastPresented[p]);
                Assert.Equal(prepared[p + 1], lastPresented[p + 1]);
                Assert.Equal(prepared[p + 2], lastPresented[p + 2]);
                if (sampleBorderX < 0 && y < FrontEndBackdrop.Height && beforeRgb555[idx] != 0)
                {
                    sampleBorderX = x;
                    sampleBorderY = y;
                }
            }
        }
        Assert.True(sampleBorderX >= 0);
        int bgrxBorder = ((sampleBorderY * 2) * FrontEndBackdrop.DisplayWidth + sampleBorderX * 2) * 4;
        int rgbBorder = (sampleBorderY * MovieVideoModes.Width + sampleBorderX) * 3;
        Assert.Equal(lastPresented[rgbBorder + 2], lastMovieBgrx![bgrxBorder]);
        Assert.Equal(lastPresented[rgbBorder + 1], lastMovieBgrx[bgrxBorder + 1]);
        Assert.Equal(lastPresented[rgbBorder], lastMovieBgrx[bgrxBorder + 2]);

        // 3. Restored RGB555 pages: duplicated to both pages, bit 15 clear, border matches original
        // retail menu backdrop, cutout matches RGB555-truncated last decoded movie frame.
        Assert.NotNull(restoredFromCallback);
        ushort[] page0 = surface.Rgb555Page(0).ToArray();
        ushort[] page1 = surface.Rgb555Page(1).ToArray();
        Assert.Equal(restoredFromCallback, page0);
        Assert.Equal(page0, page1);
        for (int y = 0; y < MovieVideoModes.Height; y++)
        for (int x = 0; x < MovieVideoModes.Width; x++)
        {
            int idx = y * MovieVideoModes.Width + x;
            ushort restored = page0[idx];
            Assert.Equal(0, restored & 0x8000);
            bool inCutout = (uint)(x - 0x20) < 0x100 && y >= 0x31 && y < 0xC1;
            if (inCutout)
            {
                int argb = lastFrame.Argb[(y - 0x31) * lastFrame.Width + (x - 0x20)];
                ushort expected = (ushort)(((argb >> 19) & 0x1F) | (((argb >> 11) & 0x1F) << 5) | (((argb >> 3) & 0x1F) << 10));
                Assert.Equal(expected, restored);
            }
            else
            {
                Assert.Equal((ushort)(beforeRgb555[idx] & 0x7FFF), restored);
            }
        }
        // After 5 frames: unk114 flipped 0->1->0->1->0->1 (ActiveMoviePage == 1), so gPlayVideoFile.c:306
        // selects fade layer 1 - 1 = 0.
        Assert.Equal(1, surface.ActiveMoviePage);
        Assert.Equal(0, surface.SelectedLayer);
    }

    // Wide layout clips (layouts 0 and 2, mode 4) must leave the page-conversion bridge untouched
    // (gPlayVideoFile.c:156 checks (mode & 0x24) == 0x24), and SelectedLayer == 1 must read page 0
    // (gPlayVideoFile.c:167-170).
    [Fact]
    public void WideLayoutLeavesPageBridgeUntouchedAndSelectedLayerOneReadsPageZero()
    {
        byte[] emptyClip = Array.Empty<byte>();
        string dir = Path.Combine(Path.GetTempPath(), "fc-276-modes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "Movies"));
        File.WriteAllBytes(Path.Combine(dir, "Movies", "wide.wve"), emptyClip);
        File.WriteAllBytes(Path.Combine(dir, "Movies", "narrow.wve"), emptyClip);
        try
        {
            var surface = new MovieVideoPageSurface();
            var sink = new LogSink(new List<string>());
            var clock = new VirtualAudioClock();
            var player = new FrontEndMoviePlayer(dir, sink, clock) { VideoSurface = surface };

            // Layouts 0 and 2 use wide mode 4: page-conversion bridge stays completely idle.
            player.Play("wide.wve", 0);
            player.Play("wide.wve", 2);
            Assert.Equal((0, 0, 0, 0),
                (surface.SelectedCaptures, surface.PreparedPresents, surface.ActiveCaptures, surface.Restores));
            Assert.False(surface.IsConversionActive);

            // SelectedLayer == 1 reads RGB555 page 0 (gPlayVideoFile.c:167-170: page != 0 -> rectA.y = 0).
            surface.SetSelectedLayer(1);
            ushort[] pattern = Enumerable.Repeat((ushort)0x3DEF, MovieVideoModes.Width * MovieVideoModes.Height).ToArray();
            surface.WriteDisplayedRgb555(pattern);
            Assert.Equal((ushort)0x3DEF, surface.Rgb555Page(0)[0]);
            Assert.Equal((ushort)0, surface.Rgb555Page(1)[0]);

            player.Play("narrow.wve", FrontEndMovie.SmallLayout);

            Assert.Equal((1, 1, 1, 1),
                (surface.SelectedCaptures, surface.PreparedPresents, surface.ActiveCaptures, surface.Restores));
            Assert.Equal((ushort)0x3DEF, surface.Rgb555Page(0)[0]);
            Assert.Equal((ushort)0x3DEF, surface.Rgb555Page(1)[0]);
            Assert.Equal((ushort)0, surface.Rgb555Page(0)[0x31 * MovieVideoModes.Width + 0x20]);
            Assert.Equal((ushort)0, surface.Rgb555Page(1)[0x31 * MovieVideoModes.Width + 0x20]);
            // 0 frames presented -> ActiveMoviePage == 0 -> SelectedLayer = 1 - 0 = 1.
            Assert.Equal(0, surface.ActiveMoviePage);
            Assert.Equal(1, surface.SelectedLayer);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private sealed class FrameCaptureSink : IMovieFrameSink
    {
        private readonly List<MdecFrame> _frames;
        public FrameCaptureSink(List<MdecFrame> frames) => _frames = frames;
        public void Begin(MovieDrawRequest draw) { }
        public void Present(MdecFrame frame) => _frames.Add(frame);
        public void End(MovieDrawRequest draw) { }
    }
}
