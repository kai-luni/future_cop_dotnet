using System.Diagnostics;

namespace FutureCop.Assets;

/// <summary>
/// Audio-clock and vsync-wait pair the movie player paces frames with. In retail this is the SPU
/// movie clock (gMovieAudioClockRead func_80086F44 returning gMovieAudioState+0x7B24) and
/// gVSyncWait (func_80091270). The clock is zeroed for every movie by gInitMovieAudio
/// (gInitMovieAudio.c:75 before the clock reads), hence <see cref="Reset"/> at the start of a playback.
/// </summary>
public interface IMovieClock
{
    /// <summary>Current clock value in 1/25600 s ticks (gMovieAudioClockRead, func_80086F44; see <see cref="WveMoviePlayer.ClockTicksPerSecond"/>).</summary>
    uint Read();

    /// <summary>gVSyncWait(0), func_80091270: advances the stream by one frame interval.</summary>
    void Wait();

    /// <summary>gInitMovieAudio (func_80087824) zeroes the audio state block, so the clock restarts at 0.</summary>
    void Reset();
}

/// <summary>
/// Optional movie-audio transport sharing the player's clock. Chunks retain their original headers;
/// callbacks correspond to the two retail push routines. An implementation must provide clock
/// progress independently of the player (including while it waits for a frame deadline).
/// </summary>
public interface IMovieAudioClock : IMovieClock
{
    void PushAudio(ReadOnlyMemory<byte> chunk);
    void PushSplitAudio(ReadOnlyMemory<byte> chunk);
    void StartAudio();
    void EnableClock();

    /// <summary>gShutdownMovieAudio / gHaltMovieAudioStream (func_80087750 / func_800876EC): keys off movie voices when playback ends or aborts.</summary>
    void StopAudio() { }
}

/// <summary>Wall-clock implementation of <see cref="IMovieClock"/> at the retail 25600 Hz tick rate.</summary>
public sealed class StopwatchMovieClock : IMovieClock
{
    private Stopwatch watch = Stopwatch.StartNew();

    public uint Read() => unchecked((uint)(watch.Elapsed.TotalSeconds * WveMoviePlayer.ClockTicksPerSecond));

    public void Wait() => Thread.Sleep(1);

    public void Reset() => watch = Stopwatch.StartNew();
}

/// <summary>Counts of one played movie, as the demux loop (func_800879DC) dispatched them.</summary>
public sealed record MoviePlaybackResult(int FramesPresented, int VideoChunks, int AudioChunks, int VlcChunks, WveDemuxResult Result);

/// <summary>
/// Timed .WVE player: drives the ported demux loop (<see cref="WveDemux"/>, func_800879DC) over the
/// whole file with the existing <see cref="WveBlockDecoder"/> / <see cref="MdecFrameDecoder"/> and
/// presents frames at the retail audio-clock deadline. One instance plays one file; the boot path
/// creates one per gDrawImageResource call, and gPlayMovieClip (func_80082DDC) can drive the same
/// transport later.
/// </summary>
public sealed class WveMoviePlayer
{
    /// <summary>
    /// Clock rate derived from gMovieFrameDeadline (func_80086F58): the 29.97 fps branch
    /// index * 0x271000 / 0xBB5 (0x271000 = 2560000, 0xBB5 = 2997) gives 2560000 / 2997 / 29.97 =
    /// 25600 ticks per second, and the other branch index &lt;&lt; 10 then means 1024 / 25600 = 40 ms
    /// = 25 fps.
    /// </summary>
    public const uint ClockTicksPerSecond = 25600;

    /// <summary>gMovieDestStrideB (D_8009F964) for the wide layer: gOpenVideoLayer.c:101 sets 0x800.</summary>
    public const int WideLayerStrideWord = 0x800;

    /// <summary>gMovieStreamReserveUnitBytes (D_8009F960): gOpenVideoLayer.c:99 sets 0x400.</summary>
    public const int StreamReserveUnitBytes = 0x400;

    /// <summary>gLayerModeBits (D_8009F968): gOpenVideoLayer.c:107 sets 0xC8 for the wide layer (mode bit 0 clear).</summary>
    public const int WideLayerModeBits = 0xC8;

