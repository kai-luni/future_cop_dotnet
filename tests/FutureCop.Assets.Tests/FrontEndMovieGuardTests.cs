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
}
