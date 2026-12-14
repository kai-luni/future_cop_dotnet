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
    /// The translation shift the drawn view gets from the two recorded shake axes, the way
    /// <c>DrawnView</c> derives it: each axis is scaled with the signed middle-product rounding of
    /// <c>gVectorMulAdd</c> (<c>gUpdateChaseCamera.c:525-533</c>), summed, and projected into the
    /// viewer rows (the renderer subtracts this from Tx/Ty/Tz).
    /// </summary>
    private static (int Tx, int Ty, int Tz) DrawnShakeShift(ChaseCameraState chase, Gte.Mat view)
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
        var shift = DrawnShakeShift(damaged.ChaseCamera, reference.LastView!.Value);
        Assert.Equal(reference.LastView!.Value.Tx - shift.Tx, damaged.LastView!.Value.Tx);
        Assert.Equal(reference.LastView!.Value.Ty - shift.Ty, damaged.LastView!.Value.Ty);
        Assert.Equal(reference.LastView!.Value.Tz - shift.Tz, damaged.LastView!.Value.Tz);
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
        var p1Shift = DrawnShakeShift(damaged.ChaseCamera, p1Reference);
        Assert.Equal(p1Reference.Tx - p1Shift.Tx, p1Damaged.Tx);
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
        var p2Shift = DrawnShakeShift(damaged.SecondChaseCamera, p2Reference);
        Assert.Equal(p2Reference.Tx - p2Shift.Tx, p2Damaged.Tx);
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
