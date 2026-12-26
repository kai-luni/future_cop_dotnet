using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// pkg-1229: the complete 20-byte player-gauge template copy and the preservation of
/// <see cref="GaugeEdgeState.Pad11"/>, <see cref="GaugeEdgeState.Pad12"/> and
/// <see cref="GaugeEdgeState.Sound"/> through real player initialization. Retail
/// <c>gInitEntityGauge</c> (<c>func_8005A070</c>, <c>gInitEntityGauge.c:35</c>) copies
/// <c>0x14</c> bytes from <c>D_8009AFA0</c> to state <c>+0x54</c>
/// (<c>tests/host/leaf_century_a_harness.c:790-803</c>, <c>test_8005A070</c>), and
/// <c>gInitHudGauge</c> (<c>func_8005A0C4</c>, <c>gInitHudGauge.c:43-56</c>) then writes the
/// health fields through <c>+0x10</c> only, leaving the trailing three bytes unchanged
/// (<c>tests/host/leaf_extra_harness.c:1109-1125</c>, <c>test_func_8005A0C4</c>). The port's
/// <see cref="GaugeEdgeState.CopyFrom"/> (<c>GaugeEdgeState.cs:74-86</c>) and
/// <see cref="GaugeEdgeState.InitHudGauge"/> (<c>GaugeEdgeState.cs:93-102</c>) carry the same
/// fields; these tests pin the full copy and the tail preservation on the managed record and on
/// the real split-scene player gauges (<c>LevelScene.cs:3569-3570</c>, <c>LevelScene.cs:3624-3625</c>).
/// The C harness's raw destination guard bytes (the <c>0xA5</c> fill around <c>+0x54</c>..<c>+0x67</c>
/// in <c>test_8005A070</c>) are C-only: the managed record is a field bag with no raw
/// surrounding memory to guard.
/// </summary>
public sealed class PlayerGaugeTemplateTailTests
{
    /// <summary>
    /// The patterned C input of <c>test_8005A070</c> (<c>leaf_century_a_harness.c:795</c>):
    /// <c>g_src_blk20[i] = 0x30 + i</c> for <c>i</c> in <c>0..0x13</c>, standing in for the
    /// <c>D_8009AFA0</c> template.
    /// </summary>
    private static byte[] PatternedTemplate()
    {
        var pattern = new byte[GaugeEdgeState.RecordSize];
        for (int i = 0; i < pattern.Length; i++) pattern[i] = (byte)(0x30 + i);
        return pattern;
    }

    /// <summary>
    /// The full <c>0x14</c>-byte copy over a previously used gauge: all four little-endian words,
    /// the state byte and the three distinct tail bytes land, and the input span is left unchanged.
    /// </summary>
    [Fact]
    public void CopyFromTransfersTheWholePatternedRecordOverAPreviouslyUsedGauge()
    {
        // A gauge already used through the production paths, so the copy must overwrite every field.
        var gauge = GaugeEdgeState.FromDefaultTemplate();
        gauge.InitHudGauge(50, 300);
        gauge.SetValue(10);

        byte[] pattern = PatternedTemplate();
        byte[] before = (byte[])pattern.Clone();
        gauge.CopyFrom(pattern);

        Assert.Equal(0x33323130, gauge.Max);   // bytes 30 31 32 33
        Assert.Equal(0x37363534, gauge.Value); // bytes 34 35 36 37
        Assert.Equal(0x3B3A3938, gauge.Unk08); // bytes 38 39 3A 3B
        Assert.Equal(0x3F3E3D3C, gauge.Limit); // bytes 3C 3D 3E 3F
        Assert.Equal(0x40, gauge.State);       // byte at +0x10
        Assert.Equal(0x41, gauge.Pad11);       // byte at +0x11
        Assert.Equal(0x42, gauge.Pad12);       // byte at +0x12
        Assert.Equal(0x43, gauge.Sound);       // byte at +0x13
        Assert.Equal(before, pattern);         // the source template is read-only
    }

