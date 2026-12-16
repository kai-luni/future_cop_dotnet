using System.Buffers.Binary;
using System.Text;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

public class MovieVideoModeTests
{
    private sealed class Clock : IMovieClock
    {
        public uint Read() => 0;
        public void Wait() { }
        public void Reset() { }
    }

    private sealed class Surface : IMovieVideoSurface
    {
        public readonly ushort[] Before = Enumerable.Repeat((ushort)0x421f, 320 * 256).ToArray();
        public readonly List<string> Events = new();
        public byte[]? Prepared;
        public byte[]? Active;
        public ushort[]? Restored;
        public int Reads, Presents, ActiveReads, Restores;
        public ushort[] CaptureSelectedRgb555() { Events.Add("capture-selected"); Reads++; return (ushort[])Before.Clone(); }
        public void PresentPreparedRgb888(byte[] pixels) { Events.Add("present-prepared"); Presents++; Prepared = (byte[])pixels.Clone(); Active = (byte[])pixels.Clone(); }
        public byte[] CaptureActiveRgb888() { Events.Add("capture-active"); ActiveReads++; return Active!; }
        public void RestoreRgb555(ushort[] pixels) { Events.Add("restore"); Restores++; Restored = pixels; }
    }

    [Theory]
    [InlineData(0x26)]
    [InlineData(0x37)] // gOpenVideoLayer(0x27) adds 0x10 at gOpenVideoLayer.c:126-134.
    public void PlayerConvertsMasksAndRestoresTheActiveSurface(int mode)
    {
        var surface = new Surface();
        var player = WveMoviePlayer.FromBytes(Array.Empty<byte>());
        var result = player.Play(new Clock(), _ => throw new Exception("No video frames"), displayMode: mode, videoSurface: surface);
        Assert.Equal(WveDemuxResult.Complete, result.Result);
        Assert.Equal((1, 1, 1, 1), (surface.Reads, surface.Presents, surface.ActiveReads, surface.Restores));
        byte[] rgb = surface.Prepared!;
        Assert.Equal(320 * 256 * 3, rgb.Length);
        // RGB555 0x421f: 31,16,16 -> 255,132,132 (gPlayVideoFile.c:196-199).
        Assert.Equal(new byte[] { 255, 132, 132 }, rgb.AsSpan((0x30 * 320 + 0x20) * 3, 3).ToArray());
        Assert.Equal(new byte[] { 255, 132, 132 }, rgb.AsSpan((0x31 * 320 + 0x1f) * 3, 3).ToArray());
        Assert.Equal(new byte[] { 0, 0, 0 }, rgb.AsSpan((0x31 * 320 + 0x20) * 3, 3).ToArray());
        Assert.Equal(new byte[] { 0, 0, 0 }, rgb.AsSpan((0xc0 * 320 + 0x11f) * 3, 3).ToArray());
        Assert.Equal(new byte[] { 255, 132, 132 }, rgb.AsSpan((0xc1 * 320 + 0x11f) * 3, 3).ToArray());
        Assert.Equal(new byte[] { 255, 132, 132 }, rgb.AsSpan((0xc0 * 320 + 0x120) * 3, 3).ToArray());
        Assert.Equal((ushort)0x421f, surface.Restored![0]);
        Assert.Equal((ushort)0, surface.Restored[0x31 * 320 + 0x20]);
        Assert.Equal(0x100 * 0x90, surface.Restored.Count(pixel => pixel == 0));
    }

