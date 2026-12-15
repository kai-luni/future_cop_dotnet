using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 253: the rail-mover ground registration of <c>gInitRailMoverEntity</c>
/// (<c>gInitRailMoverEntity.c:124-126</c>, <c>asm/us/main.s:46711-46717</c>) and message-5 ground
/// removal (<c>gHandleType5Entity.c:337</c>, <c>asm/us/main.s:47644-47651</c>).
/// <para>
/// The retail test is <c>obj +0x118 &amp; 0x4000</c> (<c>RailMover.Flags</c>, loaded from
/// <c>tACT +0x34</c> by <c>gInitRailSegment.c:234</c>), NOT <c>obj +0x24</c> (<c>Entity.Flags</c>).
/// Across the 14 shipped missions, zero records carry <c>0x4000</c> at <c>+0x24</c>, while ten
/// shipped records carry it at <c>+0x118</c> (<c>CW/UN.MIS</c>: 6 Cact type-5 platforms;
/// <c>CW/OV.MIS</c>: 1 Csac type-28 carrier; <c>CW/M1A1.MIS</c>: 3 Cact type-20 carriers).
/// </para>
/// </summary>
public sealed class RailMoverGroundRegistrationTests
{
    private const uint RailFlag = 0x4000;

    /// <summary>
    /// One 3DBB record (count 1, so the first box is not skipped): centre (0, 16, 0), half sizes
    /// (1, 4, 1) in 16-unit cells -> a 32-unit square top at (16 + 4) &lt;&lt; 4 = 320 local units;
    /// short 7 (obj+0x6E) supplies the ground probe radius.
    /// </summary>
    private static Model SingleBoxModel(short probeRadius = 0x40)
    {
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
        foreach (short value in new short[] { 0, 16, 0, 1, 4, 1, 0, probeRadius })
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

    /// <summary>CLI tACT record of a Csac spawner template; <paramref name="flags"/> is source +0x14
    /// and <paramref name="railFlags"/> the tACT +0x34 rail flag word (<c>+0x118</c> via
    /// <c>gInitRailSegment.c:234</c>). The Cnet reference 1 resolves to the node grid below.</summary>
    private static EntityRecord Record(int type, uint flags, ushort railFlags = 0) =>
        new(0x31, type, 0x100000, 0x10000, 0x200000, flags, 0x100, 2, EntityContainer.Csac, 0, 0,
            RailSource(railFlags), Array.Empty<int>(),
            new[] { new ResourceReference("Cobj", 30), new ResourceReference("Cnet", 1) });

    private static byte[] RailSource(ushort railFlags)
    {
        var source = new byte[0x54];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(0x34), railFlags);
        return source;
    }

    /// <summary>The Cnet 1 network: the record sits on cell (0x1000, 0x2000) and has a second node.</summary>
    private static PathNetwork RailNetwork() => new(1, new[]
    {
        new PathNode { X = 0x1000, Y = 16, Z = 0x2000, Neighbor0 = 1 },
        new PathNode { X = 0x1001, Y = 16, Z = 0x2000 },
    });

    /// <summary>A world point 0x100 below the top face of the model's first box, mapped through the pose.</summary>
    private static Vec3 BoxTopProbe(Model model, GroundObjectPose pose)
    {
        short[] box = model.FrameBounds[0];
        int[] loop = pose.Basis;
        int W(int j) => MechMath.Fmul(box[0] << 4, loop[j]) +
            MechMath.Fmul((box[1] + box[4]) << 4, loop[3 + j]) + MechMath.Fmul(box[2] << 4, loop[6 + j]);
        return new Vec3(pose.X + W(0), pose.Y + W(1), pose.Z + W(2));
    }

    /// <summary>
    /// The synthetic Csac unit of one of the four class-5 dispatch types, spawned through the real
    /// spawner and the real active-set cull, returns the hit <c>func_8006320C</c> reports for the
    /// ground entry its message-2 arm registered - or null when the arm registered nothing.
    /// </summary>
    private static GroundObjectHit? SpawnAndProbe(int type, uint flags, ushort railFlags, out SpawnedCsacUnit unit)
    {
        var model = SingleBoxModel();
        var registry = new MapObjectRegistry();
        registry.InitMissionSpawnState();
        registry.LiveObjects.Allocate();
        registry.ResolveModel = _ => model;
        registry.GroundHeight = _ => 0;
        var world = new EntityWorld();
        var spawner = new CsacUnitSpawner(registry, new RetailRandom(0x1234), world) { ResolveModel = _ => model };
        spawner.PathNetworks[1] = RailNetwork();
        Assert.NotNull(spawner.Register(Record(type, flags, railFlags), CsacSpawnerParameters.Default));
        unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(Assert.Single(spawner.Slots), 0));

