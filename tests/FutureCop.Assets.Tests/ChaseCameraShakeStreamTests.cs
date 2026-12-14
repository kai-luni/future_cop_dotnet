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
        // Todo 239 deviation: the viewer still approximates +0x64 translation by elevation.
        double pitch = -(camera.Elevation + offsets.Axis64 * 360.0 / 4096 * 8 / 16) * Math.PI / 180;
        Assert.Equal((int)Math.Round(Math.Sin(pitch) * 65536), first.W[5]);
        reference.Render(camera);
        Assert.Equal(reference.ChaseCamera.CameraYaw, scene.ChaseCamera.CameraYaw);
        Assert.Equal(reference.LastView!.Value.Tx - (offsets.Axis58 << 3), first.Tx);
        Assert.Equal(scene.ActiveSoundListener.Angle,
            (int)Math.Round(Math.Atan2(-first.W[6], first.W[0]) * 4096 / Math.Tau) & 0xFFF);
        scene.Render(camera);
        var second = scene.LastView!.Value;

        Assert.Equal(offsets, scene.ChaseCamera.ShakeOffsets);
        Assert.Equal(first.W, second.W);
        Assert.Equal((first.Tx, first.Ty, first.Tz), (second.Tx, second.Ty, second.Tz));
    }
}
