using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 123 rework: the type-12 placed-prop arm of <c>gRegisterGroundObject</c>
/// (<c>gHandlePlacedPropMsg.c:86</c>), registered AND drawn through the scene-prop render pass.
/// Shipped CW data opens this path - M2C 13, OV 3, M1A1 2, M3B 2, LAX1 1, M3A 1 type-12 records
/// (22 props) - so the registration and the visibility below are live gameplay, not parity-only
/// wiring. The type-25 mover arm (<c>gInitMoverObject.c:195</c>) registers with option bit 4
/// (<see cref="MoverObject"/>); the partially implemented linked gate is tested separately.
/// </summary>
public sealed class PlacedPropGroundObjectTests
{
    private static Model SingleBoxModel(short centerX = 0, short probeRadius = 0x40)
    {
        // One 3DBB record (count 1, so the first box is not skipped): centre (centerX, 16, 0), half sizes
        // (1, 4, 1) in 16-unit cells -> a 32-unit square top at (16 + 4) << 4 = 320 local units;
        // Short 7 (obj+0x6E) supplies the probe radius; deliberately leave short 6 at zero.
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write(ChunkReader.TagValue("Cobj"));
        writer.Write(new byte[52]);
        writer.Write(ChunkReader.TagValue("4DGI"));
        writer.Write(16);
        writer.Write(0);
        writer.Write(0x08000000 | 1);
        writer.Write(ChunkReader.TagValue("3DBB"));
        writer.Write(16 + 16);
        writer.Write(1);
        writer.Write(-1);
        foreach (short value in new short[] { centerX, 16, 0, 1, 4, 1, 0, probeRadius })
            writer.Write(value);
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, bytes.ToArray());
            return Assert.Single(new MisFile(path).Models);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static EntityRecord Record(int type, int x, int z, uint flags, byte[] source,
        EntityContainer container = EntityContainer.Cact) =>
        new(15, type, x, 0, z, flags, 0x100000, 0x10000, container, 0, 0, source, Array.Empty<int>(),
            new[] { new ResourceReference("Cobj", 34) });

    private static MapObjectRegistry RegistryWithModel(Model model, int groundHeight = 0)
    {
        var registry = new MapObjectRegistry();
        registry.LiveObjects.Allocate();
        registry.ResolveModel = _ => model;
        registry.GroundHeight = _ => groundHeight;
        return registry;
    }

    private static GroundObjectHit? Probe(MapObjectRegistry registry, int x, int z) =>
        registry.ProbeGroundObjects(new Vec3(x, 320, z));

    [Fact]
    public void Type12PlacedProp_RegistersFromTheCactLoaderAndProbesOnlyAfterTheCull()
    {
        // Shipped data opens this path: 22 type-12 records across the CW archives (M2C 13, OV 3,
        // M1A1 2, M3B 2, LAX1 1, M3A 1), so this wiring is live gameplay, not parity-only.
        // gHandlePlacedPropMsg.c:86 registers the prop on message 2, unconditional on that arm,
        // keyed by src->x2A (tACT +0x2A).
        var source = new byte[0x2C];
        source[0x2A] = 0x5A;
        var record = Record(PlacedProp.EntityType, 0x100000, 0x200000, 0x38298, source);
        var registry = RegistryWithModel(SingleBoxModel(centerX: 32, probeRadius: 1));

        Assert.Equal(1, registry.PlaceMissionObjects(new[] { record }));
        // gLoadActorChunk.c:105-146 default path -> gSpawnQueuedEntity.c:50-62: the prop is a
        // runtime entity, so it holds a live slot (unlike the type-0x60 scene nodes).
        Assert.IsType<PlacedProp>(Assert.Single(registry.LiveObjects.Entries));

        // func_8006320C:56 gates on 0x20000000, which only the active-set cull writes: a miss
        // before the cull, a hit after it - with no test-side write to the flags in between.
        int centerX = record.X + (32 << 4);
        Assert.Null(Probe(registry, centerX, record.Z));
        registry.CullActiveElevators(record.X, record.Z);
        // The small radius makes using the origin instead of the frame centre fail this probe.
        var hit = Probe(registry, centerX, record.Z);
        Assert.NotNull(hit);
        Assert.Equal((byte)0x5A, hit!.Value.Id);
        Assert.Equal(256, hit!.Value.Height); // (320 + 0x80) & -0x100, func_8006320C.c:81
    }

