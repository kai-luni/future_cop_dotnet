using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 253 attempt 2: the kind-0x15 child bindings of the mounted carriers and the type-28
/// multi-child ordering, asserted on shipped records through the production <see cref="LevelScene"/>
/// load. C: the child spawner <c>gSpawnMountedPartChild</c> (<c>80039418.c</c>), the child constructor
/// <c>gInitActorFromSpawn</c> (<c>80038754.c</c>, the +0xA0 slot copy unless the per-slot flag byte
/// carries bit 0x4, the +0xE8 flag halfword, the +0x20 column byte), the child dispatcher
/// <c>gHandleMountedPartMsg</c> (<c>func_80039298</c>), the per-frame update <c>gUpdateMountedTurret</c>
/// (<c>func_80038A00</c>) and the type-28 loop <c>gInitType28Entity.c:60-75</c>.
/// </summary>
public sealed class MountedCarrierChildBindingTests
{
    [RetailFact]
    public void M2C_Flag8FireUsesCarrierModelForMuzzle()
    {
        var (scene, _, parent, child) = LoadType20Child(M2C, 87);
        Assert.Equal(0x0A, child.Part.TurretFlags);
        var slot = Assert.IsType<ArmyTypeHandler>(child.Attack).Slot;
        var world = Assert.IsType<EnemyWorld>(scene.ArmyAttackWorld);
        var original = world.TransformPartVertex!;
        var observations = new List<(int Id, ushort Tag, byte Team, byte Part, (int X, int Y, int Z) Muzzle)>();
        world.TransformPartVertex = (s, actor) =>
        {
            var point = original(s, actor);
            if (ReferenceEquals(s, slot)) observations.Add((actor.Id, actor.Team14, actor.Type18, s.Part23, point));
            return point;
        };
        scene.EnableMechMovement();
        var walker = new FutureCop.Game.Mech.MechBody { X = parent.X, Y = parent.Y, Z = parent.Z, Form = 0 };
        scene.AttachWalker(walker);
        for (int i = 0; i < 300 && observations.Count == 0; i++)
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 0, 0, FutureCop.Game.Mech.AnalogPad.Digital);
        var observation = Assert.Single(observations);
        Assert.Equal(parent.RuntimeId, observation.Id);
        Assert.Equal((ushort)parent.RecordId, observation.Tag); // gInitEntityBase.c:118-119: tag +0x14
        Assert.Equal((byte)parent.Team, observation.Team);    // team is byte +0x18, not tag +0x14
        var expected = PlayerAssembly.Point(parent.Model!,
            Math.Max(0, (int)(parent.Animation?.Frame ?? 0)), observation.Part,
            new Gte.Mat(parent.Basis, parent.X, parent.Y, parent.Z));
        Assert.Equal(expected, observation.Muzzle);
    }

    [RetailFact]
    public void M2C_Flag8FireUsesCarrierTeamAfterEntityCommand()
    {
        var (scene, _, parent, child) = LoadType20Child(M2C, 87);
        Assert.Equal(0x0A, child.Part.TurretFlags);
        var slot = Assert.IsType<ArmyTypeHandler>(child.Attack).Slot;
        var world = Assert.IsType<EnemyWorld>(scene.ArmyAttackWorld);
        var original = world.TransformPartVertex!;
        var observedTeams = new List<byte>();
        world.TransformPartVertex = (s, actor) =>
        {
            if (ReferenceEquals(s, slot)) observedTeams.Add(actor.Type18);
            return original(s, actor);
        };
        scene.EnableMechMovement();
        scene.AttachWalker(new FutureCop.Game.Mech.MechBody
            { X = parent.X, Y = parent.Y, Z = parent.Z, Form = 0 });
        Assert.True(scene.PurchasePads!.SendEntityCommand(parent, 0x43, 0x5A));
        for (int i = 0; i < 300 && observedTeams.Count == 0; i++)
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 0, 0, FutureCop.Game.Mech.AnalogPad.Digital);
        Assert.Equal(0x5A, parent.Team18); // gRunEntityCommands: +0x18, before message 6
        Assert.Equal(0x5A, Assert.Single(observedTeams));
    }

    [RetailFact]
    public void M2C_Flag8ChildConsumesCarrierAttackCommand()
    {
        var (scene, record, parent, child) = LoadType20Child(M2C, 87);
        Assert.Equal(0x0A, record.U8(0x4C));
        var attack = Assert.IsType<ArmyTypeHandler>(child.Attack);
        Assert.NotNull(attack.Slot.Definition);
        scene.EnableMechMovement();
        var walker = new FutureCop.Game.Mech.MechBody { X = parent.X, Y = parent.Y, Z = parent.Z, Form = 0 };
        scene.AttachWalker(walker);
        var pads = scene.PurchasePads!;
        Assert.True(pads.SendEntityCommand(parent, 0x1E, 0));
        Assert.Equal(1, pads.QueuedCommandCount(parent));
        int beforeTick = parent.Message6Count;
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 0, 0, FutureCop.Game.Mech.AnalogPad.Digital);
        Assert.Equal(beforeTick + 1, parent.Message6Count);
        Assert.Contains(parent, scene.Entities!.Active);
        Assert.Equal(0, pads.QueuedCommandCount(parent));
        Assert.Equal(0x100, attack.Slot.Flags & 0x100);
    }

    [RetailFact]
    public void M1A1_OrdinaryChildConsumesCarrierAttackCommand()
    {
        var (scene, _, parent, child) = LoadType20Child(M1A1, 144);
        Assert.Equal(0, child.Part.TurretFlags & 0x0C);
        var attack = Assert.IsType<ArmyTypeHandler>(child.Attack);
        Assert.NotNull(attack.Slot.Definition);
        scene.EnableMechMovement();
        var walker = new FutureCop.Game.Mech.MechBody { X = parent.X, Y = parent.Y, Z = parent.Z, Form = 0 };
        scene.AttachWalker(walker);
        var pads = scene.PurchasePads!;
        Assert.True(pads.SendEntityCommand(parent, 0x1E, 0));
        Assert.Equal(1, pads.QueuedCommandCount(parent));
        int beforeTick = parent.Message6Count;
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 0, 0, FutureCop.Game.Mech.AnalogPad.Digital);
        Assert.Equal(beforeTick + 1, parent.Message6Count);
        Assert.Contains(parent, scene.Entities!.Active);
        Assert.Equal(0, pads.QueuedCommandCount(parent));
        Assert.Equal(0x100, attack.Slot.Flags & 0x100);
    }

    private const string M1A1 = "CW/M1A1.MIS";
    private const string M2C = "CW/M2C.MIS";
    private const string LAX1 = "CW/LAX1.MIS";
    private const string LAX2 = "CW/LAX2.MIS";
    private const string M3B = "CW/M3B.MIS";
    private const string M4A1 = "CW/M4A1.MIS";
    private const string UN = "CW/UN.MIS";

    /// <summary>Spawns one Csac record through the production <see cref="LevelScene"/> spawner
    /// (burst command 0x47 + one solo frame), the path gTrySpawnRegisteredUnit takes in retail.</summary>
    private static (LevelScene Scene, SpawnedCsacUnit Unit) SpawnCsacUnit(string mission, int recordId)
    {
        string path = mission == "PA/CONFT.MIS"
            ? LevelSceneRetirementTests.FindMission()!
            : RetailMissions.Find(mission)!;
        var scene = new LevelScene(path) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(recordId, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, FutureCop.Game.Mech.AnalogPad.Digital);
        var unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == recordId));
        return (scene, unit);
    }

    private static (LevelScene Scene, EntityRecord Record, CactClassFiveEntity Parent, MountedCarrierChildEntity Child)
        LoadType20Child(string mission, int recordId)
    {
        string path = RetailMissions.Find(mission)!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var record = MissionEntities.Load(new MisFile(path))
            .Single(r => r.Container == EntityContainer.Cact && r.Type == MountedTurretCarrier.EntityType && r.Id == recordId);
        var parent = scene.Entities!.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == recordId);
        var child = Assert.IsType<MountedCarrierChildEntity>(parent.Children[0]);
        return (scene, record, parent, child);
    }

    /// <summary>
    /// The type-20 child's inherited +0xA0 slot (gInitActorFromSpawn.c: the copy of the carrier's
    /// class-5 slot unless the flag byte +0x4C carries bit 0x4) and the targeting/animation fields
    /// gUpdateMountedTurret.c:192-240,:336-364 read. The M1A1 carriers 144/145/147 carry flag byte
    /// 0x20 (bit 0x4 clear), so their children inherit the slot initialized from the tACT +0x24
    /// descriptor; the sibling records 196/271/43 carry 0x06 (bit 0x4 set) and their children get
    /// no slot. The targeting byte +0xA6 aliases slot +0x06 (TargetClass06) and +0xB8/+0xBC alias
    /// slot +0x18/+0x1C, so the part views mirror the slot.
    /// </summary>
    [RetailFact]
    public void M1A1_CarrierChildrenInheritTheCarrierAttackSlotAndTargetingFields()
    {
        foreach (int id in new[] { 144, 145, 147 })
        {
            var (scene, record, parent, child) = LoadType20Child(M1A1, id);
            Assert.Equal(0x20, record.U8(0x4C));                       // flag byte: bit 0x4 clear
            Assert.Equal(0x20, child.Part.TurretFlags);                // +0xE8 halfword
            Assert.Equal(0, child.Part.Part);                           // ((word & 6) == 2) << 1
            Assert.Equal(record.U8(0x4D), child.SlotIndex);            // +0x20 column byte
            Assert.Equal(0, child.SlotIndex);
            Assert.Same(scene.ModelById(record.Resources[3].Id), child.Part.Model); // LSRa entry 3

            // The inherited slot: initialized from the tACT +0x24 descriptor the carrier's class-5
            // arm installed (gInitRailMoverEntity.c:102 -> gInitAttackSchedulerSlot.c:77-107).
            var attack = Assert.IsType<ArmyTypeHandler>(child.Attack);
            Assert.Equal(ArmyTypeHandlerKind.MountedPartChild, attack.Kind);
            Assert.True(attack.HasAttack);
            Assert.Equal(record.U16(0x26), attack.Slot.Flags);         // +0x04 <- descriptor +0x02
            Assert.Equal(record.U8(0x29), attack.Slot.TargetClass06);  // +0x06 <- descriptor +0x05
            Assert.Equal(record.U8(0x28), attack.Slot.Mode07);         // +0x07 <- descriptor +0x04
            Assert.Equal(record.U16(0x2A), attack.Slot.Value08);      // +0x08 <- descriptor +0x06
            Assert.Equal(unchecked((short)record.U16(0x30)), attack.Slot.Range0A); // +0x0A <- +0x0C
            Assert.Equal(((short)record.U16(0x32) << 12) / 218, attack.Slot.RetryReload14);
            // Concrete pins so the derived assertions cannot pass vacuously.
            Assert.Equal(0x0126, attack.Slot.Flags);
            Assert.Equal(6144, attack.Slot.Range0A);
            Assert.Equal(0, attack.Slot.TargetClass06);

            // Targeting: +0xA6 = slot +0x06 = 0 on these records, so gUpdateMountedTurret.c:192
            // takes the no-target branch and the part views stay at their defaults.
            Assert.False(child.Part.Targeting);
            Assert.Null(child.Part.Target);
            Assert.Equal(0, child.Part.TargetId);

            // Animation: the child model (LSRa entry 3, Cobj 32) carries no clip table, so the
            // gInitActorFromSpawn model+0x10 gate leaves the track unbound on shipped data.
            Assert.Null(child.Part.Track.Clips);

            // The carrier itself never fires: gSetupMountedTurretCarrier.c:77 cleared its +0xA0.
            Assert.Null(parent.ArmyHandler);
            Assert.Equal(parent.RuntimeId + 1, child.RuntimeId);
            Assert.Equal(0x10u, child.Flags & 0x10u);
        }

        // The bit-0x4 gate closed on the sibling records: no slot copy, no attack handler.
        foreach (int id in new[] { 196, 271, 43 })
        {
            var (_, record, _, child) = LoadType20Child(M1A1, id);
            Assert.Equal(0x06, record.U8(0x4C));                       // bit 0x4 set
            Assert.Null(child.Attack);
            Assert.False(child.Part.Targeting);
        }
    }

    /// <summary>
    /// gInitType28Entity.c:60-75 on shipped CW/M2C record 27: three present slots (LSRa entries
    /// 3/4/5 = Cobj 32/33/34, entry 6 null) spawn three kind-0x15 children in slot order, taking
    /// runtime ids parent+1..+3 while the list holds them directly before the parent
    /// (gSpawnQueuedEntity.c:57-59). Slot 0 inherits the class-5 descriptor at +0x24; slots 1/2
    /// re-install the carrier slot from the per-slot configs at +0x44+0x10i first (:64-66), so
    /// child 2's slot flags word (0x0106) differs from child 0/1 (0x0006).
    /// </summary>
    [RetailFact]
    public void M2C_Type28Record27SpawnsThreeChildrenInSlotOrderWithPerSlotAttackConfigs()
    {
        string path = RetailMissions.Find(M2C)!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var record = MissionEntities.Load(new MisFile(path))
            .Single(r => r.Container == EntityContainer.Cact && r.Type == CactClassFiveEntity.Type28EntityType && r.Id == 27);
        var parent = scene.Entities!.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == 27);
        var units = scene.Entities.Units.ToList();
        int parentIndex = units.IndexOf(parent);

        Assert.Equal(4, parent.ChildSlotCount);
        Assert.Null(parent.ArmyHandler);
        Assert.Null(parent.Children[3]);                               // LSRa entry 6 is NULL:0
        for (int slot = 0; slot < 3; slot++)
        {
            var child = Assert.IsType<MountedCarrierChildEntity>(parent.Children[slot]);
            Assert.Equal(0x15, child.DispatchType);
            Assert.Equal(parent.RuntimeId + 1 + slot, child.RuntimeId); // slot order ids
            Assert.Same(child, units[parentIndex - 3 + slot]);          // children before parent
            Assert.Equal(0x10u, child.Flags & 0x10u);
            Assert.Equal(slot, child.Part.Part);                        // part index = slot i
            Assert.Equal(record.U8(0x4C + slot), child.Part.TurretFlags);
            Assert.Equal(record.U8(0x50 + slot), child.SlotIndex);
            Assert.Same(scene.ModelById(record.Resources[3 + slot].Id), child.Part.Model);

            // The slot source: +0x24 for slot 0, the per-slot config at +0x44+0x10i for i>0.
            int descriptor = slot == 0 ? 0x24 : 0x44 + 0x10 * slot;
            var attack = Assert.IsType<ArmyTypeHandler>(child.Attack);
            Assert.Equal(record.U16(descriptor + 2), attack.Slot.Flags);
            Assert.Equal(record.U8(descriptor + 5), attack.Slot.TargetClass06);
            Assert.Equal(unchecked((short)record.U16(descriptor + 0xC)), attack.Slot.Range0A);
            // +0xA6 = slot +0x06: all three records' descriptors carry a nonzero class byte here.
            Assert.Equal(attack.Slot.TargetClass06 != 0, child.Part.Targeting);
        }
        // Non-vacuous: child 2's re-installed config differs from the class-5 descriptor.
        var child0 = (MountedCarrierChildEntity)parent.Children[0]!;
        var child2 = (MountedCarrierChildEntity)parent.Children[2]!;
        Assert.Equal(0x0006, child0.Attack!.Slot.Flags);
        Assert.Equal(0x0106, child2.Attack!.Slot.Flags);
        Assert.NotEqual(child0.Attack.Slot.Flags, child2.Attack.Slot.Flags);

        // Occupancy: every column byte (+0x50+i) is zero on this record, so gGetSpawnDescColumn
        // answers 0 at its first guard and no deferred entry can reference a child.
        Assert.DoesNotContain(scene.ObjectRegistry.DeferredSpawnRequests,
            r => r.Owner?.LiveEntity is MountedCarrierChildEntity);

        // gHandleType28Entity.c:100-112: the parent's msg 5 retires every present child with a
        // nonzero id (gRetireEntity clears the id) and clears its +0x158 slot before the class-5
        // tail; the base handler answers 0 without retiring the carrier itself.
        var children = parent.Children.OfType<MountedCarrierChildEntity>().ToList();
        parent.HandleMessage(5, scene.Entities, null);
        Assert.All(children, c => Assert.Equal(0, c.RuntimeId));
        Assert.All(parent.Children, c => Assert.Null(c));
        Assert.NotEqual(0, parent.RuntimeId);
    }

    /// <summary>
    /// The type-28 parent-side sync gate of gHandleType28Entity.c:127-141 and the child dispatcher
    /// gate of gHandleMountedPartMsg.c:88-107 on shipped records. CW/LAX1 record 102 carries flag
    /// bytes 0x01/0x21/0x21 - bit 0x1 set on every child - so the parent's damage sync skips all
    /// three children and no child forwards msgs 11/14 to the carrier. CW/M2C record 27 carries
    /// 0x00/0x00/0x02 - bit 0x1 clear on every child - so the sync reaches all three and each
    /// child forwards. (No shipped type-28 record mixes the two within one family.)
    /// </summary>
    [RetailFact]
    public void Type28SlotFlagBit0GatesTheParentSideSyncAndChildForwarding()
    {
        // LAX1 102: bit 0x1 set on every child - the sync skips them and the children do not forward.
        string lax1Path = RetailMissions.Find(LAX1)!;
        var lax1 = new LevelScene(lax1Path);
        lax1.EnableObjectives();
        var lax1Record = MissionEntities.Load(new MisFile(lax1Path))
            .Single(r => r.Container == EntityContainer.Cact && r.Type == CactClassFiveEntity.Type28EntityType && r.Id == 102);
        var lax1Parent = lax1.Entities!.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == 102);
        var gated = lax1Parent.Children.OfType<MountedCarrierChildEntity>().ToList();
        Assert.Equal(3, gated.Count);
        Assert.Equal(new[] { 0x01, 0x21, 0x21 },
            new[] { lax1Record.U8(0x4C), lax1Record.U8(0x4D), lax1Record.U8(0x4E) });
        Assert.All(gated, c => Assert.NotEqual(0, c.Part.TurretFlags & 0x01));

        short lax1Initial = lax1Parent.Health;
        Assert.Equal(0u, lax1Parent.Flags & LiveEntity.IgnoreHitsFlag);
        lax1Parent.HandleMessage(14, lax1.Entities, new DirectHit(0, 1, 0, null));
        Assert.Equal(lax1Initial - 1, lax1Parent.Health);
        Assert.All(gated, c => Assert.Equal(lax1Initial, c.Health));   // all skipped by the gate
        short lax1Before = lax1Parent.Health;
        foreach (var child in gated)
            child.HandleMessage(14, lax1.Entities, new DirectHit(0, 1, 0, null));
        Assert.Equal(lax1Before, lax1Parent.Health);                   // no child forwarded

        // M2C 27: bit 0x1 clear on every child - the sync reaches them and each child forwards.
        string m2cPath = RetailMissions.Find(M2C)!;
        var m2c = new LevelScene(m2cPath);
        m2c.EnableObjectives();
        var m2cParent = m2c.Entities!.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == 27);
        var synced = m2cParent.Children.OfType<MountedCarrierChildEntity>().ToList();
        Assert.Equal(3, synced.Count);
        Assert.All(synced, c => Assert.Equal(0, c.Part.TurretFlags & 0x01));

        short m2cInitial = m2cParent.Health;
        Assert.Equal(0u, m2cParent.Flags & LiveEntity.IgnoreHitsFlag);
        m2cParent.HandleMessage(14, m2c.Entities, new DirectHit(0, 1, 0, null));
        Assert.Equal(m2cInitial - 1, m2cParent.Health);
        Assert.All(synced, c => Assert.Equal(m2cParent.Health, c.Health));
        short m2cBefore = m2cParent.Health;
        synced[0].HandleMessage(14, m2c.Entities, new DirectHit(0, 1, 0, null));
        Assert.Equal(m2cBefore - 1, m2cParent.Health);                 // the child forwarded
    }

    /// <summary>
    /// The occupancy verdict on shipped data (gQueueOrApplyMapOccupancy.c:56-71 ->
    /// gGetSpawnDescColumn.c:56-57): no shipped Cact carrier child can produce a deferred entry.
    /// Census over every CW/PA mission: 64 Cact type-20 records, 60 with column byte +0x4D = 0
    /// (first guard: tableIndex == 0); the four with 0x65 (M3B 13/14/325, M4A1 4) fail the second
    /// guard (child flags keep the parent's 0x40000 self-positioned bit) or the third (the
    /// installed D_800A0C70 slot descriptor carries ColumnKind 0). The type-28 children with
    /// nonzero column bytes (LAX2 134/82/255, +0x50+i = 0x32/0x65) fail the third guard the same
    /// way. The production path performs both occupancy calls per child; the entry cannot arise.
    /// </summary>
    [RetailFact]
    public void ShippedCarrierChildrenProduceNoDeferredOccupancyEntry()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var nonzeroColumn = new List<(string Mission, int Id, int Column)>();
        int type20 = 0;
        foreach (string dir in new[] { "CW", "PA" })
        foreach (string path in Directory.GetFiles(Path.Combine(disc, dir), "*.MIS").OrderBy(p => p))
        foreach (var record in MissionEntities.Load(new MisFile(path)))
        {
            if (record.Container != EntityContainer.Cact || record.Type != MountedTurretCarrier.EntityType) continue;
            type20++;
            if (record.U8(0x4D) != 0)
                nonzeroColumn.Add(($"{dir}/{Path.GetFileName(path)}", record.Id, record.U8(0x4D)));
        }
        Assert.Equal(64, type20);
        Assert.Equal(4, nonzeroColumn.Count);
        Assert.Equal(new[] { ("CW/M3B.MIS", 13, 0x65), ("CW/M3B.MIS", 14, 0x65), ("CW/M3B.MIS", 325, 0x65), ("CW/M4A1.MIS", 4, 0x65) },
            nonzeroColumn.OrderBy(t => t.Mission).ThenBy(t => t.Id).Select(t => (t.Mission, t.Id, t.Column)).ToArray());

        // M3B 13/14/325: the child keeps the parent's 0x40000 self-positioned bit (second guard).
        foreach (int id in new[] { 13, 14, 325 })
        {
            var (scene, _, _, child) = LoadType20Child(M3B, id);
            Assert.Equal(0x65, child.SlotIndex);
            Assert.NotEqual(0u, child.Flags & LiveEntity.SelfPositionedFlag);
            Assert.DoesNotContain(scene.ObjectRegistry.DeferredSpawnRequests,
                r => r.Owner?.LiveEntity is MountedCarrierChildEntity);
        }

        // M4A1 4 and the LAX2 type-28 children: not self-positioned, but the installed slot
        // descriptor carries ColumnKind 0, so gGetSpawnDescColumn still answers 0 (third guard).
        var (m4a1, _, _, m4a1Child) = LoadType20Child(M4A1, 4);
        Assert.Equal(0x65, m4a1Child.SlotIndex);
        Assert.Equal(0u, m4a1Child.Flags & LiveEntity.SelfPositionedFlag);
        Assert.Equal(0, m4a1.ObjectRegistry.GetSlotDescriptor(0x65)!.Value.ColumnKind);
        Assert.DoesNotContain(m4a1.ObjectRegistry.DeferredSpawnRequests,
            r => r.Owner?.LiveEntity is MountedCarrierChildEntity);

        string lax2Path = RetailMissions.Find(LAX2)!;
        var lax2 = new LevelScene(lax2Path);
        lax2.EnableObjectives();
        Assert.Equal(0, lax2.ObjectRegistry.GetSlotDescriptor(0x32)!.Value.ColumnKind);
        Assert.Equal(0, lax2.ObjectRegistry.GetSlotDescriptor(0x65)!.Value.ColumnKind);
        var lax2Children = lax2.Entities!.Units.OfType<MountedCarrierChildEntity>()
            .Where(c => c.SlotIndex != 0).ToList();
        Assert.NotEmpty(lax2Children);                                 // 134/82/255 carry 0x32/0x65
        Assert.DoesNotContain(lax2.ObjectRegistry.DeferredSpawnRequests,
            r => r.Owner?.LiveEntity is MountedCarrierChildEntity);
    }

    /// <summary>
    /// gInitType28Entity.c:60-75 on the shipped PA/CONFT record 7 through the production Csac
    /// spawner: four present aRSL slots (entries 3..6 = Cobj 38/38/39/39) spawn four kind-0x15
    /// children in slot order, taking runtime ids parent+1..+4 while D_8009FA40 holds them directly
    /// before the parent (gSpawnQueuedEntity.c:57-59). Slot 0 inherits the class-5 descriptor at
    /// tACT +0x24 (key 3); slots 1..3 inherit the per-slot configs at +0x44+0x10i that :62-64
    /// re-install into the carrier's slot first (key 3, flags 0x0206) - every flag byte +0x4C+i is
    /// 0x00, so the bit-0x4 gate never closes on this record. The carrier's own +0xA0 word is
    /// cleared at :76-77, so its scheduler never steps while the children's slots advance.
    /// </summary>
    [RetailFact]
    public void ConftType28Record7SpawnsFourChildrenThroughTheProductionCsacSpawner()
    {
        var (scene, unit) = SpawnCsacUnit("PA/CONFT.MIS", 7);
        var record = unit.SourceSlot.Record;
        Assert.Equal(BuildOrderSpawner.HeavyTankEntityType, unit.EntityType);
        var units = scene.Entities!.Units.ToList();
        int parentIndex = units.IndexOf(unit);
        var children = unit.Children.OfType<MountedCarrierChildEntity>().ToList();
        Assert.Equal(4, children.Count);

        for (int slot = 0; slot < 4; slot++)
        {
            var child = Assert.IsType<MountedCarrierChildEntity>(unit.Children[slot]);
            Assert.Equal(0x15, child.DispatchType);
            Assert.Equal(unit.RuntimeId + 1 + slot, child.RuntimeId); // slot order ids
            Assert.Same(child, units[parentIndex - 4 + slot]);         // children before parent
            Assert.Equal(0x10u, child.Flags & 0x10u);                  // gInitType28Entity.c:69
            Assert.Equal(slot, child.Part.Part);                       // part index = slot i
            Assert.Equal(record.U8(0x4C + slot), child.Part.TurretFlags);
            Assert.Equal(record.U8(0x50 + slot), child.SlotIndex);     // +0x20 column byte
            Assert.Equal(0x65, child.SlotIndex);
            Assert.Same(scene.ModelById(record.Resources[3 + slot].Id), child.Part.Model);
            Assert.Same(unit, child.CsacParent);
            Assert.Null(child.CactParent);

            // The slot source: +0x24 for slot 0, the per-slot config at +0x44+0x10i for i>0.
            int descriptor = slot == 0 ? 0x24 : 0x44 + 0x10 * slot;
            var attack = Assert.IsType<ArmyTypeHandler>(child.Attack);
            Assert.Equal(ArmyTypeHandlerKind.MountedPartChild, attack.Kind);
            Assert.True(attack.HasAttack);
            Assert.Equal(record.U16(descriptor + 2), attack.Slot.Flags);
            Assert.Equal(record.U8(descriptor + 5), attack.Slot.TargetClass06);
            Assert.Equal(unchecked((short)record.U16(descriptor + 0xC)), attack.Slot.Range0A);
            Assert.Equal(0x50, attack.Slot.Definition!.W1C);           // key 3 -> sound 0x50
        }
        // Concrete pins: all four descriptors on this record are identical (key 3, flags 0x0206),
        // so the per-slot re-arm cannot be told apart here - the differential witness for the
        // +0x44+0x10i re-arm on the Csac path is CW/M1A1 record 53 in the presence-gate test below.
        Assert.Equal(0x0206, children[0].Attack!.Slot.Flags);
        Assert.Equal(0x0206, children[1].Attack!.Slot.Flags);

        // The carrier's +0xA0 word is cleared (gInitType28Entity.c:76-77): over 30 production
        // frames its slot runtime words stay frozen while the unit ticks and the children's
        // slots advance (they step every frame through gUpdateMountedTurret).
        var carrierSlot = unit.ArmyHandler!.Slot;
        ushort carrierAcc = carrierSlot.FrameAcc24;
        byte carrierPlaying = carrierSlot.Playing22;
        ushort carrierBurst = carrierSlot.Burst26;
        var childAcc = children.Select(c => c.Attack!.Slot.FrameAcc24).ToList();
        int ticksBefore = unit.Message6Count;
        for (int i = 0; i < 30; i++)
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, FutureCop.Game.Mech.AnalogPad.Digital);
        Assert.Equal(ticksBefore + 30, unit.Message6Count);
        Assert.Equal(carrierAcc, carrierSlot.FrameAcc24);
        Assert.Equal(carrierPlaying, carrierSlot.Playing22);
        Assert.Equal(carrierBurst, carrierSlot.Burst26);
        Assert.Contains(children, c => c.Attack!.Slot.FrameAcc24 != childAcc[children.IndexOf(c)]);
    }

    /// <summary>
    /// The presence gate of gInitType28Entity.c:61 on shipped data with absent slots: CW/UN.MIS
    /// record 450 carries aRSL entries 3/4 (Cobj 66/67) and NULL entries 5/6, so exactly two
    /// children spawn and slots 2/3 stay null (:71 writes 0 for absent slots) - the gate is not
    /// vacuous. CW/M2C.MIS record 175 carries three present entries and spawns three children.
    /// </summary>
    [RetailFact]
    public void CsacType28PresenceGateSpawnsOnlyThePresentShippedSlots()
    {
        var (unScene, unUnit) = SpawnCsacUnit(UN, 450);
        var unChildren = unUnit.Children.OfType<MountedCarrierChildEntity>().ToList();
        Assert.Equal(2, unChildren.Count);
        Assert.Null(unUnit.Children[2]);
        Assert.Null(unUnit.Children[3]);
        Assert.Equal(unUnit.RuntimeId + 1, unChildren[0].RuntimeId);
        Assert.Equal(unUnit.RuntimeId + 2, unChildren[1].RuntimeId);
        Assert.Equal(2, unScene.Entities!.Units.Count(e => e is MountedCarrierChildEntity
            && e.RecordId == unUnit.RecordId));

        var (m2cScene, m2cUnit) = SpawnCsacUnit(M2C, 175);
        Assert.Equal(3, m2cUnit.Children.OfType<MountedCarrierChildEntity>().Count());
        Assert.Null(m2cUnit.Children[3]);
        Assert.Equal(3, m2cScene.Entities!.Units.Count(e => e is MountedCarrierChildEntity
            && e.RecordId == m2cUnit.RecordId));

        // The per-slot re-arm differential on the Csac path: CW/M1A1 record 53 carries four
        // present slots and DISTINCT descriptors - +0x24 (key 95, flags 0x0000) for slot 0 and
        // +0x54/+0x64/+0x74 (keys 8/16/16, flags 0x0526/0x0006/0x0006) for slots 1..3, with every
        // flag byte +0x4C+i bit-0x4 clear (01/20/01/01) - so child 0 must hold the +0x24 slot and
        // children 1..3 the per-slot configs gInitType28Entity.c:62-64 re-installs first.
        var (m1a1Scene, m1a1Unit) = SpawnCsacUnit(M1A1, 53);
        var m1a1Children = m1a1Unit.Children.OfType<MountedCarrierChildEntity>().ToList();
        Assert.Equal(4, m1a1Children.Count);
        var m1a1Record = m1a1Unit.SourceSlot.Record;
        for (int slot = 0; slot < 4; slot++)
        {
            int descriptor = slot == 0 ? 0x24 : 0x44 + 0x10 * slot;
            Assert.Equal(m1a1Record.U16(descriptor + 2), m1a1Children[slot].Attack!.Slot.Flags);
        }
        Assert.Equal(0x0000, m1a1Children[0].Attack!.Slot.Flags);   // +0x26
        Assert.Equal(0x0526, m1a1Children[1].Attack!.Slot.Flags);   // +0x56
        Assert.Equal(0x0006, m1a1Children[2].Attack!.Slot.Flags);   // +0x66
        Assert.Equal(0x0006, m1a1Children[3].Attack!.Slot.Flags);   // +0x76
        Assert.NotEqual(m1a1Children[0].Attack!.Slot.Flags, m1a1Children[1].Attack!.Slot.Flags);
    }

    /// <summary>
    /// The type-28 parent-side arms of gHandleType28Entity.c on the shipped PA/CONFT record 7:
    /// msgs 9/11/14 run the class-5 arm and then sync every present child's flag bit 0x02000000
    /// and health word (:114-141; every flag byte is 0x00, so the bit-0x1 skip never fires);
    /// a hit on a child forwards to the carrier (gHandleMountedPartMsg.c:11/14 arms); msg 5
    /// retires every present child with a nonzero id and clears its +0x158 slot (:100-112).
    /// </summary>
    [RetailFact]
    public void ConftType28ChildrenSyncDamageForwardHitsAndRetireWithTheCarrier()
    {
        var (scene, unit) = SpawnCsacUnit("PA/CONFT.MIS", 7);
        var children = unit.Children.OfType<MountedCarrierChildEntity>().ToList();
        Assert.Equal(4, children.Count);
        Assert.All(children, c => Assert.Equal(0, c.Part.TurretFlags & 0x01)); // bit-0x1 gate open

        short initial = unit.Health;
        Assert.Equal(0u, unit.Flags & LiveEntity.IgnoreHitsFlag);
        unit.HandleMessage(14, scene.Entities!, new DirectHit(0, 1, 0, null));
        Assert.Equal(initial - 1, unit.Health);
        Assert.All(children, c => Assert.Equal(unit.Health, c.Health));   // the sync reached them

        // A hit on a child forwards to the carrier (gHandleMountedPartMsg.c:88-107).
        short beforeForward = unit.Health;
        children[0].HandleMessage(14, scene.Entities!, new DirectHit(0, 1, 0, null));
        Assert.Equal(beforeForward - 1, unit.Health);
        Assert.All(children, c => Assert.Equal(unit.Health, c.Health));

        // gHandleType28Entity.c:100-112: msg 5 retires the children and clears the slots.
        unit.HandleMessage(5, scene.Entities!, null);
        Assert.All(children, c => Assert.Equal(0, c.RuntimeId));
        Assert.All(unit.Children, c => Assert.Null(c));
        Assert.NotEqual(0, unit.RuntimeId);                               // the carrier itself lives
    }

    /// <summary>
    /// The occupancy verdict for the Csac type-28 children on shipped data
    /// (gQueueOrApplyMapOccupancy.c:56-71 -> gGetSpawnDescColumn.c:56-57): the PA children carry
    /// column byte 0x65 and are not self-positioned, so the first two guards pass; the third
    /// guard decides - CONFT's installed D_800A0C70[0x65] descriptor carries ColumnKind 0, so no
    /// deferred entry can reference a child. The production spawn performs the occupancy queue
    /// once per child (the child's own gInitEntityBase.c:167 tail; the type-28 loop has no second
    /// queue, unlike gSetupMountedTurretCarrier.c:79 for type 20).
    /// </summary>
    [RetailFact]
    public void ConftType28ChildrenProduceNoDeferredOccupancyEntry()
    {
        var (scene, unit) = SpawnCsacUnit("PA/CONFT.MIS", 7);
        var children = unit.Children.OfType<MountedCarrierChildEntity>().ToList();
        Assert.Equal(4, children.Count);
        Assert.All(children, c => Assert.Equal(0x65, c.SlotIndex));       // first guard passes
        Assert.All(children, c => Assert.Equal(0u, c.Flags & LiveEntity.SelfPositionedFlag)); // second passes
        Assert.Equal(0, scene.ObjectRegistry.GetSlotDescriptor(0x65)!.Value.ColumnKind);     // third decides
        Assert.DoesNotContain(scene.ObjectRegistry.DeferredSpawnRequests,
            r => r.Owner?.LiveEntity is MountedCarrierChildEntity);
    }

    /// <summary>
    /// The type-28 parent-pass child draw of gHandleType28Entity.c:76-88 (message 3) on the
    /// shipped PA/CONFT record 7 through the production Csac spawner and
    /// <see cref="LevelScene.Render"/>: the parent pass submits the carrier and then every present
    /// child in slot order, each through gEntityBaseHandler at its own part transform
    /// (gEntityBaseHandler.c:83-87 -> gSubmitModelWithUvOffset); the kind-0x15 child's own
    /// message-3 arm returns 0 without drawing (gHandleMountedPartMsg.c:76-78), so the children
    /// are drawn only from this pass. The expected face count is measured with the pass's own
    /// <see cref="LevelScene.QueueModel"/> at the rendered view, so the assertion is the pass's
    /// arithmetic, not a golden. The gates are witnessed both ways: the child's own flags &amp;
    /// 0x20 (gEntityBaseHandler.c:83-87) and the parent's flags &amp; 0x20
    /// (gHandleType28Entity.c:77) each remove exactly the children's submitted faces, and the
    /// hidden children change pixels of the rendered frame (they are on screen).
    /// </summary>
    [RetailFact]
    public void ConftType28ChildrenAreDrawnFromTheParentPassThroughLevelSceneRender()
    {
        var (scene, unit) = SpawnCsacUnit("PA/CONFT.MIS", 7);
        var children = unit.Children.OfType<MountedCarrierChildEntity>().ToList();
        Assert.Equal(4, children.Count);
        Assert.All(children, c => Assert.NotNull(c.Part.Model));

        // Caller-controlled orbit camera over the carrier (both orbit switches restore the
        // caller's yaw, elevation and boom, the pre-record-driven drawn view), close enough that
        // the family fills the frame; the walker stands at the carrier so the orbit centres on it.
        scene.UseOrbitYawForTests = true;
        scene.UseOrbitElevationAndBoomForTests = true;
        scene.DrawMech = false;
        scene.AttachWalker(new FutureCop.Game.Mech.MechBody { X = unit.X, Y = unit.Y, Z = unit.Z, Form = 0 });
        var camera = new LevelCamera(180.0, 20.0, 0x400);

        scene.Render(camera);
        int drawn = scene.SpawnedUnitPrimitives;
        byte[] withChildren = (byte[])scene.Rgb.Clone();
        var view = scene.LastView!.Value;

        // The pass's own arithmetic for the four children at this view, in slot order.
        int order = 0;
        int expectedChildren = 0;
        foreach (var child in children)
        {
            var part = child.Part;
            int partFrame = Math.Max(0, part.Frame);
            var childModel = part.Model!;
            if (childModel.Vertices.TryGetValue(childModel.IsScripted ? 1 : partFrame + 1, out var partVerts)
                && partVerts.Count > 0)
                expectedChildren += scene.QueueModel(childModel, partVerts, partFrame,
                    scene.PlacedMatrix(part.Position.X, part.Position.Y, part.Position.Z, view, part.Basis),
                    0xFF, ref order, (ushort)(child.Uv92 | (child.Uv93 << 8)));
        }
        Assert.True(expectedChildren > 0, "no child geometry queued at the rendered view");

        // gEntityBaseHandler.c:83-87: each child's own flags & 0x20 answers message 3 without
        // submitting. Hiding the four children removes exactly their faces and changes pixels.
        foreach (var child in children) child.Flags |= 0x20u;
        scene.Render(camera);
        Assert.Equal(drawn - expectedChildren, scene.SpawnedUnitPrimitives);
        Assert.False(withChildren.AsSpan().SequenceEqual(scene.Rgb),
            "the mounted children changed no pixels of the frame they were hidden in");

        // gHandleType28Entity.c:77: the parent's flags & 0x20 gate skips the children with the
        // parent (the carrier's own submission is the pre-existing pass behavior, not this arm).
        foreach (var child in children) child.Flags &= ~0x20u;
        unit.Flags |= 0x20u;
        scene.Render(camera);
        Assert.Equal(drawn - expectedChildren, scene.SpawnedUnitPrimitives);
        unit.Flags &= ~0x20u;

        scene.Render(camera);
        Assert.Equal(drawn, scene.SpawnedUnitPrimitives);
        Assert.True(withChildren.AsSpan().SequenceEqual(scene.Rgb));
    }
}
