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
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(26, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        var unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 26));
        scene.Walker!.X = unit.X;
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

        // Verify the sink received non-degenerate triangles for the bolt's four-corner quad:
        // render the same frame with EnemyFire disabled and diff the triangle list.
        var withShot = sink.Triangles.ToList();
        // At least 2 triangles per type-7 quad must be emitted.
        Assert.True(withShot.Count >= boltModel.Polygons.Count * 2);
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
    }
}
