using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class Type26StateCommandTests
{
    // leaf_entity_r8_harness.c:277-302: 5A/unknown/5B/5A, using the live sender and actor tick.
    [RetailFact]
    public void CactMixedCommandsAreConsumedBeforeStateSevenStopsMovement()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M2C.MIS")!);
        scene.EnableObjectives();
        var actor = scene.Entities!.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == 80);
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        Assert.Equal(26, actor.DispatchType);
        Assert.True(actor.RailMover!.IsInitialized);
        Assert.Equal(39, actor.StateWord158); // shipped M2C record 80, before setup's quarter-speed clamp
        Assert.Equal(9, actor.RailMover.BaseSpeed);
        Assert.True(pads.SendEntityCommand(actor, 0x5A, 3));
        Assert.True(pads.SendEntityCommand(actor, 0x11, 9));
        Assert.True(pads.SendEntityCommand(actor, 0x5B, 0));
        Assert.True(pads.SendEntityCommand(actor, 0x5A, 7));
        short expectedSpeed = actor.StateWord158;
        byte expectedFlags = (byte)(actor.StateByte160 | 0xFE);
        int x = actor.X, z = actor.Z;
        actor.HandleMessage(6, scene.Entities, 1);
        Assert.Equal(7, actor.StateByte15F);
        Assert.Equal(expectedFlags, actor.StateByte160);
        Assert.Equal(expectedSpeed, actor.RailMover.BaseSpeed);
        Assert.Equal(expectedSpeed, actor.RailMover.TargetSpeed);
        Assert.Equal((x, z), (actor.X, actor.Z));
        var queue = pads.CommandQueueOf(actor);
        Assert.Equal(((byte)0x11, (byte)9), queue[0]);
        Assert.Equal(0, queue[1].Kind);
        Assert.Equal(((byte)0, (byte)7), queue[3]); // gRemoveEntityCommand clears only the trailing opcode.
    }

    // leaf_entity_r8_harness.c:304-315: nonzero 5B clears only bit zero, no countdown reload.
    [RetailFact]
    public void Nonzero5BClearsOnlyBitZeroAndKeepsCountdown()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M2C.MIS")!);
        scene.EnableObjectives();
        var actor = Assert.Single(scene.Entities!.Units.OfType<CactClassFiveEntity>().Where(e => e.DispatchType == 26 && (e.StateByte160 & 1) != 0).Take(1));
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        // Two retail commands establish flags 0xFF and stop motion before the measured tick.
        Assert.True(pads.SendEntityCommand(actor, 0x5B, 0));
        Assert.True(pads.SendEntityCommand(actor, 0x5A, 7));
        actor.HandleMessage(6, scene.Entities, 1);
        Assert.Equal(0xFF, actor.StateByte160);
        var beforeBase = actor.RailMover!.BaseSpeed;
        var beforeTarget = actor.RailMover.TargetSpeed;
        Assert.True(pads.SendEntityCommand(actor, 0x5B, 2));
        actor.HandleMessage(6, scene.Entities, 1);
        Assert.Equal(0xFE, actor.StateByte160);
        Assert.Equal(beforeBase, actor.RailMover.BaseSpeed);
        Assert.Equal(beforeTarget, actor.RailMover.TargetSpeed);
        Assert.Equal(0, pads.CommandQueueOf(actor)[0].Kind);
    }

    // gDispatchType26Command.c:173-175 and :111-113: state is written before dispatch;
    // command 5 zeroes +10E even when immediately followed by a state-7 command.
    [RetailFact]
    public void ConsecutiveStateCommandsDispatchInOrder()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M2C.MIS")!);
        scene.EnableObjectives();
        var actor = scene.Entities!.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == 80);
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        Assert.NotEqual(0, actor.RailMover!.TargetSpeed);
        Assert.True(pads.SendEntityCommand(actor, 0x5A, 5));
        Assert.True(pads.SendEntityCommand(actor, 0x5A, 7));
        actor.HandleMessage(6, scene.Entities, 1);
        Assert.Equal(7, actor.StateByte15F);
        Assert.Equal(0, actor.RailMover.TargetSpeed);
        Assert.Equal(0, pads.CommandQueueOf(actor)[0].Kind);
    }

    // Two 5B commands address the same slot after compaction: the second clears bit 0.
    [RetailFact]
    public void ConsecutiveFlagsCommandsReprocessTheCompactedSlot()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M2C.MIS")!);
        scene.EnableObjectives();
        var actor = Assert.Single(scene.Entities!.Units.OfType<CactClassFiveEntity>().Where(e => e.DispatchType == 26 && (e.StateByte160 & 1) != 0).Take(1));
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        Assert.True(pads.SendEntityCommand(actor, 0x5B, 0));
        Assert.True(pads.SendEntityCommand(actor, 0x5B, 2));
        Assert.True(pads.SendEntityCommand(actor, 0x5A, 7));
        actor.HandleMessage(6, scene.Entities, 1);
        Assert.Equal(0xFE, actor.StateByte160);
        Assert.Equal(7, actor.StateByte15F);
        Assert.Equal(0, pads.CommandQueueOf(actor)[0].Kind);
    }

    // gProcessType26StateCommands.c:53-54 and gRemoveEntityCommand.c:52-58:
    // removing the only handled command creates opcode zero at the same index.
    [RetailFact]
    public void LastHandledSlotStopsWhenCompactionExposesTerminator()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M2C.MIS")!);
        scene.EnableObjectives();
        var actor = scene.Entities!.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == 80);
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        Assert.True(pads.SendEntityCommand(actor, 0x5A, 7));
        actor.HandleMessage(6, scene.Entities, 1);
        Assert.True(pads.SendEntityCommand(actor, 0x5B, 0));
        actor.HandleMessage(6, scene.Entities, 1);
        Assert.Equal(7, actor.StateByte15F);
        Assert.Equal(0xFE, actor.StateByte160);
        Assert.Equal(0, pads.CommandQueueOf(actor)[0].Kind);
    }

    // leaf_entity_r8_harness.c:327-336: four unrelated pairs remain, and the walk ends.
    [RetailFact]
    public void FourUnknownCommandsStayQueued()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M2C.MIS")!);
        scene.EnableObjectives();
        var actor = scene.Entities!.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == 80);
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        // State 7 stops the later path-mover consumer so this isolates the first queue pass.
        Assert.True(pads.SendEntityCommand(actor, 0x5A, 7));
        actor.HandleMessage(6, scene.Entities, 1);
        for (int i = 1; i <= 4; i++) Assert.True(pads.SendEntityCommand(actor, i, i));
        actor.HandleMessage(6, scene.Entities, 1);
        var queue = pads.CommandQueueOf(actor);
        for (int i = 0; i < 4; i++) Assert.Equal(((byte)(i + 1), (byte)(i + 1)), queue[i]);
    }

    // gDispatchType26Command.c:124-133: a zero 5A argument restores the quarter speed,
    // clamps the target halfword, and clears the path-mode nibble.
    [RetailFact]
    public void StateZeroDispatchRestoresQuarterSpeedAndClearsPathMode()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M2C.MIS")!);
        scene.EnableObjectives();
        var actor = scene.Entities!.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == 80);
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        Assert.True(pads.SendEntityCommand(actor, 0x5B, 0));
        Assert.True(pads.SendEntityCommand(actor, 0x5A, 7));
        actor.HandleMessage(6, scene.Entities, 1);
        Assert.Equal(actor.StateWord158, actor.RailMover!.BaseSpeed);
        Assert.True(pads.SendEntityCommand(actor, 0x5A, 0));
        Assert.True(pads.SendEntityCommand(actor, 0x5A, 7));
        actor.HandleMessage(6, scene.Entities, 1);
        Assert.Equal(actor.StateWord158 >> 2, actor.RailMover.BaseSpeed);
        Assert.Equal(actor.StateWord158 >> 2, actor.RailMover.TargetSpeed);
        Assert.Equal(0u, actor.RailMover.Flags & 0x0F000000u);
    }

    // gDispatchType26Command.c:177-214 scans descending, with strict less-than tie handling.
    [RetailFact]
    public void StateSixDispatchSelectsEligibleNearestPathNode()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M2C.MIS")!);
        scene.EnableObjectives();
        var actor = scene.Entities!.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == 80);
        var rail = actor.RailMover!;
        Assert.True(rail.IsInitialized);
        var nodes = rail.Network!.Nodes;
        var current = nodes[rail.CurIndex];
        int best = 0x7FFF0000, chosen = -1;
        for (int i = nodes.Length - 1; i >= 0; i--)
        {
            if ((nodes[i].NodeFlags & 3) != 1) continue;
            int distance = Math.Abs((int)nodes[i].X - current.X) + Math.Abs((int)nodes[i].Z - current.Z);
            if (distance < best) { best = distance; chosen = i; }
        }
        Assert.True(chosen >= 0, "retail fixture must contain an eligible node");
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        Assert.True(pads.SendEntityCommand(actor, 0x5A, 6));
        Assert.True(pads.SendEntityCommand(actor, 0x5A, 7));
        actor.HandleMessage(6, scene.Entities, 1);
        Assert.Equal(chosen, rail.TargetArg);
        Assert.Equal(0x06000000u, rail.Flags & 0x0F000000u);
        Assert.Equal(actor.StateWord158, rail.BaseSpeed);
        Assert.Equal(actor.StateWord158, rail.TargetSpeed);
    }

    // gProcessType26StateCommands.c:70-74 -> gUpdateType26Actor.c:165 ->
    // gUpdatePathMoverMotion.c:53: unknown-to-26 command 19 reaches the mover.
    [RetailFact]
    public void UnknownStateCommandReachesTheLaterPathMoverConsumer()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M2C.MIS")!);
        scene.EnableObjectives();
        var actor = scene.Entities!.Units.OfType<CactClassFiveEntity>().Single(e => e.RecordId == 80);
        var rail = actor.RailMover!;
        Assert.True(rail.IsInitialized);
        Assert.Equal(0u, rail.Flags & 0x40u);
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        Assert.True(pads.SendEntityCommand(actor, 19, 0));
        actor.HandleMessage(6, scene.Entities, 1);
        Assert.NotEqual(0u, rail.Flags & 0x40u);
        Assert.Equal(0, pads.CommandQueueOf(actor)[0].Kind);
    }

    [RetailFact]
    public void CsacType26ProcessesCommandsBeforeItsMover()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M2C.MIS")!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(483, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        var actor = Assert.Single(spawner.SpawnedUnits, u => u.RecordId == 483);
        Assert.Equal(26, actor.DispatchType);
        Assert.True(actor.RailMover!.IsInitialized);
        Assert.Equal(9, actor.RailMover.BaseSpeed);
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        Assert.True(pads.SendEntityCommand(actor, 19, 0));
        actor.OnMessage(6, 1, 0);
        Assert.NotEqual(0u, actor.RailMover.Flags & 0x40u);
        Assert.Equal(0, pads.CommandQueueOf(actor)[0].Kind);
        Assert.True(pads.SendEntityCommand(actor, 0x5B, 0));
        Assert.True(pads.SendEntityCommand(actor, 0x5A, 7));
        int x = actor.X, z = actor.Z;
        actor.OnMessage(6, 1, 0);
        Assert.Equal(39, actor.RailMover.BaseSpeed);
        Assert.Equal(39, actor.RailMover.TargetSpeed);
        Assert.Equal((x, z), (actor.X, actor.Z));
        Assert.Equal(0, pads.CommandQueueOf(actor)[0].Kind);
        // A subsequent tick uses the retained state, not the spawn descriptor.
        actor.OnMessage(6, 1, 0);
        Assert.Equal((x, z), (actor.X, actor.Z));
    }
}
