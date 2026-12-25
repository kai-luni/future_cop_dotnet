using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 253, residual class-5 sites: the type-26 and type-28 spawn tails and message consumers, plus
/// the message-3 draw of a class-5 entity.
/// <para>
/// C: <c>gSetupType26Entity.c:68-103</c> runs after <c>gHandleType5Entity</c> (<c>gInitRailMoverEntity</c>,
/// <c>gInitAttackSchedulerSlot.c:83-94</c> writing <c>+0xAA</c>, <c>gInitRailSegment.c:314-316</c>
/// writing <c>+0x10C/+0x10E</c>): it copies <c>tACT +0x48..+0x4F</c> into <c>+0x15F..+0x167</c>,
/// copies <c>+0x10C</c> to <c>+0x158</c>, randomises <c>+0x15A = aa - r % (aa &gt;&gt; 1)</c> and clamps
/// <c>+0x10C/+0x10E</c> on <c>jtbl_80010FAC</c> modes 0/3 (<c>asm/us/main.s:1227-1235</c>);
/// <c>gUpdateType26Actor.c:124-165</c> ticks the entity. <c>gInitType28Entity.c:60-77</c> leaves the
/// four-slot counter at <c>obj +0x73</c> and clears <c>+0xA0</c>.
/// </para>
/// </summary>
public sealed class CactClassFiveResidualTests
{
    private const string M2C = "CW/M2C.MIS";

