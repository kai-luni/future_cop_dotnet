using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 216: the pad phase of message 6 reaches only the pads of the frame's culled active table
/// D_800A8F90. The solo frame rebuilds that table through gCullActiveEntitiesSolo (800271A4.c:178,
/// func_8004DF28) and then broadcasts message 6 over it (800271A4.c:180), so a pad the distance test
/// of 8004DF28.c:142 dropped keeps its <c>+0x0C</c> pairs queued instead of consuming them.
///
/// RED arm: walking every loaded pad again in <see cref="PurchasePadSystem.StepPadCommandSlots"/>
/// makes <see cref="ConftPadOutsideTheCulledRangeKeepsItsQueuedCommand"/> and
/// <see cref="ConftPadConsumesItsQueuedCommandOnlyOnAFrameThatKeepsItInTheCulledRange"/> fail: the
/// out-of-range pad opens on the frame that should not have delivered message 6 to it.
/// </summary>
public sealed class PadMessage6ActiveSetTests
{
    private const int Dt = RetailClock.TicksPerFrame;

    /// <summary>
    /// The pad phase itself, driven through the entry point the scene calls each frame
    /// (<see cref="PurchasePadSystem.TickTimers"/>, LevelScene's gUpdateMapZoneTriggers). The cull
    /// origin is placed on the pad and then exactly one unit beyond the range: the C keeps a node on
    /// <c>dist &lt; 0x38000</c>, so the second origin drops it (8004DF28.c:142).
    /// </summary>
    [ConftFact]
    public void ConftPadOutsideTheCulledRangeKeepsItsQueuedCommand()
    {
        byte[] mission = File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!);
        var world = new EntityWorld();
        var pads = PurchasePadSystem.LoadFromMission(mission, world: world)!;
        var pad = pads.FindPad(47)!;
        var entity = Assert.IsType<PurchasePad.AttachmentEntity>(pad.Attachment);
        Assert.False(pad.IsEnabled);

        // An op-56 cmd 0x7A of a script lands in the pad's +0x0C slots (8004DA84.c:57-63).
        pads.VmState.OnCommandByTag!(47, 0x7A, 1);
        Assert.Equal(1, pads.QueuedCommandCount(entity));

        // dist == 0x38000 is not < 0x38000: the cull drops the pad, so message 6 never reaches it.
        world.CullActive(unchecked(pad.WorldX + EntityWorld.ActiveRange), pad.WorldZ);
        Assert.DoesNotContain(entity, world.Active);
        pads.TickTimers(0);
        Assert.False(pad.IsEnabled, "a pad outside D_800A8F90 must not consume its slots");
        Assert.Equal(1, pads.QueuedCommandCount(entity));

