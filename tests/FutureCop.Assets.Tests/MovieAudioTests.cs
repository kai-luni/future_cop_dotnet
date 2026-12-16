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
}
