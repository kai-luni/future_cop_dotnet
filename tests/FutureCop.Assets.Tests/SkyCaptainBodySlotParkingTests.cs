using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 141 regression: func_80033608's null-target parking through the production Sky Captain
/// setup and reset path. The body attack slot at +0xA0 is the owner block func_80033608 writes
/// (+0xA6 mode, +0xA8 value, +0xB4 reload source, +0xB6 retry); the two AI slots at +0x50/+0x78
/// mirror every write. C: src/game/gameplay-ai/gSetDroneAttackTarget.c:91-105 (@leaf 80033608),
/// tests/host/leaf_fewmore_b_harness.c:267 (transition to mode 4 and a second null call already
/// parked), gInitStrategicDrone.c:204-206 (spawn parking of body and mirrors).
/// </summary>
/// <remarks>
/// No visible gameplay impact is claimed: no verified retail scene is known that reaches the
/// differing state (a scheduler-rewritten body slot mode at a null-target reset).
/// </remarks>
public sealed class SkyCaptainBodySlotParkingTests
{
    /// <summary>
    /// gInitStrategicDrone.c:204-206: the two AI slot modes and the body slot mode (+0xA6) park
    /// at 4, and the body slot value (+0xA8) plus both AI slot values take the mirror base word
    /// (ai+0x1B, record +0x54 written at :199) - through the production spawn path.
    /// </summary>
    [ConftFact]
    public void Spawn_ParksBodySlotAndBothAiSlots_AtMode4WithMirrorBase()
    {
        var scene = LoadScene();
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        byte mirrorBase = (byte)sky.Record!.U8(0x54);   // gInitStrategicDrone.c:199 src->unk54

        Assert.Equal(4, drone.BodySlot.TargetClass06);
        Assert.Equal(4, drone.Slot0.TargetClass06);
        Assert.Equal(4, drone.Slot1.TargetClass06);
        Assert.Equal((ushort)mirrorBase, drone.BodySlot.Value08);
        Assert.Equal((ushort)mirrorBase, drone.Slot0.Value08);
        Assert.Equal((ushort)mirrorBase, drone.Slot1.Value08);
    }

