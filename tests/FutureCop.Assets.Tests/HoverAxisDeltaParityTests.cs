using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Parity of <see cref="MechWalker.AxisDelta"/> with func_800537D0 gBuildHoverMovementVector
/// (src/game/gameplay-ai/gBuildHoverMovementVector.c:38 in future-cop-lapd-ps1), the planar thrust
/// shared by the walker tick (func_80054590) and the hover tick (func_80053A74). The inputs and
/// expected values are the leaf_systems hover fixture (tests/host/leaf_systems_harness.c:1771,
/// marker @leaf 800537D0): the source pair is fieldA0 = 0x10000, fieldA8 = 0x20000 (16.16).
/// Every expected value is taken from that C suite or derived by hand from the C; none is taken
/// from the port's own output.
/// Exclusion: func_80053730 gUpdateTwoPlayerSeparation runs last in the C and is a no-op with one
/// player. It is not ported here and is not covered by these tests.
/// </summary>
public class HoverAxisDeltaParityTests
{
    private static MechBody Fixture() => new() { AxisX = 0x10000, AxisZ = 0x20000 };

    private static (int X, int Y, int Z) Run(int speed, int lane, int direction)
    {
        var delta = new[] { 7, 11, 9 };
        MechWalker.AxisDelta(Fixture(), speed, lane, delta, direction);
        return (delta[0], delta[1], delta[2]);
    }

    [Theory]
    [InlineData(0, 0, 0, 0, 0)]          // zero magnitude clears both words (:50-53 C suite)
    [InlineData(0x8000, 0, 0, 0x8000, 0x10000)]    // plain 16.16 scaling, direction 0 leaves the pair
    [InlineData(0x8000, 1, 0, 0x10000, -0x8000)]    // lane != 0: (A8, -A0)
    [InlineData(0x200, 0, 1, 1086, 362)]            // direction 1: (A0+A8, A8-A0) = (3.0, 1.0)
    [InlineData(0x200, 0, 2, -362, 1086)]           // direction 2 mirrors it to (-1.0, 3.0)
    [InlineData(-0x200, 0, 1, 362, -1086)]          // negative magnitude, direction 1: (A0-A8, A8+A0)
    [InlineData(-0x200, 0, 2, -1086, -362)]         // negative magnitude, direction 2 mirrors it
    [InlineData(0x10000, 1, 1, 0x20000, -0x10000)]  // lane set ignores direction (rotation wins)
    public void LeafHoverFixtureIsReproduced(int speed, int lane, int direction, int x, int z)
    {
        Assert.Equal((x, 11, z), Run(speed, lane, direction));
    }

    [Fact]
    public void DiagonalMagnitudeIsScaledBy181Over256()
    {
        // 0x200 * 181 = 0x16A00, (0x16A00) >> 8 = 362; 362 * 3.0 = 1086 and 362 * 1.0 = 362.
        Assert.Equal(362, (0x200 * 181) >> 8);
        Assert.Equal((362 * 3, 362), (Run(0x200, 0, 1).X, Run(0x200, 0, 1).Z));
    }

    [Fact]
    public void NegativeMagnitudeRoundsTowardZero()
    {
        // gBuildHoverMovementVector.c:59-64: a1 < 0 adds 0xFF before the >> 8, so -0x201 * 181 =
        // -92853 becomes -92598 >> 8 = -362 (toward zero). Without the fix-up the arithmetic shift
        // gives -363 and both components would be 363 / -1089.
        Assert.Equal(-362, (-0x201 * 181 + 0xFF) >> 8);
        Assert.Equal((362, -1086), (Run(-0x201, 0, 1).X, Run(-0x201, 0, 1).Z));
        // Mirrored by direction 2.
        Assert.Equal((-1086, -362), (Run(-0x201, 0, 2).X, Run(-0x201, 0, 2).Z));
    }
}
