using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class TurretDamageTests
{
    /// <summary>Slot 1 of the CONFT loadout (translated pad word of func_800576A8).</summary>
    private const uint FirePad = 0x00400000;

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

        // The base's hit volume is the coordinate the live type-11 base entity (CsacLinkedBaseEntity,
        // gInitObjectFromDef.c:280-301) builds from this pose and model. Stand the walker behind that
        // volume's centre on the firing axis so the trigger frame sees the projectile outside the
        // volume and the flight of the following frames carries it onto the centre. The trigger frame
        // runs no locomotion substeps, so the aim survives it; the projectile then flies normally.
        var baseCoord = CollisionCoord.FromModel(linked.BasePose.Tx, linked.BasePose.Ty, linked.BasePose.Tz,
            linked.BaseModel, basis: linked.BasePose.W);
        var (muzzleOffset, step) = SlotOneFrame();
        var walker = scene.Walker!;
        // One frame of the scaled pair (def + 0x12 = 27, << 1 for the alternate word: 72 position
        // units per tick, 360 per frame, gScaleDefinitionSubrecordFields.c:33-36) is far inside the
        // base volume's 5296-unit radius, so the walker stands 0x8000 behind the centre: the trigger
        // frame sees the projectile outside the volume and the flight of the following frames carries
        // it onto the centre.
        (walker.X, walker.Y, walker.Z) = (baseCoord.X - muzzleOffset.X, baseCoord.Y - muzzleOffset.Y,
            baseCoord.Z - muzzleOffset.Z - 0x8000 - step);
        walker.Angle = 0;
        scene.HeldPadWord = FirePad;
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

    /// <summary>
    /// The slot-1 shot frame: where the arm muzzle sits relative to the walker origin, and how far the
    /// mover carries the projectile on its first stepping frame. Both are read from a throwaway scene
    /// that fires the same slot from the same idle pose, so the placement above follows from the shot
    /// the production path spawns rather than from measured coordinates.
    /// </summary>
    private static ((int X, int Y, int Z) Offset, int Step) SlotOneFrame()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var walker = scene.Walker!;
        int originX = walker.X, originY = walker.Y, originZ = walker.Z;
        scene.HeldPadWord = FirePad;
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 0, 0, AnalogPad.Digital);
        scene.HeldPadWord = 0;
        var shot = Assert.Single(scene.Weapons!.Shots);
        var muzzle = shot.Muzzle;
        for (int frame = 0; frame < 40 && shot.Travelled == 0; frame++)
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        Assert.True(shot.Travelled > 0, "the slot-1 projectile never took its first step");
        return ((muzzle.X - originX, muzzle.Y - originY, muzzle.Z - originZ), shot.Travelled);
    }
}
