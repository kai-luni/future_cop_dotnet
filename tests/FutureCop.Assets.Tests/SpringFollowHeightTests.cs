using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// func_80056530 gSpringFollowHeight (src/game/gpu-2d-hud/gSpringFollowHeight.c:44-89) ported as
/// <see cref="ChaseCameraState"/>'s spring follow height. Inputs and expectations come from the
/// leaf_follow_a fixture tests/host/leaf_follow_a_harness.c:277-306, marker @leaf 80056530, which
/// drives the retail leaf at +0x54 (target), +0xD4 (height) and +0xD8 (velocity accumulator). The
/// C scale is the port's <c>elapsed</c> and the C count is the port's <c>speed</c>
/// (gUpdateChaseCamera.c:261).
/// </summary>
public class SpringFollowHeightTests
{
    // The one-unit Q16 gap of the first vector adds 1 << 22 to the velocity per tick: an opposing
    // -0x10000 accumulator is discarded first, so two ticks leave (1 << 23) >> 14 = 512 before the
    // scale of eight.
    [Fact]
    public void TwoTicksDiscardTheOpposingVelocityAndIntegrateTheImpulse()
    {
        var cam = new ChaseCameraState();

        var (returned, height, accum) = cam.SpringFollowHeightProbe(0, -0x10000, 0x10000, 8, 2);

        Assert.Equal(4096, returned);
        Assert.Equal(4096, height);
        Assert.Equal(8388608, accum);
    }

    // A 0x8000 error scaled by one integrates 524288 of velocity, but the resulting step of 32 is
    // below the magnitude 256 dead zone, so the height stays put while the velocity is kept.
    [Fact]
    public void SubThresholdStepKeepsTheHeightAndItsVelocity()
    {
        var cam = new ChaseCameraState();

        var (returned, height, accum) = cam.SpringFollowHeightProbe(0, 0, 0x8000, 1, 1);

        Assert.Equal(0, returned);
        Assert.Equal(0, height);
        Assert.Equal(524288, accum);
    }

    // Scale 1024 turns the 4194304 accumulator into a 262144 step, which overshoots the 0x10000
    // error and clamps to it; the accumulator keeps its charge. A second call at the now equal
    // height has a zero error, which only clears the accumulator. The spring reads only +0xD4 and
    // +0xD8, so re-seeding with the observed pair reproduces the retail sequence.
    [Fact]
    public void OvershootClampsToTheTargetThenTheAlignedStepClearsTheVelocity()
    {
        var cam = new ChaseCameraState();

        var first = cam.SpringFollowHeightProbe(0, 0, 0x10000, 1024, 1);
        Assert.Equal(0x10000, first.Returned);
        Assert.Equal(0x10000, first.Height);
        Assert.Equal(4194304, first.Accum);

        var second = cam.SpringFollowHeightProbe(first.Height, first.Accum, 0x10000, 1024, 1);
        Assert.Equal(0x10000, second.Returned);
        Assert.Equal(0x10000, second.Height);
        Assert.Equal(0, second.Accum);
    }

    // The height and the accumulator live on the camera info block (info+0xD4/+0xD8), so two
    // cameras do not share the spring state.
    [Fact]
    public void VelocityStaysPerCamera()
    {
        var integrating = new ChaseCameraState();
        var deadZoned = new ChaseCameraState();

        integrating.SpringFollowHeightProbe(0, -0x10000, 0x10000, 8, 2);
        deadZoned.SpringFollowHeightProbe(0, 0, 0x8000, 1, 1);

        Assert.Equal((4096, 8388608), integrating.SpringFollowState);
        Assert.Equal((0, 524288), deadZoned.SpringFollowState);
    }

    // gResetActorAndPlaceView (gResetActorAndPlaceView.c:237-289) sets the follow height from the
    // spawn y and clears the spring velocity instead of running a spring step.
    [Fact]
    public void PlaceAtSpawnSeedsTheHeightAndClearsTheVelocity()
    {
        var cam = new ChaseCameraState();
        cam.SpringFollowHeightProbe(0, -0x10000, 0x10000, 8, 2);
        Assert.Equal((4096, 8388608), cam.SpringFollowState);

        cam.PlaceAtSpawn(0x100, 0x200, 0x300, 0);

        Assert.Equal(0x200, cam.FollowHeight);
        Assert.Equal((0x200, 0), cam.SpringFollowState);
    }

    // gUpdateChaseCamera.c:261 calls the leaf with (elapsed, speed) where elapsed is the scale and
    // speed is the per-frame sub-step count, StepTransform halves the elapsed there: two ticks
    // leave (4194304 >> 14) * 2 = 512 of the 0x10000 error, so the transform really waits on the
    // spring instead of snapping.
    [Fact]
    public void StepTransformRunsTheSpringOnTheTestedPath()
    {
        var cam = new ChaseCameraState();
        cam.PlaceAtSpawn(0, 0, 0, 0);

        cam.StepTransform(0, 0x10000, 0, (0, 0x10000, 0), 0, elapsed: 2);

        Assert.Equal(512, cam.FollowHeight);
        Assert.Equal((512, 4194304), cam.SpringFollowState);
    }
}