        // One unit closer (dist == 0x37FFF) the same cull keeps the pad and the pair is applied.
        world.CullActive(unchecked(pad.WorldX + EntityWorld.ActiveRange - 1), pad.WorldZ);
        Assert.Contains(entity, world.Active);
        pads.TickTimers(0);
        Assert.True(pad.IsEnabled, "cmd 0x7A did not reach the pad inside D_800A8F90");
        Assert.Equal(0, pads.QueuedCommandCount(entity));
    }

    /// <summary>
    /// The same rule through a real scene frame: the frame's own cull (:178) decides whether the
    /// frame's message 6 (:180) consumes the queued pair. The walker stands on a pad of the far base
    /// first and on the owning pad afterwards; no input is held, so nothing triggers a purchase.
    /// </summary>
    [ConftFact]
    public void ConftPadConsumesItsQueuedCommandOnlyOnAFrameThatKeepsItInTheCulledRange()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        var pads = scene.PurchasePads!;
        var pad = pads.FindPad(47)!;
        var entity = Assert.IsType<PurchasePad.AttachmentEntity>(pad.Attachment);
        // Keep the one-shot Cfun T30 from queueing its own cmd 0x7A to pads 47 and 51 during these
        // frames, so the slot count below is the pair this test sent.
        pads.Timers[30].Count = 0;

        // Frame T: the walker stands 0x38000+ away, so the cull drops pad 47.
        var far = pads.FindPad(153)!;
        scene.AttachWalker(new MechBody { X = far.WorldX, Y = far.WorldY, Z = far.WorldZ, Form = 0 });
        pads.VmState.OnCommandByTag!(47, 0x7A, 1);
        Assert.Equal(1, pads.QueuedCommandCount(entity));
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);
        Assert.DoesNotContain(entity, scene.Entities!.Active);
        Assert.False(pad.IsEnabled, "message 6 (:180) must not reach a pad the cull dropped");
        Assert.Equal(1, pads.QueuedCommandCount(entity));

        // Frame T+1: the walker stands on the pad, the cull keeps it and message 6 applies the pair.
        scene.AttachWalker(new MechBody { X = pad.WorldX, Y = pad.WorldY, Z = pad.WorldZ, Form = 0 });
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);
        Assert.Contains(entity, scene.Entities!.Active);
        Assert.True(pad.IsEnabled, "cmd 0x7A did not reach the pad inside D_800A8F90");
        Assert.Equal(0, pads.QueuedCommandCount(entity));
    }

    /// <summary>
    /// Split-screen variant through <see cref="LevelScene.AdvanceSplitFrame"/>
    /// (<c>gRunSessionFrame.c:226-229</c>): <c>gCullActiveEntitiesSplit</c>
    /// (<c>func_8004E248</c>, <c>gCullActiveEntitiesSplit.c:80-142</c>) measures each entity
    /// against P1 (<c>D_8009FA58</c>) and, when <c>d &gt; 0x21FFF</c> (<c>:121-136</c>), uses P2
    /// (<c>D_8009FA5C</c>) when closer before <c>d &lt; 0x38000</c> (<c>:93, :140</c>) selects
    /// <c>D_800A8F90</c>. One split frame delivers message 6 to a pad in P2's range even when
    /// outside P1's range, while a pad in neither range keeps its queued command.
    ///
    /// RED arm: passing <c>second: null</c> in <c>LevelScene.CullActiveSplit</c> drops pad 47 from
    /// <c>D_800A8F90</c>, so pad 47 stays disabled with its queued command unconsumed.
    /// </summary>
    [ConftFact]
    public void ConftSplitFrameDeliversMessage6ToPadInSecondPlayerRangeAndSkipsPadInNeitherRange()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        var pads = scene.PurchasePads!;

        var p1Pad = pads.FindPad(153)!;
        var p2Pad = pads.FindPad(47)!;
        var farPad = pads.FindPad(53)!;
        var p1Entity = Assert.IsType<PurchasePad.AttachmentEntity>(p1Pad.Attachment);
        var p2Entity = Assert.IsType<PurchasePad.AttachmentEntity>(p2Pad.Attachment);
        var farEntity = Assert.IsType<PurchasePad.AttachmentEntity>(farPad.Attachment);

        // Keep Cfun T30 from queueing its own cmd 0x7A to pad 47 during this frame.
        pads.Timers[30].Count = 0;
        Assert.False(p2Pad.IsEnabled);
        Assert.False(farPad.IsEnabled);

        // P1 stands on pad 153; P2 stands on pad 47 (0x4CC70 > 0x38000 from P1); pad 53 is > 0xC0000
        // from both players.
        scene.AttachWalker(new MechBody { X = p1Pad.WorldX, Y = p1Pad.WorldY, Z = p1Pad.WorldZ, Form = 0 });
        scene.EnableSecondPlayer();
        var second = scene.SecondPlayer!;
        (second.X, second.Y, second.Z) = (p2Pad.WorldX, p2Pad.WorldY, p2Pad.WorldZ);

        pads.VmState.OnCommandByTag!(47, 0x7A, 1);
        pads.VmState.OnCommandByTag!(53, 0x7A, 1);
        Assert.Equal(1, pads.QueuedCommandCount(p2Entity));
        Assert.Equal(1, pads.QueuedCommandCount(farEntity));

        scene.AdvanceSplitFrame(Dt, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

        Assert.Contains(p1Entity, scene.Entities!.Active);
        Assert.Contains(p2Entity, scene.Entities.Active);
        Assert.True(p2Pad.IsEnabled, "cmd 0x7A did not reach pad 47 inside P2's D_800A8F90 range");
        Assert.Equal(0, pads.QueuedCommandCount(p2Entity));

        Assert.DoesNotContain(farEntity, scene.Entities.Active);
        Assert.False(farPad.IsEnabled, "message 6 (:228) must not reach a pad outside both players' ranges");
        Assert.Equal(1, pads.QueuedCommandCount(farEntity));
    }
}
