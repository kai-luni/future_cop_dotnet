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
    /// Independent C computation of <c>gComputeCameraEye</c> (<c>func_8005612C</c>,
    /// <c>src/game/gpu-2d-hud/gComputeCameraEye.c:103-182</c>) using explicit <paramref name="arg8"/>
    /// (<c>state+0xBC</c> / <c>MechBody.Progress</c>) without calling <see cref="ChaseCameraState"/>.
    /// </summary>
    private static (int X, int Y, int Z) IndependentComputeCameraEye(
        int posX, int posY, int posZ,
        int heading, int angle, int pitch, int distance,
        int offsetX, int offsetY, int offsetZ,
        int zoom, int arg8)
    {
        static int Fmul(int a, int b) => unchecked((int)(((long)a * b) >> 16));
        static int Ufmul(uint a, uint b) => unchecked((int)(((ulong)a * b) >> 16));

        var (sinH, cosH) = MechMath.SinCos(heading);
        int f = 0x100 - (zoom / 2);
        int vx = (offsetX * f) / 256;
        int vy = (offsetY * f) / 256 - ((arg8 * 21 * 256) >> 16);
        int vz = (offsetZ * f) / 256;
        vy = unchecked(vy + posY);
        distance = unchecked(distance + posY / 2);

        var (sinP, cosP) = MechMath.SinCos(pitch);
        int scale;
        if (cosP > 0)
        {
            scale = sinP > 0
                ? Ufmul((uint)cosP, 0x80000000u / (uint)(sinP >> 1))
                : -Ufmul((uint)cosP, 0x80000000u / (uint)((-sinP) >> 1));
        }
        else
        {
            scale = sinP <= 0
                ? Ufmul((uint)(-cosP), 0x80000000u / (uint)((-sinP) >> 1))
                : -Ufmul((uint)(-cosP), 0x80000000u / (uint)(sinP >> 1));
        }
        scale = Fmul(unchecked(distance - vy), scale);
        if (scale < 0) scale = unchecked(-scale);

        int rx = unchecked(Fmul(cosH, vz) - Fmul(sinH, vx));
        int rz = unchecked(Fmul(sinH, vz) + Fmul(cosH, vx));
        var (sinA, cosA) = MechMath.SinCos(angle);
        int outX = unchecked(rz + posX - Fmul(scale, sinA));
        int outZ = unchecked((rx + posZ) - Fmul(scale, cosA));
        return (outX, distance, outZ);
    }

    private static double EyeDistance((int X, int Y, int Z) a, (int X, int Y, int Z) b) =>
        Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2) + Math.Pow(a.Z - b.Z, 2));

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
            record.StepTransform(body.X, body.Y, body.Z, (body.X, body.Y, body.Z), body.Angle, 4, null, body.Progress);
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
        level.ChaseCamera.PlaceAtSpawn(p1.X, p1.Y, p1.Z, p1.Angle, p1.Progress);
        level.SecondChaseCamera.PlaceAtSpawn(p2.X, p2.Y, p2.Z, p2.Angle, p2.Progress);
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

    /// <summary>
    /// PR #90 round 2 Finding 1: <c>gUpdateChaseCamera</c> (<c>gUpdateChaseCamera.c:371,399,418,511</c>)
    /// passes the player's form-change progress (<c>state+0xBC</c> / <see cref="MechBody.Progress"/>)
    /// as <c>gComputeCameraEye</c>'s <c>arg8</c> height bias. Driving the L1+R1 morph through the
    /// production <see cref="LevelScene.AdvanceSoloFrame"/> path must match an independent C
    /// computation with <c>arg8 = walker.Progress</c> on every intermediate morph frame and at full
    /// hover (<c>0x10000</c>), shifting the eye ~9.7k world units farther back at CONFT pitch
    /// <c>0x14A</c> compared to <c>arg8 = 0</c>.
    /// </summary>
    [ConftFact]
    public void SoloHoverMorphPassesProgressHeightBiasIntoChaseCameraEye()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        var walker = scene.Walker!;
        var record = scene.ChaseCamera;

        Assert.Equal(0, walker.Form);
        Assert.Equal(0, walker.Progress);
        Assert.Equal(0x14A, record.CameraPitch);
        Assert.Equal(
            IndependentComputeCameraEye(walker.X, record.FollowHeight, walker.Z,
                walker.Angle, record.CameraYaw, record.CameraPitch,
                ChaseCameraState.ComputeBoomDistance(record.CameraPitch),
                0, 0x4000, 0, record.Zoom, arg8: 0),
            record.Eye);

        // Trigger the L1+R1 form chord through the production solo frame path (gUpdatePlayerFormAndMotion.c:177-237).
        scene.HeldPadWord = MechPlayer.FormChord;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, MechPlayer.FormChord, AnalogPad.Digital);
        scene.HeldPadWord = 0;

        int midMorphChecks = 0;
        for (int step = 0; step < 400 && (walker.Lock != 0 || walker.Progress < PlayerForm.FullProgress); step++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            Assert.Equal((0, 0), record.ShakeOffsets);
            Assert.Equal(0, record.Zoom);
            Assert.Equal(1, record.CurrentSlot);

            if (walker.Progress > 0 && walker.Progress < PlayerForm.FullProgress)
            {
                var expected = IndependentComputeCameraEye(walker.X, record.FollowHeight, walker.Z,
                    walker.Angle, record.CameraYaw, record.CameraPitch,
                    ChaseCameraState.ComputeBoomDistance(record.CameraPitch),
                    0, 0x4000, 0, record.Zoom, arg8: walker.Progress);
                var biasZero = IndependentComputeCameraEye(walker.X, record.FollowHeight, walker.Z,
                    walker.Angle, record.CameraYaw, record.CameraPitch,
                    ChaseCameraState.ComputeBoomDistance(record.CameraPitch),
                    0, 0x4000, 0, record.Zoom, arg8: 0);
                Assert.Equal(expected, record.Eye);
                Assert.NotEqual(biasZero, record.Eye);
                midMorphChecks++;
            }
        }

        Assert.True(midMorphChecks > 0, "expected intermediate morph frames with 0 < Progress < 0x10000");
        Assert.Equal(1, walker.Form);
        Assert.Equal(0, walker.Lock);
        Assert.Equal(PlayerForm.FullProgress, walker.Progress);

        // One more settled hover frame on the production path, then render and verify Eye + view matrix.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Equal((0, 0), record.ShakeOffsets);
        Assert.Equal(0, record.Zoom);
        Assert.Equal(1, record.CurrentSlot);
        Assert.Equal(0x14A, record.CameraPitch);

        var expectedHoverEye = IndependentComputeCameraEye(walker.X, record.FollowHeight, walker.Z,
            walker.Angle, record.CameraYaw, record.CameraPitch,
            ChaseCameraState.ComputeBoomDistance(record.CameraPitch),
            0, 0x4000, 0, record.Zoom, arg8: walker.Progress);
        var biasZeroHoverEye = IndependentComputeCameraEye(walker.X, record.FollowHeight, walker.Z,
            walker.Angle, record.CameraYaw, record.CameraPitch,
            ChaseCameraState.ComputeBoomDistance(record.CameraPitch),
            0, 0x4000, 0, record.Zoom, arg8: 0);

        Assert.Equal(expectedHoverEye, record.Eye);
        double shift = EyeDistance(expectedHoverEye, biasZeroHoverEye);
        Assert.True(shift > 9_000, $"expected full-hover heightBias shift >9000 units at pitch 0x14A, got {shift:F1}");

        scene.Render(new LevelCamera());
        Assert.Equal(record.Eye, scene.Eye);
        Assert.Equal(
            MatKey(RetailViewMatrix(record.CameraYaw, record.CameraPitch, record.Eye, scene.MechWorld)),
            MatKey(scene.LastView!.Value));
    }

    /// <summary>
    /// PR #90 round 2 Finding 1 for both players and hover spawns:
    /// 1) Morphing P2 to hover on CONFT 2P through <see cref="LevelScene.AdvanceSplitFrame"/> feeds
    /// <c>p2.Progress</c> into <see cref="LevelScene.SecondChaseCamera"/> while P1 stays at bias 0,
    /// and <see cref="LevelScene.RenderSplit"/> draws each pass from its own retail eye.
    /// 2) Spawning both players in a shipped negative-heading hover mission (<c>PA/HK.MIS</c>)
    /// leaves <c>Progress = 0x10000</c> on the bodies but places both spawn eyes with height
    /// bias 0, because retail clears <c>state+0xBC</c> before the spawn eye call
    /// (<c>gResetActorAndPlaceView.c:241,278-281</c>; the hover value is written only later by
    /// <c>gResetCompoundEntityAnimation.c:127-129</c>).
    /// </summary>
    [ConftFact]
    public void SplitHoverMorphAndHoverSpawnPassProgressHeightBiasForBothPlayers()
    {
        // Part A: CONFT 2P split session — morph P2 to hover while P1 remains in walker form.
        var flow = SplitSession();
        var level = flow.Level!;
        var p1 = level.Walker!;
        var p2 = level.SecondPlayer!;

        level.SecondHeldPadWord = MechPlayer.FormChord;
        level.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, MechPlayer.FormChord, AnalogPad.Digital);
        level.SecondHeldPadWord = 0;

        for (int step = 0; step < 400 && (p2.Lock != 0 || p2.Progress < PlayerForm.FullProgress); step++)
            level.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

        Assert.Equal(0, p1.Progress);
        Assert.Equal(1, p2.Form);
        Assert.Equal(0, p2.Lock);
        Assert.Equal(PlayerForm.FullProgress, p2.Progress);

        // Let P2's sight-line fallback settle back to the primary preset (pitch 0x14A and offset lerp
        // from (0, 0, 0x2000) to (0, 0x4000, 0) at 5*elapsed<<4 = 320/frame, ~58 frames) so the
        // independent C computation uses the settled preset offset verbatim.
        for (int step = 0; step < 200 && level.SecondChaseCamera.CameraPitch != 0x14A; step++)
            level.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        for (int step = 0; step < 60; step++)
            level.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Equal((0, 0), level.ChaseCamera.ShakeOffsets);
        Assert.Equal((0, 0), level.SecondChaseCamera.ShakeOffsets);
        Assert.Equal(1, level.ChaseCamera.CurrentSlot);
        Assert.Equal(1, level.SecondChaseCamera.CurrentSlot);
        Assert.Equal(0x14A, level.ChaseCamera.CameraPitch);
        Assert.Equal(0x14A, level.SecondChaseCamera.CameraPitch);

        var expectedP1Eye = IndependentComputeCameraEye(p1.X, level.ChaseCamera.FollowHeight, p1.Z,
            p1.Angle, level.ChaseCamera.CameraYaw, level.ChaseCamera.CameraPitch,
            ChaseCameraState.ComputeBoomDistance(level.ChaseCamera.CameraPitch),
            0, 0x4000, 0, level.ChaseCamera.Zoom, arg8: p1.Progress);
        var expectedP2Eye = IndependentComputeCameraEye(p2.X, level.SecondChaseCamera.FollowHeight, p2.Z,
            p2.Angle, level.SecondChaseCamera.CameraYaw, level.SecondChaseCamera.CameraPitch,
            ChaseCameraState.ComputeBoomDistance(level.SecondChaseCamera.CameraPitch),
            0, 0x4000, 0, level.SecondChaseCamera.Zoom, arg8: p2.Progress);
        var biasZeroP2Eye = IndependentComputeCameraEye(p2.X, level.SecondChaseCamera.FollowHeight, p2.Z,
            p2.Angle, level.SecondChaseCamera.CameraYaw, level.SecondChaseCamera.CameraPitch,
            ChaseCameraState.ComputeBoomDistance(level.SecondChaseCamera.CameraPitch),
            0, 0x4000, 0, level.SecondChaseCamera.Zoom, arg8: 0);

        Assert.Equal(expectedP1Eye, level.ChaseCamera.Eye);
        Assert.Equal(expectedP2Eye, level.SecondChaseCamera.Eye);
        Assert.True(EyeDistance(expectedP2Eye, biasZeroP2Eye) > 9_000,
            "expected P2 full-hover heightBias shift >9000 units");

        level.RenderSplit(flow.Camera, flow.SecondCamera);
        var passes = level.LastSplitPasses;
        Assert.Equal(expectedP1Eye, passes[0]!.Eye);
        Assert.Equal(expectedP2Eye, passes[1]!.Eye);
        Assert.Equal(
            MatKey(RetailViewMatrix(level.ChaseCamera.CameraYaw, level.ChaseCamera.CameraPitch,
                expectedP1Eye, passes[0]!.Pass.Origin)),
            MatKey(passes[0]!.View));
        Assert.Equal(
            MatKey(RetailViewMatrix(level.SecondChaseCamera.CameraYaw, level.SecondChaseCamera.CameraPitch,
                expectedP2Eye, passes[1]!.Pass.Origin)),
            MatKey(passes[1]!.View));

        // Part B: PA/HK.MIS negative-heading hover spawn — both players carry Progress = 0x10000,
        // but retail clears +0xBC before the spawn eye call (gResetActorAndPlaceView.c:241,278-281),
        // so each PlaceAtSpawn eye equals the independent computation with arg8: 0 and differs from
        // the arg8: 0x10000 version by more than 9,000 units.
        string disc = LevelTerrainTests.FindDisc()!;
        string hkPath = Path.Combine(disc, "PA", "HK.MIS");
        Assert.True(File.Exists(hkPath), $"expected shipped PA/HK.MIS at {hkPath}");
        var hk = new LevelScene(hkPath);
        hk.EnableMechMovement();
        hk.EnableSecondPlayer();

        foreach (var (body, cam) in new[] { (hk.Walker!, hk.ChaseCamera), (hk.SecondPlayer!, hk.SecondChaseCamera) })
        {
            Assert.Equal(1, body.Form);
            Assert.Equal(PlayerForm.FullProgress, body.Progress);
            var expectedSpawnEye = IndependentComputeCameraEye(body.X, body.Y, body.Z,
                body.Angle, cam.CameraYaw, cam.CameraPitch,
                ChaseCameraState.ComputeBoomDistance(cam.CameraPitch),
                0, 0x4000, 0, zoom: 0, arg8: 0);
            var progressBiasSpawnEye = IndependentComputeCameraEye(body.X, body.Y, body.Z,
                body.Angle, cam.CameraYaw, cam.CameraPitch,
                ChaseCameraState.ComputeBoomDistance(cam.CameraPitch),
                0, 0x4000, 0, zoom: 0, arg8: body.Progress);
            Assert.Equal(expectedSpawnEye, cam.Eye);
            Assert.True(EyeDistance(expectedSpawnEye, progressBiasSpawnEye) > 9_000,
                "expected hover-spawn arg8:0 eye to differ from the arg8:0x10000 eye by >9000 units");
        }
    }
}
