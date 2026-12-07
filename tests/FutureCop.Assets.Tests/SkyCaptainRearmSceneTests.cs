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
}