    [RetailFact]
    public void ShippedM2CPlacedProps_ReachTheRegionEntityPassAndCullOutsideItsWindow()
    {
        // Changed expectation (todo 253): the four assertions below used to read
        // LevelScene.VisibleSceneProps and assert that the prop is a member of
        // ObjectRegistry.SceneRenderProps, i.e. that it is drawn by the type-0x60 cell-window pass.
        // That pass was a stand-in: a placed prop is an entity of D_800A8F90
        // (gLoadActorChunk.c:105-146 default spawn -> gSpawnQueuedEntityAndGetId), and retail draws it
        // from the per-view entity gather (gBuildSingleViewObjectGrid.c:136-190) through the message-3
        // arm (gRunRegionObjectPass, 80062EB8.c:66-74 -> 8002AD58.c:83-87). The counters and the
        // membership now name that pass (LevelScene.VisiblePlacedProps / PlacedPropPasses) and the
        // pixel-level assertion is unchanged.
        //
        // Shipped data: M2C carries 13 type-12 records (CW total 22: OV 3, M1A1 2, M3B 2, LAX1 1,
        // M3A 1), so the render path below is live gameplay, not parity-only wiring.
        string? disc = LevelTerrainTests.FindDisc();
        Assert.NotNull(disc);
        string mis = Path.Combine(disc!, "CW", "M2C.MIS");
        Assert.True(File.Exists(mis), mis);

        var scene = new LevelScene(mis);
        scene.EnableObjectives();
        var props = scene.ObjectRegistry.PlacedProps;
        Assert.Equal(13, props.Count);
        var prop = props[0];
        // gHandlePlacedPropMsg.c:80-86: model from the first Cobj (all M2C props use Cobj 42),
        // the record's yaw/pitch basis and the lifted ground height; the transform words the
        // ground query and the renderer consume.
        Assert.Equal(42, prop.ModelId);
        Assert.Equal(prop.Record.X, prop.X);
        var matrix = new int[12];
        prop.FillMatrix(matrix);
        Assert.Equal(new[] { prop.X, prop.Y, prop.Z }, matrix[9..12]);
        Assert.DoesNotContain(prop, scene.ObjectRegistry.SceneRenderProps);

        // Walker on the prop: the point of the prop's disc nearest the view anchor falls in a covered
        // cell and carries its own sub-cell bit, so the entity gather lists it and the message-3 arm
        // draws it - removing it (message 5, gHandlePlacedPropMsg.c:91-94) drops the count by one.
        int ground = LevelGround.Height(scene.Map, prop.X, 0x100000, prop.Z, out _);
        scene.AttachWalker(new MechBody { X = prop.X, Y = ground, Z = prop.Z, Form = 0 });
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        int visibleWithProp = scene.VisiblePlacedProps;
        Assert.True(visibleWithProp > 0, "no placed prop entered the entity gather at the prop's cell");
        Assert.True(Assert.Single(scene.PlacedPropPasses, p => p.Id == prop.Id).Drawn);
        var withProp = (byte[])scene.Rgb.Clone();
        prop.ObjectFlags |= 0x20;
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.Equal(visibleWithProp - 1, scene.VisiblePlacedProps);
        Assert.False(withProp.AsSpan().SequenceEqual(scene.Rgb), "the retail prop did not change any pixels");
        prop.ObjectFlags &= ~0x20u;
        Assert.Equal(0, prop.OnMessage(5, 0, 0));
        Assert.Equal(12, scene.ObjectRegistry.PlacedProps.Count);
        Assert.DoesNotContain(prop, scene.ObjectRegistry.PlacedProps);
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.Equal(visibleWithProp - 1, scene.VisiblePlacedProps);

        // Four cells along +row the same prop is outside the gather's 5x5 block, so the gather reports
        // it out of window and the count does not move when it is removed - the cull is positional,
        // not an empty cell word. Re-placing goes through the same loader entry (the shipped record).
        Assert.Equal(1, scene.ObjectRegistry.PlaceMissionObjects(new[] { prop.Record }));
        Assert.Equal(13, scene.ObjectRegistry.PlacedProps.Count);
        var current = Assert.Single(scene.ObjectRegistry.PlacedProps, item => item.Id == prop.Id);
        int farX = (prop.Row + 4) << 17, farZ = prop.Column << 17;
        scene.AttachWalker(new MechBody { X = farX, Y = ground, Z = farZ, Form = 0 });
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        int visibleFar = scene.VisiblePlacedProps;
        var farPass = Assert.Single(scene.PlacedPropPasses, p => p.Id == current.Id);
        Assert.False(farPass.InWindow); // :152-158: the clamped point left the 5x5 block
        Assert.False(farPass.Drawn);
        current.OnMessage(5, 0, 0);
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.Equal(visibleFar, scene.VisiblePlacedProps);
    }