    /// <summary>gMovieDisplayMode (D_8009F4DC) after gOpenVideoLayer(4): 4 | 4 = 4 (gOpenVideoLayer.c:126).</summary>
    public const int Mode4DisplayMode = 4;

    private readonly WveMovieReader _movie;
    private readonly byte[] _data;
    private readonly Dictionary<int, WveVideoFrame> _framesByOffset = new();

    private WveMoviePlayer(WveMovieReader movie, byte[] data)
    {
        _movie = movie;
        _data = data;
        foreach (WveVideoFrame frame in movie.Frames) _framesByOffset[frame.Chunk.Offset] = frame;
    }

    /// <summary>Opens and parses a .WVE file (or the FSV logo, same container).</summary>
    public static WveMoviePlayer Open(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        return new WveMoviePlayer(WveMovieReader.Parse(data), data);
    }

    /// <summary>Parses a movie already in memory.</summary>
    public static WveMoviePlayer FromBytes(byte[] data) => new(WveMovieReader.Parse(data), data);

    /// <summary>Video frames in file order (MDEC/MDC2 chunks); the same list <see cref="WveMovieReader.Frames"/> exposes.</summary>
    public IReadOnlyList<WveVideoFrame> Frames => _movie.Frames;

    /// <summary>
    /// gMovieFrameDeadline (func_80086F58, gMovieFrameDeadline.c:30-47): the audio-clock deadline of
    /// video chunk <paramref name="index"/>. The branch word is gMovieAudioState+0x7B74 = the
    /// audio-init flag e = gMovieDestStrideB (gInitMovieAudio.c:84, gPlayVideoFile.c:231), which is
    /// 0x800 for the wide layer, so the boot movies take index &lt;&lt; 10. The mode-1 branch is the
    /// multu + 64-bit divide by 0xBB5.
    /// </summary>
    public static uint FrameDeadline(uint index, int audioStateModeWord)
    {
        if (audioStateModeWord != 1) return unchecked(index << 10);
        return (uint)(((ulong)index * 0x271000UL) / 0xBB5UL);
    }

    /// <summary>
    /// Plays the movie through the demux loop: VLC0 rebuilds the tables, audio chunks are passed to
    /// an <see cref="IMovieAudioClock"/> when supplied (otherwise only counted), and MDEC/MDC2 chunks
    /// are decoded, held until the clock reaches the frame deadline and then presented.
    /// </summary>
    /// <param name="clock">Audio clock / vsync wait pair; reset at the start like gInitMovieAudio.</param>
    /// <param name="present">Present callback for each decoded frame (gMoviePresentFrame func_80085914).</param>
    /// <param name="strideWord">gMovieDestStrideB (D_8009F964): 0x800 for the wide layer.</param>
    /// <param name="pollPad">Pad poll (gPollPadButtons func_8001EF8C) per port; null means no pad is pressed.</param>
    /// <param name="displayMode">gMovieDisplayMode (D_8009F4DC): 4 for mode 4; bit 0 picks the 0x424C chunk limit.</param>
    /// <param name="videoSurface">Real host framebuffer bridge, required when mode bits 0x24 are set.</param>
    public MoviePlaybackResult Play(IMovieClock clock, Action<MdecFrame> present, int strideWord = WideLayerStrideWord,
        Func<int, uint>? pollPad = null, int displayMode = Mode4DisplayMode, IMovieVideoSurface? videoSurface = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(present);
        bool convert = (displayMode & 0x24) == 0x24;
        if (convert)
        {
            ArgumentNullException.ThrowIfNull(videoSurface);
            // gPlayVideoFile.c:156-227: capture the selected 555 page, expand, mask, present and duplicate.
            videoSurface.PresentPreparedRgb888(MovieVideoModes.Prepare(videoSurface.CaptureSelectedRgb555(), displayMode));
        }
        clock.Reset(); // gInitMovieAudio zeroes the audio state (and its clock) per gPlayVideoFile call.
        var sink = new PlaybackSink(this, clock, present, strideWord, pollPad);
        var state = new WveDemuxState();
        // gOpenVideoLayer.c:113-117 and gPlayVideoFile.c:233: narrow/wide reservation.
        int layerModeBits = (displayMode & 1) != 0 ? 0x27 : WideLayerModeBits;
        uint initialReservation = unchecked((uint)(layerModeBits * StreamReserveUnitBytes));
        WveDemuxResult result;
        try
        {
            result = WveDemux.Run(new MemoryWveStream(_data), initialReservation, unchecked((uint)displayMode), state, sink);
        }
        finally
        {
            // gPlayVideoFile.c:239: gShutdownMovieAudio -> gHaltMovieAudioStream keys off the movie voices.
            (clock as IMovieAudioClock)?.StopAudio();
        }
        // gPlayVideoFile.c:245-309: convert the active movie page back and display/duplicate it.
        if (convert) videoSurface!.RestoreRgb555(MovieVideoModes.ConvertBack(videoSurface.CaptureActiveRgb888()));
        return new MoviePlaybackResult(sink.FramesPresented, sink.VideoChunks, sink.AudioChunks, sink.VlcChunks, result);
    }

