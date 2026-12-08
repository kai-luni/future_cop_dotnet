using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;
using static FutureCop.Assets.Tests.LinkedTurretTrackingTests;

namespace FutureCop.Assets.Tests;

/// <summary>Path of a retail mission relative to the disc root, or null when it is absent.</summary>
internal static class RetailMissions
{
    public static string? Find(string relative)
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc is null ? null : Path.Combine(disc, relative);
        return path is not null && File.Exists(path) ? path : null;
    }
}

/// <summary>Skips a test that needs the retail mission <paramref name="mission"/> when it is absent.</summary>
public sealed class MissionFactAttribute : FactAttribute
{
    public MissionFactAttribute(string mission)
    {
        if (Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL") != "1" && RetailMissions.Find(mission) is null)
            Skip = $"Retail mission {mission} is absent.";
    }
}

/// <summary>
/// Todo 77 regressions for the type-6 linked prop (gHandleLinkedPropEntity for kind 6,
/// gGetEntityHandlerForType.c:64-69): the init branch of gInitObjectFromDef (func_8002C584) for a
/// kind without a child entity and the message-6 tick gUpdatePropTick (func_8002CC30) that
/// consumes the obj +0xC opcodes 0x29..0x2D (func_8002CB20). Every frame runs through
/// LevelScene.AdvanceSoloFrame and every command reaches the prop through the scene's command
/// routing (PurchasePadSystem) from the RPNS bytes the shipped missions carry.
/// </summary>
public class LinkedPropPlacementTests
{
    private const string M3B = "CW/M3B.MIS";
    private const string M4A1 = "CW/M4A1.MIS";

    private static void AdvanceOneSoloFrame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

    private static LevelScene ConftScene()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        return scene;
    }

