using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Tests the Cact type-0x60 deferred-scene asset branch
/// (<c>gLoadActorChunk.c:109-110</c>, <c>func_80084110</c> -> <c>gSpawnSceneNode</c>) on the
/// shipped PA/CONFT.MIS: the 89 static scene nodes, their Cobj model resolution, the ground snap of
/// the 3DBB-centred (x &gt;&gt; 17, z &gt;&gt; 17) bucket of <c>:360-431</c>, the 5x5
/// cell-window cull the viewer shares with <c>gDrawCellWindowModels.c:91-146</c>, and the two
/// home-base purchase pad volumes that are now part of the normal frame.
/// </summary>
public sealed class DeferredScenePropTests
{
    private const int Type96 = 0x60;

    private static string Mission() => LevelSceneRetirementTests.FindMission()!;

    /// <summary>
    /// CONFT.MIS carries 89 type-0x60 Cact records (absolute archive fact, independent of the port),
    /// and every one of them has to become a scene node with its first aRSL Cobj model resolved.
    /// </summary>
    [RetailFact]
    public void ConftPlacesAllEightyNineTypeNinetySixRecords()
    {
        var file = new MisFile(Mission());
        var records = MissionEntities.Load(file);
        var sources = records.Where(r => r.Container == EntityContainer.Cact && r.Type == Type96).ToList();

        Assert.Equal(89, sources.Count);

        var registry = new MapObjectRegistry();
        registry.InitMissionSpawnState();
        var map = LevelMap.FromBytes(file.Bytes);
        registry.PlacementHeight = (x, z, rank) => LevelGround.PlacementHeight(map, x, z, rank) ?? 0;

        Assert.Equal(89, registry.PlaceDeferredSceneAssets(records));
        Assert.Equal(89, registry.SceneProps.Count);

        // Archive order, and no record lost or duplicated: retail walks the Cact records in file order
        // and appends each node to its cell bucket (gSpawnSceneNode.c:420-433).
        Assert.Equal(sources.Select(r => r.Id), registry.SceneProps.Select(p => p.Id));

        // func_80019BF0(list->entries[0].group, .name) must resolve: a record without a Cobj reference
        // would leave the node's model null in retail.
        Assert.All(registry.SceneProps, p => Assert.NotEqual(0, p.ModelId));
        Assert.All(registry.SceneProps, p => Assert.Contains(file.Models, m => m.Id == p.ModelId));

        // Type 0x60 never becomes a live actor: gLoadActorChunk.c:109-110 returns before
        // gSpawnQueuedEntityAndGetId, so the live registry stays empty here.
        Assert.Equal(0, registry.LiveObjects.Count);
    }

    /// <summary>
    /// The five Cobj-62 props of the P1 base pad cells, the evidence the todo's grid (8,12)..(9,13)
    /// refers to (that grid is <c>x &gt;&gt; 16</c>; the scene bucket is <c>x &gt;&gt; 17</c>).
    /// </summary>
    [RetailFact]
    public void ConftPlacesTheFiveCobj62PropsOfTheBasePadCells()
    {
        var file = new MisFile(Mission());
        var records = MissionEntities.Load(file);
        var map = LevelMap.FromBytes(file.Bytes);
        var registry = new MapObjectRegistry { PlacementHeight = (x, z, rank) => LevelGround.PlacementHeight(map, x, z, rank) ?? 0 };
        registry.InitMissionSpawnState();
        registry.PlaceDeferredSceneAssets(records);

        var padCells = registry.SceneProps
            .Where(p => p.ModelId == 62 && (p.X >> 16) is 8 or 9 && (p.Z >> 16) is 12 or 13)
            .ToArray();

        Assert.Equal(new[] { 194, 195, 196, 197, 223 }, padCells.Select(p => p.Id));
        // All five share one 0x20000 scene bucket, the unit gSpawnSceneNode.c:429 files them under.
        Assert.All(padCells, p =>
        {
            Assert.Equal(4, p.Row);
            Assert.Equal(6, p.Column);
        });

        // gSpawnSceneNode.c:292-299: alignment code 0 selects the highest surface and the node y is
        // that height plus the (s16 +0x1A) << 4 lift (0 for all five).
        Assert.All(padCells, p =>
        {
            Assert.Equal(0, p.AlignmentCode);
            Assert.Equal(0, p.Record.U16(0x1A));
            Assert.Equal(LevelGround.PlacementHeight(map, p.X, p.Z, -1), p.Y);
        });

        // Source +0x14 is the yaw fed to gBuildRotationMatrix; all five face the same 90 degrees.
        Assert.All(padCells, p => Assert.Equal(1024, p.Yaw));
        Assert.All(padCells, p => Assert.Equal(new[] { 0x40, 0x40, 0x40 }, new[] { (int)p.ScaleX, (int)p.ScaleY, (int)p.ScaleZ }));
    }

    /// <summary>
    /// The 89 CONFT type-0x60 props placed the way <see cref="LevelScene"/> places them, including the
    /// model resolution that supplies the 3DBB bound centre the bucket needs.
    /// </summary>
    private static IReadOnlyList<SceneProp> ConftProps()
    {
        var file = new MisFile(Mission());
        var map = LevelMap.FromBytes(file.Bytes);
        var models = file.Models.ToDictionary(m => m.Id);
        var registry = new MapObjectRegistry
        {
            PlacementHeight = (x, z, rank) => LevelGround.PlacementHeight(map, x, z, rank) ?? 0,
            ResolveModel = id => models.TryGetValue(id, out var model) ? model : null,
        };
        registry.InitMissionSpawnState();
        Assert.Equal(89, registry.PlaceDeferredSceneAssets(MissionEntities.Load(file)));
        return registry.SceneProps;
    }

    private static string PaMission(string name)
    {
        string path = Path.Combine(Path.GetDirectoryName(Mission())!, name);
        Assert.True(File.Exists(path), $"PA/{name} is missing from the retail disc.");
        return path;
    }

    private static string HkMission() => PaMission("HK.MIS");

    /// <summary>
    /// Record 86 is one of the twelve CONFT records whose flag byte +0x1D has bit 0x40. Retail then
    /// keeps the third matrix angle at 0 and stores the raw +0x16 byte as the positional sound id
    /// (<c>gSpawnSceneNode.c:316-325</c>); without the gate the port used 84/4096 of a turn
    /// (~7.4 degrees) as a z tilt and treated a sound id as an angle.
    /// </summary>
    [RetailFact]
    public void ConftSoundFormRecord86StaysUprightAndKeepsItsVoiceId84()
    {
        var prop = ConftProps().Single(p => p.Id == 86);

        Assert.Equal(0x42, prop.Flags);
        Assert.Equal(84, prop.Record.U16(0x16));
        Assert.Equal(0, prop.Roll);
        Assert.Equal(84, prop.Voice);

        var basis = new int[9];
        prop.Basis(basis);
        var expected = new int[9];
        MechWalker.RotationMatrix(prop.Yaw, prop.Pitch, 0, expected);
        Assert.Equal(expected, basis);

        // The gate is what removes the tilt: the raw byte as third angle is a different basis.
        var ungated = new int[9];
        MechWalker.RotationMatrix(prop.Yaw, prop.Pitch, prop.Record.U16(0x16), ungated);
        Assert.NotEqual(expected, ungated);
    }