        // gCullActiveEntitiesSolo (8004DF28.c:141-143): the only writer of 0x20000000.
        world.CullActive(unit.X, unit.Z);
        Assert.Equal(0x20000000u, unit.Flags & 0x20000000u);
        return registry.ProbeGroundObjects(BoxTopProbe(model, unit.GroundObjectPose()));
    }

    [Theory]
    [InlineData(0x05)] // gHandleType5Entity directly (800382B4.c L80038318)
    [InlineData(0x14)] // gSetupMountedTurretCarrier.c:73
    [InlineData(0x1A)] // gSetupType26Entity.c:68
    [InlineData(0x1C)] // gInitType28Entity.c:53
    public void SyntheticCsacClassFiveSetup_RegistersTheUnitAsGroundObjectOnlyWithFlag4000(int type)
    {
        // Synthetic: no shipped record of these types carries 0x4000 (census test below), so the flag is
        // manufactured here and the case is identified as synthetic in its name.
        var hit = SpawnAndProbe(type, RailFlag, (ushort)RailFlag, out var gated);
        Assert.Equal(RailFlag, gated.RailMover!.Flags & RailFlag);
        Assert.NotNull(hit);
        Assert.Same(gated, hit!.Value.Surface);
        Assert.Equal(0, hit.Value.Id); // gRegisterGroundObject(self, 0)

        // The same record without the rail flag keeps its live slot but registers no ground object:
        // the arm is the +0x34/+0x118 rail flag word, not the dispatch type
        // (gInitRailMoverEntity.c:124-126, asm/us/main.s:46711-46717).
        Assert.Null(SpawnAndProbe(type, 0, 0, out var plain));
        Assert.NotNull(plain);
    }

    /// <summary>
    /// Todo 253 open item 1: the shipped <c>Cact</c> class-5 records (types 5/26/28) have a loader
    /// again. The production archive walk of <see cref="LevelScene"/> dispatches every one of them to
    /// <see cref="CactClassFiveLoader"/>, whose message-2 arm is
    /// <c>gHandleType5Entity</c> -&gt; <c>gInitRailMoverEntity</c> (<c>800382B4.c</c>
    /// <c>L80038318</c>, <c>gInitRailMoverEntity.c:96-127</c>): the rail segment of <c>:104</c>
    /// initializes (all 27 <c>M2C.MIS</c> records hit a node of their <c>Cnet</c> table), the basis of
    /// <c>:105</c> is built, the sub-state of <c>:106</c> is cleared, the type-5 clip bytes of
    /// <c>:107-114</c> come from the descriptor, and the type-28 <c>+0xA0</c> clear of
    /// <c>gInitType28Entity.c:88</c> runs. The ids follow the archive (<c>8004D444.c:57-59</c>).
    /// </summary>
    [RetailFact]
    public void ShippedCactClassFiveRecords_LoadThroughTheArchiveWalkAndReachTheRailMoverSetup()
    {
        string path = RetailMissions.Find("CW/M2C.MIS")!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var records = MissionEntities.Load(new MisFile(path));
        var expected = records
            .Where(r => r.Container == EntityContainer.Cact && CactClassFiveEntity.EntityTypes.Contains(r.Type))
            .ToList();
        var loaded = scene.Entities!.Units.OfType<CactClassFiveEntity>().ToList();

        // The walk is the producer: one live entity per shipped record, none dropped, none invented.
        Assert.Equal(27, expected.Count);
        Assert.Equal(expected.Count, loaded.Count);
        Assert.Equal(expected.Select(r => r.Id), loaded.OrderBy(e => e.RuntimeId).Select(e => e.RecordId));

        foreach (var record in expected)
        {
            var entity = loaded.Single(e => e.RecordId == record.Id);
            Assert.Equal(record.Type, entity.DispatchType);
            Assert.NotNull(entity.Model);

            // :104 gInitRailSegment: the record's Cnet node becomes the obj +0x50 start.
            Assert.NotNull(entity.RailMover);
            Assert.True(entity.RailMover!.IsInitialized, $"record {record.Id} has no rail node");
            Assert.Equal(entity.RailMover.X, entity.X);
            Assert.Equal(entity.RailMover.Y, entity.Y);
            Assert.Equal(entity.RailMover.Z, entity.Z);

            // :105 gOrientEntityBasis: the up row of the fresh basis, and :106 the cleared sub-state.
            Assert.Equal(0x10000, entity.Basis[4]);
            Assert.Equal(0, entity.SubState15A);

            if (record.Type == CactClassFiveEntity.Type5EntityType)
            {
                // :102 gInitAttackSchedulerSlot on the +0x24 descriptor.
                Assert.NotNull(entity.ArmyHandler);
                // :107-114 run only while the model instance carries a clip table; the +0x158/+0x159
                // pair then comes from tACT +0x4A/+0x49 and the track starts at tACT +0x48.
                if (entity.Animation is not null)
                {
                    Assert.Equal(record.U8(0x4A), entity.Clip158);
                    Assert.Equal(record.U8(0x49) | 1, entity.Clip159);
                }
            }

            if (record.Type == CactClassFiveEntity.Type28EntityType)
                Assert.Null(entity.ArmyHandler);                 // gInitType28Entity.c:88
        }
    }

    /// <summary>
    /// Todo 253: a class-5 entity is live, not a static prop - the frame tick runs the class-5 body
    /// (<c>800382B4.c:255-296</c> animation and <c>:295</c> gUpdateFallMotion, delivered on the port's
    /// frame tick like <c>SpawnedCsacUnit.StepRetailMover</c>). Record 422 of <c>M2C.MIS</c> moves off
    /// its start node and keeps the frame of its track.
    /// </summary>
    [RetailFact]
    public void ShippedCactClassFiveRecord_StepsAlongItsRailOnTheFrameTick()
    {
        string path = RetailMissions.Find("CW/M2C.MIS")!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var entity = scene.Entities!.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == 422);
        int startX = entity.X, startZ = entity.Z;
        Assert.True(entity.RailMover!.IsInitialized);

        for (int i = 0; i < 8; i++) Assert.Equal(0, entity.HandleMessage(6, scene.Entities, 8));

        Assert.Equal(8, entity.Message6Count);
        Assert.NotEqual((startX, startZ), (entity.X, entity.Z));
        Assert.Equal(entity.RailMover.X, entity.X);
        Assert.Equal(entity.RailMover.Z, entity.Z);
        Assert.NotEqual(0, entity.RailMover.CurrentSpeed);
    }

    /// <summary>
    /// Shipped <c>CW/UN.MIS</c> carries six Cact type-5 records (200, 201, 203, 204, 270, 271) with
    /// <c>tACT +0x34 = 0x5401</c> (<c>+0x118 &amp; 0x4000</c>, <c>asm/us/main.s:46711-46717</c>).
    /// Loading <c>UN.MIS</c> through <see cref="LevelScene"/> registers all six as ground objects,
    /// <see cref="MapObjectRegistry.ProbeGroundObjects"/> hits each one when active, message 13 does not
    /// remove them, and message 5 (<c>jtbl_800113DC[4]</c>, <c>asm/us/main.s:47644-47651</c>) removes
    /// each ground entry.
    /// </summary>
    [RetailFact]
    public void ShippedUNCactClassFiveRecords_RegisterAndRemoveGroundObjectsFromRailFlags118()
    {
        string path = RetailMissions.Find("CW/UN.MIS")!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();

        int[] expectedIds = { 200, 201, 203, 204, 270, 271 };
        var entities = scene.Entities!.Units.OfType<CactClassFiveEntity>()
            .Where(e => expectedIds.Contains(e.RecordId))
            .OrderBy(e => e.RecordId)
            .ToList();
        Assert.Equal(expectedIds, entities.Select(e => e.RecordId));

        foreach (var entity in entities)
        {
            Assert.Equal(0u, entity.Flags & RailFlag);
            Assert.Equal(RailFlag, entity.RailMover!.Flags & RailFlag);
            scene.Entities.CullActive(entity.X, entity.Z);
            var probe = BoxTopProbe(entity.Model!, entity.GroundObjectPose());
            var hit = scene.ObjectRegistry.ProbeGroundObjects(probe);
            Assert.NotNull(hit);
            Assert.Same(entity, hit!.Value.Surface);
            Assert.Equal(0, hit.Value.Id);

            // Message 13 is gUpdateChaseApproachSpeed (asm/us/main.s:1592), not removal.
            Assert.Equal(0, entity.HandleMessage(13, scene.Entities, null));
            Assert.NotNull(scene.ObjectRegistry.ProbeGroundObjects(probe));

            // Message 5 runs gRemoveGroundKeyEntry on +0x118 & 0x4000 (asm/us/main.s:1584,47644).
            Assert.Equal(0, entity.HandleMessage(5, scene.Entities, null));
            Assert.Null(scene.ObjectRegistry.ProbeGroundObjects(probe));
        }
    }

    /// <summary>
    /// Todo 253, synthetic: the <c>+0x118 &amp; 0x4000</c> arm of the Cact loader
    /// (<c>gInitRailMoverEntity.c:124-126</c>, <c>asm/us/main.s:46711</c>) registers the entity as
    /// ground object 0 and message 5 removes it (<c>asm/us/main.s:47644</c>, <c>gRemoveGroundKeyEntry</c>).
    /// Setting <c>0x4000</c> only at <c>+0x24</c> does not register.
    /// </summary>
    [RetailFact]
    public void SyntheticCactClassFiveRecordWithFlag4000_RegistersAndRemovesTheGroundObject()
    {
        string path = RetailMissions.Find("CW/M2C.MIS")!;
        var file = new MisFile(path);
        var shipped = MissionEntities.Load(file)
            .Single(r => r.Id == 219 && r.Type == CactClassFiveEntity.Type5EntityType &&
                r.Container == EntityContainer.Cact);
        byte[] source118 = (byte[])shipped.Source.Clone();
        ushort u34 = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(source118.AsSpan(0x34));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(source118.AsSpan(0x34), (ushort)(u34 | RailFlag));
        var record = shipped with { Source = source118 };

        byte[] source24 = (byte[])shipped.Source.Clone();
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(source24.AsSpan(0x14), RailFlag);
        var plus24Only = shipped with { Flags = RailFlag, Source = source24 };

        var map = new LevelScene(path);
        var networks = PathNetwork.LoadFromMission(file.Bytes, (x, z, rank) => LevelGround.PlacementHeight(map.Map, x, z, rank) ?? 0);
        var registry = new MapObjectRegistry();
        registry.InitMissionSpawnState();
        registry.LiveObjects.Allocate();
        registry.ResolveModel = map.ModelById;
        var world = new EntityWorld();
        var unregistered = CactClassFiveLoader.SpawnRecord(plus24Only, world, registry, map.ModelById,
            r => CactClassFiveLoader.ResolvePathNetwork(r, networks), map.ArmyAttackWorld?.Table,
            map.ArmyAttackWorld, id => map.ModelById(id)?.AnimationClips, new RetailRandom(0x1234).Next,
            probeGround: p => MechGround.Probe(map.Map, p),
            querySurfaceHeight: (x, z, rank) => LevelGround.PlacementHeight(map.Map, x, z, rank) ?? 0)!;
        world.CullActive(unregistered.X, unregistered.Z);
        Assert.Null(registry.ProbeGroundObjects(BoxTopProbe(unregistered.Model!, unregistered.GroundObjectPose())));

        var entity = CactClassFiveLoader.SpawnRecord(record, world, registry, map.ModelById,
            r => CactClassFiveLoader.ResolvePathNetwork(r, networks), map.ArmyAttackWorld?.Table,
            map.ArmyAttackWorld, id => map.ModelById(id)?.AnimationClips, new RetailRandom(0x1234).Next,
            probeGround: p => MechGround.Probe(map.Map, p),
            querySurfaceHeight: (x, z, rank) => LevelGround.PlacementHeight(map.Map, x, z, rank) ?? 0);

        Assert.NotNull(entity);
        Assert.Equal(RailFlag, entity!.RailMover!.Flags & RailFlag);
        world.CullActive(entity.X, entity.Z);                       // 8004DF28.c:141-143
        Assert.Equal(0x20000000u, entity.Flags & 0x20000000u);
        var hit = registry.ProbeGroundObjects(BoxTopProbe(entity.Model!, entity.GroundObjectPose()));
        Assert.NotNull(hit);
        Assert.Same(entity, hit!.Value.Surface);
        Assert.Equal(0, hit.Value.Id);                              // gRegisterGroundObject(self, 0)

        // Message 5 removes the entry when +0x118 carries 0x4000 (asm/us/main.s:1584,47644).
        Assert.Equal(0, entity.HandleMessage(5, world, null));
        Assert.Null(registry.ProbeGroundObjects(BoxTopProbe(entity.Model!, entity.GroundObjectPose())));
    }

    /// <summary>
    /// Census of <c>0x4000</c> across all 14 CW and PA missions at both <c>+0x24</c> (<c>tACT +0x14</c>)
    /// and <c>+0x118</c> (<c>tACT +0x34</c>): zero records carry it at <c>+0x24</c>, while ten records
    /// carry it at <c>+0x118</c> (6 Cact type-5 in <c>UN.MIS</c>, 1 Csac type-28 in <c>OV.MIS</c>,
    /// 3 Cact type-20 in <c>M1A1.MIS</c>).
    /// </summary>
    [RetailFact]
    public void NoShippedClassFiveRecordCarriesFlag4000()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var counted = new Dictionary<(EntityContainer Container, int Type), int>();
        var missions = 0;
        var gatedPlus24 = new List<string>();
        var gatedPlus118 = new List<string>();
        var csacPlus24 = new List<string>();
        var csacPlus118 = new List<string>();
        foreach (string dir in new[] { "CW", "PA" })
        {
            foreach (string path in Directory.GetFiles(Path.Combine(disc, dir), "*.MIS").OrderBy(p => p))
            {
                missions++;
                foreach (var record in MissionEntities.Load(new MisFile(path)))
                {
                    if (record.Type is not (5 or 20 or 26 or 28)) continue;
                    var key = (record.Container, record.Type);
                    counted[key] = counted.GetValueOrDefault(key) + 1;
                    if ((record.Flags & RailFlag) != 0)
                    {
                        gatedPlus24.Add($"{Path.GetFileName(path)} {record.Container} type {record.Type} id {record.Id}");
                        if (record.Container == EntityContainer.Csac)
                            csacPlus24.Add($"{Path.GetFileName(path)} Csac type {record.Type} id {record.Id}");
                    }
                    if ((record.U16(0x34) & RailFlag) != 0)
                    {
                        gatedPlus118.Add($"{Path.GetFileName(path)} {record.Container} type {record.Type} id {record.Id}");
                        if (record.Container == EntityContainer.Csac)
                            csacPlus118.Add($"{Path.GetFileName(path)} Csac type {record.Type} id {record.Id}");
                    }
                }
            }
        }

        Assert.Empty(gatedPlus24);
        Assert.Empty(csacPlus24);
        Assert.Equal(new[] { "OV.MIS Csac type 28 id 455" }, csacPlus118);
        Assert.Equal(10, gatedPlus118.Count);
        Assert.Equal(6, gatedPlus118.Count(s => s.StartsWith("UN.MIS Cact type 5 ")));
        Assert.Single(gatedPlus118, s => s == "OV.MIS Csac type 28 id 455");
        Assert.Equal(3, gatedPlus118.Count(s => s.StartsWith("M1A1.MIS Cact type 20 ")));
        Assert.True(missions >= 14, $"only {missions} missions were read");
        // Both containers and all four dispatch types are present in the shipped data.
        Assert.All(new[] { 5, 20, 26, 28 }, type => Assert.True(
            counted.GetValueOrDefault((EntityContainer.Cact, type)) +
            counted.GetValueOrDefault((EntityContainer.Csac, type)) > 0,
            $"no shipped record of type {type}"));
        Assert.True(counted.GetValueOrDefault((EntityContainer.Csac, 26)) > 0);
        Assert.True(counted.GetValueOrDefault((EntityContainer.Csac, 20)) > 0);
    }
}