    /// <summary>
    /// CONFT record 18 (the shipped type-8 defender: key-3 descriptor, speed 11, range 6144,
    /// mode 4 / kind 1) re-authored as the type-6 record of the same tACT: dispatch type 6, the
    /// first Cobj as the prop's own model, tACT +0x40 = 0x05 (fixed target + steering, no pitch).
    /// </summary>
    private static EntityRecord ConftType6(int id, int model, byte flags40, byte group = 0, int mode = -1, int kind = -1)
    {
        var shipped = MissionEntities.Parse(File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!))
            .Single(r => r.Id == 18 && r.Type == 8);
        byte[] src = (byte[])shipped.Source.Clone();
        src[0x04] = 6;                                        // dispatch type (obj +0x16)
        src[0x40] = flags40;                                  // st+0x40 option byte
        src[0x1D] = group;                                    // obj +0x17 group byte
        if (mode >= 0) src[0x35] = (byte)mode;                // +0xDE seed
        if (kind >= 0) BinaryPrimitives.WriteUInt16LittleEndian(src.AsSpan(0x36), (ushort)kind);   // +0xDC seed
        return shipped with
        {
            Id = id,
            Type = 6,
            Source = src,
            Resources = new[] { new ResourceReference("Cobj", model) },
        };
    }

    /// <summary>
    /// The shipped M3B receiver: record 55 (Cact, type 6, Cobj 12, tACT +0x40 = 0x04, speed word
    /// 614, range 2048, heading 0x200, key 1) is the only record tag 55 resolves to in M3B.MIS and
    /// the target of both shipped tag sends (RPNS pool 0x1f8 and 0x315). Spawned through the
    /// spawner (the Csac path of the same handler), its init follows the kind-6 branch of
    /// gInitObjectFromDef: no child entity, the position on the ground plus the lift, the heading
    /// matrix, +0xDF = 1 with +0xE8 = (614 * 16 / 218) >> 4 = 2, +0xEA = 2048, mode 0. With mode
    /// 0 the tick turns the prop by dt * speed every frame (gUpdatePropTick.c:188-191). On the
    /// second frame the mission's own scripts deliver the shipped stop send (record 213 script 0,
    /// pool 0x315: push 55, push 0x2D, push 0, op 56), which sets flag 0x04 and freezes the yaw,
    /// the basis and the +0x5C vertex; the shipped resume send at pool 0x1f8 (argument 1),
    /// executed from the mission bytes through the scene VM, clears it and the turn resumes, and
    /// the stop bytes freeze it again. The record's key-1 descriptor resolves in M3B's own attack
    /// table, so the slot is armed; with flag 1 and no fixed-target flag the mode-0 turn never
    /// reads the +0xB8 pair. Removing the dispatch call fails at the +0xDF assertion, removing
    /// the flag-0x04 return at the yaw assertion.
    /// </summary>
    [MissionFact(M3B)]
    public void ShippedM3BRecord55_Type6Prop_InitializesWithoutAChild_AndTheShippedTagSendsStopAndResumeItsTurn()
    {
        string mission = RetailMissions.Find(M3B)!;
        byte[] bytes = File.ReadAllBytes(mission);
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        var pads = scene.PurchasePads!;
        var shipped = MissionEntities.Parse(bytes).Single(r => r.Id == 55 && r.Type == 6);
        Assert.Equal(EntityContainer.Cact, shipped.Container);   // gLoadActorChunk creates it at load time
        Assert.Single(MissionEntities.Parse(bytes).Where(r => r.Id == 55));           // the only tag-55 record

        var sent = new List<(int, int, int)>();
        var prevTag = pads.VmState.OnCommandByTag;
        pads.VmState.OnCommandByTag = (tag, op, arg) => { sent.Add((tag, op, arg)); prevTag?.Invoke(tag, op, arg); };
        var unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(shipped with { Container = EntityContainer.Csac })!, 1));
        var prop = Assert.IsType<LinkedPropPlacement>(unit.LinkedProp);
        Assert.Null(unit.LinkedTurret);                       // kind 6 has no type-11 base
        var model = scene.ModelById(12)!;
        Assert.Same(model, prop.Model);                       // obj +0x28: the record's first Cobj
        Assert.Equal(0x200, prop.Heading);                    // st+0x38 -> +0xEC and +0xF2
        Assert.Equal(0x200, prop.Yaw);
        Assert.Equal(0, prop.Pitch);
        Assert.Equal(1, prop.PropFlags);                      // +0xDF: bit 4 of st+0x40 -> flag 1 only
        Assert.Equal(2, prop.Speed);                          // (614 * 16 / 218) >> 4
        Assert.Equal(2048, prop.Range);                       // st+0x3E -> +0xEA
        Assert.Equal(0, prop.Mode);                           // st+0x35 -> +0xDE
        Assert.Equal(0, prop.Kind);                           // st+0x36 -> +0xDC
        Assert.Equal(0, prop.Timer);
        Assert.Null(prop.Found);
        Assert.Null(prop.Target);
        Assert.Equal(1, (int)prop.Slot.Definition!.Key);          // st+0x24 key 1 resolves in M3B's table
        int ground = LevelGround.PlacementHeight(scene.Map, shipped.X, shipped.Z, -1) ?? 0;
        Assert.Equal(shipped.X, prop.Pose.Tx);                // obj +0x50 x/z from the record
        Assert.Equal(shipped.Z, prop.Pose.Tz);
        Assert.Equal(ground, prop.Pose.Ty);                   // st+0x34 = 0 -> rank -1, lift 0
        Assert.Equal((prop.Pose.Tx, prop.Pose.Ty, prop.Pose.Tz), (unit.X, unit.Y, unit.Z));
        var frame = model.FrameBounds[0];
        int[] spawnBasis = Ps1.Rotation(0x200, 0, 0);
        Assert.Equal(spawnBasis, prop.Pose.W);
        Assert.Equal(spawnBasis, LevelScene.UnitBasisOf(unit));
        var spawnVertex = Ps1.Transform((prop.Pose.Tx, prop.Pose.Ty, prop.Pose.Tz), spawnBasis, frame[0], frame[1], frame[2]);
        Assert.Equal(spawnVertex, prop.ReferenceVertex);

        // :188-191 then :250-258: aim at (yaw + 0x800) & 0xFFF, one step of min(8 * 2, 0x800).
        AdvanceOneSoloFrame(scene);
        Assert.Equal((0x200 + RetailClock.LocomotionTicks * 2) & 0xFFF, prop.Yaw);
        int yaw = prop.Yaw;
        Assert.Equal(Ps1.Rotation(yaw, 0, 0), LevelScene.UnitBasisOf(unit));
        var turnedBasis = prop.Pose.W.ToArray();
        var turnedVertex = prop.ReferenceVertex;

        // The mission's own scripts deliver the shipped stop on the next frame: record 213
        // (type 95) runs script 0 (pool 0x30d), whose tag send of 0x2D with argument 0 is the
        // only shipped argument-0 send for tag 55. The tick stores flag 0x04 and the turn stops.
        AdvanceOneSoloFrame(scene);
        Assert.Equal(new[] { (55, 0x2D, 0) }, sent);
        Assert.Equal(0, pads.QueuedCommandCount(unit));           // consumed by the frame's message 6
        Assert.Equal(5, prop.PropFlags);                          // asm 0x8002CBB0: ori 0x4
        Assert.Equal(yaw, prop.Yaw);
        for (int tick = 0; tick < 3; tick++)
        {
            AdvanceOneSoloFrame(scene);
            Assert.Equal(yaw, prop.Yaw);                          // :173 skips the steering block
            Assert.Equal(turnedBasis, prop.Pose.W);
            Assert.Equal(turnedBasis, LevelScene.UnitBasisOf(unit));
            Assert.Equal(turnedVertex, prop.ReferenceVertex);
        }
        Assert.Single(sent);                                      // the mission does not send again

        // The shipped resume send at pool 0x1f8 (script 0x1f3 of record 172): B7 AD 81 38.
        var pool = RpnsPool.Extract(bytes)!;
        byte[] resume = pool.Slice(0x1f8)[..4].ToArray();
        Assert.Equal(new byte[] { 0xB7, 0xAD, 0x81, 0x38 }, resume);
        RpnsScriptVm.Execute(resume, pads.VmState);
        Assert.Equal(1, pads.QueuedCommandCount(unit));           // func_8004DC64 -> 8004DA84.c:81-87
        Assert.Same(pads.CommandQueueOf(unit), unit.CommandQueue);
        Assert.Equal(5, prop.PropFlags);                          // nothing runs before the tick
        AdvanceOneSoloFrame(scene);
        Assert.Equal(1, prop.PropFlags);                          // asm 0x8002CB9C: andi 0xFB
        Assert.Equal(0, pads.QueuedCommandCount(unit));           // func_8002A5B4 removed the slot
        Assert.Equal((yaw + RetailClock.LocomotionTicks * 2) & 0xFFF, prop.Yaw);
        Assert.Equal(Ps1.Rotation(prop.Yaw, 0, 0), LevelScene.UnitBasisOf(unit));

        // The shipped stop send at pool 0x315 (B7 AD 80 38), executed from the mission bytes.
        byte[] stop = pool.Slice(0x315)[..4].ToArray();
        Assert.Equal(new byte[] { 0xB7, 0xAD, 0x80, 0x38 }, stop);
        RpnsScriptVm.Execute(stop, pads.VmState);
        Assert.Equal(1, pads.QueuedCommandCount(unit));
        AdvanceOneSoloFrame(scene);
        Assert.Equal(5, prop.PropFlags);
        Assert.Equal(0, pads.QueuedCommandCount(unit));
        Assert.Equal(Ps1.Rotation(prop.Yaw, 0, 0), LevelScene.UnitBasisOf(unit));
        int stopped = prop.Yaw;
        AdvanceOneSoloFrame(scene);
        Assert.Equal(stopped, prop.Yaw);
    }

    /// <summary>
    /// Scheduler and animation order under flag 0x04 (gUpdatePropTick.c:170-173, :293-296) on a
    /// type-6 prop with an armed descriptor. CONFT record 18 re-authored as type 6 with the
    /// animated model 49 (eleven frames, one clip) and the fixed-target flags: the walker in
    /// range is acquired by the scheduler step that precedes the flag test, the yaw, basis and
    /// vertex stay frozen while the bit is set, and the animation step at the end of the tick
    /// still advances the track. Argument 1 resumes the tracking. Removing the dispatch call fails
    /// at the +0xDF assertion, removing the early return at the yaw assertion while the pair is
    /// valid, removing the animation step at the Elapsed assertion.
    /// </summary>
    [ConftFact]
    public void ConftType6Prop_Flag04Command_SkipsSteeringWhileSchedulerStillAcquires_AndAnimationStillAdvances()
    {
        var scene = ConftScene();
        var spawner = scene.CsacSpawner!;
        var pads = scene.PurchasePads!;
        Assert.True(scene.ModelById(49)!.AnimationClips.Count > 0);
        var unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(ConftType6(0x1F1B, 49, 0x05))!, 1));
        var prop = Assert.IsType<LinkedPropPlacement>(unit.LinkedProp);
        var anim = Assert.IsType<UnitAnimation>(unit.Animation);
        Assert.True(anim.IsAnimated);
        int heading = prop.Heading;
        int[] spawnBasis = prop.Pose.W.ToArray();
        var spawnVertex = prop.ReferenceVertex;
        Assert.Equal(0x11, prop.PropFlags);                      // 0x10 fixed target | 1 steering
        Assert.Equal(11, prop.Speed);
        Assert.Equal(4, prop.Mode);
        Assert.Equal(1, prop.Kind);
        Assert.NotNull(prop.Slot.Definition);
        Assert.NotSame(AttackDefinition.Phantom, prop.Slot.Definition);   // CONFT key 3
        Assert.Null(prop.Target);                                // the walker is far outside the range

        // The tag send for this record: push 0x1F1B (op 3), push 0x2D, push 0, op 56.
        RpnsScriptVm.Execute(new byte[] { 0x03, 0x1F, 0x1B, 0xAD, 0x80, 0x38, 0x00 }, pads.VmState);
        Assert.Equal(1, pads.QueuedCommandCount(unit));
        AdvanceOneSoloFrame(scene);
        Assert.Equal(0x15, prop.PropFlags);
        Assert.Equal(0, pads.QueuedCommandCount(unit));
        Assert.Equal(heading, prop.Yaw);
        Assert.Equal(RetailClock.LocomotionTicks, anim.Track.Elapsed);   // :293-296: one advance of dt

        // The scheduler keeps running under the bit: the in-range walker is acquired.
        var walker = scene.Walker!;
        var capture = (valid: false, id: 0);
        unit.MessageHandler = (_, message, _, _) =>
        {
            if (message == LiveObjectRegistry.MessageFrameTick)
            {
                capture.valid = prop.Target is { } t && prop.TargetId == t.Id;
                capture.id = prop.Target?.Id ?? 0;
            }
            return 0;
        };
        int elapsed = anim.Track.Elapsed;
        for (int tick = 0; tick < 100 && !capture.valid; tick++)
        {
            walker.X = unit.X + 15000 + (tick % 5) * 1000;
            walker.Y = unit.Y + 2500 + (tick % 5) * 300;
            walker.Z = unit.Z + 5000 - (tick % 5) * 1500;
            AdvanceOneSoloFrame(scene);
            // :173 skips the steering block; :293-296 still advances the animation by dt.
            Assert.Equal(heading, prop.Yaw);
            Assert.Equal(0, prop.Pitch);
            Assert.Equal(spawnBasis, prop.Pose.W);
            Assert.Equal(spawnBasis, LevelScene.UnitBasisOf(unit));
            Assert.Equal(spawnVertex, prop.ReferenceVertex);
            Assert.Equal(elapsed + RetailClock.LocomotionTicks, anim.Track.Elapsed);
            elapsed = anim.Track.Elapsed;
        }
        Assert.True(capture.valid, "the scheduler did not acquire the in-range walker under flag 0x04");
        Assert.Equal(scene.Actor.Id, capture.id);
        Assert.Equal(scene.Actor.Id, prop.TargetId);

        // asm 0x8002CB9C: a non-zero argument clears the bit; the tracking resumes.
        Assert.True(pads.SendEntityCommand(unit, 0x2D, 1));
        AdvanceOneSoloFrame(scene);
        Assert.Equal(0x11, prop.PropFlags);
        Assert.Equal(0, pads.QueuedCommandCount(unit));
        Assert.NotEqual(heading, prop.Yaw);
        Assert.NotEqual(spawnBasis, prop.Pose.W);
        Assert.Equal(elapsed + RetailClock.LocomotionTicks, anim.Track.Elapsed);
    }

    /// <summary>
    /// The shipped M4A1 group send (pool 0x57d: push 32, push 0x2D, push 0, op 57) addresses
    /// group 32, whose type-6 members 396 and 421 are searching props (tACT +0x40 = 0x04, mode 1,
    /// kind 1: the player walker's class, speed 1, range 8192). Two CONFT type-6 records
    /// re-authored with that option byte and mode/kind, one of group 32 and one of group 7, find
    /// the walker placed inside the range through their own 1500-tick search and turn towards it
    /// every frame. The shipped bytes then reach only the group-32 unit through the scene's group
    /// walk, and its tick freezes the yaw under flag 0x04 while the other unit keeps turning;
    /// argument 1 resumes the member. Removing the group walk fails at the queue assertion,
    /// removing the flag-0x04 return at the frozen-yaw assertion.
    /// </summary>
    [MissionFact(M4A1)]
    public void ShippedM4A1GroupSend_FreezesTheSearchSteeringOfAGroup32Type6Prop_AndSkipsOtherGroups()
    {
        string mission = RetailMissions.Find(M4A1)!;
        byte[] bytes = File.ReadAllBytes(mission);
        var pool = RpnsPool.Extract(bytes)!;
        byte[] send = pool.Slice(0x57d)[..4].ToArray();
        Assert.Equal(new byte[] { 0xA0, 0xAD, 0x80, 0x39 }, send);   // push 32, push 0x2D, push 0, op 57
        var members = MissionEntities.Parse(bytes).Where(r => r.U8(0x1D) == 32).ToList();
        Assert.Equal(new[] { 396, 399, 421 }, members.Select(r => r.Id).OrderBy(id => id).ToArray());
        Assert.All(members.Where(r => r.Type == 6), r => Assert.Equal(0x04, r.U8(0x40)));

        var scene = ConftScene();
        var spawner = scene.CsacSpawner!;
        var pads = scene.PurchasePads!;
        EntityRecord Searching(int id, byte group) => ConftType6(id, 20, 0x04, group, mode: 1, kind: 1);
        var member = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(Searching(0x1F1C, 32))!, 1));
        var other = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(Searching(0x1F1D, 7))!, 1));
        var prop = Assert.IsType<LinkedPropPlacement>(member.LinkedProp);
        var otherProp = Assert.IsType<LinkedPropPlacement>(other.LinkedProp);
        Assert.Equal(1, prop.PropFlags);
        Assert.Equal(1, prop.Mode);
        Assert.Equal(1, prop.Kind);
        int heading = prop.Heading;
        Assert.Equal(heading, otherProp.Heading);
        var walker = scene.Walker!;
        static int StepTowards(int from, int to, int speed)
        {
            int diff = (to - from) & 0xFFF;
            if (diff > 0x800) diff -= 0x1000;
            int step = Math.Min(RetailClock.LocomotionTicks * speed, Math.Abs(diff));
            return (from + (diff < 0 ? -step : step)) & 0xFFF;
        }
        void PlaceWalker()
        {
            walker.X = member.X + 15000;
            walker.Y = member.Y + 2500;
            walker.Z = member.Z + 5000;
        }
        // :193-198: the first tick runs the search (timer 0) and both props steer at the walker.
        PlaceWalker();
        AdvanceOneSoloFrame(scene);
        Assert.Equal(scene.Actor.Id, prop.Found!.Id);
        Assert.Equal(scene.Actor.Id, otherProp.Found!.Id);
        Assert.Equal(1500, prop.Timer);
        int bearing = LobMotion.Atan2(prop.Found.Vec5CX - prop.ReferenceVertex.X,
            prop.Found.Vec5CZ - prop.ReferenceVertex.Z) & 0xFFF;             // :210
        Assert.NotEqual(heading, bearing);
        Assert.Equal(StepTowards(heading, bearing, 11), prop.Yaw);
        Assert.Equal(StepTowards(heading, bearing, 11), otherProp.Yaw);

        // The shipped group send reaches the group-32 member only.
        RpnsScriptVm.Execute(send, pads.VmState);
        Assert.Equal(1, pads.QueuedCommandCount(member));         // func_8004DD68.c:42-46
        Assert.Equal(0, pads.QueuedCommandCount(other));          // group 7 is not addressed
        PlaceWalker();
        AdvanceOneSoloFrame(scene);
        Assert.Equal(5, prop.PropFlags);                          // asm 0x8002CBB0
        Assert.Equal(0, pads.QueuedCommandCount(member));
        Assert.Equal(StepTowards(StepTowards(heading, bearing, 11), bearing, 11), otherProp.Yaw);
        int frozen = prop.Yaw;
        Assert.NotEqual(frozen, otherProp.Yaw);
        for (int tick = 0; tick < 3; tick++)
        {
            PlaceWalker();
            AdvanceOneSoloFrame(scene);
            Assert.Equal(frozen, prop.Yaw);                        // :173 skips the search steering
            Assert.Equal(scene.Actor.Id, prop.Found!.Id);         // the search itself still caches
            Assert.Equal(Ps1.Rotation(frozen, 0, 0), LevelScene.UnitBasisOf(member));
        }

        // asm 0x8002CB9C: a non-zero argument clears the bit; the member steers again.
        Assert.True(pads.SendEntityCommand(member, 0x2D, 1));
        PlaceWalker();
        AdvanceOneSoloFrame(scene);
        Assert.Equal(1, prop.PropFlags);
        Assert.NotEqual(frozen, prop.Yaw);
        Assert.Equal(Ps1.Rotation(prop.Yaw, 0, 0), LevelScene.UnitBasisOf(member));
    }

    /// <summary>
    /// The queue walk of func_8002CB20 on a type-6 prop without a model (first Cobj 0: obj +0x28
    /// is null, so the model guard of gUpdatePropTick.c:171 returns) - the vectors of
    /// tests/host/leaf_fewmore_b_harness.c (8002CB20): a foreign 0x79 stays queued, 0x2B stores
    /// mode 3 / kind 71, 0x2D with argument 0 sets flag 0x04 and 0x2E is consumed without a model
    /// rebind because the type byte is 6, not 0x1E (asm 0x8002CBC4). A consumed slot behind the
    /// foreign one is compacted over it; four foreign opcodes stay intact. The scheduler stays
    /// suppressed behind the guard.
    /// </summary>
    [ConftFact]
    public void ConftType6PropWithoutModel_ConsumesVariantCommandsBeforeTheModelGuard_ForeignOpcodesStay()
    {
        var scene = ConftScene();
        var spawner = scene.CsacSpawner!;
        var pads = scene.PurchasePads!;
        var unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(ConftType6(0x1F1E, 0, 0x07))!, 1));
        var prop = Assert.IsType<LinkedPropPlacement>(unit.LinkedProp);
        var queue = pads.CommandQueueOf(unit);
        ushort frameAcc = prop.Slot.FrameAcc24;
        Assert.Null(prop.Model);
        Assert.Equal(0x19, prop.PropFlags);
        Assert.Equal(4, prop.Mode);                              // gInitObjectFromDef.c:377 seed
        Assert.Equal(1, prop.Kind);                              // gInitObjectFromDef.c:378 seed

        Assert.True(pads.SendEntityCommand(unit, 0x79, 0xE1));
        Assert.True(pads.SendEntityCommand(unit, 0x2B, 71));
        Assert.True(pads.SendEntityCommand(unit, 0x2D, 0));
        Assert.True(pads.SendEntityCommand(unit, 0x2E, 3));
        Assert.Equal(4, queue.Count);
        AdvanceOneSoloFrame(scene);
        Assert.Equal(3, prop.Mode);
        Assert.Equal(71, prop.Kind);
        Assert.Equal(0x1D, prop.PropFlags);
        Assert.Equal(((byte)0x79, (byte)0xE1), queue[0]);
        Assert.Equal(1, queue.Count);
        Assert.Null(prop.Model);
        Assert.Null(prop.Slot.Target18);
        Assert.Equal(frameAcc, prop.Slot.FrameAcc24);

        Assert.True(pads.SendEntityCommand(unit, 0x2D, 1));
        Assert.Equal(2, queue.Count);
        AdvanceOneSoloFrame(scene);
        Assert.Equal(0x19, prop.PropFlags);
        Assert.Equal(1, queue.Count);
        Assert.Equal(((byte)0x79, (byte)0xE1), queue[0]);

        Assert.True(pads.SendEntityCommand(unit, 0x7A, 0xE2));
        Assert.True(pads.SendEntityCommand(unit, 0x7B, 0xE3));
        Assert.True(pads.SendEntityCommand(unit, 0x7C, 0xE4));
        Assert.Equal(4, queue.Count);
        AdvanceOneSoloFrame(scene);
        Assert.Equal(4, queue.Count);
        Assert.Equal(((byte)0x7C, (byte)0xE4), queue[3]);
        Assert.Equal(0x19, prop.PropFlags);
        Assert.Equal(3, prop.Mode);
        Assert.Equal(71, prop.Kind);
    }

    /// <summary>
    /// Production load-to-frame regression for the shipped CW/M3B.MIS Cact type-6 record 55:
    /// boots LevelScene through normal mode initialization (EnableMechMovement + EnableFiring)
    /// with no simulated Csac container mutation or manual spawner registration/TrySpawn.
    /// Proves CactLinkedPropLoader places record 55 into EntityWorld at scene load with its
    /// original record id/type/fields, observes the shipped zone-213 stop send (pool 0x315) and
    /// zone-172 resume send (pool 0x1f8) through AdvanceSoloFrame, and independently detects
    /// loader removal, command-dispatch bypass, and steering/flag-0x04 bypass.
    /// </summary>
    [MissionFact(M3B)]
    public void ShippedM3BRecord55_CactLoad_RegistersAtSceneLoadAndSteersUnderShippedRpnsSends()
    {
        string mission = RetailMissions.Find(M3B)!;
        byte[] bytes = File.ReadAllBytes(mission);
        var shipped = MissionEntities.Parse(bytes).Single(r => r.Id == 55 && r.Type == 6);
        Assert.Equal(EntityContainer.Cact, shipped.Container);

        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();

        // No fake Csac slot or spawned Csac unit for record 55.
        var spawner = scene.CsacSpawner!;
        Assert.DoesNotContain(spawner.Slots, s => s.Record.Id == 55);
        Assert.DoesNotContain(spawner.SpawnedUnits, u => u.RecordId == 55);

        // Loader check: removing CactLinkedPropLoader fails here.
        var entity = Assert.Single(scene.Entities!.Units.OfType<CactLinkedPropEntity>(), e => e.RecordId == 55);
        Assert.Equal(EntityContainer.Cact, entity.Record.Container);
        Assert.Equal(6, entity.DispatchType);
        Assert.True(entity.RuntimeId > 0);
        Assert.Equal(0u, entity.Flags & LiveEntity.SpawnedUnitFlag);
        Assert.Equal(0, entity.Group);

        var prop = entity.Placement;
        var model = scene.ModelById(12)!;
        Assert.Same(model, prop.Model);
        Assert.Equal(0x200, prop.Heading);
        Assert.Equal(0x200, prop.Yaw);
        Assert.Equal(0, prop.Pitch);
        Assert.Equal(1, prop.PropFlags);
        Assert.Equal(2, prop.Speed);
        Assert.Equal(2048, prop.Range);
        Assert.Equal(0, prop.Mode);
        Assert.Equal(0, prop.Kind);
        Assert.Equal(0, prop.Timer);
        Assert.Equal(1, (int)prop.Slot.Definition!.Key);
        int ground = LevelGround.PlacementHeight(scene.Map, shipped.X, shipped.Z, -1) ?? 0;
        Assert.Equal(shipped.X, entity.X);
        Assert.Equal(ground, entity.Y);
        Assert.Equal(shipped.Z, entity.Z);
        int[] spawnBasis = Ps1.Rotation(0x200, 0, 0);
        var frame = model.FrameBounds[0];
        var spawnVertex = Ps1.Transform((entity.X, entity.Y, entity.Z), spawnBasis, frame[0], frame[1], frame[2]);
        Assert.Equal(spawnBasis, prop.Pose.W);
        Assert.Equal(spawnVertex, prop.ReferenceVertex);

        var pads = scene.PurchasePads!;
        var sent = new List<(int Tag, int Op, int Arg)>();
        var prevTag = pads.VmState.OnCommandByTag;
        pads.VmState.OnCommandByTag = (tag, op, arg) =>
        {
            if (tag == 55) sent.Add((tag, op, arg));
            prevTag?.Invoke(tag, op, arg);
        };

        // Frame 1 at player spawn (inside shipped zone 213): BroadcastMessage6 runs before
        // RunMapZoneTriggers, and record 55 is outside ActiveRange (0x38000), so zone 213's
        // shipped script (0x30d / pool 0x315) enqueues (55, 0x2D, 0) onto the live Cact entity.
        AdvanceOneSoloFrame(scene);
        Assert.Equal(new[] { (55, 0x2D, 0) }, sent);
        Assert.Equal(1, pads.QueuedCommandCount(entity));
        Assert.Same(pads.CommandQueueOf(entity), entity.CommandQueue);
        Assert.Equal(1, prop.PropFlags);
        Assert.Equal(0x200, prop.Yaw);

        // Move player within ActiveRange of record 55 (outside zone 172) so CullActiveSolo admits
        // Cact 55 and BroadcastMessage6 ticks it: DispatchModelVariantCommands consumes (0x2D, 0),
        // setting flag 0x04, and the flag-0x04 guard skips the mode-0 turn.
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (entity.X, entity.Y, entity.Z);
        AdvanceOneSoloFrame(scene);
        Assert.Equal(0, pads.QueuedCommandCount(entity));
        Assert.Equal(5, prop.PropFlags);
        Assert.Equal(0x200, prop.Yaw);
        Assert.Equal(spawnBasis, prop.Pose.W);
        Assert.Equal(spawnVertex, prop.ReferenceVertex);

        for (int tick = 0; tick < 2; tick++)
        {
            AdvanceOneSoloFrame(scene);
            Assert.Equal(0x200, prop.Yaw);
            Assert.Equal(spawnBasis, prop.Pose.W);
            Assert.Equal(spawnVertex, prop.ReferenceVertex);
        }

        // Move player into shipped zone 172 (flags=0x4, RequiresWalkerMode) and press L1 across
        // two solo frames (RunEntityWorldTick decodes the L1 edge for the next frame's zone scan).
        var zone172 = pads.ActiveMapZones.Single(z => z.RecordId == 172);
        (walker.X, walker.Y, walker.Z) = (zone172.WorldX, zone172.WorldY, zone172.WorldZ);
        uint l1Word = MechInput.TranslatePadButtons(
            MechInput.MapPadButtons((ushort)PadButtons.L1, PadMapping.Default), 1, 0);
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, l1Word, AnalogPad.Digital);
        Assert.Single(sent);
        AdvanceOneSoloFrame(scene);
        Assert.Equal(new[] { (55, 0x2D, 0), (55, 0x2D, 1), (55, 0x3E, 0) }, sent);
        Assert.Equal(2, pads.QueuedCommandCount(entity));
        Assert.Equal(5, prop.PropFlags);
        Assert.Equal(0x200, prop.Yaw);

        // Next frame consumes (0x2D, 1): flag 0x04 clears, foreign (0x3E, 0) stays queued,
        // and mode-0 steering turns by dt * 2.
        AdvanceOneSoloFrame(scene);
        Assert.Equal(1, pads.QueuedCommandCount(entity));
        Assert.Equal(((byte)0x3E, (byte)0), pads.CommandQueueOf(entity)[0]);
        Assert.Equal(1, prop.PropFlags);
        int expectedYaw1 = (0x200 + RetailClock.LocomotionTicks * 2) & 0xFFF;
        Assert.Equal(expectedYaw1, prop.Yaw);
        Assert.Equal(Ps1.Rotation(expectedYaw1, 0, 0), prop.Pose.W);
        Assert.NotEqual(spawnVertex, prop.ReferenceVertex);

        AdvanceOneSoloFrame(scene);
        int expectedYaw2 = (expectedYaw1 + RetailClock.LocomotionTicks * 2) & 0xFFF;
        Assert.Equal(expectedYaw2, prop.Yaw);

        // Execute shipped stop bytes (pool 0x315) again and verify steering freezes at expectedYaw2.
        var pool = RpnsPool.Extract(bytes)!;
        byte[] stopBytes = pool.Slice(0x315)[..4].ToArray();
        Assert.Equal(new byte[] { 0xB7, 0xAD, 0x80, 0x38 }, stopBytes);
        RpnsScriptVm.Execute(stopBytes, pads.VmState);
        Assert.Equal(2, pads.QueuedCommandCount(entity));
        AdvanceOneSoloFrame(scene);
        Assert.Equal(1, pads.QueuedCommandCount(entity));
        Assert.Equal(((byte)0x3E, (byte)0), pads.CommandQueueOf(entity)[0]);
        Assert.Equal(5, prop.PropFlags);
        Assert.Equal(expectedYaw2, prop.Yaw);
        AdvanceOneSoloFrame(scene);
        Assert.Equal(expectedYaw2, prop.Yaw);
    }

    /// <summary>
    /// Production load-to-frame regression for CW/M4A1.MIS group 32: boots real LevelScene,
    /// verifies all 35 shipped Cact type-6 records (including group-32 396 and 421, and ground
    /// type-6 163) load in archive order into EntityWorld, lets zone 409 burst-spawn Csac type-20
    /// record 399, verifies 396 and 421 acquire the walker and steer while live, then executes the
    /// shipped group-32 send (pool 0x57d: push 32, push 0x2D, push 0, op 57): 396 and 421 consume
    /// 0x2D and freeze steering while non-group-32 Cact 163 is untouched and live type-20 399
    /// keeps (0x2D, 0) unconsumed in its CommandQueue.
    /// </summary>
    [MissionFact(M4A1)]
    public void ShippedM4A1Group32_CactLoad_Reaches396And421AndLeavesType20_399Unaffected()
    {
        string mission = RetailMissions.Find(M4A1)!;
        byte[] bytes = File.ReadAllBytes(mission);
        var pool = RpnsPool.Extract(bytes)!;
        byte[] groupSend = pool.Slice(0x57d)[..4].ToArray();
        Assert.Equal(new byte[] { 0xA0, 0xAD, 0x80, 0x39 }, groupSend);

        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();

        var expectedCact6Ids = MissionEntities.Parse(bytes)
            .Where(r => r.Container == EntityContainer.Cact && r.Type == 6)
            .Select(r => r.Id)
            .ToArray();
        var loaded = scene.Entities!.Units.OfType<CactLinkedPropEntity>().ToList();
        Assert.Equal(expectedCact6Ids, loaded.Select(e => e.RecordId).ToArray());

        var prop396 = loaded.Single(e => e.RecordId == 396);
        var prop421 = loaded.Single(e => e.RecordId == 421);
        var prop163 = loaded.Single(e => e.RecordId == 163);
        Assert.Equal(32, prop396.Group);
        Assert.Equal(32, prop421.Group);
        Assert.Equal(0, prop163.Group);
        Assert.Equal(0x20, prop163.Placement.PropFlags & 0x20); // tACT +0x40 = 0x14 -> ground object
        Assert.Equal(1, prop396.Placement.PropFlags);
        Assert.Equal(1, prop396.Placement.Mode);
        Assert.Equal(1, prop396.Placement.Kind);
        Assert.Equal(1, prop421.Placement.PropFlags);
        Assert.Equal(1, prop421.Placement.Mode);
        Assert.Equal(1, prop421.Placement.Kind);

        // Place walker inside zone 409 (near 396, 421, and Csac 399): 396 and 421 find the walker
        // and begin steering toward it, while zone 409's script 0x21a burst-spawns Csac 399.
        var pads = scene.PurchasePads!;
        var zone409 = pads.ActiveMapZones.Single(z => z.RecordId == 409);
        var walker = new MechBody { X = zone409.WorldX, Y = zone409.WorldY, Z = zone409.WorldZ, Form = 0 };
        scene.AttachWalker(walker);
        static void StepFrame(LevelScene s) =>
            s.AdvanceSoloFrame(RetailClock.LocomotionTicks, 0, 0, AnalogPad.Digital);

        StepFrame(scene);
        Assert.Equal(scene.Actor.Id, prop396.Placement.Found?.Id);
        Assert.Equal(scene.Actor.Id, prop421.Placement.Found?.Id);
        int yaw396Frame1 = prop396.Placement.Yaw;
        int yaw421Frame1 = prop421.Placement.Yaw;
        Assert.NotEqual(prop396.Placement.Heading, yaw396Frame1);
        Assert.NotEqual(prop421.Placement.Heading, yaw421Frame1);

        var unit399 = Assert.Single(scene.CsacSpawner!.SpawnedUnits, u => u.RecordId == 399);
        Assert.Equal(20, unit399.DispatchType);
        Assert.IsType<MountedTurretCarrier>(unit399.RuntimeObject);
        Assert.Equal(0, pads.QueuedCommandCount(unit399));

        // Second frame confirms ongoing steering before the group send.
        (walker.X, walker.Y, walker.Z) = (zone409.WorldX, zone409.WorldY, zone409.WorldZ);
        StepFrame(scene);
        int yaw396BeforeStop = prop396.Placement.Yaw;
        int yaw421BeforeStop = prop421.Placement.Yaw;
        Assert.NotEqual(yaw396Frame1, yaw396BeforeStop);
        Assert.NotEqual(yaw421Frame1, yaw421BeforeStop);

        // Deliver shipped group-32 stop send (pool 0x57d) while 396, 421, and 399 are all live.
        // Note: zone 409's 0x21a script also sent (421, 0x1E, 1) to prop421, which stays queued
        // past DispatchModelVariantCommands alongside the newly queued (0x2D, 0).
        Assert.Equal(1, pads.QueuedCommandCount(prop421));
        Assert.Equal(((byte)0x1E, (byte)1), pads.CommandQueueOf(prop421)[0]);
        RpnsScriptVm.Execute(groupSend, pads.VmState);
        Assert.Equal(1, pads.QueuedCommandCount(prop396));
        Assert.Equal(2, pads.QueuedCommandCount(prop421));
        Assert.Equal(1, pads.QueuedCommandCount(unit399));
        Assert.Equal(0, pads.QueuedCommandCount(prop163));

        // Next 3 frames: 396 and 421 consume (0x2D, 0), set flag 0x04, and freeze steering even as
        // the walker moves (421's foreign 0x1E stays queued); type-20 399 leaves (0x2D, 0) unconsumed.
        for (int tick = 0; tick < 3; tick++)
        {
            (walker.X, walker.Y, walker.Z) = (zone409.WorldX + (tick + 1) * 1000, zone409.WorldY, zone409.WorldZ);
            StepFrame(scene);
            Assert.Equal(0, pads.QueuedCommandCount(prop396));
            Assert.Equal(1, pads.QueuedCommandCount(prop421));
            Assert.Equal(((byte)0x1E, (byte)1), pads.CommandQueueOf(prop421)[0]);
            Assert.Equal(5, prop396.Placement.PropFlags);
            Assert.Equal(5, prop421.Placement.PropFlags);
            Assert.Equal(yaw396BeforeStop, prop396.Placement.Yaw);
            Assert.Equal(yaw421BeforeStop, prop421.Placement.Yaw);
            Assert.Equal(1, pads.QueuedCommandCount(unit399));
            Assert.Equal(((byte)0x2D, (byte)0), pads.CommandQueueOf(unit399)[0]);
        }

        // Resume group 32 (arg 1), then retire 399 so its shipped retire script (0x577, which
        // includes pool 0x57d) runs through EntityWorld and freezes 396 and 421 again.
        RpnsScriptVm.Execute(new byte[] { 0xA0, 0xAD, 0x81, 0x39, 0x00 }, pads.VmState);
        (walker.X, walker.Y, walker.Z) = (zone409.WorldX, zone409.WorldY, zone409.WorldZ);
        StepFrame(scene);
        Assert.Equal(1, prop396.Placement.PropFlags);
        Assert.Equal(1, prop421.Placement.PropFlags);
        int yaw396Resumed = prop396.Placement.Yaw;
        int yaw421Resumed = prop421.Placement.Yaw;
        Assert.NotEqual(yaw396BeforeStop, yaw396Resumed);
        Assert.NotEqual(yaw421BeforeStop, yaw421Resumed);

        LiveEntity.Retire(unit399, scene.Entities!);
        Assert.Equal(1, prop396.Placement.PropFlags);
        Assert.Equal(2, pads.QueuedCommandCount(prop396)); // 0x577 queues (0x2D, 0) and (0x1E, 0)
        Assert.Equal(3, pads.QueuedCommandCount(prop421)); // (0x1E, 1), (0x2D, 0), (0x1E, 0)
        (walker.X, walker.Y, walker.Z) = (zone409.WorldX + 4000, zone409.WorldY, zone409.WorldZ);
        StepFrame(scene);
        Assert.Equal(5, prop396.Placement.PropFlags);
        Assert.Equal(5, prop421.Placement.PropFlags);
        Assert.Equal(1, pads.QueuedCommandCount(prop396)); // 0x2D consumed; 0x1E stays queued
        Assert.Equal(((byte)0x1E, (byte)0), pads.CommandQueueOf(prop396)[0]);
        Assert.Equal(2, pads.QueuedCommandCount(prop421)); // 0x2D consumed; both 0x1E stay queued
        Assert.Equal(yaw396Resumed, prop396.Placement.Yaw);
        Assert.Equal(yaw421Resumed, prop421.Placement.Yaw);
    }
}
