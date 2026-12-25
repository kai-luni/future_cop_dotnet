using System.Buffers.Binary;
using System.Text;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

public class MovieAudioTests
{
    private sealed class DeliveryClock : IMovieAudioClock
    {
        private readonly List<int> counts = new();
        public IReadOnlyList<int> Counts => counts;
        public readonly List<int> Starts = new(), Enables = new(), NonzeroSamples = new();
        private uint now;
        private PsAdpcmState left = new(), right = new();
        public uint Read() => now;
        public void Wait() => now += 1024;
        public void Reset()
        {
            now = 0;
            left = new(); right = new();
            counts.Add(0); Starts.Add(0); Enables.Add(0); NonzeroSamples.Add(0);
        }
        private void Deliver(ReadOnlyMemory<byte> chunk)
        {
            var unpacked = MovieAudioChunk.Unpack(chunk.ToArray());
            short[] l = left.Decode(unpacked.Left), r = right.Decode(unpacked.Right);
            Assert.Equal(l.Length, r.Length);
            NonzeroSamples[^1] += l.Count(s => s != 0) + r.Count(s => s != 0);
            counts[^1]++;
        }
        public void PushAudio(ReadOnlyMemory<byte> chunk) => Deliver(chunk);
        public void PushSplitAudio(ReadOnlyMemory<byte> chunk) => Deliver(chunk);
        public void StartAudio() => Starts[^1]++;
        public void EnableClock() => Enables[^1]++;
    }

    /// <summary>
    /// Observes the transport without decoding: captures the ordinary and split pushes
    /// separately so a test can assert which retail push routine the demux chose and run
    /// the real <see cref="MovieAudioChunk.Unpack"/> on the delivered bytes.
    /// </summary>
    private sealed class ObservingAudioClock : IMovieAudioClock
    {
        public readonly List<byte[]> Ordinary = new(), Split = new();
        private uint now;
        public uint Read() => now;
        public void Wait() => now += 1024;
        public void Reset() => now = 0;
        public void PushAudio(ReadOnlyMemory<byte> chunk) => Ordinary.Add(chunk.ToArray());
        public void PushSplitAudio(ReadOnlyMemory<byte> chunk) => Split.Add(chunk.ToArray());
        public void StartAudio() { }
        public void EnableClock() { }
    }

    private sealed class FrameSink : IMovieFrameSink
    {
        public void Begin(MovieDrawRequest draw) { }
        public void Present(MdecFrame frame) { }
        public void End(MovieDrawRequest draw) { }
    }

    [RetailFact]
    public void BootDeliversAllRetailAudioChunksToTransport()
    {
        var clock = new DeliveryClock();
        var report = BootMovieSequence.Run(LevelTerrainTests.FindDisc()!, new FrameSink(), clock);
        Assert.Equal(new[] { 19, 210 }, clock.Counts);
        Assert.Equal(new[] { 19, 210 }, report.Playbacks.Select(p => p.AudioChunks));
        Assert.Equal(new[] { 1, 1 }, clock.Starts);
        Assert.Equal(new[] { 75, 838 }, clock.Enables);
        Assert.All(clock.NonzeroSamples, count => Assert.True(count > 0));
    }

    [Fact]
    public void BootSequenceRefusesAMissingClockInsteadOfSubstitutingAHostStopwatch()
    {
        // Task 286 (Kai decision 2026-12-20): when pw-play cannot start, the launcher reports the
        // error on stderr and skips the boot movie, because without the audio clock there is no
        // retail frame-pacing source. The sequence itself must never invent a pacing clock either:
        // Run rejects a null clock up front, before any resource is resolved, so no host-stopwatch
        // fallback can hide inside the boot path. (The launcher-side skip decision lives in
        // tools/FcMainMenu/Program.cs top-level code, which this headless project does not compile.)
        var ex = Assert.Throws<ArgumentNullException>(() => BootMovieSequence.Run(
            Path.Combine(Path.GetTempPath(), "fc-286-no-such-disc"), new FrameSink(), null!));
        Assert.Equal("clock", ex.ParamName);
    }

    [Fact]
    public void AudioOnlyMovieUsesTheOrdinaryDeliveryArm()
    {
        byte[] block = new byte[16];
        block[0] = 12;
        block[2] = 0x71;
        byte[] stream = Chunk("Ad10", 12, block);
        var clock = new DeliveryClock();
        var result = WveMoviePlayer.FromBytes(stream).Play(clock, _ => { });
        Assert.Equal(WveDemuxResult.Complete, result.Result);
        Assert.Equal(1, result.AudioChunks);
        Assert.Equal(new[] { 1 }, clock.Counts);
        Assert.True(clock.NonzeroSamples[0] > 0);
    }