    /// <summary>
    /// Census of the sound form over CONFT: exactly 12 of the 89 records, ten of them model 55 with
    /// flags 0x42 and Voice 84, two of them model 61 with flags 0x40 and Voice 85. The other 77
    /// records have no voice id.
    /// </summary>
    [RetailFact]
    public void ConftHasTwelveSoundFormRecordsTenOfModel55AndTwoOfModel61()
    {
        var props = ConftProps();
        var soundForm = props.Where(p => (p.Flags & 0x40) != 0).ToList();

        Assert.Equal(12, soundForm.Count);
        Assert.Equal(new[] { 86, 92, 94, 98, 121, 131, 137, 141, 143, 159, 335, 336 },
            soundForm.Select(p => p.Id));
        Assert.Equal(10, soundForm.Count(p => p.ModelId == 55 && p.Flags == 0x42 && p.Voice == 84));
        Assert.Equal(2, soundForm.Count(p => p.ModelId == 61 && p.Flags == 0x40 && p.Voice == 85));
        Assert.All(soundForm, p => Assert.Equal(p.Record.U8(0x16), p.Voice));
        Assert.All(props.Where(p => (p.Flags & 0x40) == 0), p => Assert.Equal((byte)0, p.Voice));
    }

    /// <summary>
    /// Retail bucket of <paramref name="prop"/>: the first 3DBB bound centre
    /// (<c>Model.FrameBounds[0][0..2]</c>) through <c>gGteLoadRotation</c> (func_80010820, which
    /// stores <c>R = F * M^T</c>) and <c>gGteTransformWords</c> (func_8001006C: mvmva over V0,
    /// IR1..IR3 out, <c>&lt;&lt; 4</c>), plus the node origin, bucketed <c>&gt;&gt; 17</c>
    /// (<c>gSpawnSceneNode.c:360-431</c>). Rebuilding the path from the two GTE primitives keeps the
    /// test independent of the registry's bucket code and pins the load transpose: the x offset comes
    /// from column 0 of the engine matrix (<c>basis[0]</c>, <c>basis[3]</c>, <c>basis[6]</c>), not
    /// from row 0.
    /// </summary>
    private static (int Row, int Column) CentreBucket(SceneProp prop, IReadOnlyList<short[]> bounds)
    {
        var basis = new int[9];
        prop.Basis(basis);
        var rotation = Gte.Load(new Gte.Mat(basis, 0, 0, 0));
        var (offsetX, _, offsetZ, _) = Gte.Mvmva(rotation, bounds[0][0], bounds[0][1], bounds[0][2]);
        return ((prop.X + (offsetX << 4)) >> 17, (prop.Z + (offsetZ << 4)) >> 17);
    }

    /// <summary>
    /// Three shipped maps carry type-0x60 records whose rotated bound centre leaves the raw
    /// <c>x &gt;&gt; 17</c> origin bucket: 14 of HK's 151 props, and 4 of JOKE's and 4 of SLIM's 75
    /// (see <see cref="JokeAndSlimBucketFourOfSeventyFivePropsByTheRotatedBoundCentre"/>). CONFT and
    /// OVMP move none, which is why the CONFT raster goldens cannot see this. Every prop must match
    /// the bucket retail computes from <c>FrameBounds[0][0..2] &lt;&lt; 4</c> through the node basis
    /// (<c>gSpawnSceneNode.c:360-431</c>).
    /// </summary>
    [RetailFact]
    public void HkBucketsAllPropsByTheRotatedBoundCentre()
    {
        var file = new MisFile(HkMission());
        var map = LevelMap.FromBytes(file.Bytes);
        var models = file.Models.ToDictionary(m => m.Id);
        var registry = new MapObjectRegistry
        {
            PlacementHeight = (x, z, rank) => LevelGround.PlacementHeight(map, x, z, rank) ?? 0,
            ResolveModel = id => models.TryGetValue(id, out var model) ? model : null,
        };
        registry.InitMissionSpawnState();
        Assert.Equal(151, registry.PlaceDeferredSceneAssets(MissionEntities.Load(file)));

        int drifted = 0;
        foreach (var prop in registry.SceneProps)
        {
            var expected = CentreBucket(prop, models[prop.ModelId].FrameBounds);
            Assert.Equal(expected.Row, prop.Row);
            Assert.Equal(expected.Column, prop.Column);
            if (expected != (prop.X >> 17, prop.Z >> 17)) drifted++;
        }

        // Non-vacuous: the centre moves 14 props off their origin bucket. The pair below is the
        // transposition probe: id 303 crosses the row edge to (6, 9) and id 347 keeps its cell,
        // while a row-wise multiply puts them at (6, 10) and (7, 5).
        Assert.Equal(14, drifted);
        var shifted = registry.SceneProps.Single(p => p.Id == 303);
        Assert.Equal((6, 10), (shifted.X >> 17, shifted.Z >> 17));
        Assert.Equal((6, 9), (shifted.Row, shifted.Column));

        var kept = registry.SceneProps.Single(p => p.Id == 347);
        Assert.Equal((8, 5), (kept.X >> 17, kept.Z >> 17));
        Assert.Equal((8, 5), (kept.Row, kept.Column));
    }

    /// <summary>
    /// JOKE and SLIM each file four of their 75 type-0x60 props under a neighbouring cell, the same
    /// four records: 129, 130 and 131 cross column 5 to 6 and 196 crosses row 6 to 5. Both maps are
    /// asserted so the centred bucket is pinned on three maps, not only on HK.
    /// </summary>
    [RetailFact]
    public void JokeAndSlimBucketFourOfSeventyFivePropsByTheRotatedBoundCentre()
    {
        foreach (var name in new[] { "JOKE.MIS", "SLIM.MIS" })
        {
            var file = new MisFile(PaMission(name));
            var map = LevelMap.FromBytes(file.Bytes);
            var models = file.Models.ToDictionary(m => m.Id);
            var registry = new MapObjectRegistry
            {
                PlacementHeight = (x, z, rank) => LevelGround.PlacementHeight(map, x, z, rank) ?? 0,
                ResolveModel = id => models.TryGetValue(id, out var model) ? model : null,
            };
            registry.InitMissionSpawnState();
            Assert.Equal(75, registry.PlaceDeferredSceneAssets(MissionEntities.Load(file)));

            int drifted = 0;
            foreach (var prop in registry.SceneProps)
            {
                var expected = CentreBucket(prop, models[prop.ModelId].FrameBounds);
                Assert.Equal(expected.Row, prop.Row);
                Assert.Equal(expected.Column, prop.Column);
                if (expected != (prop.X >> 17, prop.Z >> 17)) drifted++;
            }
            Assert.Equal(4, drifted);

            foreach (var id in new[] { 129, 130, 131 })
            {
                var prop = registry.SceneProps.Single(p => p.Id == id);
                Assert.Equal((4, 5), (prop.X >> 17, prop.Z >> 17));
                Assert.Equal((5, 5), (prop.Row, prop.Column));
            }
            var rowEdge = registry.SceneProps.Single(p => p.Id == 196);
            Assert.Equal((4, 6), (rowEdge.X >> 17, rowEdge.Z >> 17));
            Assert.Equal((4, 5), (rowEdge.Row, rowEdge.Column));
        }
    }

