using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 58 regression: the linked type-8 turret of a shipped CONFT definition acquires its target
/// through the real retail path - the obj +0xA0 attack slot initialized from the tACT descriptor at
/// +0x24 (asm 0x8002CA44-0x8002CA4C) and stepped before steering on every message 6
/// (asm 0x8002CC84-0x8002CC94), whose acquisition writes the target pair at slot +0x18/+0x1C =
/// obj +0xB8/+0xBC (asm 0x80060208/0x80060214) - and then turns towards that live target over
/// multiple ticks (SpawnedCsacUnit.StepRetailMover -> LinkedTurretPlacement.Tick ->
/// LevelScene.FillUnitBasis/Render). The per-tick turret basis agrees with values derived
/// independently from the PS1 source (gUpdatePropTick.c:181-291, gInitObjectFromDef.c:357-397,
/// gBuildRotationMatrix.c, func_80010750/func_80010234). The test never assigns Target/TargetId
/// itself; the pair is only ever written by EnemyAttackScheduler. Every frame is driven through
/// LevelScene.AdvanceSoloFrame - the entry point the menu path uses (tools/FcMainMenu/MenuFlow.cs:468)
/// - and each tick is compared against the target position that was valid when the attack scheduler
/// ran inside that frame's message 6, not against the post-frame position.
/// </summary>
public class LinkedTurretTrackingTests
{
    private static LevelScene SpawnConftScene(out CsacUnitSpawner spawner, params int[] recordIds)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        spawner = scene.CsacSpawner!;
        foreach (int id in recordIds)
            Assert.True(spawner.ApplyCommandById(id, CsacUnitSpawner.CommandQueueBurst, 1));
        AdvanceOneSoloFrame(scene); // drain: the burst spawns the units
        return scene;
    }

    private static SpawnedCsacUnit Unit(CsacUnitSpawner spawner, int recordId) =>
        Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == recordId));

    /// <summary>Reads the acquired pair exactly as the turret tick validated it this frame.</summary>
    private static (bool Valid, int X, int Y, int Z) AcquiredTarget(LinkedTurretPlacement linked)
    {
        var t = linked.Target;
        bool valid = t is not null && linked.TargetId == t.Id;
        return (valid, t?.X ?? 0, t?.Y ?? 0, t?.Z ?? 0);
    }

    /// <summary>
    /// One frame of the running game through <see cref="LevelScene.AdvanceSoloFrame"/> - the entry
    /// point the menu path drives (tools/FcMainMenu/MenuFlow.cs:468) - with the frame delta the solo
    /// path carries: gFrameDelta = 8 clock ticks, which func_800588D4 turns into one locomotion
    /// substep (steps = 8 / 8 = 1). The scene owns the retail phase order (800271A4.c:177-217):
    /// cull, queued commands, player-target publish, message 6 (the scheduler step + turret tick),
    /// map zones, deferred updates, entity world tick, spawners and the sweep.
    /// </summary>
    private static void AdvanceOneSoloFrame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

    /// <summary>
    /// The acquired target pair as it stood when the attack scheduler ran inside the frame's
    /// message 6 (asm 0x8002CC84-0x8002CC94). On the solo path the candidate views are republished
    /// later in the same frame - the Sky Captain drone moves in its own message-6 arm, which runs
    /// after the army handlers, and the next player-target sync republishes its +0x5C - so reading
    /// <see cref="LinkedTurretPlacement.Target"/> after <see cref="LevelScene.AdvanceSoloFrame"/>
    /// returns the post-move position the turret never aimed at. The hook installed here runs in the
    /// unit's message handler, directly after StepRetailMover stepped the scheduler slot and the
    /// turret, so it records the exact +0x5C vector both consumed.
    /// </summary>
    private sealed class SchedulerTimeTarget
    {
        public bool Valid;
        public int Id, X, Y, Z;

        public static SchedulerTimeTarget Install(SpawnedCsacUnit unit, LinkedTurretPlacement linked)
        {
            var capture = new SchedulerTimeTarget();
            unit.MessageHandler = (_, message, _, _) =>
            {
                if (message == LiveObjectRegistry.MessageFrameTick)
                {
                    var (valid, x, y, z) = AcquiredTarget(linked);
                    capture.Valid = valid;
                    capture.Id = linked.Target?.Id ?? 0;
                    capture.X = x;
                    capture.Y = y;
                    capture.Z = z;
                }
                return 0;
            };
            return capture;
        }
    }

    /// <summary>
    /// A production scene with the shipped CONFT type-8 definitions 18/21 (class-1 search) and 26
    /// (class-2 search) acquires a live target through the production tick - the player walker for
    /// 18/21, the Sky Captain drone for 26 - and turns towards it over multiple ticks; every
    /// per-tick basis matches the independently derived PS1 result, the base pose and the
    /// attachment translation are unchanged, and the rendered frame uses the tracked basis.
    /// </summary>
    [ConftFact]
    public void ConftType8Turret_AcquiresLiveTargetThroughScheduler_TracksOverMultipleTicks_MatchingPs1()
    {
        var scene = SpawnConftScene(out var spawner, 18, 21, 26);
        var unit = Unit(spawner, 18);
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        var record = unit.SourceSlot.Record;

        // PS1 assignment fields of the shipped definitions (gInitObjectFromDef.c:357-378):
        // tACT +0x40 = 0x07 enables fixed-target tracking, pitch and steering; +0x3C = 2457
        // becomes the per-tick speed (2457*16/218)>>4 = 11; +0x38 is the authored heading.
        Assert.Equal(0x07, record.U8(0x40));
        Assert.Equal(2457, record.U16(0x3C));
        Assert.Equal(6144, record.U16(0x3E));
        Assert.Equal(0x19, linked.PropFlags);
        Assert.Equal((2457 * 16 / 218) >> 4, linked.Speed);
        Assert.Equal(11, linked.Speed);
        Assert.Equal(3072, linked.Heading);
        Assert.Equal(3072, linked.Yaw);
        Assert.Equal(0, linked.Pitch);

        // The obj +0xA0 slot was initialized at spawn from the tACT descriptor at +0x24
        // (asm 0x8002CA44-0x8002CA4C -> func_80060668): key 3, flags 0x4246, mode-3 line-of-sight
        // search, class filter 4 with value 1 (records 18/21) or 2 (record 26), range 6144.
        Assert.Equal(3, linked.Slot.Definition!.Key);
        Assert.Equal(0x4246, linked.Slot.Flags);
        Assert.Equal(3, linked.Slot.Mode07);
        Assert.Equal(4, linked.Slot.TargetClass06);
        Assert.Equal(1, linked.Slot.Value08);
        Assert.Equal(6144, linked.Slot.Range0A);
        Assert.Null(linked.Target); // the spawn cleared the +0xB8/+0xBC pair (asm 0x80060774/78)
        Assert.Equal(0, linked.TargetId);
        var unit21 = Unit(spawner, 21);
        var linked21 = Assert.IsType<LinkedTurretPlacement>(unit21.LinkedTurret);
        Assert.Equal(0x19, linked21.PropFlags);
        Assert.Equal(11, linked21.Speed);
        Assert.Equal(3072, linked21.Heading);
        Assert.Equal(1, linked21.Slot.Value08);
        var unit26 = Unit(spawner, 26);
        var linked26 = Assert.IsType<LinkedTurretPlacement>(unit26.LinkedTurret);
        Assert.Equal(2, linked26.Slot.Value08); // CONFT record 26 searches class 2
        Assert.Equal(1024, linked26.Heading);

        // Independent PS1 reference state: attachment translation, frame-0 vertex of the turret
        // model (3DBB frame 0 = obj +0x5C source), authored heading and speed.
        var attachment = (linked.TurretPose.Tx, linked.TurretPose.Ty, linked.TurretPose.Tz);
        var frame = scene.ModelById(record.Model())!.FrameBounds[0];
        Assert.True(frame.Length >= 3);
        int yaw = linked.Yaw, pitch = linked.Pitch;
        var pos = linked.ReferenceVertex;
        // obj +0x5C at spawn: frame vertex transformed by the spawn matrix (gInitObjectFromDef.c:394-397).
        Assert.Equal(Ps1.Transform(attachment, Ps1.Rotation(linked.Heading, 0, 0), frame[0], frame[1], frame[2]),
            pos);

        int[] spawnBasis = linked.TurretPose.W.ToArray();
        var basePose = linked.BasePose;
        int baseW = linked.BasePose.W.Length;

        // A live class-1 candidate inside the acquisition range (6144<<4): the player walker.
        // A live class-2 candidate: the Sky Captain drone, pinned next to record 26's turret.
        var walker = scene.Walker!;
        var drone = scene.SkyCaptain!.Drone!;
        Assert.True(scene.SkyCaptain.Visible);
        int skyId = scene.SkyCaptain.Record!.Id;
        var attachment26 = (linked26.TurretPose.Tx, linked26.TurretPose.Ty, linked26.TurretPose.Tz);
        var frame26 = scene.ModelById(unit26.SourceSlot.Record.Model())!.FrameBounds[0];
        int yaw21 = linked21.Yaw, pitch21 = linked21.Pitch;
        var pos21 = linked21.ReferenceVertex;
        var attachment21 = (linked21.TurretPose.Tx, linked21.TurretPose.Ty, linked21.TurretPose.Tz);
        int yaw26 = linked26.Yaw, pitch26 = linked26.Pitch;
        var pos26 = linked26.ReferenceVertex;
        int[] spawnBasis26 = linked26.TurretPose.W.ToArray();
        var target18 = SchedulerTimeTarget.Install(unit, linked);
        var target21 = SchedulerTimeTarget.Install(unit21, linked21);
        var target26 = SchedulerTimeTarget.Install(unit26, linked26);

        for (int tick = 1; tick <= 12; tick++)
        {
            // The targets are live entities: shift them before the frame, like a driving player
            // and a flying drone (the drone's body/strategy positions are pinned next to the
            // record-26 turret so the class-2 search has it inside the acquisition range).
            walker.X = (unit.X + unit21.X) / 2 + 20000 + (tick % 5) * 3000 + 137 * tick;
            walker.Y = unit.Y + 2000 + (tick % 5) * 400;
            walker.Z = (unit.Z + unit21.Z) / 2 + (tick % 5) * 2000 - 91 * tick;
            drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = attachment26.Tx + 28000 + 500 * tick;
            drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = attachment26.Ty + 3000 + 100 * tick;
            drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = attachment26.Tz + 19000 - 700 * tick;

            AdvanceOneSoloFrame(scene); // one solo frame: message-6 tick, dt = 8

            // The acquisition wrote the +0xB8/+0xBC pair through the scheduler (asm 0x80060208/14):
            // 18/21 found the player entity, 26 found the class-2 Sky Captain. The compared
            // positions are the ones valid when the scheduler ran, captured by the message-6 hook
            // above; the post-frame pair can carry a republished (moved) candidate +0x5C.
            bool valid18 = target18.Valid;
            int tx18 = target18.X, ty18 = target18.Y, tz18 = target18.Z;
            Assert.True(valid18, $"tick {tick}: no class-1 target");
            Assert.Equal(scene.Actor.Id, target18.Id);
            Assert.Equal(scene.Actor.Id, linked.TargetId);
            bool valid26 = target26.Valid;
            int tx26 = target26.X, ty26 = target26.Y, tz26 = target26.Z;
            Assert.True(valid26, $"tick {tick}: no class-2 target (target={linked26.Target?.Id} tid={linked26.TargetId})");
            Assert.Equal(skyId, target26.Id);
            Assert.Equal(skyId, linked26.TargetId);
            Assert.Equal(2, linked26.Slot.Target18!.Type18);
            Assert.True(target21.Valid, $"tick {tick}: 21 no target");

            int[] expected = Ps1.Tick(RetailClock.LocomotionTicks, ref yaw, ref pitch,
                linked.Heading, linked.Speed, ref pos, attachment,
                frame[0], frame[1], frame[2], valid18, tx18, ty18, tz18);

            // The production basis (what LevelScene.FillUnitBasis hands to the GTE) matches PS1.
            Assert.Equal(expected, LevelScene.UnitBasisOf(unit));
            Assert.Equal(expected, linked.TurretPose.W);
            Assert.Equal((yaw, pitch), (linked.Yaw, linked.Pitch));
            Assert.Equal(pos, linked.ReferenceVertex);
            // Attachment transform and base are untouched by the turret tick.
            Assert.Equal(attachment, (linked.TurretPose.Tx, linked.TurretPose.Ty, linked.TurretPose.Tz));
            Assert.Equal(attachment, (unit.X, unit.Y, unit.Z));
            Assert.Equal(basePose.W, linked.BasePose.W);
            Assert.Equal((basePose.Tx, basePose.Ty, basePose.Tz),
                (linked.BasePose.Tx, linked.BasePose.Ty, linked.BasePose.Tz));
            Assert.Equal(baseW, linked.BasePose.W.Length);

            // Records 21 and 26 track their own acquired targets the same way.
            bool v21 = target21.Valid;
            int x21 = target21.X, y21 = target21.Y, z21 = target21.Z;
            int[] expected21 = Ps1.Tick(RetailClock.LocomotionTicks, ref yaw21, ref pitch21,
                linked21.Heading, linked21.Speed, ref pos21, attachment21,
                frame[0], frame[1], frame[2], v21, x21, y21, z21);
            Assert.Equal(expected21, LevelScene.UnitBasisOf(unit21));
            Assert.Equal((yaw21, pitch21), (linked21.Yaw, linked21.Pitch));
            Assert.Equal(attachment21, (linked21.TurretPose.Tx, linked21.TurretPose.Ty, linked21.TurretPose.Tz));

            int[] expected26 = Ps1.Tick(RetailClock.LocomotionTicks, ref yaw26, ref pitch26,
                linked26.Heading, linked26.Speed, ref pos26, attachment26,
                frame26[0], frame26[1], frame26[2], valid26, tx26, ty26, tz26);
            Assert.Equal(expected26, LevelScene.UnitBasisOf(unit26));
            Assert.Equal((yaw26, pitch26), (linked26.Yaw, linked26.Pitch));
            Assert.Equal(attachment26, (linked26.TurretPose.Tx, linked26.TurretPose.Ty, linked26.TurretPose.Tz));
        }

        // The render path consumes the tracked basis: anchor the camera at the turret and draw a
        // real frame; the turret model must produce faces with the tracked basis.
        scene.Walker!.X = unit.X;
        scene.Walker.Y = unit.Y;
        scene.Walker.Z = unit.Z;
        scene.AttachWalker(scene.Walker);
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.True(scene.SpawnedUnitPrimitives > 0, "linked turret produced no rendered faces");
        Assert.Equal(Ps1.Rotation(yaw, pitch, 0), LevelScene.UnitBasisOf(unit));

        // Red guard: the turret really left the authored spawn basis (a frozen turret fails here
        // and in every Assert.Equal(expected, ...) above, and a broken acquisition fails the
        // Assert.True(valid18/valid26) above).
        Assert.NotEqual(spawnBasis, LevelScene.UnitBasisOf(unit));
        Assert.NotEqual(spawnBasis26, LevelScene.UnitBasisOf(unit26));
    }

    /// <summary>
    /// An absent target keeps the authored heading, and a target that leaves the acquisition range
    /// is dropped by the scheduler's cached-target validation (80060238.c:240-243), so the tick
    /// steps the turret back to the authored heading, per tick like on PS1.
    /// </summary>
    [ConftFact]
    public void ConftType8Turret_AbsentOrStaleTarget_ReturnsToAuthoredHeading()
    {
        var scene = SpawnConftScene(out var spawner, 21);
        var unit = Unit(spawner, 21);
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        var record = unit.SourceSlot.Record;
        var attachment = (linked.TurretPose.Tx, linked.TurretPose.Ty, linked.TurretPose.Tz);
        var frame = scene.ModelById(record.Model())!.FrameBounds[0];
        int[] spawnBasis = linked.TurretPose.W.ToArray();
        int yaw = linked.Yaw, pitch = linked.Pitch;
        var pos = linked.ReferenceVertex;
        var walker = scene.Walker!;
        var target = SchedulerTimeTarget.Install(unit, linked);

        // Absent target from spawn: the pair is clear and the walker is far outside the
        // 6144<<4 range, so gUpdatePropTick.c:232-233 fallback runs on every tick.
        Assert.Null(linked.Target);
        Assert.Equal(0, linked.TargetId);
        for (int tick = 0; tick < 2; tick++)
        {
            AdvanceOneSoloFrame(scene);
            Assert.Null(linked.Target);
            int[] expected = Ps1.Tick(RetailClock.LocomotionTicks, ref yaw, ref pitch,
                linked.Heading, linked.Speed, ref pos, attachment, frame[0], frame[1], frame[2],
                targetValid: false, 0, 0, 0);
            Assert.Equal(expected, LevelScene.UnitBasisOf(unit));
        }
        Assert.Equal(spawnBasis, LevelScene.UnitBasisOf(unit));

        // A live class-1 target inside the range: the player walker drives past the turret and the
        // scheduler acquires it (the retry reload is (32<<12)/218 = 601 frames of 8, so the
        // re-search after the empty first one lands within 90 ticks), so the turret turns away
        // from the authored heading.
        bool acquired = false;
        for (int tick = 0; tick < 100 && !acquired; tick++)
        {
            // An offset with a clear line of sight from the record-21 turret.
            walker.X = unit.X + 15000 + (tick % 5) * 1000;
            walker.Y = unit.Y + 2500 + (tick % 5) * 300;
            walker.Z = unit.Z + 5000 - (tick % 5) * 1500;
            AdvanceOneSoloFrame(scene);
            bool valid = target.Valid;
            int tx = target.X, ty = target.Y, tz = target.Z;
            if (valid)
            {
                acquired = true;
                Assert.Equal(scene.Actor.Id, target.Id);
            }
            int[] expected = Ps1.Tick(RetailClock.LocomotionTicks, ref yaw, ref pitch,
                linked.Heading, linked.Speed, ref pos, attachment, frame[0], frame[1], frame[2],
                valid, tx, ty, tz);
            Assert.Equal(expected, LevelScene.UnitBasisOf(unit));
        }
        Assert.True(acquired, "the scheduler never acquired the in-range walker (800600E8)");
        for (int tick = 0; tick < 8; tick++)
        {
            walker.X = unit.X + 18000 + (tick % 5) * 1000;
            walker.Y = unit.Y + 2900 + (tick % 5) * 300;
            walker.Z = unit.Z + 3500 - (tick % 5) * 1500;
            AdvanceOneSoloFrame(scene);
            bool valid = target.Valid;
            int tx = target.X, ty = target.Y, tz = target.Z;
            Assert.True(valid);
            int[] expected = Ps1.Tick(RetailClock.LocomotionTicks, ref yaw, ref pitch,
                linked.Heading, linked.Speed, ref pos, attachment, frame[0], frame[1], frame[2],
                valid, tx, ty, tz);
            Assert.Equal(expected, LevelScene.UnitBasisOf(unit));
        }
        Assert.Equal(Ps1.Rotation(yaw, pitch, 0), LevelScene.UnitBasisOf(unit));
        Assert.NotEqual(spawnBasis, LevelScene.UnitBasisOf(unit));

        // Stale target: the walker leaves the acquisition range; the scheduler's cached-target
        // validation (80060238.c:240-243) clears +0xB8/+0xBC and the tick falls back
        // (gUpdatePropTick.c:183, :232-233) until the authored heading is reached again.
        walker.X = unit.X + 300000;
        walker.Z = unit.Z + 250000;
        bool cleared = false;
        for (int tick = 0; tick < 90; tick++)
        {
            AdvanceOneSoloFrame(scene);
            bool valid = target.Valid;
            int tx = target.X, ty = target.Y, tz = target.Z;
            if (linked.Target is null) cleared = true;
            int[] expected = Ps1.Tick(RetailClock.LocomotionTicks, ref yaw, ref pitch,
                linked.Heading, linked.Speed, ref pos, attachment, frame[0], frame[1], frame[2],
                valid, tx, ty, tz);
            Assert.Equal(expected, LevelScene.UnitBasisOf(unit));
            if (cleared && linked.Yaw == (linked.Heading & 0xFFF) && linked.Pitch == 0) break;
        }
        Assert.True(cleared, "the scheduler never dropped the out-of-range target (80060238.c:240-243)");
        Assert.Equal(linked.Heading & 0xFFF, linked.Yaw);
        Assert.Equal(0, linked.Pitch);
        Assert.Equal(spawnBasis, LevelScene.UnitBasisOf(unit));
    }

    /// <summary>
    /// Todo 64 regression: a linked type-8 turret whose gun model id is 0 - obj +0x28 == null on
    /// retail, the type-8 GUN object's own model <see cref="LinkedTurretPlacement.GunModel"/>, not
    /// the type-11 base - is still created by <see cref="LinkedTurretPlacement.Create"/> (it only
    /// leaves the frame vertex at zero), and the ported gUpdatePropTick.c:171 guard
    /// (`if (!self->model) return 0;`, asm 0x8002CC60-68) suppresses BOTH the attack scheduler
    /// step (:172, asm 0x8002CC84-0x8002CC94) and the whole turret tick for that unit:
    /// <see cref="SpawnedCsacUnit"/>'s StepRetailMover skips StepArmyAttack and linked.Tick while
    /// GunModel is null. The synthetic record is the shipped CONFT record 18 with its first Cobj
    /// (the gun, id 20) replaced by id 0, so the base model (id 21) still resolves and the +0xA0
    /// slot is still armed with the same key-3 descriptor; the player walker sits inside the
    /// acquisition range, so without the guard the scheduler would acquire it on the first frame
    /// (writing the +0xB8/+0xBC pair, asm 0x80060208/0x80060214) and the turret would steer off the
    /// authored heading. The slot assertions are the proof here; the yaw and basis assertions
    /// alone are vacuous for the tick (no target means the authored heading either way) - the
    /// tick half is pinned by the seeded-pair test below.
    /// </summary>
    [ConftFact]
    public void LinkedTurretWithGunModelIdZero_SchedulerDoesNotStepAndTurretDoesNotSteer()
    {
        var scene = SpawnConftScene(out var spawner, 18);
        var shipped = Unit(spawner, 18).SourceSlot.Record;
        Assert.Equal(8, shipped.Type);

        var resources = shipped.Resources.ToArray();
        int firstCobj = Array.FindIndex(resources, r => r.Type == "Cobj");
        Assert.True(firstCobj >= 0);
        resources[firstCobj] = new ResourceReference("Cobj", 0); // gun model id 0, base stays 21
        var gunless = shipped with { Id = 0x1F18, Resources = resources };
        Assert.Equal(0, gunless.Model());
        Assert.Equal(shipped.Model(1), gunless.Model(1));

        var unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(gunless)!, 1));
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        Assert.Null(linked.GunModel);                 // obj +0x28 unresolved
        Assert.NotNull(linked.BaseModel);             // the type-11 base (record.Model(1)) resolves
        Assert.Equal(3, linked.Slot.Definition!.Key); // the +0xA0 slot is armed anyway
        Assert.Equal(0x19, linked.PropFlags);
        Assert.Equal(11, linked.Speed);

        int[] spawnBasis = linked.TurretPose.W.ToArray();
        var spawnVertex = linked.ReferenceVertex;
        ushort spawnFrameAcc = linked.Slot.FrameAcc24;
        short spawnRetry = linked.Slot.Retry16;
        Assert.Equal(3072, linked.Heading);
        Assert.Equal(3072, linked.Yaw);

        // A live class-1 candidate well inside the 6144<<4 acquisition range: the player walker.
        var walker = scene.Walker!;
        for (int tick = 1; tick <= 100; tick++)
        {
            walker.X = unit.X + 15000 + (tick % 5) * 1000;
            walker.Y = unit.Y + 2500 + (tick % 5) * 300;
            walker.Z = unit.Z + 5000 - (tick % 5) * 1500;
            AdvanceOneSoloFrame(scene); // one solo frame: message-6 tick, dt = 8

            // The +0x28 guard suppresses the scheduler step AND the tick: no acquisition
            // (+0xB8/+0xBC stay clear), no timeline/retry movement, no angle change.
            Assert.Null(linked.Slot.Target18);
            Assert.Equal(0, linked.Slot.Target18Value);
            Assert.Equal(spawnFrameAcc, linked.Slot.FrameAcc24);
            Assert.Equal(spawnRetry, linked.Slot.Retry16);
            Assert.Null(linked.Target);
            Assert.Equal(linked.Heading, linked.Yaw);
            Assert.Equal(0, linked.Pitch);
            Assert.Equal(spawnBasis, linked.TurretPose.W);
            Assert.Equal(spawnVertex, linked.ReferenceVertex);
        }
    }

    /// <summary>
    /// Todo 76 regression: the tick half of the +0x28 guard, which the test above leaves vacuous.
    /// The scheduler half alone cannot make the tick observable: while StepArmyAttack is
    /// suppressed the +0xB8/+0xBC pair stays clear, gUpdatePropTick.c:232-233 falls back to the
    /// authored heading, which is already the spawn pose, and the tick changes nothing whether it
    /// runs or not. The unported spin-mode path (tACT bit 8) is deliberately not used here.
    ///
    /// Guard coverage, not acquisition: the steering precondition - a valid target pair at slot
    /// +0x18/+0x1C - is seeded into the gunless turret's slot from the pair the production
    /// scheduler wrote for the control unit, the same shipped CONFT record 18 with its gun model.
    /// Both units then see the same live walker through <see cref="LevelScene.AdvanceSoloFrame"/>:
    /// the control steers (nonzero yaw and basis change every frame), the gunless turret keeps
    /// its authored yaw, basis and +0x5C vertex while the seeded pair stays valid. Moving only
    /// linked.Tick out of the GunModel guard in SpawnedCsacUnit.StepRetailMover fails at the
    /// gunless basis assertion below.
    /// </summary>
    [ConftFact]
    public void LinkedTurretWithGunModelIdZero_SeededValidTarget_DoesNotSteer_WhileSameRecordWithGunSteers()
    {
        var scene = SpawnConftScene(out var spawner, 18);
        var control = Unit(spawner, 18);
        var shipped = control.SourceSlot.Record;
        var controlLinked = Assert.IsType<LinkedTurretPlacement>(control.LinkedTurret);
        Assert.NotNull(controlLinked.GunModel);

        var resources = shipped.Resources.ToArray();
        int firstCobj = Array.FindIndex(resources, r => r.Type == "Cobj");
        Assert.True(firstCobj >= 0);
        resources[firstCobj] = new ResourceReference("Cobj", 0); // gun model id 0, base stays 21
        var gunless = Assert.IsType<SpawnedCsacUnit>(
            spawner.TrySpawn(spawner.Register(shipped with { Id = 0x1F18, Resources = resources })!, 1));
        var gunlessLinked = Assert.IsType<LinkedTurretPlacement>(gunless.LinkedTurret);
        Assert.Null(gunlessLinked.GunModel);           // obj +0x28 unresolved
        Assert.Equal(0x19, gunlessLinked.PropFlags);   // fixed-target steering: a valid pair steers
        Assert.Equal(11, gunlessLinked.Speed);
        Assert.Equal(controlLinked.Heading, gunlessLinked.Heading);
        Assert.Equal(controlLinked.Yaw, gunlessLinked.Yaw);

        int heading = gunlessLinked.Heading;
        int[] spawnBasis = gunlessLinked.TurretPose.W.ToArray();
        var spawnVertex = gunlessLinked.ReferenceVertex;
        var attachment = (gunlessLinked.TurretPose.Tx, gunlessLinked.TurretPose.Ty, gunlessLinked.TurretPose.Tz);
        int[] controlSpawnBasis = controlLinked.TurretPose.W.ToArray();
        var controlTarget = SchedulerTimeTarget.Install(control, controlLinked);

        // Autonomous search cannot seed the gunless turret: the control acquires the live
        // class-1 walker through the production scheduler and steers; the gunless slot never
        // receives the pair and its yaw and basis stay at the authored pose.
        var walker = scene.Walker!;
        bool acquired = false;
        for (int tick = 0; tick < 100 && !acquired; tick++)
        {
            walker.X = control.X + 15000 + (tick % 5) * 1000;
            walker.Y = control.Y + 2500 + (tick % 5) * 300;
            walker.Z = control.Z + 5000 - (tick % 5) * 1500;
            AdvanceOneSoloFrame(scene);
            acquired = controlTarget.Valid;
            Assert.Null(gunlessLinked.Slot.Target18);
            Assert.Equal(heading, gunlessLinked.Yaw);
            Assert.Equal(spawnBasis, gunlessLinked.TurretPose.W);
        }
        Assert.True(acquired, "the control never acquired the in-range walker (800600E8)");
        Assert.Equal(scene.Actor.Id, controlLinked.TargetId);
        Assert.NotEqual(heading, controlLinked.Yaw);
        Assert.NotEqual(controlSpawnBasis, controlLinked.TurretPose.W);

        // Seed the steering precondition: the pair the production scheduler wrote for the
        // control (asm 0x80060208/0x80060214) goes into the gunless slot, where the guard
        // keeps the scheduler from ever writing it.
        gunlessLinked.Slot.Target18 = controlLinked.Slot.Target18;
        gunlessLinked.Slot.Target18Value = controlLinked.TargetId;
        Assert.Equal(scene.Actor.Id, gunlessLinked.TargetId);
        Assert.NotNull(gunlessLinked.Target);
        Assert.Equal(gunlessLinked.Target.Id, gunlessLinked.TargetId);

        for (int tick = 0; tick < 8; tick++)
        {
            walker.X = control.X + 18000 + (tick % 5) * 1000;
            walker.Y = control.Y + 2900 + (tick % 5) * 300;
            walker.Z = control.Z + 3500 - (tick % 5) * 1500;
            int controlYaw = controlLinked.Yaw;
            int[] controlBasis = controlLinked.TurretPose.W.ToArray();
            AdvanceOneSoloFrame(scene); // one solo frame: message-6 tick, dt = 8

            // Positive control: the same record with its gun keeps steering towards the walker.
            Assert.True(controlTarget.Valid, $"tick {tick}: the control lost the walker");
            Assert.NotEqual(controlYaw, controlLinked.Yaw);
            Assert.NotEqual(controlBasis, controlLinked.TurretPose.W);

            // The tick half of the guard: a valid pair does not steer the gunless turret.
            Assert.Equal(spawnBasis, gunlessLinked.TurretPose.W);
            Assert.Equal(spawnBasis, LevelScene.UnitBasisOf(gunless));
            Assert.Equal(heading, gunlessLinked.Yaw);
            Assert.Equal(0, gunlessLinked.Pitch);
            Assert.Equal(spawnVertex, gunlessLinked.ReferenceVertex);
            Assert.Equal(attachment, (gunlessLinked.TurretPose.Tx, gunlessLinked.TurretPose.Ty, gunlessLinked.TurretPose.Tz));
            Assert.NotNull(gunlessLinked.Slot.Target18);
            Assert.Equal(scene.Actor.Id, gunlessLinked.TargetId);
        }
    }

    /// <summary>
    /// Todo 76, firing-path evidence for the +0x28 guard. The same shipped CONFT record 18 twice
    /// in one production scene with firing armed (<see cref="LevelScene.EnableFiring"/>, the menu
    /// path's arming point, tools/FcMainMenu/MenuFlow.cs:299): the control keeps its gun model,
    /// the twin has its first Cobj set to 0. Both sit at the record's position with the player
    /// walker inside the acquisition range. The control acquires the walker through the
    /// production scheduler, steers, and fires: a direct shot is in flight whose muzzle is the
    /// control's own gun part vertex - the func_80017668 transform LevelEnemyFire's binding
    /// computes from the live turret pose at fire time, which precedes the turret tick inside
    /// the frame, so the expected muzzle is the part vertex under the previous frame's pose.
    /// The gunless twin, which the guard keeps out of StepArmyAttack and linked.Tick, never
    /// acquires, never advances its slot timeline, never fires a shot from its entity origin
    /// (the muzzle fallback for a unit without a gun model) and keeps its authored pose while
    /// the control fires beside it. Nothing is assigned to either slot by the test.
    /// Scope: this pins the scheduler half of the guard with a real acquisition and shot.
    /// It cannot pin the tick half on its own - while the scheduler step is suppressed no
    /// production path ever writes the +0xB8/+0xBC pair of the gunless slot, and a pair-less
    /// tick keeps the authored heading either way - so the tick half stays with the seeded-pair
    /// test above.
    /// </summary>
    [ConftFact]
    public void LinkedTurretWithGunModelIdZero_SameRecordWithGunFiresAtPlayer_GunlessTwinNeverAcquiresFiresOrSteers()
    {
        var scene = SpawnConftScene(out var spawner, 18);
        var control = Unit(spawner, 18);
        var shipped = control.SourceSlot.Record;
        var controlLinked = Assert.IsType<LinkedTurretPlacement>(control.LinkedTurret);
        Assert.NotNull(controlLinked.GunModel);

        var resources = shipped.Resources.ToArray();
        int firstCobj = Array.FindIndex(resources, r => r.Type == "Cobj");
        Assert.True(firstCobj >= 0);
        resources[firstCobj] = new ResourceReference("Cobj", 0); // gun model id 0, base stays 21
        var gunless = Assert.IsType<SpawnedCsacUnit>(
            spawner.TrySpawn(spawner.Register(shipped with { Id = 0x1F18, Resources = resources })!, 1));
        var gunlessLinked = Assert.IsType<LinkedTurretPlacement>(gunless.LinkedTurret);
        Assert.Null(gunlessLinked.GunModel);
        Assert.Equal(controlLinked.Slot.Definition!.Key, gunlessLinked.Slot.Definition!.Key);
        Assert.Equal(controlLinked.Slot.Flags, gunlessLinked.Slot.Flags);
        Assert.Equal(0, gunlessLinked.Slot.Part23);
        Assert.Equal((control.X, control.Y, control.Z), (gunless.X, gunless.Y, gunless.Z));

        int heading = gunlessLinked.Heading;
        int[] spawnBasis = gunlessLinked.TurretPose.W.ToArray();
        var spawnVertex = gunlessLinked.ReferenceVertex;
        ushort spawnFrameAcc = gunlessLinked.Slot.FrameAcc24;
        short spawnRetry = gunlessLinked.Slot.Retry16;
        var gunlessOrigin = (gunless.X, gunless.Y, gunless.Z); // its muzzle fallback: no gun model

        scene.EnableFiring();
        int playerId = scene.Actor.Id;
        var walker = scene.Walker!;
        int controlShots = 0, gunlessShots = 0;
        bool controlSteered = false;
        for (int tick = 1; tick <= 160; tick++)
        {
            walker.X = control.X + 15000 + (tick % 5) * 1000;
            walker.Y = control.Y + 2500 + (tick % 5) * 300;
            walker.Z = control.Z + 5000 - (tick % 5) * 1500;

            // Muzzle the control's shot would carry this frame: the gun part vertex under the
            // pose the previous frame left (StepArmyAttack fires before linked.Tick).
            var controlMuzzle = LevelScene.UnitPartVertex(control, controlLinked.Slot.Part23, null);
            bool targetBefore = controlLinked.Target is not null && controlLinked.TargetId == playerId;
            AdvanceOneSoloFrame(scene); // one solo frame: message-6 tick, dt = 8

            // Positive control, real firing path: the control acquires the player and a shot
            // leaves from the control's gun part vertex, aimed at the player.
            if (targetBefore)
            {
                controlSteered |= controlLinked.Yaw != heading;
                foreach (var shot in scene.EnemyFire!.Shots)
                {
                    if (shot.MuzzleX == controlMuzzle.X && shot.MuzzleY == controlMuzzle.Y
                        && shot.MuzzleZ == controlMuzzle.Z)
                    {
                        controlShots++;
                        Assert.Equal(playerId, controlLinked.TargetId);
                    }
                    if (shot.MuzzleX == gunless.X && shot.MuzzleY == gunless.Y && shot.MuzzleZ == gunless.Z)
                        gunlessShots++;
                }
            }
            if (controlShots >= 2 && tick >= 60) break;

            // The guard: the gunless twin neither acquires nor fires nor steers while the
            // control beside it does.
            Assert.Null(gunlessLinked.Slot.Target18);
            Assert.Equal(0, gunlessLinked.Slot.Target18Value);
            Assert.Null(gunlessLinked.Target);
            Assert.Equal(spawnFrameAcc, gunlessLinked.Slot.FrameAcc24);
            Assert.Equal(spawnRetry, gunlessLinked.Slot.Retry16);
            Assert.Equal(heading, gunlessLinked.Yaw);
            Assert.Equal(0, gunlessLinked.Pitch);
            Assert.Equal(spawnBasis, gunlessLinked.TurretPose.W);
            Assert.Equal(spawnBasis, LevelScene.UnitBasisOf(gunless));
            Assert.Equal(spawnVertex, gunlessLinked.ReferenceVertex);
        }

        Assert.NotNull(scene.EnemyFire);
        Assert.True(controlSteered, "the control never steered off the authored heading");
        Assert.Equal(playerId, controlLinked.TargetId);
        Assert.NotEqual(spawnFrameAcc, controlLinked.Slot.FrameAcc24); // its slot timeline ran
        Assert.True(controlShots >= 2, $"no shot left the control's gun part vertex (controlShots={controlShots})");
        Assert.Equal(0, gunlessShots);
        Assert.Null(gunlessLinked.Slot.Target18);
        Assert.Equal(spawnFrameAcc, gunlessLinked.Slot.FrameAcc24);
        Assert.Equal(spawnRetry, gunlessLinked.Slot.Retry16);
        Assert.Equal(heading, gunlessLinked.Yaw);
        Assert.Equal(spawnBasis, gunlessLinked.TurretPose.W);
        Assert.Equal(spawnBasis, LevelScene.UnitBasisOf(gunless));
        Assert.Equal(spawnVertex, gunlessLinked.ReferenceVertex);
        Assert.Equal(gunlessOrigin, (gunless.X, gunless.Y, gunless.Z));
    }

    /// <summary>
    /// Todo 76, the tick half of the +0x28 guard on the real firing path. The seeded-pair test
    /// above proves the tick half with firing disarmed; the firing test above proves the scheduler
    /// half but, by its own scope note, cannot see the tick half. This test arms firing and keeps
    /// both halves in view in one scene.
    ///
    /// Phase 1 is fixture-free and stays green under every guard mutation by design: while the
    /// control acquires the player and real shots leave its gun part vertex, no production path
    /// writes or clears the gunless twin's +0xB8/+0xBC pair. The player-target bridge in
    /// LevelEnemyFire writes unit.AttackSlot (ArmyHandler?.Slot), which is null for a linked
    /// turret, and the only scheduler step of the turret slot sits inside the guard. The phase
    /// asserts exactly that negative result, which is the reason the pair has to be seeded.
    ///
    /// Phase 2 seeds the pair from the control's production acquisition and keeps firing: while a
    /// new control shot leaves the gun beside it, the gunless twin keeps its authored yaw, basis
    /// and +0x5C vertex and fires nothing. Moving only linked.Tick out of the GunModel guard in
    /// SpawnedCsacUnit.StepRetailMover fails at the gunless yaw assertion of phase 2.
    ///
    /// Not covered, and not coverable with shipped data: a gunless turret whose own slot is
    /// filled by production code. No such writer exists (all 32 CONFT type-8 records carry gun
    /// model id 20, so the gunless record is synthetic in every test), and without a valid pair
    /// the ported tick is a no-op: it aims at the authored heading, which is already the spawn
    /// pose. Retail's pair-less motion paths - spin (flag 2, unported) and the mode search of
    /// gUpdatePropTick.c:192-208, which needs a non-zero mode the shipped records do not carry -
    /// are not driven here, so a tick-only mutation can only be told from the shipped behaviour
    /// through a seeded pair.
    /// </summary>
    [ConftFact]
    public void LinkedTurretWithGunModelIdZero_RealFireFillsNoGunlessPair_SeededPairUnderFireDoesNotSteer()
    {
        var scene = SpawnConftScene(out var spawner, 18);
        var control = Unit(spawner, 18);
        var shipped = control.SourceSlot.Record;
        var controlLinked = Assert.IsType<LinkedTurretPlacement>(control.LinkedTurret);
        Assert.NotNull(controlLinked.GunModel);

        var resources = shipped.Resources.ToArray();
        int firstCobj = Array.FindIndex(resources, r => r.Type == "Cobj");
        Assert.True(firstCobj >= 0);
        resources[firstCobj] = new ResourceReference("Cobj", 0); // gun model id 0, base stays 21
        var gunless = Assert.IsType<SpawnedCsacUnit>(
            spawner.TrySpawn(spawner.Register(shipped with { Id = 0x1F18, Resources = resources })!, 1));
        var gunlessLinked = Assert.IsType<LinkedTurretPlacement>(gunless.LinkedTurret);
        Assert.Null(gunlessLinked.GunModel);
        Assert.Null(gunless.AttackSlot);                // the LevelEnemyFire bridge never reaches this slot
        Assert.Equal(controlLinked.Heading, gunlessLinked.Heading);

        int heading = gunlessLinked.Heading;
        int[] spawnBasis = gunlessLinked.TurretPose.W.ToArray();
        var spawnVertex = gunlessLinked.ReferenceVertex;
        var attachment = (gunlessLinked.TurretPose.Tx, gunlessLinked.TurretPose.Ty, gunlessLinked.TurretPose.Tz);
        ushort spawnFrameAcc = gunlessLinked.Slot.FrameAcc24;
        short spawnRetry = gunlessLinked.Slot.Retry16;
        var gunlessOrigin = (gunless.X, gunless.Y, gunless.Z); // its muzzle fallback: no gun model
        var controlTarget = SchedulerTimeTarget.Install(control, controlLinked);

        scene.EnableFiring();
        Assert.NotNull(scene.EnemyFire);
        int playerId = scene.Actor.Id;
        var walker = scene.Walker!;
        var seenShots = new HashSet<(int, int, int, int, int, int)>();
        int controlShots = 0, gunlessShots = 0;
        int gunlessShotsBeforeSeeding = -1;

        // Phase 1: real acquisition and fire beside the gunless twin, nothing assigned to any slot.
        for (int tick = 1; tick <= 160; tick++)
        {
            walker.X = control.X + 15000 + (tick % 5) * 1000;
            walker.Y = control.Y + 2500 + (tick % 5) * 300;
            walker.Z = control.Z + 5000 - (tick % 5) * 1500;
            var controlMuzzle = LevelScene.UnitPartVertex(control, controlLinked.Slot.Part23, null);
            AdvanceOneSoloFrame(scene); // one solo frame: message-6 tick, dt = 8

            foreach (var shot in scene.EnemyFire.Shots)
            {
                if (!seenShots.Add(shot)) continue;
                if (shot.MuzzleX == controlMuzzle.X && shot.MuzzleY == controlMuzzle.Y && shot.MuzzleZ == controlMuzzle.Z)
                    controlShots++;
                if (shot.MuzzleX == gunless.X && shot.MuzzleY == gunless.Y && shot.MuzzleZ == gunless.Z)
                    gunlessShots++;
            }

            // No production writer reaches the gunless pair while the control fires beside it.
            Assert.Null(gunlessLinked.Slot.Target18);
            Assert.Equal(0, gunlessLinked.Slot.Target18Value);
            Assert.Equal(spawnFrameAcc, gunlessLinked.Slot.FrameAcc24);
            Assert.Equal(spawnRetry, gunlessLinked.Slot.Retry16);
            Assert.Equal(0, gunlessShots);
            if (controlShots >= 2 && tick >= 60) break;
        }

        Assert.True(controlTarget.Valid, "the control never held a valid pair at scheduler time");
        Assert.Equal(playerId, controlLinked.TargetId);
        Assert.NotEqual(heading, controlLinked.Yaw);
        Assert.True(controlShots >= 2, $"too few shots left the control's gun part vertex (controlShots={controlShots})");
        gunlessShotsBeforeSeeding = gunlessShots;

        // Phase 2: seed the steering precondition with the pair the production scheduler wrote
        // for the control (asm 0x80060208/0x80060214); the guard keeps the gunless scheduler
        // from ever writing it.
        gunlessLinked.Slot.Target18 = controlLinked.Slot.Target18;
        gunlessLinked.Slot.Target18Value = controlLinked.TargetId;
        Assert.Equal(playerId, gunlessLinked.TargetId);
        Assert.NotNull(gunlessLinked.Target);
        Assert.Equal(gunlessLinked.Target.Id, gunlessLinked.TargetId);

        int shotsWhileSeeded = 0;
        for (int tick = 0; tick < 160 && (shotsWhileSeeded < 1 || tick < 8); tick++)
        {
            walker.X = control.X + 18000 + (tick % 5) * 1000;
            walker.Y = control.Y + 2900 + (tick % 5) * 300;
            walker.Z = control.Z + 3500 - (tick % 5) * 1500;
            int controlYaw = controlLinked.Yaw;
            var controlMuzzle = LevelScene.UnitPartVertex(control, controlLinked.Slot.Part23, null);
            AdvanceOneSoloFrame(scene);

            foreach (var shot in scene.EnemyFire.Shots)
            {
                if (!seenShots.Add(shot)) continue;
                if (shot.MuzzleX == controlMuzzle.X && shot.MuzzleY == controlMuzzle.Y && shot.MuzzleZ == controlMuzzle.Z)
                    shotsWhileSeeded++;
                if (shot.MuzzleX == gunless.X && shot.MuzzleY == gunless.Y && shot.MuzzleZ == gunless.Z)
                    gunlessShots++;
            }

            // Positive control: the same record with its gun keeps steering at the player.
            Assert.True(controlTarget.Valid, $"tick {tick}: the control lost the player");
            Assert.NotEqual(controlYaw, controlLinked.Yaw);

            // The tick half under real fire: a valid pair does not steer the gunless turret.
            Assert.Equal(heading, gunlessLinked.Yaw);
            Assert.Equal(0, gunlessLinked.Pitch);
            Assert.Equal(spawnBasis, gunlessLinked.TurretPose.W);
            Assert.Equal(spawnBasis, LevelScene.UnitBasisOf(gunless));
            Assert.Equal(spawnVertex, gunlessLinked.ReferenceVertex);
            Assert.Equal(attachment, (gunlessLinked.TurretPose.Tx, gunlessLinked.TurretPose.Ty, gunlessLinked.TurretPose.Tz));
            Assert.NotNull(gunlessLinked.Slot.Target18);
            Assert.Equal(playerId, gunlessLinked.TargetId);
            Assert.Equal(spawnFrameAcc, gunlessLinked.Slot.FrameAcc24); // still no scheduler step
        }

        Assert.True(shotsWhileSeeded >= 1, "no control shot left the gun while the twin held the seeded pair");
        Assert.Equal(gunlessShotsBeforeSeeding, gunlessShots);
        Assert.Equal(0, gunlessShots);
    }

    /// <summary>
    /// Todo 77 regression, flag 0x04 half (gDispatchModelVariantCommands.c:79-84, gUpdatePropTick.c:173).
    /// A shipped CONFT record 21 receives opcode 0x2D with argument 0 through the production
    /// command path (PurchasePadSystem.SendEntityCommand -> the unit's obj +0x0C slots), and the
    /// next message 6 consumes it through LevelScene.AdvanceSoloFrame: bit 0x04 of +0xDF is set and
    /// the queue is empty. The bit is tested AFTER the scheduler step (:172) and only skips the
    /// steering block: the walker is moved into the acquisition range afterwards and the scheduler
    /// still acquires it (the +0xB8/+0xBC pair becomes valid through the message-6 hook), while the
    /// turret keeps its spawn yaw, basis and +0x5C vertex. A second 0x2D with argument 1 clears the
    /// bit and the turret resumes tracking. Removing the opcode handler fails at the +0xDF
    /// assertion; removing the early return in LinkedTurretPlacement.Tick fails at the yaw
    /// assertion while the pair is valid.
    /// </summary>
    [ConftFact]
    public void ConftType8Turret_Flag04Command_SkipsSteeringWhileSchedulerStillAcquires_ArgumentOneResumes()
    {
        var scene = SpawnConftScene(out var spawner, 21);
        var unit = Unit(spawner, 21);
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        var pads = scene.PurchasePads!;
        int[] spawnBasis = linked.TurretPose.W.ToArray();
        var spawnVertex = linked.ReferenceVertex;
        int heading = linked.Heading;
        Assert.Equal(0x19, linked.PropFlags);
        Assert.Null(linked.Target);                       // the walker is far outside the range at spawn

        Assert.True(pads.SendEntityCommand(unit, 0x2D, 0));
        Assert.Equal(1, pads.QueuedCommandCount(unit));
        Assert.Same(pads.CommandQueueOf(unit), unit.CommandQueue); // obj +0x0C is the send's queue
        Assert.Equal(0x19, linked.PropFlags);              // nothing runs before the tick
        AdvanceOneSoloFrame(scene);
        Assert.Equal(0x1D, linked.PropFlags);              // asm 0x8002CBB0: ori 0x4
        Assert.Equal(0, pads.QueuedCommandCount(unit));    // func_8002A5B4 removed the slot
        Assert.Equal(heading, linked.Yaw);

        // The scheduler keeps running under the bit: the in-range walker is acquired.
        var walker = scene.Walker!;
        var target = SchedulerTimeTarget.Install(unit, linked);
        bool acquired = false;
        for (int tick = 0; tick < 100 && !acquired; tick++)
        {
            walker.X = unit.X + 15000 + (tick % 5) * 1000;
            walker.Y = unit.Y + 2500 + (tick % 5) * 300;
            walker.Z = unit.Z + 5000 - (tick % 5) * 1500;
            AdvanceOneSoloFrame(scene);
            acquired = target.Valid;
            if (acquired) Assert.Equal(scene.Actor.Id, target.Id);
            // gUpdatePropTick.c:173 skips the steering block; nothing else moved.
            Assert.Equal(heading, linked.Yaw);
            Assert.Equal(0, linked.Pitch);
            Assert.Equal(spawnBasis, linked.TurretPose.W);
            Assert.Equal(spawnBasis, LevelScene.UnitBasisOf(unit));
            Assert.Equal(spawnVertex, linked.ReferenceVertex);
        }
        Assert.True(acquired, "the scheduler did not acquire the in-range walker under flag 0x04");
        Assert.Equal(scene.Actor.Id, linked.TargetId);

        // asm 0x8002CB9C: a non-zero argument clears the bit; the steering resumes.
        Assert.True(pads.SendEntityCommand(unit, 0x2D, 1));
        AdvanceOneSoloFrame(scene);
        Assert.Equal(0x19, linked.PropFlags);
        Assert.Equal(0, pads.QueuedCommandCount(unit));
        Assert.NotEqual(heading, linked.Yaw);
        Assert.NotEqual(spawnBasis, linked.TurretPose.W);
    }

    /// <summary>
    /// Todo 77 regression, mode half (gDispatchModelVariantCommands.c:72-78, gUpdatePropTick.c:188-195).
    /// The shipped CONFT record 18 (tACT +0x35 = 4) is re-authored as a searching prop: tACT
    /// +0x40 = 0x04 steers (flag 1) without the fixed target (no flag 0x10) and seeds +0xDE/+0xDC
    /// from tACT +0x35/+0x36 (gInitObjectFromDef.c:377-378); +0x35 = 0 seeds mode 0. While the
    /// mode is 0 the tick aims at yaw + 0x800 and the turret turns by dt * speed = 8 * 11 every
    /// frame (red guard for the mode reader). Each opcode 0x29..0x2C delivered through the
    /// production command path then stores mode = opcode - 0x28 (1..4) and the argument as the
    /// +0xDC halfword, so the prop leaves the mode-0 turn: with the walker far outside the
    /// acquisition range the retail search of :192-233 also ends in the heading fallback
    /// (ConftType8Turret_SearchOpcode_... covers the hit), and the turret returns to its authored
    /// heading by one rate-limited step per frame.
    /// </summary>
    [ConftTheory]
    [InlineData(0x29)]
    [InlineData(0x2A)]
    [InlineData(0x2B)]
    [InlineData(0x2C)]
    public void ConftType8Turret_ModeOpcode_StoresModeAndKind_LeavesTheModeZeroTurn(int op)
    {
        var scene = SpawnConftScene(out var spawner, 18);
        var shipped = Unit(spawner, 18).SourceSlot.Record;
        Assert.Equal(4, shipped.U8(0x35));                   // shipped mode seed of record 18
        byte[] src = (byte[])shipped.Source.Clone();
        src[0x40] = 0x04;                                     // steer + search, no fixed target
        src[0x35] = 0;                                        // +0xDE seed: mode 0
        BinaryPrimitives.WriteUInt16LittleEndian(src.AsSpan(0x36), 0x1234);   // +0xDC seed
        var searching = shipped with { Id = 0x1F19, Source = src };
        var unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(searching)!, 1));
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        var pads = scene.PurchasePads!;
        var attachment = (linked.TurretPose.Tx, linked.TurretPose.Ty, linked.TurretPose.Tz);
        var frame = scene.ModelById(shipped.Model())!.FrameBounds[0];
        int heading = linked.Heading;
        Assert.Equal(1, linked.PropFlags);
        Assert.Equal(11, linked.Speed);
        Assert.Equal(0, linked.Mode);
        Assert.Equal(0x1234, linked.Kind);
        Assert.Null(linked.Target);
        Assert.True(scene.Walker!.X - unit.X > 6144 << 4 || unit.X - scene.Walker!.X > 6144 << 4);

        // :188-191 then :250-258: aim at (yaw + 0x800) & 0xFFF, one step of min(8 * 11, 0x800).
        int yaw = linked.Yaw;
        for (int tick = 1; tick <= 3; tick++)
        {
            AdvanceOneSoloFrame(scene);
            yaw = (yaw + RetailClock.LocomotionTicks * 11) & 0xFFF;
            Assert.Equal(yaw, linked.Yaw);
            Assert.Equal(Ps1.Rotation(yaw, 0, 0), LevelScene.UnitBasisOf(unit));
        }
        Assert.NotEqual(heading, linked.Yaw);
        int turnedYaw = linked.Yaw;

        // asm 0x8002CB80: sb (op - 0x28), 0xDE; asm 0x8002CB88: sh arg, 0xDC.
        Assert.True(pads.SendEntityCommand(unit, (byte)op, 71));
        AdvanceOneSoloFrame(scene);
        Assert.Equal(op - 0x28, linked.Mode);
        Assert.Equal(71, linked.Kind);
        Assert.Equal(0, pads.QueuedCommandCount(unit));

        // :232-233 fallback to the heading, one step of min(8 * 11, |diff|) per frame; the
        // frame that consumed the command already took the first step.
        static int StepTowards(int from, int to)
        {
            int diff = (to - from) & 0xFFF;
            if (diff > 0x800) diff -= 0x1000;
            int step = Math.Min(RetailClock.LocomotionTicks * 11, Math.Abs(diff));
            return (from + (diff < 0 ? -step : step)) & 0xFFF;
        }
        yaw = StepTowards(turnedYaw, heading);
        Assert.Equal(yaw, linked.Yaw);
        Assert.NotEqual(turnedYaw, linked.Yaw);
        for (int tick = 1; tick <= 40 && yaw != heading; tick++)
        {
            AdvanceOneSoloFrame(scene);
            yaw = StepTowards(yaw, heading);
            Assert.Equal(yaw, linked.Yaw);
            Assert.Equal(0, linked.Pitch);
            int[] expected = Ps1.Rotation(yaw, 0, 0);
            Assert.Equal(expected, linked.TurretPose.W);
            Assert.Equal(expected, LevelScene.UnitBasisOf(unit));
            Assert.Equal(Ps1.Transform(attachment, expected, frame[0], frame[1], frame[2]), linked.ReferenceVertex);
        }
        Assert.Equal(heading, linked.Yaw);
        Assert.Equal(attachment, (linked.TurretPose.Tx, linked.TurretPose.Ty, linked.TurretPose.Tz));
    }

    /// <summary>
    /// Todo 77 regression for the queue walk of func_8002CB20 (gDispatchModelVariantCommands.c:61-88),
    /// the vectors of tests/host/leaf_fewmore_b_harness.c (8002CB20) driven through the production
    /// tick. A gunless record (first Cobj 0, so obj +0x28 is null and the model guard at
    /// gUpdatePropTick.c:171 returns) still consumes the queue first (:170): a foreign opcode 0x79
    /// stays queued, 0x2B stores mode 3 / kind 71, 0x2D with argument 0 sets flag 0x04 and 0x2E is
    /// consumed without a model rebind because the type byte +0x16 is 8, not 0x1E (asm
    /// 0x8002CBC4). The scheduler stays suppressed for the gunless twin. A queue of four foreign
    /// opcodes stays intact, and the compaction of a consumed slot behind a foreign one leaves
    /// the foreign pair in place.
    /// </summary>
    [ConftFact]
    public void LinkedTurretWithGunModelIdZero_ConsumesVariantCommandsBeforeTheModelGuard_ForeignOpcodesStay()
    {
        var scene = SpawnConftScene(out var spawner, 18);
        var shipped = Unit(spawner, 18).SourceSlot.Record;
        var resources = shipped.Resources.ToArray();
        int firstCobj = Array.FindIndex(resources, r => r.Type == "Cobj");
        resources[firstCobj] = new ResourceReference("Cobj", 0);
        var gunless = shipped with { Id = 0x1F1A, Resources = resources };
        var unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(gunless)!, 1));
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        var pads = scene.PurchasePads!;
        var queue = pads.CommandQueueOf(unit);
        ushort spawnFrameAcc = linked.Slot.FrameAcc24;
        Assert.Null(linked.GunModel);
        Assert.Equal(0x19, linked.PropFlags);
        Assert.Equal(shipped.U8(0x35), linked.Mode);          // gInitObjectFromDef.c:377 seed
        Assert.Equal(shipped.U16(0x36), linked.Kind);         // gInitObjectFromDef.c:378 seed
        Assert.NotEqual(0, linked.Mode);

        Assert.True(pads.SendEntityCommand(unit, 0x79, 0xE1));
        Assert.True(pads.SendEntityCommand(unit, 0x2B, 71));
        Assert.True(pads.SendEntityCommand(unit, 0x2D, 0));
        Assert.True(pads.SendEntityCommand(unit, 0x2E, 3));
        Assert.Equal(4, queue.Count);
        AdvanceOneSoloFrame(scene);
        Assert.Equal(3, linked.Mode);
        Assert.Equal(71, linked.Kind);
        Assert.Equal(0x1D, linked.PropFlags);
        Assert.Equal(((byte)0x79, (byte)0xE1), queue[0]);  // foreign opcode remains queued
        Assert.Equal(1, queue.Count);                      // processed commands compacted away
        Assert.Null(linked.GunModel);                      // 0x2E consumed, no rebind for type 8
        Assert.Null(linked.Slot.Target18);                 // still no scheduler step behind the guard
        Assert.Equal(spawnFrameAcc, linked.Slot.FrameAcc24);

        // A consumed slot behind the foreign one is compacted over it (func_8002A5B4) and the
        // non-zero argument clears the bit (asm 0x8002CB9C: andi 0xFB).
        Assert.True(pads.SendEntityCommand(unit, 0x2D, 1));
        Assert.Equal(2, queue.Count);
        AdvanceOneSoloFrame(scene);
        Assert.Equal(0x19, linked.PropFlags);
        Assert.Equal(1, queue.Count);
        Assert.Equal(((byte)0x79, (byte)0xE1), queue[0]);

        // Four foreign opcodes: the walk advances past every slot and consumes nothing.
        Assert.True(pads.SendEntityCommand(unit, 0x7A, 0xE2));
        Assert.True(pads.SendEntityCommand(unit, 0x7B, 0xE3));
        Assert.True(pads.SendEntityCommand(unit, 0x7C, 0xE4));
        Assert.Equal(4, queue.Count);
        AdvanceOneSoloFrame(scene);
        Assert.Equal(4, queue.Count);
        Assert.Equal(((byte)0x79, (byte)0xE1), queue[0]);
        Assert.Equal(((byte)0x7C, (byte)0xE4), queue[3]);
        Assert.Equal(0x19, linked.PropFlags);
        Assert.Equal(3, linked.Mode);
        Assert.Equal(71, linked.Kind);
    }

    /// <summary>
    /// Todo 77 regression, routing half (gSendCommandByTag 8004DC64.c:58-62, gSendCommandByGroup
    /// 8004DD68.c:42-46 -> gSendEntityCommand 8004DA84.c:81-87). The shipped 0x2D sends are tag and
    /// group sends (RPNS ops 56/57, 80069D68.c:382-391); decoded as RPNS bytecode and run through
    /// the scene's VM state, they now reach the spawned type-8 unit's obj +0x0C slots and its tick
    /// consumes them: the tag send with argument 0 sets flag 0x04 and freezes the yaw, the group
    /// send with argument 1 clears it again. A tag or group that matches no unit stores nothing.
    /// Removing the SpawnedCsacUnit branch of the tag walk fails at the first +0xDF assertion,
    /// removing the group walk at the second.
    /// </summary>
    [ConftFact]
    public void ConftType8Turret_TagAndGroupSends_ReachTheSpawnedUnitsQueue_AndTheTickConsumesThem()
    {
        var scene = SpawnConftScene(out var spawner, 18);
        var unit = Unit(spawner, 18);
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        var pads = scene.PurchasePads!;
        int heading = linked.Heading;
        int group = unit.SourceSlot.Record.U8(0x1D);              // obj +0x17 of the unit (8002A5F4.c:120)
        Assert.Equal(0x19, linked.PropFlags);

        // push c, push b, push a, op: op 56 (0x38) -> gSendCommandByTag(c, b, a).
        static byte[] Send(int op, int c, int b, int a) =>
            new[] { (byte)(0x80 | (c & 0x7F)), (byte)(0x80 | b), (byte)(0x80 | a), (byte)op, (byte)0 };

        // M3B shape: tag 55, opcode 0x2D, argument 0 - here the unit's own record id.
        RpnsScriptVm.Execute(Send(0x38, 18, 0x2D, 0), pads.VmState);
        Assert.Equal(1, pads.QueuedCommandCount(unit));           // 8004DA84.c:81-87 stored the pair
        Assert.Equal(0x19, linked.PropFlags);
        // A tag no unit carries stores nothing (8004DC64.c:59).
        RpnsScriptVm.Execute(Send(0x38, 0x7E, 0x2D, 0), pads.VmState);
        Assert.Equal(1, pads.QueuedCommandCount(unit));
        AdvanceOneSoloFrame(scene);
        Assert.Equal(0x1D, linked.PropFlags);                     // asm 0x8002CBB0
        Assert.Equal(0, pads.QueuedCommandCount(unit));
        Assert.Equal(heading, linked.Yaw);

        // M4A1 shape: group 32, opcode 0x2D, argument 1 - op 57 (0x39) -> gSendCommandByGroup(c, b, a).
        RpnsScriptVm.Execute(Send(0x39, group ^ 0x7F, 0x2D, 1), pads.VmState);
        Assert.Equal(0, pads.QueuedCommandCount(unit));           // group mismatch: no slot
        Assert.Equal(0x1D, linked.PropFlags);
        RpnsScriptVm.Execute(Send(0x39, group, 0x2D, 1), pads.VmState);
        Assert.Equal(1, pads.QueuedCommandCount(unit));
        AdvanceOneSoloFrame(scene);
        Assert.Equal(0x19, linked.PropFlags);                     // asm 0x8002CB9C
        Assert.Equal(0, pads.QueuedCommandCount(unit));
    }

    /// <summary>
    /// Todo 77 regression, search half (gUpdatePropTick.c:192-208). The shipped CONFT record 18 is
    /// re-authored as a searching prop (tACT +0x40 = 0x04: steer without the fixed target) with
    /// mode seed 0, kind 1 and the shipped range 6144 (+0x3E -> obj +0xEA). While the mode is 0 the
    /// search never runs: the timer stays 0 and no target is found although the walker is in
    /// range. The tag send of opcode 0x29 with argument 1 (mode 1 = class filter "entity type",
    /// kind 1 = the player walker) then makes the tick run gFindTargetEntity(self, 1, 1, 1,
    /// 6144 &lt;&lt; 4, 0xffff0000, 0) on its next timer expiry, which is the same frame: the found
    /// pair (+0xE0/+0xE4) is the walker's entity, the timer reloads 1500 and counts down by dt, and
    /// the turret steers at the walker's bearing instead of the heading. A walker outside
    /// range &lt;&lt; 4 falls back to the heading (:206), and so does a found id that no longer
    /// matches the cached one (:200). Removing the search branch fails at the found-pair
    /// assertion, removing the range test at the heading assertion after the walker leaves.
    /// </summary>
    [ConftFact]
    public void ConftType8Turret_SearchOpcode_RunsThePropTargetSearch_AndTracksTheFoundTarget()
    {
        var scene = SpawnConftScene(out var spawner, 18);
        var shipped = Unit(spawner, 18).SourceSlot.Record;
        byte[] src = (byte[])shipped.Source.Clone();
        src[0x40] = 0x04;                                     // steer + search, no fixed target
        src[0x35] = 0;                                        // +0xDE seed: mode 0
        BinaryPrimitives.WriteUInt16LittleEndian(src.AsSpan(0x36), 1);   // +0xDC seed: entity type 1
        var searching = shipped with { Id = 0x1F1A, Source = src };
        var unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(searching)!, 1));
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        var pads = scene.PurchasePads!;
        int heading = linked.Heading;
        Assert.Equal(1, linked.PropFlags);
        Assert.Equal(11, linked.Speed);
        Assert.Equal(0, linked.Mode);
        Assert.Equal(1, linked.Kind);
        Assert.Equal(6144, linked.Range);                     // gInitObjectFromDef.c:373
        Assert.Equal(0, linked.Timer);                        // gInitObjectFromDef.c:375
        Assert.Null(linked.Found);

        var walker = scene.Walker!;
        // The frame moves the walker, so it is placed before every frame like the flag-0x04 test.
        void PlaceWalker(int x)
        {
            walker.X = x;
            walker.Y = unit.Y + 2500;
            walker.Z = unit.Z + 5000;
        }
        int nearX = unit.X + 15000, farX = unit.X + 0x100000;
        PlaceWalker(nearX);
        AdvanceOneSoloFrame(scene);
        Assert.Null(linked.Found);                            // :188-191: mode 0 never searches
        Assert.Equal(0, linked.Timer);
        int turnedYaw = linked.Yaw;
        Assert.Equal((heading + RetailClock.LocomotionTicks * 11) & 0xFFF, turnedYaw);

        // push 0x1F1A (op 3, high byte first), push 0x29, push 1, op 56: the tag send of opcode
        // 0x29 with argument 1.
        RpnsScriptVm.Execute(new byte[] { 0x03, 0x1F, 0x1A, 0xA9, 0x81, 0x38, 0x00 }, pads.VmState);
        Assert.Equal(1, pads.QueuedCommandCount(unit));
        PlaceWalker(nearX);
        AdvanceOneSoloFrame(scene);
        Assert.Equal(1, linked.Mode);                         // asm 0x8002CB80
        Assert.Equal(1, linked.Kind);
        Assert.Equal(0, pads.QueuedCommandCount(unit));
        // :193-198: timer 0 - 8 <= 0 runs the search and reloads 1500.
        Assert.NotNull(linked.Found);
        Assert.Equal(scene.Actor.Id, linked.Found!.Id);       // the player walker's entity (type 1)
        Assert.Equal(1, linked.Found.Mode16);
        Assert.Equal(linked.Found.Id, linked.FoundId);
        Assert.Equal(1500, linked.Timer);
        int dx = linked.Found.Vec5CX - linked.ReferenceVertex.X;
        int dz = linked.Found.Vec5CZ - linked.ReferenceVertex.Z;
        int bearing = LobMotion.Atan2(dx, dz) & 0xFFF;         // :210
        Assert.NotEqual(heading, bearing);
        // :250-258: one rate-limited step of min(8 * 11, |diff|) towards the desired angle.
        static int StepTowards(int from, int to)
        {
            int diff = (to - from) & 0xFFF;
            if (diff > 0x800) diff -= 0x1000;
            int step = Math.Min(RetailClock.LocomotionTicks * 11, Math.Abs(diff));
            return (from + (diff < 0 ? -step : step)) & 0xFFF;
        }
        Assert.Equal(StepTowards(turnedYaw, bearing), linked.Yaw);
        Assert.Equal(0, linked.Pitch);                         // tACT bit 1 clear: no pitch aim

        // The timer counts down and the turret keeps tracking while the pair is valid.
        PlaceWalker(nearX);
        AdvanceOneSoloFrame(scene);
        Assert.Equal(1500 - RetailClock.LocomotionTicks, linked.Timer);
        Assert.Equal(scene.Actor.Id, linked.Found!.Id);
        int tracked = StepTowards(StepTowards(turnedYaw, bearing), bearing);
        Assert.Equal(tracked, linked.Yaw);

        // :206: the found target outside range << 4 falls back to the heading.
        PlaceWalker(farX);
        AdvanceOneSoloFrame(scene);
        Assert.NotNull(linked.Found);                          // the pair itself stays valid
        int outOfRange = StepTowards(tracked, heading);
        Assert.Equal(outOfRange, linked.Yaw);

        // :200: a found id that no longer matches the cached one falls back as well, even though
        // the walker is back inside the range.
        PlaceWalker(nearX);
        AdvanceOneSoloFrame(scene);
        int resumed = StepTowards(outOfRange, bearing);
        Assert.Equal(resumed, linked.Yaw);
        linked.Found!.Id++;
        PlaceWalker(nearX);
        AdvanceOneSoloFrame(scene);
        linked.Found!.Id--;
        Assert.Equal(StepTowards(resumed, heading), linked.Yaw);
    }

    /// <summary>
    /// Independent transcription of the PS1 math the production tick must match. Only the ported
    /// math primitives func_80095C30 (LobMotion.Atan2) and func_8001846C (RetailAngles.SinCos) are
    /// shared with the port; the aim, rate limit, matrix rebuild and GTE transform below are
    /// transcribed straight from the C source.
    /// </summary>
    internal static class Ps1
    {
        /// <summary>gBuildRotationMatrix (func_800188D0), z == 0 paths used by the turret tick.</summary>
        public static int[] Rotation(int x, int y, int z)
        {
            x &= 0xFFF;
            y &= 0xFFF;
            z &= 0xFFF;
            if (z != 0) throw new NotSupportedException("the turret tick never passes z != 0");
            var (sx, cx) = RetailAngles.SinCos(x);
            var (sy, cy) = RetailAngles.SinCos(y);
            var m = new int[9];
            if (y == 0)
            {
                m[4] = 0x10000;
                m[7] = 0;
                m[5] = 0;
                m[3] = 0;
                m[1] = 0;
                if (x != 0)
                {
                    m[0] = cx;
                    m[8] = m[0];
                    m[6] = sx;
                    m[2] = -sx;
                }
                else
                {
                    m[8] = 0x10000;
                    m[0] = 0x10000;
                    m[6] = 0;
                    m[2] = 0;
                }
            }
            else if (x == 0)
            {
                m[0] = 0x10000;
                m[6] = 0;
                m[3] = 0;
                m[2] = 0;
                m[1] = 0;
                m[8] = cy;
                m[4] = cy;
                m[5] = sy;
                m[7] = -sy;
            }
            else
            {
                m[0] = cx;
                m[1] = 0;
                m[2] = -sx;
                m[4] = cy;
                m[7] = -sy;
                int sy4 = sy >> 2, cy4 = cy >> 2, sx4 = sx >> 2, cx4 = cx >> 2;
                m[3] = (sy4 * sx4) >> 12;
                m[5] = (sy4 * cx4) >> 12;
                m[6] = (cy4 * sx4) >> 12;
                m[8] = (cy4 * cx4) >> 12;
            }
            return m;
        }

        /// <summary>func_80010750 + func_80010234: engine matrix to GTE, then mvmva sf=1 with translation.</summary>
        public static (int X, int Y, int Z) Transform((int Tx, int Ty, int Tz) t, int[] w,
            short vx, short vy, short vz)
        {
            unchecked
            {
                var r = new short[9];
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                    {
                        int m = w[j * 3 + i];
                        r[i * 3 + j] = i == 1 ? (short)((-m) >> 4) : (short)(m >> 4);
                    }
                int trx = t.Tx >> 4, trY = (-t.Ty) >> 4, trz = t.Tz >> 4;
                long m1 = ((long)trx * 4096 + (long)r[0] * vx + (long)r[1] * vy + (long)r[2] * vz) >> 12;
                long m2 = ((long)trY * 4096 + (long)r[3] * vx + (long)r[4] * vy + (long)r[5] * vz) >> 12;
                long m3 = ((long)trz * 4096 + (long)r[6] * vx + (long)r[7] * vy + (long)r[8] * vz) >> 12;
                return ((int)m1 << 4, (-(int)m2) << 4, (int)m3 << 4);
            }
        }

        /// <summary>
        /// gUpdatePropTick.c:181-291 for the shipped flags 0x19 (fixed target, pitch, steering):
        /// target-id validation, desired angles, rate-limited steps, matrix rebuild and the +0x5C
        /// refresh. Returns the expected turret basis for the tick.
        /// </summary>
        public static int[] Tick(int dt, ref int yaw, ref int pitch, int heading, int speed,
            ref (int X, int Y, int Z) pos, (int Tx, int Ty, int Tz) attachment,
            short fx, short fy, short fz, bool targetValid, int tx, int ty, int tz)
        {
            int desiredYaw, desiredPitch;
            if (targetValid)
            {
                int dx = tx - pos.X;
                int dy = ty - pos.Y;
                int dz = tz - pos.Z;
                desiredYaw = LobMotion.Atan2(dx, dz) & 0xFFF;                       // :203
                int a = Math.Abs(dx), b = Math.Abs(dz);                             // :206-229
                if (a < b) (a, b) = (b, a);
                if ((a >> 1) < b)
                {
                    int c = a + b;
                    int v = (c << 6) + (c << 3) + (c << 1) + a + (b << 5);
                    b = a - b;
                    a = v >> 7;
                }
                int planar = a + (b >> 2) - (b >> 6);
                desiredPitch = (-(LobMotion.Atan2(dy, planar) << 12)) >> 12;
                if (desiredPitch < -512) desiredPitch = -512;
                else if (desiredPitch > 512) desiredPitch = 512;
            }
            else
            {
                desiredYaw = heading;                                               // :232-233
                desiredPitch = 0;
            }

            if (yaw != desiredYaw || pitch != desiredPitch)                         // :236
            {
                if (yaw != desiredYaw)
                    yaw = (yaw + Step(dt, speed, desiredYaw - yaw)) & 0xFFF;        // :250-258
                if (pitch != desiredPitch)
                    pitch = (pitch + Step(dt, speed, desiredPitch - pitch)) & 0xFFF; // :273-281
                int[] w = Rotation(yaw, pitch, 0);                                  // :282
                pos = Transform(attachment, w, fx, fy, fz);                         // :283-285
                return w;
            }
            return Rotation(yaw, pitch, 0);
        }

        private static int Step(int dt, int speed, int rawDiff)
        {
            int diff = rawDiff & 0xFFF;
            if (diff > 0x800) diff -= 0x1000;
            int step = dt * speed;
            int magnitude = Math.Abs(diff);
            if (magnitude < step) step = magnitude;
            return diff < 0 ? -step : step;
        }
    }
}
