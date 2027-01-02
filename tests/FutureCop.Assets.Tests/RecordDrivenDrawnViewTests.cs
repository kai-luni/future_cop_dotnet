using FcMainMenu;
using FutureCop.Assets;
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
            // Todo 316 N2: gResetActorAndPlaceView.c:250 places the spawn eye and seeds FollowHeight
            // (+0xD4) at gGetGroundHeight(&arg1->position, 0, 0, 0) before gInitPlayerUnit.c:216 adds +0x200.
            int spawnGroundY = LevelGround.Height(hk.Map, body.X, 0, body.Z, out _);
            Assert.Equal(spawnGroundY + 0x200, body.Y);
            Assert.Equal(spawnGroundY, cam.FollowHeight);
            var expectedSpawnEye = IndependentComputeCameraEye(body.X, spawnGroundY, body.Z,
                body.Angle, cam.CameraYaw, cam.CameraPitch,
                ChaseCameraState.ComputeBoomDistance(cam.CameraPitch),
                0, 0x4000, 0, zoom: 0, arg8: 0);
            var progressBiasSpawnEye = IndependentComputeCameraEye(body.X, spawnGroundY, body.Z,
                body.Angle, cam.CameraYaw, cam.CameraPitch,
                ChaseCameraState.ComputeBoomDistance(cam.CameraPitch),
                0, 0x4000, 0, zoom: 0, arg8: body.Progress);
            Assert.Equal(expectedSpawnEye, cam.Eye);
            Assert.True(EyeDistance(expectedSpawnEye, progressBiasSpawnEye) > 9_000,
                "expected hover-spawn arg8:0 eye to differ from the arg8:0x10000 eye by >9000 units");
        }
    }

    // Retail D_8009AD08[9..17] (asm/us/main.s:161709-161753) for independent verification of
    // gPlaceCameraFromPreset (func_8005678C) and gFindClearCameraPreset (func_80056870).
    private static readonly (short Yaw, short Pitch, int Distance)[] RetailPresetEntries9To17 =
    {
        (0x0600, 0x0200, 0xB000),               // 9
        (0x0A00, 0x0200, 0xB000),               // 10
        (0x0E00, 0x0200, 0xB000),               // 11
        (0x0200, 0x0200, 0xB000),               // 12
        (0x0200, 0x0300, 0x9000),               // 13
        (0x0600, 0x0300, 0x9000),               // 14
        (0x0A00, 0x0300, 0x9000),               // 15
        (unchecked((short)0xFE00), 0x0300, 0x9000), // 16
        (0x0000, 0x0200, 0xB000),               // 17
    };

    private static (int X, int Y, int Z) IndependentPresetEye(
        (int X, int Y, int Z) aimPoint, int heading, int presetSlot, int zoom, int heightBias)
    {
        var (yawOffset, pitch, distance) = RetailPresetEntries9To17[presetSlot - 9];
        int signedHeading = unchecked((short)heading);
        return IndependentComputeCameraEye(
            aimPoint.X, aimPoint.Y, aimPoint.Z,
            signedHeading, unchecked(signedHeading + yawOffset), pitch, distance,
            0, 0, 0, zoom, heightBias);
    }

    private static (int X, int Y, int Z) PlayerAimPointOf(LevelScene scene, MechBody body)
    {
        var main = scene.Parts[0];
        var basis = ScriptRender.Rotation(body.Angle, 0, body.Lift);
        var anchor = PlayerAssembly.Point(main.Model, body.Track.Frame, 0, basis);
        return (body.X + anchor.X, body.Y + anchor.Y, body.Z + anchor.Z);
    }

    /// <summary>
    /// Todo 316 N1 (Crime War form-change preset cut): in Crime War (<c>gGameSession-&gt;mode != 1</c>,
    /// <c>PrecinctAssaultSession.Split == 0</c>), while a form change runs (<c>info-&gt;mode</c> /
    /// <see cref="MechBody.Lock"/> <c>!= 0</c>), <c>gUpdateChaseCamera</c> (<c>gUpdateChaseCamera.c:265-271,296-299</c>)
    /// picks a clear random preset <c>9..16</c> once via <c>gFindClearCameraPreset</c>
    /// (<c>gFindClearCameraPreset.c:54-79</c>), commits it via <c>gPlaceCameraFromPreset</c>
    /// (<c>gPlaceCameraFromPreset.c:72-86</c>), skips shake jitter/decay (<c>goto done</c>), and
    /// clears <c>info-&gt;selected</c> back to <c>0</c> when the form change ends. Precinct Assault
    /// (<c>Split == 1</c>) must stay on the normal chase camera throughout the morph.
    /// </summary>
    [RetailFact]
    public void CrimeWarFormChangeCutsToClearPreset9To16AndSkipsShakeDecay()
    {
        string lax1Path = RetailMissions.Find("CW/LAX1.MIS")!;

        var cw = new LevelScene(lax1Path);
        cw.EnableMechMovement();
        cw.EnableFiring(new PrecinctAssaultSession { Split = 0 });
        var walker = cw.Walker!;
        var cam = cw.ChaseCamera;

        // Trigger the L1+R1 form chord through the production solo frame path on CW/LAX1.MIS.
        cw.HeldPadWord = MechPlayer.FormChord;
        cw.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, MechPlayer.FormChord, AnalogPad.Digital);
        cw.HeldPadWord = 0;

        Assert.NotEqual(0, walker.Lock);
        Assert.InRange(cam.SelectedPreset, 9, 16);
        int chosenSlot = cam.SelectedPreset;
        var (yawOffset, expectedPitch, _) = RetailPresetEntries9To17[chosenSlot - 9];
        var aim0 = PlayerAimPointOf(cw, walker);
        var expectedEye0 = IndependentPresetEye(aim0, walker.Angle, chosenSlot, cam.Zoom, walker.Progress);
        Assert.Equal(unchecked((short)walker.Angle + yawOffset), cam.CameraYaw);
        Assert.Equal(expectedPitch, cam.CameraPitch);
        Assert.Equal(expectedEye0, cam.Eye);

        // Drawn view on this preset-cut frame uses the exact preset-placed eye and rotation.
        cw.Render(new LevelCamera());
        Assert.Equal(expectedEye0, cw.Eye);
        Assert.Equal(
            MatKey(RetailViewMatrix(cam.CameraYaw, cam.CameraPitch, expectedEye0, cw.MechWorld)),
            MatKey(cw.LastView!.Value));

        // Add camera shake while the preset cut is active: gUpdateChaseCamera.c:297-299 jumps to
        // done, skipping both shake jitter and shake decay, and SelectedPreset stays latched on
        // chosenSlot without re-rolling.
        cam.AddShake(0x80);
        int shakeBefore = cam.Shake;
        Assert.True(shakeBefore > 0);
        int heldFrames = 0;
        for (int step = 0; step < 400 && walker.Lock != 0; step++)
        {
            cw.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            if (walker.Lock != 0)
            {
                Assert.Equal(chosenSlot, cam.SelectedPreset);
                Assert.Equal(shakeBefore, cam.Shake);
                Assert.Equal((0, 0), cam.ShakeOffsets);
                var aim = PlayerAimPointOf(cw, walker);
                Assert.Equal(IndependentPresetEye(aim, walker.Angle, chosenSlot, cam.Zoom, walker.Progress), cam.Eye);
                heldFrames++;
            }
        }
        Assert.True(heldFrames > 10, $"expected preset {chosenSlot} to stay latched across morph frames, got {heldFrames}");
        Assert.Equal(0, walker.Lock);
        Assert.Equal(0, cam.SelectedPreset);

        // Once the morph ends, normal chase-camera update runs and decays shake.
        int shakeAfterMorphEnd = cam.Shake;
        cw.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Equal(0, cam.SelectedPreset);
        Assert.Equal(shakeAfterMorphEnd - RetailClock.TicksPerFrame, cam.Shake);

        // Control: the same mission/morph under Precinct Assault (gGameSession->mode == 1) must
        // NOT enter the preset-placement branch.
        var pa = new LevelScene(lax1Path);
        pa.EnableMechMovement();
        pa.EnableFiring(new PrecinctAssaultSession { Split = 1 });
        pa.HeldPadWord = MechPlayer.FormChord;
        pa.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, MechPlayer.FormChord, AnalogPad.Digital);
        pa.HeldPadWord = 0;
        Assert.NotEqual(0, pa.Walker!.Lock);
        Assert.Equal(0, pa.ChaseCamera.SelectedPreset);
        Assert.Equal(0x14A, pa.ChaseCamera.CameraPitch);
    }

    /// <summary>
    /// Todo 316 N1 (resupply-pad <c>+0xA0</c> lock word -&gt; preset 17): tracing <c>asm/us/main.s</c>
    /// proves the sole non-zero writer of <c>info-&gt;lock</c> (<c>obj-&gt;unkAC + 0xA0</c>) is
    /// <c>gUpdateResupplyEntity</c> (<c>gUpdateResupplyEntity.c:175,187</c>, <c>asm/us/main.s:38685,38721</c>):
    /// a type-32 resupply pad writes <c>1</c> on the first tick of state 5 (<c>unkCC == 0x190</c>)
    /// for a class-1 player owner and clears it to <c>0</c> when <c>unkCC &lt;= 0</c>. Driving a real
    /// shipped <c>CW/LAX1.MIS</c> type-32 pad through proximity states 0 -&gt; 1 -&gt; 2 -&gt; 5 -&gt; 3 on
    /// the production <see cref="LevelScene.AdvanceSoloFrame"/> path must cut <see cref="LevelScene.ChaseCamera"/>
    /// to preset 17 while the countdown drains and clear back to 0 when state 3 begins.
    /// </summary>
    [RetailFact]
    public void ShippedResupplyPadPayoutLocksChaseCameraToPreset17UntilCountdownExpires()
    {
        static void StepWithButtons(LevelScene level, PadButtons buttons)
        {
            var words = new uint[2];
            MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
            uint translated = MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
            level.HeldButtons = buttons;
            level.HeldPadWord = translated;
            level.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, translated, AnalogPad.Digital);
        }

        string lax1Path = RetailMissions.Find("CW/LAX1.MIS")!;
        var scene = new LevelScene(lax1Path);
        scene.EnableMechMovement();
        scene.EnableFiring(new PrecinctAssaultSession { Split = 0 });

        var walker = scene.Walker!;
        var cam = scene.ChaseCamera;
        var pad = scene.Entities!.Units.OfType<ResupplyActorEntity>().First();

        // Stand the player on the first shipped CW/LAX1.MIS type-32 pad and alternate L1 presses
        // (gTestEntityFieldMatch state-2 requires the L1 press edge, 8002F8B8.c:110-126) so
        // OfferResupplyContacts drives states 0 -> 1 -> 2 -> 5.
        walker.X = pad.X;
        walker.Y = pad.Y;
        walker.Z = pad.Z;

        StepWithButtons(scene, PadButtons.L1);
        Assert.Equal(1, pad.State);
        for (int i = 0; i < 260 && pad.State != 5; i++)
            StepWithButtons(scene, i % 2 == 0 ? PadButtons.None : PadButtons.L1);

        Assert.Equal(5, pad.State);
        // On the exact frame OfferResupplyContacts latches state 5, BroadcastMessage6 has not yet
        // run gUpdateResupplyEntity's payout tick, so Countdown == 0x190 and +0xA0 is still 0.
        Assert.Equal(ResupplyActorEntity.LatchedCountdown, pad.Countdown);
        Assert.Equal(0, cam.SelectedPreset);

        // Next frame: BroadcastMessage6 runs gUpdateResupplyEntity (sets +0xA0 = 1, drains Countdown
        // from 0x190 to 0x18C), then gUpdateChaseCamera selects preset 17.
        StepWithButtons(scene, PadButtons.None);
        Assert.Equal(1, pad.Payouts);
        Assert.Equal(5, pad.State);
        Assert.Equal(ResupplyActorEntity.LatchedCountdown - RetailClock.TicksPerFrame, pad.Countdown);
        Assert.Equal(17, cam.SelectedPreset);

        var (yaw17, pitch17, _) = RetailPresetEntries9To17[17 - 9];
        var aim = PlayerAimPointOf(scene, walker);
        var expectedEye17 = IndependentPresetEye(aim, walker.Angle, 17, cam.Zoom, walker.Progress);
        Assert.Equal(unchecked((short)walker.Angle + yaw17), cam.CameraYaw);
        Assert.Equal(pitch17, cam.CameraPitch);
        Assert.Equal(expectedEye17, cam.Eye);

        scene.Render(new LevelCamera());
        Assert.Equal(expectedEye17, scene.Eye);
        Assert.Equal(
            MatKey(RetailViewMatrix(cam.CameraYaw, cam.CameraPitch, expectedEye17, scene.MechWorld)),
            MatKey(scene.LastView!.Value));

        // Drain the rest of the 0x190 countdown: preset 17 holds throughout state 5 and clears the
        // exact frame BroadcastMessage6 drains Countdown <= 0 (gUpdateResupplyEntity.c:187 -> state 3).
        int lockedFrames = 1;
        for (int i = 0; i < 200 && pad.State == 5; i++)
        {
            StepWithButtons(scene, PadButtons.None);
            if (pad.State == 5)
            {
                Assert.Equal(17, cam.SelectedPreset);
                lockedFrames++;
            }
        }
        Assert.Equal(ResupplyActorEntity.LatchedCountdown / RetailClock.TicksPerFrame - 1, lockedFrames);
        Assert.Equal(3, pad.State);
        Assert.Equal(0, cam.SelectedPreset);
    }

    /// <summary>
    /// Todo 316 N2 (spawn eye y and FollowHeight at pre-lift <c>gGetGroundHeight</c>): retail calls
    /// <c>gResetActorAndPlaceView</c> (<c>gResetActorAndPlaceView.c:249-250,278,287</c>) at
    /// <c>gInitPlayerUnit.c:192</c>, placing the spawn eye and seeding <c>FollowHeight</c> (+0xD4)
    /// from <c>gGetGroundHeight(&amp;arg1-&gt;position, 0, 0, 0)</c> (spawn record y = 0) before
    /// <c>gInitPlayerUnit.c:216</c> sets <c>obj-&gt;pos.y = gQuerySurfaceHeight + 0x200</c>.
    /// On single-surface spawns like <c>PA/CONFT.MIS</c> this is a -0x200 y shift (528.2 world units
    /// on the eye); on multi-surface bridge spawns like <c>CW/M3A.MIS</c>, <c>gGetGroundHeight(y=0)</c>
    /// lands on the lower ground (-21483 / -21218) instead of the upper bridge (5632 + 0x200), a ~28.5k
    /// world-unit spawn-eye difference. The first <see cref="ChaseCameraState.StepTransform"/> still
    /// overwrites the eye.
    /// </summary>
    [RetailFact]
    public void SpawnEyeAndFollowHeightUsePreLiftGroundHeightBeforeFirstStep()
    {
        foreach (string mission in new[] { "PA/CONFT.MIS", "CW/M3A.MIS" })
        {
            var scene = new LevelScene(RetailMissions.Find(mission)!);
            scene.EnableMechMovement();
            scene.EnableSecondPlayer();

            foreach (var (body, cam) in new[] { (scene.Walker!, scene.ChaseCamera), (scene.SecondPlayer!, scene.SecondChaseCamera) })
            {
                int preLiftY = LevelGround.Height(scene.Map, body.X, 0, body.Z, out _);
                Assert.NotEqual(body.Y, preLiftY);
                Assert.Equal(preLiftY, cam.FollowHeight);

                var expectedPreLiftEye = IndependentComputeCameraEye(body.X, preLiftY, body.Z,
                    body.Angle, cam.CameraYaw, cam.CameraPitch,
                    ChaseCameraState.ComputeBoomDistance(cam.CameraPitch),
                    0, 0x4000, 0, zoom: 0, arg8: 0);
                var liftedEye = IndependentComputeCameraEye(body.X, body.Y, body.Z,
                    body.Angle, cam.CameraYaw, cam.CameraPitch,
                    ChaseCameraState.ComputeBoomDistance(cam.CameraPitch),
                    0, 0x4000, 0, zoom: 0, arg8: 0);

                Assert.Equal(expectedPreLiftEye, cam.Eye);
                Assert.NotEqual(liftedEye, cam.Eye);

                if (mission == "CW/M3A.MIS")
                {
                    Assert.Equal(5632 + 0x200, body.Y);
                    Assert.True(preLiftY < -20_000, $"expected CW/M3A.MIS lower-surface gGetGroundHeight, got {preLiftY}");
                    Assert.True(EyeDistance(expectedPreLiftEye, liftedEye) > 28_000);
                }
                else
                {
                    Assert.Equal(body.Y - 0x200, preLiftY);
                    Assert.True(EyeDistance(expectedPreLiftEye, liftedEye) > 520);
                }
            }

            // First StepTransform still overwrites the eye from the live frame state (on CW/M3A.MIS,
            // both the spring step toward body.Y and hover progress arg8 = 0x10000 move the eye).
            var p1Before = scene.ChaseCamera.Eye;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            if (mission == "CW/M3A.MIS")
                Assert.NotEqual(p1Before, scene.ChaseCamera.Eye);
            else
                Assert.Equal(
                    IndependentComputeCameraEye(scene.Walker!.X, scene.ChaseCamera.FollowHeight, scene.Walker.Z,
                        scene.Walker.Angle, scene.ChaseCamera.CameraYaw, scene.ChaseCamera.CameraPitch,
                        ChaseCameraState.ComputeBoomDistance(scene.ChaseCamera.CameraPitch),
                        0, 0x4000, 0, scene.ChaseCamera.Zoom, arg8: scene.Walker.Progress),
                    scene.ChaseCamera.Eye);
        }
    }
}