    /// <summary>
    /// The C initialization sequence of <c>test_func_8005A0C4</c> (<c>leaf_extra_harness.c:1109-1125</c>)
    /// applied to the copied record: states 2, 1, 0, the negative clamp, limit and scale all match,
    /// and the <c>41 42 43</c> tail survives every init because the last store is the state byte at
    /// <c>+0x10</c> (<c>gInitHudGauge.c:51-56</c>).
    /// </summary>
    [Fact]
    public void InitHudGaugeSequencePreservesTheCopiedTail()
    {
        var gauge = GaugeEdgeState.FromDefaultTemplate();
        gauge.CopyFrom(PatternedTemplate());
        Assert.Equal((0x41, 0x42, 0x43), (gauge.Pad11, gauge.Pad12, gauge.Sound));

        gauge.InitHudGauge(200, 300);
        Assert.Equal(300, gauge.Max);
        Assert.Equal(200, gauge.Value);
        Assert.Equal(100, gauge.Limit);              // divisor / 3
        Assert.Equal(0x600000 / 300, gauge.Unk08);   // scale
        Assert.Equal(2, gauge.State);                // 200 > limit
        Assert.Equal((0x41, 0x42, 0x43), (gauge.Pad11, gauge.Pad12, gauge.Sound));

        gauge.InitHudGauge(100, 300);
        Assert.Equal(100, gauge.Value);
        Assert.Equal(1, gauge.State);                // value == limit, still positive
        Assert.Equal((0x41, 0x42, 0x43), (gauge.Pad11, gauge.Pad12, gauge.Sound));

        gauge.InitHudGauge(-50, 300);
        Assert.Equal(0, gauge.Value);                // negative clamped to 0
        Assert.Equal(300, gauge.Max);
        Assert.Equal(100, gauge.Limit);
        Assert.Equal(0x600000 / 300, gauge.Unk08);
        Assert.Equal(0, gauge.State);                // value == 0
        Assert.Equal((0x41, 0x42, 0x43), (gauge.Pad11, gauge.Pad12, gauge.Sound));
    }

    /// <summary>
    /// The real split-scene player gauges after setup (<see cref="GaugeEdgeCueTests.CreateSplitScene"/>)
    /// and before any cue override: each record carries the disc template's tail bytes
    /// <c>00 14 0E</c> (<c>SLUS_007.39</c> file offset <c>0x8B7A0</c>, <c>D_8009AFA0</c>), its own
    /// player's health, and full-health state 2 at spawn - the two records are independent objects.
    /// </summary>
    [ConftFact]
    public void SplitScenePlayerGaugesCarryTheDiscTailAndEachPlayersOwnHealth()
    {
        var scene = GaugeEdgeCueTests.CreateSplitScene(out _);
        var p1 = scene.PlayerUnit!;
        var p2 = scene.SecondPlayerUnit!;
        var g1 = scene.GetPlayerGauge(0);
        var g2 = scene.GetPlayerGauge(1);

        string exePath = Path.Combine(LevelTerrainTests.FindDisc()!, "SLUS_007.39");
        byte[] exe = File.ReadAllBytes(exePath);
        byte[] disc = exe.AsSpan(GaugeEdgeState.DefaultTemplateFileOffset, GaugeEdgeState.RecordSize).ToArray();
        Assert.Equal((0x00, 0x14, 0x0E), (disc[0x11], disc[0x12], disc[0x13]));

        foreach (var (gauge, unit) in new[] { (g1, p1), (g2, p2) })
        {
            Assert.Equal(disc[0x11], gauge.Pad11);
            Assert.Equal(disc[0x12], gauge.Pad12);
            Assert.Equal(disc[0x13], gauge.Sound);
            Assert.Equal((0x00, 0x14, 0x0E), (gauge.Pad11, gauge.Pad12, gauge.Sound));
            Assert.Equal(unit.Health, gauge.Value);       // each player's own health
            Assert.Equal(unit.MaxHealth, gauge.Max);
            Assert.Equal(2, gauge.State);                 // full at spawn, not partial
        }

        Assert.NotSame(g1, g2);                           // independent records
    }
}
