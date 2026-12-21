using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 228: animated type-11 actors (<c>gHandleType11EntityMessages</c>, <c>func_8002DEA8</c>)
/// must be spawned at load for <c>Cact</c> records whose model carries an <c>AnmD</c> clip table,
/// initialized at the <c>gInitType11Entity</c> pose (<c>8002DC94.c:146-184</c>), ticked by
/// message 6 (<c>8002DEA8.c:91-96</c>), and drawn at the tracked frame in the unit pass
/// (<c>gEntityBaseHandler.c:83-87</c>); <c>Csac</c> type-11 units on clipped models advance
/// through the same message-6 step while clip-less static signs keep their existing draw path.
/// </summary>
public sealed class AnimatedType11ActorTests
{
    private const string Conft = "PA/CONFT.MIS";
    private const string M3B = "CW/M3B.MIS";

    private static readonly int[] ConftAnimatedType11Ids =
    {
        245, 246, 247, 248,
        250, 251, 252, 253, 254, 255, 256, 257, 258, 259, 260, 261,
    };

    private static (int X, int Y, int Z, int[] Basis) ExpectedType11Pose(LevelScene scene, EntityRecord record)
    {
        int mode = unchecked((sbyte)record.U8(0x24));
        int rank = mode == 0 ? -1 : mode == 1 ? -2 : mode - 2;
        int lift = BinaryPrimitives.ReadInt32LittleEndian(record.Source.AsSpan(0x28));
        int y = unchecked((LevelGround.PlacementHeight(scene.Map, record.X, record.Z, rank) ?? 0) + lift);
        var (sin, cos) = RetailAngles.SinCos(record.U16(0x26));
        return (record.X, y, record.Z, new[] { cos, 0, -sin, 0, 0x10000, 0, sin, 0, cos });
    }

    private static (int MinX, int MinY, int MaxX, int MaxY) ProjectedVertexBounds(
        Model model, int frame, Gte.Mat matrix)
    {
        const int ofx = 160 << 16, ofy = 120 << 16;
        var verts = model.Vertices[frame + 1];
        var projected = new ScreenVertex[verts.Count];
        if (model.IsScripted)
            ScriptRender.Project(model, verts, frame, matrix, LevelScene.Focal, ofx, ofy, 1, projected);
        else
            ModelRender.Project(Gte.Load(matrix), verts, LevelScene.Focal, ofx, ofy, 1, projected);

        int minX = int.MaxValue, minY = int.MaxValue;
        int maxX = int.MinValue, maxY = int.MinValue;
        foreach (var v in projected)
        {
            int x = unchecked((short)(v.Xy & 0xFFFF));
            int y = unchecked((short)(v.Xy >> 16));
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
        }
        return (Math.Max(0, minX), Math.Max(0, minY), Math.Min(LevelScene.Width - 1, maxX), Math.Min(LevelScene.Height - 1, maxY));
    }

    [MissionFact(Conft)]
    public void ConftRecord245_ExistsAtInitPose_AndAdvancesThroughClipAtDuration20RateViaAdvanceSoloFrame()
    {
        string mission = RetailMissions.Find(Conft)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();

        var records = MissionEntities.Parse(File.ReadAllBytes(mission));
        var shipped = records.Single(r => r.Container == EntityContainer.Cact && r.Type == 11 && r.Id == 245);
        Assert.Equal(28, shipped.Model());

        var model28 = scene.ModelById(28)!;
        Assert.Single(model28.AnimationClips);
        var clip = model28.AnimationClips[0];
        Assert.Equal(0, clip.Start);
        Assert.Equal(5, clip.End);
        Assert.Equal(20, clip.Duration);
        Assert.Equal(6, model28.Vertices.Count);

        var allType11 = scene.Entities!.Units.OfType<CactType11Entity>().ToList();
        Assert.Equal(16, allType11.Count);
        Assert.Equal(ConftAnimatedType11Ids, allType11.Select(e => e.RecordId).OrderBy(id => id).ToArray());

        var actor = allType11.Single(e => e.RecordId == 245);
        Assert.Same(model28, actor.Model);
        var expectedPose = ExpectedType11Pose(scene, shipped);
        Assert.Equal((expectedPose.X, expectedPose.Y, expectedPose.Z), (actor.X, actor.Y, actor.Z));
        Assert.Equal(expectedPose.Basis, actor.Basis);
        Assert.Equal(0, actor.Animation.Frame);
        Assert.Equal(0, actor.Animation.Track.Elapsed);

        // Stand within EntityWorld.ActiveRange so gCullActiveEntitiesSolo keeps record 245 in
        // D_800A8F90 for gBroadcastEntityMessage(6, dt, 0).
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (actor.X, actor.Y, actor.Z);

        // Duration is 20 and gAdvanceAnimTrack advances when elapsed > duration (strictly greater).
        // With dt = 5 (RetailClock.TicksPerFrame): ticks 5, 10, 15, 20 stay on frame 0;
        // tick 25 steps to frame 1 with remainder 5.
        for (int i = 0; i < 4; i++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
            Assert.Equal(0, actor.Animation.Frame);
        }
        Assert.Equal(20, actor.Animation.Track.Elapsed);

        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.Equal(1, actor.Animation.Frame);
        Assert.Equal(5, actor.Animation.Track.Elapsed);

        // Continue stepping 4 ticks of 5 (20 ticks) per frame step through frames 2, 3, 4, 5.
        for (int expectedFrame = 2; expectedFrame <= 5; expectedFrame++)
        {
            for (int i = 0; i < 3; i++)
            {
                scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
                Assert.Equal(expectedFrame - 1, actor.Animation.Frame);
            }
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
            Assert.Equal(expectedFrame, actor.Animation.Frame);
        }
    }

