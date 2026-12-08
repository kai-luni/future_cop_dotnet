using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 67 regression: a linked type-8 gun turret of the shipped CONFT data whose obj +0xA0 slot
/// acquired a target fires through the production tick, and the func_8005E47C request
/// (8005F6E8.c:414, fire argument 0x8002CC7C-80 of the linked-prop tick 0x8002CC84-94) becomes a
/// real shot in the scene's projectile list. The delivery is the drain in
/// <see cref="LevelEnemyFire.Tick"/>: the turret's own message 6 steps its slot into the army
/// world's <see cref="EnemyWorld.DirectShots"/> (the scene's OnSpawnDirectShot stub keeps the
/// requests observable, LevelSceneArmy.cs), and the same frame's entity world tick spills that
/// queue into <see cref="LevelEnemyFire"/>'s shot list exactly like the enemy-fire path. The
/// fired direction follows the turret's live pose row (obj +0x44..+0x4C = TurretPose.W[6..8],
/// published as the attack actor's facing by SyncAttackOwner, todo 61), not the authored spawn
/// direction: the 8005F6E8.c:302-320 angle gate only lets the shot through when the pose dots the
/// aim above 0xEC82. Every frame runs through <see cref="LevelScene.AdvanceSoloFrame"/> with the
/// normal locomotion delta (gFrameDelta = 8 ticks, one substep); the test never calls the fire or
/// shot path directly.
/// </summary>
public class TurretFireDeliveryTests
{
    /// <summary>One frame of the running game: message 6 (the turret's scheduler step), then the
    /// entity world tick that drains the army world's shot requests into the scene's shot list.</summary>
    private static void AdvanceOneSoloFrame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

    /// <summary>
    /// The shipped CONFT type-8 turret record 26 (class filter value 2: the Sky Captain drone)
    /// acquires its target through the scheduler and spawns a shot in the scene's shot list after
    /// a production frame; the shot leaves from the entity origin (the port's muzzle) and its
    /// direction follows the turret's live pose, which turned away from the authored spawn
    /// heading to pass the angle gate.
    /// </summary>
    [ConftFact]
    public void ConftType8Turret26_FireRequestBecomesSceneShot_DirectionFollowsTurretPose()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        // Only the turret under test spawns: with the drone's pair centre as the aim point
        // (todo 183), an ambient turret that acquires the drone first would own Shots[0].
        var spawner = scene.CsacSpawner!;
        spawner.GatePredicate = (slot, _) => slot.Record.Id == 26;
        Assert.True(spawner.ApplyCommandById(26, CsacUnitSpawner.CommandQueueBurst, 1));
        AdvanceOneSoloFrame(scene); // drain: the burst spawns the unit
        var unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 26));
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        Assert.NotNull(linked.Slot.Definition);
        // The obj +0xA0 slot of record 26: key 3, flags 0x4246, class-4 search with value 2, range 6144.
        Assert.Equal(3, linked.Slot.Definition!.Key);
        Assert.Equal(0x4246, linked.Slot.Flags);
        Assert.Equal(4, linked.Slot.TargetClass06);
        Assert.Equal(2, linked.Slot.Value08);
        int[] spawnBasis = linked.TurretPose.W.ToArray();
        var drone = scene.SkyCaptain!.Drone!;
        Assert.True(scene.SkyCaptain.Visible);
        var fire = scene.EnemyFire!;

        (int MuzzleX, int MuzzleY, int MuzzleZ, int DirX, int DirY, int DirZ) shot = default;
        int[] poseAtFire = Array.Empty<int>();
        int shotFrame = -1;
        for (int tick = 0; tick < 600 && shotFrame < 0; tick++)
        {
            // Pin the class-2 candidate off the authored-heading axis, inside the 6144<<4
            // acquisition range, like a flying drone passing the turret.
            drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = unit.X + 28000;
            drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = unit.Y + 3000;
            drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = unit.Z + 19000;

            // Gate-time pose: message 6 runs StepArmyAttack (whose SyncAttackOwner publishes the
            // facing the 8005F6E8.c:302-320 angle gate dots against) before the linked prop steers
            // the pose in the same tick, so the pose entering the frame is the one the gate used.
            int[] poseAtFrameStart = linked.TurretPose.W.ToArray();

            AdvanceOneSoloFrame(scene);

            // The production tick drained the army world's request queue (the delivery under test).
            Assert.Empty(scene.ArmyAttackWorld!.DirectShots);
            if (fire.ShotCount > 0)
            {
                shotFrame = tick;
                shot = fire.Shots[0];
                poseAtFire = poseAtFrameStart;
            }
        }

        // Acceptance 1: the acquired turret spawned a shot through the production tick, and the
        // scheduler really fired (the fire tail's positional sound, 8005F6E8.c:452).
        Assert.True(shotFrame >= 0, "the linked turret never delivered a shot through AdvanceSoloFrame");
        Assert.True(scene.ArmySounds.Count > 0, "the scheduler never fired func_8005F6E8");
        Assert.NotNull(linked.Target);
        Assert.Equal(scene.SkyCaptain!.Record!.Id, linked.TargetId);

        // The shot sits in the scene's shot list, spawned at the func_80017668 part-vertex muzzle:
        // the gun model's slot+0x23 part vertex under the TurretPose the fire tick used (the
        // barrel end), not the entity origin (LevelSceneArmy.cs TransformPartVertex, todo 82). The
        // turret is still turning towards the off-axis pair centre when the angle gate first
        // passes, so the muzzle is compared with the pose at that tick, not the later pose.
        var muzzle = PlayerAssembly.Point(linked.GunModel!, 0, linked.Slot.Part23,
            linked.TurretPose with { W = poseAtFire });
        Assert.Equal(muzzle, (shot.MuzzleX, shot.MuzzleY, shot.MuzzleZ));
        Assert.NotEqual((unit.X, unit.Y, unit.Z), (shot.MuzzleX, shot.MuzzleY, shot.MuzzleZ));

        // Acceptance 2: the direction follows the turret's live pose row (TurretPose.W[6..8],
        // the actor's facing since todo 61), so it passed the 8005F6E8.c:309-315 gate band
        // (dot > 0xEC82 for flags 0x4246)...
        int dotPose = MechMath.Dot(poseAtFire[6], poseAtFire[7], poseAtFire[8],
            shot.DirX, shot.DirY, shot.DirZ);
        Assert.True(dotPose > 0xEC82, $"dot(pose, shot dir) = {dotPose}, expected > 0xEC82");
        // ...while the authored spawn direction would have failed the same gate: the shot does
        // not fly along the spawn basis.
        int dotSpawn = MechMath.Dot(spawnBasis[6], spawnBasis[7], spawnBasis[8],
            shot.DirX, shot.DirY, shot.DirZ);
        Assert.True(dotSpawn <= 0xEC82, $"dot(spawn, shot dir) = {dotSpawn}, expected <= 0xEC82");
        Assert.NotEqual(spawnBasis, poseAtFire); // the turret turned towards the target
    }
}
