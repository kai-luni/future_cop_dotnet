using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 247: the chase-camera shake jitter draws <c>func_80019668</c> twice per camera update
/// (<c>gUpdateChaseCamera.c:516-533</c>, called from <c>gUpdatePlayerEntity.c:292</c>), so the two
/// values belong to the level's one primary stream (todo 246) and sit at the camera update's place in
/// the frame. These tests drive the production path damage -> gAddCameraShake -> camera update ->
/// render and read the stream the level hands out.
/// </summary>
public sealed class ChaseCameraShakeStreamTests
{
    /// <summary>
    /// Damage of these tests: <c>gApplyPlayerHealthDamage:104-124</c> turns it into the shake word
    /// <c>(50 * 5) &lt;&lt; 10 / MaxHealth</c> = 256, and <c>gAddCameraShake</c> divides it by four.
    /// </summary>
    private const int Hit = 50;

    /// <summary>
    /// The charge <see cref="Hit"/> leaves: 256 / 4 = 0x40, whose highest bit is the jitter mask
    /// (<c>gUpdateChaseCamera.c:518-522</c>).
    /// </summary>
    private const int Charge = 0x40;

    private static LevelScene CreateScene()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!)
        {
            EnableCsacSpawner = true,
        };
        scene.EnableMechMovement();
        scene.EnableFiring();
        return scene;
    }

    private static void Frame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

    /// <summary>A frame whose delta equals the locomotion substep ticks (8).</summary>
    private static void Frame8(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

    /// <summary>
    /// The translation shift the drawn view gets from the recorded shake pair: both axes scaled
    /// with the signed middle-product rounding of <c>gVectorMulAdd</c>
    /// (<c>gUpdateChaseCamera.c:525-533</c>), summed and projected into the viewer rows.
    /// </summary>
    private static (int Tx, int Ty, int Tz) DrawnShift(ChaseCameraState chase, Gte.Mat view)
    {
        var a64 = chase.ShakeAxis64Displacement;
        var a58 = chase.ShakeAxis58Displacement;
        int dx = unchecked(a64.X + a58.X);
        int dy = unchecked(a64.Y + a58.Y);
        int dz = unchecked(a64.Z + a58.Z);
        int Row(int r) => unchecked((int)(((long)view.W[r] * dx + (long)view.W[r + 3] * dy
            + (long)view.W[r + 6] * dz) >> 16));
        return (Row(0), Row(1), Row(2));
    }

    /// <summary>A live level stepped to a settled camera, with no damage taken yet.</summary>
    private static LevelScene SettledScene()
    {
        var scene = CreateScene();
        for (int i = 0; i < 3; i++) Frame(scene);
        Assert.Equal(0, scene.ChaseCamera.Shake);
        return scene;
    }

    /// <summary>
    /// Acceptance 1 and 2: a real damage charge draws the two primary values in the frame's camera
    /// update, <c>axis64</c> first and then <c>axis58</c>, and the level stream advances by exactly
    /// those two draws. With the private xorshift generator the values are not the stream's and the
    /// stream does not move.
    /// </summary>
    [ConftFact]
    public void DamageShakeDrawsTheTwoPrimaryValuesOfTheCameraUpdate()
    {
        var damaged = SettledScene();
        var reference = SettledScene();

        // gApplyPlayerHealthDamage:130 -> gAddCameraShake (func_80057358) on the player 1 camera.
        damaged.PlayerUnit!.ApplyHit(Hit, 0x8001);
        Assert.Equal(Charge, damaged.ChaseCamera.Shake);

        // Both levels are in lockstep, so the reference's next two values are the ones the damaged
        // camera update consumed.
        Frame(damaged);
        Frame(reference);
        int r1 = reference.PrimaryRandom.Next();
        int r2 = reference.PrimaryRandom.Next();
        Assert.Equal(((r1 & (Charge - 1)) - Charge / 2, (r2 & (Charge - 1)) - Charge / 2),
            damaged.ChaseCamera.ShakeOffsets);

        // Exactly two draws of the level stream, in this frame.
        Assert.Equal(reference.PrimaryRandom.Next(), damaged.PrimaryRandom.Next());
    }

    [ConftFact]
    public void DamageShakeTranslatesTheRenderedEyeAlongThePitchedCameraAxis()
    {
        var shaken = SettledScene();
        var unshaken = SettledScene();
        shaken.PlayerUnit!.ApplyHit(Hit, 0x8001);

        int observed = 0;
        for (int frame = 0; frame < 3; frame++)
        {
            Frame(shaken);
            Frame(unshaken);
            var jitter = shaken.ChaseCamera.ShakeOffsets;
            Assert.Equal((0, 0), unshaken.ChaseCamera.ShakeOffsets);
            Assert.Equal(shaken.ChaseCamera.CameraPitch, unshaken.ChaseCamera.CameraPitch);
            Assert.Equal(shaken.ChaseCamera.CameraYaw, unshaken.ChaseCamera.CameraYaw);
            if (jitter.Axis64 == 0) continue;
            observed++;

            // The camera's +0x64 row is a world-space vector built from its actual pitch,
            // not the viewer's elevation. The C adds FMUL(axis[i], random << 3) to eye[i].
            int[] rotation = new int[9];
            MechWalker.RotationMatrix(shaken.ChaseCamera.CameraYaw, shaken.ChaseCamera.CameraPitch, 0, rotation);
            int expectedY = MechMath.Fmul(rotation[4], jitter.Axis64 << 3);
            int expectedX = MechMath.Fmul(rotation[3], jitter.Axis64 << 3) +
                MechMath.Fmul(rotation[0], jitter.Axis58 << 3);
            int expectedZ = MechMath.Fmul(rotation[5], jitter.Axis64 << 3) +
                MechMath.Fmul(rotation[2], jitter.Axis58 << 3);
            Assert.NotEqual(0, expectedY);
            Assert.NotEqual(0, rotation[5]); // the pitched axis has a horizontal component too

            foreach (double elevation in new[] { 15.0, 35.0, 65.0 })
            {
                var camera = new LevelCamera(30.0, elevation, 0x1C00);
                shaken.Render(camera);
                unshaken.Render(camera);
                Assert.Equal(unshaken.LastView!.Value.W, shaken.LastView!.Value.W);
                Assert.InRange(shaken.Eye.X - unshaken.Eye.X, expectedX - 2, expectedX + 2);
                Assert.InRange(shaken.Eye.Y - unshaken.Eye.Y, expectedY - 2, expectedY + 2);
                Assert.InRange(shaken.Eye.Z - unshaken.Eye.Z, expectedZ - 2, expectedZ + 2);
                var shift = DrawnShift(shaken.ChaseCamera, unshaken.LastView.Value);
                Assert.Equal(unshaken.LastView.Value.Tx - shift.Tx, shaken.LastView.Value.Tx);
                Assert.Equal(unshaken.LastView.Value.Ty - shift.Ty, shaken.LastView.Value.Ty);
                Assert.Equal(unshaken.LastView.Value.Tz - shift.Tz, shaken.LastView.Value.Tz);
            }
        }
        Assert.Equal(3, observed);

        // Same frame, same renderer, no extra update or new random draw; zero-charge
        // reference is unchanged when drawn again.
        var zeroCamera = new LevelCamera(30.0, 35.0, 0x1C00);
        unshaken.Render(zeroCamera);
        var zeroEye = unshaken.Eye;
        var zeroView = unshaken.LastView!.Value;
        unshaken.Render(zeroCamera);
        Assert.Equal(zeroEye, unshaken.Eye);
        Assert.Equal((zeroView.Tx, zeroView.Ty, zeroView.Tz),
            (unshaken.LastView!.Value.Tx, unshaken.LastView.Value.Ty, unshaken.LastView.Value.Tz));
    }

    [ConftFact]
    public void LastShakingUpdateIsDrawnEvenWhenItsChargeDecaysToZero()
    {
        var shaken = SettledScene();
        var unshaken = SettledScene();
        shaken.PlayerUnit!.ApplyHit(Hit, 0x8001); // real damage -> gAddCameraShake
        // Charge 0x40 decays by the frame delta (gUpdateChaseCamera.c:535-540). Frames of 8 ticks
        // leave 8 after seven frames and clear the charge on the eighth, whose update still drew
        // the pair with mask 8 (gUpdateChaseCamera.c:518-533).
        for (int i = 0; i < 7; i++) { Frame8(shaken); Frame8(unshaken); }
        Assert.Equal(8, shaken.ChaseCamera.Shake);
        Frame8(shaken);
        Frame8(unshaken);
        Assert.Equal(0, shaken.ChaseCamera.Shake);
        var jitter = shaken.ChaseCamera.ShakeOffsets;
        Assert.NotEqual((0, 0), jitter);
        int[] rotation = new int[9];
        MechWalker.RotationMatrix(shaken.ChaseCamera.CameraYaw, shaken.ChaseCamera.CameraPitch, 0, rotation);
        int expectedY = MechMath.Fmul(rotation[4], jitter.Axis64 << 3);
        Assert.NotEqual(0, expectedY);
        var camera = new LevelCamera(30, 35, 0x1C00);
        shaken.Render(camera);
        unshaken.Render(camera);
        Assert.InRange(shaken.Eye.Y - unshaken.Eye.Y, expectedY - 2, expectedY + 2);
        Frame(shaken);
        Assert.Equal((0, 0), shaken.ChaseCamera.ShakeOffsets);
    }

    /// <summary>
    /// Acceptance 3: the draw sits at the camera update, not at the render. Two renders of the same
    /// frame reuse the stored pair - identical view matrices, no new pair stored - so a second
    /// rendered view cannot take two more values.
    /// </summary>
    [ConftFact]
    public void RenderingTheShakenViewReusesTheJitterOfTheCameraUpdate()
    {
        var scene = SettledScene();
        var reference = SettledScene();
        Frame(reference);
        scene.PlayerUnit!.ApplyHit(Hit, 0x8001);
        Frame(scene);
        var offsets = scene.ChaseCamera.ShakeOffsets;
        Assert.NotEqual((0, 0), offsets);

        var camera = new LevelCamera(30.0, 35.0, 0x1C00);
        scene.Render(camera);
        var first = scene.LastView!.Value;
        // gUpdateChaseCamera.c:512-533: even during a hit the right axis keeps the record yaw.
        Assert.NotEqual(0, offsets.Axis58);
        Assert.NotEqual(0, offsets.Axis64);
        reference.Render(camera);
        Assert.Equal(reference.ChaseCamera.CameraYaw, scene.ChaseCamera.CameraYaw);
        Assert.Equal(reference.LastView!.Value.W, first.W);
        var shift = DrawnShift(scene.ChaseCamera, reference.LastView!.Value);
        Assert.Equal(reference.LastView!.Value.Tx - shift.Tx, first.Tx);
        Assert.Equal(scene.ActiveSoundListener.Angle,
            (int)Math.Round(Math.Atan2(-first.W[6], first.W[0]) * 4096 / Math.Tau) & 0xFFF);
        scene.Render(camera);
        var second = scene.LastView!.Value;

        Assert.Equal(offsets, scene.ChaseCamera.ShakeOffsets);
        Assert.Equal(first.W, second.W);
        Assert.Equal((first.Tx, first.Ty, first.Tz), (second.Tx, second.Ty, second.Tz));
    }
}
