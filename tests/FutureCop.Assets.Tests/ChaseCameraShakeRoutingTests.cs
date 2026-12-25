using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Regressions for the two remaining <c>gApplyPlayerHealthDamage</c> camera-shake rules
/// (<c>gApplyPlayerHealthDamage.c:126-130</c>): halving the post-clamp shake amount when
/// <c>gGameSession-&gt;unk5C != 0</c>, and routing <c>gAddCameraShake(object, max)</c> to the
/// damaged player's own chase camera record rather than always shaking player 1.
/// </summary>
public sealed class ChaseCameraShakeRoutingTests
{
    private const int Hit = 50;
    private const int SoloCharge = 0x40;
    private const int SplitCharge = SoloCharge / 2;

    private static LevelScene CreateSoloScene(PrecinctAssaultSession? session = null)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!)
        {
            EnableCsacSpawner = true,
        };
        scene.EnableMechMovement();
        scene.EnableFiring(session);
        for (int i = 0; i < 3; i++) SoloFrame(scene);
        Assert.Equal(0, scene.ChaseCamera.Shake);
        return scene;
    }

    private static LevelScene CreateSplitScene(int split = 1)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!)
        {
            EnableCsacSpawner = true,
        };
        scene.EnableMechMovement();
        scene.EnableFiring(new PrecinctAssaultSession { Split = split });
        scene.EnableSecondPlayer();
        for (int i = 0; i < 3; i++) SplitFrame(scene);
        Assert.Equal(0, scene.ChaseCamera.Shake);
        Assert.Equal(0, scene.SecondChaseCamera.Shake);
        return scene;
    }

    private static void SoloFrame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

    private static void SplitFrame(LevelScene scene) =>
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

    /// <summary>
    /// The expected shaken view translation from <c>gSetCameraPosition.c:54-59</c>
    /// (<c>inverse = -gMulMatrixVector(matrix, eye - origin)</c>), where the shaken eye carries
    /// both <c>gVectorMulAdd</c> shake displacements (<c>gUpdateChaseCamera.c:525-533</c>).
    /// </summary>
    private static (int Tx, int Ty, int Tz) RetailTranslation(Gte.Mat view, (int X, int Y, int Z) eye,
        (int X, int Y, int Z) origin)
    {
        int rx = unchecked(eye.X - origin.X);
        int ry = unchecked(eye.Y - origin.Y);
        int rz = unchecked(eye.Z - origin.Z);
        int tx = unchecked(-(MechMath.Fmul(view.W[0], rx) + MechMath.Fmul(view.W[3], ry) + MechMath.Fmul(view.W[6], rz)));
        int ty = unchecked(-(MechMath.Fmul(view.W[1], rx) + MechMath.Fmul(view.W[4], ry) + MechMath.Fmul(view.W[7], rz)));
        int tz = unchecked(-(MechMath.Fmul(view.W[2], rx) + MechMath.Fmul(view.W[5], ry) + MechMath.Fmul(view.W[8], rz)));
        return (tx, ty, tz);
    }

    private static (int X, int Y, int Z) ExpectedShakenEye(ChaseCameraState damaged, ChaseCameraState reference)
    {
        var a64 = damaged.ShakeAxis64Displacement;
        var a58 = damaged.ShakeAxis58Displacement;
        return (unchecked(reference.Eye.X + a64.X + a58.X),
            unchecked(reference.Eye.Y + a64.Y + a58.Y),
            unchecked(reference.Eye.Z + a64.Z + a58.Z));
    }

    [ConftFact]
    public void SinglePlayerDamageShakesPlayer1CameraByUnhalvedAmount()
    {
        var damaged = CreateSoloScene(new PrecinctAssaultSession { Split = 0 });
        var reference = CreateSoloScene(new PrecinctAssaultSession { Split = 0 });

        // gApplyPlayerHealthDamage:104-130 with unk5C == 0: 256 unhalved -> AddShake -> 0x40.
        damaged.PlayerUnit!.ApplyHit(Hit, 0x8001);
        Assert.Equal(SoloCharge, damaged.ChaseCamera.Shake);

        SoloFrame(damaged);
        SoloFrame(reference);

        Assert.Equal(SoloCharge - RetailClock.TicksPerFrame, damaged.ChaseCamera.Shake);
        var offsets = damaged.ChaseCamera.ShakeOffsets;
        Assert.NotEqual((0, 0), offsets);

        var camera = new LevelCamera(30.0, 35.0, 0x1C00);
        damaged.Render(camera);
        reference.Render(camera);
        var expectedEye = ExpectedShakenEye(damaged.ChaseCamera, reference.ChaseCamera);
        Assert.Equal(expectedEye, damaged.ChaseCamera.Eye);
        Assert.Equal(expectedEye, damaged.Eye);
        var expectedT = RetailTranslation(reference.LastView!.Value, expectedEye, damaged.MechWorld);
        Assert.Equal(expectedT, (damaged.LastView!.Value.Tx, damaged.LastView!.Value.Ty, damaged.LastView!.Value.Tz));
        Assert.NotEqual((reference.LastView!.Value.Tx, reference.LastView!.Value.Ty, reference.LastView!.Value.Tz),
            (damaged.LastView!.Value.Tx, damaged.LastView!.Value.Ty, damaged.LastView!.Value.Tz));
    }

    [ConftFact]
    public void SplitSessionModeHalvesPlayerDamageShakeAfterClamp()
    {
        var damaged = CreateSplitScene(split: 1);
        var reference = CreateSplitScene(split: 1);

        // gApplyPlayerHealthDamage:126-128 with unk5C != 0: 256 / 2 = 128 -> AddShake -> 0x20.
        damaged.PlayerUnit!.ApplyHit(Hit, 0x8001);
        Assert.Equal(SplitCharge, damaged.ChaseCamera.Shake);
        Assert.Equal(0, damaged.SecondChaseCamera.Shake);

        SplitFrame(damaged);
        SplitFrame(reference);

        Assert.Equal(SplitCharge - RetailClock.TicksPerFrame, damaged.ChaseCamera.Shake);
        Assert.Equal(0, damaged.SecondChaseCamera.Shake);
        var offsets = damaged.ChaseCamera.ShakeOffsets;
        Assert.InRange(offsets.Axis64, -SplitCharge / 2, SplitCharge / 2 - 1);
        Assert.InRange(offsets.Axis58, -SplitCharge / 2, SplitCharge / 2 - 1);
        Assert.NotEqual((0, 0), offsets);

        var cam1 = new LevelCamera(30.0, 35.0, 0x1C00);
        var cam2 = new LevelCamera(30.0, 35.0, 0x1C00);
        damaged.RenderSplit(cam1, cam2);
        reference.RenderSplit(cam1, cam2);
        var p1Damaged = damaged.LastSplitPasses[0]!.View;
        var p1Reference = reference.LastSplitPasses[0]!.View;
        var p1ExpectedEye = ExpectedShakenEye(damaged.ChaseCamera, reference.ChaseCamera);
        Assert.Equal(p1ExpectedEye, damaged.LastSplitPasses[0]!.Eye);
        Assert.Equal(RetailTranslation(p1Reference, p1ExpectedEye, damaged.MechWorld),
            (p1Damaged.Tx, p1Damaged.Ty, p1Damaged.Tz));
        Assert.Equal(reference.LastSplitPasses[1]!.View.Tx, damaged.LastSplitPasses[1]!.View.Tx);

        // Post-clamp ordering: damage above the 0x200 clamp (Hit=200 -> value=0x400 -> clamped to
        // 0x200 -> halved to 0x100 -> AddShake -> 0x40, never 0x80).
        var capped = CreateSplitScene(split: 1);
        capped.PlayerUnit!.ApplyHit(200, 0x8001);
        Assert.Equal(0x40, capped.ChaseCamera.Shake);
    }

    [ConftFact]
    public void SplitPlayer2DamageShakesPlayer2CameraAndLeavesPlayer1Untouched()
    {
        var damaged = CreateSplitScene(split: 1);
        var reference = CreateSplitScene(split: 1);

        // gApplyPlayerHealthDamage:130 passes the damaged entity, so P2's hit shakes SecondChaseCamera.
        damaged.SecondPlayerUnit!.ApplyHit(Hit, 0x8001);
        Assert.Equal(SplitCharge, damaged.SecondChaseCamera.Shake);
        Assert.Equal(0, damaged.ChaseCamera.Shake);

        SplitFrame(damaged);
        SplitFrame(reference);

        Assert.Equal(0, damaged.ChaseCamera.Shake);
        Assert.Equal((0, 0), damaged.ChaseCamera.ShakeOffsets);
        Assert.Equal(SplitCharge - RetailClock.TicksPerFrame, damaged.SecondChaseCamera.Shake);
        var offsets2 = damaged.SecondChaseCamera.ShakeOffsets;
        Assert.NotEqual((0, 0), offsets2);

        var cam1 = new LevelCamera(30.0, 35.0, 0x1C00);
        var cam2 = new LevelCamera(30.0, 35.0, 0x1C00);
        damaged.RenderSplit(cam1, cam2);
        reference.RenderSplit(cam1, cam2);

        var p1Damaged = damaged.LastSplitPasses[0]!.View;
        var p1Reference = reference.LastSplitPasses[0]!.View;
        Assert.Equal(p1Reference.W, p1Damaged.W);
        Assert.Equal((p1Reference.Tx, p1Reference.Ty, p1Reference.Tz), (p1Damaged.Tx, p1Damaged.Ty, p1Damaged.Tz));

        var p2Damaged = damaged.LastSplitPasses[1]!.View;
        var p2Reference = reference.LastSplitPasses[1]!.View;
        var p2ExpectedEye = ExpectedShakenEye(damaged.SecondChaseCamera, reference.SecondChaseCamera);
        Assert.Equal(p2ExpectedEye, damaged.LastSplitPasses[1]!.Eye);
        Assert.Equal(RetailTranslation(p2Reference, p2ExpectedEye, damaged.LastSplitPasses[1]!.Pass.Origin),
            (p2Damaged.Tx, p2Damaged.Ty, p2Damaged.Tz));
    }

    /// <summary>
    /// gUpdateChaseCamera decays by the same <c>elapsed</c> its caller passed
    /// (<c>gUpdateChaseCamera.c:535-540</c>), and <c>gUpdatePlayerEntity.c:292</c> forwards the
    /// frame's message-6 payload (<c>gRunSoloSessionFrame.c:180</c>/<c>gRunSessionFrame.c:228</c>,
    /// <c>gHandlePlayerEntityMsg.c:94-95</c>): the frame delta, not the locomotion substeps the
    /// walker counted. A 5-tick frame with one 8-tick substep therefore decays the charge by 5.
    /// </summary>
    [ConftFact]
    public void IrregularFrameDecaysTheShakeByTheFrameDeltaNotByTheLocomotionSubsteps()
    {
        var damaged = CreateSoloScene(new PrecinctAssaultSession { Split = 0 });
        damaged.PlayerUnit!.ApplyHit(Hit, 0x8001);
        Assert.Equal(SoloCharge, damaged.ChaseCamera.Shake);

        damaged.AdvanceSoloFrame(5, 1, 0, AnalogPad.Digital);
        Assert.Equal(SoloCharge - 5, damaged.ChaseCamera.Shake);
    }
}