    /// <summary>
    /// The census the <see cref="SceneProp.Basis"/> remark depends on: HK has 44 of 151 records with a
    /// negative yaw (+0x14, the branch retail randomises with <c>func_80019668() &amp; 0xFFF</c>) and
    /// 50 records with non-uniform Q6 scales. No shipped record has a negative scale byte, so the
    /// jitter of <c>gSpawnSceneNode.c:328-337</c> is unreachable.
    /// </summary>
    [RetailFact]
    public void HkHasFortyFourNegativeYawsAndFiftyNonUniformQ6ScaleRecords()
    {
        var records = MissionEntities.Load(new MisFile(HkMission()))
            .Where(r => r.Container == EntityContainer.Cact && r.Type == Type96).ToList();

        Assert.Equal(151, records.Count);
        Assert.Equal(44, records.Count(r => unchecked((short)r.U16(0x14)) < 0));
        Assert.Equal(0, records.Count(r => unchecked((short)r.U16(0x18)) < 0));
        Assert.Equal(0, records.Count(r => unchecked((short)r.U16(0x16)) < 0));

        Assert.Equal(50, records.Count(r => r.U8(0x1F) != 0x40 || r.U8(0x20) != 0x40 || r.U8(0x21) != 0x40));
        Assert.Equal(0, records.Count(r =>
            unchecked((sbyte)r.U8(0x1F)) < 0 || unchecked((sbyte)r.U8(0x20)) < 0 || unchecked((sbyte)r.U8(0x21)) < 0));
        Assert.Equal(new[] { 0x14, 0x15, 0x17, 0x18, 0x33, 0x40 },
            records.Select(r => r.U8(0x1F)).Distinct().OrderBy(v => v));
    }

    /// <summary>
    /// The negative-angle branch of <c>gSpawnSceneNode.c:301-323</c> draws from func_80019668: HK
    /// carries 44 type-0x60 records with <c>+0x14 &lt; 0</c> and none with a negative <c>+0x16</c> or
    /// <c>+0x18</c>, so one placement takes exactly 44 values in archive order and every one of them
    /// becomes that node's yaw. With the record value kept instead the count is 0 (RED).
    /// </summary>
    [RetailFact]
    public void HkNegativeYawNodesDrawTheirYawFromThePlacementStream()
    {
        var file = new MisFile(HkMission());
        var records = MissionEntities.Load(file);
        var stream = new RetailRandom();
        var draws = new List<uint>();
        var registry = new MapObjectRegistry
        {
            Random = () => { uint value = unchecked((uint)stream.Next()); draws.Add(value); return value; },
        };
        registry.InitMissionSpawnState();

        Assert.Equal(151, registry.PlaceDeferredSceneAssets(records));
        var drawn = registry.SceneProps
            .Where(p => unchecked((short)p.Record.U16(0x14)) < 0).ToList();
        Assert.Equal(44, drawn.Count);
        Assert.Equal(44, draws.Count);
        for (int i = 0; i < drawn.Count; i++)
        {
            Assert.Equal((int)(draws[i] & 0xFFF), drawn[i].Yaw);
            Assert.NotEqual(unchecked((short)drawn[i].Record.U16(0x14)), drawn[i].Yaw);
        }

        // The rest of HK keeps its record angles: no other node consumes a draw of this branch.
        Assert.All(registry.SceneProps, p =>
        {
            if (unchecked((short)p.Record.U16(0x14)) >= 0) Assert.Equal(unchecked((short)p.Record.U16(0x14)), p.Yaw);
            Assert.Equal(unchecked((short)p.Record.U16(0x18)), p.Pitch);
            Assert.Equal((p.Flags & 0x40) != 0 ? 0 : unchecked((short)p.Record.U16(0x16)), p.Roll);
        });
    }

    /// <summary>
    /// The level hands that branch its own generator (<see cref="MapObjectRegistry.Random"/> is bound
    /// to the level stream at load): placing twice continues the sequence, so the second pass gets
    /// other angles instead of the same record values again (which is what RED looks like).
    /// </summary>
    [RetailFact]
    public void TheSceneNodeAngleBranchDrawsFromTheLevelPrimaryStream()
    {
        var scene = new LevelScene(HkMission());
        scene.EnableObjectives();
        static int[] Yaws(MapObjectRegistry registry) => registry.SceneProps
            .Where(p => unchecked((short)p.Record.U16(0x14)) < 0).Select(p => p.Yaw).ToArray();

        var first = Yaws(scene.ObjectRegistry);
        Assert.Equal(44, first.Length);
        Assert.All(first, yaw => Assert.InRange(yaw, 0, 0xFFF));

        Assert.Equal(151, scene.ObjectRegistry.PlaceDeferredSceneAssets(
            MissionEntities.Load(new MisFile(HkMission()))));
        var second = Yaws(scene.ObjectRegistry);
        Assert.NotEqual(first, second);
    }

    /// <summary>
    /// The viewer places the props through the scene pass: at pad 47 only the buckets inside the 5x5
    /// cell window are drawn, which is strictly fewer than all 89 nodes.
    /// </summary>
    [RetailFact]
    public void SceneDrawsTheBasePropsInsideTheCellWindowOnly()
    {
        var scene = new LevelScene(Mission());
        scene.EnableObjectives();
        Assert.Equal(89, scene.ObjectRegistry.SceneProps.Count);

        var pad = scene.PurchasePads!.FindPad(47)!;
        int ground = LevelGround.Height(scene.Map, pad.WorldX, 0x100000, pad.WorldZ, out _);
        scene.AttachWalker(new MechBody { X = pad.WorldX, Y = ground, Z = pad.WorldZ, Form = 0 });
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        Assert.True(scene.VisibleSceneProps > 0, "no type-96 prop entered the 5x5 cell window at pad 47");
        Assert.True(scene.VisibleSceneProps < 89, "the cell window culled nothing");
        Assert.True(scene.ScenePropPrimitives > 0, "the visible props produced no faces");
    }

    [RetailFact]
    public void HomeBaseTriggerVolumesAreOnlyDrawnInTheDebugOverlay()
    {
        var scene = new LevelScene(Mission());
        scene.EnableObjectives();
        var pad = scene.PurchasePads!.FindPad(47)!;
        Assert.NotNull(scene.PurchasePads.FindPad(51));
        int ground = LevelGround.Height(scene.Map, pad.WorldX, 0x100000, pad.WorldZ, out _);
        scene.AttachWalker(new MechBody { X = pad.WorldX, Y = ground, Z = pad.WorldZ, Form = 0 });
        Assert.False(scene.ShowPadMarkers);

        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        Assert.Equal(0, scene.PadMarkerLines);

        scene.ShowPadMarkers = true;
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.True(scene.PadMarkerLines >= 12);
    }

    private sealed class CapturedTriangles : IPrimitiveSink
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

    private static (int X, int Y, int Z) ComposeCornerOffset(ISceneRenderProp prop, Gte.Mat view,
        short vx, short vy, short vz)
    {
        var basis = new int[9];
        prop.Basis(basis);
        var composed = ScriptRender.Compose(new Gte.Mat(basis, 0, 0, 0), view);
        var loaded = Gte.Load(composed);
        var (ox, oy, oz) = Gte.TransformWorld(loaded, 0, 0, 0);
        var (cx, cy, cz) = Gte.TransformWorld(loaded, vx, vy, vz);
        return (cx - ox, cy - oy, cz - oz);
    }

