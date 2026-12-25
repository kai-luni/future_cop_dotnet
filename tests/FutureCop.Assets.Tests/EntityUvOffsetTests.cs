using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 230: entity model UV offset (+0x92/+0x93, <c>gSubmitModelWithUvOffset.c:54-72</c>,
/// <c>gSetModelUvOffset.c:39</c>, <c>gEmitShadedPart.c:141-214</c>, <c>gEmitFlatShadedPoly.c:133-179</c>)
/// applied on the draw paths corresponding to <c>func_8002ACB4</c> callers, covering both software
/// rasterization and <see cref="IPrimitiveSink"/>, while scene nodes, terrain, and player mechs keep
/// zero offset and each entity resets to 0.
/// </summary>
public sealed class EntityUvOffsetTests
{
    private const string Conft = "PA/CONFT.MIS";
    private const string M4A1 = "CW/M4A1.MIS";
    private const string M1A1 = "CW/M1A1.MIS";

    private sealed record RecordedTriangle(
        int X0, int Y0, int U0, int V0,
        int X1, int Y1, int U1, int V1,
        int X2, int Y2, int U2, int V2,
        ushort Tpage, ushort Clut, bool Semi);

    private sealed class RecordingSink : IPrimitiveSink
    {
        public List<RecordedTriangle> Textured { get; } = new();
        public int FlatCount { get; private set; }

        public void TexturedTriangle(
            int x0, int y0, int u0, int v0, byte r0, byte g0, byte b0,
            int x1, int y1, int u1, int v1, byte r1, byte g1, byte b1,
            int x2, int y2, int u2, int v2, byte r2, byte g2, byte b2,
            ushort tpage, ushort clut, bool semi) =>
            Textured.Add(new RecordedTriangle(x0, y0, u0, v0, x1, y1, u1, v1, x2, y2, u2, v2, tpage, clut, semi));

        public void FlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue) => FlatCount++;

        public void SemiTransparentFlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue, int abr) { }
    }

    private static LevelScene OpenConftScene()
    {
        string mission = RetailMissions.Find(Conft)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        return scene;
    }

    private static void StepFrame(LevelScene scene, PadButtons buttons)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
        uint translated = MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
        scene.HeldButtons = buttons;
        scene.HeldPadWord = translated;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, translated, AnalogPad.Digital);
    }

    private static (int MinX, int MinY, int MaxX, int MaxY) ProjectedBounds(Model model, Gte.Mat matrix)
    {
        const int ofx = 160 << 16, ofy = 120 << 16;
        var verts = model.Vertices[1];
        var projected = new ScreenVertex[verts.Count];
        ModelRender.Project(Gte.Load(matrix), verts, LevelScene.Focal, ofx, ofy, 1, projected);
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (var v in projected)
        {
            if ((v.Clip & 1) != 0) continue;
            int x = unchecked((short)(v.Xy & 0xFFFF));
            int y = unchecked((short)(v.Xy >> 16));
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
        }
        return (Math.Max(0, minX), Math.Max(0, minY), Math.Min(LevelScene.Width - 1, maxX), Math.Min(LevelScene.Height - 1, maxY));
    }

    private static List<RecordedTriangle> ExpectedModelTriangles(LevelScene scene, Model model, Gte.Mat matrix, ushort uvOffset)
    {
        return ExpectedModelTriangles(scene, model, model.Vertices[1], 0, matrix, uvOffset);
    }

    /// <summary>
    /// Expected textured triangles of <paramref name="verts"/> drawn at <paramref name="matrix"/>
    /// with <paramref name="uvOffset"/>, through the same projection and part walk
    /// <see cref="LevelScene.QueueModel"/> runs (scripted models take the ScriptRender path).
    /// </summary>
    private static List<RecordedTriangle> ExpectedModelTriangles(LevelScene scene, Model model,
        IReadOnlyList<Vertex> verts, int frame, Gte.Mat matrix, ushort uvOffset)
    {
        var sink = new RecordingSink();
        var prevSink = scene.Sink;
        scene.Sink = sink;
        try
        {
            var projected = new ScreenVertex[verts.Count];
            if (model.IsScripted)
                ScriptRender.Project(model, verts, frame, matrix, LevelScene.Focal, 160 << 16, 120 << 16, 1, projected);
            else
                ModelRender.Project(Gte.Load(matrix), verts, LevelScene.Focal, 160 << 16, 120 << 16, 1, projected);
            var widths = model.Widths.TryGetValue(1, out var w) ? w.ToArray() : Array.Empty<short>();
            var faces = ModelRender.WalkTextured(model.Polygons, projected, widths, 0xFF, 0, uvOffset);
            foreach (var face in faces)
                scene.DrawModelFace(face, model);
            return sink.Textured;
        }
        finally
        {
            scene.Sink = prevSink;
        }
    }

    private static ushort ShiftUv16(int u, int v, ushort uvOffset)
    {
        uint packed = (uint)((u & 0xFF) | ((v & 0xFF) << 8));
        return unchecked((ushort)(packed + uvOffset));
    }

    /// <summary>
    /// Todo 241 acceptance: shipped M4A1 type-6 prop 501 carries tACT+0x22 = 56 / +0x23 = 32, so
    /// the linked-prop handler holds obj+0x92/+0x93 = 56/32 (<c>gInitEntityBase.c:116-117</c>) and
    /// the CactLinkedPropPrimitives pass draws its model with the packed 8248 added to u/v. The
    /// zero-byte props of the same mission keep offset 0 and draw unshifted.
    /// </summary>
    [MissionFact(M4A1)]
    public void ShippedM4A1Type6Prop501_SeedsUvOffsetFromItsRecord_AndShiftsTheLinkedPropPassUvs()
    {
        string mission = RetailMissions.Find(M4A1)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        scene.TextureAnimationsDisabled = true;

        var prop = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == 501);
        Assert.Equal(6, prop.DispatchType);
        Assert.Equal(56, prop.Record.U8(0x22));
        Assert.Equal(32, prop.Record.U8(0x23));
        Assert.Equal(56, prop.Uv92);
        Assert.Equal(32, prop.Uv93);
        Assert.Equal((ushort)8248, prop.ModelUvOffset);
        Assert.Null(prop.BaseModel);                                   // kind 6 has no type-11 base

        var zeroProps = scene.Entities.Units.OfType<CactLinkedPropBase>()
            .Where(p => p.Record.U8(0x22) == 0 && p.Record.U8(0x23) == 0).ToList();
        Assert.NotEmpty(zeroProps);
        Assert.All(zeroProps, p => Assert.Equal(0, p.ModelUvOffset));

        // The viewer camera and pass origin follow the walker; put it beside the prop so the model
        // projects inside the frame instead of clipping.
        scene.AttachWalker(new MechBody { X = prop.X + 4000, Y = prop.Y, Z = prop.Z, Form = 0 });
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        var sink = new RecordingSink();
        scene.Sink = sink;
        scene.Render(camera);
        var withSeed = sink.Textured.ToList();

        // Zeroing the two bytes of this one prop isolates its own primitives in the frame stream:
        // another prop of the same model elsewhere on screen cancels out of the two differences.
        byte uv92 = prop.Uv92, uv93 = prop.Uv93;
        var zeroSink = new RecordingSink();
        scene.Sink = zeroSink;
        prop.Uv92 = 0;
        prop.Uv93 = 0;
        scene.Render(camera);
        scene.Sink = null;
        prop.Uv92 = uv92;
        prop.Uv93 = uv93;
        var zeroed = zeroSink.Textured.ToList();

        var view = scene.LastView!.Value;
        var model = prop.Model!;
        int frame = Math.Max(0, (int)(prop.Animation?.Frame ?? 0));
        var matrix = scene.PlacedMatrix(prop.X, prop.Y, prop.Z, view, prop.Placement.Pose.W);
        var shifted = ExpectedLiveEntityTriangles(scene, model, frame, matrix, prop.ModelUvOffset);
        var unshifted = ExpectedLiveEntityTriangles(scene, model, frame, matrix, 0);
        Assert.NotEmpty(shifted);
        Assert.NotEqual(unshifted, shifted);
        AssertSameMultiset(shifted, Difference(withSeed, zeroed));
        AssertSameMultiset(unshifted, Difference(zeroed, withSeed));
    }

    /// <summary>Multiset difference: every occurrence of <paramref name="remove"/> dropped once.</summary>
    private static List<RecordedTriangle> Difference(List<RecordedTriangle> from, List<RecordedTriangle> remove)
    {
        var rest = remove.ToList();
        var result = new List<RecordedTriangle>();
        foreach (var tri in from)
        {
            if (!rest.Remove(tri)) result.Add(tri);
        }
        return result;
    }

    private static void AssertSameMultiset(List<RecordedTriangle> expected, List<RecordedTriangle> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        var rest = actual.ToList();
        foreach (var tri in expected)
            Assert.True(rest.Remove(tri), $"Missing triangle {tri}");
    }

    /// <summary>
    /// Todo 241 acceptance, other linked-prop half: the type-11 base a kind-8/33/36 prop spawns at
    /// <c>obj +0x104</c> comes from the same tACT record (<c>gInitObjectFromDef.c:285</c>,
    /// <c>def.state = st</c>), so a kind-33 record re-authored with +0x22 = 0x11 / +0x23 = 0x22
    /// seeds the prop, its base and its second child with the packed 0x2211, and the
    /// CactLinkedPropPrimitives pass draws all three shifted. M1A1 record 128 (models 50/51/50) is
    /// the shipped kind-33 prop; the bytes go onto that record at test time because no shipped
    /// kind-8/30/33/36 record carries a non-zero offset.
    /// </summary>
    [MissionFact(M1A1)]
    public void ReauthoredM1A1Kind33Record_SeedsBaseAndChildUvOffsetFromTheSameRecord_AndShiftsTheirDraws()
    {
        string mission = RetailMissions.Find(M1A1)!;
        var shipped = MissionEntities.Parse(File.ReadAllBytes(mission))
            .Single(r => r.Container == EntityContainer.Cact && r.Id == 128 && r.Type == 33);
        byte[] src = (byte[])shipped.Source.Clone();
        src[0x22] = 0x11;
        src[0x23] = 0x22;
        var record = shipped with { Id = 9_241, Source = src };
        Assert.Equal(0, shipped.U8(0x22));
        Assert.Equal(0, shipped.U8(0x23));

        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        scene.TextureAnimationsDisabled = true;
        var prop = CactLinkedPropLoader.SpawnRecord(record, scene.Entities!, scene.ObjectRegistry,
            scene.ModelById,
            (x, z, rank) => LevelGround.PlacementHeight(scene.Map, x, z, rank) ?? 0,
            nextRandom: () => scene.CsacSpawner!.Random.Next(),
            probeGround: p => MechGround.Probe(scene.Map, p));
        Assert.NotNull(prop);
        Assert.NotEqual(0, prop!.RuntimeId);
        Assert.Equal(0x11, prop.Uv92);
        Assert.Equal(0x22, prop.Uv93);
        Assert.Equal((ushort)0x2211, prop.ModelUvOffset);
        Assert.NotNull(prop.BaseModel);
        Assert.NotNull(prop.BasePose);
        var child = Assert.IsType<CactLinkedPropChildEntity>(prop.Child);
        Assert.Equal((ushort)0x2211, child.ModelUvOffset);

        // The shipped record of the same id keeps the zero seed and stays unshifted.
        var shippedProp = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == 128);
        Assert.Equal(0, shippedProp.ModelUvOffset);
        Assert.Equal(0, shippedProp.Child!.ModelUvOffset);

        scene.AttachWalker(new MechBody { X = prop.X + 4000, Y = prop.Y, Z = prop.Z, Form = 0 });
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        var sink = new RecordingSink();
        scene.Sink = sink;
        scene.Render(camera);
        var withSeed = sink.Textured.ToList();

        // The shipped prop of the same record sits at the same pose, so its unshifted primitives
        // coincide with this one's: zeroing the re-authored record's family isolates its own faces.
        // The base at obj +0x104 and the child at obj +0x100 own their own +0x92/+0x93 (each runs
        // gInitEntityBase over the same source record, 8002A5F4.c:116-117), so all three carry the
        // seed and the control zeroes all three.
        byte uv92 = prop.Uv92, uv93 = prop.Uv93;
        var baseEntity = Assert.IsType<LinkedPropBaseEntity>(prop.BaseEntity);
        var secondChild = Assert.IsType<CactLinkedPropChildEntity>(prop.Child);
        byte baseUv92 = baseEntity.Uv92, baseUv93 = baseEntity.Uv93;
        byte childUv92 = secondChild.Uv92, childUv93 = secondChild.Uv93;
        var zeroSink = new RecordingSink();
        scene.Sink = zeroSink;
        prop.Uv92 = 0;
        prop.Uv93 = 0;
        baseEntity.Uv92 = 0;
        baseEntity.Uv93 = 0;
        secondChild.Uv92 = 0;
        secondChild.Uv93 = 0;
        scene.Render(camera);
        scene.Sink = null;
        prop.Uv92 = uv92;
        prop.Uv93 = uv93;
        baseEntity.Uv92 = baseUv92;
        baseEntity.Uv93 = baseUv93;
        secondChild.Uv92 = childUv92;
        secondChild.Uv93 = childUv93;
        var zeroed = zeroSink.Textured.ToList();
        var added = Difference(withSeed, zeroed);
        var removed = Difference(zeroed, withSeed);

        var view = scene.LastView!.Value;
        var pose = prop.BasePose!.Value;
        var baseMatrix = scene.PlacedMatrix(pose.Tx, pose.Ty, pose.Tz, view, pose.W);
        var baseShifted = ExpectedModelTriangles(scene, prop.BaseModel!, baseMatrix, prop.ModelUvOffset);
        var baseUnshifted = ExpectedModelTriangles(scene, prop.BaseModel!, baseMatrix, 0);
        Assert.NotEmpty(baseShifted);
        Assert.Contains(baseShifted[0], added);
        Assert.Contains(baseUnshifted[0], removed);

        int frame = Math.Max(0, (int)(prop.Animation?.Frame ?? 0));
        var propMatrix = scene.PlacedMatrix(prop.X, prop.Y, prop.Z, view, prop.Placement.Pose.W);
        var propShifted = ExpectedLiveEntityTriangles(scene, prop.Model!, frame, propMatrix, prop.ModelUvOffset);
        var propUnshifted = ExpectedLiveEntityTriangles(scene, prop.Model!, frame, propMatrix, 0);
        Assert.NotEmpty(propShifted);
        Assert.Contains(propShifted[0], added);
        Assert.Contains(propUnshifted[0], removed);
    }

    // ---- todo 241: the spawn seed of obj+0x92/+0x93 ------------------------------------------

    /// <summary>
    /// Todo 241 acceptance, animated type-11 half: a CONFT type-11 actor record re-authored with
    /// +0x22 = 0x11 / +0x23 = 0x22 loads through <see cref="CactType11Loader.SpawnRecord"/> (the
    /// scene's own load path, <c>gLoadActorChunk.c:145-164</c>) with obj+0x92/+0x93 = 11/22
    /// (<c>gInitEntityBase.c:116-117</c>) and the CactType11Primitives pass
    /// (<c>gEntityBaseHandler.c:83-87</c>) draws it with the packed 0x2211 added to u/v. CONFT's own
    /// type-11 records carry zero bytes, so they keep the zero seed and stay unshifted.
    /// </summary>
    [ConftFact]
    public void ReauthoredConftType11Record_SeedsUvOffset_AndTheAnimatedActorPassDrawsItShifted()
    {
        var scene = OpenConftScene();
        var records = MissionEntities.Parse(File.ReadAllBytes(RetailMissions.Find(Conft)!));
        var actors = scene.Entities!.Units.OfType<CactType11Entity>().ToList();
        Assert.NotEmpty(actors);
        Assert.All(actors, a => Assert.Equal(0, a.ModelUvOffset));   // every CONFT record is zero
        var shipped = records.First(r => r.Id == actors[0].RecordId);
        Assert.Equal(0, shipped.U8(0x22));
        Assert.Equal(0, shipped.U8(0x23));

        byte[] src = (byte[])shipped.Source.Clone();
        src[0x22] = 0x11;
        src[0x23] = 0x22;
        var actor = CactType11Loader.SpawnRecord(shipped with { Id = 9_243, Source = src },
            scene.Entities!, scene.ObjectRegistry, scene.ModelById,
            (x, z, rank) => LevelGround.PlacementHeight(scene.Map, x, z, rank) ?? 0,
            () => scene.CsacSpawner!.Random.Next());
        Assert.NotNull(actor);
        Assert.NotEqual(0, actor!.RuntimeId);
        Assert.Equal(0x11, actor.Uv92);
        Assert.Equal(0x22, actor.Uv93);
        Assert.Equal((ushort)0x2211, actor.ModelUvOffset);
        Assert.Equal(0u, actor.Flags & 0x20u);                        // the draw gate of :83-87

        scene.TextureAnimationsDisabled = true;
        scene.AttachWalker(new MechBody { X = actor.X + 4000, Y = actor.Y, Z = actor.Z, Form = 0 });
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        var sink = new RecordingSink();
        scene.Sink = sink;
        scene.Render(camera);
        var withSeed = sink.Textured.ToList();

        byte uv92 = actor.Uv92, uv93 = actor.Uv93;
        var zeroSink = new RecordingSink();
        scene.Sink = zeroSink;
        actor.Uv92 = 0;
        actor.Uv93 = 0;
        scene.Render(camera);
        scene.Sink = null;
        actor.Uv92 = uv92;
        actor.Uv93 = uv93;

        var view = scene.LastView!.Value;
        int frame = Math.Max(0, (int)actor.Animation.Frame);
        var matrix = scene.PlacedMatrix(actor.X, actor.Y, actor.Z, view, actor.Basis);
        var shifted = ExpectedLiveEntityTriangles(scene, actor.Model, frame, matrix, actor.ModelUvOffset);
        var unshifted = ExpectedLiveEntityTriangles(scene, actor.Model, frame, matrix, 0);
        Assert.NotEmpty(shifted);
        Assert.NotEqual(unshifted, shifted);
        AssertSameMultiset(shifted, Difference(withSeed, zeroSink.Textured.ToList()));
        AssertSameMultiset(unshifted, Difference(zeroSink.Textured.ToList(), withSeed));
    }

    /// <summary>
    /// Todo 241 acceptance, clip-less sign half: every shipped M4A1 type-11 record is portable to
    /// the stationary sign path (no animation clips) and carries a non-zero +0x22/+0x23
    /// (36/91, 29/0 and 29/11), so the sign pass of <see cref="LevelScene.Render"/>
    /// (<see cref="LevelScene"/> <c>QueueTerrainSigns</c>) draws all 18 with their packed offset.
    /// The sign triangles are the frame minus the same frame with <c>TerrainSignsDisabled</c>.
    /// </summary>
    [MissionFact(M4A1)]
    public void ShippedM4A1Type11Signs_SeedUvOffsetFromTheirRecords_AndTheSignPassDrawsThemShifted()
    {
        string mission = RetailMissions.Find(M4A1)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        scene.TextureAnimationsDisabled = true;

        var records = MissionEntities.Parse(File.ReadAllBytes(mission));
        // The LoadTerrainSigns gate: a Cact type-11 record whose model resolves, has no animation
        // clips and whose tACT +0x25 step bit is clear.
        bool IsSign(EntityRecord r) =>
            r is { Container: EntityContainer.Cact, Type: 11, Source.Length: >= 0x2C }
            && (r.U8(0x25) & 1) == 0
            && scene.ModelById(r.Model()) is { } m
            && m.AnimationClips.Count == 0
            && m.Vertices.TryGetValue(1, out var v) && v.Count > 0;
        var signs = records.Where(IsSign).ToList();
        Assert.Equal(18, signs.Count(r => ((r.U8(0x23) << 8) | r.U8(0x22)) != 0));
        Assert.True(signs.Count > 18, "The frame also holds signs whose record bytes are zero");
        Assert.Empty(scene.Entities!.Units.OfType<CactType11Entity>());  // no M4A1 record is animated

        // Stand beside a sign whose record bytes are non-zero: an off-screen sign adds no
        // triangles, so only the seeding of a visible one can move the frame.
        var first = signs.First(r => ((r.U8(0x23) << 8) | r.U8(0x22)) != 0);
        Assert.Empty(scene.ModelById(first.Model())!.AnimationClips);
        scene.AttachWalker(new MechBody { X = first.X + 4000, Y = first.Y, Z = first.Z, Form = 0 });
        var camera = new LevelCamera(0.0, 20.0, 0x1200);

        var sink = new RecordingSink();
        scene.Sink = sink;
        scene.Render(camera);
        var withSigns = sink.Textured.ToList();
        scene.TerrainSignsDisabled = true;
        var plainSink = new RecordingSink();
        scene.Sink = plainSink;
        scene.Render(camera);
        scene.Sink = null;
        scene.TerrainSignsDisabled = false;
        var signTriangles = Difference(withSigns, plainSink.Textured.ToList());
        Assert.NotEmpty(signTriangles);

        var view = scene.LastView!.Value;
        var expected = new List<RecordedTriangle>();
        int visibleSeed = 0;
        foreach (var r in signs)
        {
            // gInitType11Entity.c:153-180 as LoadTerrainSigns places the sign.
            int mode = unchecked((sbyte)r.U8(0x24));
            int rank = mode switch { 0 => -1, 1 => -2, _ => mode - 2 };
            int y = (LevelGround.PlacementHeight(scene.Map, r.X, r.Z, rank) ?? 0)
                + BinaryPrimitives.ReadInt32LittleEndian(r.Source.AsSpan(0x28));
            var (sin, cos) = RetailAngles.SinCos(r.U16(0x26));
            var matrix = scene.PlacedMatrix(r.X, y, r.Z, view,
                new[] { cos, 0, -sin, 0, 0x10000, 0, sin, 0, cos });
            ushort packed = (ushort)((r.U8(0x23) << 8) | r.U8(0x22));
            var faces = ExpectedModelTriangles(scene, scene.ModelById(r.Model())!, matrix, packed);
            if (packed != 0) visibleSeed += faces.Count;
            expected.AddRange(faces);
        }
        Assert.True(visibleSeed > 0, "At least one visible sign carries a non-zero record offset");
        AssertSameMultiset(expected, signTriangles);
    }

    /// <summary>
    /// Todo 241 acceptance, elevator half: a type-10 record re-authored with +0x22 = 0x33 /
    /// +0x23 = 0x44 built by the registry (<c>MapObjectRegistry.CreateMissionObject</c> ->
    /// <see cref="Elevator"/>, <c>gInitElevator.c:87</c>) carries the packed 0x4433 and the
    /// elevator pass of <see cref="LevelScene.Render"/> draws it with that offset. No shipped
    /// type-10 record has a non-zero offset, so the shipped lifts stay at 0.
    /// </summary>
    [ConftFact]
    public void ReauthoredType10Record_SeedsUvOffset_AndTheElevatorPassDrawsItShifted()
    {
        var scene = OpenConftScene();
        var records = MissionEntities.Parse(File.ReadAllBytes(RetailMissions.Find(Conft)!));
        var shipped = records.First(r => r.Type == Elevator.EntityType);
        Assert.Equal(0, shipped.U8(0x22));
        Assert.Equal(0, shipped.U8(0x23));
        Assert.All(scene.ObjectRegistry.Elevators, l => Assert.Equal(0, l.ModelUvOffset));

        byte[] src = (byte[])shipped.Source.Clone();
        src[0x22] = 0x33;
        src[0x23] = 0x44;
        var record = shipped with { Id = 9_242, X = shipped.X + 0x1000, Source = src };
        var lift = Assert.IsType<Elevator>(
            scene.ObjectRegistry.CreateMissionObject(record, 9_242));
        Assert.Equal(0x33, lift.Uv92);
        Assert.Equal(0x44, lift.Uv93);
        Assert.Equal((ushort)0x4433, lift.ModelUvOffset);
        Assert.Contains(lift, scene.ObjectRegistry.Elevators);

        scene.TextureAnimationsDisabled = true;
        scene.AttachWalker(new MechBody { X = lift.X + 4000, Y = lift.Y, Z = lift.Z, Form = 0 });
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        var sink = new RecordingSink();
        scene.Sink = sink;
        scene.Render(camera);
        var withLift = sink.Textured.ToList();

        lift.Remove?.Invoke(lift);
        Assert.DoesNotContain(lift, scene.ObjectRegistry.Elevators);
        var plainSink = new RecordingSink();
        scene.Sink = plainSink;
        scene.Render(camera);
        scene.Sink = null;
        var liftTriangles = Difference(withLift, plainSink.Textured.ToList());
        Assert.NotEmpty(liftTriangles);

        var view = scene.LastView!.Value;
        var basis = new int[9];
        MechWalker.RotationMatrix(lift.Angle, 0, 0, basis);
        var model = scene.ModelById(record.Model())!;
        var shifted = ExpectedModelTriangles(scene, model,
            scene.PlacedMatrix(lift.X, lift.Y, lift.Z, view, basis), lift.ModelUvOffset);
        Assert.NotEmpty(shifted);
        AssertSameMultiset(shifted, liftTriangles);
    }

    /// <summary>
    /// Todo 241 acceptance, Sky Captain half: the shipped type-0x25 record re-authored with
    /// +0x22 = 0x12 / +0x23 = 0x34 and fed through the system's own spawn
    /// (<see cref="SkyCaptainSystem.SpawnFromRecords"/>, <c>800357C0.c</c> handler init) seeds the
    /// target with the packed 0x3412 (<c>gInitEntityBase.c:116-117</c>), and the Sky Captain pass of
    /// <see cref="LevelScene.Render"/> draws the body model with that offset
    /// (<c>gEntityBaseHandler.c:83-87</c>).
    /// </summary>
    [ConftFact]
    public void ReauthoredType25Record_SeedsUvOffset_AndTheSkyCaptainPassDrawsItShifted()
    {
        var scene = OpenConftScene();
        var sky = scene.SkyCaptain!;
        Assert.NotNull(sky.Target);
        Assert.Equal(0, sky.Target!.ModelUvOffset);                    // shipped record is zero

        var parsed = MissionEntities.Parse(File.ReadAllBytes(RetailMissions.Find(Conft)!));
        var records = parsed.ToList();
        int index = records.FindIndex(r => r.Type == SkyCaptainSystem.SkyCaptainType);
        Assert.True(index >= 0);
        Assert.Equal(0, records[index].U8(0x22));
        Assert.Equal(0, records[index].U8(0x23));
        byte[] src = (byte[])records[index].Source.Clone();
        src[0x22] = 0x12;
        src[0x23] = 0x34;
        var reauthored = records.ToArray();
        reauthored[index] = records[index] with { Source = src };
        sky.SpawnFromRecords(reauthored, scene.MechWorld,
            pos => LevelGround.Height(scene.Map, pos[0], pos[1], pos[2], out _), scene.Actor.Id);

        Assert.NotNull(sky.Target);
        Assert.Equal(0x12, sky.Target!.Uv92);
        Assert.Equal(0x34, sky.Target.Uv93);
        Assert.Equal((ushort)0x3412, sky.Target.ModelUvOffset);
        Assert.True(sky.Visible);

        scene.TextureAnimationsDisabled = true;
        var body = sky.Drone!.Body;
        scene.AttachWalker(new MechBody { X = body.Pos[0] + 4000, Y = body.Pos[1], Z = body.Pos[2], Form = 0 });
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        var sink = new RecordingSink();
        scene.Sink = sink;
        scene.Render(camera);
        var withSeed = sink.Textured.ToList();

        var zeroSink = new RecordingSink();
        scene.Sink = zeroSink;
        sky.Target.Uv92 = 0;
        sky.Target.Uv93 = 0;
        scene.Render(camera);
        scene.Sink = null;

        var view = scene.LastView!.Value;
        var origin = scene.MechWorld;
        int frame = Math.Max(0, (int)(body.Animation?.Frame ?? 0));
        var r = body.BasisRows;
        var local = new Gte.Mat(new[] { r[0][0], r[0][1], r[0][2], r[1][0], r[1][1], r[1][2], r[2][0], r[2][1], r[2][2] },
            ((body.Pos[0] - origin.X) >> 4) << 4, ((body.Pos[1] - origin.Y) >> 4) << 4,
            ((body.Pos[2] - origin.Z) >> 4) << 4);
        var matrix = ScriptRender.Compose(local, view);
        var model = scene.ModelById(sky.ModelId)!;
        var shifted = ExpectedLiveEntityTriangles(scene, model, frame, matrix, (ushort)0x3412);
        var unshifted = ExpectedLiveEntityTriangles(scene, model, frame, matrix, 0);
        Assert.NotEmpty(shifted);
        Assert.NotEqual(unshifted, shifted);
        AssertSameMultiset(shifted, Difference(withSeed, zeroSink.Textured.ToList()));
        AssertSameMultiset(unshifted, Difference(zeroSink.Textured.ToList(), withSeed));
    }


    /// <summary>
    /// Expected triangles of one live entity drawn by the pass that owns it: the vertex block and
    /// frame are the ones <see cref="LevelScene"/> selects (<c>IsScripted ? 1 : frame + 1</c>).
    /// </summary>
    private static List<RecordedTriangle> ExpectedLiveEntityTriangles(LevelScene scene, Model model,
        int frame, Gte.Mat matrix, ushort uvOffset)
    {
        var verts = model.Vertices[model.IsScripted ? 1 : frame + 1];
        return ExpectedModelTriangles(scene, model, verts, frame, matrix, uvOffset);
    }

    /// <summary>
    /// Todo 241 acceptance: CONFT's four non-zero team-2 Csac kinds (type 5 id 77, type 8 id 18,
    /// type 9 id 33, type 28 id 57) spawn through func_8006125C on <c>AdvanceSoloFrame</c> and carry
    /// the record's tACT+0x22/+0x23 in obj+0x92/+0x93 (<c>gInitEntityBase.c:116-117</c>); the
    /// spawned-unit pass of <see cref="LevelScene.Render"/> draws them through func_8002ACB4, so the
    /// textured primitives of each unit carry the packed offset added to u/v. All four shipped
    /// records have +0x22 = 0 and +0x23 = 24/76/78 (<c>gSetModelUvOffset.c:39</c>).
    /// </summary>
    [ConftFact]
    public void ConftTeam2CsacUnits_SeedUvOffsetFromTheirRecord_AndShiftTheDrawnSpawnedUnitUvs()
    {
        var scene = OpenConftScene();
        var spawner = scene.CsacSpawner!;
        var camera = new LevelCamera(0.0, 20.0, 0x1800);
        scene.TextureAnimationsDisabled = true;

        (int Id, int Type, int Uv93)[] shipped = { (77, 5, 76), (18, 8, 24), (33, 9, 76), (57, 28, 78) };
        var units = new List<SpawnedCsacUnit>();
        foreach (var (id, type, uv93) in shipped)
        {
            var slot = spawner.Slots.Single(s => s.Record.Id == id);
            Assert.Equal(type, slot.Record.Type);
            Assert.Equal(2, slot.Record.Team);
            Assert.Equal(0, slot.Record.U8(0x22));
            Assert.Equal(uv93, slot.Record.U8(0x23));

            Assert.True(spawner.ApplyCommandById(id, CsacUnitSpawner.CommandQueueBurst, 1));
            StepFrame(scene, PadButtons.None);
            var unit = spawner.SpawnedUnits.LastOrDefault(u => u.SourceSlot.Record.Id == id);
            Assert.NotNull(unit);
            Assert.NotEqual(0, unit!.RuntimeId);
            Assert.Equal(0, unit.Uv92);
            Assert.Equal(uv93, unit.Uv93);
            Assert.Equal((ushort)(uv93 << 8), unit.ModelUvOffset);
            units.Add(unit);
        }

        foreach (var unit in units)
        {
            var model = scene.ModelById(unit.ModelId)!;
            int frame = Math.Max(0, (int)(unit.Animation?.Frame ?? 0));
            // Keep the unit inside the active table so the frame walk neither retires nor culls it.
            var walker = scene.Walker!;
            (walker.X, walker.Y, walker.Z) = (unit.X + 0x2000, unit.Y, unit.Z);
            StepFrame(scene, PadButtons.None);
            Assert.NotEqual(0, unit.RuntimeId);
            frame = Math.Max(0, (int)(unit.Animation?.Frame ?? 0));

            // Pin the controlled caller camera: this test teleports the walker beside each unit
            // to inspect its drawn UV-shifted triangles, not to test chase-camera spring settling.
            scene.UseOrbitElevationAndBoomForTests = true;
            var sink = new RecordingSink();
            scene.Sink = sink;
            scene.Render(camera);
            scene.Sink = null;

            var view = scene.LastView!.Value;
            var matrix = scene.PlacedMatrix(unit.X, unit.Y, unit.Z, view, LevelScene.UnitBasisOf(unit));
            var shifted = ExpectedLiveEntityTriangles(scene, model, frame, matrix, unit.ModelUvOffset);
            var unshifted = ExpectedLiveEntityTriangles(scene, model, frame, matrix, 0);
            Assert.NotEmpty(shifted);
            Assert.NotEqual(unshifted, shifted);

            foreach (var tri in shifted)
                Assert.Contains(tri, sink.Textured);
            foreach (var tri in unshifted)
                Assert.DoesNotContain(tri, sink.Textured);

            // The type-8 twin draws its linked type-11 base on the same pass from the same record
            // (gInitObjectFromDef.c:285, def.state = st), hence with the same packed offset.
            if (unit.LinkedTurret is { } linked)
            {
                var baseModel = linked.BaseModel;
                var pose = linked.BasePose;
                var baseMatrix = scene.PlacedMatrix(pose.Tx, pose.Ty, pose.Tz, view, pose.W);
                var baseShifted = ExpectedModelTriangles(scene, baseModel, baseMatrix, unit.ModelUvOffset);
                var baseUnshifted = ExpectedModelTriangles(scene, baseModel, baseMatrix, 0);
                Assert.NotEmpty(baseShifted);
                foreach (var tri in baseShifted)
                    Assert.Contains(tri, sink.Textured);
                foreach (var tri in baseUnshifted)
                    Assert.DoesNotContain(tri, sink.Textured);
            }
        }
    }

    [ConftFact]
    public void ConftOutpostCapture_ThroughAdvanceSoloFrame_ShiftsOutpostAndChildTexturedUvs_AndSoftwareRaster()
    {
        var scene = OpenConftScene();
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        Assert.Equal(60, outpost.StepA);
        Assert.Equal(0, outpost.StepB);
        Assert.Equal(0, outpost.Value92);
        Assert.Equal(0, outpost.Value93);
        Assert.Equal(0, outpost.ModelUvOffset);
        Assert.NotNull(outpost.ChildPart);
        Assert.Equal(0, outpost.ChildPart!.ModelUvOffset);

        var parentModel = scene.ModelById(outpost.ModelId)!;
        var childModel = scene.ModelById(outpost.ChildModelId)!;
        Assert.Contains(parentModel.Textures, t => t.TypeLoaded == 2);

        // Place the walker inside outpost 113's capture radius and freeze texture flipbooks so the
        // pre/post capture comparison isolates the capture's UV shift alone.
        scene.TextureAnimationsDisabled = true;
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (outpost.X + 0x2000, outpost.Y, outpost.Z);
        var camera = new LevelCamera(0.0, 20.0, 0x1800);

        // Step idle frames so the walker/camera settle and L1 is on a fresh press edge, then render before capture.
        for (int i = 0; i < 5; i++)
            StepFrame(scene, PadButtons.None);
        Assert.Equal(0, outpost.CaptureMode);

        var beforeSink = new RecordingSink();
        scene.Sink = beforeSink;
        scene.Render(camera);
        scene.Sink = null;
        scene.Render(camera);
        byte[] beforeRgb = (byte[])scene.Rgb.Clone();

        var beforeView = scene.LastView!.Value;
        // The pair's two spawn poses (8002C584.c:365-369, 385-386): the child at the record position
        // with the tACT +0x46 yaw, the outpost on the child's part-0 vertex under the +0x38 heading.
        var (beforeChildPose, beforeParentPose) = outpost.SpawnPoses(childModel);
        var beforeParentMatrix = scene.PlacedMatrix(beforeParentPose.Tx, beforeParentPose.Ty,
            beforeParentPose.Tz, beforeView, beforeParentPose.W);
        var beforeChildMatrix = scene.PlacedMatrix(beforeChildPose.Tx, beforeChildPose.Ty,
            beforeChildPose.Tz, beforeView, beforeChildPose.W);
        var expectedParentBefore = ExpectedModelTriangles(scene, parentModel, beforeParentMatrix, 0);
        var expectedChildBefore = ExpectedModelTriangles(scene, childModel, beforeChildMatrix, 0);
        Assert.NotEmpty(expectedParentBefore);

        // Before capture, the production Render stream contains the unshifted outpost triangles.
        foreach (var tri in expectedParentBefore.Concat(expectedChildBefore))
            Assert.Contains(tri, beforeSink.Textured);

        // Keep walker at the same pose and press L1 to claim outpost 113 via AdvanceSoloFrame.
        StepFrame(scene, PadButtons.L1);
        Assert.Equal(1, outpost.CaptureMode);
        Assert.Equal(60, outpost.Value92);
        Assert.Equal(0, outpost.Value93);
        Assert.Equal((ushort)60, outpost.ModelUvOffset);
        Assert.Equal((ushort)60, outpost.ChildPart.ModelUvOffset);

        var afterSink = new RecordingSink();
        scene.Sink = afterSink;
        scene.Render(camera);
        scene.Sink = null;
        scene.Render(camera);
        byte[] afterRgb = (byte[])scene.Rgb.Clone();

        // Expected retail-shifted triangles: u' = (u + 60) & 0xFF, v' = (v + ((u + 60) >> 8)) & 0xFF.
        var afterView = scene.LastView!.Value;
        var (afterChildPose, afterParentPose) = outpost.SpawnPoses(childModel);
        var afterParentMatrix = scene.PlacedMatrix(afterParentPose.Tx, afterParentPose.Ty,
            afterParentPose.Tz, afterView, afterParentPose.W);
        var afterChildMatrix = scene.PlacedMatrix(afterChildPose.Tx, afterChildPose.Ty,
            afterChildPose.Tz, afterView, afterChildPose.W);
        var expectedParentAfterUnshifted = ExpectedModelTriangles(scene, parentModel, afterParentMatrix, 0);
        var expectedParentAfter = ExpectedModelTriangles(scene, parentModel, afterParentMatrix, 60);
        var expectedChildAfter = ExpectedModelTriangles(scene, childModel, afterChildMatrix, 60);
        Assert.Equal(expectedParentAfterUnshifted.Count, expectedParentAfter.Count);
        for (int i = 0; i < expectedParentAfterUnshifted.Count; i++)
        {
            var b = expectedParentAfterUnshifted[i];
            var a = expectedParentAfter[i];
            ushort s0 = ShiftUv16(b.U0, b.V0, 60);
            ushort s1 = ShiftUv16(b.U1, b.V1, 60);
            ushort s2 = ShiftUv16(b.U2, b.V2, 60);
            Assert.Equal((s0 & 0xFF, (s0 >> 8) & 0xFF), (a.U0, a.V0));
            Assert.Equal((s1 & 0xFF, (s1 >> 8) & 0xFF), (a.U1, a.V1));
            Assert.Equal((s2 & 0xFF, (s2 >> 8) & 0xFF), (a.U2, a.V2));
        }

        // The production Render stream contains the shifted parent and child triangles, and no
        // longer emits the unshifted outpost triangles.
        foreach (var tri in expectedParentAfter.Concat(expectedChildAfter))
            Assert.Contains(tri, afterSink.Textured);
        foreach (var tri in expectedParentAfterUnshifted)
            Assert.DoesNotContain(tri, afterSink.Textured);

        // Software rasterizer: pixels inside the outpost's projected box change because of the
        // shifted texture coordinates.
        var (minX, minY, maxX, maxY) = ProjectedBounds(parentModel, afterParentMatrix);
        int changedInOutpost = 0;
        for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                int o = (y * LevelScene.Width + x) * 3;
                if (beforeRgb[o] != afterRgb[o] || beforeRgb[o + 1] != afterRgb[o + 1] || beforeRgb[o + 2] != afterRgb[o + 2])
                    changedInOutpost++;
            }
        Assert.True(changedInOutpost > 0, "Expected software raster pixels inside captured outpost bounds to change");
    }

    [ConftFact]
    public void ConftCact151_0x44Command_ThroughAdvanceSoloFrame_ShiftsGroup11Emplacements_WithoutLeakingToSceneNodesOrTerrain()
    {
        var scene = OpenConftScene();
        var pads = scene.PurchasePads!;
        var pad = pads.FindPad(151)!;
        var actor245 = scene.Entities!.Units.OfType<CactType11Entity>().Single(a => a.RecordId == 245);
        Assert.Equal((ushort)0, actor245.ModelUvOffset);

        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (actor245.X + 0x2000, actor245.Y, actor245.Z);
        var camera = new LevelCamera(0.0, 20.0, 0x1800);
        // Pin the controlled caller camera so beforeSink and afterSink share one view across the
        // teleport + single AdvanceSoloFrame step (inspecting UV shift isolation, not chase eye).
        scene.UseOrbitElevationAndBoomForTests = true;
        scene.TextureAnimationsDisabled = true;

        var beforeSink = new RecordingSink();
        scene.Sink = beforeSink;
        scene.Render(camera);

        // Trigger Cact 151 slot 2 (0x44, arg=25 -> Uv92=0, Uv93=25 on group 11) and step one frame.
        pads.ApplyPadCommand7A(pad, 1);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, actor245.Uv92);
        Assert.Equal(25, actor245.Uv93);
        Assert.Equal((ushort)(25 << 8), actor245.ModelUvOffset);

        var afterSink = new RecordingSink();
        scene.Sink = afterSink;
        scene.Render(camera);

        var view = scene.LastView!.Value;
        var actorMatrix = scene.PlacedMatrix(actor245.X, actor245.Y, actor245.Z, view, actor245.Basis);
        var expectedBefore = ExpectedModelTriangles(scene, actor245.Model, actorMatrix, 0);
        var expectedAfter = ExpectedModelTriangles(scene, actor245.Model, actorMatrix, actor245.ModelUvOffset);
        Assert.NotEmpty(expectedAfter);

        foreach (var tri in expectedAfter)
            Assert.Contains(tri, afterSink.Textured);
        foreach (var tri in expectedBefore)
            Assert.DoesNotContain(tri, afterSink.Textured);

        // Scene props and terrain keep their unshifted UVs (only actor 245 and its group-11 peers shift).
        int unchangedCount = beforeSink.Textured.Intersect(afterSink.Textured).Count();
        Assert.True(unchangedCount > 0, "Expected terrain and scene props in the same frame to remain unshifted");
    }

    [ConftFact]
    public void ZeroHighHalfEntity_DrawsByteIdentical_AndPacked16BitAddCarriesUIntoV()
    {
        var scene = OpenConftScene();
        var vram = scene.Vram;

        // Seed two distinct texels at (24, 11) and (220, 10) on 15-bit page slot 4 (x = 256).
        WriteVram(vram, 256 + 220, 10, Abgr1555(31, 0, 0)); // red at (220, 10)
        WriteVram(vram, 256 + 24, 11, Abgr1555(0, 31, 0));  // green at (24, 11) = (220+60 & 255, 10 + carry)

        static ushort Abgr1555(int r5, int g5, int b5) =>
            (ushort)(((b5 & 0x1F) << 10) | ((g5 & 0x1F) << 5) | (r5 & 0x1F));

        static void WriteVram(Vram v, int x, int y, ushort val)
        {
            var bytes = new byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, val);
            v.LoadRect(x, y, 1, 1, bytes);
        }

        var synthetic = new Model { Id = 999230 };
        uint uv = (uint)(220 | (10 << 8) | (220 << 16) | (10 << 24));
        synthetic.Textures.Add(new TextureRecord(
            Offset: 0, Size: 16, TypeRaw: 2, TypeLoaded: 2, Rgb: 0x808080,
            Uv0: uv, Uv1: uv, TexIndex: 0, Clut: 0,
            Tpage: (ushort)(4 | (2 << 7)), SemiTransMode: null));

        static int PackXy(int x, int y) => ((y & 0xFFFF) << 16) | (x & 0xFFFF);
        var work = new Work(PackXy(0, 0), PackXy(40, 0), PackXy(0, 40), PackXy(40, 40), 100);

        // Zero high half: ApplyUvOffset is identity and draws byte-identical to raw UV.
        Assert.Equal((uint)((10 << 8) | 220), ModelRender.ApplyUvOffset((uint)((10 << 8) | 220), 0));
        Array.Clear(scene.Rgb);
        scene.DrawModelFace(new TexturedFace(3, 0, work, 0, Semi: false, UvOffset: 0), synthetic);
        byte[] zeroRgb = (byte[])scene.Rgb.Clone();
        int sample = (10 * LevelScene.Width + 10) * 3;
        Assert.Equal((255, 0, 0), (zeroRgb[sample], zeroRgb[sample + 1], zeroRgb[sample + 2]));

        // Non-zero offset with carry from u into v: (220 + 60) = 280 -> u=24, v=10+1=11.
        ushort carryOffset = 60; // (+0x92 = 60, +0x93 = 0)
        Assert.Equal((uint)((11 << 8) | 24), ModelRender.ApplyUvOffset((uint)((10 << 8) | 220), carryOffset));
        Array.Clear(scene.Rgb);
        scene.DrawModelFace(new TexturedFace(3, 0, work, 0, Semi: false, UvOffset: carryOffset), synthetic);
        Assert.Equal((0, 255, 0), (scene.Rgb[sample], scene.Rgb[sample + 1], scene.Rgb[sample + 2]));

        // Drawing an entity with offset 0 right after one with non-zero offset stays byte-identical.
        Array.Clear(scene.Rgb);
        scene.DrawModelFace(new TexturedFace(3, 0, work, 0, Semi: false, UvOffset: 0), synthetic);
        Assert.Equal(zeroRgb, scene.Rgb);
    }

    [ConftFact]
    public void SpawnedCsacUnit_With0x44Command_ShiftsUnitUvs_WhilePlayerMechStaysUnshifted()
    {
        var scene = OpenConftScene();
        Assert.True(scene.CsacSpawner!.ApplyCommandById(33, CsacUnitSpawner.CommandQueueBurst, 1));
        StepFrame(scene, PadButtons.None);
        var unit = Assert.Single(scene.CsacSpawner.SpawnedUnits.Where(u => u.SourceSlot.Record.Id == 33));
        var unitModel = scene.ModelById(unit.ModelId)!;

        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (unit.X + 0x2000, unit.Y, unit.Z);
        var camera = new LevelCamera(0.0, 20.0, 0x1800);
        // Pin the controlled caller camera: the walker is teleported beside airborne Csac unit 33
        // to inspect its drawn UV-shifted triangles.
        scene.UseOrbitElevationAndBoomForTests = true;
        scene.TextureAnimationsDisabled = true;

        // Send 0x44 (arg=40 -> Uv92=0, Uv93=40) via PurchasePadSystem and step AdvanceSoloFrame.
        Assert.True(scene.PurchasePads!.SendEntityCommand(unit, 0x44, 40));
        StepFrame(scene, PadButtons.None);
        Assert.Equal(0, unit.Uv92);
        Assert.Equal(40, unit.Uv93);
        Assert.Equal((ushort)(40 << 8), unit.ModelUvOffset);

        var sink = new RecordingSink();
        scene.Sink = sink;
        scene.Render(camera);

        var view = scene.LastView!.Value;
        var unitMatrix = scene.PlacedMatrix(unit.X, unit.Y, unit.Z, view, LevelScene.UnitBasisOf(unit));
        var expectedUnshifted = ExpectedModelTriangles(scene, unitModel, unitMatrix, 0);
        var expectedShifted = ExpectedModelTriangles(scene, unitModel, unitMatrix, unit.ModelUvOffset);
        Assert.NotEmpty(expectedShifted);

        foreach (var tri in expectedShifted)
            Assert.Contains(tri, sink.Textured);
        foreach (var tri in expectedUnshifted)
            Assert.DoesNotContain(tri, sink.Textured);
    }
}
