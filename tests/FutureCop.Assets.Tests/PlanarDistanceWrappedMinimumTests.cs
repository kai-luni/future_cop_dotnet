using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 356: the signed-word boundary of func_8001A750 gApproximateDistanceXzHalfMin
/// (<see cref="EnemyMath.ApproxDistanceXz"/>, src/FutureCop.Game/EnemyMath.cs:44-53) against the
/// original routine, kept separate from the three-axis <see cref="EnemyMath.ApproxVectorLength"/>
/// norm and the projectile leash tests.
/// <para>
/// Oracle: the unchanged decomp unit src/game/utilities/gApproximateDistanceXzHalfMin.c:41-52
/// (reference b0b3084dbdc67f316ce746b6da90429d120397e7) and the verbatim 23 instruction words of
/// the retail routine, extracted from SLUS_007.39 (589824 bytes) at file offset 0xAF50
/// (vaddr 0x8001A750) and executed unmodified under qemu-mipsel with the tests/host toolchain.
/// Both agree on every expectation below. The retail words use wrapping subu for the
/// subtraction and the negation, then addu, subu, sra 31, and, addu, sra 1 and a final subu in
/// the return delay slot; the minimum mask derives from the sign of the difference
/// (gApproximateDistanceXzHalfMin.c:50-51), not from a comparison of the two operands, so a
/// Math.Min replacement is not equivalent at the minimum word.
/// </para>
/// <para>
/// The eight portable calls transfer tests/host/leaf_a1_harness.c:154-173 (t_triangles) and
/// tests/portable/a1-a2.v1.json:220-227: ignored Y, odd minimum, symmetric order and pointer
/// aliasing. The boundary cases are machine-word results of the wrapping sequence, not portable
/// signed-C overflow assumptions: with the other point at zero, (dx,dz) = (INT_MIN,0) returns
/// -1073741824 while (0,INT_MIN) returns -2147483648, in both argument orders, and the routine
/// preserves its inputs. No shipped map is claimed to reach the boundary.
/// </para>
/// </summary>
public sealed class PlanarDistanceWrappedMinimumTests
{
    // ---- the eight portable calls (leaf_a1_harness.c:160-172, a1-a2.v1.json:220-227) --------

    [Theory]
    [InlineData(new[] { 0, 0, 0 }, new[] { 3, 1000, 4 }, 6)]        // "3,4 -> 7-1", y ignored
    [InlineData(new[] { 0, 0, 0 }, new[] { 10, 1000, 0 }, 10)]      // "axis x"
    [InlineData(new[] { 0, 0, 0 }, new[] { 0, 1000, -10 }, 10)]     // "axis -z"
    [InlineData(new[] { 0, 0, 0 }, new[] { -10, 1000, 10 }, 15)]    // "diagonal 20-5"
    [InlineData(new[] { 0, 0, 0 }, new[] { 1, 1000, 1 }, 2)]        // "min/2 floors 1->0" (odd minimum)
    [InlineData(new[] { 100, 0, -50 }, new[] { 40, 1000, 30 }, 110)] // "60,80 -> 140-30"
    [InlineData(new[] { 40, 1000, 30 }, new[] { 100, 0, -50 }, 110)] // "symmetric"
    public void ApproxDistanceXz_TransfersTheEightPortableCalls(int[] a, int[] b, int expected)
    {
        int[] before = (int[])a.Clone(), otherBefore = (int[])b.Clone();
        Assert.Equal(expected, EnemyMath.ApproxDistanceXz(a, b));
        Assert.Equal(before, a);                                     // inputs preserved
        Assert.Equal(otherBefore, b);
    }

    [Fact]
    public void ApproxDistanceXz_AliasingReturnsZeroAndPreservesTheArray()
    {
        // leaf_a1_harness.c:172, a1-a2.v1.json:227 "same pointer": (a, a) returns 0.
        int[] a = { 100, 0, -50 };
        Assert.Equal(0, EnemyMath.ApproxDistanceXz(a, a));
        Assert.Equal(new[] { 100, 0, -50 }, a);
    }

    // ---- the signed-word boundary (retail words at SLUS_007.39 offset 0xAF50) -----------------

    [Fact]
    public void ApproxDistanceXz_MinimumWordXReturnsNegativeQuarterWordInBothOrders()
    {
        // Wrapping subu gives x = INT_MIN; negu wraps it back to INT_MIN; the mask
        // ((d >> 31) & d) + z with d = x - z = INT_MIN and z = 0 yields min = INT_MIN, so the
        // result is sum - (min >> 1) = INT_MIN - (-1073741824) = -1073741824. Math.Min(x, z)
        // happens to agree on this vector; the Z vector below is the one that separates them.
        int[] atMin = { int.MinValue, 0, 0 };
        int[] zero = { 0, 0, 0 };
        Assert.Equal(-1073741824, EnemyMath.ApproxDistanceXz(atMin, zero));
        Assert.Equal(-1073741824, EnemyMath.ApproxDistanceXz(zero, atMin));
        Assert.Equal(new[] { int.MinValue, 0, 0 }, atMin);           // inputs preserved
        Assert.Equal(new[] { 0, 0, 0 }, zero);
    }

    [Fact]
    public void ApproxDistanceXz_MinimumWordZReturnsTheMinimumWordInBothOrders()
    {
        // z = INT_MIN wraps through negu unchanged; d = x - z = 0 - INT_MIN wraps to INT_MIN,
        // so the mask ((d >> 31) & d) + z = INT_MIN + INT_MIN wraps to 0 and the result is
        // sum - 0 = INT_MIN = -2147483648. A Math.Min replacement returns min = INT_MIN and
        // with it -1073741824, so this vector fails under that mutant.
        int[] atMin = { 0, 0, int.MinValue };
        int[] zero = { 0, 0, 0 };
        Assert.Equal(int.MinValue, EnemyMath.ApproxDistanceXz(atMin, zero));
        Assert.Equal(int.MinValue, EnemyMath.ApproxDistanceXz(zero, atMin));
        Assert.Equal(new[] { 0, 0, int.MinValue }, atMin);           // inputs preserved
        Assert.Equal(new[] { 0, 0, 0 }, zero);
    }
}
