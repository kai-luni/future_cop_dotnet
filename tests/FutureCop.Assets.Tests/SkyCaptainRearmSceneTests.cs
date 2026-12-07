using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 160: the Sky Captain's re-arm after the corpse countdown (gHandleStrategicDroneMessage.c:148-161
/// -> gRearmDroneWander, gRearmDroneWander.c:128-161) through the production scene path. Besides the
/// body words, retail parks the attack target (func_80033608(self, 0), :139), clears the AI mode
/// (:142) and refreshes the strategic position +0xDC for mode 0 (func_800330E8, :143); the scene
/// re-arm used to skip both calls and keep the pre-death attack state.
/// </summary>
public sealed class SkyCaptainRearmSceneTests
{
    [ConftFact]
    public void CountdownRearm_ParksAttackTarget_AndRefreshesStrategicPosition()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        var captain = Assert.IsType<SkyCaptainTarget>(sky.Target);
        byte mirrorBase = (byte)sky.Record!.U8(0x54);

        // Pre-death state: an engaged attack target whose live slot modes the scheduler moved
        // (8005FFB8.c:80-87, opcode 0x1F), a non-zero AI mode and a stale strategic position.
        var world = new SkyCaptainSystem.TickWorld(sky, drone, _ => 0);
        world.SetDroneAttackTarget(sky.StrategySelf, sky.StrategyUnits.First());
        ushort moved = mirrorBase == 0x2A ? (ushort)0x2B : (ushort)0x2A;
        foreach (var slot in new[] { drone.BodySlot, drone.Slot0, drone.Slot1 })
        {
            var queue = new AttackCommandQueue();
            queue.Ops[0] = 0x1F;
            queue.Args[0] = (byte)moved;
            EnemyAttackScheduler.ApplyCommands(slot, queue, sky.AttackEnv.Table);
        }
        Assert.Equal(1, drone.BodySlot.TargetClass06);
        drone.Ai.Mode = 2;
        drone.Body.DC[0] = 0x123456; drone.Body.DC[1] = -0x1234; drone.Body.DC[2] = 0x654321;

        // Dead body at the end of its countdown; the frame's message 4 re-arms it (800357C0.c:148-161).
        drone.Body.FA = 5;
        drone.Body.F100 = 1;
        captain.Health = -1;
        int calls = sky.AttackTargetCalls;
        sky.Advance(4, _ => 0x100000);

        Assert.Equal(captain.MaxHealth, captain.Health);              // :128 re-armed
        Assert.Equal(drone.Ai.InitialFA, drone.Body.FA);               // :156 ai+0x1D
        Assert.Equal(9, sky.SessionE0);                                // :157-160

        // :139 func_80033608(self, 0): one null call parks body slot and both mirrors at mode 4.
        Assert.Equal(calls + 1, sky.AttackTargetCalls);
        Assert.Equal(4, drone.BodySlot.TargetClass06);
        Assert.Equal(4, drone.Slot0.TargetClass06);
        Assert.Equal(4, drone.Slot1.TargetClass06);
        Assert.Equal((ushort)mirrorBase, drone.BodySlot.Value08);