    /// <summary>
    /// func_80033608's null path (gSetDroneAttackTarget.c:91-105) after the attack scheduler
    /// rewrote the live body slot mode: the gate reads the live +0xA6 word, so mode 4 and the
    /// mirror base are restored on the body slot and both AI slots, the retry timers take the
    /// live reload word +0xB4, and the existing target pointer survives (leaf_fewmore_b:
    /// "null branch does not clear animation pointer").
    /// </summary>
    [ConftFact]
    public void NullCall_AfterSchedulerModeChange_ParksBodySlotAndMirrors_AndKeepsTarget()
    {
        var scene = LoadScene();
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        byte mirrorBase = (byte)sky.Record!.U8(0x54);
        ushort moved = mirrorBase == 0x2A ? (ushort)0x2B : (ushort)0x2A;
        var world = new SkyCaptainSystem.TickWorld(sky, drone, _ => 0);

        // Production non-null call first (gSetDroneAttackTarget.c:80-88): owner +0xB8/+0xBC and
        // both AI slots take the target, so the null calls have a pointer to preserve.
        var unit = RequireOneUnit(sky);
        world.SetDroneAttackTarget(sky.StrategySelf, unit);
        var target = drone.BodySlot.Target18;
        Assert.NotNull(target);
        Assert.Same(target, drone.Slot0.Target18);
        Assert.Same(target, drone.Slot1.Target18);
        int targetValue = drone.BodySlot.Target18Value;

        // The scheduler's own command application (func_8005FFB8, 8005FFB8.c:80-87) rewrites the
        // live slots: opcode 0x1F sets TargetClass06 = 1 and Value08 = arg. func_80060238 runs on
        // the body slot and both AI slots (StepAttackScheduler: ai+0x50/ai+0x78), so all three
        // leave the parked state behind the shadow's back.
        ApplySchedulerCommand(drone.BodySlot, sky, 0x1F, moved);
        ApplySchedulerCommand(drone.Slot0, sky, 0x1F, moved);
        ApplySchedulerCommand(drone.Slot1, sky, 0x1F, moved);
        Assert.Equal(1, drone.BodySlot.TargetClass06);
        Assert.Equal(1, drone.Slot0.TargetClass06);
        Assert.Equal(1, drone.Slot1.TargetClass06);
        Assert.Equal(moved, drone.BodySlot.Value08);
        Assert.Equal(moved, drone.Slot0.Value08);
        Assert.Equal(moved, drone.Slot1.Value08);
        // The live reload word moves so the retry refresh is observable (C harness: owner.valueB4).
        drone.BodySlot.RetryReload14 = 9;

        // First null call through the production reset path (StrategicDroneTick.cs:95 calls
        // TickWorld.SetDroneAttackTarget(self) -> func_80033608(self, 0)): the live mode is 1.
        world.SetDroneAttackTarget(drone.Drone);
        Assert.Equal(4, drone.BodySlot.TargetClass06);              // :99 owner->modeA6
        Assert.Equal(4, drone.Slot0.TargetClass06);                 // :98 mirror->mode56
        Assert.Equal(4, drone.Slot1.TargetClass06);                 // :97 mirror->mode7E
        Assert.Equal((ushort)mirrorBase, drone.BodySlot.Value08);   // :104 owner->valueA8
        Assert.Equal((ushort)mirrorBase, drone.Slot0.Value08);      // :103 mirror->value58
        Assert.Equal((ushort)mirrorBase, drone.Slot1.Value08);      // :102 mirror->value80
        short reload = drone.BodySlot.RetryReload14;                // :91 half = owner->valueB4
        Assert.Equal(reload, drone.BodySlot.Retry16);               // :94 owner->valueB6
        Assert.Equal(reload, drone.Slot0.Retry16);                  // :93 mirror->value66
        Assert.Equal(reload, drone.Slot1.Retry16);                  // :92 mirror->value8E
        Assert.Same(target, drone.BodySlot.Target18);               // +0xB8 intact
        Assert.Same(target, drone.Slot0.Target18);
        Assert.Same(target, drone.Slot1.Target18);
        Assert.Equal(targetValue, drone.BodySlot.Target18Value);
    }

    /// <summary>
    /// A second null call while the body slot is already parked at mode 4 (leaf_fewmore_b:
    /// "mode four suppresses reinitialization"): the scheduler moved Value08 again through
    /// opcode 0x22 (class stays 4) and the reload word moved, but only the retry values refresh -
    /// mode, restored values and the target pointer are preserved (gSetDroneAttackTarget.c:95).
    /// </summary>
    [ConftFact]
    public void SecondNullCall_AlreadyInMode4_OnlyRefreshesRetryValues()
    {
        var scene = LoadScene();
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        byte mirrorBase = (byte)sky.Record!.U8(0x54);
        ushort moved = mirrorBase == 0x2A ? (ushort)0x2B : (ushort)0x2A;
        var world = new SkyCaptainSystem.TickWorld(sky, drone, _ => 0);

        var unit = RequireOneUnit(sky);
        world.SetDroneAttackTarget(sky.StrategySelf, unit);
        var target = drone.BodySlot.Target18;
        Assert.NotNull(target);

        // Park once through the gate (live mode 1 -> 4) on all three slots, then move Value08
        // again while the mode stays 4: opcode 0x22 sets TargetClass06 = 4 and Value08 = arg
        // (8005FFB8.c:80-87).
        ApplySchedulerCommand(drone.BodySlot, sky, 0x1F, moved);
        ApplySchedulerCommand(drone.Slot0, sky, 0x1F, moved);
        ApplySchedulerCommand(drone.Slot1, sky, 0x1F, moved);
        world.SetDroneAttackTarget(drone.Drone);
        ApplySchedulerCommand(drone.BodySlot, sky, 0x22, moved);
        ApplySchedulerCommand(drone.Slot0, sky, 0x22, moved);
        ApplySchedulerCommand(drone.Slot1, sky, 0x22, moved);
        Assert.Equal(4, drone.BodySlot.TargetClass06);
        Assert.Equal(4, drone.Slot0.TargetClass06);
        Assert.Equal(4, drone.Slot1.TargetClass06);
        Assert.Equal(moved, drone.BodySlot.Value08);
        Assert.Equal(moved, drone.Slot0.Value08);
        Assert.Equal(moved, drone.Slot1.Value08);

        // The reload word moves first so the retry refresh is observable (C harness: owner.valueB4 = 9).
        drone.BodySlot.RetryReload14 = 9;
        world.SetDroneAttackTarget(drone.Drone);

        // Only the retry values refresh (:91-94).
        Assert.Equal(9, drone.BodySlot.Retry16);
        Assert.Equal(9, drone.Slot0.Retry16);
        Assert.Equal(9, drone.Slot1.Retry16);
        // Mode stays 4 and nothing is re-restored (:95 gate closed): every Value08 keeps the
        // scheduler-moved value instead of taking the mirror base again (C harness:
        // "mode four suppresses reinitialization" - valueA8 stays 228 when base1B moves to 77).
        Assert.Equal(4, drone.BodySlot.TargetClass06);
        Assert.Equal(4, drone.Slot0.TargetClass06);
        Assert.Equal(4, drone.Slot1.TargetClass06);
        Assert.Equal(moved, drone.BodySlot.Value08);
        Assert.Equal(moved, drone.Slot0.Value08);
        Assert.Equal(moved, drone.Slot1.Value08);
        Assert.Same(target, drone.BodySlot.Target18);
        Assert.Same(target, drone.Slot0.Target18);
        Assert.Same(target, drone.Slot1.Target18);
    }

