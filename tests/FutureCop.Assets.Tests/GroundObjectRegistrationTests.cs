using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The four remaining <c>gRegisterGroundObject</c> callers of retail, each fed a SYNTHETIC record
/// through the real loader entry of its path. No shipped mission carries a record that opens any of
/// these gates (docs/todo/123: type 12 appears 0 times, type 25 appears 0 times, none of the 51 type-5
/// records has 0x4000, and no kind 6/8/30/33/36 record has unk40 &amp; 0x10), so retail data does not
/// exercise these paths; the tests exist so the ported wiring stays in place.
/// </summary>
public sealed class GroundObjectRegistrationTests
{
    private static Model SingleBoxModel()
    {
        // One 3DBB record (count 1, so the first box is not skipped): centre (0, 16, 0), half sizes
        // (1, 4, 1) in 16-unit cells -> a 32-unit square top at (16 + 4) << 4 = 320 local units;
        // short 6 is the coarse radius (table +0x14), 0x40 << 4 = 1024 world units.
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
        foreach (short value in new short[] { 0, 16, 0, 1, 4, 1, 0x40, 0 })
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
    public void Type12PlacedProp_RegistersGroundObjectFromTheCactLoader()
    {
        // SYNTHETIC: retail data does not exercise this path (no type-12 record in the five missions).
        // gHandlePlacedPropMsg.c:86 registers the prop on message 2, unconditional on that arm,
        // keyed by src->x2A (tACT +0x2A).
        var source = new byte[0x2C];
        source[0x2A] = 0x5A;
        var record = Record(MapObjectRegistry.PlacedProp.EntityType, 0x100000, 0x200000, 0x38298, source);
        var registry = RegistryWithModel(SingleBoxModel(), groundHeight: 0);

        Assert.Equal(1, registry.PlaceMissionObjects(new[] { record }));
        Assert.IsType<MapObjectRegistry.PlacedProp>(Assert.Single(registry.LiveObjects.Entries));

        // func_8006320C:56 gates on 0x20000000, which only the active-set cull writes.
        registry.CullActiveElevators(record.X, record.Z);
        var hit = Probe(registry, record.X, record.Z);
        Assert.NotNull(hit);
        Assert.Equal((byte)0x5A, hit!.Value.Id);
        Assert.Equal(256, hit!.Value.Height); // (320 + 0x80) & -0x100, func_8006320C.c:81
    }

    [Fact]
    public void Type25Mover_RegistersOnlyWhenFlagsByteHasBit2()
    {
        // SYNTHETIC: retail data does not exercise this path (no type-25 record in the five missions).
        // gInitMoverObject.c:195: obj->flags (= st->flags, tACT +0x25) & 4 gates the registration.
        var registered = new byte[0x30];
        registered[0x25] = 0x04;
        var silent = new byte[0x30];
        silent[0x25] = 0x08;
        var registry = RegistryWithModel(SingleBoxModel());

        Assert.Equal(2, registry.PlaceMissionObjects(new[]
        {
            Record(MapObjectRegistry.MoverObject.EntityType, 0x100000, 0x200000, 0, registered),
            Record(MapObjectRegistry.MoverObject.EntityType, 0x300000, 0x400000, 0, silent),
        }));
        // Each cull pass is a frame snapshot: the registered mover is a hit from its own frame
        // and the silent one stays a miss from a frame centred on it.
        registry.CullActiveElevators(0x100000, 0x200000);
        var hit = Probe(registry, 0x100000, 0x200000);
        Assert.NotNull(hit);
        Assert.Equal((byte)0, hit!.Value.Id);
        registry.CullActiveElevators(0x300000, 0x400000);
        Assert.Null(Probe(registry, 0x300000, 0x400000));
    }

    [Fact]
    public void Type5RailMover_RegistersGroundObjectWhenFlagsHave0x4000()
    {
        // SYNTHETIC: retail data does not exercise this path (none of the 51 type-5 records carries
        // 0x4000). gInitRailMoverEntity.c:124-126: self->flags & 0x4000 gates the registration.
        Model model = SingleBoxModel();
        var registry = new MapObjectRegistry();
        registry.LiveObjects.Allocate();
        registry.ResolveModel = _ => model;
        PathNode[] nodes = { new() { X = 0x1000, Z = 0x2000 } };
        var spawner = new CsacUnitSpawner(registry) { ResolveModel = _ => model };
        spawner.PathNetworks[7] = new PathNetwork(7, nodes);

        var source = new byte[0x47];
        var registered = Record(5, 0x100000, 0x200000, 0x82148 | 0x4000, source, EntityContainer.Csac);
        registered = registered with { Resources = new[] { new ResourceReference("Cnet", 7), new ResourceReference("Cobj", 34) } };
        var silent = registered with { Flags = 0x82148, X = 0x300000 };
        silent = silent with { Resources = new[] { new ResourceReference("Cnet", 7), new ResourceReference("Cobj", 34) } };
        PathNode[] silentNodes = { new() { X = 0x3000, Z = 0x2000 } };
        spawner.PathNetworks[8] = new PathNetwork(8, silentNodes);
        silent = silent with { Resources = new[] { new ResourceReference("Cnet", 8), new ResourceReference("Cobj", 34) } };

        Assert.Equal(2, spawner.RegisterFromRecords(new[] { registered, silent }));
        foreach (var slot in spawner.Slots)
            Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(slot, 1));
        // Each cull pass is a frame snapshot (see the mover test).
        registry.CullActiveElevators(0x100000, 0x200000);
        var hit = Probe(registry, 0x100000, 0x200000);
        Assert.NotNull(hit);
        Assert.Equal((byte)0, hit!.Value.Id);
        registry.CullActiveElevators(0x300000, 0x200000);
        Assert.Null(Probe(registry, 0x300000, 0x200000));
    }

