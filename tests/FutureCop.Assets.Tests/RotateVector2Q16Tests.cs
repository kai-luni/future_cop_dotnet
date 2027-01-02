using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 163: raw output components of func_8001A578 gRotateVector2Q16 (gRotateVector2Q16.c:34-60)
/// over gSinCos (func_8001846C, gSinCos.c:29-59) for both .NET ports:
/// <see cref="SpatialSound.RotateVector2Q16"/> (audio pan) and <see cref="MechPlatform.Rotate2"/>
/// (moving-platform ride). Both read the retail quarter-wave table D_8009A234 through
/// <see cref="RetailAngles.SinCos"/>, so one set of vectors applies to both.
///
/// Expected values were obtained by running the unchanged C sources (gRotateVector2Q16.c and
/// gSinCos.c from the PS1 decompilation, compiled with gcc 2.7.2 + maspsx, run under qemu-mipsel)
/// with gSineTable filled from SLUS_007.39 file offset 0x8AA34 (D_8009A234 - 0x80010000 + 0x800),
/// which is byte-identical to <see cref="RetailAngles.SineBytes"/>. They were not derived from
/// either port.
///
/// Each product is shifted by 16 on its own before the add/subtract (the FMUL macro at
/// gRotateVector2Q16.c:4). For every fractional row below, the combined-shift form
/// (cos*x - sin*y) >> 16 differs from the C result by 1 in one component.
///
/// Table note: the retail table is flat at full scale for entries 0x3FD..0x400 (all 0x8000),
/// unlike the triangular fixture of tests/host/leaf_century_d_harness.c:127-133, so for
/// example gSinCos(0x7FF) is (0x64, -0x10000) rather than a value one step below full scale.
/// The host harness only checks cardinal angles, so its constants are not reused here.
/// </summary>
public sealed class RotateVector2Q16Tests
{
    /// <summary>One C vector applied to both ports. Angle is the raw s32 the caller passes.</summary>
    public static TheoryData<int, int, int, int, int> Vectors => new()
    {
        // Cardinal angles (angle 0: sin 0, cos 0x10000; 0x400: sin 0x10000, cos 0; 0x800 and
        // 0xC00 as the quadrant cases of gSinCos.c:41-58).
        { 0x000, 0x10000, 0x08000, 0x10000, 0x08000 },
        { 0x400, 0x06000, 0x04000, -0x4000, 0x06000 },
        { 0x800, 0x10000, 0x08000, -0x10000, -0x08000 },
        { 0xC00, 0x10000, 0x08000, 0x08000, -0x10000 },
        // Quarter turn with a zero cosine: the y*cos product is FMUL(0, y) = 0 before the add.
        { 0x400, 0x0FFFE, 0x0FFFE, unchecked((int)0xFFFF0002), 0x0FFFE },
        // Fractional angle 0x123: sin 0x6E84, cos 0xE6EA. Small inputs (the repeatability inputs
        // of leaf_century_d_harness.c:182) and larger ones; the combined shift gives y' = -0x17F5
        // and -0x17F4C instead of -0x17F6 and -0x17F4D.
        { 0x123, 0x1234, -0x2345, 0x1FA5, unchecked((int)0xFFFFE80A) },
        { 0x123, 0x12345, unchecked((int)0xFFFDCBAA), 0x1FA5A, unchecked((int)0xFFFE80B3) },
        // Signed angle -0x123 (0xEDD after the & 0xFFF of gSinCos.c:36): sin -0x6E84, cos 0xE6EA;
        // combined shift gives (0x131A, -0x27AC7) instead of (0x131B, -0x27AC8).
        { -0x123, 0x12345, unchecked((int)0xFFFDCBAA), 0x131B, unchecked((int)0xFFFD8538) },
        // Signed angle -5 (0xFFB): sin -0x1F6, cos 0xFFFE; combined shift gives y' = 0x23216.
        { -5, 0x12345, 0x23456, 0x12795, 0x23215 },
        // Both components negative, quadrant 1 (angle 0x5A8: sin 0xCBBC, cos -0x9B02);
        // combined shift gives x' = 0x2717B.
        { 0x5A8, unchecked((int)0xFFFEDCBB), unchecked((int)0xFFFDCBAA), 0x2717C, 0x6DE6 },
        // Last step before the quarter turn: the retail table is saturated here
        // (gSineTable[0x3FF] = 0x8000), so sin 0x64 and cos -0x10000; combined shift gives
        // x' = -0x2422 instead of -0x2421.
        { 0x7FF, 0x12345, 0x23456, unchecked((int)0xFFFEDBDF), unchecked((int)0xFFFDCC1B) },
    };

    [Theory]
    [MemberData(nameof(Vectors))]
    public void BothPortsMatchTheOriginalRoutine(int angle, int x, int y, int expectedX, int expectedY)
    {
        int px = x, py = y;
        SpatialSound.RotateVector2Q16(angle, ref px, ref py);
        Assert.Equal(expectedX, px);
        Assert.Equal(expectedY, py);

        var v = new[] { x, y };
        MechPlatform.Rotate2(angle, v);
        Assert.Equal(expectedX, v[0]);
        Assert.Equal(expectedY, v[1]);
    }

    // Angle masking of gSinCos.c:36: the C routine takes u32, so an angle above 0xFFF uses its
    // low 12 bits only. 0x4000123 -> 0x123 with the first fractional inputs.
    [Fact]
    public void BothPortsMaskTheAngleToTwelveBits()
    {
        int px = 0x1234, py = -0x2345;
        SpatialSound.RotateVector2Q16(0x4000123, ref px, ref py);
        Assert.Equal(0x1FA5, px);
        Assert.Equal(unchecked((int)0xFFFFE80A), py);

        var v = new[] { 0x1234, -0x2345 };
        MechPlatform.Rotate2(0x4000123, v);
        Assert.Equal(0x1FA5, v[0]);
        Assert.Equal(unchecked((int)0xFFFFE80A), v[1]);
    }
}
