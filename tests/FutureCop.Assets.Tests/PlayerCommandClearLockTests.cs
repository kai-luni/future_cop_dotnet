using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The queued player command 0x5F of gDispatchQueuedPlayerCommands (func_800585B8,
/// gDispatchQueuedPlayerCommands.c:76-106): the pass runs inside the player entity tick
/// (gUpdatePlayerEntity.c:213), clears only the control block's current target pointer
/// (+0x6C) and dequeues the handled slot, while foreign ops stay queued.
/// </summary>
public sealed class PlayerCommandClearLockTests
{
    private static MenuFlow StartMission()
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        string disc = Path.GetDirectoryName(Path.GetDirectoryName(mission))!;
        var flow = new MenuFlow(Path.Combine(disc, "CW", "FE.MIS"), SceneKind.Level,
            TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        foreach (uint key in new uint[] { 116, 116, 36, 36, 36, 36, 36 })
            flow.HandleKey(key);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        var walker = flow.Level!.Walker!;
        walker.Angle = 0;
        walker.AxisX = 0;
        walker.AxisZ = 0x10000;
        return flow;
    }

    private static void Frame(LevelScene level, uint pad = 0) =>
        level.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, pad, AnalogPad.Digital);

    [ConftFact]
    public void QueuedCommand5FClearsTheLiveLockAndConsumesOnlyHandledEntries()
    {
        var flow = StartMission();
        var scene = flow.Level!;
        var walker = scene.Walker!;
        var player = Assert.IsType<PlayerUnit>(scene.PlayerUnit);
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);

        // Acquire normally: an opposing objective inside the acquisition cone
        // (gAcquirePlayerLockOnTarget.c:51-68 through the scene's candidate walk).
        var target = new CaptureObjective(0x7000, walker.X + 13000, walker.Y + 80000,
            walker.Z + 64000, 1, 2, 0, 0, 0, 0, 0, team: 0x7F, flags: 0, health: 500);
        scene.Entities!.Spawn(target);
        Frame(scene);
        Assert.Equal((target.X, target.Y, target.Z), scene.HudLockedTarget);

        // Keep the locked entity out of the next acquisition search without invalidating the
        // lock itself: obj+0x24 bit 0x4 is the collision-grid skip bit (80062C3C.c/80062874.c)
        // that gFindNearestOpposingEntity rejects (gFindNearestOpposingEntity.c:79, mask
        // 0x20005) while gUpdatePlayerTargetLock keeps the lock (gUpdatePlayerTargetLock.c:74,
        // mask 0x20001).
        target.Flags |= 4;

        // Fill the player's four obj+0x0C slots through gSendEntityCommand
        // (8004DA84.c:21-69; the type-1 player stores every kind): the reset, a handled label
        // command and an op retail also leaves queued. 0x10 is outside 0x5F..0x62 - 0x60 would
        // be handled by retail (gDispatchQueuedPlayerCommands.c:86-88).
        Assert.True(pads.SendEntityCommand(player, 0x5F, 0));
        Assert.True(pads.SendEntityCommand(player, 0x61, 3));
        Assert.True(pads.SendEntityCommand(player, 0x10, 0x2A));
        Assert.Equal(3, pads.QueuedCommandCount(player));

        Frame(scene);

        // 0x5F cleared the current target pointer (gDispatchQueuedPlayerCommands.c:83-85) and
        // the flagged entity cannot be reacquired (gFindNearestOpposingEntity.c:79).
        Assert.Null(scene.HudLockedTarget);
        // The handled entry behind it still ran in the same pass: 0x61 armed the label
        // (gDispatchQueuedPlayerCommands.c:89-95, unkA4 = arg, unkAE = 900).
        Assert.Equal(3, flow.BuildHud().Player.ValueA4);
        // Only the handled entries were dequeued; the foreign op retail also leaves queued.
        Assert.Equal(1, pads.QueuedCommandCount(player));
        Assert.Equal(((byte)0x10, (byte)0x2A), pads.CommandQueueOf(player)[0]);
    }
}