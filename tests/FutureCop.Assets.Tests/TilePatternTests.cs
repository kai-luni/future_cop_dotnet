using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>Skips tests that need CW/M2C.MIS when that mission is absent.</summary>
public sealed class M2cFactAttribute : FactAttribute
{
    public M2cFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL") != "1" &&
            TilePatternTests.FindM2cMission() is null)
            Skip = "Retail mission CW/M2C.MIS is absent.";
    }
}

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
    public void StepMapTileAnimations_MatchesCCounterLoop()
    {
        // Independent model of the D_800A2730 half of gStepMapTileAnimations.c, drawn from a
        // fixed list of func_80019668 results so the draw order is visible.
        static byte[] Expected(byte[] state, int dt, uint[] draws, out int used)
        {
            var table = (byte[])state.Clone();
            used = 0;
            if (table[0x201] == 0) return table;
            int sum = dt + table[0x200];
            int step = sum / 4;                       // C division: truncates toward zero
            table[0x200] = (byte)(step & 3);          // the low bits of the step, as the C stores them
            for (int i = 0; i < 0x100; i++)
            {
                int v = table[i] - step;
                if (v < 0)
                {
                    v = (int)(draws[used++] & 0x3F) + 0x40;
                    table[i + 0x100] = (byte)v;
                    v <<= 1;
                }
                table[i] = (byte)v;
            }
            return table;
        }

        // Flag clear (D_800A2931 == 0): the retail branch is skipped entirely, no draw is made.
        var idle = new byte[0x202];
        int draws = 0;
        TilePattern.StepMapTileAnimations(idle, 5, () => { draws++; return 0; });
        Assert.Equal(0, draws);
        Assert.All(idle, b => Assert.Equal(0, b));

        // gInitMapTables zeroes the table; the first frame of five ticks steps by one, so every
        // counter underflows and takes a random reload (the retail frame delta, RetailClock.TicksPerFrame).
        var state = new byte[0x202];
        state[0x201] = 1;
        var rng = new uint[0x400];
        for (int i = 0; i < rng.Length; i++) rng[i] = 0x5A000000u | (uint)unchecked(0x3F - i);
        int cursor = 0;
        uint Next() => rng[cursor++];
        TilePattern.StepMapTileAnimations(state, 5, Next);
        var zeroed = new byte[0x202];
        zeroed[0x201] = 1;
        var expected = Expected(zeroed, 5, rng, out int used);
        Assert.Equal(0x100, used);
        Assert.Equal(0x100, cursor);
        Assert.Equal(1, state[0x200]);
        Assert.Equal(expected, state);
        Assert.Equal((byte)0xFE, state[0]);           // (0x3F + 0x40) << 1
        Assert.Equal((byte)0x7F, state[0x100]);
        Assert.Equal((byte)0x80, state[0xFF]);       // (0x00 + 0x40) << 1
        Assert.Equal((byte)0x40, state[0x1FF]);

        // Second frame: no underflow, every counter drops by one, no draw is made.
        TilePattern.StepMapTileAnimations(state, 5, () => { cursor++; return 0; });
        Assert.Equal(0x100, cursor);
        Assert.Equal(1, state[0x200]);
        for (int i = 0; i < 0x100; i++) Assert.Equal((byte)(expected[i] - 1), state[i]);
        Assert.Equal(expected[0x100..], state[0x100..]);

        // A forced underflow on counter 5 only: the reload plane keeps the value, the counter doubles it.
        state[5] = 0;
        state[6] = 1;
        state[0x200] = 1;                            // (5 + 1) / 4 = 1
        TilePattern.StepMapTileAnimations(state, 5, Next);
        Assert.Equal(0x101, cursor);
        Assert.Equal((byte)0x7F, state[0x105]);      // rng[0x100] & 0x3F = 0x3F
        Assert.Equal((byte)0xFE, state[5]);
        Assert.Equal(0, state[6]);

        // The stored byte is the step's low bits, not the remainder of the sum.
        var fresh = new byte[0x202];
        fresh[0x201] = 1;
        Array.Fill(fresh, (byte)0xFF, 0, 0x100);
        fresh[0x200] = 3;
        TilePattern.StepMapTileAnimations(fresh, 4, Next);
        Assert.Equal(0x101, cursor);
        Assert.Equal(1, fresh[0x200]);               // (4 + 3) / 4 = 1, stored as 1 & 3, not 3
        Assert.All(fresh[..0x100], b => Assert.Equal((byte)0xFE, b));
    }

    [Fact]
    public void StepMapTileAnimations_WithScTaList_StepsEntriesBeforeCounterHalf()
    {
        var src = new byte[4 * 6];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(src.AsSpan(2 * 6), 0x1234);
        var dst = new byte[6];
        var entry = new ScTaAnimationEntry(4, 0, 3, 0, 10, 0, src, 0, dst, 0);
        var list = new ScTaMapTileAnimationList();
        list.Prepend(new ScTaAnimationChunk(1, 0, 0, new[] { entry }));

        var state = new byte[0x202];
        state[0x201] = 1;
        // First draw (2) goes to type-3 ScTA entry (2 % 4 = 2); next 256 draws go to D_800A2730.
        uint[] draws = Enumerable.Repeat(0x15u, 0x101).Prepend(2u).ToArray();
        int cursor = 0;

        TilePattern.StepMapTileAnimations(list, state, 5, () => draws[cursor++]);

        Assert.Equal(2, entry.Cur);
        Assert.Equal((ushort)0x1234, entry.DestinationWord(0));
        Assert.Equal(0x101, cursor);
        Assert.Equal((byte)0x55, state[0x100]); // (0x15 & 0x3F) + 0x40
    }

    internal static string? FindM2cMission()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc is null ? null : Path.Combine(disc, "CW", "M2C.MIS");
        return path is not null && File.Exists(path) ? path : null;
    }

    [M2cFact]
    public void ProductionLevelScene_Mode1Mission_RampFollowsTheSteppedCounterTable()
    {
        string? mission = FindM2cMission();
        Assert.True(mission != null, "retail mission CW/M2C.MIS is absent (FC_REQUIRE_RETAIL=1)");

        var scene = new LevelScene(mission);
        // M2C.MIS ships the mode-1 definition 0x10009102, which latches D_800A2931 at parse.
        Assert.Equal(1, scene.Map.TileDefinitions.SlfxFlag);
        Assert.Contains(Enumerable.Range(0, scene.Map.TileDefinitions.Count),
            i => (scene.Map.TileDefinitions.Value(i) >> 28) == 1);

        // The ramp the spawn view leaves behind is the one built for the last tileset change of the
        // frame; M2C ships a single definition, the mode-1 one.
        scene.Render(new LevelCamera());
        int lastTileSet = scene.DrawnSections.Select(id => scene.Map.Section(id)!.TileSet).Last(t => t != -1);
        Assert.Equal(1u, scene.Map.TileDefinitions.Value(lastTileSet) >> 28);
        // gInitMapTables zeroes D_800A2730, so before the first tick the blend is the flat
        // base >> shift (0x10009102: 0x91 << 2 >> 2).
        Assert.All(scene.Ramp, b => Assert.Equal((byte)0x91, b));

        // Every frame is one retail gFrameDelta of five ticks. The first tick reloads all 256
        // counters at twice their reload value, which gBuildTilePattern mirrors back to 0, so the
        // ramp only leaves the flat value once counters have counted past their reload values and
        // the random phases diverge.
        int frames = 0;
        for (; frames < 400; frames++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
            scene.Render(new LevelCamera());
            if (scene.Ramp.Distinct().Count() >= 8) break;
        }
        Assert.True(frames < 400, "the mode-1 ramp never left the flat base >> shift value");
        var varied = (byte[])scene.Ramp.Clone();

        // With the phases spread out the ramp keeps moving; one ramp byte only changes every
        // fourth count (shift 2), so allow a few frames for the next difference.
        bool moved = false;
        for (int more = 0; more < 8 && !moved; more++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
            scene.Render(new LevelCamera());
            moved = !scene.Ramp.SequenceEqual(varied);
        }
        Assert.True(moved, "the mode-1 ramp stopped moving");
    }

    [ConftFact]
    public void ProductionLevelScene_FillsRampFromTileDefinitions()
    {
        string? mission = LevelSceneRetirementTests.FindMission();
        Assert.True(mission != null, "retail mission PA/CONFT.MIS is absent (FC_REQUIRE_RETAIL=1)");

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