    [Fact]
    public void Ad20AudioOnlyMovieSplitsStereoPayloadAsPositiveControl() =>
        AssertStereoAudioOnlyMovie("ad20");

    [Fact]
    public void Ad21AudioOnlyMoviePushesOrdinaryOnceAndUnpacksMaskedStereoBlocks() =>
        AssertStereoAudioOnlyMovie("ad21");

    /// <summary>
    /// Task 1226-333: gMovieAudioChunkPush (func_80086FE4, gMovieAudioChunkPush.c:51-68)
    /// masks the tag's last byte - (bsw &amp; 0xFFFFFF00) == 0x61643200 - so ad21 splits
    /// stereo exactly like ad20; the PS1 harness exercises that mask with the synthetic
    /// "ad2X" tag (tests/host/leaf_formats_harness.c:264-266), which must not become a
    /// demux tag. The demux still routes ad21 to the ordinary producer, never the split
    /// one (gMovieStreamDemux.c:158-169). A scratch QEMU replay of the original producer
    /// with both cursors zero observed write cursor 16 and channel byte 2 values 0x71
    /// (left) and 0x24 (right) for this exact 48-byte ad21 chunk.
    /// </summary>
    private static void AssertStereoAudioOnlyMovie(string tag)
    {
        byte[] left = new byte[16];
        left[0] = 12;
        left[2] = 0x71;
        byte[] right = new byte[16];
        right[0] = 12;
        right[2] = 0x24;
        // 48-byte chunk: 16-byte header (tag, big-endian size, zero extension) plus the
        // two zero-filled 16-byte ADPCM blocks above.
        byte[] stream = Chunk(tag, 16, left.Concat(right).ToArray());
        Assert.Equal(48, stream.Length);

        var clock = new ObservingAudioClock();
        var result = WveMoviePlayer.FromBytes(stream).Play(clock, _ => { });

        Assert.Equal(WveDemuxResult.Complete, result.Result);
        Assert.Equal(0, result.FramesPresented);
        Assert.Equal(0, result.VideoChunks);
        Assert.Equal(1, result.AudioChunks);
        byte[] delivered = Assert.Single(clock.Ordinary);
        Assert.Empty(clock.Split);
        Assert.Equal(stream, delivered);

        var unpacked = MovieAudioChunk.Unpack(delivered);
        Assert.Equal(left, unpacked.Left);
        Assert.Equal(right, unpacked.Right);
    }

    [RetailFact]
    public void RetailSplitAudioDecodesContinuouslyAcrossChunks()
    {
        var chunks = WveMovieReader.Open(BootMovieSequence.Resolve(LevelTerrainTests.FindDisc()!, BootMovieSequence.EaLogoName)!).Chunks;
        byte[] movie = File.ReadAllBytes(BootMovieSequence.Resolve(LevelTerrainTests.FindDisc()!, BootMovieSequence.EaLogoName)!);
        var frames = chunks.Where(c => c.Tag is "au00" or "au01")
            .Select(c => MovieAudioChunk.Unpack(movie.AsSpan(c.Offset, c.Size).ToArray()).Left).ToArray();
        Assert.Equal(19, frames.Length);
        short[] whole = PsAdpcm.Decode(frames.SelectMany(b => b).ToArray());
        Assert.Contains(whole, s => s != 0);
        var state = new PsAdpcmState();
        var incremental = frames.SelectMany(b => state.Decode(b)).ToArray();
        Assert.Equal(whole, incremental);
    }

    private static (byte[] Left, byte[] Right) Unpack(byte[] chunk)
    {
        var result = MovieAudioChunk.Unpack(chunk);
        return (result.Left, result.Right);
    }

