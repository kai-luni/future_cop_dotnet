using FutureCop.Game;
using FutureCop.Assets;
using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

// Inputs and expectations from tests/host/leaf_more_harness.c:test_vectors (PS1 0a82cd1).
public class FixedPointLeafParityTests
{
    private const int Q16 = 1 << 16;

    [Theory]
    [InlineData(-3 * Q16, 4 * Q16, 12 * Q16, 169 * Q16, 25 * Q16)]
    [InlineData(200, -200, 200, 0, 0)]
    public void SquaredLengthsTruncateEachProduct(int x, int y, int z, int expected3, int expected2)
    {
        Assert.Equal(expected3, MechMath.SumSquares3(x, y, z));
        Assert.Equal(expected2, MechMath.SumSquares2(x, y));
    }

    [Theory]
    [InlineData(-Q16, 5 * Q16, 2 * Q16, -9 * Q16)]
    [InlineData(0, 0, 0, 0)]
    public void SignedDotProduct(int x, int y, int z, int expected) =>
        Assert.Equal(expected, MechMath.Dot(2 * Q16, -3 * Q16, 4 * Q16, x, y, z));

    // func_8001AB00 gVectorDot: derived from extracting bits 16..47 of each signed product.
    // The products 0x8000, 0x8000, -1 extract to 0, 0, -1 before addition.
    [Fact]
    public void FractionalDotProductExtractsEachSignedProduct() =>
        Assert.Equal(-1, MechMath.Dot(1, 1, -1, 32768, 32768, 1));

    // func_800187C8 gIntegerRoot: the 15 sqrt-q8 cases of tests/portable/a1-a2.v1.json. The root is
    // a Q8 square root of the unsigned 32-bit input, so 2 -> 362 and 0xFFFFFFFF saturates at 0xFFFFFF.
    [Theory]
    [InlineData(0L, 0u)]
    [InlineData(1L, 256u)]
    [InlineData(2L, 362u)]
    [InlineData(3L, 443u)]
    [InlineData(4L, 512u)]
    [InlineData(100L, 2560u)]
    [InlineData(255L, 4087u)]
    [InlineData(256L, 4096u)]
    [InlineData(65535L, 65535u)]
    [InlineData(65536L, 65536u)]
    [InlineData(1000000L, 256000u)]
    [InlineData(2147483647L, 11863283u)]
    [InlineData(2147483648L, 11863283u)]
    [InlineData(4294967294L, 16777215u)]
    [InlineData(4294967295L, 16777215u)]
    public void IntegerRootMatchesThePortableQ8Cases(long value, uint expected) =>
        Assert.Equal(expected, MechMath.IntegerRoot((uint)value));

