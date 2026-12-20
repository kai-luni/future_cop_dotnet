using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Record-driven camera: the drawn view of a pass takes its elevation and boom distance from that pass's own
/// chase-camera record - the eased <see cref="ChaseCameraState.CameraPitch"/> and the
/// gComputeBoomDistance boom with the gUpdateChaseCamera.c:513 zoom term along axis70 - instead of
/// the caller's <see cref="LevelCamera"/> elevation/distance, for the solo pass and both split
/// passes through the shared RenderPassBody/DrawnView path. The elevation is read back from the
/// submitted view rows (atan2 of the pitched rows, the way SplitScreenViewTests.ViewYaw reads the
/// yaw) and the boom from the submitted translation, not rebuilt through the port's own helper, so
/// a pass that falls back to the caller's orbit elevation/distance once its record exists fails.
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
    /// The drawn elevation in 4096-step units, read back from the submitted rows: ViewTransform.Turn
    /// carries cos E at r11 (W[4]) and -sin E at r21 (W[5]) for the drawn elevation E, and camera
    /// row i component j is W[i + 3j].
    /// </summary>
    private static int ViewPitchSteps(Gte.Mat view) =>
        (int)Math.Round(Math.Atan2(-view.W[5], view.W[4]) * 4096.0 / (2.0 * Math.PI)) & 0xFFF;

    /// <summary>
    /// The drawn boom distance in model units, read back exactly from the submitted translation:
    /// ViewTransform.Turn puts the pivot on the optical axis at the distance, so
    /// tz = -((row2 . pivot) &gt;&gt; 16) + distance with Tz = tz &lt;&lt; 4 and row 2 = (W[2], W[5], W[8]).
    /// Shake-free frames only (the shake projection would also move Tz).
    /// </summary>
    private static int DrawnBoomDistance(Gte.Mat view, (int X, int Y, int Z) pivot) =>
        (view.Tz >> 4) + (int)(((long)view.W[2] * pivot.X + (long)view.W[5] * pivot.Y + (long)view.W[8] * pivot.Z) >> 16);

    /// <summary>
    /// The mech pivot in model units, recovered exactly through the production path: with the orbit
    /// control on and a zero caller camera the view is the identity rotation at distance 0, so the
    /// published eye is the pass origin plus 16x the pivot.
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
    /// stepping the world. The map is null so the sight-line probe arm is skipped and the tilt
    /// isolates the pitch/boom source.
    /// </summary>
    private static void TiltRecord(ChaseCameraState record, MechBody body, int state, int targetPitch)
    {
        record.State = state;
        for (int i = 0; i < 256 && record.CameraPitch != targetPitch; i++)
            record.StepTransform(body.X, body.Y, body.Z, (body.X, body.Y, body.Z), body.Angle, 4, null);
        Assert.Equal(targetPitch, record.CameraPitch);
    }

    [ConftFact]
    public void SoloDrawnViewTakesEasedPitchAndBoomFromTheRecord()
    {
        var flow = SoloSession();
        var level = flow.Level!;
        var record = level.ChaseCamera;
        Assert.True(record.HasCamera);
        Assert.Equal((0, 0), record.ShakeOffsets);
        var pivot = RecoverPivot(level);

        level.Render(flow.Camera);
        var view = level.LastView!.Value;
        Assert.Equal(record.CameraPitch & 0xFFF, ViewPitchSteps(view));
        int recordBoom = (ChaseCameraState.ComputeBoomDistance(record.CameraPitch) - unchecked(record.Zoom << 7)) / 16;
        Assert.Equal(recordBoom, DrawnBoomDistance(view, pivot));

        // The caller's orbit yaw, elevation and distance are inert once the record exists; a pass
        // that falls back to them fails this arm.
        level.Render(flow.Camera with
        {
            Yaw = flow.Camera.Yaw + 33,
            Elevation = flow.Camera.Elevation + 15,
            Distance = flow.Camera.Distance + 0x400,
        });
        Assert.Equal(MatKey(view), MatKey(level.LastView!.Value));
    }

    [ConftFact]
    public void EachSplitPassDrawsItsOwnRecordPitchAndBoom()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        var p1 = level.Walker!;
        var p2 = level.SecondPlayer!;
        // Re-place both records at their spawn state, then tilt player 2's record to preset state 4
        // (D_8009AD08 entry 5, pitch 0x1AE) through the production camera update, so the two passes
        // carry deliberately different eased pitches and booms at different positions and headings.
        level.ChaseCamera.PlaceAtSpawn(p1.X, p1.Y, p1.Z, p1.Angle);
        level.SecondChaseCamera.PlaceAtSpawn(p2.X, p2.Y, p2.Z, p2.Angle);
        TiltRecord(level.SecondChaseCamera, p2, 4, 0x1AE);
        Assert.NotEqual(level.ChaseCamera.CameraPitch, level.SecondChaseCamera.CameraPitch);
        Assert.NotEqual((p1.X, p1.Z), (p2.X, p2.Z));
        Assert.NotEqual(p1.Angle, p2.Angle);
        var pivot = RecoverPivot(level);

        level.RenderSplit(flow.Camera, flow.SecondCamera);
        var passes = level.LastSplitPasses;
        var views = new string[2];
        for (int v = 0; v < 2; v++)
        {
            var record = v == 0 ? level.ChaseCamera : level.SecondChaseCamera;
            var pass = passes[v]!;
            Assert.Equal((0, 0), record.ShakeOffsets);
            Assert.Equal(record.CameraPitch & 0xFFF, ViewPitchSteps(pass.View));
            int recordBoom = (ChaseCameraState.ComputeBoomDistance(record.CameraPitch) - unchecked(record.Zoom << 7)) / 16;
            Assert.Equal(recordBoom, DrawnBoomDistance(pass.View, pivot));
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
