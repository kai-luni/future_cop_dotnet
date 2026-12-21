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
    private const string M3A = "CW/M3A.MIS";
    private const string M4A1 = "CW/M4A1.MIS";
    private const string M1A1 = "CW/M1A1.MIS";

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

        // Next frame: the entry pass of func_8004CECC applies (0x3E, 0) at :179 - the arm stores the
        // argument at obj+0x23 (8004CECC.c:111-113) and compacts the pair - and the prop tick of :180
        // then consumes (0x2D, 1): flag 0x04 clears and mode-0 steering turns by dt * 2.
        AdvanceOneSoloFrame(scene);
        Assert.Equal(0, pads.QueuedCommandCount(entity));
        Assert.Equal(0, entity.Word23);                          // the shipped argument is 0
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
        Assert.Equal(1, pads.QueuedCommandCount(entity));
        AdvanceOneSoloFrame(scene);
        Assert.Equal(0, pads.QueuedCommandCount(entity));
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
            .Where(r => r.Container == EntityContainer.Cact && CactLinkedPropEntity.EntityTypes.Contains(r.Type))
            .Select(r => r.Id)
            .ToArray();
        var loaded = scene.Entities!.Units.OfType<CactLinkedPropEntity>().ToList();
        // Every Cact record of a kind gGetEntityHandlerForType.c:64-69 routes to
        // gHandleLinkedPropEntity loads in archive order (gLoadActorChunk 8004D6D4.c:145-164).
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
        // Zone 409's 0x21a script ran after BroadcastMessage6, queueing (0x1E, 1) on prop421
        // before the next frame's scheduler pass applies it.
        Assert.Equal(1, pads.QueuedCommandCount(prop421));
        Assert.Equal(((byte)0x1E, (byte)1), pads.CommandQueueOf(prop421)[0]);
        Assert.Equal(0x100, prop421.Placement.Slot.Flags & 0x100);

        var unit399 = Assert.Single(scene.CsacSpawner!.SpawnedUnits, u => u.RecordId == 399);
        Assert.Equal(20, unit399.DispatchType);
        Assert.IsType<MountedTurretCarrier>(unit399.RuntimeObject);
        Assert.Equal(0, pads.QueuedCommandCount(unit399));

        // Second frame confirms ongoing steering before the group send; prop421's scheduler pass
        // (gUpdatePropTick.c:172 -> gStepAttackScheduler.c:165-167 -> func_8005FFB8) also
        // consumes (0x1E, 1) and clears flag 0x100 on its attack slot.
        (walker.X, walker.Y, walker.Z) = (zone409.WorldX, zone409.WorldY, zone409.WorldZ);
        StepFrame(scene);
        int yaw396BeforeStop = prop396.Placement.Yaw;
        int yaw421BeforeStop = prop421.Placement.Yaw;
        Assert.NotEqual(yaw396Frame1, yaw396BeforeStop);
        Assert.NotEqual(yaw421Frame1, yaw421BeforeStop);

        // Deliver shipped group-32 stop send (pool 0x57d) while 396, 421, and 399 are all live.
        // prop421's (0x1E, 1) was already consumed by the scheduler pass on frame 2, clearing
        // bit 0x100 while prop396 keeps its authored 0x100.
        Assert.Equal(0, pads.QueuedCommandCount(prop421));
        Assert.Equal(0, prop421.Placement.Slot.Flags & 0x100);
        Assert.Equal(0x100, prop396.Placement.Slot.Flags & 0x100);
        RpnsScriptVm.Execute(groupSend, pads.VmState);
        Assert.Equal(1, pads.QueuedCommandCount(prop396));
        Assert.Equal(1, pads.QueuedCommandCount(prop421));
        Assert.Equal(1, pads.QueuedCommandCount(unit399));
        Assert.Equal(0, pads.QueuedCommandCount(prop163));

        // Next 3 frames: 396 and 421 consume (0x2D, 0), set flag 0x04, and freeze steering even as
        // the walker moves; type-20 399 leaves (0x2D, 0) unconsumed.
        for (int tick = 0; tick < 3; tick++)
        {
            (walker.X, walker.Y, walker.Z) = (zone409.WorldX + (tick + 1) * 1000, zone409.WorldY, zone409.WorldZ);
            StepFrame(scene);
            Assert.Equal(0, pads.QueuedCommandCount(prop396));
            Assert.Equal(0, pads.QueuedCommandCount(prop421));
            Assert.Equal(0, prop421.Placement.Slot.Flags & 0x100);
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
        Assert.Equal(2, pads.QueuedCommandCount(prop421)); // 0x577 queues (0x2D, 0) and (0x1E, 0)
        (walker.X, walker.Y, walker.Z) = (zone409.WorldX + 4000, zone409.WorldY, zone409.WorldZ);
        StepFrame(scene);
        Assert.Equal(5, prop396.Placement.PropFlags);
        Assert.Equal(5, prop421.Placement.PropFlags);
        Assert.Equal(0, pads.QueuedCommandCount(prop396)); // 0x2D and 0x1E both consumed
        Assert.Equal(0, pads.QueuedCommandCount(prop421)); // 0x2D and 0x1E both consumed
        Assert.Equal(0x100, prop396.Placement.Slot.Flags & 0x100);
        Assert.Equal(0x100, prop421.Placement.Slot.Flags & 0x100);
        Assert.Equal(yaw396Resumed, prop396.Placement.Yaw);
        Assert.Equal(yaw421Resumed, prop421.Placement.Yaw);
    }

    /// <summary>
    /// Shipped CW/M4A1.MIS Cact type-8 record 131 (gun Cobj 29, base Cobj 30, tACT +0x40 = 0x04,
    /// key 6, lift 1925): gGetEntityHandlerForType.c:64-69 routes kind 8 to gHandleLinkedPropEntity,
    /// whose init spawns the type-11 base at obj +0x104 (gInitObjectFromDef.c:280-299) and places
    /// the parent at the base's frame vertex 0 (:385-386), so the record's own x/z is the base's
    /// position and the gun sits at the transformed vertex, not on the record's ground point.
    /// The base pose is gInitType11Entity's yaw-only branch (tACT +0x44 bit 0 clear): the ranked
    /// surface plus the lift with the tACT +0x46 heading. Both models are drawn by the unit pass:
    /// retiring the prop and rendering again drops the face count by exactly the faces of the
    /// base at its pose plus the faces of the gun at its own, each measured through the scene's
    /// own QueueModel walk under the matrices the pass composes. The 31 shipped type-8 records
    /// all pass LinkedPropPlacement's base gates (static base, no slope flag).
    /// </summary>
    [MissionFact(M4A1)]
    public void ShippedM4A1Record131_Type8CactLoad_SpawnsItsType11Base_AndTheUnitPassDrawsBothModels()
    {
        string mission = RetailMissions.Find(M4A1)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();
        var zone = scene.PurchasePads!.ActiveMapZones.First();
        scene.AttachWalker(new MechBody { X = zone.WorldX, Y = zone.WorldY, Z = zone.WorldZ, Form = 0 });

        var shipped = MissionEntities.Parse(File.ReadAllBytes(mission)).Single(r => r.Id == 131 && r.Type == 8
            && r.Container == EntityContainer.Cact);
        Assert.Equal(EntityContainer.Cact, shipped.Container);
        var type8 = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Where(e => e.DispatchType == 8).ToList();
        Assert.Equal(31, type8.Count);

        var entity = type8.Single(e => e.RecordId == 131);
        var prop = entity.Placement;
        var gun = scene.ModelById(29)!;
        var baseModel = scene.ModelById(30)!;
        Assert.Same(gun, prop.Model);                           // obj +0x28: the first Cobj
        Assert.Same(baseModel, prop.BaseModel);                 // obj +0x104's model: the second Cobj
        Assert.NotNull(prop.BasePose);
        Assert.Equal(1, prop.PropFlags);                        // tACT +0x40 = 0x04: steering only (bit 2 -> flag 1)
        Assert.Equal(18, prop.Speed);                           // (4096 * 16 / 218) >> 4 = 300 >> 4
        Assert.Equal(8192, prop.Range);
        Assert.Equal(6, (int)prop.Slot.Definition!.Key);

        // gInitType11Entity.c:160-180: base on the rank -1 surface + lift 1925 << 4, heading +0x46.
        int ground = LevelGround.PlacementHeight(scene.Map, shipped.X, shipped.Z, -1) ?? 0;
        int baseY = ground + (1925 << 4);
        Assert.Equal((shipped.X, baseY, shipped.Z), (prop.BasePose!.Value.Tx, prop.BasePose.Value.Ty, prop.BasePose.Value.Tz));
        Assert.Equal(Ps1.Rotation(0, 0, 0), prop.BasePose.Value.W);
        // gInitObjectFromDef.c:385-386: the parent's origin is the base's part-0 vertex under that
        // pose (GTE rounding included), with the parent's own tACT +0x38 heading (0).
        int part0 = (byte)baseModel.Header[9];
        var baseFrame = baseModel.Vertices[1];
        var expectedOrigin = Ps1.Transform((shipped.X, baseY, shipped.Z), Ps1.Rotation(0, 0, 0),
            baseFrame[part0].X, baseFrame[part0].Y, baseFrame[part0].Z);
        Assert.NotEqual(baseY, entity.Y);                       // the gun hangs off the base's vertex, not its origin
        Assert.Equal(expectedOrigin, (entity.X, entity.Y, entity.Z));
        Assert.Equal(expectedOrigin, (prop.Pose.Tx, prop.Pose.Ty, prop.Pose.Tz));
        Assert.Equal(Ps1.Rotation(0, 0, 0), prop.Pose.W);

        // The unit pass draws the base and the gun: the live-scene count exceeds the count after
        // the prop retires by exactly the two models' accepted faces under the pass's matrices.
        // Stand the walker beside the prop first so both models are inside the view frustum.
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (entity.X + 6000, entity.Y, entity.Z);
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 0, 0, AnalogPad.Digital);
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        scene.Render(camera);
        int withProp = scene.CactLinkedPropPrimitives;
        int spawnedUnitsWithProp = scene.SpawnedUnitPrimitives;
        var view = scene.LastView!.Value;
        int order = 0;
        var basePose = prop.BasePose.Value;
        int expectedFaces = scene.QueueModel(baseModel, baseFrame, 0,
                scene.PlacedMatrix(basePose.Tx, basePose.Ty, basePose.Tz, view, basePose.W), 0xFF, ref order)
            + scene.QueueModel(gun, gun.Vertices[1], 0,
                scene.PlacedMatrix(prop.Pose.Tx, prop.Pose.Ty, prop.Pose.Tz, view, prop.Pose.W), 0xFF, ref order);
        Assert.True(expectedFaces > 0);
        Assert.Equal(withProp, scene.CactLinkedPropPrimitives);  // the measurement did not touch the last render

        // gInitObjectFromDef.c:297 and 8004D444.c:59: the type-11 base is its own list member, so
        // retiring the prop removes only the gun's faces and the base keeps drawing until its own
        // message 4 (gHandleType11EntityMessages.c:97-98 -> gEntityBaseHandler case 4).
        var baseEntity = Assert.IsType<LinkedPropBaseEntity>(entity.BaseEntity);
        int baseFaces = scene.QueueModel(baseModel, baseFrame, 0,
            scene.PlacedMatrix(basePose.Tx, basePose.Ty, basePose.Tz, view, basePose.W), 0xFF, ref order);
        Assert.Equal(expectedFaces, baseFaces + scene.QueueModel(gun, gun.Vertices[1], 0,
            scene.PlacedMatrix(prop.Pose.Tx, prop.Pose.Ty, prop.Pose.Tz, view, prop.Pose.W), 0xFF, ref order));

        LiveEntity.Retire(entity, scene.Entities);
        scene.Render(camera);
        Assert.Equal(withProp - expectedFaces + baseFaces, scene.CactLinkedPropPrimitives);
        Assert.Equal(spawnedUnitsWithProp, scene.SpawnedUnitPrimitives); // the Csac count is untouched

        LiveEntity.Retire(baseEntity, scene.Entities);
        scene.Render(camera);
        Assert.Equal(withProp - expectedFaces, scene.CactLinkedPropPrimitives);
    }

    /// <summary>
    /// Shipped CW/M3B.MIS Cact type-30 records (22, gun Cobj 19/21/30, tACT +0x40 = 0): kind 30
    /// takes the no-child branch of gInitObjectFromDef (:337-353: +0x100/+0x104 cleared, four model
    /// references at +0x108) and the common init, which leaves +0xDF at 0, so the tick's flag-1
    /// gate (:193) never steers it. The placement is the record's x/z on the ranked surface plus
    /// the lift (:387-391) like a kind-6 prop, and the model is drawn by the unit pass.
    /// </summary>
    [MissionFact(M3B)]
    public void ShippedM3BRecord97_Type30CactLoad_HasNoChildOrSteering_AndIsDrawnAtItsGroundPoint()
    {
        string mission = RetailMissions.Find(M3B)!;
        byte[] bytes = File.ReadAllBytes(mission);
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();

        var shipped = MissionEntities.Parse(bytes).Single(r => r.Id == 97 && r.Type == 30
            && r.Container == EntityContainer.Cact);
        var type30 = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Where(e => e.DispatchType == 30).ToList();
        Assert.Equal(22, type30.Count);

        var entity = type30.Single(e => e.RecordId == 97);
        var prop = entity.Placement;
        Assert.Same(scene.ModelById(19), prop.Model);
        Assert.Null(prop.BaseModel);                            // :339 obj->unk100 = 0
        Assert.Null(prop.BasePose);                             // :338 obj->unk104 = 0
        Assert.Equal(0, prop.PropFlags);                        // tACT +0x40 = 0 -> +0xDF stays 0 (:357)
        Assert.Equal(0, prop.Speed);
        Assert.Equal(0, prop.Mode);
        Assert.Equal(0, prop.Range);
        Assert.Equal(0xC04, prop.Heading);
        int ground = LevelGround.PlacementHeight(scene.Map, shipped.X, shipped.Z, -1) ?? 0;
        Assert.Equal((shipped.X, ground, shipped.Z), (entity.X, entity.Y, entity.Z));
        Assert.Equal(Ps1.Rotation(0xC04, 0, 0), prop.Pose.W);
        Assert.Equal(1, (int)prop.Slot.Definition!.Key);        // :393 is unconditional

        // Flag 0 never set: a frame with the walker beside the record leaves the pose untouched.
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (entity.X + 2000, entity.Y, entity.Z);
        AdvanceOneSoloFrame(scene);
        Assert.Equal(0xC04, prop.Yaw);
        Assert.Equal(Ps1.Rotation(0xC04, 0, 0), prop.Pose.W);
        Assert.Null(prop.Target);

        // Pin the controlled caller camera: the walker is teleported beside record 97 on M3B
        // to inspect its drawn faces, not chase-camera follow-height settling.
        scene.UseOrbitElevationAndBoomForTests = true;
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        scene.Render(camera);
        int withProp = scene.CactLinkedPropPrimitives;
        int spawnedUnitsWithProp = scene.SpawnedUnitPrimitives;
        LiveEntity.Retire(entity, scene.Entities);
        scene.Render(camera);
        int gunFaces = withProp - scene.CactLinkedPropPrimitives;
        Assert.True(gunFaces > 0, "the kind-30 model drew no faces");
        Assert.Equal(spawnedUnitsWithProp, scene.SpawnedUnitPrimitives);
        var gun = scene.ModelById(19)!;
        var view = scene.LastView!.Value;
        int order = 0;
        Assert.Equal(gunFaces, scene.QueueModel(gun, gun.Vertices[1], 0,
            scene.PlacedMatrix(prop.Pose.Tx, prop.Pose.Ty, prop.Pose.Tz, view, prop.Pose.W), 0xFF, ref order));
    }

    /// <summary>
    /// The muzzle of a firing Cact prop: func_8005F6E8 (8005F6E8.c:191) takes the shot's origin
    /// through func_80017668 on the firing entity's own obj +0x28 instance - the prop's model
    /// under the live +0x2C matrix - with the slot's +0x23 part index. Retail knows no
    /// actor-position fallback for an entity with a model; the port's SpawnedCsacUnit-only slot
    /// lookups (LevelSceneArmy / LevelEnemyFire) used to drop a Cact prop to its actor position.
    /// Shipped M4A1 record 43 (Cact type 6, Cobj 45, tACT +0x40 = 0, key 1 with flags 0x02, class
    /// 1, range 6144) has no steering flag and a live scheduler: with the walker beside it the
    /// slot acquires the player through the production scheduler and fires, and every direct-shot
    /// request (ArmyShots, the func_8005E47C arguments of 8005F6E8.c:414 whose home is the
    /// muzzle transform of :191) carries the model's part vertex under the entity pose - asserted
    /// as exact coordinates through LevelScene.UnitPartVertex(CactLinkedPropEntity), which reads
    /// Placement.Pose and differs from the entity origin - never the actor position.
    /// </summary>
    [MissionFact(M4A1)]
    public void ShippedM4A1Record43_FiringType6CactProp_MuzzleIsItsModelPartVertex_NotTheActorPosition()
    {
        string mission = RetailMissions.Find(M4A1)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();

        var entity = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == 43 && e.DispatchType == 6);
        var prop = entity.Placement;
        Assert.Equal(0, prop.PropFlags);                        // tACT +0x40 = 0: no steering, the pose is static
        Assert.Equal(0x2, prop.Slot.Flags);                     // key 1 descriptor: no 0x100 disable gate
        Assert.Equal(1, prop.Slot.TargetClass06);               // class 1: entity type
        int part = prop.Slot.Part23;
        var origin = (entity.X, entity.Y, entity.Z);
        var partVertex = LevelScene.UnitPartVertex(entity, part);
        Assert.NotEqual(origin, partVertex);                    // the part vertex is off the entity origin

        var walker = new MechBody { X = entity.X + 3000, Y = entity.Y, Z = entity.Z, Form = 0 };
        scene.AttachWalker(walker);
        static void StepFrame(LevelScene s) => s.AdvanceSoloFrame(RetailClock.LocomotionTicks, 0, 0, AnalogPad.Digital);

        int playerId = scene.Actor.Id;
        int partVertexShots = 0, originShots = 0;
        for (int tick = 1; tick <= 400 && partVertexShots < 2; tick++)
        {
            walker.X = entity.X + 3000 + (tick % 5) * 500;
            walker.Y = entity.Y + 2000;
            walker.Z = entity.Z + 2000 - (tick % 5) * 400;
            StepFrame(scene);

            foreach (var shot in scene.ArmyShots)
            {
                if (!ReferenceEquals(shot.Slot, prop.Slot)) continue;
                if (shot.MuzzleX == partVertex.X && shot.MuzzleY == partVertex.Y && shot.MuzzleZ == partVertex.Z)
                {
                    partVertexShots++;
                    Assert.Equal(playerId, prop.TargetId);
                }
                if (shot.MuzzleX == origin.X && shot.MuzzleY == origin.Y && shot.MuzzleZ == origin.Z)
                    originShots++;
            }
        }

        Assert.Equal(playerId, prop.TargetId);                  // acquired through the production scheduler
        Assert.True(partVertexShots >= 2, $"no shot left the model part vertex (partVertexShots={partVertexShots}, originShots={originShots})");
        Assert.Equal(0, originShots);
    }

    /// <summary>
    /// Loads a re-authored CONFT type-6 record through the production Cact loader
    /// (<see cref="CactLinkedPropLoader.LoadFromRecords"/>, gLoadActorChunk 8004D6D4.c:145-164 ->
    /// gSpawnQueuedEntityAndGetId) into the scene's EntityWorld, so the shipped receiver - not a
    /// spawned unit - is what <see cref="LevelScene.AdvanceSoloFrame"/> delivers message 6 to.
    /// </summary>
    private static CactLinkedPropEntity LoadCactType6(LevelScene scene, EntityRecord record)
    {
        var loaded = CactLinkedPropLoader.LoadFromRecords(
            new[] { record with { Container = EntityContainer.Cact } },
            scene.Entities!,
            scene.ObjectRegistry,
            scene.ModelById,
            (x, z, rank) => LevelGround.PlacementHeight(scene.Map, x, z, rank) ?? 0,
            scene.ArmyAttackWorld?.Table,
            scene.ArmyAttackWorld,
            scene.CsacSpawner!.AnimationClips,
            scene.CsacSpawner.Random.Next);
        return Assert.Single(loaded);
    }

    /// <summary>
    /// Todo 77 type-6 receiver, flag half: the queued <c>0x2D</c> send of the shipped type-6 props
    /// (M3B tag 55, M4A1 tag 163 / group 32) sets flag <c>0x04</c> of obj +0xDF
    /// (gDispatchModelVariantCommands.c:79-85) on the <c>Cact</c> receiver, and the early return of
    /// gUpdatePropTick.c:173 skips only the spin and steering blocks: the scheduler step of :172
    /// still acquires the walker and the animation step of :293-296 still advances the track. The
    /// record is CONFT 18 re-authored as type 6 with the animated model 49 and the fixed-target
    /// flags, loaded through CactLinkedPropLoader. Removing the dispatch call of :170 fails at the
    /// flag and frozen-yaw assertions, removing the :173 return at the frozen-yaw and acquisition
    /// assertions, removing the :293-296 step at the Elapsed assertion.
    /// </summary>
    [ConftFact]
    public void CactType6Prop_QueuedFlag04Command_KeepsSchedulerAndAnimationRunning()
    {
        var scene = ConftScene();
        var pads = scene.PurchasePads!;
        Assert.True(scene.ModelById(49)!.AnimationClips.Count > 0);
        var entity = LoadCactType6(scene, ConftType6(0x1F31, 49, 0x05));
        var prop = entity.Placement;
        var anim = Assert.IsType<UnitAnimation>(entity.Animation);
        Assert.True(anim.IsAnimated);
        Assert.NotNull(prop.Slot.Definition);
        Assert.Equal(0x11, prop.PropFlags);                      // 0x10 fixed target | 1 steering
        int heading = prop.Heading;
        int[] spawnBasis = prop.Pose.W.ToArray();
        var spawnVertex = prop.ReferenceVertex;

        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (entity.X + 3000, entity.Y, entity.Z);

        // The stop send the four shipped 0x2D sites deliver (M3B pool 0x315, M4A1 pool 0x57d).
        Assert.True(pads.SendEntityCommand(entity, 0x2D, 0));
        Assert.Equal(1, pads.QueuedCommandCount(entity));
        int elapsed = anim.Track.Elapsed;
        AdvanceOneSoloFrame(scene);
        Assert.Equal(0x15, prop.PropFlags);                      // asm 0x8002CBB0: ori 0x4
        Assert.Equal(0, pads.QueuedCommandCount(entity));
        Assert.Equal(heading, prop.Yaw);                         // :173 skipped the steering block
        Assert.Equal(spawnBasis, prop.Pose.W);
        Assert.Equal(spawnVertex, prop.ReferenceVertex);
        Assert.Equal(elapsed + RetailClock.LocomotionTicks, anim.Track.Elapsed);   // :293-296 still ran

        // :172 still runs under the bit: the scheduler acquires the walker in range.
        int playerId = scene.Actor.Id;
        for (int tick = 0; tick < 100 && prop.TargetId != playerId; tick++)
        {
            walker.X = entity.X + 3000 + (tick % 5) * 500;
            walker.Y = entity.Y + 2000;
            walker.Z = entity.Z + 2000 - (tick % 5) * 400;
            AdvanceOneSoloFrame(scene);
            Assert.Equal(heading, prop.Yaw);                     // :173 every frame
            Assert.Equal(spawnBasis, prop.Pose.W);
            Assert.Equal(spawnVertex, prop.ReferenceVertex);
            Assert.Equal(elapsed + RetailClock.LocomotionTicks, anim.Track.Elapsed);
            elapsed = anim.Track.Elapsed;
            Assert.Equal(0x15, prop.PropFlags);
        }
        Assert.Equal(playerId, prop.TargetId);
        Assert.Equal(playerId, prop.Target!.Id);
    }

    /// <summary>
    /// Todo 77 type-6 receiver, mode/kind half: opcodes <c>0x29..0x2C</c> store
    /// <c>op - 0x28</c> in obj +0xDE and the argument in obj +0xDC
    /// (gDispatchModelVariantCommands.c:72-78, asm 0x8002CB80/0x8002CB88), and the type-6 readers of
    /// gUpdatePropTick consume them: :188-191 turns to yaw + 0x800 only while +0xDE is 0, and
    /// :195 passes +0xDE/+0xDC as the class of the prop's own gFindTargetEntity search. The CONFT
    /// type-6 record is seeded mode 0 / kind 0 (tACT +0x35/+0x36), so the queued opcode alone
    /// switches the tick from the idle turn to a player-class search that finds the walker.
    /// Removing the dispatch call of :170 fails at the Mode/Kind and Found assertions.
    /// </summary>
    [ConftFact]
    public void CactType6Prop_QueuedModeOpcodes_WriteTheModeKindTheType6ReaderConsumes()
    {
        var scene = ConftScene();
        var pads = scene.PurchasePads!;
        var entity = LoadCactType6(scene, ConftType6(0x1F32, 20, 0x04, mode: 0, kind: 0));
        var prop = entity.Placement;
        Assert.Equal(1, prop.PropFlags);                         // steering only, no fixed target
        Assert.Equal(0, prop.Mode);
        Assert.Equal(0, prop.Kind);
        Assert.NotEqual(0, prop.Speed);

        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (entity.X + 15000, entity.Y + 2500, entity.Z + 5000);

        // :188-191: mode 0 turns to yaw + 0x800 and never runs the search.
        int heading = prop.Heading;
        AdvanceOneSoloFrame(scene);
        Assert.Null(prop.Found);
        Assert.Equal(0, prop.Timer);
        Assert.Equal((heading + RetailClock.LocomotionTicks * prop.Speed) & 0xFFF, prop.Yaw);

        // The reader: mode 1 / kind 1 is the player class, so :195 now runs and finds the walker
        // on the frame the opcode lands (the timer of :193 is still at its seed 0).
        Assert.True(pads.SendEntityCommand(entity, 0x29, 1));
        int before = prop.Yaw;
        AdvanceOneSoloFrame(scene);
        Assert.Equal(1, prop.Mode);                              // asm 0x8002CB80
        Assert.Equal(1, prop.Kind);                              // asm 0x8002CB88
        Assert.Equal(0, pads.QueuedCommandCount(entity));
        Assert.Equal(scene.Actor.Id, prop.Found!.Id);
        Assert.Equal(1500, prop.Timer);                          // :197 reload
        int bearing = LobMotion.Atan2(prop.Found.Vec5CX - prop.ReferenceVertex.X,
            prop.Found.Vec5CZ - prop.ReferenceVertex.Z) & 0xFFF; // :210
        int diff = (bearing - before) & 0xFFF;
        if (diff > 0x800) diff -= 0x1000;
        int step = Math.Min(RetailClock.LocomotionTicks * prop.Speed, Math.Abs(diff));
        Assert.Equal((before + (diff < 0 ? -step : step)) & 0xFFF, prop.Yaw);

        // The rest of the family stores the same pair: the mode half is op - 0x28.
        foreach (int op in new[] { 0x2A, 0x2B, 0x2C })
        {
            Assert.True(pads.SendEntityCommand(entity, op, 7));
            Assert.Equal(1, pads.QueuedCommandCount(entity));
            AdvanceOneSoloFrame(scene);
            Assert.Equal(op - 0x28, prop.Mode);                  // asm 0x8002CB80
            Assert.Equal(7, prop.Kind);                          // asm 0x8002CB88
            Assert.Equal(0, pads.QueuedCommandCount(entity));
        }
    }

    /// <summary>
    /// Todo 77 type-6 receiver, queue half: a foreign opcode ahead of the stop send is not
    /// swallowed. gDispatchModelVariantCommands.c:91-94 leaves an unknown opcode in place
    /// (asm 0x8002CBF0-F4) and compacts only the consumed slot (func_8002A5B4), so the <c>0x51</c>
    /// pair - handled by neither the prop consumer nor the entry pass of func_8004CECC
    /// (<c>8004CECC.c:76-211</c>) - stays at slot 0 across both the :170 pass and the scheduler pass
    /// of :172, while the <c>0x2D</c> behind it is consumed and the tick still turns. Removing the
    /// dispatch call of :170 fails at the flag, queue and frozen-yaw assertions. The pair was
    /// <c>0x3E</c> before todo 229: that kind is an arm of the entry pass itself
    /// (<c>8004CECC.c:111-113</c>), so the pass consumes it before the prop tick.
    /// </summary>
    [ConftFact]
    public void CactType6Prop_ForeignOpcodeAheadOfTheStopSend_StaysQueued()
    {
        var scene = ConftScene();
        var pads = scene.PurchasePads!;
        var entity = LoadCactType6(scene, ConftType6(0x1F33, 20, 0x04, mode: 0, kind: 0));
        var prop = entity.Placement;
        var queue = pads.CommandQueueOf(entity);
        Assert.Equal(1, prop.PropFlags);
        Assert.NotEqual(0, prop.Speed);
        int heading = prop.Heading;
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (entity.X + 3000, entity.Y, entity.Z);

        Assert.True(pads.SendEntityCommand(entity, 0x51, 7));
        Assert.True(pads.SendEntityCommand(entity, 0x2D, 0));
        Assert.Equal(2, queue.Count);
        AdvanceOneSoloFrame(scene);
        Assert.Equal(5, prop.PropFlags);                         // the 0x2D behind the foreign slot ran
        Assert.Equal(1, queue.Count);                            // and only that slot was consumed
        Assert.Equal(((byte)0x51, (byte)7), queue[0]);
        Assert.Equal(heading, prop.Yaw);                         // :173 skipped the mode-0 turn

        Assert.True(pads.SendEntityCommand(entity, 0x2D, 1));
        Assert.Equal(2, queue.Count);
        AdvanceOneSoloFrame(scene);
        Assert.Equal(1, prop.PropFlags);
        Assert.Equal(1, queue.Count);
        Assert.Equal(((byte)0x51, (byte)7), queue[0]);
        Assert.Equal((heading + RetailClock.LocomotionTicks * prop.Speed) & 0xFFF, prop.Yaw);
    }

    // ---- todo 231: the slope-aligned type-11 base (tACT +0x44 bit 0) ----
    // gInitType11Entity.c:163-169: with the bit set the base height is refined by gGetGroundHeight
    // (func_80066F78, a3 = 0) and the basis is gBuildBasisFromPair (func_800192AC) of the surface
    // normal and the (cos, 0, sin) direction of the tACT +0x46 angle. The production path is
    // LevelScene -> CactLinkedPropLoader.LoadFromRecords -> LinkedPropPlacement.Create ->
    // LinkedTurretPlacement.LinkedBasePoses, with the scene supplying p => MechGround.Probe(Map, p).
    // Every expected pose below is re-computed by Slope231, an independent transcription of the C
    // (see its doc comment), not read back from the port.

    /// <summary>
    /// Acceptance: shipped CW/M3A Cact record 76 (type 8, gun Cobj 20, base Cobj 21, tACT +0x44 = 1,
    /// selector 0 -&gt; rank -1, lift 0, angle +0x46 = 0) loads through the production Cact loader with
    /// the slope basis and refined height of gInitType11Entity.c:163-169, and the parent origin at
    /// the base's part-0 vertex under that basis (gInitObjectFromDef.c:385-386). The slope basis
    /// differs from the yaw-only branch, so dropping the flag branch fails the pose assertions.
    /// </summary>
    [MissionFact(M3A)]
    public void ShippedM3ARecord76_SlopeBit_LoadsThroughCactLoader_WithTheIndependentSlopeBasisAndHeight()
    {
        string mission = RetailMissions.Find(M3A)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();
        var map = scene.Map;
        var shipped = MissionEntities.Parse(File.ReadAllBytes(mission))
            .Single(r => r.Id == 76 && r.Container == EntityContainer.Cact);
        Assert.Equal(8, shipped.Type);
        Assert.Equal(1, shipped.U8(0x44) & 1);                 // the slope bit is set
        Assert.Equal(0, (short)shipped.U16(0x3A));             // lift 0
        Assert.Equal(0, shipped.U16(0x46));                    // angle 0

        var entity = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == 76);
        var baseModel = scene.ModelById(shipped.Model(1))!;
        var (basePose, parentPose) = Slope231.BasePoses(shipped, map, baseModel);

        // Non-vacuity: the slope basis is not the yaw-only matrix the port used before todo 231.
        Assert.NotEqual(Ps1.Rotation(shipped.U16(0x46), 0, 0), basePose.W);
        Assert.NotNull(entity.BasePose);
        Assert.Equal(basePose.W, entity.BasePose!.Value.W);
        Assert.Equal((basePose.Tx, basePose.Ty, basePose.Tz),
            (entity.BasePose.Value.Tx, entity.BasePose.Value.Ty, entity.BasePose.Value.Tz));
        // The parent (gun) origin is the base's frame vertex 0 under the slope basis, with the
        // parent's own tACT +0x38 heading.
        Assert.Equal(parentPose.W, entity.Placement.Pose.W);
        Assert.Equal((parentPose.Tx, parentPose.Ty, parentPose.Tz),
            (entity.Placement.Pose.Tx, entity.Placement.Pose.Ty, entity.Placement.Pose.Tz));
        Assert.Equal((parentPose.Tx, parentPose.Ty, parentPose.Tz), (entity.X, entity.Y, entity.Z));
    }

    /// <summary>
    /// Acceptance: the neighbouring shipped CW/M3A Cact record 142 (type 8, tACT +0x44 bit 0 clear,
    /// angle +0x46 = 0xC00) keeps the yaw-only base of gInitType11Entity.c:170-180 - the ranked
    /// surface plus the lift with the heading matrix, no slope refinement - even though the scene
    /// now supplies a surface-normal probe to every linked prop.
    /// </summary>
    [MissionFact(M3A)]
    public void ShippedM3ANeighbour142_WithoutTheSlopeBit_KeepsTheYawOnlyBase()
    {
        string mission = RetailMissions.Find(M3A)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();
        var map = scene.Map;
        var shipped = MissionEntities.Parse(File.ReadAllBytes(mission))
            .Single(r => r.Id == 142 && r.Container == EntityContainer.Cact);
        Assert.Equal(8, shipped.Type);
        Assert.Equal(0, shipped.U8(0x44) & 1);                 // the slope bit is clear

        var entity = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == 142);
        var baseModel = scene.ModelById(shipped.Model(1))!;
        var (basePose, parentPose) = Slope231.BasePoses(shipped, map, baseModel);

        // The base pose is exactly the yaw-only branch, not a slope basis.
        Assert.Equal(Ps1.Rotation(shipped.U16(0x46), 0, 0), entity.BasePose!.Value.W);
        Assert.Equal(basePose.W, entity.BasePose.Value.W);
        Assert.Equal((basePose.Tx, basePose.Ty, basePose.Tz),
            (entity.BasePose.Value.Tx, entity.BasePose.Value.Ty, entity.BasePose.Value.Tz));
        Assert.Equal((parentPose.Tx, parentPose.Ty, parentPose.Tz), (entity.X, entity.Y, entity.Z));
        Assert.Equal(parentPose.W, entity.Placement.Pose.W);
    }

    /// <summary>
    /// Census: all 27 shipped CW/M3A Cact records with tACT +0x44 bit 0 (kinds 8/33/36) load through
    /// the production Cact loader with the independent slope basis and refined height, spanning both
    /// angle families (0x000 and 0x400) and both flat and tilted surface normals. Each base pose and
    /// parent origin is re-computed by Slope231 from the retail map, never read back from the port.
    /// </summary>
    [MissionFact(M3A)]
    public void ShippedM3A_AllSlopeBitCactRecords_LoadWithTheIndependentSlopeBasis()
    {
        string mission = RetailMissions.Find(M3A)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();
        var map = scene.Map;
        var slopeRecords = MissionEntities.Parse(File.ReadAllBytes(mission))
            .Where(r => r.Container == EntityContainer.Cact && r.Type is 8 or 33 or 36 && (r.U8(0x44) & 1) != 0)
            .ToList();
        Assert.Equal(27, slopeRecords.Count);                  // the shipped census

        var byId = scene.Entities!.Units.OfType<CactLinkedPropEntity>().ToLookup(e => e.RecordId);
        foreach (var shipped in slopeRecords)
        {
            var entity = byId[shipped.Id].Single();
            var baseModel = scene.ModelById(shipped.Model(1))!;
            var (basePose, parentPose) = Slope231.BasePoses(shipped, map, baseModel);
            Assert.NotEqual(Ps1.Rotation(shipped.U16(0x46), 0, 0), basePose.W);   // slope, not yaw
            Assert.Equal(basePose.W, entity.BasePose!.Value.W);
            Assert.Equal((basePose.Tx, basePose.Ty, basePose.Tz),
                (entity.BasePose.Value.Tx, entity.BasePose.Value.Ty, entity.BasePose.Value.Tz));
            Assert.Equal((parentPose.Tx, parentPose.Ty, parentPose.Tz), (entity.X, entity.Y, entity.Z));
            Assert.Equal(parentPose.W, entity.Placement.Pose.W);
        }
    }

    /// <summary>
    /// Csac parity mechanism: LinkedTurretPlacement.Create - the exact call CsacUnitSpawner makes for
    /// a type-8 defender - takes the same slope branch when given a func_80066F78 surface-normal
    /// probe, and still rejects the bit-set record without one (no shipped Csac record sets the bit,
    /// so the probe-less rejection is latent). The placed base pose matches the independent Slope231
    /// re-computation of shipped M3A record 76's data.
    /// </summary>
    [MissionFact(M3A)]
    public void LinkedTurretCreate_SlopeBitRecord_PlacesTheSlopeBasisWithAProbe_AndRejectsWithoutOne()
    {
        string mission = RetailMissions.Find(M3A)!;
        var scene = new LevelScene(mission);
        var map = scene.Map;
        var shipped = MissionEntities.Parse(File.ReadAllBytes(mission))
            .Single(r => r.Id == 76 && r.Container == EntityContainer.Cact);
        Model? Resolve(int id) => scene.ModelById(id);
        int Surface(int x, int z, int rank) => LevelGround.PlacementHeight(map, x, z, rank) ?? 0;

        var withProbe = LinkedTurretPlacement.Create(shipped, Resolve, Surface, null,
            p => MechGround.Probe(map, p));
        Assert.NotNull(withProbe);
        var (basePose, parentPose) = Slope231.BasePoses(shipped, map, scene.ModelById(shipped.Model(1))!);
        Assert.Equal(basePose.W, withProbe!.BasePose.W);
        Assert.Equal((basePose.Tx, basePose.Ty, basePose.Tz),
            (withProbe.BasePose.Tx, withProbe.BasePose.Ty, withProbe.BasePose.Tz));
        Assert.Equal((parentPose.Tx, parentPose.Ty, parentPose.Tz),
            (withProbe.TurretPose.Tx, withProbe.TurretPose.Ty, withProbe.TurretPose.Tz));

        // Without a surface-normal probe the bit-set record cannot be placed faithfully: rejected.
        Assert.Null(LinkedTurretPlacement.Create(shipped, Resolve, Surface));
    }

    /// <summary>
    /// Independent re-computation of the todo 231 slope placement, transcribed straight from the
    /// original C: gInitType11Entity.c:150-181 (both base branches and the parent vertex),
    /// gGetGroundHeight.c func_80066F78 with a3 = 0 (the descriptor scan, best/lowest selection and
    /// the edge-cross normal), gBuildBasisFromPair.c func_800192AC, gGteCrossProduct.c func_80010974
    /// and gNormalizeVector func_8001A180 (the reciprocal-root table). It shares only already-verified
    /// primitives with the port - LevelGround.Sample (gSampleTileHeight func_80067480),
    /// LevelGround.PlacementHeight (gQuerySurfaceHeight func_80067684), RetailAngles.SinCos
    /// (gSinCos func_8001846C) and Ps1.Rotation/Ps1.Transform (the yaw matrix and the GTE vertex
    /// transform of gGteTransformVerticesWide) - exactly as the Ps1 oracle of the turret tests does.
    /// The slope probe selection, normal, normalisation, cross products and basis assembly below are
    /// independent of LinkedPropPlacement / LinkedTurretPlacement / MechGround.
    /// </summary>
    private static class Slope231
    {
        /// <summary>gInitType11Entity.c:160-181 + gInitObjectFromDef.c:385-386, both branches.</summary>
        internal static (Gte.Mat BasePose, Gte.Mat ParentPose) BasePoses(EntityRecord r, LevelMap map, Model baseModel)
        {
            int sel = (sbyte)r.U8(0x34);
            int rank = sel == 0 ? -1 : sel == 1 ? -2 : sel - 2;
            int lift = (short)r.U16(0x3A) << 4;
            // :162 pos.y = gQuerySurfaceHeight(&pos, sel) + base, in both branches.
            int baseY = (LevelGround.PlacementHeight(map, r.X, r.Z, rank) ?? 0) + lift;
            int[] w;
            if ((r.U8(0x44) & 1) != 0)
            {
                // :163-164 pos.y = gGetGroundHeight(&pos, &out, 0, 0) + base.
                var (h, n) = Probe(map, r.X, baseY, r.Z);
                baseY = h + lift;
                // :165-169 vec = (cos, 0, sin); gBuildBasisFromPair(&out, &vec, basis).
                var (sin, cos) = RetailAngles.SinCos(r.U16(0x46));
                w = Basis(n ?? throw new InvalidOperationException("slope probe wrote no normal"), cos, sin);
            }
            else
            {
                // :170-180 the explicit yaw matrix.
                w = Ps1.Rotation(r.U16(0x46), 0, 0);
            }
            var basePose = new Gte.Mat(w, r.X, baseY, r.Z);
            int part0 = (byte)baseModel.Header[9];
            var v = baseModel.Vertices[1][part0];
            var (px, py, pz) = Ps1.Transform((r.X, baseY, r.Z), w, v.X, v.Y, v.Z);
            var parentPose = new Gte.Mat(Ps1.Rotation(r.U16(0x38), 0, 0), px, py, pz);
            return (basePose, parentPose);
        }

        /// <summary>gBuildBasisFromPair.c:49-55: rows0 = normalize(first x second), rows2 = rows0 x
        /// first (not normalised again), rows1 = first.</summary>
        internal static int[] Basis(int[] normal, int cos, int sin)
        {
            int[] first = { normal[0], normal[1], normal[2] };
            int[] second = { cos, 0, sin };
            var row0 = GteCross(first, second);
            Normalize(row0);
            var row2 = GteCross(row0, first);
            return new[] { row0[0], row0[1], row0[2], first[0], first[1], first[2], row2[0], row2[1], row2[2] };
        }

        /// <summary>func_80066F78 with a3 = 0: the terrain height and normalised normal, or (0, null)
        /// on the early returns that leave the normal unwritten.</summary>
        internal static (int Height, int[]? Normal) Probe(LevelMap m, int x, int y, int z)
        {
            var header = m.Header;
            if (z < 0 || x < 0) return (0, null);
            int cz = z >> 17, cx = x >> 17;
            if (cz >= header.Width - 1 || cx >= header.Height - 1) return (0, null);
            int idx = cz + header.Width * cx;
            int a4 = (x >> 13) & 0xF;
            int a5 = a4 * 16 + ((z >> 13) & 0xF);
            var block = m.Section((int)((header.Entry(idx) >> 2) & 0x3FFF))!;
            int hw = block.U16(0x3CC + a5 * 2);
            int limit = y + 0x200;
            int list = (hw >> 4) + 0x5D0;
            int heights = (a4 + a5) * 3;
            int cnt = hw & 0xF;
            if (cnt == 0) return (0, null);
            int lowest = 0x40000000, best = unchecked((int)0xC0000000);
            uint bestPoly = 0, lowestPoly = 0;
            int zl = (z << 3) & 0xFFFF, xl = (x << 3) & 0xFFFF;
            while (cnt > 0)
            {
                uint s0 = block.U32(list); list += 4;
                int type = (int)((s0 >> 15) & 0x7F);
                if (type >= 0x47) break;
                int quadrant = (int)((s0 >> 13) & 3);
                if (quadrant == 0 || (block.Byte(0x370 + quadrant) & 0x40) == 0)
                {
                    if (LevelGround.Sample(block, heights, type, zl, xl, out int val))
                    {
                        if (val < lowest) { lowest = val; lowestPoly = s0; }
                        if (val < limit && best < val) { best = val; bestPoly = s0; }
                    }
                }
                cnt--;
            }
            if (lowest == 0x40000000) return (0, null);
            if (best == unchecked((int)0xC0000000)) { best = lowest; bestPoly = lowestPoly; }
            int ptype = (int)((bestPoly >> 15) & 0x7F);
            uint corners = TerrainTables.VertexIndices(ptype);
            int H(int i) => block.Height(heights + (int)((corners >> (8 * i)) & 0xFF));
            int a = H(0), b = H(1), c = H(2);
            int a3v = b - a, t0 = c - a;
            int t1 = 0, t3 = 5, s7 = 0, fp = 0, l38 = 0;
            if (ptype >= 0x3C)
            {
                if (xl < zl) { s7 = 0x20; fp = t3; l38 = 5; }
                else { a3v = t0; l38 = 5; int d = H(3); s7 = 5; fp = 0x20; t0 = d - a; }
            }
            else
            {
                switch (TerrainTables.TileShape[ptype] >> 3)
                {
                    case 0: fp = 0x20; s7 = 0x20; l38 = 5; break;
                    case 1: s7 = 5; l38 = 0x20; fp = 5; t1 = 1; break;
                    case 2: fp = 0x20; l38 = 5; s7 = 5; break;
                    case 3: s7 = 0x20; fp = 5; l38 = 5; break;
                }
            }
            int n2 = (t0 << (s7 & 31)) - (a3v << (t3 & 31));
            int t2 = 1 << ((t3 + l38) & 31);
            int one = 1 << ((fp + s7) & 31);
            int n1;
            if (t1 != 0) { a3v = -a3v; n1 = t2 + one; } else n1 = t2 - one;
            int n0 = (a3v << (fp & 31)) - (t0 << (l38 & 31));
            var v = new[] { n0, n1, n2 };
            Normalize(v);
            return (best, v);
        }

        /// <summary>func_80010974: operands sra 4 into the 16-bit GTE registers, op 1 (sf = 1),
        /// MAC sll 4 out.</summary>
        internal static int[] GteCross(int[] a, int[] b)
        {
            long d1 = (short)(a[0] >> 4), d2 = (short)(a[1] >> 4), d3 = (short)(a[2] >> 4);
            long i1 = (short)(b[0] >> 4), i2 = (short)(b[1] >> 4), i3 = (short)(b[2] >> 4);
            return new[]
            {
                (int)((d2 * i3 - d3 * i2) >> 12) << 4,
                (int)((d3 * i1 - d1 * i3) >> 12) << 4,
                (int)((d1 * i2 - d2 * i1) >> 12) << 4,
            };
        }

        /// <summary>gNormalizeVector func_8001A180: leading-sign-bit scaling then the reciprocal-root
        /// table (func_8001A0F0 region), transcribed from the asm.</summary>
        internal static void Normalize(int[] v)
        {
            int x = v[0], y = v[1], z = v[2];
            int m = Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z)));
            int lzc = LeadingSignBits(m);
            int shift = m != 0 ? 0x1F - lzc : 0;
            if (shift >= 0x15) { shift -= 0x14; x >>= shift; y >>= shift; z >>= shift; }
            else { shift = 0x14 - shift; x <<= shift; y <<= shift; z <<= shift; }
            int sum = Fmul(x, x) + Fmul(y, y) + Fmul(z, z);
            if (sum > 0)
            {
                int scale = ReciprocalRoot(sum);
                v[0] = Fmul(x, scale); v[1] = Fmul(y, scale); v[2] = Fmul(z, scale);
            }
        }

        private static int LeadingSignBits(int value)
        {
            uint u = value < 0 ? ~(uint)value : (uint)value;
            int n = 0;
            while (n < 32 && (u & 0x80000000u) == 0) { u <<= 1; n++; }
            return n;
        }

        private static int Fmul(int a, int b) => unchecked((int)(((long)a * b) >> 16));

        private static int ReciprocalRoot(int value)
        {
            int shift = 0x16 - (LeadingSignBits(value) & ~1);
            if (shift <= 0) shift = 0;
            int index = value >> (shift & 31);
            uint entry = RecipTable()[index];
            int mantissa = (int)((entry >> 5) << (int)(entry & 0x1F));
            return mantissa >> ((shift >> 1) & 31);
        }

        private static uint[]? _recip;
        private static uint[] RecipTable()
        {
            if (_recip is not null) return _recip;
            var table = new uint[0x400];
            for (uint input = 0; input < 0x400; input++)
            {
                uint remainder = 2, quotient = 0, carry = 0;
                for (int i = 32; i > 0; i--)
                {
                    quotient <<= 1;
                    if (carry != 0 || input < remainder) { remainder -= input; quotient |= 1; }
                    carry = remainder & 0x80000000u;
                    remainder <<= 1;
                }
                uint root = 0, rem2 = 0, val = quotient;
                int j = 0x17;
                do
                {
                    rem2 = (rem2 << 2) | (val >> 30);
                    root <<= 1;
                    uint trial = (root << 1) + 1;
                    val <<= 2;
                    if (rem2 >= trial) { rem2 -= trial; root++; }
                } while (--j != -1);
                uint value2 = root;
                int sh = 0x15;
                if (value2 != 0) sh -= LeadingSignBits(unchecked((int)value2));
                if (sh > 0) value2 >>= sh;
                value2 <<= 5;
                value2 |= (uint)sh;
                table[input] = value2;
            }
            _recip = table;
            return table;
        }
    }

    // ---- todo 232: the linked-prop spin block (tACT +0x40 bit 8 -> obj +0xDF flag 2) ----
    // gInitObjectFromDef.c:380-383: with bit 8 the speed is (st+0x3C * 16 / 300) >> 4, the +0xF0
    // timer is seeded to the st+0x38 heading and flag 2 is set. gUpdatePropTick.c:174-180 then
    // advances yaw += dt * speed (mod 0x1000), rebuilds the matrix with gBuildRotationMatrix(timer,
    // 0, yaw) (func_800188D0 - the MAIN builder, not the func_80018DC0 variant the init/steering
    // halves use), reloads it and re-transforms the frame vertex into +0x5C, then goto done so the
    // animation step still runs. The block sits after the flag-4 return (:173) and before the
    // flag-1 gate (:181). Both linked ticks share it: LinkedPropPlacement.Tick (Cact kinds 6/33)
    // and LinkedTurretPlacement.Tick (the Csac type-8 twin). Expected matrices below come from
    // Spin232, an independent transcription of the MAIN builder's y == 0 subtree, never read back
    // from the port; the z == 0 spawn/steering bases use Ps1.Rotation (both builders agree there).

    /// <summary>One solo frame with no walker sub-steps: message 6 still runs at the locomotion dt.</summary>
    private static void StepSpinFrame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 0, 0, AnalogPad.Digital);

    /// <summary>
    /// Acceptance: shipped CW/M4A1 Cact record 279 (type 6, tACT +0x40 = 0x08, speed word 2048 ->
    /// speed 6, heading 0xFFFF, non-animated Cobj 68) spins through the production LevelScene ->
    /// CactLinkedPropLoader -> LinkedPropPlacement.Tick path. Each solo frame the yaw advances by
    /// dt * 6 mod 0x1000, the matrix equals gBuildRotationMatrix(0xFFFF, 0, yaw) (Spin232, the MAIN
    /// func_800188D0) and the +0x5C vertex is re-transformed from the frame vertex under it, while
    /// the +0x50 translation, the timer and flag 2 stand. The nearby non-spin type-8 record 207
    /// (flag 1, mode 0, speed 18) keeps its own steering form Ps1.Rotation(yaw, 0, 0) in the same
    /// frames. A queued (0x2D, 0) still sets flag 4 and freezes yaw/matrix/vertex; (0x2D, 1) resumes.
    /// Removing the spin block fails at the first yaw assertion; swapping the MAIN builder for the
    /// func_80018DC0 variant fails at the matrix assertion (they differ in the z != 0, x != 0 branch).
    /// </summary>
    [MissionFact(M4A1)]
    public void ShippedM4A1Record279_SpinFlag_AdvancesYawAndRebuildsTheMatrixAndVertex_StopsUnder0x2D()
    {
        string mission = RetailMissions.Find(M4A1)!;
        var records = MissionEntities.Parse(File.ReadAllBytes(mission));
        // The shipped M4A1 type-6 spin census: exactly these four records set tACT +0x40 bit 8.
        Assert.Equal(new[] { 279, 308, 476, 477 }, records
            .Where(r => r.Container == EntityContainer.Cact && r.Type == 6 && (r.U8(0x40) & 8) != 0)
            .Select(r => r.Id).OrderBy(id => id).ToArray());
        var shipped = records.Single(r => r.Id == 279 && r.Type == 6);
        Assert.Equal(0x08, shipped.U8(0x40));
        Assert.Equal(2048, shipped.U16(0x3C));
        Assert.Equal(0xFFFF, shipped.U16(0x38));

        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();
        var entity = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == 279);
        var p = entity.Placement;
        scene.AttachWalker(new MechBody { X = entity.X, Y = entity.Y, Z = entity.Z, Form = 0 });
        var nb = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == 207);

        // gInitObjectFromDef.c:380-383 init: flag 2, speed 6, the timer seeded to the heading.
        Assert.Equal(2, p.PropFlags);
        Assert.Equal(6, p.Speed);                                 // (2048 * 16 / 300) >> 4
        Assert.Equal(-1, p.Heading);
        Assert.Equal(-1, p.Timer);                                // +0xF0 = st+0x38 = 0xFFFF
        Assert.Equal(-1, p.Yaw);
        Assert.Equal(0, p.Pitch);
        Assert.Null(entity.Animation);                            // Cobj 68 is non-animated
        var frame = scene.ModelById(68)!.FrameBounds[0];
        var spawnPos = (entity.X, entity.Y, entity.Z);
        int[] spawnBasis = Ps1.Rotation(0xFFFF, 0, 0);            // z == 0: both builders agree
        Assert.Equal(spawnBasis, p.Pose.W);
        Assert.Equal(Ps1.Transform(spawnPos, spawnBasis, frame[0], frame[1], frame[2]), p.ReferenceVertex);
        // The non-spin neighbour 207: flag 1, mode 0, speed 18, heading 0.
        Assert.Equal(1, nb.Placement.PropFlags);
        Assert.Equal(18, nb.Placement.Speed);
        Assert.Equal(0, nb.Placement.Yaw);

        int expectedYaw = p.Yaw;
        int nbYaw = nb.Placement.Yaw;
        for (int f = 0; f < 5; f++)
        {
            StepSpinFrame(scene);
            expectedYaw = (expectedYaw + RetailClock.LocomotionTicks * 6) & 0xFFF;
            Assert.Equal(expectedYaw, p.Yaw);                     // :175 yaw += dt * speed mod 0x1000
            int[] expectedBasis = Spin232.Rotation(0xFFFF, 0, expectedYaw);   // :176 MAIN builder
            Assert.Equal(expectedBasis, p.Pose.W);
            Assert.NotEqual(spawnBasis, p.Pose.W);                // the matrix really moved
            Assert.NotEqual(Ps1.Rotation(expectedYaw, 0, 0), p.Pose.W);   // not the steering (yaw,0,0) form
            // :177-178 the +0x5C vertex re-transformed under the new matrix; +0x50 translation stands.
            Assert.Equal(Ps1.Transform(spawnPos, expectedBasis, frame[0], frame[1], frame[2]), p.ReferenceVertex);
            Assert.Equal(spawnPos, (entity.X, entity.Y, entity.Z));
            Assert.Equal((spawnPos.X, spawnPos.Y, spawnPos.Z), (p.Pose.Tx, p.Pose.Ty, p.Pose.Tz));
            Assert.Equal(2, p.PropFlags);
            Assert.Equal(-1, p.Timer);                            // the spin never decrements the x angle
            Assert.Equal(f + 1, entity.Message6Count);
            // The nearby non-spin type-8 neighbour keeps its mode-0 steering, untouched by the spin.
            nbYaw = (nbYaw + RetailClock.LocomotionTicks * 18) & 0xFFF;
            Assert.Equal(nbYaw, nb.Placement.Yaw);
            Assert.Equal(Ps1.Rotation(nbYaw, 0, 0), nb.Placement.Pose.W);
            Assert.Equal(f + 1, nb.Message6Count);
        }

        // Acceptance: a queued (0x2D, 0) still freezes the prop (flag 4 return at :173 precedes spin).
        var pads = scene.PurchasePads!;
        Assert.True(pads.SendEntityCommand(entity, 0x2D, 0));
        StepSpinFrame(scene);
        Assert.Equal(6, p.PropFlags);
        Assert.Equal(0, pads.QueuedCommandCount(entity));
        int frozenYaw = p.Yaw;
        Assert.Equal(expectedYaw, frozenYaw);                     // the stop frame itself does not spin
        int[] frozenBasis = (int[])p.Pose.W.Clone();
        var frozenVertex = p.ReferenceVertex;
        int frozenMsg6 = entity.Message6Count;
        for (int t = 0; t < 3; t++)
        {
            StepSpinFrame(scene);
            Assert.Equal(6, p.PropFlags);
            Assert.Equal(frozenYaw, p.Yaw);
            Assert.Equal(frozenBasis, p.Pose.W);
            Assert.Equal(frozenVertex, p.ReferenceVertex);
            Assert.Equal(frozenMsg6 + t + 1, entity.Message6Count);   // still ticked, just frozen
        }
        Assert.True(pads.SendEntityCommand(entity, 0x2D, 1));
        StepSpinFrame(scene);
        Assert.Equal(2, p.PropFlags);
        Assert.Equal((frozenYaw + RetailClock.LocomotionTicks * 6) & 0xFFF, p.Yaw);
        Assert.Equal(Spin232.Rotation(0xFFFF, 0, p.Yaw), p.Pose.W);
    }

    /// <summary>
    /// Acceptance: a non-spin neighbour is unchanged. Shipped CW/M4A1 Cact record 124 (type 6,
    /// tACT +0x40 = 0x00, heading 0x400, Cobj 45) carries no flag 2, so the spin block never runs:
    /// across solo frames its yaw stays at the heading, its matrix stays the spawn heading basis
    /// and its +0x5C vertex stands, while message 6 still ticks it. A mutation that spins every
    /// prop (dropping the flag-2 gate) rebuilds the matrix over the unseeded timer 0 and fails the
    /// pose assertion even though its speed is 0.
    /// </summary>
    [MissionFact(M4A1)]
    public void ShippedM4A1IdleRecord124_WithoutTheSpinFlag_StaysAtItsSpawnPoseWhileTicked()
    {
        string mission = RetailMissions.Find(M4A1)!;
        var shipped = MissionEntities.Parse(File.ReadAllBytes(mission))
            .Single(r => r.Id == 124 && r.Type == 6 && r.Container == EntityContainer.Cact);
        Assert.Equal(0x00, shipped.U8(0x40));                     // no spin, no steering
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();
        var entity = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == 124);
        var p = entity.Placement;
        scene.AttachWalker(new MechBody { X = entity.X, Y = entity.Y, Z = entity.Z, Form = 0 });
        Assert.Equal(0, p.PropFlags);
        Assert.Equal(0, p.Speed);
        Assert.Equal(1024, p.Heading);
        Assert.Equal(1024, p.Yaw);
        var frame = scene.ModelById(shipped.Model())!.FrameBounds[0];
        var spawnPos = (entity.X, entity.Y, entity.Z);
        int[] spawnBasis = Ps1.Rotation(1024, 0, 0);
        Assert.Equal(spawnBasis, p.Pose.W);
        var spawnVertex = Ps1.Transform(spawnPos, spawnBasis, frame[0], frame[1], frame[2]);
        Assert.Equal(spawnVertex, p.ReferenceVertex);
        for (int f = 0; f < 3; f++)
        {
            StepSpinFrame(scene);
            Assert.Equal(f + 1, entity.Message6Count);            // the prop is still ticked
            Assert.Equal(0, p.PropFlags);
            Assert.Equal(1024, p.Yaw);
            Assert.Equal(spawnBasis, p.Pose.W);
            Assert.Equal(spawnVertex, p.ReferenceVertex);
            Assert.Equal(spawnPos, (entity.X, entity.Y, entity.Z));
        }
    }

    /// <summary>
    /// Census: all eight shipped CW/M1A1 type-33 spin records (tACT +0x40 = 0x08, speed word 2457)
    /// load through the production Cact loader with flag 2, speed (2457 * 16 / 300) >> 4 = 8 and the
    /// +0xF0 timer seeded to the heading (gInitObjectFromDef.c:382), spanning the heading families
    /// 0x000 / 0x400 / 0xC00. Type 33 shares LinkedPropPlacement.Tick with kind 6, so the same spin
    /// block drives it; this pins the flag/speed/timer threading across the shipped spin census.
    /// </summary>
    [MissionFact(M1A1)]
    public void ShippedM1A1_AllType33SpinRecords_LoadWithFlag2Speed8AndTheHeadingTimerSeed()
    {
        string mission = RetailMissions.Find(M1A1)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();
        var spinRecords = MissionEntities.Parse(File.ReadAllBytes(mission))
            .Where(r => r.Container == EntityContainer.Cact && r.Type == 33 && (r.U8(0x40) & 8) != 0)
            .ToList();
        Assert.Equal(new[] { 128, 129, 207, 210, 238, 378, 400, 472 },
            spinRecords.Select(r => r.Id).OrderBy(id => id).ToArray());
        var byId = scene.Entities!.Units.OfType<CactLinkedPropEntity>().ToLookup(e => e.RecordId);
        foreach (var r in spinRecords)
        {
            Assert.Equal(0x08, r.U8(0x40));
            Assert.Equal(2457, r.U16(0x3C));
            var p = byId[r.Id].Single().Placement;
            Assert.Equal(2, p.PropFlags);
            Assert.Equal(8, p.Speed);                             // (2457 * 16 / 300) >> 4
            int heading = unchecked((short)r.U16(0x38));
            Assert.Equal(heading, p.Heading);
            Assert.Equal(heading, p.Timer);                       // gInitObjectFromDef.c:382 seed
            Assert.Equal(heading, p.Yaw);
            Assert.Equal(0, p.Pitch);
        }
    }

    /// <summary>
    /// Csac twin parity: LinkedTurretPlacement.Tick carries the same flag-2 spin block. No shipped
    /// PA record sets tACT +0x40 bit 8 (todo 232 census), so the twin's spin is latent in retail
    /// data; CONFT record 18 (the shipped type-8 defender, gun Cobj 20, base Cobj 21, speed word
    /// 2457, heading 0xC00) is re-authored with only the option byte set to 0x08 and spawned through
    /// the production CsacUnitSpawner, exactly like the todo-77 ConftType6 vectors. The init seeds
    /// the +0xF0 timer to the heading 3072 (gInitObjectFromDef.c:382 - the baseline left it 0), and
    /// each frame the yaw advances by dt * 8 mod 0x1000 with TurretPose rebuilt by the MAIN builder
    /// gBuildRotationMatrix(3072, 0, yaw) over the attachment translation, the base pose untouched.
    /// (0x2D, 0) freezes it under flag 4 and (0x2D, 1) resumes. Removing the twin's spin block fails
    /// at the yaw assertion; removing the timer seed fails at the matrix assertion (x angle 0).
    /// </summary>
    [ConftFact]
    public void ConftType8Gun_SpinFlag_SpinsOverTheHeadingTimerSeed_AndStopsUnderFlag04()
    {
        var scene = ConftScene();
        var shipped = MissionEntities.Parse(File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!))
            .Single(r => r.Id == 18 && r.Type == 8);
        Assert.Equal(0x07, shipped.U8(0x40));                     // shipped: steering bits, no spin
        Assert.Equal(2457, shipped.U16(0x3C));
        Assert.Equal(0x0C00, shipped.U16(0x38));
        byte[] src = (byte[])shipped.Source.Clone();
        src[0x40] = 0x08;                                         // bit 8 on, steering bits off
        var spinRecord = shipped with { Source = src };
        var spawner = scene.CsacSpawner!;
        var unit = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(spinRecord)!, 1));
        var lt = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        Assert.Equal(2, lt.PropFlags);
        Assert.Equal(8, lt.Speed);                                // (2457 * 16 / 300) >> 4
        Assert.Equal(3072, lt.Heading);
        Assert.Equal(3072, lt.Timer);                             // gInitObjectFromDef.c:382 seed
        Assert.Equal(3072, lt.Yaw);
        Assert.Equal(20, lt.GunModel!.Id);
        var attachment = (lt.TurretPose.Tx, lt.TurretPose.Ty, lt.TurretPose.Tz);
        int[] baseBasis = (int[])lt.BasePose.W.Clone();
        var baseTrans = (lt.BasePose.Tx, lt.BasePose.Ty, lt.BasePose.Tz);
        var frame = scene.ModelById(20)!.FrameBounds[0];
        int[] spawnBasis = Ps1.Rotation(3072, 0, 0);
        Assert.Equal(spawnBasis, lt.TurretPose.W);
        Assert.Equal(Ps1.Transform(attachment, spawnBasis, frame[0], frame[1], frame[2]), lt.ReferenceVertex);

        int expectedYaw = lt.Yaw;
        for (int f = 0; f < 3; f++)
        {
            StepSpinFrame(scene);
            expectedYaw = (expectedYaw + RetailClock.LocomotionTicks * 8) & 0xFFF;
            Assert.Equal(expectedYaw, lt.Yaw);
            int[] expectedBasis = Spin232.Rotation(3072, 0, expectedYaw);
            Assert.Equal(expectedBasis, lt.TurretPose.W);
            Assert.NotEqual(Ps1.Rotation(expectedYaw, 0, 0), lt.TurretPose.W);   // not the steering form
            Assert.Equal(Ps1.Transform(attachment, expectedBasis, frame[0], frame[1], frame[2]), lt.ReferenceVertex);
            Assert.Equal(attachment, (lt.TurretPose.Tx, lt.TurretPose.Ty, lt.TurretPose.Tz));
            Assert.Equal(baseBasis, lt.BasePose.W);               // the base pose is never touched
            Assert.Equal(baseTrans, (lt.BasePose.Tx, lt.BasePose.Ty, lt.BasePose.Tz));
            Assert.Equal(3072, lt.Timer);
            Assert.Equal(f + 1, unit.Message6Count);
        }

        var pads = scene.PurchasePads!;
        Assert.True(pads.SendEntityCommand(unit, 0x2D, 0));
        StepSpinFrame(scene);
        Assert.Equal(6, lt.PropFlags);
        int frozenYaw = lt.Yaw;
        int[] frozenBasis = (int[])lt.TurretPose.W.Clone();
        var frozenVertex = lt.ReferenceVertex;
        for (int t = 0; t < 2; t++)
        {
            StepSpinFrame(scene);
            Assert.Equal(6, lt.PropFlags);
            Assert.Equal(frozenYaw, lt.Yaw);
            Assert.Equal(frozenBasis, lt.TurretPose.W);
            Assert.Equal(frozenVertex, lt.ReferenceVertex);
        }
        Assert.True(pads.SendEntityCommand(unit, 0x2D, 1));
        StepSpinFrame(scene);
        Assert.Equal(2, lt.PropFlags);
        Assert.Equal((frozenYaw + RetailClock.LocomotionTicks * 8) & 0xFFF, lt.Yaw);
        Assert.Equal(Spin232.Rotation(3072, 0, lt.Yaw), lt.TurretPose.W);
    }

    /// <summary>
    /// Independent transcription of the spin block's matrix factory gBuildRotationMatrix
    /// (func_800188D0, gBuildRotationMatrix.c) for the y == 0 subtree the spin always passes
    /// (gUpdatePropTick.c:176 gBuildRotationMatrix(timer, 0, yaw)). Only the ported sine/cosine
    /// table func_8001846C (RetailAngles.SinCos) is shared with the port; every product and shift
    /// below is transcribed straight from the C. This is the MAIN builder, NOT the func_80018DC0
    /// variant (ScriptRender.Rotation) the init/steering halves use: in the z != 0, x != 0 branch
    /// the two differ (MAIN m1 = sz, m2 = -(cz*sx)>>12, m5 = (sz*sx)>>12, m6 = sx, m7 = 0; the
    /// variant m1 = (cx*sz)>>12, m2 = -sx, m5 = 0, m6 = (cz*sx)>>12, m7 = (sz*sx)>>12). Ps1.Rotation
    /// only covers z == 0, where both builders agree, so the spin needs this separate oracle.
    /// </summary>
    private static class Spin232
    {
        public static int[] Rotation(int x, int y, int z)
        {
            if (y != 0) throw new NotSupportedException("the spin block always passes y == 0");
            x &= 0xFFF; z &= 0xFFF;
            var m = new int[9];
            if (z == 0)
            {
                m[4] = 0x10000;
                if (x != 0)
                {
                    var (sx, cx) = RetailAngles.SinCos(x);
                    m[0] = cx; m[8] = cx; m[6] = sx; m[2] = -sx;
                }
                else { m[0] = 0x10000; m[8] = 0x10000; }
            }
            else
            {
                var (sz, cz) = RetailAngles.SinCos(z);
                if (x == 0)
                {
                    m[0] = cz; m[4] = cz; m[1] = sz; m[3] = -sz; m[8] = 0x10000;
                }
                else
                {
                    var (sx, cx) = RetailAngles.SinCos(x);
                    m[6] = sx; m[7] = 0; m[8] = cx; m[1] = sz; m[4] = cz;
                    int sx4 = sx >> 2, sz4 = sz >> 2, cz4 = cz >> 2, cx4 = cx >> 2;
                    m[0] = (cz4 * cx4) >> 12;
                    m[2] = -(cz4 * sx4) >> 12;
                    m[3] = -(sz4 * cx4) >> 12;
                    m[5] = (sz4 * sx4) >> 12;
                }
            }
            return m;
        }
    }

    // ---- todo 235: kind-33 second (type-6) child at the base part-1 vertex ----
    // gInitObjectFromDef.c:303-325: for st->unk04 == 0x21 (33), swaps st->unk38 with st->unk42,
    // swaps request +0x04 (aRSL 0..1) with +0x24 (aRSL 4..5, record.Model(2)), sets st->unk04 = 6,
    // spawns obj->unk100 via gSpawnQueuedEntity, links obj->unk100 / obj->unk104 and sets 0x800000,
    // places the child at gTransformPartVertex(base + 0x28, 1, child + 0x50), and transforms +0x5C.

    /// <summary>
    /// Acceptance: loading CW/M1A1 spawns, for record 128 (and every shipped kind-33 record),
    /// a type-6 child at the type-11 base's part-1 vertex with heading tACT +0x42 (0xC00),
    /// ticked through AdvanceSoloFrame and drawn in the Cact unit pass with its faces
    /// attributed to CactLinkedPropPrimitives (including todo 230's UV offset path).
    /// Mutation: skipping the kind-33 child spawn turns this test red.
    /// </summary>
    [MissionFact(M1A1)]
    public void ShippedM1A1Record128_Kind33_SpawnsType6ChildAtBasePart1Vertex_TicksAndDrawsAttributedFaces()
    {
        string mission = RetailMissions.Find(M1A1)!;
        var records = MissionEntities.Parse(File.ReadAllBytes(mission));
        var shipped = records.Single(r => r.Container == EntityContainer.Cact && r.Id == 128 && r.Type == 33);
        Assert.Equal(0x400, shipped.U16(0x38));
        Assert.Equal(0xC00, shipped.U16(0x42));
        Assert.Equal(50, shipped.Model(0));
        Assert.Equal(51, shipped.Model(1));
        Assert.Equal(50, shipped.Model(2));

        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();

        var parent = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == 128);
        var child = Assert.Single(scene.Entities.Units.OfType<CactLinkedPropChildEntity>(), e => e.RecordId == 128);
        Assert.Same(child, parent.Child);
        Assert.Same(parent, child.Parent);
        Assert.Equal(33, parent.DispatchType);
        Assert.Equal(6, child.DispatchType);
        Assert.True(child.RuntimeId > 0);
        Assert.NotEqual(parent.RuntimeId, child.RuntimeId);
        Assert.Equal(0, parent.HandleMessage(10, scene.Entities, child));
        Assert.Equal(0, child.HandleMessage(10, scene.Entities, parent));

        var baseModel = scene.ModelById(51)!;
        var childModel = scene.ModelById(50)!;
        Assert.Same(baseModel, parent.BaseModel);
        Assert.Same(childModel, child.Model);

        var basePose = parent.BasePose!.Value;
        int part1 = (byte)(baseModel.Header[9] >> 8);
        Assert.Equal(59, part1);
        var v1 = baseModel.Vertices[1][part1];
        var expectedChildOrigin = Ps1.Transform((basePose.Tx, basePose.Ty, basePose.Tz), basePose.W, v1.X, v1.Y, v1.Z);
        Assert.Equal(expectedChildOrigin, (child.X, child.Y, child.Z));
        Assert.NotEqual((parent.X, parent.Y, parent.Z), (child.X, child.Y, child.Z));

        // Child init uses heading tACT +0x42 (0xC00), spin flag 2, speed 8, timer seeded to heading.
        Assert.Equal(0xC00, child.Placement.Heading);
        Assert.Equal(0xC00, child.Placement.Yaw);
        Assert.Equal(0xC00, child.Placement.Timer);
        Assert.Equal(2, child.Placement.PropFlags);
        Assert.Equal(8, child.Placement.Speed);
        int[] childSpawnBasis = Ps1.Rotation(0xC00, 0, 0);
        Assert.Equal(childSpawnBasis, child.Placement.Pose.W);
        var frame = childModel.FrameBounds[0];
        Assert.Equal(Ps1.Transform(expectedChildOrigin, childSpawnBasis, frame[0], frame[1], frame[2]),
            child.Placement.ReferenceVertex);

        // Every shipped kind-33 record in M1A1 spawns its child at its own base part-1 vertex with tACT +0x42.
        foreach (var r in records.Where(r => r.Container == EntityContainer.Cact && r.Type == 33))
        {
            var p = scene.Entities.Units.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == r.Id);
            var c = Assert.IsType<CactLinkedPropChildEntity>(p.Child);
            var bp = p.BasePose!.Value;
            var expectedOrigin = Ps1.Transform((bp.Tx, bp.Ty, bp.Tz), bp.W, v1.X, v1.Y, v1.Z);
            Assert.Equal(expectedOrigin, (c.X, c.Y, c.Z));
            Assert.Equal(unchecked((short)r.U16(0x42)), c.Placement.Heading);
        }

        // Tick through AdvanceSoloFrame with the walker beside record 128 so the cull keeps it active.
        scene.AttachWalker(new MechBody { X = parent.X, Y = parent.Y, Z = parent.Z, Form = 0 });
        int expectedChildYaw = child.Placement.Yaw;
        for (int f = 0; f < 3; f++)
        {
            StepSpinFrame(scene);
            expectedChildYaw = (expectedChildYaw + RetailClock.LocomotionTicks * 8) & 0xFFF;
            Assert.Equal(f + 1, parent.Message6Count);
            Assert.Equal(f + 1, child.Message6Count);
            Assert.Equal(expectedChildYaw, child.Placement.Yaw);
            int[] expectedBasis = Spin232.Rotation(0xC00, 0, expectedChildYaw);
            Assert.Equal(expectedBasis, child.Placement.Pose.W);
            Assert.Equal(expectedChildOrigin, (child.X, child.Y, child.Z));
            Assert.Equal(Ps1.Transform(expectedChildOrigin, expectedBasis, frame[0], frame[1], frame[2]),
                child.Placement.ReferenceVertex);
        }

        // Render and verify the child's faces are drawn and attributed to CactLinkedPropPrimitives,
        // and that todo 230's UV offset path applies to the child.
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (child.X + 4000, child.Y, child.Z);
        StepSpinFrame(scene);
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        scene.Render(camera);
        int withChild = scene.CactLinkedPropPrimitives;
        int spawnedWithChild = scene.SpawnedUnitPrimitives;
        byte[] rgbWithoutUv = (byte[])scene.Rgb.Clone();

        var view = scene.LastView!.Value;
        int order = 0;
        int expectedChildFaces = scene.QueueModel(childModel, childModel.Vertices[1], 0,
            scene.PlacedMatrix(child.X, child.Y, child.Z, view, child.Placement.Pose.W), 0xFF, ref order, child.ModelUvOffset);
        Assert.True(expectedChildFaces > 0);
        Assert.Equal(withChild, scene.CactLinkedPropPrimitives);

        child.Uv93 = 0x10;
        scene.Render(camera);
        Assert.NotEqual(rgbWithoutUv, scene.Rgb);
        child.Uv93 = 0;

        LiveEntity.Retire(child, scene.Entities);
        scene.Render(camera);
        Assert.Equal(withChild - expectedChildFaces, scene.CactLinkedPropPrimitives);
        Assert.Equal(spawnedWithChild, scene.SpawnedUnitPrimitives);

        int baseFaces = scene.QueueModel(baseModel, baseModel.Vertices[1], 0,
            scene.PlacedMatrix(basePose.Tx, basePose.Ty, basePose.Tz, view, basePose.W), 0xFF, ref order);
        int parentFaces = scene.QueueModel(parent.Model!, parent.Model!.Vertices[1], 0,
            scene.PlacedMatrix(parent.X, parent.Y, parent.Z, view, parent.Placement.Pose.W), 0xFF, ref order, parent.ModelUvOffset);
        Assert.True(baseFaces > 0);
        // gInitObjectFromDef.c:297 and 8004D444.c:59: the base is its own list member, so it
        // survives the parent's retirement and leaves the pass on its own message 4.
        var baseEntity = Assert.IsType<LinkedPropBaseEntity>(parent.BaseEntity);
        LiveEntity.Retire(parent, scene.Entities);
        scene.Render(camera);
        Assert.Equal(withChild - expectedChildFaces - parentFaces, scene.CactLinkedPropPrimitives);

        LiveEntity.Retire(baseEntity, scene.Entities);
        scene.Render(camera);
        Assert.Equal(withChild - expectedChildFaces - parentFaces - baseFaces, scene.CactLinkedPropPrimitives);
    }

    /// <summary>
    /// Acceptance: a kind-8 linked prop (and every non-33 Cact linked prop) spawns no second
    /// type-6 child entity.
    /// </summary>
    [MissionFact(M4A1)]
    public void ShippedM4A1Record131_Kind8_SpawnsNoSecondChildEntity()
    {
        string mission = RetailMissions.Find(M4A1)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();

        var type8 = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Where(e => e.DispatchType == 8).ToList();
        Assert.Equal(31, type8.Count);
        var record131 = type8.Single(e => e.RecordId == 131);
        Assert.Null(record131.Child);
        Assert.Null(record131.Placement.Child);
        Assert.All(type8, prop =>
        {
            Assert.Null(prop.Child);
            Assert.Null(prop.Placement.Child);
        });
        Assert.Empty(scene.Entities.Units.OfType<CactLinkedPropChildEntity>());
    }
}
