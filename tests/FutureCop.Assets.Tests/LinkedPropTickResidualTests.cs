using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;
using static FutureCop.Assets.Tests.LinkedTurretTrackingTests;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 251 residuals of the linked-prop tick (<c>gUpdatePropTick</c>, <c>func_8002CC30</c>) and of
/// the linked family's spawn path: the current animation frame in the spin/steering re-transform
/// (<c>:178</c>/<c>:288</c>), the <c>done:</c> animation step of the type-8 gun (<c>:293-296</c>,
/// flag <c>0x04</c> included), the entity's own <c>+0x0C</c> attack queue behind
/// <c>func_8005FFB8</c> (<c>gStepAttackScheduler.c:165-167</c>) and the unchecked part-1 index of
/// <c>gTransformPartVertex.c:86</c>.
/// </summary>
public class LinkedPropTickResidualTests
{
    private const string M1A1 = "CW/M1A1.MIS";
    private const string M4A1 = "CW/M4A1.MIS";
    private const string Conft = "PA/CONFT.MIS";

    private static string Mission => LevelSceneRetirementTests.FindMission()!;

    private static void StepFrame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 0, 0, AnalogPad.Digital);

    /// <summary>
    /// Item 7: <c>gUpdatePropTick.c:288</c> transforms <c>&amp;self-&gt;model-&gt;frames-&gt;frame[self-&gt;frame]</c> -
    /// the frame the previous tick's <c>gSetModelFrame</c> committed to obj +0x70 - while the old
    /// port re-used the frame-0 vertex cached at create. CW/M4A1 <c>Cact</c> record 162 is the one
    /// shipped prop that both animates (Cobj 50 carries an AnmD clip table and 12 3DBB frames whose
    /// first vertex differs per frame) and steers (<c>tACT +0x40 = 0x23</c>), but its fixed-target
    /// descriptor acquires nothing in a headless scene, so the same record is re-authored with the
    /// search flags of the todo-77 vectors (<c>+0x40 = 0x04</c>, mode 1, kind 1) and loaded through
    /// the production <see cref="CactLinkedPropLoader"/>. Every frame in which the tick rebuilt the
    /// matrix is checked against the frame the tick started with; the frame-0 mutation fails as soon
    /// as the track leaves frame 0.
    /// </summary>
    [MissionFact(M4A1)]
    public void ShippedM4A1Record162_AnimatingSteeringProp_TransformsTheCurrentFrameVertex()
    {
        string mission = RetailMissions.Find(M4A1)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();
        var shipped = MissionEntities.Parse(File.ReadAllBytes(mission))
            .Single(r => r.Id == 162 && r.Type == 8 && r.Container == EntityContainer.Cact);
        var guns = scene.ModelById(shipped.Model())!;
        Assert.NotEmpty(guns.AnimationClips);
        Assert.True(guns.FrameBounds.Count > 2);
        // The frame table really differs from frame 0, otherwise the assertion below is vacuous.
        Assert.NotEqual((0, 31, 656),
            (guns.FrameBounds[2][0], guns.FrameBounds[2][1], guns.FrameBounds[2][2]));

        byte[] src = (byte[])shipped.Source.Clone();
        src[0x40] = 0x04;                                     // steering only (bit 2 -> flag 1)
        src[0x35] = 1;                                        // +0xDE mode: the entity-type search
        src[0x36] = 1;                                        // +0xDC kind: class value 1 = the walker
        var loaded = Assert.Single(CactLinkedPropLoader.LoadFromRecords(
            new[] { shipped with { Id = 0x1F40, Source = src } },
            scene.Entities!, scene.ObjectRegistry, scene.ModelById,
            (x, z, rank) => LevelGround.PlacementHeight(scene.Map, x, z, rank) ?? 0,
            scene.ArmyAttackWorld?.Table, scene.ArmyAttackWorld,
            scene.CsacSpawner!.AnimationClips, scene.CsacSpawner.Random.Next));
        var prop = loaded.Placement;
        var anim = Assert.IsType<UnitAnimation>(loaded.Animation);
        Assert.True(anim.IsAnimated);
        Assert.Equal(1, prop.PropFlags & 1);                  // the steering half runs
        Assert.Equal(1, prop.Mode);
        Assert.Equal(1, prop.Kind);

        var spawnPos = (loaded.X, loaded.Y, loaded.Z);
        scene.AttachWalker(new MechBody
        {
            X = loaded.X + 3000, Y = loaded.Y + 1000, Z = loaded.Z + 2000, Form = 0,
        });

        int turns = 0, turnsPastFrameZero = 0;
        for (int f = 0; f < 40; f++)
        {
            short frameAtTickStart = anim.Frame;
            int yawBefore = prop.Yaw, pitchBefore = prop.Pitch;
            StepFrame(scene);
            Assert.Equal(f + 1, loaded.Message6Count);
            if (prop.Yaw == yawBefore && prop.Pitch == pitchBefore) continue;   // no rebuild (:236)
            turns++;
            var bounds = guns.FrameBounds[frameAtTickStart];
            Assert.Equal(Ps1.Transform(spawnPos, prop.Pose.W, bounds[0], bounds[1], bounds[2]),
                prop.ReferenceVertex);
            if (frameAtTickStart != 0) turnsPastFrameZero++;
        }

        Assert.True(turns > 1, $"the prop never steered (turns={turns})");
        Assert.True(turnsPastFrameZero > 0,
            $"the track never left frame 0 while steering (frame={anim.Frame})");
    }

    /// <summary>
    /// Item 6, latent: <c>gUpdatePropTick.c:293-296</c> is the single exit label - <c>done:</c> -
    /// so the animation step runs on every path, including the flag-0x04 early exit of <c>:173</c>.
    /// No shipped type-8 gun animates (every CONFT gun is Cobj 20, which carries no clip table, so
    /// the step is latent in retail data); the shipped record 18 is therefore re-authored with the
    /// animated Cobj 49 as its gun and spawned through the production Csac spawner. The old port had
    /// no step at all on this path, so both assertions fail without it.
    /// </summary>
    [ConftFact]
    public void ConftType8Gun_AnimatedGunTrack_AdvancesEveryTickIncludingUnderFlag04()
    {
        var scene = new LevelScene(Mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        var pads = scene.PurchasePads!;
        Assert.True(spawner.ApplyCommandById(18, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        var shipped = Assert.Single(spawner.SpawnedUnits, u => u.RecordId == 18).SourceSlot.Record;
        Assert.Empty(scene.ModelById(20)!.AnimationClips);     // the shipped gun is static
        Assert.NotEmpty(scene.ModelById(49)!.AnimationClips);

        var record = shipped with
        {
            Id = 0x1F24,
            Resources = new[] { new ResourceReference("Cobj", 49), new ResourceReference("Cobj", 21) },
        };
        var unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(record)!, 1));
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        Assert.Same(scene.ModelById(49), linked.GunModel);
        var anim = Assert.IsType<UnitAnimation>(unit.Animation);
        Assert.True(anim.IsAnimated);
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (unit.X, unit.Y, unit.Z);

        int elapsed = anim.Track.Elapsed;
        int frames = unit.Message6Count;
        StepFrame(scene);
        Assert.Equal(frames + 1, unit.Message6Count);
        Assert.Equal(elapsed + RetailClock.LocomotionTicks, anim.Track.Elapsed);   // :293-296

        // Flag 0x04 skips only the spin and steering blocks (:173 goto done).
        Assert.True(pads.SendEntityCommand(unit, 0x2D, 0));
        StepFrame(scene);
        Assert.Equal(4, linked.PropFlags & 4);
        Assert.Equal(0, pads.QueuedCommandCount(unit));
        elapsed = anim.Track.Elapsed;
        frames = unit.Message6Count;
        StepFrame(scene);
        Assert.Equal(frames + 1, unit.Message6Count);
        Assert.Equal(elapsed + RetailClock.LocomotionTicks, anim.Track.Elapsed);
    }

    /// <summary>
    /// Item 5: <c>func_80060238</c> applies the commands of its <c>arg2</c>, the entity block itself
    /// (<c>gStepAttackScheduler.c:165-167</c>), whose <c>+0x0C</c> slots are where
    /// <c>gSendEntityCommand</c> stores (<c>8004DA84.c:57-63</c>). The port bound the queue only in
    /// <see cref="LinkedPropPlacement.StepMessage6"/>, so an attack opcode sent to a type-8 Csac
    /// turret stayed queued forever. Shipped CONFT record 18 (attack key 3) is spawned through the
    /// production spawner; opcode 0x1E is applied by <c>gApplyAttackCommands</c>
    /// (<c>8005FFB8.c:88-94</c>) and the queue drains. Removing the bind leaves the pair queued.
    /// </summary>
    [ConftFact]
    public void ConftType8Turret_AttackOpcodeSentToTheUnit_IsAppliedThroughItsOwnQueue()
    {
        var scene = new LevelScene(Mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        var pads = scene.PurchasePads!;
        Assert.True(spawner.ApplyCommandById(18, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        var unit = Assert.Single(spawner.SpawnedUnits, u => u.RecordId == 18);
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        Assert.Equal(3, linked.Slot.Definition!.Key);
        Assert.NotNull(linked.GunModel);
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (unit.X, unit.Y, unit.Z);

        // The 0x100 disable gate of 80060238.c:172-174: argument 1 clears it, argument 0 sets it.
        Assert.True(pads.SendEntityCommand(unit, 0x1E, 1));
        Assert.Equal(1, pads.QueuedCommandCount(unit));
        StepFrame(scene);
        Assert.Equal(0, pads.QueuedCommandCount(unit));
        Assert.Equal(0, linked.Slot.Flags & 0x100);

        Assert.True(pads.SendEntityCommand(unit, 0x1E, 0));
        Assert.Equal(1, pads.QueuedCommandCount(unit));
        StepFrame(scene);
        Assert.Equal(0, pads.QueuedCommandCount(unit));
        Assert.Equal(0x100, linked.Slot.Flags & 0x100);
    }

    /// <summary>
    /// Item 1, Csac twin: <c>gInitObjectFromDef.c:280-301</c> spawns the type-11 base at
    /// <c>obj +0x104</c> for a <c>Csac</c> type-8 record too, so the base is a second
    /// <c>gSpawnQueuedEntity</c> member with its own id, list slot, model instance and message
    /// traffic - not the pose <see cref="LinkedTurretPlacement.BasePose"/> the port drew. Shipped
    /// CONFT record 21 (the team-2 start turret, gun Cobj 20 over base Cobj 21) spawns through the
    /// production spawner; the base is linked in before its unit while the ids run unit N, base N+1
    /// (<c>8004D4F8.c:54-59</c>), answers the frame's message 6 (<c>8002DEA8.c:91-96</c>), takes a
    /// projectile contact of its own through the pair loop of
    /// <see cref="LevelScene.DeliverShotContact"/> (<c>800623FC.c</c>), forwards the hit to the unit
    /// (<c>8002DEA8.c:84-90</c>) and follows the unit's damage state
    /// (<c>gHandleLinkedPropEntity.c:150-177</c>). As a pose it had none of that, so every assertion
    /// below fails without the entity.
    /// </summary>
    [ConftFact]
    public void ConftType8Turret_Type11BaseIsItsOwnWorldMember_TakesMessageTrafficAndForwardsHits()
    {
        var scene = new LevelScene(Mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(21, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        var unit = Assert.Single(spawner.SpawnedUnits, u => u.RecordId == 21);
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        var baseEntity = Assert.IsType<CsacLinkedBaseEntity>(unit.LinkedBase);

        // gInitObjectFromDef.c:285 (def.state = st) and :295-300: the base is built from the same
        // record, so it carries the second Cobj, the same +0x92/+0x93 seed and the +0xB4 link.
        Assert.Same(scene.ModelById(21), baseEntity.Model);
        Assert.Same(unit, baseEntity.Parent);
        Assert.Equal(unit.ModelUvOffset, baseEntity.ModelUvOffset);
        Assert.Equal(0x11u, baseEntity.Flags & 0x11u);         // gInitType11Entity.c:141
        Assert.Equal(0x200000u, baseEntity.Flags & 0x200000u); // gInitObjectFromDef.c:299
        Assert.Equal(0x800000u, baseEntity.Flags & 0x800000u); // :300
        Assert.Equal(0x800000u, unit.Flags & 0x800000u);       // :301
        Assert.Equal(500, baseEntity.Health);                  // 8002A5F4.c:130, same record
        Assert.Equal(0, baseEntity.RetireScript);               // def.zero: gInitEntityBase.c:108-114
        Assert.Equal(0, baseEntity.DamageScript);
        Assert.Equal(0, baseEntity.Message6Count);

        // The base sits on the placement's own instance matrix (gInitType11Entity.c:160-186).
        Assert.Equal((linked.BasePose.Tx, linked.BasePose.Ty, linked.BasePose.Tz),
            (baseEntity.X, baseEntity.Y, baseEntity.Z));
        Assert.Equal(linked.BasePose.W, baseEntity.Basis);

        // gSpawnTargetableEntityId (8004D4F8.c:54-59): the unit takes its id first, the base follows
        // with the next one and D_8009FA40 holds the base before its unit.
        Assert.Equal(unit.RuntimeId + 1, baseEntity.RuntimeId);
        int unitIndex = scene.Entities!.Units.ToList().IndexOf(unit);
        Assert.True(unitIndex > 0);
        Assert.Same(baseEntity, scene.Entities.Units[unitIndex - 1]);
        Assert.NotEqual(0u, unit.Flags & LiveEntity.SpawnedUnitFlag);        // :59
        Assert.Equal(0u, baseEntity.Flags & LiveEntity.SpawnedUnitFlag);

        // The frame broadcast reaches the base: gBroadcastEntityMessage(6, dt, 0) over D_800A8F90.
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (unit.X + 3000, unit.Y, unit.Z);
        StepFrame(scene);
        Assert.Equal(1, baseEntity.Message6Count);
        Assert.Equal(1, unit.Message6Count);

        // A projectile contact of its own: the base answers message 10 with 1 (its +0xB4 is the
        // unit, not the payload, 8002DEA8.c:70-78), so the pair proceeds and message 11 forwards to
        // the unit's gHandleLinkedPropEntity (:84-90).
        Assert.Equal(1, baseEntity.HandleMessage(10, scene.Entities, new object()));
        var coord = Assert.IsType<CollisionCoord>(baseEntity.PairCoord);
        short health = unit.Health;
        var shot = new ProjectileContact(0x1F, 25, 0, coord.X, coord.Z, coord.Y);
        LevelScene.DeliverShotContact(scene.Entities, shot, coord);
        Assert.True(shot.Health < 0, "the pair loop never reached the type-11 base");
        Assert.Equal(health - 25, unit.Health);                // 8002AA1C.c:102-103 on the unit
        Assert.Equal(unit.Health, baseEntity.Health);          // :160 obj->unk104->unk1C = obj->unk1C
        Assert.Equal(LiveEntity.DamagedFlag, baseEntity.Flags & LiveEntity.DamagedFlag);

        // Message 9 is swallowed while the +0xB4 link is set (8002DEA8.c:79-83).
        Assert.Equal(0, baseEntity.HandleMessage(9, scene.Entities, new AreaHit(0, null, 10)));
        Assert.Equal(health - 25, unit.Health);

        // Message 4 marks the child slot always-active (gHandleLinkedPropEntity.c:171-177) before the
        // unit's own base handler retires it; the sweep then frees the base through its mirrored
        // negative health (8004CE04.c:59-60 -> 8004D598.c:54).
        baseEntity.Flags &= ~LiveEntity.AlwaysActiveFlag;
        Assert.Equal(1, unit.HandleMessage(4, scene.Entities, null));
        Assert.Equal(LiveEntity.AlwaysActiveFlag, baseEntity.Flags & LiveEntity.AlwaysActiveFlag);
    }

    /// <summary>
    /// Item 2: <c>gInitType11Entity.c:181-183</c> starts the base's own track from its model's clip
    /// table and message 6 runs <c>gAdvanceAnimTrack</c> + <c>gSetModelFrame</c> on it
    /// (<c>8002DEA8.c:91-96</c>). A base model that carries clips used to be refused outright, so
    /// the step could never run. No shipped base model animates (every CONFT type-8 base is Cobj 21,
    /// static), so shipped record 21 is re-authored with the animated Cobj 49 as its second model and
    /// spawned through the production Csac spawner. Removing the step leaves <c>Elapsed</c> at 0.
    /// </summary>
    [ConftFact]
    public void ConftType8Turret_AnimatedBaseModel_RunsItsOwnAnimationStepOnMessage6()
    {
        var scene = new LevelScene(Mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        var shipped = MissionEntities.Parse(File.ReadAllBytes(Mission)).Single(r => r.Id == 21 && r.Type == 8);
        Assert.Equal(20, shipped.Model());                     // the gun
        Assert.Equal(21, shipped.Model(1));                    // the type-11 base
        Assert.Empty(scene.ModelById(21)!.AnimationClips);     // the shipped base is static
        Assert.NotEmpty(scene.ModelById(49)!.AnimationClips);  // eleven frames, one clip

        var record = shipped with
        {
            Id = 0x1F24,
            Resources = new[] { new ResourceReference("Cobj", 20), new ResourceReference("Cobj", 49) },
        };
        var unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(record)!, 1));
        Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        var baseEntity = Assert.IsType<CsacLinkedBaseEntity>(unit.LinkedBase);
        Assert.Same(scene.ModelById(49), baseEntity.Model);
        var anim = Assert.IsType<UnitAnimation>(baseEntity.Animation);
        Assert.True(anim.IsAnimated);

        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (unit.X, unit.Y, unit.Z);
        int elapsed = anim.Track.Elapsed;
        int frames = baseEntity.Message6Count;
        StepFrame(scene);
        Assert.Equal(frames + 1, baseEntity.Message6Count);
        Assert.Equal(elapsed + RetailClock.LocomotionTicks, anim.Track.Elapsed);   // 8002DEA8.c:91-96
    }

    /// <summary>
    /// Item 2, Cact path: the same <c>gInitType11Entity.c:181-183</c> track start and the
    /// <c>8002DEA8.c:91-96</c> message-6 step on the <c>Cact</c> type-11 base
    /// (<see cref="LinkedPropBaseEntity"/>), which used to be refused by
    /// <see cref="LinkedPropPlacement.Create"/> and had no step at all. No shipped <c>Cact</c>
    /// kind-8/33/36 base model animates (every M1A1/M4A1/M3B/OV/LAX1 base Cobj is static), so
    /// shipped CW/M4A1 record 162 (kind 8, base Cobj 51) is re-authored with the animated Cobj 49 as
    /// its second model and loaded through the production <see cref="CactLinkedPropLoader"/>, which
    /// also spawns the base into <see cref="EntityWorld"/>. Removing the step leaves
    /// <c>Elapsed</c> at 0, restoring the refusal leaves no entity at all.
    /// </summary>
    [MissionFact(M4A1)]
    public void ShippedM4A1Record162_AnimatedBaseModel_RunsItsOwnAnimationStepOnMessage6()
    {
        string mission = RetailMissions.Find(M4A1)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();
        var shipped = MissionEntities.Parse(File.ReadAllBytes(mission))
            .Single(r => r.Id == 162 && r.Type == 8 && r.Container == EntityContainer.Cact);
        int baseId = shipped.Model(1);
        Assert.Equal(51, baseId);                              // the type-11 base
        Assert.Empty(scene.ModelById(baseId)!.AnimationClips);  // the shipped base is static
        Assert.NotEmpty(scene.ModelById(49)!.AnimationClips);   // twelve frames, one clip

        var record = shipped with
        {
            Id = 0x1F42,
            Resources = shipped.Resources
                .Select(r => r.Type == "Cobj" && r.Id == baseId ? new ResourceReference("Cobj", 49) : r)
                .ToArray(),
        };
        var loaded = Assert.Single(CactLinkedPropLoader.LoadFromRecords(
            new[] { record }, scene.Entities!, scene.ObjectRegistry, scene.ModelById,
            (x, z, rank) => LevelGround.PlacementHeight(scene.Map, x, z, rank) ?? 0,
            scene.ArmyAttackWorld?.Table, scene.ArmyAttackWorld,
            scene.CsacSpawner!.AnimationClips, scene.CsacSpawner.Random.Next));
        var baseEntity = Assert.IsType<LinkedPropBaseEntity>(loaded.BaseEntity);
        Assert.Same(scene.ModelById(49), baseEntity.Model);
        var anim = Assert.IsType<UnitAnimation>(baseEntity.Animation);
        Assert.True(anim.IsAnimated);

        scene.AttachWalker(new MechBody { X = loaded.X + 3000, Y = loaded.Y, Z = loaded.Z, Form = 0 });
        int elapsed = anim.Track.Elapsed;
        int frames = baseEntity.Message6Count;
        StepFrame(scene);
        Assert.Equal(frames + 1, baseEntity.Message6Count);
        Assert.Equal(elapsed + RetailClock.LocomotionTicks, anim.Track.Elapsed);   // 8002DEA8.c:91-96
    }

    /// <summary>
    /// Item 3: <c>gTransformPartVertex.c:86</c> indexes <c>model-&gt;parts[part]</c> - byte
    /// <c>part</c> of the 4DGI word at model +0x30 - with no bounds check, so an out-of-range part-1
    /// index makes retail transform an undefined vertex out of adjacent memory. The port used to
    /// substitute the part-0 index, which silently places the kind-33 child on a defined vertex
    /// retail never uses; it now refuses the record. Deviation, labelled in
    /// <see cref="LinkedPropPlacement"/>: the shifted read cannot be reproduced. The doctored copy
    /// keeps the part-0 index valid, so only the part-1 index differs.
    /// </summary>
    [MissionFact(M1A1)]
    public void Kind33Record_WithOutOfRangePart1Index_IsRejectedInsteadOfFallingBackToPart0()
    {
        string mission = RetailMissions.Find(M1A1)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();
        var shipped = MissionEntities.Parse(File.ReadAllBytes(mission))
            .Single(r => r.Id == 128 && r.Type == 33 && r.Container == EntityContainer.Cact);
        int baseId = shipped.Model(1);
        var baseModel = Assert.IsType<Model>(scene.ModelById(baseId));
        int part0 = (byte)baseModel.Header[9];
        int part1 = (byte)(baseModel.Header[9] >> 8);
        Assert.True(part0 < baseModel.Vertices[1].Count);
        Assert.True(part1 < baseModel.Vertices[1].Count);

        IReadOnlyList<CactLinkedPropEntity> Load(Func<int, Model?> resolve) =>
            CactLinkedPropLoader.LoadFromRecords(
                new[] { shipped }, scene.Entities!, scene.ObjectRegistry, resolve,
                (x, z, rank) => LevelGround.PlacementHeight(scene.Map, x, z, rank) ?? 0,
                scene.ArmyAttackWorld?.Table, scene.ArmyAttackWorld,
                scene.CsacSpawner!.AnimationClips, scene.CsacSpawner.Random.Next);

        // Control: the shipped model loads the record with its child.
        var control = Assert.Single(Load(scene.ModelById));
        Assert.NotNull(control.Placement.Child);

        // The same record with only the part-1 index of the base model pushed out of range.
        var doctored = DoctorPart1(baseModel, part0, 0x40);
        Assert.Empty(Load(id => id == baseId ? doctored : scene.ModelById(id)));
    }

    /// <summary>A copy of <paramref name="source"/> whose 4DGI part-1 byte is <paramref name="part1"/>.</summary>
    private static Model DoctorPart1(Model source, int part0, int part1)
    {
        var copy = new Model { Id = source.Id, RecordOffset = source.RecordOffset };
        copy.Header = (uint[])source.Header.Clone();
        copy.Header[9] = (copy.Header[9] & 0xFFFFFF00u) | (uint)((part1 << 8) | part0);
        foreach (var kv in source.Vertices) copy.Vertices[kv.Key] = kv.Value;
        foreach (var kv in source.Normals) copy.Normals[kv.Key] = kv.Value;
        return copy;
    }

    /// <summary>
    /// Item 1: the type-11 base a kinds 8/33/36 prop spawns at <c>obj +0x104</c> is a live entity of
    /// its own - <c>gSpawnQueuedEntity</c> with the <c>gHandleType11EntityMessages</c> handler
    /// (<c>gInitObjectFromDef.c:297</c>), the <c>+0xB4</c> back-link (<c>:298</c>), the
    /// <c>0x200000 | 0x800000</c> flag pair (<c>:299-300</c>) and the <c>gInitType11Entity.c:141</c>
    /// write. Shipped CW/M1A1 <c>Cact</c> record 32 (kind 8, base Cobj 18, flags 0x40, health 150)
    /// loads through the scene's own loader: the base answers the frame's message 6
    /// (<c>8002DEA8.c:91-96</c>), takes a projectile contact of its own through the pair loop of
    /// <see cref="LevelScene.DeliverShotContact"/> (800623FC.c) and forwards the hit to the parent
    /// (<c>8002DEA8.c:84-90</c>), which applies it and mirrors flag/health back onto the child slot
    /// (<c>gHandleLinkedPropEntity.c:150-169</c>). As a pose the base had no message traffic and no
    /// collision at all, so every assertion below fails without the entity.
    /// </summary>
    [MissionFact(M1A1)]
    public void ShippedM1A1Record32_Type11BaseIsItsOwnEntity_TakesMessageTrafficAndForwardsHits()
    {
        string mission = RetailMissions.Find(M1A1)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();
        var parent = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == 32);
        var baseEntity = Assert.IsType<LinkedPropBaseEntity>(parent.BaseEntity);

        // gInitObjectFromDef.c:285 (def.state = st) and :295-300: the base is built from the same
        // record, so it carries the second Cobj, the same +0x92/+0x93 seed and the +0xB4 link.
        Assert.Null(parent.Child);                            // kind 8 spawns no second child
        Assert.Same(scene.ModelById(18), baseEntity.Model);
        Assert.Same(parent, baseEntity.Parent);
        Assert.Equal(parent.ModelUvOffset, baseEntity.ModelUvOffset);
        Assert.Equal(0x11u, baseEntity.Flags & 0x11u);         // gInitType11Entity.c:141
        Assert.Equal(0x200000u, baseEntity.Flags & 0x200000u); // gInitObjectFromDef.c:299
        Assert.Equal(0x800000u, baseEntity.Flags & 0x800000u); // :300
        Assert.Equal(0x800000u, parent.Flags & 0x800000u);     // :301
        Assert.Equal(0u, parent.Flags & LiveEntity.IgnoreHitsFlag);
        Assert.Equal(150, baseEntity.Health);                 // 8002A5F4.c:130, same record
        Assert.NotEqual(parent.RuntimeId, baseEntity.RuntimeId);
        Assert.Equal(0, baseEntity.Message6Count);

        // In the prop's active range and clear of its hull: the player's companion (gInitPlayerUnit.c:205)
        // would otherwise add its own contact damage to the shot's. Here the retail pair test misses both
        // props for the player and for the companion.
        scene.AttachWalker(new MechBody { X = parent.X + 0x6000, Y = parent.Y, Z = parent.Z, Form = 0 });
        var player = scene.PlayerUnit!;
        var companion = Assert.IsType<PlayerCompanionEntity>(player.ChildDC);
        var contacts = new List<(LiveEntity Receiver, LiveEntity Partner)>();
        scene.WalkerWorld!.Candidates.HitTrace = (receiver, partner, _) =>
        {
            bool ofPlayer = receiver == player || receiver == companion || partner == player || partner == companion;
            bool ofProp = receiver == parent || receiver == baseEntity || partner == parent || partner == baseEntity;
            if (ofPlayer && ofProp) contacts.Add((receiver, partner));
        };
        StepFrame(scene);
        scene.WalkerWorld.Candidates.HitTrace = null;
        Assert.Empty(contacts);
        Assert.Equal(1, baseEntity.Message6Count);            // the frame broadcast reaches it
        Assert.Equal(1, parent.Message6Count);

        // A projectile contact of its own: the base answers message 10 with 1 (its +0xB4 is the
        // parent, not the payload, gHandleType11EntityMessages.c:70-78), so the pair proceeds and
        // message 11 forwards to the parent's gHandleLinkedPropEntity (:84-90).
        Assert.Equal(1, baseEntity.HandleMessage(10, scene.Entities, new object()));
        // The C compares the payload against the parent's own +0x100 (8002DEA8.c:75-77), which a
        // kind-8 prop leaves at 0, so a null payload answers 0 like the parent's slot would.
        Assert.Equal(0, baseEntity.HandleMessage(10, scene.Entities, null));
        var coord = Assert.IsType<CollisionCoord>(baseEntity.PairCoord);
        var shot = new ProjectileContact(0x1F, 25, 0, coord.X, coord.Z, coord.Y);
        LevelScene.DeliverShotContact(scene.Entities, shot, coord);
        Assert.True(shot.Health < 0, "the pair loop never reached the base");
        Assert.Equal(125, parent.Health);                     // 8002AA1C.c:102-103 on the prop
        Assert.Equal(parent.Health, baseEntity.Health);       // :160 obj->unk104->unk1C = obj->unk1C
        Assert.Equal(LiveEntity.DamagedFlag, baseEntity.Flags & LiveEntity.DamagedFlag);

        // Message 9 is swallowed while the +0xB4 link is set (8002DEA8.c:79-83): the base never runs
        // its own countdown, and the parent's word is untouched.
        Assert.Equal(0, baseEntity.HandleMessage(9, scene.Entities, new AreaHit(0, null, 10)));
        Assert.Equal(125, parent.Health);

        // Message 4 marks the child slot always-active before the base handler retires the prop
        // (gHandleLinkedPropEntity.c:171-177 then gEntityBaseHandler case 4).
        baseEntity.Flags &= ~LiveEntity.AlwaysActiveFlag;
        Assert.Equal(1, parent.HandleMessage(4, scene.Entities, null));
        Assert.Equal(LiveEntity.AlwaysActiveFlag, baseEntity.Flags & LiveEntity.AlwaysActiveFlag);
    }

    /// <summary>
    /// Item 2: <c>gSpawnQueuedEntity</c> assigns the parent's id before it runs the message-2 init
    /// and appends the parent only afterwards (<c>8004D444.c:57-59</c>), and that init spawns the
    /// base (<c>gInitObjectFromDef.c:297</c>) and the kind-33 child (<c>:312</c>) in that order.
    /// Shipped CW/M1A1 kind-33 record 128 therefore takes id N for the prop, N+1 for the base and
    /// N+2 for the child while D_8009FA40 holds base, child, parent; the old loader registered the
    /// parent first and the child second, so both the ids and the three list positions differ.
    /// </summary>
    [MissionFact(M1A1)]
    public void ShippedM1A1Record128_Kind33Family_IdsAndListOrderFollowSpawnQueuedEntity()
    {
        string mission = RetailMissions.Find(M1A1)!;
        var scene = new LevelScene(mission);
        scene.EnableObjectives();
        var units = scene.Entities!.Units;
        var parent = units.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == 128);
        var baseEntity = Assert.IsType<LinkedPropBaseEntity>(parent.BaseEntity);
        var child = Assert.IsType<CactLinkedPropChildEntity>(parent.Child);

        // ids: the parent first (:57), then the two entities its init spawns (:58). Ten M1A1
        // class-5 records precede 128 in the archive: seven type-20 carriers (196, 271, 43, 50,
        // 144, 145, 147) take two ids each (parent + kind-0x15 child, gSetupMountedTurretCarrier.c:76)
        // and three type-26 records (274, 142, 143) take one, i.e. 17 ids from 52, so the family
        // moves to 69..71 (todo 253).
        Assert.Equal(69, parent.RuntimeId);
        Assert.Equal(70, baseEntity.RuntimeId);
        Assert.Equal(71, child.RuntimeId);
        Assert.Same(baseEntity, child.LinkedBase);            // gInitObjectFromDef.c:316

        // D_8009FA40: the children are linked in first, the parent last (:59).
        int parentIndex = units.ToList().IndexOf(parent);
        Assert.True(parentIndex >= 2);
        Assert.Same(baseEntity, units[parentIndex - 2]);
        Assert.Same(child, units[parentIndex - 1]);
        // Between records the walk keeps archive order: the kind-33 record 129 family follows 128.
        var next = units.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == 129);
        Assert.Equal(parent.RuntimeId + 3, next.RuntimeId);
        Assert.Equal(next.RuntimeId + 1, next.BaseEntity!.RuntimeId);
        Assert.Same(next.BaseEntity, units[units.ToList().IndexOf(next) - 2]);
    }

    /// <summary>
    /// Item 8: <c>gUpdatePropTick.c:206</c> compares
    /// <c>gVectorLength3D(delta) - (target-&gt;radius + self-&gt;radius) &lt; (self-&gt;range &lt;&lt; 4)</c>,
    /// so both <c>obj +0x68</c> radii widen the limit. Shipped CW/M4A1 <c>Cact</c> record 162
    /// (steering, gun Cobj 50) is re-authored to the search flags of the todo-77 vectors
    /// (<c>+0x40 = 0x04</c>, <c>+0x35 = 1</c> the entity-type class, <c>+0x36 = 1</c> the walker) and
    /// loaded through the production <see cref="CactLinkedPropLoader"/>. The walker - the
    /// <see cref="PlayerTarget"/> view of LevelSceneArmy whose <c>obj +0x68</c> is
    /// <see cref="LevelScene.PlayerCollisionRadius"/> - first stands inside <c>range &lt;&lt; 4</c> so
    /// the 1500-tick search acquires it, then just past that range but inside
    /// <c>range &lt;&lt; 4 + radii</c>: with both radii the cached pair stays aimed at the walker, while
    /// the plain vector length of the old port falls back to the authored heading.
    /// </summary>
    [MissionFact(M4A1)]
    public void ShippedM4A1Record162_SearchTargetJustPastRange_StaysAimedThroughBothRadiusWords()
    {
        string mission = RetailMissions.Find(M4A1)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();
        var shipped = MissionEntities.Parse(File.ReadAllBytes(mission))
            .Single(r => r.Id == 162 && r.Type == 8 && r.Container == EntityContainer.Cact);
        byte[] src = (byte[])shipped.Source.Clone();
        src[0x40] = 0x04;                                     // steering only
        src[0x35] = 1;                                        // +0xDE mode: entity-type search
        src[0x36] = 1;                                        // +0xDC kind: class value 1 = the walker
        var loaded = Assert.Single(CactLinkedPropLoader.LoadFromRecords(
            new[] { shipped with { Id = 0x1F41, Source = src } },
            scene.Entities!, scene.ObjectRegistry, scene.ModelById,
            (x, z, rank) => LevelGround.PlacementHeight(scene.Map, x, z, rank) ?? 0,
            scene.ArmyAttackWorld?.Table, scene.ArmyAttackWorld,
            scene.CsacSpawner!.AnimationClips, scene.CsacSpawner.Random.Next));
        var prop = loaded.Placement;
        var guns = scene.ModelById(shipped.Model())!;
        Assert.Equal(1, prop.Mode);
        Assert.Equal(1, prop.Kind);
        Assert.Equal(1, prop.PropFlags & 1);

        // The two obj +0x68 words of the C, from the model tables rather than from the port.
        int ownRadius = guns.FrameBounds[0][6] << 4;
        int range = prop.Range << 4;
        int radiusSum = ownRadius + scene.PlayerCollisionRadius;
        Assert.True(scene.PlayerCollisionRadius > 0, "the walker carries no obj +0x68 radius");
        Assert.True(radiusSum > 8000, $"the two radii do not leave a window (sum={radiusSum})");
        Assert.True(prop.Speed > 0);

        // Aim straight along x; the authored heading must differ from that aim for the fallback to
        // be visible.
        int sign = (prop.Heading & 0xFFF) == 0x400 ? -1 : 1;
        int aim = sign > 0 ? 0x400 : 0xC00;
        void PlaceWalker(int distance) => scene.AttachWalker(new MechBody
        {
            X = prop.ReferenceVertex.X + sign * distance,
            Y = prop.ReferenceVertex.Y,
            Z = prop.ReferenceVertex.Z,
            Form = 0,
        });
        static int Distance(int from, int to)
        {
            int diff = (from - to) & 0xFFF;
            return diff > 0x800 ? 0xFFF - diff : diff;
        }

        // Phase 1: inside range << 4, so the search of :195 acquires the walker.
        PlaceWalker(range - radiusSum);
        for (int i = 0; i < 400; i++) StepFrame(scene);
        var found = Assert.IsType<EnemyEntity>(prop.Found);
        Assert.Equal(found.Id, prop.FoundId);
        Assert.True(Distance(prop.Yaw, aim) <= 0x40, $"not aimed (yaw={prop.Yaw:X}, aim={aim:X})");
        int foundId = found.Id;

        // Let the running 1500-tick window reload (:196) so the frames below cannot re-acquire: the
        // walker stands outside range << 4 from here on, and a fresh search would drop the pair.
        for (int i = 0; i < 250 && prop.Timer < 1400; i++) StepFrame(scene);
        Assert.True(prop.Timer >= 1400, $"the search timer is {prop.Timer}");

        // Phase 2: past range << 4 but inside range << 4 + radii, and far enough out that only the
        // sum of BOTH radii reaches it (the larger one alone does not). The C keeps the pair because
        // length - (target->radius + self->radius) is still below the range.
        int longest = Math.Max(ownRadius, scene.PlayerCollisionRadius);
        int shortest = Math.Min(ownRadius, scene.PlayerCollisionRadius);
        Assert.True(shortest > 0, "one of the two obj +0x68 radii is zero");
        PlaceWalker(range + longest + shortest / 2);
        for (int i = 0; i < 150; i++) StepFrame(scene);
        Assert.Same(found, prop.Found);
        Assert.Equal(foundId, prop.FoundId);
        Assert.True(Distance(prop.Yaw, aim) <= 0x40,
            $"the radius term is missing: yaw={prop.Yaw:X} left the aim {aim:X} for the heading {prop.Heading:X}");
    }

    /// <summary>
    /// Item 8, type-8 twin: the Csac turret runs the same <c>gUpdatePropTick.c:206</c> limit through
    /// <see cref="LinkedTurretPlacement.Tick"/>, with the unit's own <c>obj +0x68</c> as
    /// <c>self-&gt;radius</c> (<see cref="SpawnedCsacUnit.CollisionCoordOf"/>) and the candidate's as
    /// <c>target-&gt;radius</c>. Shipped CONFT record 18 (attack key 3, gun Cobj 20) is re-authored to
    /// the search flags (<c>+0x40 = 0x04</c>, <c>+0x35 = 1</c>, <c>+0x36 = 1</c>, <c>+0x3E = 0x2000</c>)
    /// and spawned through the production <see cref="CsacUnitSpawner"/>. The walker is acquired
    /// inside <c>range &lt;&lt; 4</c> and then stands just past it, inside
    /// <c>range &lt;&lt; 4 + radii</c>.
    /// </summary>
    [ConftFact]
    public void ConftType8Turret_SearchTargetJustPastRange_StaysAimedThroughBothRadiusWords()
    {
        var scene = new LevelScene(Mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        scene.EnableFiring();
        var spawner = scene.CsacSpawner!;
        var records = MissionEntities.Parse(File.ReadAllBytes(RetailMissions.Find("PA/CONFT.MIS")!));
        var shipped = records.Single(r => r.Container == EntityContainer.Csac && r.Id == 18 && r.Type == 8);
        byte[] src = (byte[])shipped.Source.Clone();
        src[0x40] = 0x04;                                     // steering only
        src[0x35] = 1;                                        // +0xDE mode: entity-type search
        src[0x36] = 1;                                        // +0xDC kind: class value 1 = the walker
        src[0x3E] = 0x00;                                     // +0xEA range 0x2000 -> 0x20000
        src[0x3F] = 0x20;
        var record = shipped with
        {
            Id = 0x1F42,
            Source = src,
            Resources = shipped.Resources.Select(r => r.Type == "Cobj" ? r : r).ToArray(),
        };
        var unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(record)!, 1));
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        Assert.Equal(1, linked.Mode);
        Assert.Equal(1, linked.Kind);
        Assert.Equal(1, linked.PropFlags & 1);
        Assert.Equal(0x2000, linked.Range);
        var model = Assert.IsType<Model>(unit.Model);

        // The two obj +0x68 words of the C, from the model tables rather than from the port.
        int ownRadius = CollisionCoord.FromFrameBounds(0, 0, 0, model.FrameBounds).Radius;
        int range = linked.Range << 4;
        int radiusSum = ownRadius + scene.PlayerCollisionRadius;
        Assert.True(scene.PlayerCollisionRadius > 0, "the walker carries no obj +0x68 radius");
        Assert.True(radiusSum > 8000, $"the two radii do not leave a window (sum={radiusSum})");
        Assert.True(linked.Speed > 0);

        int sign = (linked.Heading & 0xFFF) == 0x400 ? -1 : 1;
        int aim = sign > 0 ? 0x400 : 0xC00;
        void PlaceWalker(int distance) => scene.AttachWalker(new MechBody
        {
            X = linked.ReferenceVertex.X + sign * distance,
            Y = linked.ReferenceVertex.Y,
            Z = linked.ReferenceVertex.Z,
            Form = 0,
        });
        static int Distance(int from, int to)
        {
            int diff = (from - to) & 0xFFF;
            return diff > 0x800 ? 0xFFF - diff : diff;
        }

        PlaceWalker(range - radiusSum);
        for (int i = 0; i < 400; i++) StepFrame(scene);
        var found = Assert.IsType<EnemyEntity>(linked.Found);
        Assert.Equal(found.Id, linked.FoundId);
        Assert.True(Distance(linked.Yaw, aim) <= 0x40, $"not aimed (yaw={linked.Yaw:X}, aim={aim:X})");

        for (int i = 0; i < 250 && linked.Timer < 1400; i++) StepFrame(scene);
        Assert.True(linked.Timer >= 1400, $"the search timer is {linked.Timer}");

        // Past range << 4 but inside range << 4 + radii, and far enough out that only the sum of
        // BOTH radii reaches it.
        int longest = Math.Max(ownRadius, scene.PlayerCollisionRadius);
        int shortest = Math.Min(ownRadius, scene.PlayerCollisionRadius);
        Assert.True(shortest > 0, "one of the two obj +0x68 radii is zero");
        PlaceWalker(range + longest + shortest / 2);
        for (int i = 0; i < 150; i++) StepFrame(scene);
        Assert.Same(found, linked.Found);
        Assert.True(Distance(linked.Yaw, aim) <= 0x40,
            $"the radius term is missing: yaw={linked.Yaw:X} left the aim {aim:X} for the heading {linked.Heading:X}");
    }

    /// <summary>
    /// Item 8 residual, drone producer: <c>SyncArmySkyCaptainCandidate</c>
    /// (<c>LevelSceneArmy.cs</c>) publishes the type-0x25 point at <c>obj +0x5C</c> as the
    /// candidate's <c>Vec5C</c> and its model-instance <c>obj +0x68</c> as <c>Radius68</c>, the
    /// <c>target-&gt;radius</c> of the <c>gUpdatePropTick.c:206</c> limit. Both item-8 regressions
    /// used the walker view, so that producer was covered by construction only. Shipped CONFT
    /// record 18 is re-authored to a filter-1 search for the drone's dispatch type (<c>+0x35 = 1</c>,
    /// <c>+0x36 = 0x25</c>) with range 0x2000 and spawned through the production
    /// <see cref="CsacUnitSpawner"/>; the drone is pinned so that its published <c>+0x5C</c> centre
    /// first stands inside <c>range &lt;&lt; 4</c> (acquired), then just past it but inside
    /// <c>range &lt;&lt; 4 + (self-&gt;radius + target-&gt;radius)</c>. With the drone's word the
    /// turret keeps aiming at it; zeroing the producer drops the aim back to the authored heading.
    /// </summary>
    [ConftFact]
    public void ConftType8Turret_SearchTargetJustPastRange_StaysAimedThroughTheDroneRadius()
    {
        var scene = new LevelScene(Mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        scene.EnableFiring();
        var spawner = scene.CsacSpawner!;
        var records = MissionEntities.Parse(File.ReadAllBytes(RetailMissions.Find("PA/CONFT.MIS")!));
        var shipped = records.Single(r => r.Container == EntityContainer.Csac && r.Id == 18 && r.Type == 8);
        byte[] src = (byte[])shipped.Source.Clone();
        src[0x40] = 0x04;                                     // steering only
        src[0x35] = 1;                                        // +0xDE filter 1: the candidate's +0x16
        src[0x36] = 0x25;                                     // +0xDC value: the type-0x25 Captain
        src[0x37] = 0x00;
        src[0x3E] = 0x00;                                     // +0xEA range 0x2000 -> 0x20000
        src[0x3F] = 0x20;
        var unit = Assert.IsType<SpawnedCsacUnit>(
            spawner.TrySpawn(spawner.Register(shipped with { Id = 0x1F43, Source = src })!, 1));
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        Assert.Equal(1, linked.Mode);
        Assert.Equal(0x25, linked.Kind);
        Assert.Equal(0x2000, linked.Range);
        var gun = Assert.IsType<Model>(unit.Model);
        int ownRadius = CollisionCoord.FromFrameBounds(0, 0, 0, gun.FrameBounds).Radius;
        Assert.True(ownRadius > 0, "the turret carries no obj +0x68 radius");

        var captain = scene.SkyCaptain!;
        var drone = captain.Drone!;
        var captainTarget = Assert.IsType<SkyCaptainTarget>(captain.Target);
        Assert.True(captain.Visible);
        Assert.Equal(SkyCaptainSystem.SkyCaptainType, captain.Record!.Type);
        int droneId = captain.Record.Id;
        // The candidate survives the seeker's exclusion words of 8004E80C.c:115-121.
        Assert.Equal(0u, drone.Body.Flags24 & 1u);
        int range = linked.Range << 4;

        // The player walker drives the per-frame candidate publish (SyncArmyPlayerTarget); it stands
        // far outside the search box, so the filter-1 class test never sees it.
        scene.AttachWalker(new MechBody
        {
            X = linked.ReferenceVertex.X + 8 * range, Y = linked.ReferenceVertex.Y,
            Z = linked.ReferenceVertex.Z, Form = 0,
        });

        // Body +0x50 -> published +0x5C offset of the drone (its basis and tracked frame rotate the
        // 3DBB centre), measured on the frame that just ran so the next frame's publish lands the
        // centre where this test wants it.
        (int X, int Y, int Z) offset = (0, 0, 0);
        void PinDrone(int distance)
        {
            var from = linked.ReferenceVertex;
            drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = from.X + distance - offset.X;
            drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = from.Y - offset.Y;
            drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = from.Z - offset.Z;
        }
        void Measure()
        {
            var centre = Assert.IsType<CollisionCoord>(captainTarget.PairCoord);
            offset = (centre.X - drone.Body.Pos[0], centre.Y - drone.Body.Pos[1],
                centre.Z - drone.Body.Pos[2]);
        }
        static int Distance(int from, int to)
        {
            int diff = (from - to) & 0xFFF;
            return diff > 0x800 ? 0xFFF - diff : diff;
        }

        // Phase 1: the published centre stands inside range << 4, so :195 acquires the drone. The
        // authored heading is half a turn from that aim, so the rate-limited rotation of :235-291
        // carries the yaw the long way round before it settles (dt * speed = 88 per frame).
        for (int i = 0; i < 30; i++)
        {
            PinDrone(range / 2);
            StepFrame(scene);
            Measure();
        }
        var found = Assert.IsType<EnemyEntity>(linked.Found);
        Assert.Equal(droneId, found.Id);
        Assert.Equal(droneId, linked.FoundId);
        int droneRadius = found.Radius68;
        Assert.Equal(SkyCaptainSystem.SkyCaptainType, found.Mode16);   // the filter-1 class value
        int aim = 0x400;                                              // the drone stands along +x
        Assert.True(Distance(linked.Yaw, aim) <= 0x40,
            $"not aimed (yaw={linked.Yaw:X}, aim={aim:X})");

        // Past range << 4 but inside range << 4 + both radii, out far enough that only their sum
        // reaches it; the window it stands in is far shorter than the 1500-tick reload, so no fresh
        // search can replace the pair.
        int longest = Math.Max(ownRadius, droneRadius);
        int shortest = Math.Min(ownRadius, droneRadius);
        Assert.True(longest < range / 4, $"the radii do not leave a window (longest={longest})");
        for (int i = 0; i < 20; i++)
        {
            PinDrone(range + longest + shortest / 2);
            StepFrame(scene);
            Measure();
        }
        Assert.True(linked.Timer > 0, $"the search re-armed (timer={linked.Timer})");
        Assert.Same(found, linked.Found);
        Assert.Equal(droneId, linked.FoundId);
        Assert.True(Distance(linked.Yaw, aim) <= 0x40,
            $"the drone radius term is missing: yaw={linked.Yaw:X} left the aim {aim:X} " +
            $"for the heading {linked.Heading:X} (drone radius={droneRadius}, own radius={ownRadius})");
        // The word the limit above consumed is the drone's own obj +0x68, not a zero.
        Assert.True(droneRadius > 0, "the drone candidate carries no obj +0x68 radius");
    }
}