    // func_8001A074: all eight cases from leaf_extra_harness.c.
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(100, 0, 100)]
    [InlineData(0, -100, 100)]
    [InlineData(100, 50, 112)]
    [InlineData(100, 51, 112)]
    [InlineData(100, 100, 141)]
    [InlineData(-300, 400, 506)]
    [InlineData(1000, 1000, 1414)]
    public void ApproximateLengthMatchesRetail(int x, int y, int expected) =>
        Assert.Equal(expected, MechMath.ApproxLength2(x, y));

    // func_8001A074 gApproximateLength2 (src/game/utilities/gApproximateLength2.c:33-59;
    // tests/host/leaf_extra_harness.c:171-180; callers RadarMarkers.cs:288 ->
    // MechMath.cs:68-84 and gComputeSpatialSoundAttenuation.c:101 -> SpatialSound.cs:27-43,87):
    // Both production copies are checked independently against the same QEMU func_8001A074 outputs
    // (leaf_extra 8001A074.o and SLUS_007.39 offset 0xA874, 140 bytes). At (100, 50) both
    // branches yield 112, whereas at odd major axis (101, 50) and (-50, 101) the strict
    // (a >> 1) < b branch stays on the first piece and returns 113 (<= drops to 112).
    [Theory]
    [InlineData(100, 50, 112)]
    [InlineData(100, 51, 112)]
    [InlineData(101, 50, 113)]
    [InlineData(-50, 101, 113)]
    [InlineData(-51, 101, 113)]
    public void ApproximateLengthHalfThresholdMatchesRetailInBothCopies(int x, int y, int expected)
    {
        Assert.Equal(expected, MechMath.ApproxLength2(x, y));
        Assert.Equal(expected, SpatialSound.ApproxLength2(x, y));
    }

    // func_8001A100: axis cases from leaf_century_d_harness.c.
    [Theory]
    [InlineData(0, 0, 50, 50)]
    [InlineData(0, 0, 33, 33)]
    [InlineData(0, 47, 0, 47)]
    public void VectorLengthPreservesSingleAxis(int x, int y, int z, int expected) =>
        Assert.Equal(expected, MechMath.VectorLength3D(x, y, z));

    // func_8001A100 + real func_8001A074 objects under QEMU: gVectorLength3D.c:38-45
    // folds X/Y first; gSpawnObjectFromTable.c:299-308 checks <= 0x1FFFF when flags & 5 == 0.
    [Theory]
    [InlineData(55200, 73600, 92000, 131037)]
    [InlineData(73600, 55200, 92000, 131037)]
    [InlineData(92000, 73600, 55200, 132107)]
    public void VectorLengthPreservesThreeAxisFoldOrder(int x, int y, int z, int expectedLength) =>
        Assert.Equal(expectedLength, MechMath.VectorLength3D(x, y, z));

    [Theory]
    [InlineData(55200, 73600, 92000, true)]
    [InlineData(73600, 55200, 92000, true)]
    [InlineData(92000, 73600, 55200, false)]
    public void SpawnGatePreservesThreeAxisFoldOrder(int x, int y, int z, bool expectedPass)
    {
        var anchors = new[] { (0, 0) };
        Assert.Equal(expectedPass, SpawnTableFactory.DistanceGatePasses(0, (x, y, z), anchors));
    }

    // func_8001A6F8: both ease-vector steps from tests/portable/a1-a2.v1.json.
    [Theory]
    [InlineData(400, 0, 0, 0, 100, -100, 100, 75, -75)]
    [InlineData(0, 0, 7, -1, 1, 7, -1, 0, 7)]
    public void EaseUpdatesOnlyDestination(int sx, int sy, int sz, int x, int y, int z, int ex, int ey, int ez)
    {
        int[] src = { sx, sy, sz }, dst = { x, y, z };
        MechMath.EaseVectorQuarter(src, dst);
        Assert.Equal(new[] { ex, ey, ez }, dst);
        Assert.Equal(new[] { sx, sy, sz }, src);
    }

    // func_8001A6F8 gEaseVectorQuarter (src/game/utilities/gEaseVectorQuarter.c:37-42;
    // tests/host/leaf_a1_harness.c:175; caller gUpdateHoverEnemy.c:344 -> HoverEnemyTick.cs:290,352-353):
    // 32-bit wrapping (dst * 3 + src) >> 2 verified against the leaf_a1 8001A6F8.o object under
    // QEMU (SLUS_007.39 offset 0xAEF8). Widening the weighted sum to 64 bits changes the sign of
    // the wrapped components instead of wrapping before the arithmetic shift.
    [Fact]
    public void EaseWrapsSigned32BitWeightedSumBeforeArithmeticShift()
    {
        int[] src = { 1, -1, 0 };
        int[] dst = { 1073741824, -1073741824, -1 };
        int[] dstRef = dst;

        MechMath.EaseVectorQuarter(src, dst);

        Assert.Same(dstRef, dst);
        Assert.Equal(new[] { -268435456, 268435455, -1 }, dst);
        Assert.Equal(new[] { 1, -1, 0 }, src);
    }

    [Fact]
    public void ScaleTwoWordsInPlace()
    {
        int[] v = { 3, -3, 0x1234 };
        MechMath.Scale2(-Q16 / 2, v);
        Assert.Equal(new[] { -2, 1, 0x1234 }, v);
        MechMath.Scale2(0, v);
        Assert.Equal(new[] { 0, 0, 0x1234 }, v);
    }

    // func_8001ABE0 gScaleVector2Q16 (src/game/utilities/gScaleVector2Q16.c:34-53;
    // tests/host/leaf_more_harness.c:58-64; caller gTickHoverPhysics.c:414 ->
    // MechHover.cs:13,175-177 -> MechMath.cs:36,48-52):
    // Signed mult extracts product bits 16..47 via (hi << 16) | (lo >> 16) without saturation,
    // verified against leaf_more 8001ABE0.o under QEMU (SLUS_007.39 offset 0xB3E0).
    // Saturating the shifted product to Int32 bounds changes both scaled words.
    [Fact]
    public void ScaleTwoWordsExtractsBits16To47WithoutSaturation()
    {
        int[] v = { 0x40000001, -0x40000001, 0x1234 };
        int[] vRef = v;

        MechMath.Scale2(MechHover.SpeedLimit, v);

        Assert.Same(vRef, v);
        Assert.Equal(new[] { 1213317129, -1213317130, 0x1234 }, v);
    }

    // func_80019FCC / func_8001A030: src/game/utilities/gSquaredLength3Q16.c:31-56 and
    // src/game/utilities/gSquaredLength2Q16.c:29-46 extract bits 16..47 before signed ADD. The
    // vector was run against both leaf_more objects under QEMU (SLUS_007.39 offsets 0xA7CC,
    // 0xA830); the sums fit signed ADD even though the first square exceeds the window.
    [Theory]
    [InlineData(false, 513)]
    [InlineData(true, 516)]
    public void SquaredLengthsExtractMiddleWordOfLargeSquare(bool threeDimensions, int expected)
    {
        const int x = 16777217, y = -257, z = 511;
        int actual = threeDimensions ? MechMath.SumSquares3(x, y, z) : MechMath.SumSquares2(x, y);
        Assert.Equal(expected, actual);
    }
}