    /// <summary>
    /// The retail CONFT.MIS body descriptor happens to encode class 4 and range 1 = mirror base,
    /// so the parked spawn state is satisfied by data coincidence there. Re-spawning the same
    /// production system with a descriptor that does NOT match proves the init writes of
    /// gInitStrategicDrone.c:205-206 are authoritative: the body slot takes mode 4 and the mirror
    /// base instead of the descriptor's class/range.
    /// </summary>
    [ConftFact]
    public void Spawn_WithNonParkedBodyDescriptor_BodySlotTakesMode4AndMirrorBase()
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        var records = MissionEntities.Parse(File.ReadAllBytes(mission)).ToList();
        // The same record the production spawn picks (Cact before Csac).
        var captain = records
            .Where(r => r.Type == SkyCaptainSystem.SkyCaptainType)
            .OrderBy(r => r.Container == EntityContainer.Cact ? 0 : 1)
            .First();
        int index = records.FindIndex(r => ReferenceEquals(r, captain));
        var source = (byte[])captain.Source.Clone();
        source[0x29] = 2;                        // TargetClassF05: not 4
        source[0x2A] = 0x2A; source[0x2B] = 0;   // RangeF06: not the mirror base
        records[index] = captain with { Source = source };

        var scene = LoadScene();
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        sky.SpawnFromRecords(records, (0, 0, 0));
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        byte mirrorBase = (byte)sky.Record!.U8(0x54);   // unchanged: record +0x54

        Assert.Equal(4, drone.BodySlot.TargetClass06);            // :205 owner->unkA6, not the descriptor's 2
        Assert.Equal((ushort)mirrorBase, drone.BodySlot.Value08); // :206 owner->unkA8, not 0x2A
        Assert.Equal(4, drone.Slot0.TargetClass06);               // :204
        Assert.Equal(4, drone.Slot1.TargetClass06);               // :204
        Assert.Equal((ushort)mirrorBase, drone.Slot0.Value08);    // :206
        Assert.Equal((ushort)mirrorBase, drone.Slot1.Value08);    // :206
    }

    private static DroneStrategy.StrategyUnit RequireOneUnit(SkyCaptainSystem sky)
    {
        var units = sky.StrategyUnits;
        Assert.NotEmpty(units);
        return units.First();
    }

    /// <summary>One (op, arg) pair through func_8005FFB8's own command application.</summary>
    private static void ApplySchedulerCommand(AttackSlot slot, SkyCaptainSystem sky, byte op, ushort arg)
    {
        var queue = new AttackCommandQueue();
        queue.Ops[0] = op;
        queue.Args[0] = (byte)arg;
        EnemyAttackScheduler.ApplyCommands(slot, queue, sky.AttackEnv.Table);
    }

    private static LevelScene LoadScene()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        return scene;
    }
}