        // :142-143: mode 0, then +0xDC = midpoint of ai+0x0C and ai+0x00 (800330E8.c:65-83).
        Assert.Equal(0, drone.Ai.Mode);
        var expected = DroneStrategicPosition.Update(0,
            new DronePosition(sky.PosA[0], sky.PosA[1], sky.PosA[2]),
            new DronePosition(drone.Ai.Pos[0], drone.Ai.Pos[1], drone.Ai.Pos[2]),
            new DronePosition(0, 0, 0), 9).Position;
        Assert.Equal(new[] { expected.X, expected.Y, expected.Z }, drone.Body.DC);
    }

    /// <summary>
    /// Todo 160 through the production chain, no state set by hand: a lethal message 14 through the
    /// scene's base handler, the death tumble and ground impact of gHandleTumblingFlyer
    /// (80032F3C.c:61-101), the +0x100 corpse countdown that the frame's message 4 runs
    /// (800357C0.c:148-161), then gRearmDroneWander. The re-armed drone stands at home
    /// (gRearmDroneWander.c: +0x50 = +0xD0), has its attack target parked (:139) and mode 0 with a fresh
    /// +0xDC (:142-143), and the following frames fly it away from home again.
    /// </summary>
    [ConftFact]
    public void LethalHit_RetailCountdown_RearmsAtHome_AndTheDroneFliesAgain()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        var captain = Assert.IsType<SkyCaptainTarget>(sky.Target);
        var body = drone.Body;
        void Frame() => scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, default);

        // Within 0x4000 of its node gResetDroneApproach (8003526C.c:121-127) restores +0x1C, so a kill
        // only sticks out on the patrol (see UnitHitAndDeathAnimationTests).
        for (int i = 0; i < 240 && Octagonal(body.Pos, drone.Ai.Pos) <= 0x4000; i++) Frame();
        Assert.True(Octagonal(body.Pos, drone.Ai.Pos) > 0x4000, "the drone never left its node radius");

        captain.HandleMessage(14, scene.Entities!, new DirectHit(0, (short)(captain.Health + 1), 0, null));
        Assert.True(captain.Health < 0);

        int frames = 0;
        while (frames < 600 && body.FA != 5) { Frame(); frames++; }
        Assert.Equal(5, body.FA);
        int countdown = (short)body.F100;
        Assert.True(countdown > 0, $"corpse timer {countdown}");
        int calls = sky.AttackTargetCalls;

        int dead = 0;
        while (dead < 2000 && body.FA == 5) { Frame(); dead++; }
        Assert.NotEqual(5, body.FA);
        // One frame delta of ticks per message 4 until the s16 timer is no longer positive.
        Assert.Equal((countdown + RetailClock.TicksPerFrame - 1) / RetailClock.TicksPerFrame, dead);

        Assert.Equal(captain.MaxHealth, captain.Health);                              // :128
        Assert.Equal(drone.Ai.InitialFA, body.FA);                                    // :156
        Assert.Equal(9, sky.SessionE0);                                               // :157-160
        Assert.Equal((body.D0X, body.D4Y, body.D8Z), (body.Pos[0], body.Pos[1], body.Pos[2]));
        Assert.True(sky.AttackTargetCalls > calls, "the re-arm did not park the attack target");   // :139
        Assert.Equal(4, drone.BodySlot.TargetClass06);
        Assert.Equal(0, drone.Ai.Mode);                                               // :142
        var expected = DroneStrategicPosition.Update(0,
            new DronePosition(sky.PosA[0], sky.PosA[1], sky.PosA[2]),
            new DronePosition(drone.Ai.Pos[0], drone.Ai.Pos[1], drone.Ai.Pos[2]),
            new DronePosition(0, 0, 0), 9).Position;
        Assert.Equal(new[] { expected.X, expected.Y, expected.Z }, body.DC);          // :143

        var home = (body.Pos[0], body.Pos[1], body.Pos[2]);
        int flown = -1;
        for (int i = 0; i < 600 && flown < 0; i++)
        {
            Frame();
            if ((body.Pos[0], body.Pos[1], body.Pos[2]) != home) flown = i;
        }
        Assert.True(flown >= 0, "the re-armed drone never left home");
        Assert.NotEqual(5, body.FA);
        Assert.True(captain.Health > 0);
    }

    /// <summary>800620D8.c:45-58 octagonal planar distance: |dx| + |dz| - min/2.</summary>
    private static int Octagonal(int[] a, int[] b)
    {
        int dx = Math.Abs(a[0] - b[0]);
        int dz = Math.Abs(a[2] - b[2]);
        return dx + dz - Math.Min(dx, dz) / 2;
    }
}
