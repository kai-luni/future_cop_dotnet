using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Pins the chase-camera angle smoother <see cref="ChaseCameraState.EaseAngleShortest"/>
/// (<c>gEaseAngleShortest</c>, <c>func_8005605C</c>,
/// <c>src/game/gpu-2d-hud/gEaseAngleShortest.c:49-83</c>) with the retail leaf vectors from
/// <c>tests/host/leaf_extra_harness.c:295-306</c> (<c>@leaf 8005605C</c>) plus the exact half-turn
/// ties replayed against the original C, and a normal <see cref="ChaseCameraState.StepTransform"/>
/// witness (<c>gUpdateChaseCamera.c:438-450</c> applies the smoother before the rate limits).
/// All expectations are signed words, not angles modulo 4096: the retail return is signed-folded
/// and never re-masked.
/// </summary>
public sealed class EaseAngleShortestTests
{
    // tests/host/leaf_extra_harness.c:295-306 (@leaf 8005605C).
    [Theory]
    [InlineData(0, 0, 5, 0)]             // already at target
    [InlineData(0, 320, 1, 10)]          // 1 step of 320/32
    [InlineData(0, 320, 2, 19)]          // 2 steps: (310+320)/32=19
    [InlineData(0, 10, 1, 1)]            // stall breaker +1
    [InlineData(0, 10, 20, 10)]          // stall breaker clamped to diff
    [InlineData(10, 0, 1, 9)]            // stall breaker -1
    [InlineData(10, 0, 20, 0)]           // stall breaker neg clamped
    [InlineData(0xF00, 0x100, 1, -240)]  // wrap across 0: -256 -> +256
    [InlineData(0x100, 0xF00, 1, 240)]   // wrap neg across 0: +256 -> -256
    [InlineData(0x100, 0x200, 0, 256)]   // 0 steps stays put (zero-step control)
    public void LeafVectorsMatchTheRetailHarness(int current, int target, int steps, int expected)
    {
        Assert.Equal(expected, ChaseCameraState.EaseAngleShortest(current, target, steps));
    }

    // Exact half-turn ties, replayed against the original C (gEaseAngleShortest.c:49-83 compiled
    // and run on the host): the gap is exactly 0x800, so the ">= 0x800" shift must fire.
    // (0, 0x800, 1): target folds to -0x800, current shifts to -0x1000, one ease step gives
    // (-0x1000*31 - 0x800)/32 = -4032. (0x800, 0, 1): current folds to -0x800 and shifts to
    // +0x800, one step gives (0x800*31)/32 = 1984. A ">" comparison instead of ">=" would skip
    // the shift and return -64 / -1984.
    [Theory]
    [InlineData(0, 0x800, 1, -4032)]
    [InlineData(0x800, 0, 1, 1984)]
    public void ExactHalfTurnTakesTheShiftedShortWay(int current, int target, int steps, int expected)
    {
        Assert.Equal(expected, ChaseCameraState.EaseAngleShortest(current, target, steps));
    }

    // Normal StepTransform witness (gUpdateChaseCamera.c:438-450, 478-490): PlaceAtSpawn at
    // heading zero leaves state 0, slot 1 (PresetIndices[0][1] -> ViewPresetTable[0], yaw offset 0,
    // ChaseCameraState.cs:81,105,310-324) with CameraYaw 0 and no locks or map override; state 0
    // and slot 1 are asserted again after the two updates. The frame speed is
    // (elapsed + saved half tick) >> 1, so the first one-tick update eases with speed 0
    // (the zero-step control above returns the start word) and banks the half tick; the second
    // update eases with speed 1, where the stall fallback of gEaseAngleShortest.c:72-82 moves
    // 0 -> 1 against target heading 10. Both results sit inside the yaw rate limit
    // ((1 << 10) >> 8 = 4), so CameraYaw reads 0 then 1.
    [Fact]
    public void StepTransformBanksTheHalfTickThenEasesOneStep()
    {
        var camera = new ChaseCameraState();
        camera.PlaceAtSpawn(0, 0, 0, 0);
        Assert.Equal(0, camera.State);
        Assert.Equal(1, camera.CurrentSlot);
        Assert.Equal(0, camera.CameraYaw);
        Assert.True(camera.HasCamera);

        camera.StepTransform(0, 0, 0, (0, 0, 0), heading: 10, elapsed: 1);
        Assert.Equal(0, camera.CameraYaw);

        camera.StepTransform(0, 0, 0, (0, 0, 0), heading: 10, elapsed: 1);
        Assert.Equal(1, camera.CameraYaw);
        Assert.Equal(0, camera.State);
        Assert.Equal(1, camera.CurrentSlot);
    }
}