    [ConftFact]
    public void LinkedProp_Unk40Bit0x10_RegistersGroundObject()
    {
        // SYNTHETIC: retail data does not exercise this path (every kind 6/8/30/33/36 record in
        // CONFT has unk40 = 0x7). gInitObjectFromDef.c:399-401: st->unk40 & 0x10 gates the
        // registration. The shipped type-8 record 18 is re-registered with bit 0x10 set in a
        // copy of its tACT source; everything else (base model, gun model, descriptor) is retail.
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        var shipped = spawner.Slots.Select(s => s.Record).First(r => r.Id == 18);
        Assert.Equal(8, shipped.Type);
        Assert.Equal(0, shipped.U8(0x40) & 0x10);
        byte[] source = (byte[])shipped.Source.Clone();
        source[0x40] |= 0x10;
        var synthetic = shipped with { Id = 0x1F18, Source = source };
        var slot = Assert.IsType<CsacSpawnerSlot>(spawner.Register(synthetic));
        var unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(slot, 1));
        Assert.NotNull(unit.LinkedTurret);

        // The gun object sits at its turret pose (gInitObjectFromDef.c:364,385-386), well above
        // the ground; the scene's cull pass (AdvanceSoloFrame -> CullActiveSolo) is what sets
        // 0x20000000 on the unit. The query runs at the pose height, where the gun's 3DBB box
        // (CONFT model 20, centre 193, half 156) covers the walker.
        int probeY = unit.Y + ((193 - 156) << 4);
        Assert.Null(scene.ObjectRegistry.ProbeGroundObjects(new Vec3(unit.X, probeY, unit.Z)));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 0x1F18));
        var hit = scene.ObjectRegistry.ProbeGroundObjects(new Vec3(unit.X, probeY, unit.Z));
        Assert.NotNull(hit);
        Assert.Equal((byte)0, hit!.Value.Id);
    }

    [Fact]
    public void CullPass_SetsActiveBitOnRegisteredNonElevator_MissThenHitWithoutWritingFlags()
    {
        // The cull coupling: the entry reads the owning object's flags live (func_8006320C:56), and
        // only the active-set cull writes 0x20000000 (gCullActiveEntitiesSplit.c:141). No test-side
        // write to Flags happens between the miss and the hit.
        var source = new byte[0x2C];
        var record = Record(MapObjectRegistry.PlacedProp.EntityType, 0x100000, 0x200000, 0, source);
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
    }
}