    /// <summary>Delivers the movie bytes with bounded reservations like gMovieStreamReserve (func_80089404).</summary>
    private sealed class MemoryWveStream : IWveDemuxStream
    {
        private readonly byte[] _data;
        private int _position;

        public MemoryWveStream(byte[] data) => _data = data;

        public WveReservation? Reserve(uint requestedBytes)
        {
            int remaining = _data.Length - _position;
            if (remaining <= 0) return null;
            int length = (int)Math.Min(requestedBytes, (uint)remaining);
            return new WveReservation(_data.AsMemory(_position, length), _position);
        }

        public void Advance(uint bytes) => _position += (int)bytes;
    }

    private sealed class PlaybackSink : IWveDemuxSink
    {
        private readonly WveMoviePlayer _player;
        private readonly IMovieClock _clock;
        private readonly Action<MdecFrame> _present;
        private readonly int _strideWord;
        private readonly Func<int, uint>? _pollPad;
        private WveVlcTable? _table;
        private MdecFrame? _decoded;

        public int FramesPresented, VideoChunks, AudioChunks, VlcChunks;

        public PlaybackSink(WveMoviePlayer player, IMovieClock clock, Action<MdecFrame> present, int strideWord, Func<int, uint>? pollPad)
        {
            _player = player;
            _clock = clock;
            _present = present;
            _strideWord = strideWord;
            _pollPad = pollPad;
        }

        public uint PollPad(int port) => _pollPad?.Invoke(port) ?? 0; // 0: no pad event, demux never aborts.

        public void Vlc(ReadOnlyMemory<byte> data, int offset)
        {
            _table = WveVlcTable.Build(WveVlcTable.ReadSymbols(data.Span));
            VlcChunks++;
        }

        // gMovieStreamDemux.c:164,169,179-183: hand the complete chunk to its matching push
        // routine and key the stream at frame index 1. The clock and transport are the same object.
        public void Audio(ReadOnlyMemory<byte> data, int offset)
        {
            (_clock as IMovieAudioClock)?.PushAudio(data);
            AudioChunks++;
        }

        public void SplitAudio(ReadOnlyMemory<byte> data, int offset)
        {
            (_clock as IMovieAudioClock)?.PushSplitAudio(data);
            AudioChunks++;
        }

        public void AudioStart() => (_clock as IMovieAudioClock)?.StartAudio();

        public void ClockEnable() => (_clock as IMovieAudioClock)?.EnableClock();

        public uint Deadline(uint index) => WveMoviePlayer.FrameDeadline(index, _strideWord);

        public void Decode(ReadOnlyMemory<byte> data, int offset)
        {
            if (_table == null) throw new InvalidDataException("Video chunk before the VLC0 table.");
            if (!_player._framesByOffset.TryGetValue(offset, out WveVideoFrame? source))
                throw new InvalidDataException($"Video chunk at {offset} has no frame header.");
            _decoded = MdecFrameDecoder.DecodeDecoderOutput(
                WveBlockDecoder.Decode(_table, source.GetBlockWords()), source.Width, source.Height);
            VideoChunks++;
        }

        public uint ClockRead() => _clock.Read();

        public void Wait() => _clock.Wait();

        public void Present()
        {
            MdecFrame frame = _decoded ?? throw new InvalidOperationException("Present without a decoded frame.");
            _present(frame);
            _decoded = null;
            FramesPresented++;
        }
    }
}
