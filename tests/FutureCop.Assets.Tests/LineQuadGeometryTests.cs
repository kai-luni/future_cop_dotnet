using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 124: tests for gBuildLineQuad (func_80015830, src/game/renderer-scene/gBuildLineQuad.c:67)
/// reached from gPrepareModelPart case 7 (src/game/renderer-scene/gPrepareModelPart.c:193).
/// </summary>
public class LineQuadGeometryTests
{
    private static int Pack(int x, int y) => ((y & 0xFFFF) << 16) | (x & 0xFFFF);
    private static int Sx(int xy) => (short)xy;
    private static int Sy(int xy) => (short)(xy >> 16);

    /// <summary>
    /// Transfers tests/host/leaf_render_harness.c:254 (@leaf 80015830) to ModelRender.PartPrep case 7:
    /// horizontal edge (16/8 half widths, depth mean 0x300), vertical edge, 3-4-5 diagonal
    /// (perpendicular, offset length within 4% of half width), zero-length edge without offset,
    /// and bit-0 clip rejection.
    /// </summary>
    [Fact]
    public void BuildLineQuad_MatchesLeafRenderFixture()
    {
        const int type7Flags = 7 << 8;
        var vtx = new ScreenVertex[4];
        var widths = new short[8];
        byte ia = 1, ib = 2, ic = 3, id = 5;

        // Horizontal edge (0,0,0x200) -> (1024,0,0x400), widths 16/16 -> offsets 16 and 8, depth 0x300.
        widths[ic] = 16;
        widths[id] = 16;
        vtx[ia] = new ScreenVertex(Pack(0, 0), 0x200, 0);
        vtx[ib] = new ScreenVertex(Pack(1024, 0), 0x400, 0);
        Assert.True(ModelRender.PartPrep(type7Flags, ia, ib, ic, id, vtx, widths, 0, out var hWork));
        Assert.Equal(0x300, hWork.Z);
        Assert.Equal(0, Sx(hWork.Xy0));
        Assert.Equal(16, Math.Abs(Sy(hWork.Xy0)));
        Assert.Equal(-Sy(hWork.Xy0), Sy(hWork.Xy1));
        Assert.Equal(1024, Sx(hWork.Xy2));
        Assert.Equal(8, Math.Abs(Sy(hWork.Xy2)));
        Assert.Equal(-Sy(hWork.Xy2), Sy(hWork.Xy3));
        Assert.Equal(Sy(hWork.Xy0) > 0, Sy(hWork.Xy2) > 0);

        // Vertical edge (0,0,0x200) -> (0,1024,0x200), widths 16/8 -> offsets 16 and 8, depth 0x200.
        vtx[ib] = new ScreenVertex(Pack(0, 1024), 0x200, 0);
        widths[id] = 8;
        Assert.True(ModelRender.PartPrep(type7Flags, ia, ib, ic, id, vtx, widths, 0, out var vWork));
        Assert.Equal(0, Sy(vWork.Xy0));
        Assert.Equal(16, Math.Abs(Sx(vWork.Xy0)));
        Assert.Equal(-Sx(vWork.Xy0), Sx(vWork.Xy1));
        Assert.Equal(8, Math.Abs(Sx(vWork.Xy2)));
        Assert.Equal(1024, Sy(vWork.Xy2));
        Assert.Equal(-Sx(vWork.Xy2), Sx(vWork.Xy3));
        Assert.Equal(0x200, vWork.Z);

        // 3-4-5 diagonal (0,0)->(600,800), width 100 at both ends (Euclidean check within 4%).
        vtx[ib] = new ScreenVertex(Pack(600, 800), 0x200, 0);
        widths[ic] = 100;
        widths[id] = 100;
        Assert.True(ModelRender.PartPrep(type7Flags, ia, ib, ic, id, vtx, widths, 0, out var dWork));
        int ox = Sx(dWork.Xy0), oy = Sy(dWork.Xy0);
        int dot = ox * 600 + oy * 800;
        int len2 = ox * ox + oy * oy;
        Assert.True(Math.Abs(dot) <= 2 * 1000, $"diagonal offset not perpendicular: dot={dot}");
        Assert.True(len2 >= 96 * 96 && len2 <= 104 * 104, $"diagonal offset length^2={len2} outside 4% of 100");
        // Exact C values (gBuildLineQuad, func_80015830): dist = 965 + 50 - 3 = 1012,
        // scale1 = (100 << 10) / 1012 = 101, x1 = (800 * 101) >> 10 = 78, y1 = (-600 * 101) >> 10 = -60.
        Assert.Equal(78, ox);
        Assert.Equal(-60, oy);
        Assert.Equal(-ox, Sx(dWork.Xy1));
        Assert.Equal(-oy, Sy(dWork.Xy1));
        Assert.Equal(ox, Sx(dWork.Xy2) - 600);
        Assert.Equal(oy, Sy(dWork.Xy2) - 800);

        // Zero-length edge: still written with zero offsets.
        vtx[ib] = vtx[ia];
        Assert.True(ModelRender.PartPrep(type7Flags, ia, ib, ic, id, vtx, widths, 0, out var zWork));
        Assert.Equal(0, zWork.Xy0 | zWork.Xy1 | zWork.Xy2 | zWork.Xy3);

        // Clip bit 0 on either endpoint rejects; other clip bits do not.
        vtx[ib] = new ScreenVertex(Pack(1024, 0), 0x200, 1);
        Assert.False(ModelRender.PartPrep(type7Flags, ia, ib, ic, id, vtx, widths, 0, out var cWork));
        Assert.Equal(default, cWork);
        vtx[ia] = new ScreenVertex(Pack(0, 0), 0x200, 1);
        vtx[ib] = new ScreenVertex(Pack(1024, 0), 0x200, 0);
        Assert.False(ModelRender.PartPrep(type7Flags, ia, ib, ic, id, vtx, widths, 0, out _));
        vtx[ia] = new ScreenVertex(Pack(0, 0), 0x200, 2);
        vtx[ib] = new ScreenVertex(Pack(1024, 0), 0x200, 0xFE);
        Assert.True(ModelRender.PartPrep(type7Flags, ia, ib, ic, id, vtx, widths, 0, out _));
    }

