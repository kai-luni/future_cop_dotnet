using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public class ArmyPlayerClassTests
{
    [ConftFact]
    public void ConftTurretsAcquireThePlayerWhoseRecordMatchesTheirSearchClass()
    {
        AssertAcquiresPlayer(turretId: 26, expectedClass: 2, expectedPlayerId: 16,
            offsetX: 28000, offsetY: 3000, offsetZ: 19000);
        AssertAcquiresPlayer(turretId: 21, expectedClass: 1, expectedPlayerId: 12,
            offsetX: 15000, offsetY: 2500, offsetZ: 5000);
    }

    private static void AssertAcquiresPlayer(int turretId, byte expectedClass, int expectedPlayerId,
        int offsetX, int offsetY, int offsetZ)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        Assert.Equal(12, scene.Actor.Id);

        // The scene's solo setup also creates a class-2 Sky Captain. Keep it out of this search.
        scene.SkyCaptain!.Drone!.Body.FA = 5;

        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(turretId, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks);
        var unit = Assert.Single(spawner.SpawnedUnits.Where(unit => unit.RecordId == turretId));
        var turret = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        Assert.Equal(3, turret.Slot.Mode07);
        Assert.Equal(4, turret.Slot.TargetClass06);
        Assert.Equal(expectedClass, turret.Slot.Value08);
        Assert.Null(turret.Target);

        // Put both players in front of the turret, with the wrong-class player slightly closer.
        var pose = turret.TurretPose;
        var first = scene.Walker!;
        first.X = pose.Tx + offsetX + (expectedPlayerId == 12 ? 1000 : 0);
        first.Y = pose.Ty + offsetY;
        first.Z = pose.Tz + offsetZ;
        var second = new MechBody
        {
            X = pose.Tx + offsetX + (expectedPlayerId == 16 ? 1000 : 0),
            Y = first.Y,
            Z = first.Z,
        };
        scene.AttachSecondPlayer(second, 16);
        scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks);

        Assert.Equal(expectedPlayerId, turret.TargetId);
        Assert.Equal(expectedPlayerId, turret.Target!.Id);
        Assert.Equal(expectedClass, turret.Slot.Target18!.Team14);

        // With the class filter replaced by a type-1 (player) filter, the same search would pick
        // the other player. Neither terrain nor range could have caused the class-based result.
        var candidates = scene.ArmyAttackWorld!.Entities.ToArray();
        var owner = Assert.Single(candidates.Where(candidate => candidate.Mode16 == 8));
        AttackSlot slot = turret.Slot;
        var nearestPlayer = EnemyAttackScheduler.FindTargetEntity(owner, candidates,
            filterType: 1, filterValue: 1, slot.Mode07, slot.Range0A << 4, slot.HalfAngle0C,
            (slot.Flags >> 6) & 1, () => 0);
        Assert.Equal(expectedPlayerId == 12 ? 16 : 12, nearestPlayer!.Id);
    }
}
