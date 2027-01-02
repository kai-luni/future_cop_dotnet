using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Production boot path (func_80076A2C, gGameMain.c:237-240): the launcher calls
/// <see cref="BootMovieSequence.Run"/> with the extracted disc, which plays Ea_logo.fsv then
/// Movies\Intro.wve through <see cref="WveMoviePlayer"/> (gDrawImageResource -> gPlayVideoFile,
/// gDrawImageResource.c:46-61 / gPlayVideoFile.c:113). The test drives that same entry point with a
/// deterministic frame clock and records what the real decoder presented.
/// </summary>
public class BootIntroMovieTests
{
    /// <summary>Mode 4 sets gMovieDestStrideB = 0x800 (gOpenVideoLayer.c:101), so gMovieFrameDeadline (func_80086F58) takes index &lt;&lt; 10.</summary>
    private const uint Tick = 1024;

    private sealed class VirtualClock : IMovieClock
    {
        public uint Now;
        public int Waits;
        public uint Read() => Now;

        // gVSyncWait(0) (func_80091270): one tick of the audio clock per wait, so the wait loop of
        // gMovieStreamDemux.c:185-187 stops exactly on the frame deadline.
        public void Wait() { Now += Tick; Waits++; }
        public void Reset() { Now = 0; }
    }

    private sealed class RecordingSink : IMovieFrameSink
    {
        private readonly VirtualClock clock;
        public readonly List<MovieDrawRequest> Begins = new();
        public readonly List<(int Draw, uint Clock, MdecFrame Frame)> Frames = new();
        public RecordingSink(VirtualClock clock) => this.clock = clock;
        public void Begin(MovieDrawRequest draw) => Begins.Add(draw);
        public void Present(MdecFrame frame) => Frames.Add((Begins.Count - 1, clock.Now, frame));
        public void End(MovieDrawRequest draw) { }
    }

    [Fact]
    public void FrameDeadlineMatchesGMovieFrameDeadline()
    {
        // func_80086F58: audioStateWord != 1 -> index << 10; the 29.97 fps branch is index * 0x271000 / 0xBB5.
        Assert.Equal(0u, WveMoviePlayer.FrameDeadline(0, 0x800));
        Assert.Equal(5120u, WveMoviePlayer.FrameDeadline(5, 0x800));
        Assert.Equal(1024u, WveMoviePlayer.FrameDeadline(1, 4));
        Assert.Equal((uint)((10UL * 0x271000UL) / 0xBB5UL), WveMoviePlayer.FrameDeadline(10, 1));
        Assert.Equal(8541u, WveMoviePlayer.FrameDeadline(10, 1));
        // Mode 4 passes gMovieDestStrideB = 0x800 as the audio-init flag e (gPlayVideoFile.c:231), not 1.
        Assert.Equal(0x800u, (uint)WveMoviePlayer.WideLayerStrideWord);
    }

    [RetailFact]
    public void ArchiveDirectoryParentIsTheDiscRootBothBootMoviesResolveFrom()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        // The launcher hands the validated front-end archive to the boot path (MenuArchive.DefaultPath).
        string archive = Path.Combine(disc, "CW", "FE.MIS");
        Assert.True(File.Exists(archive));

        // One directory above the archive's CW directory is the extracted disc root Run() reads.
        string? files = BootMovieSequence.DiscFilesDirectory(archive);
        Assert.Equal(Path.GetFullPath(disc), files);
        Assert.Null(BootMovieSequence.DiscFilesDirectory(null));

        // Both retail boot resources (D_80011E3C, D_8009F3D0 + D_80011E48) live in that directory.
        Assert.Equal(771144, new FileInfo(BootMovieSequence.Resolve(files!, BootMovieSequence.EaLogoName)!).Length);
        Assert.Equal(11954388, new FileInfo(BootMovieSequence.Resolve(files!, BootMovieSequence.IntroPath)!).Length);