    /// <summary>
    /// Production-path evidence: CONFT turret 26 fires Cobj 14 (type-7 line-only bolt model).
    /// Rendering the live scene through LevelScene.Render emits the type-7 part as a real
    /// four-corner quad (EnemyShotPrimitives > 0, EnemyShotLines == 0) whose triangles in
    /// IPrimitiveSink form a non-degenerate tapered quad with per-end widths.
    /// </summary>
    [ConftFact]
    public void ConftTurret26Bolt_EmitsType7LineQuadInSceneRenderPass()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        // Only the turret under test spawns (todo 183): an ambient turret's shot must not be the
        // one rendered as ShotViews[0].
        var spawner = scene.CsacSpawner!;
        spawner.GatePredicate = (slot, _) => slot.Record.Id == 26;
        Assert.True(spawner.ApplyCommandById(26, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        var unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 26));
        // The walker stands 0x2000 beside the turret, not on it (todo 183): the player pair runs the
        // retail part test (gTestEntityPairCollision.c:91-95, gTestPartPairHit 80061CAC.c:126-162)
        // and the bolt model's box extends 4480 units (extent 280 << 4) behind its position along the
        // flight, so a walker on the turret's base takes the first bolt on its spawn frame and the
        // flight these tests follow never exists. 0x2000 keeps the camera anchor on the turret.
        scene.Walker!.X = unit.X - 0x2000;
        scene.Walker.Y = unit.Y;
        scene.Walker.Z = unit.Z;
        scene.AttachWalker(scene.Walker);

        var drone = scene.SkyCaptain!.Drone!;
        var fire = scene.EnemyFire!;
        bool fired = false;
        for (int tick = 0; tick < 600; tick++)
        {
            drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = unit.X + 28000;
            drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = unit.Y + 3000;
            drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = unit.Z + 19000;
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            if (fire.ShotCount > 0) { fired = true; break; }
        }
        Assert.True(fired, "the linked turret never fired");

        // Advance one frame so the bolt is in flight and verify Cobj 14 is type-7 only.
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        Assert.True(fire.ShotCount > 0);
        var shot = fire.ShotViews[0];
        Assert.Equal(14, shot.ModelId);
        var boltModel = scene.ModelById(14)!;
        Assert.NotEmpty(boltModel.Polygons);
        Assert.All(boltModel.Polygons, p => Assert.Equal(7, p.PrimitiveType));
        Assert.True(boltModel.Widths.TryGetValue(1, out var boltWidths) && boltWidths.Count > 0);

        // Find a yaw where the bolt is unclipped and rendered as queued quad primitives.
        var sink = new QuadRecordingSink();
        scene.Sink = sink;
        int chosenYaw = -1;
        for (int yaw = 0; yaw < 360; yaw += 45)
        {
            sink.Triangles.Clear();
            scene.Render(new LevelCamera(yaw, 20.0, 0x1200));
            if (scene.EnemyShotPrimitives > 0)
            {
                chosenYaw = yaw;
                break;
            }
        }
        Assert.True(chosenYaw >= 0, "type-7 bolt never queued quad primitives in QueueEnemyShots");
        Assert.Equal(boltModel.Polygons.Count, scene.EnemyShotPrimitives);
        Assert.Equal(0, scene.EnemyShotLines);

        // Render the exact same frame with the shot cleared and diff the sink's triangle lists.
        var withShot = sink.Triangles.ToList();
        fire.ClearShots();
        sink.Triangles.Clear();
        scene.Render(new LevelCamera(chosenYaw, 20.0, 0x1200));
        Assert.Equal(0, scene.EnemyShotPrimitives);
        var withoutShot = sink.Triangles.ToList();