    /// <summary>
    /// TODO 184 numeric oracle: pins the CONFT model-62 nodes named in the todo (P1 pair 196/197 at
    /// yaw 0x400 and P2 pair 352/353 at yaw 0xC00) through the real <see cref="LevelScene.Render"/>
    /// composition path (<see cref="SceneProp.Basis"/> -&gt; <see cref="ScriptRender.Compose"/> -&gt;
    /// <see cref="Gte.Load"/> -&gt; <see cref="Gte.TransformWorld"/> / <see cref="ModelRender.Project"/>)
    /// against the unmodified retail C (<c>gSpawnSceneNode.c:301-357</c>,
    /// <c>gBuildRotationMatrix</c> <c>func_800188D0</c>, <c>gSetCameraRotation</c>
    /// <c>func_80017860</c>, <c>gTransformToViewSpace</c> <c>func_800178DC</c>,
    /// <c>gGteLoadMatrix</c> <c>func_80010750</c>, <c>gGteTransformVerticesWide</c>
    /// <c>func_80010234</c>) under qemu-mipsel, plus end-to-end <see cref="IPrimitiveSink"/>
    /// screen-space triangle verification on node 196.
    /// </summary>
    [RetailFact]
    public void ConftModel62Nodes_MatchRetailComposedCameraSpaceAndProjectedRender()
    {
        var scene = new LevelScene(Mission());
        // Record-driven camera: controlled caller cameras (0 deg / 90 deg via the record yaw) against the QEMU
        // C oracle - restore the caller elevation and boom through the attribution switch (record
        // yaw kept), see the HK test above.
        scene.UseOrbitElevationAndBoomForTests = true;
        scene.EnableObjectives();
        var props = scene.ObjectRegistry.SceneProps;

        var p196 = props.Single(p => p.Id == 196);
        var p197 = props.Single(p => p.Id == 197);
        var p352 = props.Single(p => p.Id == 352);
        var p353 = props.Single(p => p.Id == 353);

        // Exact authored yaws and bases (gBuildRotationMatrix 0x400 / 0xC00).
        int[] expected0x400 = { 0, 0, -65536, 0, 65536, 0, 65536, 0, 0 };
        int[] expected0xC00 = { 0, 0, 65536, 0, 65536, 0, -65536, 0, 0 };
        foreach (var p in new[] { p196, p197 })
        {
            var b = new int[9];
            p.Basis(b);
            Assert.Equal(expected0x400, b);
        }
        foreach (var p in new[] { p352, p353 })
        {
            var b = new int[9];
            p.Basis(b);
            Assert.Equal(expected0xC00, b);
        }

        // Capture real LevelScene.Render view matrices at 0 deg (camera forward +Z, right +X) and
        // 90 deg (camera forward -X, right +Z).
        scene.AttachWalker(new MechBody { X = p196.X, Y = p196.Y, Z = p196.Z, Form = 0 });
        scene.DrawMech = false;
        scene.Render(new LevelCamera(0.0, 0.0, 0));
        var view0 = scene.LastView!.Value;
        scene.ChaseCamera.PlaceAtSpawn(p196.X, p196.Y, p196.Z, -1024);
        scene.Render(new LevelCamera(90.0, 0.0, 0));
        var view90 = scene.LastView!.Value;
        scene.ChaseCamera.PlaceAtSpawn(p196.X, p196.Y, p196.Z, 0);

        // Cobj 62 corners: v[16] = (380, -642, 1046), v[19] = (-381, -393, 1300),
        // FrameBounds[0] max = (380, 205, 1300) — compared against the QEMU C oracle.
        Assert.Equal((16736, -10272, -6080), ComposeCornerOffset(p196, view0, 380, -642, 1046));
        Assert.Equal((20800, -6288, 6096), ComposeCornerOffset(p196, view0, -381, -393, 1300));
        Assert.Equal((-6080, -10272, -16736), ComposeCornerOffset(p196, view90, 380, -642, 1046));
        Assert.Equal((20800, 3280, -6080), ComposeCornerOffset(p197, view0, 380, 205, 1300));
        Assert.Equal((-16736, -10272, 6080), ComposeCornerOffset(p352, view0, 380, -642, 1046));
        Assert.Equal((-20800, -6288, -6096), ComposeCornerOffset(p353, view0, -381, -393, 1300));

        // End-to-end LevelScene.Render check via IPrimitiveSink: node 196's additive beam quad
        // vertices v[16], v[18], v[19] land at the exact projected screen pixels under the scene pass.
        var cam = new LevelCamera(0.0, 20.0, 0x1200);
        var withoutProps = new CapturedTriangles();
        scene.Sink = withoutProps;
        scene.ScenePropsDisabled = true;
        scene.Render(cam);

        var withProps = new CapturedTriangles();
        scene.Sink = withProps;
        scene.ScenePropsDisabled = false;
        scene.Render(cam);

        Assert.True(withProps.Triangles.Count > withoutProps.Triangles.Count);
        var model62 = new MisFile(Mission()).Models.Single(m => m.Id == 62);
        var basis196 = new int[9];
        p196.Basis(basis196);
        var local196 = new Gte.Mat(basis196,
            ((p196.X - scene.MechWorld.X) >> 4) << 4,
            ((p196.Y - scene.MechWorld.Y) >> 4) << 4,
            ((p196.Z - scene.MechWorld.Z) >> 4) << 4);
        var projected = ModelRender.Project(
            Gte.Load(ScriptRender.Compose(local196, scene.LastView!.Value)),
            model62.Vertices[1],
            LevelScene.Focal, (LevelScene.Width / 2) << 16, (LevelScene.Height / 2) << 16, 1);

        foreach (int idx in new[] { 16, 18, 19 })
        {
            var pt = ((int)(short)(projected[idx].Xy & 0xFFFF), (int)(short)(projected[idx].Xy >> 16));
            Assert.Contains(withProps.Triangles, t => t.A == pt || t.B == pt || t.C == pt);
            Assert.DoesNotContain(withoutProps.Triangles, t => t.A == pt || t.B == pt || t.C == pt);
        }
    }

    /// <summary>
    /// Non-pad type-0x60 orientation regression: HK 131 (non-uniform Q6 scale 0x40/0x33/0x40, sound
    /// form flags 0x42) and HK 187 (record yaw 0x384, uniform scale) match the QEMU C oracle
    /// (<c>gSpawnSceneNode.c:301-357</c> + <c>func_800178DC</c>) through <see cref="LevelScene.Render"/>.
    /// HK 163 carries record yaw -1, which retail replaces with <c>func_80019668() &amp; 0xFFF</c>
    /// (<c>gSpawnSceneNode.c:301-307</c>), so only the derivation of its basis from the drawn angle
    /// can be pinned, not one absolute matrix.
    /// </summary>
    [RetailFact]
    public void HkNonPadType96Nodes_MatchRetailBasisAndComposedCameraSpace()
    {
        var scene = new LevelScene(HkMission());
        // Record-driven camera: this test pins the composition path against the QEMU C oracle under its
        // controlled caller camera; once a record exists the drawn view takes elevation and boom
        // from the record, so the attribution switch restores the caller elevation and boom
        // (the record yaw still drives, as before the record-driven camera).
        scene.UseOrbitElevationAndBoomForTests = true;
        scene.EnableObjectives();
        var props = scene.ObjectRegistry.SceneProps;

        var p131 = props.Single(p => p.Id == 131);
        var p187 = props.Single(p => p.Id == 187);
        var p163 = props.Single(p => p.Id == 163);
        scene.AttachWalker(new MechBody { X = p131.X, Y = p131.Y, Z = p131.Z, Form = 0 });
        scene.DrawMech = false;
        scene.Render(new LevelCamera(0.0, 0.0, 0));
        var view0 = scene.LastView!.Value;

        var b131 = new int[9];
        p131.Basis(b131);
        Assert.Equal(new[] { 65536, 0, 0, 0, 52224, 0, 0, 0, 65536 }, b131);
        Assert.Equal((1600, 2560, 4800), ComposeCornerOffset(p131, view0, 100, 200, 300));

        // HK 187 keeps its record angles (+0x14 = 0x384, +0x16 and +0x18 zero, uniform Q6 scales),
        // so gSpawnSceneNode builds a pure yaw basis from data, not from a draw.
        Assert.Equal(0x384, p187.Yaw);
        Assert.Equal((0, 0), (p187.Pitch, p187.Roll));
        var b187 = new int[9];
        p187.Basis(b187);
        Assert.Equal(new[] { 12390, 0, -64354, 0, 65536, 0, 64354, 0, 12390 }, b187);
        Assert.Equal((5008, 3200, -672), ComposeCornerOffset(p187, view0, 100, 200, 300));

        // HK 163: yaw -1 is drawn, pitch 0x18 is kept and the Q6 rows are 0x17 (0x17/0x40 = 0.359),
        // applied to every row of the matrix gBuildRotationMatrix returned.
        Assert.Equal(-1, unchecked((short)p163.Record.U16(0x14)));
        Assert.InRange(p163.Yaw, 0, 0xFFF);
        Assert.Equal((24, 0), (p163.Pitch, p163.Roll));
        var b163 = new int[9];
        p163.Basis(b163);
        var expected163 = new int[9];
        MechWalker.RotationMatrix(p163.Yaw, p163.Pitch, 0, expected163);
        for (int i = 0; i < 9; i++) expected163[i] = (expected163[i] * 0x17) >> 6;
        Assert.Equal(expected163, b163);
    }