    private static byte[] Chunk(string tag, int headerSize, byte[] payload)
    {
        byte[] bytes = new byte[headerSize + payload.Length];
        Encoding.ASCII.GetBytes(tag).CopyTo(bytes, 0);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(4), bytes.Length);
        payload.CopyTo(bytes, headerSize);
        return bytes;
    }

    [Fact]
    public void OrdinaryChunksUseRetailHeaderLengthsAndStereoSplit()
    {
        // Cases from PS1 tests/host/leaf_formats_harness.c:264-266,272-294.
        var a = Unpack(Chunk("Ad10", 12, Encoding.ASCII.GetBytes("abcd")));
        Assert.Equal(Encoding.ASCII.GetBytes("abcd"), a.Left);
        Assert.Equal(a.Left, a.Right);
        var b = Unpack(Chunk("ad10", 16, Encoding.ASCII.GetBytes("wxyz")));
        Assert.Equal(Encoding.ASCII.GetBytes("wxyz"), b.Left);
        Assert.Equal(b.Left, b.Right);
        var c = Unpack(Chunk("ad20", 16, Encoding.ASCII.GetBytes("ABCD1234")));
        Assert.Equal(Encoding.ASCII.GetBytes("ABCD"), c.Left);
        Assert.Equal(Encoding.ASCII.GetBytes("1234"), c.Right);
    }

    [Fact]
    public void SplitChunkIgnoresRemainderAtEndAfterRoundedHalves()
    {
        byte[] payload = Enumerable.Range(0, 64).Select(i => (byte)i).ToArray();
        var result = Unpack(Chunk("au01", 16, payload));
        Assert.Equal(32, result.Left.Length);
        Assert.Equal(32, result.Right.Length);
        // The C rounds a nominal 32-byte half down to 30 before locating the second half.
        Assert.Equal(payload[30], result.Right[0]);
        Assert.Equal(payload[59], result.Right[^1]);
    }

    [Fact]
    public void SplitChunksExpandFifteenBytesToOneSpuBlockPerChannel()
    {
        // Same source bytes as the C harness leaf_fifty_b_harness.c:723-744.
        byte[] source = Enumerable.Range(0, 30).Select(i => (byte)(0x10 + i))
            .Concat(Enumerable.Range(0, 30).Select(i => (byte)(0x80 + i))).ToArray();
        var result = Unpack(Chunk("au00", 16, source));
        Assert.Equal(32, result.Left.Length);
        Assert.Equal(32, result.Right.Length);
        for (int block = 0; block < 2; block++)
        {
            Assert.Equal(source[block * 15], result.Left[block * 16]);
            Assert.Equal(source[30 + block * 15], result.Right[block * 16]);
            Assert.Equal(0, result.Left[block * 16 + 1]);
            Assert.Equal(0, result.Right[block * 16 + 1]);
            for (int i = 1; i < 15; i++)
            {
                Assert.Equal(source[block * 15 + i], result.Left[block * 16 + i + 1]);
                Assert.Equal(source[30 + block * 15 + i], result.Right[block * 16 + i + 1]);
            }
        }
    }

    private sealed class MixerBootSink : IMovieFrameSink
    {
        private readonly SoundMixer mixer;
        public readonly List<SoundMixer.MovieVoiceStatus> StatusAtEnd = new();
        public readonly List<List<(uint Clock, long MixedFrames)>> PresentedPerMovie = new();
        public readonly List<int> NonzeroLeft = new();
        public readonly List<int> NonzeroRight = new();

        public MixerBootSink(SoundMixer mixer) => this.mixer = mixer;

        public void Begin(MovieDrawRequest draw)
        {
            PresentedPerMovie.Add(new List<(uint Clock, long MixedFrames)>());
            NonzeroLeft.Add(0);
            NonzeroRight.Add(0);
        }

        public void Present(MdecFrame frame)
        {
            var status = mixer.MovieStatus;
            PresentedPerMovie[^1].Add((status.AudioClock, status.MixedOutputFrames));
        }

        public void End(MovieDrawRequest draw) => StatusAtEnd.Add(mixer.MovieStatus);

        public void ObserveMixed(ReadOnlySpan<short> stereo)
        {
            if (NonzeroLeft.Count == 0) return;
            int leftNz = 0, rightNz = 0;
            for (int i = 0; i < stereo.Length; i += 2)
            {
                if (stereo[i] != 0) leftNz++;
                if (stereo[i + 1] != 0) rightNz++;
            }
            NonzeroLeft[^1] += leftNz;
            NonzeroRight[^1] += rightNz;
        }
    }

    [RetailFact]
    public void BootProductionPathDeliversRetailChunksToSoundMixerAndPacesDeadlinesFromAudioClock()
    {
        var mixer = new SoundMixer(SoundMixer.DefaultOutputSampleRate);
        var sink = new MixerBootSink(mixer);
        var pcm = new short[441 * 2]; // 20 ms at 22050 Hz, same chunk size as BootMovieAudio
        var clock = mixer.CreateMovieAudioClock(onWait: () =>
        {
            mixer.MixInto(pcm);
            sink.ObserveMixed(pcm);
        });

        var report = BootMovieSequence.Run(LevelTerrainTests.FindDisc()!, sink, clock);

        Assert.Equal(2, report.Playbacks.Count);
        Assert.Equal(new[] { WveDemuxResult.Complete, WveDemuxResult.Complete }, report.Playbacks.Select(p => p.Result));
        Assert.Equal(new[] { 75, 838 }, report.Playbacks.Select(p => p.FramesPresented));
        Assert.Equal(new[] { 19, 210 }, report.Playbacks.Select(p => p.AudioChunks));

        // Production SoundMixer received every retail boot audio chunk (19 EA_LOGO.FSV, 210 INTRO.WVE).
        Assert.Equal(new[] { 19, 210 }, sink.StatusAtEnd.Select(s => s.ChunksReceived));
        Assert.Equal(new[] { 19, 210 }, sink.StatusAtEnd.Select(s => s.SplitChunksReceived));
        Assert.Equal(new[] { 0, 0 }, sink.StatusAtEnd.Select(s => s.OrdinaryChunksReceived));
        Assert.Equal(229, mixer.TotalMovieChunksReceived);

        // Retail SPU voice 22/23 masks, mode-4 pitch 0x800, voice volume 0x40 * 127, clean key-off on End.
        foreach (var status in sink.StatusAtEnd)
        {
            Assert.Equal(SoundMixer.MovieLeftVoiceMask, status.LeftVoiceMask);
            Assert.Equal(SoundMixer.MovieRightVoiceMask, status.RightVoiceMask);
            Assert.Equal(SoundMixer.MovieMode4Pitch, status.Pitch);
            Assert.Equal(0, status.AudioMode);
            Assert.Equal(0x40 * 127, status.ChannelVolume);
            Assert.False(status.KeyedOn);
            Assert.False(status.ClockEnabled);
            Assert.True(status.MixedOutputFrames > 0);
        }

        // Audible stereo PCM mixed out of SoundMixer on both channels for both boot movies.
        Assert.All(sink.NonzeroLeft, count => Assert.True(count > 0));
        Assert.All(sink.NonzeroRight, count => Assert.True(count > 0));

        // Every frame deadline follows SoundMixer's audio clock (derived strictly from mixed audio frames),
        // not a host Stopwatch. One 441-frame quantum at 22050 Hz advances the clock by ~306 ticks.
        for (int m = 0; m < 2; m++)
        {
            var frames = sink.PresentedPerMovie[m];
            Assert.Equal(m == 0 ? 75 : 838, frames.Count);
            Assert.Equal((0u, 0L), frames[0]);
            for (int i = 1; i < frames.Count; i++)
            {
                uint deadline = WveMoviePlayer.FrameDeadline((uint)i, WveMoviePlayer.WideLayerStrideWord);
                (uint presentedClock, long mixedFrames) = frames[i];
                uint expectedFromAudio = SoundMixer.ScaleMovieAudioClock((ulong)mixedFrames * 16UL / 28UL, 0, SoundMixer.MovieMode4Pitch);
                Assert.Equal(expectedFromAudio, presentedClock);
                Assert.True(presentedClock >= deadline, $"Movie {m} frame {i} presented early: {presentedClock} < {deadline}");
                Assert.True(presentedClock < deadline + 320u, $"Movie {m} frame {i} overshot by >1 mix quantum: {presentedClock} vs {deadline}");
            }
        }
    }

    [Fact]
    public void SoundMixerAudioClockTracksMixedAudioFramesNotHostStopwatch()
    {
        var mixer = new SoundMixer(SoundMixer.DefaultOutputSampleRate);
        var clock = mixer.CreateMovieAudioClock();
        clock.Reset();
        clock.StartAudio();
        clock.EnableClock();

        // Wall-clock time passing without SoundMixer.MixInto must not advance the audio clock.
        Thread.Sleep(30);
        Assert.Equal(0u, clock.Read());

        // gServiceMovieAudioIrq.c:102-106: retail writes the clock word only from the SPU IRQ
        // service on a nonzero consumed-bytes entry; an underrun uploads the fallback silence
        // buffer (:91-97) with no clock entry, so mixing an empty ring must not advance the clock.
        // (The old per-frame advance on an empty ring free-ran the clock ahead of the demux's
        // frame deadlines; that pin - 1472 empty frames reading 1024 - moved to 0 with the fix.)
        mixer.MixInto(new short[1472 * 2]);
        Assert.Equal(0u, clock.Read());
        Assert.Equal(0L, mixer.MovieStatus.MixedOutputFrames);

        // With real audio pushed, the clock tracks exactly the samples actually mixed: 53 ADPCM
        // blocks = 848 bytes = 1484 samples at one source sample per output frame (pitch 0x800 at
        // 22050 Hz), so a 1484-frame mix consumes all of them and nothing more.
        byte[] payload = new byte[53 * 16];
        for (int p = 0; p < payload.Length; p += 16) { payload[p] = 0x14; payload[p + 2] = 0x71; }
        clock.PushAudio(Chunk("Ad10", 12, payload));
        mixer.MixInto(new short[1484 * 2]);
        uint expected = SoundMixer.ScaleMovieAudioClock(848, 0, SoundMixer.MovieMode4Pitch);
        Assert.Equal(expected, clock.Read());
        Assert.Equal(1484L, mixer.MovieStatus.MixedOutputFrames);

        // Mixing past the end of the pushed audio (empty ring again) advances nothing further.
        mixer.MixInto(new short[1484 * 2]);
        Assert.Equal(expected, clock.Read());
        Assert.Equal(1484L, mixer.MovieStatus.MixedOutputFrames);

        // Retail gScaleMovieAudioClock (func_800867B0, gScaleMovieAudioClock.c:47-75) branches.
        Assert.Equal((uint)((0x300UL * 0x14D0UL) / 0x1117UL), SoundMixer.ScaleMovieAudioClock(0x300, 0, 0x800));
        Assert.Equal((uint)((0x300UL * 0x6D440UL) / 0x82BA3UL), SoundMixer.ScaleMovieAudioClock(0x300, 0, 0x1000));
        Assert.Equal((uint)((0x300UL * 0x40UL) / 0x3FUL), SoundMixer.ScaleMovieAudioClock(0x300, 1, 0x800));
        Assert.Equal(0u, SoundMixer.ScaleMovieAudioClock(0x300, 2, 0x800));
    }

    [Fact]
    public void SoundMixerWrapsBoundedRingPreservesPredictorsAndSeparatesStereoVoices()
    {
        var mixer = new SoundMixer(SoundMixer.DefaultOutputSampleRate);
        mixer.SetVoiceVolume(0x7F);
        var mixed = new List<short>();
        var pcm = new short[441 * 2];
        int ringBackpressurePumps = 0;
        var clock = mixer.CreateMovieAudioClock(onWait: () =>
        {
            ringBackpressurePumps++;
            mixer.MixInto(pcm);
            mixed.AddRange(pcm);
        });

        // Build 6 ad20 chunks of 3200 bytes/channel (19200 bytes > 0x3C00 = 15360 ring capacity):
        // left channel has nonzero ADPCM signal, right channel is silent, proving voices 22/23 stay separated.
        byte[] leftOne = new byte[3200];
        for (int p = 0; p < leftOne.Length; p += 16)
        {
            leftOne[p] = 0x14; // filter 1, shift 4
            for (int b = 2; b < 16; b++) leftOne[p + b] = (byte)(0x31 + ((p / 16 + b) & 7));
        }
        byte[] rightOne = new byte[3200]; // all zeros -> silent ADPCM
        byte[] payload = leftOne.Concat(rightOne).ToArray();
        byte[] chunk = Chunk("ad20", 16, payload);

        clock.Reset();
        clock.StartAudio();
        for (int i = 0; i < 6; i++)
            clock.PushAudio(chunk);

        Assert.True(ringBackpressurePumps > 0, "Expected bounded 0x3C00 ring to trigger consumer drain.");
        Assert.Equal(6, mixer.MovieStatus.ChunksReceived);
        Assert.Equal(6, mixer.MovieStatus.OrdinaryChunksReceived);

        // Drain the rest of the 6 * 3200 = 19200 ADPCM bytes (33600 PCM samples).
        int totalSamples = 6 * (3200 / 16) * 28;
        while (mixed.Count / 2 < totalSamples)
        {
            mixer.MixInto(pcm);
            mixed.AddRange(pcm);
        }

        // Compare mixer stereo output against continuous PsAdpcm.Decode scaled by ChannelVolume / 0x3FFF.
        byte[] allLeft = Enumerable.Repeat(leftOne, 6).SelectMany(x => x).ToArray();
        short[] expectedLeft = PsAdpcm.Decode(allLeft);
        float gain = (0x7F * 127) / (float)SoundMixer.MovieSpuCommonVolume;
        int nonzeroLeft = 0;
        for (int i = 0; i < expectedLeft.Length; i++)
        {
            short expected = (short)Math.Clamp((int)MathF.Round(expectedLeft[i] * gain), short.MinValue, short.MaxValue);
            Assert.Equal(expected, mixed[i * 2]);
            Assert.Equal(0, mixed[i * 2 + 1]); // right voice 23 remained silent
            if (expected != 0) nonzeroLeft++;
        }
        Assert.True(nonzeroLeft > 0);

        clock.StopAudio();
        Assert.False(mixer.MovieStatus.KeyedOn);
    }
}
