using FutureCop.Assets;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public class TilePatternTests
{
    // Independent reference implementation of gBuildTilePattern (func_800654F8)
    // directly from src/game/gpu-2d-hud/gBuildTilePattern.c.
    private static byte[] ExpectedPattern(uint input, byte[] source, int frameTime)
    {
        var dst = new byte[256];
        Array.Fill(dst, (byte)0xAA);
        return ExpectedPatternInto(input, dst, source, frameTime);
    }

    private static byte[] ExpectedPatternInto(uint input, byte[] dst, byte[] source, int frameTime)
    {
        uint top = input >> 28;
        if (top == 0)
        {
            int n = (int)((input >> 16) & 15);
            int step = 0x100 << n;
            int mode = (int)((input >> 24) & 15);
            int shift = (int)(((input >> 20) & 15) + 8);
            int phase = (int)((input >> 8) & 255);
            int baseAngle = unchecked(frameTime * (int)(input & 255));
            int mask = (0x1000 << n) - 1;
            int outIdx = 0;
            for (int y = step * 15; y >= 0; y -= step)
            {
                int row = mode == 0 ? 0 : y;
                for (int x = step * 15; x >= 0; x -= step)
                {
                    int a = (baseAngle + x + row) & mask;
                    int value = a < 0x1000 ? RetailAngles.SineLookup(a) >> shift : 0;
                    value += phase;
                    if (value < 0) value = 0;
                    else if (value > 255) value = 255;
                    dst[outIdx++] = (byte)value;
                }
            }
        }
        else if (top == 1)
        {
            int baseVal = ((int)((input >> 8) & 0xFF)) << (int)(input & 0xFF);
            int sh = (int)(input & 0xFF);
            for (int i = 0; i < 256; i++)
            {
                int v = source[i];
                int p = source[i + 0x100];
                if (p < v) v = 2 * p - v;
                dst[i] = (byte)((baseVal + v) >> sh);
            }
        }
        return dst;
    }

    [Theory]
    [InlineData(0x00006401u, 0x200)]  // mode=0 flat rows, n=0, shift=+8, phase=100, speed=1
    [InlineData(0x0101F000u, 0)]      // mode=1 2D, n=1, shift=+8, phase=240, speed=0
    [InlineData(0x01128003u, 17)]     // mode=1 2D, n=2, shift=+9, phase=128, speed=3
    [InlineData(0x01234005u, -10)]    // mode=1 2D, n=3, shift=+10, phase=64, speed=5, negative frameTime
    [InlineData(0x01000A01u, 0)]      // mode=1 2D, n=0, shift=+8, phase=10, speed=1 (negative sine clamps to 0)
    public void Mode0_MatchesCFormulaAcrossParameters(uint input, int frameTime)
    {
        var actual = new byte[256];
        Array.Fill(actual, (byte)0xAA);
        var source = new byte[0x200];

        TilePattern.BuildTilePattern(input, actual, source, frameTime);
        var expected = ExpectedPattern(input, source, frameTime);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Mode0_LeafSceneHarnessCommands_MatchRealSineAndFlattenedRows()
    {
        var actual = new byte[256];
        var source = new byte[0x200];

        // leaf_scene_harness.c:1145-1150 (with real gSineLookup D_8009A234)
        Array.Fill(actual, (byte)0xAA);
        TilePattern.BuildTilePattern(0x00006401u, actual, source, 0x200);
        Assert.Equal(ExpectedPattern(0x00006401u, source, 0x200), actual);
        // mode=0 repeats row 0 across all 16 rows
        for (int r = 1; r < 16; r++)
            Assert.Equal(actual[..16], actual[(r * 16)..((r + 1) * 16)]);

        // leaf_scene_harness.c:1153-1156: at cell 247, masked angle is 0x1000 -> skips sine lookup -> phase 240
        TilePattern.BuildTilePattern(0x0101F000u, actual, source, 0);
        Assert.Equal(ExpectedPattern(0x0101F000u, source, 0), actual);
        Assert.Equal(240, actual[247]);
    }

    [Fact]
    public void Mode0_Respects0x1000SineBoundaryAnd0To255Clamp()
    {
        var actual = new byte[256];
        var source = new byte[0x200];

        // n=1 => step=0x200, mask=0x1FFF, mode=0 (flat rows), shift=+8, phase=200, speed=1.
        // At frameTime = 0x1000 - 1 - 0x200*15: cell 0 has x=0x1E00 => a = (0x1000-1) & 0x1FFF = 0x0FFF (< 0x1000, samples sine).
        // Wait: instead choose base = 0x0FFF - 0x1E00 = -0x0E01 so x=0x1E00 gives a=0x0FFF, while at base=0x1000-0x1E00 x=0x1E00 gives a=0x1000.
        // Even simpler: mode=0, n=1, speed=1, phase=200, shift=+8 => input = 0x0001C801u.
        // Cell 15 has x = 0, so a = frameTime & 0x1FFF.
        const uint cmd = 0x0001C801u;
        TilePattern.BuildTilePattern(cmd, actual, source, 0x0FFF);
        int at0FFF = (RetailAngles.SineLookup(0x0FFF) >> 8) + 200;
        Assert.Equal((byte)Math.Clamp(at0FFF, 0, 255), actual[15]);

        TilePattern.BuildTilePattern(cmd, actual, source, 0x1000);
        Assert.Equal((byte)200, actual[15]); // a == 0x1000 skips sine lookup -> phase only

        TilePattern.BuildTilePattern(cmd, actual, source, 0x1FFF);
        Assert.Equal((byte)200, actual[15]); // a == 0x1FFF skips sine lookup -> phase only

        // Clamp to 0..255: phase=10 with negative sine clamps to 0; phase=240 with positive sine clamps to 255.
        TilePattern.BuildTilePattern(0x01000A00u, actual, source, 0);
        Assert.Contains((byte)0, actual);
        TilePattern.BuildTilePattern(0x0100F000u, actual, source, 0);
        Assert.Contains((byte)255, actual);
    }

    [Theory]
    [InlineData(0x10002801u)] // base=40, sh=1 (leaf_scene_harness.c:1158-1169)
    [InlineData(0x10002002u)] // base=32, sh=2
    [InlineData(0x1000F000u)] // base=240, sh=0 (byte wrap)
    public void Mode1_MatchesCFormulaAndLeafSceneHarness(uint input)
    {
        var source = new byte[0x200];
        for (int i = 0; i < 0x100; i++)
        {
            source[i] = (byte)((i * 37 + 13) & 0xFF);
            source[i + 0x100] = (byte)((i * 53 + 7) & 0xFF);
        }
        // Pin the exact values from leaf_scene_harness.c:1159-1163 at indices 0..3 and 255.
        source[0] = 100; source[0x100] = 60;
        source[1] = 50;  source[0x101] = 80;
        source[2] = 200; source[0x102] = 150;
        source[3] = 30;  source[0x103] = 30;
        source[255] = 120; source[0x1FF] = 100;

        var actual = new byte[256];
        TilePattern.BuildTilePattern(input, actual, source, 0);
        var expected = ExpectedPattern(input, source, 0);
        Assert.Equal(expected, actual);

        if (input == 0x10002801u)
        {
            Assert.Equal(50, actual[0]);
            Assert.Equal(65, actual[1]);
            Assert.Equal(90, actual[2]);
            Assert.Equal(55, actual[3]);
            Assert.Equal(80, actual[255]);
        }
    }

    [Fact]
    public void UnknownTopNibble_LeavesDestinationUntouched()
    {
        var actual = new byte[256];
        Array.Fill(actual, (byte)0x5A);
        var source = new byte[0x200];

        TilePattern.BuildTilePattern(0x20000000u, actual, source, 123);

        Assert.All(actual, b => Assert.Equal((byte)0x5A, b));
    }

    [Fact]
    public void ProductionLevelScene_FillsRampFromTileDefinitions()
    {
        string? mission = LevelSceneRetirementTests.FindMission();
        if (mission == null) return;

        var scene = new LevelScene(mission);
        Assert.True(scene.Map.TileDefinitions.Count > 0, "expected retail mission to ship SLFX tile definitions");
        Assert.Contains(scene.Ramp, b => b != 0x80);

        // Advancing frame time and rendering exercises the per-region tileset-change rebuild in Render().
        scene.Render(new LevelCamera());
        var atZero = (byte[])scene.Ramp.Clone();
        for (int i = 0; i < 64; i++) scene.AdvanceDrawFrame();
        scene.Render(new LevelCamera());
        Assert.NotEqual(atZero, scene.Ramp);
    }
}
