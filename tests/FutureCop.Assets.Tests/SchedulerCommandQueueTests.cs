using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 77 regressions for the scheduler step's own +0xC pass
/// (<c>gStepAttackScheduler.c:162-167</c> -&gt; <c>func_8005FFB8</c> <c>gApplyAttackCommands.c:61-108</c>)
/// reading the same host <see cref="EntityCommandQueue"/> that <see cref="PurchasePadSystem.SendEntityCommand"/>
/// fills and <c>gDispatchModelVariantCommands</c> (<c>gUpdatePropTick.c:170</c>) leaves foreign
/// opcodes in. Driven through <see cref="LevelScene.AdvanceSoloFrame"/> on shipped CW/M4A1.MIS
/// and CW/M3B.MIS data.
/// </summary>
public class SchedulerCommandQueueTests
{
    private const string M3B = "CW/M3B.MIS";
    private const string M4A1 = "CW/M4A1.MIS";

    private static void StepSoloFrame(LevelScene scene, uint padFlags = 0) =>
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 0, padFlags, AnalogPad.Digital);

    /// <summary>
    /// Shipped CW/M4A1.MIS script 0x21a (zone 409 -> tag 421: op 0x1E, arg 1) and script 0x577
    /// (Csac 399 retire -> group 32: op 0x2D, arg 0 then op 0x1E, arg 0).
    /// Before zone 409 fires, Cact type-6 record 421 carries authored slot flag 0x100 (key 12,
    /// type 13), so gStepAttackScheduler returns early (:172-174) with timeline frozen and no
    /// target/sound. Entering zone 409 delivers (0x1E, 1); on the next AdvanceSoloFrame,
    /// DispatchModelVariantCommands (:170) leaves 0x1E intact and func_8005FFB8 (:172 ->
    /// 8005FFB8.c:92-94, 107) clears bit 0x100 and compacts the queue, allowing prop 421 to
    /// advance its timeline, acquire the player walker and fire (ArmySounds). Retiring Csac 399
    /// runs script 0x577, queuing (0x2D, 0) and (0x1E, 0); the next frame consumes both in order
    /// (PropFlags |= 4, Slot.Flags |= 0x100), freezing both steering and weapon firing on 421 and
    /// setting 0x100 on group-32 peer 396.
    /// </summary>
    [MissionFact(M4A1)]
    public void ShippedM4A1_Scripts0x21aAnd0x577_ClearAndSetAttackDisableBitAndFiringThroughAdvanceSoloFrame()
    {
        string mission = RetailMissions.Find(M4A1)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableFiring();

        var loaded = scene.Entities!.Units.OfType<CactLinkedPropEntity>().ToList();
        var prop421 = loaded.Single(e => e.RecordId == 421);
        var prop396 = loaded.Single(e => e.RecordId == 396);
        Assert.Equal(0x100, prop421.Placement.Slot.Flags);
        Assert.Equal(12, prop421.Placement.Slot.Definition!.Key);
        Assert.Equal(0x100, prop396.Placement.Slot.Flags);

        var pads = scene.PurchasePads!;
        var zone409 = pads.ActiveMapZones.Single(z => z.RecordId == 409);
        // Place the walker inside zone 409 and within prop 421's range (12288 << 4).
        var walker = new MechBody { X = zone409.WorldX, Y = zone409.WorldY, Z = zone409.WorldZ, Form = 0 };
        scene.AttachWalker(walker);

        ushort initialAcc421 = prop421.Placement.Slot.FrameAcc24;
        ushort initialAcc396 = prop396.Placement.Slot.FrameAcc24;
        int soundsBefore421 = scene.ArmySounds.Count(s => s.X == prop421.X && s.Z == prop421.Z);
        Assert.Equal(0, soundsBefore421);

        // Frame 1: BroadcastMessage6 runs before RunMapZoneTriggers, so prop 421 still carries
        // 0x100 during message 6 (no timeline progress, no acquisition) and then zone 409's 0x21a
        // queues (421, 0x1E, 1).
        StepSoloFrame(scene);
        Assert.Equal(initialAcc421, prop421.Placement.Slot.FrameAcc24);
        Assert.Null(prop421.Placement.Slot.Target18);
        Assert.Equal(1, pads.QueuedCommandCount(prop421));
        Assert.Equal(((byte)0x1E, (byte)1), pads.CommandQueueOf(prop421)[0]);
        Assert.Equal(0x100, prop421.Placement.Slot.Flags & 0x100);

        // Subsequent frames: func_8005FFB8 consumes (0x1E, 1) and clears flag 0x100, so prop 421
        // advances its timeline, acquires the player walker and emits its key-12 (type 13) fire sound.
        StepSoloFrame(scene);
        Assert.Equal(0, pads.QueuedCommandCount(prop421));
        Assert.Equal(0, prop421.Placement.Slot.Flags & 0x100);
        Assert.NotEqual(initialAcc421, prop421.Placement.Slot.FrameAcc24);

        for (int i = 0; i < 10 && prop421.Placement.Slot.Target18 is null; i++)
        {
            (walker.X, walker.Y, walker.Z) = (zone409.WorldX, zone409.WorldY, zone409.WorldZ);
            StepSoloFrame(scene);
        }
        Assert.NotNull(prop421.Placement.Slot.Target18);
        Assert.Equal(scene.Actor.Id, prop421.Placement.Slot.Target18Value);
        int soundsEnabled421 = scene.ArmySounds.Count(s => s.X == prop421.X && s.Z == prop421.Z);
        Assert.True(soundsEnabled421 > 0, "prop 421 did not fire after script 0x21a cleared flag 0x100");

        // Group-32 peer 396 never received (0x1E, 1), so its 0x100 disable gate held throughout.
        Assert.Equal(0x100, prop396.Placement.Slot.Flags & 0x100);
        Assert.Equal(initialAcc396, prop396.Placement.Slot.FrameAcc24);
        Assert.Null(prop396.Placement.Slot.Target18);

        // Retiring Csac 399 executes shipped script 0x577: SendByGroup(32, 0x2D, 0) +
        // SendByGroup(32, 0x1E, 0). Next frame consumes both in order and halts 421's firing.
        var unit399 = Assert.Single(scene.CsacSpawner!.SpawnedUnits, u => u.RecordId == 399);
        LiveEntity.Retire(unit399, scene.Entities!);
        Assert.Equal(2, pads.QueuedCommandCount(prop421));
        Assert.Equal(((byte)0x2D, (byte)0), pads.CommandQueueOf(prop421)[0]);
        Assert.Equal(((byte)0x1E, (byte)0), pads.CommandQueueOf(prop421)[1]);

        StepSoloFrame(scene);
        Assert.Equal(0, pads.QueuedCommandCount(prop421));
        Assert.Equal(0, pads.QueuedCommandCount(prop396));
        Assert.Equal(5, prop421.Placement.PropFlags);
        Assert.Equal(0x100, prop421.Placement.Slot.Flags & 0x100);
        Assert.Equal(0x100, prop396.Placement.Slot.Flags & 0x100);

        ushort disabledAcc421 = prop421.Placement.Slot.FrameAcc24;
        int soundsAfterDisable = scene.ArmySounds.Count(s => s.X == prop421.X && s.Z == prop421.Z);
        for (int i = 0; i < 10; i++)
        {
            (walker.X, walker.Y, walker.Z) = (zone409.WorldX, zone409.WorldY, zone409.WorldZ);
            StepSoloFrame(scene);
        }
        Assert.Equal(disabledAcc421, prop421.Placement.Slot.FrameAcc24);
        Assert.Equal(soundsAfterDisable, scene.ArmySounds.Count(s => s.X == prop421.X && s.Z == prop421.Z));
    }

    /// <summary>
    /// Shipped CW/M3B.MIS script 0x1f3 (zone 172 -> tag 55: (0x2D, 1) and (0x3E, 0)):
    /// 0x3E is an arm of gDispatchQueuedEntityCommands (8004CECC.c:111-113), so the entry pass of
    /// :179 consumes that pair on the next frame - it stores the argument at obj+0x23 and compacts the
    /// slot - and the prop tick of :180 (gDispatchModelVariantCommands, gUpdatePropTick.c:170) consumes
    /// the (0x2D, 1) behind it without touching Slot state. Before todo 229 the port left the pair in
    /// EntityCommandQueue, which is what the test name records.
    /// A kind neither the entry pass nor func_8005FFB8 knows (<c>0x51</c>) then plays the foreign-slot
    /// role the pair used to play: (0x51, 1) stays intact at slot 0 without touching Slot state and
    /// does not block trailing 0x1E..0x23 / 0x26 opcodes queued behind it - func_8005FFB8
    /// (8005FFB8.c:102-105) skips index 0, consumes and compacts slots 1..3 (switching definition to
    /// key 2, writing TargetClass06/Value08, clearing 0x100), and when armed with key 1 / class 1 fires
    /// a direct shot while (0x51, 1) remains at slot 0.
    /// </summary>
    [MissionFact(M3B)]
    public void ShippedM3B_Script0x1f3_LeavesForeign0x51InSharedQueueAndConsumesTrailingAttackOpcodes()
    {
        string mission = RetailMissions.Find(M3B)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();

        var entity = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == 55);
        var pads = scene.PurchasePads!;
        var walker = scene.Walker!;
        Assert.Equal(0x100, entity.Placement.Slot.Flags);
        Assert.Equal(1, entity.Placement.Slot.Definition!.Key);
        Assert.Equal((byte)1, entity.Placement.Slot.TargetClass06);
        Assert.Equal((ushort)1, entity.Placement.Slot.Value08);

        // Step inside zone 172 with L1 pressed so shipped script 0x1f3 delivers (55, 0x2D, 1)
        // and (55, 0x3E, 0).
        var zone172 = pads.ActiveMapZones.Single(z => z.RecordId == 172);
        (walker.X, walker.Y, walker.Z) = (zone172.WorldX, zone172.WorldY, zone172.WorldZ);
        uint l1Word = MechInput.TranslatePadButtons(
            MechInput.MapPadButtons((ushort)PadButtons.L1, PadMapping.Default), 1, 0);
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, l1Word, AnalogPad.Digital);
        StepSoloFrame(scene);
        Assert.Equal(2, pads.QueuedCommandCount(entity));
        Assert.Equal(((byte)0x2D, (byte)1), pads.CommandQueueOf(entity)[0]);
        Assert.Equal(((byte)0x3E, (byte)0), pads.CommandQueueOf(entity)[1]);

        // Next frame: the entry pass of :179 applies (0x3E, 0) - the arm stores the argument at
        // obj+0x23 and compacts the pair (8004CECC.c:111-113) - and the prop tick of :180 consumes
        // the 0x2D, without changing any attack slot field.
        StepSoloFrame(scene);
        Assert.Equal(0, pads.QueuedCommandCount(entity));
        Assert.Equal(0, entity.Word23);
        Assert.Equal(0x100, entity.Placement.Slot.Flags);
        Assert.Equal(1, entity.Placement.Slot.Definition!.Key);
        Assert.Equal((byte)1, entity.Placement.Slot.TargetClass06);
        Assert.Equal((ushort)1, entity.Placement.Slot.Value08);

        // Queue a kind that neither the entry pass nor the prop consumer handles (0x51), then
        // 0x26 (definition key 2), 0x22 (class 4, value 7) and 0x1E (clear 0x100) behind it.
        // func_8005FFB8 advances past slot 0 and consumes all three compacted slots in one frame,
        // leaving only (0x51, 1) at slot 0.
        Assert.True(pads.SendEntityCommand(entity, 0x51, 1));
        Assert.True(pads.SendEntityCommand(entity, 0x26, 2));
        Assert.True(pads.SendEntityCommand(entity, 0x22, 7));
        Assert.True(pads.SendEntityCommand(entity, 0x1E, 1));
        Assert.Equal(4, pads.QueuedCommandCount(entity));

        StepSoloFrame(scene);
        Assert.Equal(1, pads.QueuedCommandCount(entity));
        Assert.Equal(((byte)0x51, (byte)1), pads.CommandQueueOf(entity)[0]);
        Assert.Equal(2, entity.Placement.Slot.Definition!.Key);
        Assert.Equal((short)-1, entity.Placement.Slot.AmmoGate20);
        Assert.Equal((byte)4, entity.Placement.Slot.TargetClass06);
        Assert.Equal((ushort)7, entity.Placement.Slot.Value08);
        Assert.Equal(0, entity.Placement.Slot.Flags & 0x100);

        // Restore key 1 / class 1 behind (0x51, 1) with the walker beside record 55: the slot
        // acquires the walker and fires a direct shot while (0x51, 1) remains queued at slot 0.
        Assert.True(pads.SendEntityCommand(entity, 0x26, 1));
        Assert.True(pads.SendEntityCommand(entity, 0x1F, 1));
        int shotsBefore = scene.ArmyShots.Count(s => ReferenceEquals(s.Slot, entity.Placement.Slot));
        for (int i = 0; i < 220; i++)
        {
            (walker.X, walker.Y, walker.Z) = (entity.X + 4000, entity.Y + 500, entity.Z + 2000);
            StepSoloFrame(scene);
            if (scene.ArmyShots.Count(s => ReferenceEquals(s.Slot, entity.Placement.Slot)) > shotsBefore)
                break;
        }
        Assert.Equal(1, pads.QueuedCommandCount(entity));
        Assert.Equal(((byte)0x51, (byte)1), pads.CommandQueueOf(entity)[0]);
        Assert.Equal(scene.Actor.Id, entity.Placement.Slot.Target18Value);
        Assert.True(scene.ArmyShots.Count(s => ReferenceEquals(s.Slot, entity.Placement.Slot)) > shotsBefore,
            "record 55 did not fire after 0x1E/0x26/0x1F were applied behind (0x51, 1)");
    }

    /// <summary>
    /// Ordering, model-guard and unknown-opcode parity through LevelScene.AdvanceSoloFrame on CONFT:
    /// 1) A linked prop with Model == null consumes 0x29..0x2D at gUpdatePropTick.c:170 and returns
    ///    at :171 before gStepAttackScheduler (:172), leaving 0x1E..0x26 queued.
    /// 2) With a valid model, gApplyAttackCommands (8005FFB8.c:79-107) leaves 0x24 and 0x25 queued
    ///    (asm main.s:93352-93367 skips 0x24/0x25 to default) while consuming an unknown-key 0x26
    ///    without changing Slot.Definition or Slot.AmmoGate20 (:96-101, 107).
    /// </summary>
    [ConftFact]
    public void LinkedProp_VariantDispatchPrecedesModelGuard_SchedulerBehindGuard_And24_25StayQueued()
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        var shipped = MissionEntities.Parse(File.ReadAllBytes(mission)).Single(r => r.Id == 18 && r.Type == 8);

        byte[] srcWithModel = (byte[])shipped.Source.Clone();
        srcWithModel[0x04] = 6;
        srcWithModel[0x40] = 0x04;
        var withModelRec = shipped with
        {
            Id = 0x1F30,
            Type = 6,
            Source = srcWithModel,
            Resources = new[] { new ResourceReference("Cobj", 20) },
        };

        byte[] srcWithoutModel = (byte[])shipped.Source.Clone();
        srcWithoutModel[0x04] = 6;
        srcWithoutModel[0x40] = 0x04;
        var withoutModelRec = shipped with
        {
            Id = 0x1F31,
            Type = 6,
            Source = srcWithoutModel,
            Resources = new[] { new ResourceReference("Cobj", 0) },
        };

        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var spawner = scene.CsacSpawner!;
        var pads = scene.PurchasePads!;

        var unitWith = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(
            spawner.Register(withModelRec with { Container = EntityContainer.Csac })!, 1));
        var unitWithout = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(
            spawner.Register(withoutModelRec with { Container = EntityContainer.Csac })!, 1));
        var propWith = Assert.IsType<LinkedPropPlacement>(unitWith.LinkedProp);
        var propWithout = Assert.IsType<LinkedPropPlacement>(unitWithout.LinkedProp);
        Assert.NotNull(propWith.Model);
        Assert.Null(propWithout.Model);
        Assert.Equal(3, propWith.Slot.Definition!.Key);
        ushort initialFlagsWithout = propWithout.Slot.Flags;

        // Place walker close to both units so CullActiveSolo admits them.
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (unitWith.X, unitWith.Y, unitWith.Z);

        // Model == null: 0x2D is consumed at :170, while 0x1E stays queued because :171 returns
        // before :172.
        Assert.True(pads.SendEntityCommand(unitWithout, 0x2D, 0));
        Assert.True(pads.SendEntityCommand(unitWithout, 0x1E, 0));

        // Model != null: 0x2D runs first (:170), then func_8005FFB8 (:172) leaves 0x24 and 0x25
        // queued and consumes unknown-key (0x26, 0x7E) without altering Definition or AmmoGate20.
        Assert.True(pads.SendEntityCommand(unitWith, 0x24, 0xAA));
        Assert.True(pads.SendEntityCommand(unitWith, 0x2D, 0));
        Assert.True(pads.SendEntityCommand(unitWith, 0x25, 0xBB));
        Assert.True(pads.SendEntityCommand(unitWith, 0x26, 0x7E));

        var initialDef = propWith.Slot.Definition;
        short initialAmmo = propWith.Slot.AmmoGate20;
        StepSoloFrame(scene);

        Assert.Equal(5, propWithout.PropFlags);
        Assert.Equal(initialFlagsWithout, propWithout.Slot.Flags);
        Assert.Equal(1, pads.QueuedCommandCount(unitWithout));
        Assert.Equal(((byte)0x1E, (byte)0), pads.CommandQueueOf(unitWithout)[0]);

        Assert.Equal(5, propWith.PropFlags);
        Assert.Same(initialDef, propWith.Slot.Definition);
        Assert.Equal(initialAmmo, propWith.Slot.AmmoGate20);
        Assert.Equal(2, pads.QueuedCommandCount(unitWith));
        Assert.Equal(((byte)0x24, (byte)0xAA), pads.CommandQueueOf(unitWith)[0]);
        Assert.Equal(((byte)0x25, (byte)0xBB), pads.CommandQueueOf(unitWith)[1]);
    }
}
