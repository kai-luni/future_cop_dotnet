using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

// Inputs and expectations from tests/host/leaf_more_harness.c:test_vectors, marker @leaf 8001AD20.
public class CrossProductQ16ParityTests
{
    private const int Q16 = 1 << 16;
    private const int Fill = unchecked((int)0xa5a5a5a5);

    private static int[] FixtureA => new[] { 2 * Q16, -3 * Q16, 4 * Q16 };
    private static int[] FixtureB => new[] { -Q16, 5 * Q16, 2 * Q16 };

    // func_8001AD20 gCrossProductQ16(a, b, out): b[2]*a[1] - b[1]*a[2], b[0]*a[2] - b[2]*a[0],
    // b[1]*a[0] - b[0]*a[1], each product (hi << 16) | (lo >> 16).
    [Fact]
    public void CrossProductMatchesTheLeafFixture()
    {
        int[] out4 = { Fill, Fill, Fill, Fill };
        MechMath.Cross(FixtureA, FixtureB, out4);
        Assert.Equal(-26 * Q16, out4[0]);
        Assert.Equal(-8 * Q16, out4[1]);
        Assert.Equal(7 * Q16, out4[2]);
    }

    [Fact]
    public void ParallelVectorsWriteThreeZerosAndKeepTheGuardWord()
    {
        int[] out4 = { Fill, Fill, Fill, Fill };
        MechMath.Cross(FixtureA, FixtureA, out4);
        Assert.Equal(new[] { 0, 0, 0 }, out4.Take(3).ToArray());
        Assert.Equal(Fill, out4[3]);
    }

    [Fact]
    public void OutputStopsAfterTheThirdWord()
    {
        int[] out4 = { Fill, Fill, Fill, Fill };
        MechMath.Cross(FixtureB, FixtureA, out4);
        Assert.Equal(Fill, out4[3]);
    }

    // Retail load/store order: out[0] is stored before b[0]/a[0] are read for the second and third
    // products, so an output that aliases a makes those products see the stored out[0]. Only that
    // order is pinned here; the aliased y/z words are not a value contract (no retail caller
    // aliases, and the C harness has no aliasing case).
    [Fact]
    public void AliasedOutputIsStoredBeforeTheLaterLoads()
    {
        int[] a = FixtureA, b = FixtureB;
        int[] fresh = new int[3];
        MechMath.Cross(a, b, fresh);

        int[] aliased = FixtureA;
        MechMath.Cross(aliased, b, aliased);
        Assert.Equal(fresh[0], aliased[0]);
        Assert.NotEqual(fresh[1], aliased[1]);
        Assert.NotEqual(fresh[2], aliased[2]);
    }
}
