using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class TurretDamageTests
{
    [ConftFact]
    public void PlayerProjectileHittingStandingTurretBaseDamagesTheTurret()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(21, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

        var turret = Assert.Single(spawner.SpawnedUnits.Where(unit => unit.RecordId == 21));
        Assert.Equal(8, turret.DispatchType);
        var linked = Assert.IsType<LinkedTurretPlacement>(turret.LinkedTurret);
        short health = turret.Health;
        Assert.True(health > 0);

        // Align the first slot-1 muzzle with the base, below the gun. Skip locomotion
        // only on the trigger frame to preserve that aim; the projectile flies normally.
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (turret.X + 0x6C0, linked.BasePose.Ty - 0x11D0, turret.Z - 0x4C00);
        walker.Angle = 0;
        scene.HeldPadWord = 0x00400000;
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 0, 0, AnalogPad.Digital);
        scene.HeldPadWord = 0;
        var shot = Assert.Single(scene.Weapons!.Shots);
        short damage = unchecked((short)shot.Definition.ObjWord00);
        Assert.True(damage > 0);

        for (int frame = 0; frame < 40 && scene.Weapons.Shots.Count > 0; frame++)
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

        Assert.Equal(health - damage, turret.Health);
        Assert.Empty(scene.Weapons.Shots);
    }
}
