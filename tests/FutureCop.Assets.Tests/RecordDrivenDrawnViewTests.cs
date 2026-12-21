using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Record-driven retail camera (PR #90 r1 Finding 1): the drawn view of a pass is built directly
/// from that pass's chase-camera record - the retail rotation
/// (<c>gSetCameraRotation.c:49-53</c> -> <c>gBuildRotationMatrix</c> / <c>gBuildViewMatrix.c:56</c>)
/// and retail eye (<see cref="ChaseCameraState.Eye"/>, computed by <c>gComputeCameraEye.c</c> plus
/// zoom and shake in <c>gUpdateChaseCamera.c:511-533</c>, translated via
/// <c>gSetCameraPosition.c:54-59</c> <c>gMulMatrixVector</c>) - instead of the caller's
/// <see cref="LevelCamera"/> or the former radial-boom approximation, for the solo pass and both
/// split passes through the shared <c>AdvanceSoloFrame</c>/<c>Render</c> and <c>RenderSplit</c>
/// paths.
/// </summary>
public sealed class RecordDrivenDrawnViewTests
{
    private const double FrameSeconds = 0.033;

    private static MenuFlow SoloSession()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 2);
        for (int i = 0; i < 30; i++) flow.Advance(FrameSeconds);
        Assert.Null(flow.Level!.SecondPlayer);
        return flow;
    }

    private static MenuFlow SplitSession()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        for (int i = 0; i < 30; i++) flow.Advance(FrameSeconds);
        Assert.NotNull(flow.Level!.SecondPlayer);
        return flow;
    }

    /// <summary>Value of a view matrix (Gte.Mat compares its rotation array by reference).</summary>
    private static string MatKey(Gte.Mat m) => $"{string.Join(",", m.W)};{m.Tx},{m.Ty},{m.Tz}";

    /// <summary>
    /// Independent retail view-matrix derivation from <c>gSetCameraRotation.c:49-53</c>
    /// (<c>gBuildRotationMatrix</c> + <c>gBuildViewMatrix</c> transpose) and
    /// <c>gSetCameraPosition.c:54-59</c> (<c>-gMulMatrixVector(matrix, eye - origin)</c>).
    /// </summary>
    internal static Gte.Mat RetailViewMatrix(int yaw, int pitch, (int X, int Y, int Z) eye,
        (int X, int Y, int Z) origin)
    {
        var rot = new int[9];
        MechWalker.RotationMatrix(yaw, pitch, 0, rot);
        var w = new[]
        {
            rot[0], rot[3], rot[6],
            rot[1], rot[4], rot[7],
            rot[2], rot[5], rot[8],
        };
        int rx = unchecked(eye.X - origin.X);
        int ry = unchecked(eye.Y - origin.Y);
        int rz = unchecked(eye.Z - origin.Z);
        int tx = unchecked(-(MechMath.Fmul(w[0], rx) + MechMath.Fmul(w[3], ry) + MechMath.Fmul(w[6], rz)));
        int ty = unchecked(-(MechMath.Fmul(w[1], rx) + MechMath.Fmul(w[4], ry) + MechMath.Fmul(w[7], rz)));
        int tz = unchecked(-(MechMath.Fmul(w[2], rx) + MechMath.Fmul(w[5], ry) + MechMath.Fmul(w[8], rz)));
        return new Gte.Mat(w, tx, ty, tz);
    }

    /// <summary>
    /// The drawn elevation in 4096-step units, read back from the submitted rows: camera row i
    /// component j is W[i + 3j], carrying cos P at W[4] and -sin P at W[5].
    /// </summary>
    private static int ViewPitchSteps(Gte.Mat view) =>
        (int)Math.Round(Math.Atan2(-view.W[5], view.W[4]) * 4096.0 / (2.0 * Math.PI)) & 0xFFF;

    /// <summary>
    /// The drawn boom distance in model units for the pre-record <see cref="ViewTransform.Turn"/>
    /// fallback, read back from the submitted translation.
    /// </summary>
    private static int DrawnBoomDistance(Gte.Mat view, (int X, int Y, int Z) pivot) =>
        (view.Tz >> 4) + (int)(((long)view.W[2] * pivot.X + (long)view.W[5] * pivot.Y + (long)view.W[8] * pivot.Z) >> 16);

    /// <summary>
    /// The mech pivot in model units, recovered through the orbit path: with the orbit control on
    /// and a zero caller camera the view is the identity rotation at distance 0.
    /// </summary>
    private static (int X, int Y, int Z) RecoverPivot(LevelScene level)
    {
        level.UseOrbitYawForTests = true;
        level.Render(new LevelCamera(0.0, 0.0, 0));
        level.UseOrbitYawForTests = false;
        return ((level.Eye.X - level.MechWorld.X) / 16, (level.Eye.Y - level.MechWorld.Y) / 16, (level.Eye.Z - level.MechWorld.Z) / 16);
    }

    /// <summary>
    /// Drives one chase record through the production camera update
    /// (<see cref="ChaseCameraState.StepTransform"/>, gUpdateChaseCamera) until its eased pitch
    /// reaches <paramref name="targetPitch"/> at preset state <paramref name="state"/>, without
    /// stepping the world.
    /// </summary>
    private static void TiltRecord(ChaseCameraState record, MechBody body, int state, int targetPitch)
    {
        record.State = state;
        for (int i = 0; i < 256 && record.CameraPitch != targetPitch; i++)
            record.StepTransform(body.X, body.Y, body.Z, (body.X, body.Y, body.Z), body.Angle, 4, null);
        Assert.Equal(targetPitch, record.CameraPitch);
    }

    [ConftFact]
    public void SoloDrawnViewTakesRetailEyeAndRotationFromTheRecord()
    {
        // Production path through AdvanceSoloFrame + Render on CONFT solo.
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        for (int frame = 0; frame < 30; frame++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

        var record = scene.ChaseCamera;
        Assert.True(record.HasCamera);
        Assert.Equal(0x14A, record.CameraPitch);
        Assert.Equal((0, 0), record.ShakeOffsets);

        var camera = new LevelCamera();
        scene.Render(camera);
        var view = scene.LastView!.Value;
        Assert.Equal(record.Eye, scene.Eye);
        Assert.Equal(record.CameraPitch & 0xFFF, ViewPitchSteps(view));
        Assert.Equal(
            MatKey(RetailViewMatrix(record.CameraYaw, record.CameraPitch, record.Eye, scene.MechWorld)),
            MatKey(view));

        // Non-vacuity control: the retired 310 boom approximation diverges from the retail eye by
        // ~26,172 world units on this exact frame (581632, 38242, 691623 vs 581632, 59264, 676033).
        scene.UseBoomApproximationForTests = true;
        scene.Render(camera);
        var approxEye = scene.Eye;
        scene.UseBoomApproximationForTests = false;
        double gap = Math.Sqrt(
            Math.Pow(approxEye.X - record.Eye.X, 2) +
            Math.Pow(approxEye.Y - record.Eye.Y, 2) +
            Math.Pow(approxEye.Z - record.Eye.Z, 2));
        Assert.True(gap > 20_000, $"expected retired boom approximation to diverge by >20000 units, got {gap:F1}");

        // The caller's orbit yaw, elevation and distance are inert once the record exists.
        var flow = SoloSession();
        var level = flow.Level!;
        level.Render(flow.Camera);
        var soloView = level.LastView!.Value;
        Assert.Equal(level.ChaseCamera.Eye, level.Eye);
        Assert.Equal(
            MatKey(RetailViewMatrix(level.ChaseCamera.CameraYaw, level.ChaseCamera.CameraPitch,
                level.ChaseCamera.Eye, level.MechWorld)),
            MatKey(soloView));

        level.Render(flow.Camera with
        {
            Yaw = flow.Camera.Yaw + 33,
            Elevation = flow.Camera.Elevation + 15,
            Distance = flow.Camera.Distance + 0x400,
        });
        Assert.Equal(MatKey(soloView), MatKey(level.LastView!.Value));
        Assert.Equal(level.ChaseCamera.Eye, level.Eye);
    }

    [ConftFact]
    public void EachSplitPassDrawsItsOwnRecordEyeAndRotation()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        var p1 = level.Walker!;
        var p2 = level.SecondPlayer!;
        level.ChaseCamera.PlaceAtSpawn(p1.X, p1.Y, p1.Z, p1.Angle);
        level.SecondChaseCamera.PlaceAtSpawn(p2.X, p2.Y, p2.Z, p2.Angle);
        TiltRecord(level.SecondChaseCamera, p2, 4, 0x1AE);
        Assert.NotEqual(level.ChaseCamera.CameraPitch, level.SecondChaseCamera.CameraPitch);
        Assert.NotEqual((p1.X, p1.Z), (p2.X, p2.Z));
        Assert.NotEqual(p1.Angle, p2.Angle);

        level.RenderSplit(flow.Camera, flow.SecondCamera);
        var passes = level.LastSplitPasses;
        var views = new string[2];
        for (int v = 0; v < 2; v++)
        {
            var record = v == 0 ? level.ChaseCamera : level.SecondChaseCamera;
            var pass = passes[v]!;
            Assert.Equal((0, 0), record.ShakeOffsets);
            Assert.Equal(record.Eye, pass.Eye);
            Assert.Equal(record.CameraPitch & 0xFFF, ViewPitchSteps(pass.View));
            Assert.Equal(
                MatKey(RetailViewMatrix(record.CameraYaw, record.CameraPitch, record.Eye, pass.Pass.Origin)),
                MatKey(pass.View));
            views[v] = MatKey(pass.View);
        }
        Assert.NotEqual(views[0], views[1]);
    }

    [ConftFact]
    public void CallerElevationAndDistanceDriveTheViewOnlyBeforeTheRecordExists()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        Assert.False(scene.ChaseCamera.HasCamera);
        var pivot = RecoverPivot(scene);

        var camera = new LevelCamera(Yaw: 17.0, Elevation: 41.0, Distance: 0x1000);
        scene.Render(camera);
        var view = scene.LastView!.Value;
        double elevationDegrees = Math.Atan2(-view.W[5], view.W[4]) * 360.0 / (2.0 * Math.PI);
        Assert.Equal(41.0, elevationDegrees, 2);
        Assert.Equal(0x1000, DrawnBoomDistance(view, pivot));
    }
}