    /// <summary>
    /// A solo frame budget that settles the chase camera, so <see cref="LevelScene.LastView"/> is the
    /// view the class-5 arm is composed with.
    /// </summary>
    private static void Settle(LevelScene scene, int x, int z)
    {
        int ground = LevelGround.Height(scene.Map, x, 0x100000, z, out _);
        scene.AttachWalker(new MechBody { X = x, Y = ground, Z = z, Form = 0 });
        for (int i = 0; i < 8; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
    }

    /// <summary>
    /// The type-26 tail of <c>gSetupType26Entity.c:73-83</c> reads the record the spawn descriptor at
    /// <c>s0 + 0x08</c> points to (<c>gLoadActorChunk.c:103,157-163</c>), so each byte lands in the
    /// <c>+0x15F..+0x167</c> state bytes of the same record's entity. Six shipped <c>M2C</c> records are
    /// type 26; the walk loads every one of them.
    /// </summary>
    [RetailFact]
    public void ShippedCactType26Records_CopyTheDescriptorBytesOfTheSetupTail()
    {
        string path = RetailMissions.Find(M2C)!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var records = MissionEntities.Load(new MisFile(path))
            .Where(r => r.Container == EntityContainer.Cact && r.Type == CactClassFiveEntity.Type26EntityType)
            .ToList();
        var loaded = scene.Entities!.Units.OfType<CactClassFiveEntity>()
            .Where(e => e.DispatchType == CactClassFiveEntity.Type26EntityType).ToList();

        Assert.Equal(6, records.Count);
        Assert.Equal(records.Select(r => r.Id), loaded.OrderBy(e => e.RuntimeId).Select(e => e.RecordId));

        foreach (var record in records)
        {
            var entity = loaded.Single(e => e.RecordId == record.Id);
            Assert.Equal(record.U8(0x48), entity.StateByte15F);            // :74 def->f48
            Assert.Equal(record.U8(0x4F), entity.StateByte160);            // :73 def->f4F
            Assert.Equal(record.U8(0x49) | 1, entity.StateByte163);        // :76 def->f49 | 1
            Assert.Equal(record.U8(0x4A), entity.StateByte164);            // :77
            Assert.Equal(record.U8(0x4B), entity.StateByte165);            // :78
            Assert.Equal(record.U8(0x4C), entity.StateByte166);            // :79
            Assert.Equal(record.U8(0x4E), entity.StateByte167);            // :83

            // +0xA0 slot from gInitRailMoverEntity.c:103 -> gInitAttackSchedulerSlot.c:94 (+0xAA).
            Assert.NotNull(entity.ArmyHandler);
            Assert.Equal(ArmyTypeHandlerKind.Type26Actor, entity.ArmyHandler!.Kind);
            Assert.True(entity.ArmyHandler.HasAttack);
            short expectedAa = unchecked((short)record.U16(0x30));
            Assert.Equal(expectedAa, entity.ArmyHandler.Slot.Range0A);

            // :80-82 +0x158 = +0x10C (BaseSpeed before the mode clamp, gInitRailSegment.c:314-316).
            short rawBaseSpeed = unchecked((short)(((unchecked((short)record.U16(0x36)) << 8) / 300) >> 4));
            Assert.Equal(rawBaseSpeed, entity.StateWord158);

            // :85-89 +0x15A = aa - (PRNG % ((s16)aa >> 1)).
            int divisor = expectedAa >> 1;
            Assert.InRange(entity.LockRange15A, (ushort)(expectedAa - (divisor - 1)), (ushort)expectedAa);

            // :90-103 via jtbl_80010FAC (asm/us/main.s:1227-1235): modes 0 and 3 halve +0x10C twice
            // when !(StateByte160 & 1) and clamp +0x10E <= +0x10C; mode 1 leaves both at rawBaseSpeed.
            short clampedBase = (entity.StateByte15F is 0 or 3) && (entity.StateByte160 & 1) == 0
                ? unchecked((short)(rawBaseSpeed >> 2))
                : rawBaseSpeed;
            Assert.Equal(clampedBase, entity.RailMover!.BaseSpeed);
            Assert.Equal(clampedBase, entity.RailMover.TargetSpeed);
            Assert.Equal(0, entity.SubState15A);
        }

        // Verify the mode split isn't vacuous on M2C: records 80/430/96/835 clamp 39 -> 9, 182/618 stay 39.
        Assert.Equal(9, loaded.Single(e => e.RecordId == 80).RailMover!.BaseSpeed);
        Assert.Equal(39, loaded.Single(e => e.RecordId == 182).RailMover!.BaseSpeed);

        // The copied bytes are not vacuous: the shipped records differ in every field the tail writes.
        Assert.Contains(loaded, e => e.StateByte15F != 0);
        Assert.Contains(loaded, e => e.StateByte160 != 0);
        Assert.Contains(loaded, e => e.StateByte163 != 1);
        Assert.Contains(loaded, e => e.StateByte164 != 0);
        Assert.Contains(loaded, e => e.StateByte166 != 0);
    }

    /// <summary>
    /// Production-path regression for the type-26 consumer (<c>gHandleType26Entity.c:85,127-141</c>
    /// and <c>gUpdateType26Actor.c:124-165</c>): type-26 answers size <c>0x168</c> on message 1 and
    /// <c>+0x163</c> on message 16, advances along its rail and fires through the type-26 scheduler
    /// path in the live <see cref="LevelScene"/> solo frame loop, while <see cref="SpawnedCsacUnit"/>
    /// of type 26 initializes both <see cref="ArmyTypeHandler"/> (<c>+0xAA</c>) and
    /// <see cref="RailPathMover"/> (<c>+0x10C/+0x10E</c>) with the <c>jtbl_80010FAC</c> clamp.
    /// </summary>
    [RetailFact]
    public void ShippedType26Actors_UseType26MessageDispatchSchedulerAndCsacRailClamp()
    {
        string path = RetailMissions.Find(M2C)!;
        var scene = new LevelScene(path) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();

        var cact80 = scene.Entities!.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == 80);
        Assert.Equal(0x168, cact80.HandleMessage(1, scene.Entities, null));
        Assert.Equal(cact80.StateByte163, cact80.HandleMessage(16, scene.Entities, null));

        // Park the player (Mode16 == 1, targeted by Cact 80's TargetClass06=1/Value08=1) inside Cact 80's
        // forward 22.5-degree cone (Flags == 6 requires Dot(Facing, aim) > 0xEC82 in gFireEntityWeapon.c:309-319;
        // 16000 units ahead keeps |dy/dist| small despite part-0 muzzle Y offset).
        static (int X, int Y, int Z) TargetInFrontOf(CactClassFiveEntity e) =>
            (e.X + (int)((long)e.DirX * 16000 >> 16), e.Y, e.Z + (int)((long)e.DirZ * 16000 >> 16));
        (scene.Walker!.X, scene.Walker.Y, scene.Walker.Z) = TargetInFrontOf(cact80);
        scene.AttachWalker(scene.Walker);
        for (int i = 0; i < 60 && !scene.ArmyShots.Any(s => s.ShooterRecordId == 80); i++)
        {
            (scene.Walker.X, scene.Walker.Y, scene.Walker.Z) = TargetInFrontOf(cact80);
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        }

        Assert.Contains(scene.ArmyShots, s => s.ShooterRecordId == 80);
        Assert.Contains(scene.ArmyShots, s => s.ShooterRecordId == 80);

        // Spawn a shipped Csac type-26 unit (M2C record 483, mode 0 -> clamped 39 -> 9) through CsacUnitSpawner.
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(483, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        var csac483 = Assert.Single(spawner.SpawnedUnits, u => u.RecordId == 483);
        Assert.Equal(ArmyTypeHandlerKind.Type26Actor, csac483.ArmyHandler!.Kind);
        Assert.Equal(4096, csac483.ArmyHandler.Slot.Range0A);
        Assert.NotNull(csac483.RailMover);
        Assert.Equal(9, csac483.RailMover!.BaseSpeed);
        Assert.Equal(9, csac483.RailMover.TargetSpeed);
    }

    /// <summary>
    /// <c>gInitType28Entity.c:60-76</c>: the mounted-part loop walks four slots and leaves
    /// <c>arg1[0x73] = i</c> behind. Each present slot (the resolved LSRa entry 3+i word nonzero)
    /// spawns a kind-0x15 child (<c>gSpawnMountedPartChild</c>, <c>80039418.c</c>) that takes the
    /// next runtime id in slot order; <c>M2C</c> record 27 has three present slots (Cobj 32/33/34,
    /// entry 6 null), so its family consumes four ids.
    /// </summary>
    [RetailFact]
    public void ShippedCactType28Records_LeaveTheFourSlotCount()
    {
        string path = RetailMissions.Find(M2C)!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var records = MissionEntities.Load(new MisFile(path))
            .Where(r => r.Container == EntityContainer.Cact && r.Type == CactClassFiveEntity.Type28EntityType)
            .ToList();
        var loaded = scene.Entities!.Units.OfType<CactClassFiveEntity>().ToList();

        Assert.NotEmpty(records);
        foreach (var record in records)
        {
            var entity = loaded.Single(e => e.RecordId == record.Id);
            Assert.Equal(4, entity.ChildSlotCount);
            // The type-28 setup clears the +0xA0 slot of gInitRailMoverEntity.c:102 (:88).
            Assert.Null(entity.ArmyHandler);
            // LSRa entries 3..6 are the per-slot presence words the child spawner reads (:61).
            Assert.InRange(record.Resources.Count, 4, 7);
            // The children the C spawns: one per present slot, ids parent+1.. in slot order, and
            // the list holds them directly before the parent (gSpawnQueuedEntity.c:57-59).
            int present = 0;
            for (int slot = 0; slot < 4; slot++)
            {
                bool slotPresent = record.Resources.Count > 3 + slot && record.Resources[3 + slot].Type == "Cobj"
                    && record.Resources[3 + slot].Id != 0 && scene.ModelById(record.Resources[3 + slot].Id) is not null;
                var child = entity.Children[slot] as MountedCarrierChildEntity;
                Assert.Equal(slotPresent, child is not null);
                if (child is null) continue;
                Assert.Equal(entity.RuntimeId + 1 + present, child.RuntimeId);
                Assert.Equal(slot, child.Part.Part);
                present++;
            }
            var units = scene.Entities.Units.ToList();
            int parentIndex = units.IndexOf(entity);
            for (int j = 0; j < present; j++)
                Assert.Same(entity.Children.OfType<MountedCarrierChildEntity>().ElementAt(j), units[parentIndex - present + j]);
        }

        // Only the type-28 handler walks that loop; a type-5/26 entity keeps the word no writer sets.
        Assert.All(loaded.Where(e => e.DispatchType != CactClassFiveEntity.Type28EntityType),
            e => Assert.Equal(0, e.ChildSlotCount));
    }

    /// <summary>
    /// The message-3 draw of a class-5 entity (<c>gEntityBaseHandler.c:83-87</c> ->
    /// <c>gSubmitModelWithUvOffset(object, 1)</c>, <c>gSubmitModelWithUvOffset.c:58-69</c>): the
    /// <c>obj+0x28</c> model at the <c>obj+0x2C</c> basis the message-2 arm oriented, with the frame
    /// <c>gSetModelFrame</c> committed (<c>800382B4.c:282-283</c>) and the <c>+0x92/+0x93</c> range
    /// bytes. The expected face count of every live actor is measured with the pass's own
    /// <see cref="LevelScene.QueueModel"/>, so the assertion is the pass's arithmetic, not a golden.
    /// </summary>
    [RetailFact]
    public void ShippedCactClassFiveActors_AreDrawnAndRespectTheMessageThreeGate()
    {
        var scene = new LevelScene(RetailMissions.Find(M2C)!);
        scene.EnableObjectives();
        // Record-driven camera: controlled caller camera for the queued-geometry census; once the walker is
        // attached the drawn view takes elevation and boom from the chase record, so the
        // attribution switch restores the caller elevation and boom (the record yaw still drives).
        scene.UseOrbitElevationAndBoomForTests = true;
        Settle(scene, 786432, 524288);
        scene.DrawMech = false;
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        scene.Render(camera);

        var actors = scene.Entities!.Units.OfType<CactClassFiveEntity>().ToList();
        // M2C class-5 census: 20 type-5 + 6 type-20 + 6 type-26 + 1 type-28 = 33 records; the six
        // type-20 carriers joined the class-5 loader in todo 253 attempt 1 (27 -> 33).
        Assert.Equal(33, actors.Count);
        var view = scene.LastView!.Value;
        int order = 0;
        int expected = 0;
        foreach (var actor in actors)
        {
            Assert.NotEqual(0, actor.RuntimeId);
            if ((actor.Flags & 0x20) != 0) continue;
            Assert.NotNull(actor.Model);
            var model = actor.Model!;
            int frame = Math.Max(0, (int)(actor.Animation?.Frame ?? 0));
            if (model.Vertices.TryGetValue(model.IsScripted ? 1 : frame + 1, out var verts) && verts.Count > 0)
                expected += scene.QueueModel(model, verts, frame,
                    scene.PlacedMatrix(actor.X, actor.Y, actor.Z, view, actor.Basis), 0xFF, ref order,
                    actor.ModelUvOffset);
            // The carrier handlers draw every present kind-0x15 child from the parent pass
            // (gHandleMountedTurretCarrierMessages.c:66-73, gHandleType28Entity.c:63-75); the
            // child's own message-3 arm returns 0 without drawing.
            foreach (var childEntity in actor.Children)
            {
                if (childEntity is not MountedCarrierChildEntity child || child.RuntimeId == 0 ||
                    child.Part.Model is not { } childModel) continue;
                var part = child.Part;
                int partFrame = Math.Max(0, part.Frame);
                if (childModel.Vertices.TryGetValue(childModel.IsScripted ? 1 : partFrame + 1, out var partVerts) && partVerts.Count > 0)
                    expected += scene.QueueModel(childModel, partVerts, partFrame,
                        scene.PlacedMatrix(part.Position.X, part.Position.Y, part.Position.Z, view, part.Basis),
                        0xFF, ref order, (ushort)(child.Uv92 | (child.Uv93 << 8)));
            }
        }
        Assert.True(expected > 0, "no class-5 actor queued geometry");
        Assert.Equal(expected, scene.CactClassFivePrimitives);

        // 8002AD58.c:83-87: obj+0x24 bit 0x20 answers message 3 without submitting the model. No test
        // writes any other flag.
        foreach (var actor in actors) actor.Flags |= 0x20;
        scene.Render(camera);
        Assert.Equal(0, scene.CactClassFivePrimitives);
        byte[] suppressed = (byte[])scene.Rgb.Clone();

        foreach (var actor in actors) actor.Flags &= ~0x20u;
        scene.Render(camera);
        Assert.Equal(expected, scene.CactClassFivePrimitives);
        Assert.False(suppressed.AsSpan().SequenceEqual(scene.Rgb),
            "the class-5 actors changed no pixels of the frame they were suppressed in");
    }
}