    [Fact]
    public void Type25Mover_RegistersItsGroundObjectOnlyWithOptionBit4AndTakesALiveSlot()
    {
        // Changed expectation (todo 132): this test used to pin that type-25 records are NOT
        // registered (todo 123), because no gStepMoverObject/draw path existed. The mover is now
        // ported (MoverObject), and the C registers it: the loader dispatches type 25 to
        // gHandleMoverEntityMsg (func_8002F7C8, gGetEntityHandlerForType.c:12), whose message 2 is
        // gInitMoverObject (gHandleMoverEntityMsg.c:42-43); that registers ground object 0 when the
        // descriptor's +0x25 options byte has bit 4 (gInitMoverObject.c:135-138 copies st+0x25 to
        // obj+0xA2, :195 `if (obj->flags & 4) gRegisterGroundObject(obj,0)`). The mover draws
        // through the base handler's message 3 (gHandleMoverEntityMsg.c:51-52), which the port
        // models with the scene-prop pass, so the box is no longer invisible.
        var gated = new byte[0x30];
        gated[0x25] = 0x04;
        var record = Record(25, 0x100000, 0x200000, 0, gated);
        var plain = Record(25, 0x140000, 0x200000, 0, new byte[0x30]) with { Id = 16 };
        var registry = RegistryWithModel(SingleBoxModel());

        Assert.Equal(2, registry.PlaceMissionObjects(new[] { record, plain }));
        Assert.Equal(2, registry.Movers.Count);
        Assert.Equal(registry.Movers, registry.LiveObjects.Entries.OfType<MoverObject>());
        Assert.All(registry.Movers, mover => Assert.Contains(mover, registry.SceneRenderProps));
        Assert.Empty(registry.PlacedProps);

        // The entry reads the live 0x20000000 bit, which only the active-set cull writes.
        Assert.Null(Probe(registry, record.X, record.Z));
        registry.CullActiveElevators(record.X, record.Z);
        var hit = Probe(registry, record.X, record.Z);
        Assert.NotNull(hit);
        Assert.Equal(0, hit!.Value.Id);
        Assert.Same(registry.Movers[0], hit.Value.Surface);

        // Without option bit 4 the mover holds its live slot but no ground entry.
        registry.CullActiveElevators(plain.X, plain.Z);
        Assert.Null(Probe(registry, plain.X, plain.Z));

        // Message 5 (gHandleMoverEntityMsg.c:47-50) removes the ground entry and the live slot.
        Assert.Equal(0, registry.Movers[0].OnMessage(5, 0, 0));
        registry.CullActiveElevators(record.X, record.Z);
        Assert.Null(Probe(registry, record.X, record.Z));
        Assert.Single(registry.Movers);
        Assert.Single(registry.LiveObjects.Entries);
    }

    [Fact]
    public void CullPass_SetsAndClearsTheActiveBitOnAPlacedProp_LiveFlagsSeam()
    {
        // The cull coupling: the entry reads the owning object's flags live (func_8006320C:56
        // dereferences the stored object), and only the active-set cull writes 0x20000000
        // (gCullActiveEntitiesSplit.c:141). No test-side write to Flags happens between the
        // miss and the hit.
        var source = new byte[0x2C];
        var record = Record(PlacedProp.EntityType, 0x100000, 0x200000, 0, source);
        var registry = RegistryWithModel(SingleBoxModel());
        Assert.Equal(1, registry.PlaceMissionObjects(new[] { record }));

        Assert.Null(Probe(registry, record.X, record.Z));

        registry.CullActiveElevators(record.X, record.Z);

        var hit = Probe(registry, record.X, record.Z);
        Assert.NotNull(hit);
        Assert.Equal((byte)0, hit!.Value.Id);

        // Out of range the same pass clears the bit again and the entry goes back to a miss.
        registry.CullActiveElevators(record.X + EntityWorld.ActiveRange * 4, record.Z);
        Assert.Null(Probe(registry, record.X, record.Z));

        // Same far P1, but now P2 is within the placed object's active range.
        registry.CullActiveElevators(record.X + EntityWorld.ActiveRange * 4, record.Z, (record.X, record.Z));
        Assert.NotNull(Probe(registry, record.X, record.Z));
    }
}