    [Theory]
    [InlineData(0x26)]
    [InlineData(0x37)]
    public void RealDemuxPresentationOccursBetweenPreparationAndActivePageRestore(int mode)
    {
        string[] lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "golden", "wve-block.vectors"));
        byte[] symbols = Convert.FromHexString(lines.Single(s => s.StartsWith("SYMBOLS ")).Split(' ')[1]);
        byte[] block = Convert.FromHexString(lines.Single(s => s.StartsWith("CASE frame1 ")).Split(' ')[2]);
        byte[] video = new byte[8 + block.Length];
        BinaryPrimitives.WriteUInt16BigEndian(video.AsSpan(0, 2), 320);
        BinaryPrimitives.WriteUInt16BigEndian(video.AsSpan(2, 2), 192);
        block.CopyTo(video, 8);
        byte[] Chunk(string tag, byte[] payload)
        {
            byte[] chunk = new byte[8 + payload.Length];
            Encoding.ASCII.GetBytes(tag).CopyTo(chunk, 0);
            BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(4), chunk.Length);
            payload.CopyTo(chunk, 8);
            return chunk;
        }
        byte[] movie = Chunk("VLC0", symbols).Concat(Chunk("MDEC", video)).ToArray();
        var surface = new Surface();
        var result = WveMoviePlayer.FromBytes(movie).Play(new Clock(), frame =>
        {
            surface.Events.Add("frame");
            Assert.Equal((320, 192), (frame.Width, frame.Height));
            Assert.Equal(MdecDecodeStatus.Complete, frame.Status);
            // Simulate pixels written by the host's real decoded-frame presentation.
            int p = (0x31 * 320 + 0x20) * 3;
            surface.Active![p] = 7; surface.Active[p + 1] = 8; surface.Active[p + 2] = 254;
        }, displayMode: mode, videoSurface: surface);
        Assert.Equal(1, result.FramesPresented);
        Assert.Equal(new[] { "capture-selected", "present-prepared", "frame", "capture-active", "restore" }, surface.Events);
        Assert.Equal((ushort)0x7c20, surface.Restored![0x31 * 320 + 0x20]);
    }

    [Fact]
    public void ConversionModeWithoutClearKeepsTheCenterAndBit15IsDiscarded()
    {
        var surface = new Surface();
        surface.Before[0x31 * 320 + 0x20] = 0xffff;
        WveMoviePlayer.FromBytes(Array.Empty<byte>()).Play(new Clock(), _ => { }, displayMode: 0x24, videoSurface: surface);
        int p = (0x31 * 320 + 0x20);
        Assert.Equal(new byte[] { 255, 255, 255 }, surface.Prepared!.AsSpan(p * 3, 3).ToArray());
        Assert.Equal((ushort)0x7fff, surface.Restored![p]);
    }

    [Fact]
    public void AllRgb555ValuesExpandAndRoundTripWithBit15Cleared()
    {
        ushort[] source = Enumerable.Range(0, 320 * 256).Select(i => (ushort)i).ToArray();
        byte[] rgb = MovieVideoModes.Prepare(source, 0x24);
        ushort[] restored = MovieVideoModes.ConvertBack(rgb);
        for (int i = 0; i < 65536; i++)
        {
            int r = i & 31, g = (i >> 5) & 31, b = (i >> 10) & 31;
            Assert.Equal((byte)((r << 3) | (r >> 2)), rgb[3 * i]);
            Assert.Equal((byte)((g << 3) | (g >> 2)), rgb[3 * i + 1]);
            Assert.Equal((byte)((b << 3) | (b >> 2)), rgb[3 * i + 2]);
            Assert.Equal((ushort)(i & 0x7fff), restored[i]);
        }
    }

    [Fact]
    public void Mode4DoesNotAccessTheVideoSurface()
    {
        var surface = new Surface();
        WveMoviePlayer.FromBytes(Array.Empty<byte>()).Play(new Clock(), _ => { }, displayMode: 4, videoSurface: surface);
        Assert.Equal((0, 0, 0, 0), (surface.Reads, surface.Presents, surface.ActiveReads, surface.Restores));
    }

    [Fact]
    public void ConversionModesRequireARealSurface()
    {
        Assert.Throws<ArgumentNullException>(() => WveMoviePlayer.FromBytes(Array.Empty<byte>()).Play(new Clock(), _ => { }, displayMode: 0x26));
    }

    [Theory]
    [InlineData(0, 0, 0, 0x0000)]
    [InlineData(255, 0, 0, 0x001f)]
    [InlineData(0, 255, 0, 0x03e0)]
    [InlineData(0, 0, 255, 0x7c00)]
    [InlineData(7, 8, 254, 0x7c20)]
    [InlineData(255, 255, 255, 0x7fff)]
    public void ConvertBackUsesRgbChannelOrderAndTruncates(int r, int g, int b, int expected)
    {
        byte[] input = new byte[320 * 256 * 3];
        input[0] = (byte)r; input[1] = (byte)g; input[2] = (byte)b;
        var converted = MovieVideoModes.ConvertBack(input);
        Assert.Equal((ushort)expected, converted[0]);
    }
}
