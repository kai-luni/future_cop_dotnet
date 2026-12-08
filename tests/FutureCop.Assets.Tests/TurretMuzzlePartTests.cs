using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 82 red/green: the muzzle of a fired linked turret is the gTransformPartVertex
/// (func_80017668, 8005F6E8.c:191) transform of the gun model's slot+0x23 part vertex under the
/// turret pose - the barrel end - not the actor position (the old LevelSceneArmy binding) plus a
/// flat offset (the old headless LevelEnemyFire binding). The expected value is computed in the
/// test with the port's own func_80017668 port, <see cref="PlayerAssembly.Point"/>, over the live
/// <see cref="LinkedTurretPlacement"/> of the fired unit.
/// </summary>
public class TurretMuzzlePartTests
{
    private static void AdvanceOneSoloFrame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

    [ConftFact]
    public void ConftTurret26ShotLeavesFromThePartVertexMuzzle_NotTheActorPosition()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        // Only the turret under test spawns (todo 183): an ambient turret's shot must not be the
        // one read back as Shots[0].
        var spawner = scene.CsacSpawner!;
        spawner.GatePredicate = (slot, _) => slot.Record.Id == 26;
        Assert.True(spawner.ApplyCommandById(26, CsacUnitSpawner.CommandQueueBurst, 1));
        AdvanceOneSoloFrame(scene); // drain: the burst spawns the unit
        var unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 26));
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        var drone = scene.SkyCaptain!.Drone!;
        var fire = scene.EnemyFire!;

        (int MuzzleX, int MuzzleY, int MuzzleZ, int DirX, int DirY, int DirZ) shot = default;
        int[] poseAtFire = Array.Empty<int>();
        int shotFrame = -1;
        for (int tick = 0; tick < 600 && shotFrame < 0; tick++)
        {
            // Same pin as TurretFireDeliveryTests: the class-2 candidate inside acquisition range.
            drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = unit.X + 28000;
            drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = unit.Y + 3000;
            drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = unit.Z + 19000;
            // The turret keeps turning while the angle gate is already open (todo 183): the
            // muzzle the fire tick used is the pose entering that frame, not the later one.
            poseAtFire = linked.TurretPose.W.ToArray();
            AdvanceOneSoloFrame(scene);
            Assert.Empty(scene.ArmyAttackWorld!.DirectShots);
            if (fire.ShotCount > 0)
            {
                shotFrame = tick;
                shot = fire.Shots[0];
            }
        }

        Assert.True(shotFrame >= 0, "the linked turret never delivered a shot through AdvanceSoloFrame");
        var gun = Assert.IsType<FutureCop.Assets.Model>(linked.GunModel);
        // func_80017668 over the gun model instance (obj +0x28) at the slot's +0x23 part index.
        var expected = PlayerAssembly.Point(gun, 0, linked.Slot.Part23, linked.TurretPose with { W = poseAtFire });
        Assert.Equal(expected, (shot.MuzzleX, shot.MuzzleY, shot.MuzzleZ));
        // The barrel end is off the hull pivot: the old actor-position muzzle must not come back.
        Assert.NotEqual((unit.X, unit.Y, unit.Z), (shot.MuzzleX, shot.MuzzleY, shot.MuzzleZ));
    }
}