    /// <summary>
    /// Type-12 <see cref="PlacedProp"/> composition regression (M2C.MIS record 284, yaw 0x400):
    /// <c>gHandlePlacedPropMsg.c:82</c> + <c>func_800178DC</c> via <see cref="LevelScene.Render"/>
    /// matches the QEMU C oracle <c>(4800, 3200, -1600)</c> for corner <c>(100, 200, 300)</c>.
    /// </summary>
    [RetailFact]
    public void M2cType12PlacedProp_MatchesRetailComposedCameraSpaceAndRender()
    {
        string mis = Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "M2C.MIS");
        var scene = new LevelScene(mis);
        // Record-driven camera: controlled caller camera against the QEMU C oracle - restore the caller
        // elevation and boom through the attribution switch (record yaw kept), see the HK test.
        scene.UseOrbitElevationAndBoomForTests = true;
        scene.EnableObjectives();
        var prop284 = scene.ObjectRegistry.PlacedProps.Single(p => p.Id == 284);

        var basis = new int[9];
        ((ISceneRenderProp)prop284).Basis(basis);
        Assert.Equal(new[] { 0, 0, -65536, 0, 65536, 0, 65536, 0, 0 }, basis);

        scene.AttachWalker(new MechBody { X = prop284.X, Y = prop284.Y, Z = prop284.Z, Form = 0 });
        scene.DrawMech = false;
        scene.Render(new LevelCamera(0.0, 0.0, 0));
        var view0 = scene.LastView!.Value;