    [MissionFact(Conft)]
    public void ConftRecord245_DrawsItsFacesAndPixelsAtTrackedFrame_WhileStaticSignKeepsItsDraw()
    {
        string mission = RetailMissions.Find(Conft)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();

        var actor = scene.Entities!.Units.OfType<CactType11Entity>().Single(e => e.RecordId == 245);
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (actor.X + 0x2000, actor.Y, actor.Z);

        var camera = new LevelCamera(0.0, 20.0, 0x1800);
        scene.Render(camera);
        Assert.Equal(0, actor.Animation.Frame);
        byte[] frame0Rgb = (byte[])scene.Rgb.Clone();

        // Advance to frame 2 through the production frame loop (9 ticks of 5 = 45 ticks -> frame 2).
        for (int i = 0; i < 9; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.Equal(2, actor.Animation.Frame);

        scene.Render(camera);
        int withActorFaces = scene.CactType11Primitives;
        byte[] withActorRgb = (byte[])scene.Rgb.Clone();

        // Measure the exact expected face count and screen-space bounds of record 245 at frame 2.
        int frame = actor.Animation.Frame;
        var view = scene.LastView!.Value;
        var matrix = scene.PlacedMatrix(actor.X, actor.Y, actor.Z, view, actor.Basis);
        int order = 0;
        int expectedFaces = scene.QueueModel(actor.Model, actor.Model.Vertices[frame + 1], frame,
            matrix, 0xFF, ref order);
        Assert.True(expectedFaces > 0);
        Assert.Equal(withActorFaces, scene.CactType11Primitives); // QueueModel alone does not overwrite the stat

        var (minX, minY, maxX, maxY) = ProjectedVertexBounds(actor.Model, frame, matrix);

        // Verify a static sign still draws on its existing TerrainSigns path, unaffected by CactType11.
        scene.TerrainSignsDisabled = true;
        scene.Render(camera);
        Assert.Equal(withActorFaces, scene.CactType11Primitives);
        scene.TerrainSignsDisabled = false;

        // Retire only record 245 and re-render: CactType11Primitives must drop by exactly expectedFaces
        // and every changed pixel must lie inside record 245's projected footprint.
        LiveEntity.Retire(actor, scene.Entities);
        scene.Render(camera);
        Assert.Equal(withActorFaces - expectedFaces, scene.CactType11Primitives);

        int changedPixels = 0;
        int frame0VsFrame2Pixels = 0;
        for (int py = 0; py < LevelScene.Height; py++)
        {
            for (int px = 0; px < LevelScene.Width; px++)
            {
                int o = (py * LevelScene.Width + px) * 3;
                if (withActorRgb[o] != scene.Rgb[o]
                    || withActorRgb[o + 1] != scene.Rgb[o + 1]
                    || withActorRgb[o + 2] != scene.Rgb[o + 2])
                {
                    Assert.True(px >= minX && px <= maxX && py >= minY && py <= maxY,
                        $"Pixel ({px},{py}) changed outside record 245 bounds ({minX}..{maxX}, {minY}..{maxY})");
                    changedPixels++;
                }
                if (frame0Rgb[o] != withActorRgb[o]
                    || frame0Rgb[o + 1] != withActorRgb[o + 1]
                    || frame0Rgb[o + 2] != withActorRgb[o + 2])
                {
                    frame0VsFrame2Pixels++;
                }
            }
        }
        Assert.True(changedPixels > 100, $"Retiring CONFT record 245 changed only {changedPixels} pixels");
        Assert.True(frame0VsFrame2Pixels > 0, "Advancing CONFT record 245 from frame 0 to 2 produced no pixel changes");

        // Verify a clip-less static sign (CONFT record 147, model 29) still renders via TerrainSigns.
        var signRecord = MissionEntities.Parse(File.ReadAllBytes(mission))
            .Single(r => r.Container == EntityContainer.Cact && r.Type == 11 && r.Id == 147);
        int signY = LevelGround.Height(scene.Map, signRecord.X, 0x100000, signRecord.Z, out _);
        (walker.X, walker.Y, walker.Z) = (signRecord.X + 0x1600, signY, signRecord.Z - 0x1000);
        scene.AttachWalker(walker);
        var signCamera = new LevelCamera(0.0, 20.0, 0x1200);
        scene.Render(signCamera);
        byte[] withSignRgb = (byte[])scene.Rgb.Clone();
        scene.TerrainSignsDisabled = true;
        scene.Render(signCamera);
        int signPixels = 0;
        for (int i = 0; i < withSignRgb.Length; i += 3)
        {
            if (withSignRgb[i] != scene.Rgb[i]
                || withSignRgb[i + 1] != scene.Rgb[i + 1]
                || withSignRgb[i + 2] != scene.Rgb[i + 2])
            {
                signPixels++;
            }
        }
        Assert.True(signPixels > 1000, $"Static sign 147 changed only {signPixels} pixels");
    }

    /// <summary>
    /// Odd, inactive turrets: the type-11 emplacements of the four neutral corner compounds are drawn by the
    /// animated actor pass, not dropped. <c>LevelSceneTerrainSigns</c> refuses every type-11 record
    /// whose model carries an <c>AnmD</c> clip table, and retail has no separate static sign path:
    /// <c>gLoadActorChunk.c:157,163</c> hands every <c>Cact</c> actor to
    /// <c>gGetEntityHandlerForType</c> / <c>gSpawnQueuedEntityAndGetId</c>, message 6 advances the
    /// clip only when <c>model-&gt;unk10 != 0</c> (<c>gHandleType11EntityMessages.c:91-96</c>,
    /// <c>gInitType11Entity.c:182-184</c>), and message 3 draws that tracked frame through
    /// <c>gSubmitModelWithUvOffset</c> (<c>gEntityBaseHandler.c:83-87</c>). So each corner record
    /// must reach the production frame at its animated pose and must not be drawn a second time
    /// through the sign pass.
    /// </summary>
    [ConftFact]
    public void ConftCornerCompoundType11Emplacements_DrawThroughTheAnimatedActorPassOnly()
    {
        string mission = RetailMissions.Find(Conft)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();

        // The four neutral corner compounds, the cells of CornerTurretActivationTests.
        (int X, int Z)[] cornerCells =
            { (10, 16), (11, 16), (10, 9), (11, 9), (18, 9), (19, 9), (18, 16), (19, 16) };

        var records = MissionEntities.Parse(File.ReadAllBytes(mission));
        var corner = records
            .Where(r => r.Container == EntityContainer.Cact && r.Type == 11
                && cornerCells.Contains((r.X >> 16, r.Z >> 16)))
            .OrderBy(r => r.Id)
            .ToList();
        Assert.Equal(new[] { 248, 250, 251, 253, 254, 256, 260, 261 }, corner.Select(r => r.Id).ToArray());

        var model28 = scene.ModelById(28)!;
        Assert.Single(model28.AnimationClips);
        Assert.All(corner, r =>
        {
            Assert.Equal(28, r.Model());
            // No shipped Cact type-11 record sets the slope bit, so the sign/actor split drops none.
            Assert.Equal(0, r.U8(0x25) & 1);
        });

        var actors = scene.Entities!.Units.OfType<CactType11Entity>().ToList();
        foreach (var r in corner)
        {
            var placed = actors.Single(a => a.RecordId == r.Id);
            Assert.Same(model28, placed.Model);
            Assert.True(placed.Animation.IsAnimated);
        }

        // The clip-less type-11 records keep the static sign pass and none of them is a corner one.
        var staticSigns = records
            .Where(r => r.Container == EntityContainer.Cact && r.Type == 11
                && scene.ModelById(r.Model())!.AnimationClips.Count == 0)
            .Select(r => r.Id).Order().ToArray();
        Assert.Equal(new[] { 10, 11, 17, 32, 147, 168, 190, 212 }, staticSigns);
        Assert.DoesNotContain(actors, a => staticSigns.Contains(a.RecordId));
        Assert.DoesNotContain(corner, r => staticSigns.Contains(r.Id));

        // Record 253 stands on compound cell (11,16) at the gInitType11Entity pose.
        var emplacement = actors.Single(a => a.RecordId == 253);
        Assert.Equal((11, 16), (emplacement.X >> 16, emplacement.Z >> 16));
        var expectedPose = ExpectedType11Pose(scene, corner.Single(r => r.Id == 253));
        Assert.Equal((expectedPose.X, expectedPose.Y, expectedPose.Z), (emplacement.X, emplacement.Y, emplacement.Z));
        Assert.Equal(expectedPose.Basis, emplacement.Basis);

        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (emplacement.X + 0x2000, emplacement.Y, emplacement.Z);
        scene.AttachWalker(walker);
        var camera = new LevelCamera(0.0, 20.0, 0x1800);

        // Pixels of the emplacement's projected footprint that differ between two renders. The static
        // sign pass has no distance cull, so a distant sign changing pixels elsewhere in the frame is
        // expected; record 253's own footprint is what settles whether it was drawn there.
        int ChangedPixelsInside(byte[] before, byte[] after, (int MinX, int MinY, int MaxX, int MaxY) box)
        {
            int changed = 0;
            for (int py = box.MinY; py <= box.MaxY; py++)
            {
                for (int px = box.MinX; px <= box.MaxX; px++)
                {
                    int o = (py * LevelScene.Width + px) * 3;
                    if (before[o] == after[o] && before[o + 1] == after[o + 1] && before[o + 2] == after[o + 2])
                        continue;
                    changed++;
                }
            }
            return changed;
        }

        scene.Render(camera);
        Assert.Equal(0, emplacement.Animation.Frame);
        int frame0Faces = scene.CactType11Primitives;
        Assert.True(frame0Faces > 0, "CONFT record 253 emitted no faces");
        byte[] frame0Rgb = (byte[])scene.Rgb.Clone();
        var frame0View = scene.LastView!.Value;
        var frame0Matrix = scene.PlacedMatrix(emplacement.X, emplacement.Y, emplacement.Z, frame0View, emplacement.Basis);
        var frame0Bounds = ProjectedVertexBounds(emplacement.Model, 0, frame0Matrix);

        // The sign pass contributes nothing at this compound: suppressing the static signs keeps the
        // type-11 face count and leaves every pixel of record 253's footprint unchanged, so the
        // emplacement is not drawn a second time through LevelSceneTerrainSigns.
        scene.TerrainSignsDisabled = true;
        scene.Render(camera);
        scene.TerrainSignsDisabled = false;
        Assert.Equal(frame0Faces, scene.CactType11Primitives);
        Assert.Equal(0, ChangedPixelsInside(frame0Rgb, scene.Rgb, frame0Bounds));

        // Nine production ticks of 5 pass the 20-tick clip and land on frame 2.
        for (int i = 0; i < 9; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.Equal(2, emplacement.Animation.Frame);
        scene.Render(camera);
        int framedFaces = scene.CactType11Primitives;
        byte[] framedRgb = (byte[])scene.Rgb.Clone();

        // The drawn geometry is the tracked frame: QueueModel reproduces its face count and retiring
        // record 253 removes exactly that count.
        int frame = emplacement.Animation.Frame;
        var view = scene.LastView!.Value;
        var matrix = scene.PlacedMatrix(emplacement.X, emplacement.Y, emplacement.Z, view, emplacement.Basis);
        int order = 0;
        int expectedFaces = scene.QueueModel(emplacement.Model, emplacement.Model.Vertices[frame + 1],
            frame, matrix, 0xFF, ref order);
        Assert.True(expectedFaces > 0);
        Assert.Equal(framedFaces, scene.CactType11Primitives); // QueueModel alone does not overwrite the stat

        var (minX, minY, maxX, maxY) = ProjectedVertexBounds(emplacement.Model, frame, matrix);
        LiveEntity.Retire(emplacement, scene.Entities!);
        scene.Render(camera);
        Assert.Equal(framedFaces - expectedFaces, scene.CactType11Primitives);

        int changedPixels = 0;
        for (int py = 0; py < LevelScene.Height; py++)
        {
            for (int px = 0; px < LevelScene.Width; px++)
            {
                int o = (py * LevelScene.Width + px) * 3;
                if (framedRgb[o] == scene.Rgb[o] && framedRgb[o + 1] == scene.Rgb[o + 1]
                    && framedRgb[o + 2] == scene.Rgb[o + 2]) continue;
                Assert.True(px >= minX && px <= maxX && py >= minY && py <= maxY,
                    $"Pixel ({px},{py}) changed outside record 253 bounds ({minX}..{maxX}, {minY}..{maxY})");
                changedPixels++;
            }
        }
        Assert.True(changedPixels > 100, $"Retiring CONFT record 253 changed only {changedPixels} pixels");

        // With the actor retired the emplacement's pose is still empty when the sign pass is turned
        // on again: the animated corner record never had a second, static draw to lose.
        byte[] withoutActorRgb = (byte[])scene.Rgb.Clone();
        scene.TerrainSignsDisabled = true;
        scene.Render(camera);
        scene.TerrainSignsDisabled = false;
        Assert.Equal(0, ChangedPixelsInside(withoutActorRgb, scene.Rgb, (minX, minY, maxX, maxY)));
    }

    [MissionFact(M3B)]
    public void M3BCsacType11Unit_Model85_AdvancesThroughProductionSpawnerPath()
    {
        string mission = RetailMissions.Find(M3B)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();

        var spawner = scene.CsacSpawner!;
        var m3bType11Slots = spawner.Slots.Where(s => s.Record.Type == 11 && s.ModelId == 85).ToList();
        Assert.Equal(new[] { 229, 297, 411, 415 }, m3bType11Slots.Select(s => s.Record.Id).OrderBy(id => id).ToArray());

        var slot = m3bType11Slots.First(s => s.Record.Id == 229);
        var model85 = scene.ModelById(85)!;
        Assert.Equal(2, model85.AnimationClips.Count);

        spawner.GatePredicate = (s, _) => s.Record.Id == slot.Record.Id;
        Assert.True(spawner.ApplyCommandById(slot.Record.Id, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 0, 0, AnalogPad.Digital);

        var unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == slot.Record.Id));
        Assert.Equal(11, unit.EntityType);
        Assert.Equal(85, unit.ModelId);
        Assert.NotNull(unit.Animation);
        Assert.True(unit.Animation!.IsAnimated);
        int startFrame = unit.Animation.Frame;

        // Step production frames until the animation advances past its initial frame.
        int duration = model85.AnimationClips[0].Duration;
        int stepsNeeded = (duration / RetailClock.TicksPerFrame) + 2;
        for (int i = 0; i < stepsNeeded; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);

        int advancedFrame = unit.Animation.Frame;
        Assert.NotEqual(startFrame, advancedFrame);

        // Verify the rendered scene draws the Csac unit at its advanced frame.
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (unit.X + 0x1800, unit.Y, unit.Z);
        scene.AttachWalker(walker);
        var camera = new LevelCamera(0.0, 20.0, 0x1600);
        scene.Render(camera);
        int withUnitFaces = scene.SpawnedUnitPrimitives;

        var view = scene.LastView!.Value;
        var basis = LevelScene.UnitBasisOf(unit);
        int order = 0;
        var unitVerts = model85.Vertices[model85.IsScripted ? 1 : advancedFrame + 1];
        int expectedFaces = scene.QueueModel(model85, unitVerts, advancedFrame,
            scene.PlacedMatrix(unit.X, unit.Y, unit.Z, view, basis), 0xFF, ref order);
        Assert.True(expectedFaces > 0);

        LiveEntity.Retire(unit, scene.Entities!);
        scene.Render(camera);
        Assert.Equal(withUnitFaces - expectedFaces, scene.SpawnedUnitPrimitives);
    }

    [RetailFact]
    public void ShippedMissions_LoadAllAnimatedCactType11ActorsAtSceneLoad()
    {
        (string Mission, int ExpectedCount)[] expected =
        {
            ("PA/CONFT.MIS", 16),
            ("PA/HK.MIS", 16),
            ("PA/JOKE.MIS", 16),
            ("PA/OVMP.MIS", 16),
            ("PA/SLIM.MIS", 16),
            ("CW/OV.MIS", 73),
            ("CW/M3B.MIS", 9),
            ("CW/LAX1.MIS", 4),
            ("CW/M2C.MIS", 1),
        };
        foreach (var (missionRel, expectedCount) in expected)
        {
            string mission = RetailMissions.Find(missionRel)
                ?? throw new InvalidOperationException($"Missing retail mission {missionRel}");
            var scene = new LevelScene(mission);
            scene.EnableObjectives();
            var actors = scene.Entities!.Units.OfType<CactType11Entity>().ToList();
            Assert.Equal(expectedCount, actors.Count);
            Assert.All(actors, a => Assert.True(a.Animation.IsAnimated));
        }
    }
}
