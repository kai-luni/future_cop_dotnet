using FutureCop.Assets;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 165: the PS1 portrait panel. Retail decodes streamed CANM frames with the default VLC tables
/// (func_80089A88 with D_8009C560, gDecodeMdecFrameToVram func_800861E4 mode 0), uploads them to
/// VRAM (0x3C0, 0x1CC) (func_80029748 -> func_8001BBEC), and gEmitHudPanelSprite (func_800485AC,
/// gEmitHudPanelSprite.c:60-122, @leaf 800485AC in tests/host/leaf_engage_harness.c:457-529) draws
/// that rectangle as an opaque SPRT 0x64 at (0xF4, 0xB2) through tpage 0x11F.
/// </summary>
/// <remarks>
/// This pins the decode, the upload and the compositor. Live playback (CANM queueing, the 30-tick frame
/// timing of func_80029748 and the gHudMode2 caller gate) is pinned by todo 167 in
/// <see cref="PortraitPlaybackTests"/>.
/// </remarks>
public sealed class PortraitPanelTests
{
    private const byte Sentinel = 0x5A;

    private static string Disc(string relative) =>
        Path.Combine(Environment.GetEnvironmentVariable("FC_RETAIL_DISC") ?? "build/disc/files", relative);

    private static CanmPortraitBank FirstBank() =>
        CanmPortraitBank.FindAll(File.ReadAllBytes(Disc("CW/M2C.MIS")))[0];

    private static byte[] SentinelFrame()
    {
        var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
        Array.Fill(rgb, Sentinel);
        return rgb;
    }

    [RetailFact]
    public void EveryRetailCanmFrame_DecodesCompletelyWithTheDefaultTables()
    {
        var table = WveVlcTable.BuildDefault();
        int banks = 0, frames = 0;
        foreach (var path in Directory.GetFiles(Disc("CW"), "*.MIS"))
        {
            foreach (var bank in CanmPortraitBank.FindAll(File.ReadAllBytes(path)))
            {
                banks++;
                for (int i = 0; i < bank.FrameCount; i++, frames++)
                {
                    var frame = bank.DecodeFrame(i, table);
                    Assert.Equal((64, 48), (frame.Width, frame.Height));
                    Assert.Equal(MdecDecodeStatus.Complete, frame.Status);
                    Assert.Equal(4 * 3 * 6, frame.BlocksDecoded);
                }
            }
        }
        // Nine Crime War missions carry 8..50 CANM chunks each (166 in total).
        Assert.Equal(166, banks);
        Assert.True(frames > banks);
        foreach (var path in Directory.GetFiles(Disc("PA"), "*.MIS"))
            Assert.Empty(CanmPortraitBank.FindAll(File.ReadAllBytes(path)));
    }

    [RetailFact]
    public void SoloPanel_ShowsTheUploadedFrame_InsideTheRetailRectangleOnly()
    {
        var bank = FirstBank();
        var vram = new Vram();
        bank.UploadFrame(vram, 0, WveVlcTable.BuildDefault());
        var decoded = bank.DecodeFrame(0, WveVlcTable.BuildDefault());

        var rgb = SentinelFrame();
        InGameHud.PaintPanelSprite(rgb, vram, subScreen: 0, playerCount: 1, frameSwitch: true, streamPreempted: false);

        int distinct = 0;
        var seen = new HashSet<int>();
        for (int y = 0; y < LevelScene.Height; y++)
            for (int x = 0; x < LevelScene.Width; x++)
            {
                int o = (y * LevelScene.Width + x) * 3;
                bool inside = x >= 0xF4 && x < 0xF4 + 0x40 && y >= 0xB2 && y < 0xB2 + 0x30;
                if (!inside)
                {
                    Assert.True(rgb[o] == Sentinel && rgb[o + 1] == Sentinel && rgb[o + 2] == Sentinel, $"({x},{y}) changed");
                    continue;
                }
                int argb = decoded.Argb[(y - 0xB2) * 64 + (x - 0xF4)];
                Assert.Equal(Expand5((argb >> 16) & 0xFF), rgb[o]);
                Assert.Equal(Expand5((argb >> 8) & 0xFF), rgb[o + 1]);
                Assert.Equal(Expand5(argb & 0xFF), rgb[o + 2]);
                if (seen.Add((rgb[o] << 16) | (rgb[o + 1] << 8) | rgb[o + 2])) distinct++;
            }
        Assert.True(distinct > 100, $"only {distinct} colours: not a picture");
    }

    [RetailFact]
    public void FrameSwitchOff_OrStreamPreempted_LeavesThePanelUntouched()
    {
        var vram = new Vram();
        FirstBank().UploadFrame(vram, 0, WveVlcTable.BuildDefault());
        foreach (var (frameSwitch, preempted) in new[] { (false, false), (true, true), (false, true) })
        {
            var rgb = SentinelFrame();
            InGameHud.PaintPanelSprite(rgb, vram, 0, 1, frameSwitch, preempted);
            Assert.All(rgb, b => Assert.Equal(Sentinel, b));
        }
    }

    [RetailFact]
    public void SplitScreen_DrawsHalfTheFrame_PerSubScreen()
    {
        var vram = new Vram();
        FirstBank().UploadFrame(vram, 0, WveVlcTable.BuildDefault());
        // gEmitHudPanelSprite.c:76-79,107-116: width 0x20, x = (sub == 0) << 7, u = 0x20 for sub 1.
        foreach (var (sub, x0, u0) in new[] { (0, 0x80, 0), (1, 0, 0x20) })
        {
            var rgb = SentinelFrame();
            InGameHud.PaintPanelSprite(rgb, vram, sub, playerCount: 2, frameSwitch: true, streamPreempted: false);
            for (int y = 0; y < LevelScene.Height; y++)
                for (int x = 0; x < LevelScene.Width; x++)
                {
                    int o = (y * LevelScene.Width + x) * 3;
                    bool inside = x >= x0 && x < x0 + 0x20 && y >= 0xB2 && y < 0xB2 + 0x30;
                    if (!inside) { Assert.Equal(Sentinel, rgb[o]); continue; }
                    var (r, g, b, _) = vram.SampleRgb(InGameHud.PanelTpage, 0, u0 + x - x0, 0xCC + y - 0xB2);
                    Assert.Equal((r, g, b), (rgb[o], rgb[o + 1], rgb[o + 2]));
                }
        }
    }

    /// <summary>MDEC 15-bit output keeps the top five bits; the GPU shows them widened.</summary>
    private static byte Expand5(int c8)
    {
        int c5 = c8 >> 3;
        return (byte)((c5 << 3) | (c5 >> 2));
    }
}