        Assert.Equal((4800, 3200, -1600), ComposeCornerOffset(prop284, view0, 100, 200, 300));
    }

    /// <summary>
    /// The yaw basis gInitType11Entity writes when the flag byte at tACT +0x25 has bit 0 clear:
    /// <c>[cos, 0, -sin; 0, 0x10000, 0; sin, 0, cos]</c> over gSinCos of tACT +0x26
    /// (<c>gInitType11Entity.c:171-180</c>). At 0x400 and 0x800 the sine and cosine are 0 and
    /// -/+0x10000, so the shipped sign yaws pin to exact integers.
    /// </summary>
    private static int[] Type11YawBasis(int yaw) => yaw switch
    {
        0x000 => new[] { 65536, 0, 0, 0, 65536, 0, 0, 0, 65536 },
        0x400 => new[] { 0, 0, -65536, 0, 65536, 0, 65536, 0, 0 },
        0x800 => new[] { -65536, 0, 0, 0, 65536, 0, 0, 0, -65536 },
        0xC00 => new[] { 0, 0, 65536, 0, 65536, 0, -65536, 0, 0 },
        _ => throw new ArgumentOutOfRangeException(nameof(yaw), yaw, "no shipped type-11 sign carries this yaw"),
    };

    /// <summary>One solo frame of the live production path with the given pad buttons.</summary>
    private static void Frame(LevelScene scene, PadButtons buttons, int steps = 1)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
        uint translated = MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
        scene.HeldButtons = buttons;
        scene.HeldPadWord = translated;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, steps, translated, AnalogPad.Digital);
    }

    /// <summary>
    /// The purchase-pad signs of a main base are Csac type-11 entities
    /// (<c>gHandleType11EntityMessages</c> -> <c>gInitType11Entity</c>, <c>8002DEA8.c:68-69</c> ->
    /// <c>gInitType11Entity.c:119-189</c>), not type-0x60 scene nodes. They are spawned by the
    /// one-shot <c>Cfun</c> timer action of the base pads, not by a capture: the T30 action at
    /// tEXT 0x342 sends op 56 to tags 47/51 and then op 60 to spawners 50/52
    /// (<c>gInterpretEntityScript.c:379-396</c> -> <c>gApplySpawnerCommandById</c>
    /// <c>func_8006158C</c> -> <c>gApplyRegisteredSpawnerCommand.c:57-91</c>), and T31 at tEXT 0x358
    /// does the same for 53/55 and 54/56. CONFT's P1 pair carries the authored yaws 0x800 and 0x400
    /// at tACT +0x26, the P2 pair 0 and 0xC00, so the spawn init's yaw matrix
    /// (<c>gInitType11Entity.c:171-180</c>) has to reach the draw basis instead of the identity
    /// fallback.
    /// <para>
    /// Nothing here forces the gate: no <see cref="CsacUnitSpawner.GatePredicate"/> override, no
    /// <see cref="CsacUnitSpawner.ApplyCommandById"/> call, no <c>Flags</c>/<c>Remaining</c> write -
    /// the two arms are the score word pinned at 49 and at 50 while
    /// <see cref="LevelScene.AdvanceSoloFrame"/> runs the real timer walk.
    /// </para>
    /// <para>
    /// Orientation: the proof is the frame <see cref="LevelScene.Render"/> submits, not a matrix the
    /// test rebuilds. <see cref="SubmittedSignGeometry"/> isolates each sign's triangles from the
    /// renderer's own sink output and the four signs pin the pixels of their authored yaw.
    /// </para>
    /// <para>
    /// RED arms: skipping the type-11 units before <c>UnitMatrix</c> in the Csac loop of
    /// <see cref="LevelScene.Render"/> (<c>if (unit.EntityType == 11) continue;</c>) empties the
    /// submitted geometry and turns the pixel pins red, as does deleting the <c>_type11Basis</c> arm
    /// of <see cref="SpawnedCsacUnit.FillBasis"/>; deleting the op-60 arm of
    /// <see cref="RpnsScriptVm"/> leaves the signs unspawned.
    /// </para>
    /// </summary>
    [RetailFact]
    public void ConftHomeBaseSigns_SpawnThroughTheCfunGateWithTheirAuthoredYaw()
    {
        var scene = new LevelScene(Mission()) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        // Keep the Sky Captain from spending out of the shared bank mid-test.
        scene.SkyCaptain!.Drone!.Ai.TickTimer = 600;
        var pads = scene.PurchasePads!;
        var spawner = scene.CsacSpawner!;

        // The records, straight from the shipped Csac templates: type 0x0B, the two sign models, the
        // yaw branch of +0x25 and the authored yaw at +0x26.
        var slots = spawner.Slots.Where(s => s.Record.Id is 50 or 52 or 54 or 56).ToDictionary(s => s.Record.Id);
        Assert.Equal(new[] { 50, 52, 54, 56 }, slots.Keys.Order().ToArray());
        Assert.All(slots.Values, s => Assert.Equal(0x0B, s.Record.Type));
        Assert.All(slots.Values, s => Assert.Equal(EntityHandlerKind.Type11, s.Handler));
        Assert.Equal(new[] { 35, 36, 35, 36 }, new[] { 50, 52, 54, 56 }.Select(id => slots[id].ModelId).ToArray());
        Assert.Equal(new[] { 0x800, 0x400, 0x000, 0xC00 },
            new[] { 50, 52, 54, 56 }.Select(id => (int)slots[id].Record.U16(0x26)).ToArray());
        Assert.All(slots.Values, s =>
        {
            Assert.Equal(0, (int)(sbyte)s.Record.U8(0x24)); // terrain selector 0 -> rank -1
            Assert.Equal(0, (int)s.Record.U8(0x25));         // flag & 1 clear: the explicit yaw matrix
            Assert.Equal(0, (int)s.Record.U16(0x28));        // base lift
        });

        // The pads the signs stand on start closed and the two one-shots are unspent.
        var heavyTank = pads.FindPad(47)!;
        var aircraft = pads.FindPad(51)!;
        var p2Tank = pads.FindPad(53)!;
        var p2Aircraft = pads.FindPad(55)!;
        Assert.All(new[] { heavyTank, aircraft, p2Tank, p2Aircraft }, pad => Assert.Equal(0x16, (int)pad.Flags));
        Assert.Equal((0x33D, 0x342), (pads.Timers[30].TriggerOffset, pads.Timers[30].ActionOffset));
        Assert.Equal((0x353, 0x358), (pads.Timers[31].TriggerOffset, pads.Timers[31].ActionOffset));
        Assert.Equal((1, 1), (pads.Timers[30].Count, pads.Timers[31].Count));

        // Stand on the P1 heavy pad: the pads only receive their commands inside the solo cull.
        scene.AttachWalker(new MechBody { X = heavyTank.WorldX, Y = heavyTank.WorldY, Z = heavyTank.WorldZ, Form = 0 });

        // op 60 traffic of the live frame (gApplySpawnerCommandById, func_8006158C).
        var op60 = new List<(int Id, int Cmd, int Arg)>();
        var inner = pads.VmState.OnSpawnerCommandById;
        pads.VmState.OnSpawnerCommandById = (id, cmd, arg) =>
        {
            op60.Add((id, cmd, arg));
            inner?.Invoke(id, cmd, arg);
        };

        // Arm 1: 49 credits. Both timer triggers hold (tEXT 0x33D/0x353: push the score word, load,
        // push 49, op 35 = 49 < score), so no action runs past a whole period.
        AdvancePinned(scene, 49, 49, TimerFrames);
        Assert.Empty(spawner.SpawnedUnits.Where(u => u.RecordId is 50 or 52 or 54 or 56));
        Assert.Empty(op60.Where(c => c.Id is 50 or 52 or 54 or 56));
        Assert.False(heavyTank.IsEnabled);
        Assert.False(aircraft.IsEnabled);
        Assert.Equal((1, 1), (pads.Timers[30].Count, pads.Timers[31].Count));

        // Arm 2: 50 credits for both players. The same bytecode now opens the four heavy pads and
        // bursts the four signs.
        AdvancePinned(scene, 50, 50, TimerFrames);
        Assert.Equal((0, 0), (pads.Timers[30].Count, pads.Timers[31].Count));
        Assert.True(heavyTank.IsEnabled);
        Assert.True(aircraft.IsEnabled);
        Assert.Equal(new[] { (50, 0x47, 0), (52, 0x47, 0), (54, 0x47, 0), (56, 0x47, 0) },
            op60.Where(c => c.Id is 50 or 52 or 54 or 56).ToArray());

        // Each sign spawned once, on its own pad, with the record position and the authored yaw in
        // the basis the draw and the collision centre share.
        var sign50 = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 50));
        var sign52 = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 52));
        var sign54 = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 54));
        var sign56 = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 56));
        Assert.All(new[] { sign50, sign52, sign54, sign56 }, u => Assert.Equal(11, u.EntityType));
        Assert.Equal((slots[50].Record.X, slots[50].Record.Z), (sign50.X, sign50.Z));
        Assert.Equal((slots[52].Record.X, slots[52].Record.Z), (sign52.X, sign52.Z));
        Assert.Equal((slots[54].Record.X, slots[54].Record.Z), (sign54.X, sign54.Z));
        Assert.Equal((slots[56].Record.X, slots[56].Record.Z), (sign56.X, sign56.Z));
        // Each sign stands inside the pad box that spawned it, so that is the pad the player sees it on.
        foreach (var (unit, pad) in new[] { (sign50, heavyTank), (sign52, aircraft), (sign54, p2Tank), (sign56, p2Aircraft) })
        {
            Assert.InRange(Math.Abs(unit.X - pad.WorldX), 0, pad.ExtentX);
            Assert.InRange(Math.Abs(unit.Z - pad.WorldZ), 0, pad.ExtentZ);
        }
        Assert.Equal(Type11YawBasis(0x800), LevelScene.UnitBasisOf(sign50));
        Assert.Equal(Type11YawBasis(0x400), LevelScene.UnitBasisOf(sign52));
        Assert.Equal(Type11YawBasis(0x000), LevelScene.UnitBasisOf(sign54));
        Assert.Equal(Type11YawBasis(0xC00), LevelScene.UnitBasisOf(sign56));

        // The middle row is the untouched up vector and the third row is the yaw direction
        // (sin, 0, cos) of the record, which is (1, 0, 0) at 0x400.
        var basis = new int[9];
        sign52.FillBasis(basis);
        Assert.Equal(Type11YawBasis(0x400), basis);

        // The orientation proof is the frame LevelScene.Render actually submits. SubmittedSignGeometry
        // draws the frame twice with the same camera - once with the sign inside the Csac unit loop
        // (LevelScene.cs:4385-4406) and once with its runtime id cleared, which is the retirement
        // state the loop skips (:4390) - and keeps the triangles only the first frame emitted, so the
        // pins below are the renderer's own pixels rather than a matrix this test re-derives. The
        // sets separate by yaw exactly as the C basis of gInitType11Entity.c:171-180 demands
        // ([cos, 0, -sin; 0, 1, 0; sin, 0, cos] over tACT +0x26): the two signs sharing model 35
        // submit 8 faces at 0x800 and 2 at 0x000, the two sharing model 36 9 faces at 0x400 and 9
        // different ones at 0xC00.
        scene.DrawMech = false;
        var submitted50 = SubmittedSignGeometry(scene, sign50);
        var submitted52 = SubmittedSignGeometry(scene, sign52);
        var submitted54 = SubmittedSignGeometry(scene, sign54);
        var submitted56 = SubmittedSignGeometry(scene, sign56);
        Assert.Equal(HomeSignCorners(0x800), submitted50.Corners);
        Assert.Equal(8, submitted50.Faces.Count);
        Assert.Equal(HomeSignCorners(0x400), submitted52.Corners);
        Assert.Equal(9, submitted52.Faces.Count);
        Assert.Equal(HomeSignCorners(0x000), submitted54.Corners);
        Assert.Equal(2, submitted54.Faces.Count);
        Assert.Equal(HomeSignCorners(0xC00), submitted56.Corners);
        Assert.Equal(9, submitted56.Faces.Count);

        // The P2 pads are still closed here although their signs spawned: op 60 runs on every frame
        // whatever the player position (gUpdateRegisteredSpawners.c:49-78), while the pads' own
        // bit-0x10 clear runs in their message 6 (gDispatchTriggerAttachmentEntity.c:123-126 ->
        // gProcessTriggerEntityCommands.c:65-78), which the solo frame only delivers inside the
        // 0x38000 cull radius (gCullActiveEntitiesSolo.c:101, gRunSoloSessionFrame.c:228). Walk over
        // to that base and the queued command lands.
        Assert.False(p2Tank.IsEnabled);
        Assert.False(p2Aircraft.IsEnabled);
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (p2Tank.WorldX, p2Tank.WorldY, p2Tank.WorldZ);
        AdvancePinned(scene, 50, 50, 5);
        Assert.True(p2Tank.IsEnabled);
        Assert.True(p2Aircraft.IsEnabled);
    }

    /// <summary>
    /// A <c>Cfun</c> timer period is at most 305*5 = 1525 ticks (<c>gLoadScriptTimers</c>); one
    /// period plus slack guarantees at least one trigger evaluation whatever the loader's start
    /// phase drew.
    /// </summary>
    private const int TimerFrames = 1525 / RetailClock.TicksPerFrame + 100;

    /// <summary>Advances solo frames with both score words pinned, the way the session holds them.</summary>
    private static void AdvancePinned(LevelScene scene, int scoreP1, int scoreP2, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            scene.Objectives!.Score.Score[0] = scoreP1;
            scene.Objectives!.Score.Score[1] = scoreP2;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        }
    }

    /// <summary>
    /// What <see cref="LevelScene.Render"/> submitted for one spawned sign: the distinct screen
    /// corners it emitted and the faces built from them, each face normalised to corner order.
    /// </summary>
    private sealed record SignGeometry(
        List<(int X, int Y)> Corners,
        List<(int X0, int Y0, int X1, int Y1, int X2, int Y2)> Faces);

    /// <summary>
    /// The screen geometry <see cref="LevelScene.Render"/> submits for one spawned Csac sign.
    /// <para>
    /// The frame is drawn twice under the same camera: once with the sign inside the unit loop of
    /// <c>LevelScene.cs:4385-4406</c> (<see cref="SpawnedCsacUnit"/> -&gt; <c>UnitMatrix</c> -&gt;
    /// <c>QueueModel</c> -&gt; draw queue), and once with its runtime id cleared, which is the state
    /// retirement leaves (<c>8004D958.c:59</c>) and the loop skips (:4390). The multiset difference is
    /// exactly what the renderer emitted for that unit, so nothing here rebuilds the draw matrix.
    /// </para>
    /// <para>
    /// The walker stands 2500 units short of the sign's <c>-z</c> side, which puts the sign in front
    /// of the chase camera (<see cref="LevelCamera"/> preset 20 degrees / 0x1200) instead of at the
    /// eye, and the player mech is not part of the assertions.
    /// </para>
    /// </summary>
    private static SignGeometry SubmittedSignGeometry(LevelScene scene, SpawnedCsacUnit sign)
    {
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        // Record-driven camera: controlled caller camera for the submitted-pixel pins; with a live record the
        // drawn view takes elevation and boom from the record, so the attribution switch restores
        // the caller elevation and boom (record yaw kept, as before the record-driven camera).
        scene.UseOrbitElevationAndBoomForTests = true;
        scene.AttachWalker(new MechBody { X = sign.X, Y = sign.Y, Z = sign.Z - 2500, Form = 0 });
        var previousSink = scene.Sink;
        int runtimeId = sign.RuntimeId;
        try
        {
            var drawn = new CapturedTriangles();
            scene.Sink = drawn;
            scene.Render(camera);
            var frame = drawn.Triangles.ToList();

            var skipped = new CapturedTriangles();
            scene.Sink = skipped;
            sign.RuntimeId = 0;
            scene.Render(camera);
            var others = skipped.Triangles.ToList();

            var faces = new List<(int X0, int Y0, int X1, int Y1, int X2, int Y2)>();
            foreach (var triangle in frame)
            {
                if (others.Remove(triangle)) continue;
                var corners = new[] { triangle.A, triangle.B, triangle.C }
                    .OrderBy(p => p.Y).ThenBy(p => p.X).ToArray();
                faces.Add((corners[0].X, corners[0].Y, corners[1].X, corners[1].Y, corners[2].X, corners[2].Y));
            }
            var submitted = faces
                .SelectMany(f => new[] { (f.X0, f.Y0), (f.X1, f.Y1), (f.X2, f.Y2) })
                .Distinct()
                .OrderBy(p => p.Item2).ThenBy(p => p.Item1)
                .ToList();
            faces.Sort();
            return new SignGeometry(submitted, faces);
        }
        finally
        {
            sign.RuntimeId = runtimeId;
            scene.Sink = previousSink;
        }
    }

    /// <summary>
    /// Screen corners <see cref="LevelScene.Render"/> submitted for one home-base sign, keyed by the
    /// yaw the record carries at tACT +0x26. The pair that shares a model is the proof the authored
    /// yaw reaches the draw: model 35 is submitted as 8 faces at 0x800 and as 2 at 0x000, model 36
    /// as 9 faces at 0x400 and 9 others at 0xC00.
    /// </summary>
    private static (int X, int Y)[] HomeSignCorners(int yaw) => yaw switch
    {
        0x800 => new[]
        {
            (143, 90), (176, 90), (143, 119), (160, 119), (177, 119), (144, 135),
            (143, 149), (160, 149), (177, 149),
        },
        0x400 => new[]
        {
            (143, 90), (142, 100), (168, 110), (168, 116), (169, 122), (179, 135),
            (180, 141), (142, 148), (180, 148),
        },
        0x000 => new[] { (142, 100), (177, 100), (143, 148), (176, 148) },
        0xC00 => new[]
        {
            (176, 90), (177, 100), (151, 110), (151, 116), (150, 122), (140, 135),
            (139, 141), (139, 148), (177, 148),
        },
        _ => throw new ArgumentOutOfRangeException(nameof(yaw), yaw, "no home-base sign carries this yaw"),
    };

    /// <summary>
    /// Screen corners <see cref="LevelScene.Render"/> submitted for either outpost sign: <c>Csac
    /// 146</c> (Cobj 27) and <c>49</c> (Cobj 33) both carry the authored yaw 0x400, so the frame
    /// places both on the same pixels, 12 faces each.
    /// </summary>
    private static readonly (int X, int Y)[] OutpostSignCorners =
    {
        (143, 90), (142, 100), (168, 110), (168, 113), (169, 119), (169, 122),
        (179, 135), (179, 138), (180, 144), (142, 148), (180, 148),
    };

    /// <summary>
    /// The outpost signs are spawned by the capture script of the outpost trigger, not by the
    /// spawner's interval timer: capturing CONFT's outpost trigger 152 runs its RPNS slot-0 script,
    /// which bursts <c>Csac 146</c> and <c>49</c> (command 0x47). Both carry yaw 0x400 at tACT +0x26
    /// (Cobj 27 and 33) and must reach the drawn frame with that yaw:
    /// <see cref="SubmittedSignGeometry"/> runs the production <see cref="LevelScene.Render"/> and
    /// pins the pixels its Csac unit loop emitted for each of them.
    /// </summary>
    [RetailFact]
    public void ConftOutpostSigns_FaceTheirAuthoredYawOnceTheOutpostIsCaptured()
    {
        var scene = new LevelScene(Mission()) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var outpost = scene.PurchasePads!.FindPad(152)!;
        scene.Objectives!.Score.Score[0] = 500;
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (outpost.WorldX, outpost.WorldY, outpost.WorldZ);

        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.L1);      // capture phase 1
        Frame(scene, PadButtons.L1);      // the capture script bursts the signs
        Frame(scene, PadButtons.None);
        for (int i = 0; i < 3; i++) Frame(scene, PadButtons.None);

        Assert.True(outpost.IsRetired, "the outpost capture script did not run");
        var spawner = scene.CsacSpawner!;
        var sign27 = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 146));
        var sign33 = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 49));
        Assert.Equal((27, 33), (sign27.ModelId, sign33.ModelId));
        Assert.Equal(new[] { 0, 0, -65536, 0, 65536, 0, 65536, 0, 0 }, LevelScene.UnitBasisOf(sign27));
        Assert.Equal(new[] { 0, 0, -65536, 0, 65536, 0, 65536, 0, 0 }, LevelScene.UnitBasisOf(sign33));

        // Both signs have to reach the frame the same way the home-base pair does: through the Csac
        // unit loop of LevelScene.Render (LevelScene.cs:4385-4406), which is what
        // SubmittedSignGeometry observes. Same authored yaw, same submitted pixels.
        scene.DrawMech = false;
        var submitted27 = SubmittedSignGeometry(scene, sign27);
        var submitted33 = SubmittedSignGeometry(scene, sign33);
        Assert.Equal(OutpostSignCorners, submitted27.Corners);
        Assert.Equal(12, submitted27.Faces.Count);
        Assert.Equal(OutpostSignCorners, submitted33.Corners);
        Assert.Equal(12, submitted33.Faces.Count);
        Assert.Equal(submitted27.Faces, submitted33.Faces);
    }

    /// <summary>
    /// <c>gInitType11Entity.c:162</c> replaces the record's y with
    /// <c>gQuerySurfaceHeight(&amp;pos, sel) + base</c> (sel from tACT +0x24, base from tACT +0x28).
    /// OVMP's sign 50 carries y 0 in the record while the highest surface at its position is -8192,
    /// so the spawn must land on the queried height. CONFT cannot show this - every one of its
    /// type-11 records stands on height 0 - which is why the snap is pinned on OVMP.
    /// </summary>
    [RetailFact]
    public void OvmpType11Sign_SnapsToTheQueriedSurfaceHeightInsteadOfTheRecordY()
    {
        var scene = new LevelScene(PaMission("OVMP.MIS")) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        var slot = spawner.Slots.Single(s => s.Record.Id == 50);
        Assert.Equal(0, slot.Record.Y);
        Assert.Equal(0, (sbyte)slot.Record.U8(0x24));      // terrain selector 0 -> rank -1
        Assert.Equal(0, slot.Record.U16(0x28));            // base height
        spawner.GatePredicate = (s, _) => s.Record.Id == 50;
        Assert.True(spawner.ApplyCommandById(50, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

        var sign = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 50));
        Assert.Equal(-8192, sign.Y);
        Assert.Equal(LevelGround.PlacementHeight(scene.Map, sign.X, sign.Z, -1), sign.Y);
        Assert.Equal(Type11YawBasis(0x800), LevelScene.UnitBasisOf(sign));
    }

    /// <summary>
    /// The slope-aligned arm of the type-11 spawn init - <c>gInitType11Entity.c:163-169</c>, the
    /// <c>flag &amp; 1</c> branch that re-derives <c>pos.y</c> with <c>gGetGroundHeight</c>
    /// (<c>func_80066F78</c>, <c>gGetGroundHeight.c:105</c>) and builds the basis with
    /// <c>gBuildBasisFromPair</c> (<c>func_800192AC</c>, <c>gBuildBasisFromPair.c:49-55</c>) instead of
    /// the explicit yaw matrix of <c>:171-180</c> - is gated on the <c>flag</c> byte the default field
    /// set reads at tACT <c>+0x25</c> (<c>gInitType11Entity.c:151</c>, gate at <c>:163</c>). This is the
    /// reachability census behind leaving that arm out of <see cref="SpawnedCsacUnit"/>: every shipped
    /// mission archive is walked through the production reader, and all 1170 type-11 records of the disc
    /// (85 <c>Csac</c> templates, 1085 <c>Cact</c> actors) carry 0x00 at tACT +0x25, so every record that
    /// reaches the type-11 spawn init takes the yaw branch the port implements.
    /// <para>
    /// Read as data coverage, not as executed behaviour: the assertion pins the shipped record bytes and
    /// the archive counts. The alternate field set of <c>:139-145</c> takes its flag byte from
    /// <c>+0x44</c> instead, and that slope bit does ship on the linked-base path
    /// (<see cref="LinkedPropPlacementTests"/>, todo 231); this census covers the default set only.
    /// </para>
    /// </summary>
    [RetailFact]
    public void NoShippedType11RecordTakesTheSlopeAlignedBranch()
    {
        string disc = Path.GetDirectoryName(Path.GetDirectoryName(Mission())!)!;
        var archives = Directory.GetFiles(disc, "*.MIS", SearchOption.AllDirectories).OrderBy(p => p).ToArray();
        Assert.Equal(15, archives.Length);

        int templates = 0, actors = 0;
        var perMission = new Dictionary<string, int>();
        foreach (string path in archives)
        {
            var records = MissionEntities.Load(new MisFile(path));
            var type11 = records.Where(r => r.Type == 11).ToArray();

            // tACT +0x25, the flag byte of the default field set (gInitType11Entity.c:151): bit 0 is the
            // slope gate of :163. No shipped record of either container sets any bit of it.
            Assert.All(type11, r => Assert.Equal(0, r.U8(0x25)));
            Assert.All(type11, r => Assert.True(r.Source.Length >= 0x2C, "the +0x25 flag byte is inside the record"));

            var csac = type11.Where(r => r.Container == EntityContainer.Csac).ToArray();
            templates += csac.Length;
            perMission[Path.GetFileName(path)] = csac.Length;
            actors += type11.Count(r => r.Container == EntityContainer.Cact);

            // In the five PA archives every template also sits on selector 0 with a zero lift - the field
            // set the spawn arm reads (gInitType11Entity.c:146-161) and the one
            // ConftHomeBaseSigns_SpawnThroughTheCfunGateWithTheirAuthoredYaw pins the yaw of. Some CW
            // archives do carry a lift (s32 tACT +0x28, gInitType11Entity.c:52), which the spawn arm adds
            // to the queried surface height at :162.
            if (Path.GetFileName(Path.GetDirectoryName(path)) == "PA")
            {
                Assert.All(csac, r => Assert.Equal(0, (sbyte)r.U8(0x24)));
                Assert.All(csac, r => Assert.Equal(0, r.U16(0x28)));
            }
        }

        // The shipped census: the five PA missions carry twelve Csac type-11 templates each, the CW
        // missions 25 more, and 1085 Cact type-11 actors ride along in both containers' archives.
        Assert.Equal(85, templates);
        Assert.Equal(1085, actors);
        var paArchives = new[] { "CONFT.MIS", "HK.MIS", "JOKE.MIS", "OVMP.MIS", "SLIM.MIS" };
        foreach (string pa in paArchives)
            Assert.Equal(12, perMission[pa]);
        Assert.Equal(25, perMission.Where(kv => !paArchives.Contains(kv.Key)).Sum(kv => kv.Value));
    }
}
