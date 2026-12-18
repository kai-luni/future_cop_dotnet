using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 61 regression: a linked type-8 turret publishes its live matrix row 2
/// (<c>TurretPose.W[6..8]</c> = obj +0x44..+0x4C, the words +0x18/+0x1C/+0x20 of the obj +0x2C
/// matrix; the forward vector gUpdatePropTick.c:289-291 caches at obj +0x78 and
/// gFireEntityWeapon.c:303 dots against the aim vector in the angle gate) into its attack actor
/// block as Facing/Heading, not the fixed spawn direction (0x10000, 0). The test spawns the shipped
/// CONFT type-8 record 18 through the real CsacUnitSpawner scene path, puts the player walker on a
/// bearing opposite +X, steps the attack scheduler through message 6 and asserts the recorded
/// direct shot is aimed along the turret pose; then it moves the walker to +Z so the turret really
/// turns and asserts the next shot follows the turned pose. With the facing published as DirX/DirZ
/// again, the slot flags 0x4246 angle gate rejects every one of these shots (dot &lt;= -0xEC83 or
/// in the middle band) and the test fails at the shot assertion.
/// </summary>
public class TurretFacingTests
{
    [ConftFact]
    public void ConftType8Turret_FireDecisionFollowsLiveTurretPoseInsteadOfSpawnDirection()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(18, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks); // drain: the burst spawns the turret
        var unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 18));
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);

        // The shipped record 18 authors heading 0xC00: matrix row 2 is (-0x10000, 0, 0), so the
        // turret pose points along -X while the spawn direction stays DirX/DirZ = (0x10000, 0).
        Assert.Equal(0xC00, linked.Heading);
        Assert.Equal(-0x10000, linked.TurretPose.W[6]);
        Assert.Equal(0, linked.TurretPose.W[7]);
        Assert.Equal(0, linked.TurretPose.W[8]);
        Assert.Equal(0x10000, unit.DirX);
        Assert.Equal(0, unit.DirZ);
        // The obj +0xA0 slot carries the shipped descriptor: key 3 (type 2 direct bolt) and flags
        // 0x4246, so the fire angle gate is active (8005F6E8.c:302-320) - a shot needs
        // dot(facing, aim) > 0xEC82 with flags & 0x800 clear.
        Assert.Equal(3, linked.Slot.Definition!.Key);
        Assert.Equal(2, linked.Slot.Definition.Type);
        Assert.Equal(0x4246, linked.Slot.Flags);
        Assert.Equal(4, linked.Slot.TargetClass06);
        Assert.Equal(1, linked.Slot.Value08);

        var walker = scene.Walker!;
        DirectSpawnArgs? first = null, second = null;
        int firstRow2X = 0, firstRow2Z = 0, secondRow2X = 0, secondRow2Z = 0;
        int shotsSeen = 0;
        for (int tick = 1; tick <= 400 && second is null; tick++)
        {
            // Phase 1: the class-1 candidate (player walker) straight along -X from the turret,
            // inside the 6144<<4 acquisition range. Phase 2 moves it to +Z, so the turret must turn
            // its pose (steering speed 11, dt 8 -> 88 per tick) before the gate lets a shot through.
            bool phase2 = first is not null;
            walker.X = phase2 ? unit.X : unit.X - 0x8000;
            walker.Y = unit.Y + 0x800;
            walker.Z = phase2 ? unit.Z + 0x8000 : unit.Z;
            scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks); // message 6 -> StepArmyAttack

            int turretShots = scene.ArmyShots.Count(s => ReferenceEquals(s.Slot, linked.Slot));
            if (turretShots > shotsSeen)
            {
                shotsSeen = turretShots;
                DirectSpawnArgs shot = scene.ArmyShots.Last(s => ReferenceEquals(s.Slot, linked.Slot));
                if (first is null)
                {
                    first = shot;
                    firstRow2X = linked.TurretPose.W[6];
                    firstRow2Z = linked.TurretPose.W[8];
                }
                else
                {
                    second = shot;
                    secondRow2X = linked.TurretPose.W[6];
                    secondRow2Z = linked.TurretPose.W[8];
                }
            }
        }

        // The scheduler acquired the walker through func_8004E80C (asm 0x80060208/14).
        Assert.Equal(scene.Actor.Id, linked.Target?.Id);

        // Phase 1: the turret fired at the walker on the -X bearing, aimed along its pose.
        Assert.NotNull(first);
        DirectSpawnArgs shot1 = first!;
        Assert.Equal(2, shot1.ShotType);              // key 3 definition, type 2 (8005F6E8.c:396-417)
        Assert.Equal(18, shot1.ShooterRecordId);      // the actor block's +0x14 = the record id
        Assert.True(shot1.AimX < 0, $"phase 1 aim should point along -X, got ({shot1.AimX}, {shot1.AimY}, {shot1.AimZ})");
        // The angle gate passed with the live pose row 2 as the published facing ...
        int gate1 = MechMath.Dot(firstRow2X, 0, firstRow2Z, shot1.AimX, shot1.AimY, shot1.AimZ);
        Assert.True(gate1 > 0xEC82, $"dot(pose row 2, aim) = {gate1:#x} must pass the 0x4246 gate");
        // ... while the fixed spawn direction would have been rejected (the red proof: with
        // Facing published as DirX/DirZ = +X no shot can exist for this aim).
        int spawnDirGate1 = MechMath.Dot(unit.DirX, 0, unit.DirZ, shot1.AimX, shot1.AimY, shot1.AimZ);
        Assert.True(spawnDirGate1 <= 0xEC82,
            $"dot(spawn dir, aim) = {spawnDirGate1:#x} must fail the gate, else the test proves nothing");

        // Phase 2: the walker moved to +Z, the turret turned its pose there and the next shot
        // follows the turned pose, not the spawn direction and not the phase-1 pose.
        Assert.NotNull(second);
        DirectSpawnArgs shot2 = second!;
        Assert.True(shot2.AimZ > 0, $"phase 2 aim should point along +Z, got ({shot2.AimX}, {shot2.AimY}, {shot2.AimZ})");
        Assert.True(secondRow2Z > 0, $"the turret pose should have turned to +Z, row 2 = ({secondRow2X}, {secondRow2Z})");
        Assert.NotEqual((firstRow2X, firstRow2Z), (secondRow2X, secondRow2Z));
        int gate2 = MechMath.Dot(secondRow2X, 0, secondRow2Z, shot2.AimX, shot2.AimY, shot2.AimZ);
        Assert.True(gate2 > 0xEC82, $"dot(turned pose row 2, aim) = {gate2:#x} must pass the 0x4246 gate");
        int spawnDirGate2 = MechMath.Dot(unit.DirX, 0, unit.DirZ, shot2.AimX, shot2.AimY, shot2.AimZ);
        Assert.True(spawnDirGate2 <= 0xEC82,
            $"dot(spawn dir, aim) = {spawnDirGate2:#x} must fail the gate, else the test proves nothing");
    }

    /// <summary>
    /// The pose Y component is published as the facing: with the class-1 candidate high above the
    /// turret (planar 0x2000, height 0x4000, still along the authored -X heading), the linked prop
    /// pitches ~63 degrees up, so the live pose row 2 gets a large <c>W[7]</c> and the shot's aim
    /// carries a matching Y. The 0x4246 angle gate (8005F6E8.c:302-320) dots the actor's
    /// FacingX/Y/Z - published from <c>TurretPose.W[6..8]</c> by SyncAttackOwner
    /// (CsacUnitSpawner.cs:446-452) - against that aim, and only the full 3D dot passes. Forcing
    /// FacingY to 0 drops the dot below 0xEC82, the gate rejects every shot and this test fails at
    /// the shot assertion.
    /// </summary>
    [ConftFact]
    public void ConftType8Turret_PitchAimPublishesPoseYComponentAsFacingY()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(18, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks); // drain: the burst spawns the turret
        var unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 18));
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        Assert.Equal(0x4246, linked.Slot.Flags); // the fire angle gate is active

        var walker = scene.Walker!;
        DirectSpawnArgs? shot = null;
        int[] gatePose = Array.Empty<int>();
        int shotsSeen = 0;
        for (int tick = 1; tick <= 400 && shot is null; tick++)
        {
            // The candidate straight up-range: planar 0x2000 along -X, height 0x4000, inside the
            // 6144<<4 acquisition range. The turret must pitch up to aim at it.
            walker.X = unit.X - 0x2000;
            walker.Y = unit.Y + 0x4000;
            walker.Z = unit.Z;
            // Gate-time pose: StepRetailMover runs StepArmyAttack (whose SyncAttackOwner publishes
            // the facing) before linked.Tick steers, so the angle gate sees the pose as of the
            // frame start, not the post-tick pose.
            int[] poseBeforeFrame = linked.TurretPose.W.ToArray();
            scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks); // message 6 -> StepArmyAttack

            int turretShots = scene.ArmyShots.Count(s => ReferenceEquals(s.Slot, linked.Slot));
            if (turretShots > shotsSeen)
            {
                shotsSeen = turretShots;
                shot = scene.ArmyShots.Last(s => ReferenceEquals(s.Slot, linked.Slot));
                gatePose = poseBeforeFrame;
            }
        }

        // The turret really pitched: the gate-time pose row 2 has a non-zero Y component ...
        Assert.NotNull(shot);
        Assert.NotEqual(0, gatePose[7]);
        // ... and the recorded shot is aimed with it, upwards at the walker.
        Assert.True(shot!.AimY > 0, $"aim should point up at the walker, got ({shot.AimX}, {shot.AimY}, {shot.AimZ})");
        // The 0x4246 gate passed with the full 3D pose row as the published facing ...
        int gate3D = MechMath.Dot(gatePose[6], gatePose[7], gatePose[8], shot.AimX, shot.AimY, shot.AimZ);
        Assert.True(gate3D > 0xEC82, $"dot(pose row 2, aim) = {gate3D:#x} must pass the 0x4246 gate");
        // ... and only because of the Y component: with FacingY forced to 0 the same gate rejects
        // this shot, so a shot existing at all pins FacingY = TurretPose.W[7].
        int gateNoY = MechMath.Dot(gatePose[6], 0, gatePose[8], shot.AimX, shot.AimY, shot.AimZ);
        Assert.True(gateNoY <= 0xEC82,
            $"dot(pose row 2 without Y, aim) = {gateNoY:#x} must fail the gate, else the Y pin proves nothing");
    }
}