        // Ascending two directories (the launcher's previous derivation) resolves neither resource.
        string twoAbove = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(archive)!, "..", ".."));
        Assert.Null(BootMovieSequence.Resolve(twoAbove, BootMovieSequence.EaLogoName));
        Assert.Null(BootMovieSequence.Resolve(twoAbove, BootMovieSequence.IntroPath));
    }

    [RetailFact]
    public void BootPlaysEaLogoThenIntroWithRetailFramingAndDeadlines()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        string? logo = BootMovieSequence.Resolve(disc, BootMovieSequence.EaLogoName);
        string? intro = BootMovieSequence.Resolve(disc, BootMovieSequence.IntroPath);
        Assert.NotNull(logo);
        Assert.NotNull(intro);
        Assert.Equal(771144, new FileInfo(logo!).Length);   // EA_LOGO.FSV
        Assert.Equal(11954388, new FileInfo(intro!).Length); // MOVIES/INTRO.WVE

        var clock = new VirtualClock();
        var sink = new RecordingSink(clock);
        BootMovieReport report = BootMovieSequence.Run(disc, sink, clock);

        // gGameMain.c:237 and 239-240: EA logo mode 4 y 0 (0x140, 0xF0), then "Movies\" + "Intro.wve" mode 4 y 0x18 (0x140, 0xC0).
        Assert.Equal(new[]
        {
            new MovieDrawRequest("Ea_logo.fsv", 4, 0, 0, 0x140, 0xF0),
            new MovieDrawRequest("Movies\\Intro.wve", 4, 0, 0x18, 0x140, 0xC0),
        }, sink.Begins);
        Assert.Equal(2, report.Playbacks.Count);
        Assert.Equal(75, report.Playbacks[0].FramesPresented);   // EA_LOGO.FSV has 75 MDEC chunks
        Assert.Equal(838, report.Playbacks[1].FramesPresented);  // INTRO.WVE has 838 (MdecFrameTests.cs:346)
        Assert.Equal(19, report.Playbacks[0].AudioChunks);   // au00 18 + au01 1
        Assert.Equal(210, report.Playbacks[1].AudioChunks);  // au00 209 + au01 1
        Assert.Equal(WveDemuxResult.Complete, report.Playbacks[0].Result);
        Assert.Equal(WveDemuxResult.Complete, report.Playbacks[1].Result);
        Assert.Equal(75 + 838, sink.Frames.Count);

        // Frame timing: gMovieStreamDemux.c:180-188 waits on the audio clock until
        // func_80086F58(index) and only then presents. The clock is zeroed per gInitMovieAudio call.
        foreach (int draw in new[] { 0, 1 })
        {
            int offset = draw == 0 ? 0 : 75;
            int count = draw == 0 ? 75 : 838;
            for (int i = 0; i < count; i++)
            {
                var presented = sink.Frames[offset + i];
                Assert.Equal(draw, presented.Draw);
                Assert.Equal(unchecked((uint)i << 10), presented.Clock);
                Assert.Equal(320, presented.Frame.Width);
                // EA_LOGO.FSV frames are 320x224 (y 0), INTRO.WVE frames 320x192 (y 0x18, centred).
                Assert.Equal(draw == 0 ? 224 : 192, presented.Frame.Height);
                Assert.Equal(MdecDecodeStatus.Complete, presented.Frame.Status);
            }
        }

        // The frames the player presented for INTRO.WVE match the stored jpsxdec pins (MdecFrameTests.cs:348-361).
        var refs = new Dictionary<int, string[]>();
        foreach (string raw in File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "golden", "mdec-frame.vectors")))
        {
            string[] p = raw.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length > 10 && p[0] == "REF") refs[int.Parse(p[1], CultureInfo.InvariantCulture)] = p;
        }

        foreach (int index in new[] { 0, 100, 400 })
        {
            string[] r = refs[index];
            MdecFrame frame = sink.Frames[75 + index].Frame;
            Assert.Equal(int.Parse(r[3], CultureInfo.InvariantCulture), frame.Width);
            Assert.Equal(int.Parse(r[4], CultureInfo.InvariantCulture), frame.Height);
            Assert.Equal(r[7], Sha(frame.Y));
            Assert.Equal(r[8], Sha(frame.Cb));
            Assert.Equal(r[9], Sha(frame.Cr));
            Assert.Equal(r[10], Sha(frame.Argb));
        }
    }

    [Fact]
    public void SkipPadPollReportsTheCrossBitOnPortZeroOnly()
    {
        // gMovieStreamDemux.c:102-103 polls both ports; the Cross bit 0x80000 (inside the 0x40080000
        // mask) ends the stream at :107-112. Only port 0 carries the launcher's skip key, and the
        // key state is read once per poll, not once per port.
        int asked = 0;
        Func<int, uint> held = BootMovieSequence.SkipPadPoll(() => { asked++; return true; });
        Assert.Equal(0x80000u, held(0));
        Assert.Equal(0u, held(1));
        Assert.Equal(1, asked);
        Func<int, uint> released = BootMovieSequence.SkipPadPoll(() => false);
        Assert.Equal(0u, released(0));
        Assert.Equal(0u, released(1));
        Assert.Equal(0x80000u, BootMovieSequence.SkipPadWord);
    }

    [RetailFact]
    public void SkipPressAbortsTheCurrentBootMovieAndLeavesTheNextOneIntact()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var clock = new VirtualClock();
        var sink = new RecordingSink(clock);
        // A single Cross press at the 20th poll: the demux ends EA_LOGO.FSV (gMovieStreamDemux.c:106-112)
        // because the chunk count is already past four, and gOpenVideoLayer.c:100 clears the flag for
        // the intro's own layer open, so only the running movie is skipped.
        int polled = 0;
        BootMovieReport report = BootMovieSequence.Run(disc, sink, clock,
            BootMovieSequence.SkipPadPoll(() => ++polled == 20));

        Assert.Equal(2, report.Playbacks.Count);
        Assert.Equal(WveDemuxResult.Aborted, report.Playbacks[0].Result);
        Assert.Equal(13, report.Playbacks[0].FramesPresented);
        Assert.Equal(WveDemuxResult.Complete, report.Playbacks[1].Result);
        Assert.Equal(838, report.Playbacks[1].FramesPresented);
        Assert.Equal(13 + 838, sink.Frames.Count);
        // The presented logo frames keep the retail deadline (func_80086F58: index << 10).
        for (int i = 0; i < 13; i++) Assert.Equal(unchecked((uint)i << 10), sink.Frames[i].Clock);
    }

    private static string Sha(int[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 4), values[i]);
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }
}