        var boltTriangles = new List<((int X, int Y) A, (int X, int Y) B, (int X, int Y) C)>();
        int withoutIdx = 0;
        foreach (var tri in withShot)
        {
            if (withoutIdx < withoutShot.Count && tri == withoutShot[withoutIdx])
                withoutIdx++;
            else
                boltTriangles.Add(tri);
        }
        Assert.Equal(withoutShot.Count, withoutIdx);
        Assert.Equal(boltModel.Polygons.Count * 2, boltTriangles.Count);

        // Project the bolt vertices with the exact EnemyShotMatrix path to verify the diff'd quad
        // corners, perpendicular offsets from gBuildLineQuad (func_80015830), and mean depth.
        var boltVerts = boltModel.Vertices[1];
        var basis = ShotMotion.FlightBasis(new[] { shot.DirX, shot.DirY, shot.DirZ });
        int lx = (shot.X - scene.MechWorld.X) >> 4;
        int ly = (shot.Y - scene.MechWorld.Y) >> 4;
        int lz = (shot.Z - scene.MechWorld.Z) >> 4;
        var local = new Gte.Mat(new[]
        {
            basis[0], basis[1], basis[2],
            basis[3], basis[4], basis[5],
            basis[6], basis[7], basis[8],
        }, lx << 4, ly << 4, lz << 4);
        var shotMat = ScriptRender.Compose(local, scene.LastView!.Value);
        var projected = ModelRender.Project(Gte.Load(shotMat), boltVerts, LevelScene.Focal, 160 << 16, 120 << 16, 1);
        var widths = boltWidths.ToArray();

        for (int i = 0; i < boltModel.Polygons.Count; i++)
        {
            var poly = boltModel.Polygons[i];
            var t0 = boltTriangles[i * 2];
            var t1 = boltTriangles[i * 2 + 1];
            var corners = new HashSet<(int X, int Y)> { t0.A, t0.B, t0.C, t1.A, t1.B, t1.C };
            Assert.Equal(4, corners.Count);

            // LevelScene emits (xy0, xy1, xy2) and (xy1, xy3, xy2) for type-7 quads.
            var p0 = t0.A;
            var p1 = t0.B;
            var q0 = t0.C;
            var q1 = t1.B;
            Assert.Equal(p1, t1.A);
            Assert.Equal(q0, t1.C);

            var vp = projected[poly.V0];
            var vq = projected[poly.V1];
            int px = Sx(vp.Xy), py = Sy(vp.Xy);
            int qx = Sx(vq.Xy), qy = Sy(vq.Xy);

            int w1 = (widths[poly.V2] << 9) / vp.Z;
            int w2 = (widths[poly.V3] << 9) / vq.Z;
            int dy = qy - py, dx = px - qx;
            int a = dy < 0 ? -dy : dy;
            int b = dx < 0 ? -dx : dx;
            if (a < b) (a, b) = (b, a);
            if ((a >> 1) < b)
            {
                int t = a + b;
                t = (t << 6) + (t << 3) + (t << 1) + a + (b << 5);
                b = a - b;
                a = t >> 7;
            }
            int dist = a + (b >> 2) - (b >> 6);
            Assert.True(dist > 0);
            int scale1 = (w1 << 10) / dist;
            int scale2 = (w2 << 10) / dist;
            int off1X = (dy * scale1) >> 10, off1Y = (dx * scale1) >> 10;
            int off2X = (dy * scale2) >> 10, off2Y = (dx * scale2) >> 10;

            Assert.Equal((px + off1X, py + off1Y), p0);
            Assert.Equal((px - off1X, py - off1Y), p1);
            Assert.Equal((qx + off2X, qy + off2Y), q0);
            Assert.Equal((qx - off2X, qy - off2Y), q1);

            int edgeX = qx - px, edgeY = qy - py;
            Assert.True(Math.Abs((p0.X - px) * edgeX + (p0.Y - py) * edgeY) <= Math.Abs(edgeX) + Math.Abs(edgeY));
            Assert.True(Math.Abs((q0.X - qx) * edgeX + (q0.Y - qy) * edgeY) <= Math.Abs(edgeX) + Math.Abs(edgeY));

            Assert.True(ModelRender.PartPrep(7 << 8, poly.V0, poly.V1, poly.V2, poly.V3, projected, widths, 0, out var work));
            Assert.Equal((vp.Z + vq.Z) / 2, work.Z);
        }
    }

    private sealed class QuadRecordingSink : IPrimitiveSink
    {
        public List<((int X, int Y) A, (int X, int Y) B, (int X, int Y) C)> Triangles { get; } = new();

        public void TexturedTriangle(
            int x0, int y0, int u0, int v0, byte r0, byte g0, byte b0,
            int x1, int y1, int u1, int v1, byte r1, byte g1, byte b1,
            int x2, int y2, int u2, int v2, byte r2, byte g2, byte b2,
            ushort tpage, ushort clut, bool semi) =>
            Triangles.Add(((x0, y0), (x1, y1), (x2, y2)));

        public void FlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue) =>
            Triangles.Add(((x0, y0), (x1, y1), (x2, y2)));

        public void SemiTransparentFlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue, int abr)
        {
        }
    }
}
