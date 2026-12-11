using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

// Inputs and expectations from tests/host/leaf_more_harness.c:66-74 (marker @leaf 8001AC28) and the
// camera callers at gUpdateChaseCamera.c:510-533. The vectors go through the same helper the chase
// camera uses, ChaseCameraState.VectorMulAdd, not a copy of it: func_8001AC28
// (src/game/utilities/gVectorMulAdd.c:41-76) adds the middle 32 bits of each signed 64-bit product
// to the base component, so a negative fractional product floors.
public class CameraVectorMulAddTests
{
    private const int Q16 = 1 << 16;

    private static (int X, int Y, int Z) Base => (2 * Q16, -3 * Q16, 4 * Q16);
    private static (int X, int Y, int Z) Direction => (-Q16, 5 * Q16, 2 * Q16);

    // Leaf fixture: a half-scale step of a mixed-sign direction.
    [Fact]
    public void HalfScaleWithMixedSignsMatchesTheLeafFixture()
    {
        var (x, y, z) = ChaseCameraState.VectorMulAdd(Base, Direction.X, Direction.Y, Direction.Z, Q16 / 2);
        Assert.Equal(3 * Q16 / 2, x);   // 2 + -0.5
        Assert.Equal(-Q16 / 2, y);      // -3 + 2.5
        Assert.Equal(5 * Q16, z);       // 4 + 1
    }

    // Leaf fixture: a zero step leaves every base component untouched.
    [Fact]
    public void ZeroScaleKeepsTheBase()
    {
        Assert.Equal(Base, ChaseCameraState.VectorMulAdd(Base, Direction.X, Direction.Y, Direction.Z, 0));
    }

    // A sub-unit signed product: -3 * 0x8000 is -1.5 in Q16, and the middle 32 bits of the 64-bit
    // product (-98304 >> 16) floor it to -2. Truncating toward zero (-1) would yield 4 for x.
    [Fact]
    public void SubUnitSignedProductsFloorLikeAnArithmeticShift()
    {
        var (x, y, z) = ChaseCameraState.VectorMulAdd((5, -6, 7), -3, 3, 1, Q16 / 2);
        Assert.Equal(3, x);
        Assert.Equal(-5, y);
        Assert.Equal(7, z);
    }

    // Each component consumes the direction word of its own axis: the three products above are all
    // distinct, so swapping two of them moves the result off the fixture.
    [Fact]
    public void EachAxisConsumesItsOwnDirectionWord()
    {
        var (x, y, z) = ChaseCameraState.VectorMulAdd((0, 0, 0), 1, Q16, -Q16, Q16 / 2);
        Assert.Equal(0, x);             // 1 * 0x8000 >> 16 = 0
        Assert.Equal(Q16 / 2, y);       // 0x10000 * 0x8000 >> 16 = 0x8000
        Assert.Equal(-Q16 / 2, z);      // -0x10000 * 0x8000 >> 16 = -0x8000
    }
}
