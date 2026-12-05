using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 127: slot 2 of the default loadout (registry id 0x10, tACT 0x44 of PA/CONFT.MIS) must reach
/// its target through the production fire path. Retail aims a direct shot at the locked target's
/// +0x5C centre (gWeaponFireDispatch.c:141-151, :170-176) and the mover keeps pursuing that block
/// (func_80035B7C:470-513). The hit damages the target through message 11 with the projectile's
/// +0x1A word, def + 0x0C = 25 (gSpawnDirectShot.c:101, gApplyEntityBaseDamage.c:87-88); the
/// message-4 burst never runs because the dispatch passes the strength word a9 = 0
/// (gWeaponFireDispatch.c:230-232, gSpawnDirectShot.c:83, gHandleDirectShotProjectile.c:164), so the
/// zero word def + 0x0E is retail-faithful and the 0x4F spawn of def + 0x1B is an effect only.
/// </summary>
public sealed class RocketSlotHitTests
{
    /// <summary>Slot 1 (the second slot): the translated pad word of func_800576A8.</summary>
    private const uint FirePad = WeaponInput.SecondaryMask;

    [ConftTheory]
    [InlineData(0x03, false)]
    [InlineData(0x12, true)]
    public void LockedRocketHitReducesTurretHealth(int action, bool reserveHalf)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        Assert.Equal(0x10, weapons.Slots.SlotIds[1]);
        var (turret, _) = LockTurret(scene);
        short health = turret.Health;

        var shot = Fire(weapons, scene, reserveHalf);
        Assert.Equal(action, shot.Definition.Action);
        Assert.Equal(25, shot.Definition.ObjWord00);
        Assert.Equal(0, shot.Definition.DamageWord);
        // gWeaponFireDispatch.c:170-176: normalize(posB - posA) from the muzzle to the lock point.
        var lockPoint = scene.HudLockedTarget!.Value;
        var expected = new[] { lockPoint.X - shot.Muzzle.X, lockPoint.Y - shot.Muzzle.Y, lockPoint.Z - shot.Muzzle.Z };
        MechMath.Normalize(expected);
        Assert.Equal(expected, shot.Direction);
        var facing = new[] { 0, 0, 0x10000 };
        MechMath.Normalize(facing);
        Assert.NotEqual(facing, shot.Direction);
        // gSpawnDirectShot.c:108-109 passes the lock for every action but 1: unkE0 = 1.
        Assert.Equal(1, shot.PursuitState);

        Fly(scene, weapons, shot);

        Assert.Equal(health - 25, turret.Health);
        Assert.Empty(weapons.Shots);
    }

    [ConftTheory]
    [InlineData(0x03)]
    [InlineData(0x12)]
    public void PursuitTurnsShotOntoTargetMovedAfterLaunch(int action)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        var (turret, _) = LockTurret(scene);
        short health = turret.Health;
        Assert.True(health > 0);

        var shot = Fire(weapons, scene, action == 0x12);
        Assert.Equal(action, shot.Definition.Action);
        int[] launch = (int[])shot.Direction.Clone();
        // The lock's block moves 0x6000 sideways after the launch. The launch vector of
        // gWeaponFireDispatch.c:170-176 keeps pointing at the old centre and passes the turret
        // outside its pair reach; only the pursuit of func_80035B7C:470-513, which re-reads the
        // spawn target's +0x5C every tick, turns the shot onto the new centre.
        turret.X += 0x6000;
        // One substep per frame group: wait for the first tick after the move.
        for (int frame = 0; frame < 8 && shot.Travelled == 0; frame++) Frame(scene);
        Assert.True(shot.Travelled > 0);
        Assert.NotEqual(launch, shot.Direction);

        Fly(scene, weapons, shot);

        Assert.Equal(health - 25, turret.Health);
        Assert.Empty(weapons.Shots);
    }

    /// <summary>
    /// Spawns record 21 and puts the walker beside the facing axis, inside the 0x18000 lock box and
    /// the 0xF9EE cone (gCheckTargetRangeAndCone), so the turret of that record is the lock.
    /// </summary>
    private static (SpawnedCsacUnit Turret, CollisionCoord Gun) LockTurret(LevelScene scene)
    {
        var weapons = scene.Weapons!;
        Assert.Equal(0x10, weapons.Slots.SlotIds[1]);
        Assert.True(scene.CsacSpawner!.ApplyCommandById(21, CsacUnitSpawner.CommandQueueBurst, 1));
        Frame(scene);
        var turret = Assert.Single(scene.CsacSpawner.SpawnedUnits.Where(unit => unit.RecordId == 21));
        var gun = turret.PairCoord ?? throw new InvalidOperationException("the turret has no pair coordinate");
        var walker = scene.Walker!;
        // Beside the facing axis: the straight ray of the old port passes the gun 0x3000 to its
        // side, outside the pair reach of both radii; only the lock aim reaches it.
        (walker.X, walker.Y, walker.Z) = (gun.X - 0x3000, gun.Y, gun.Z - 0x10000);
        walker.Angle = 0;
        walker.AxisX = 0;
        walker.AxisZ = 0x10000;
        for (int i = 0; i < 3; i++) Frame(scene);
        Assert.Same(turret, weapons.LockedEntity!.Invoke());
        return (turret, gun);
    }

    [ConftTheory]
    [InlineData(0x03, false)]
    [InlineData(0x12, true)]
    public void FacingRocketHitReducesOutpostHealth(int action, bool reserveHalf)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        scene.EnableObjectives();
        var weapons = scene.Weapons!;
        var walker = scene.Walker!;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        // Ahead of the walker on the facing axis. The outpost keeps its record flag bit 0, which
        // gFindNearestOpposingEntity rejects (unk24 & 0x20005), so a neutral outpost is never
        // locked and the shot flies along the owner axis like the no-lock branch of :146-151.
        (walker.X, walker.Y, walker.Z) = (outpost.X, outpost.Y, outpost.Z - 0xC000);
        walker.Angle = 0;
        walker.AxisX = 0;
        walker.AxisZ = 0x10000;
        for (int i = 0; i < 3; i++) Frame(scene);
        Assert.Null(weapons.LockedEntity!.Invoke());
        short health = outpost.Health;
        Assert.True(health > 0);

        var shot = Fire(weapons, scene, reserveHalf);
        Assert.Equal(action, shot.Definition.Action);
        var facing = new[] { 0, 0, 0x10000 };
        MechMath.Normalize(facing);
        Assert.Equal(facing, shot.Direction);
        Assert.Equal(0, shot.PursuitState);

        Fly(scene, weapons, shot);

        // The outpost and its child part both take message 11 (the child forwards it to the parent,
        // 8002C584.c:86-87), as retail's pair loop offers the projectile to every overlapping pair.
        int lost = health - outpost.Health;
        Assert.True(lost >= 25 && lost % 25 == 0, $"outpost lost {lost} health");
        Assert.Empty(weapons.Shots);
    }

    private static Shot Fire(LevelWeapons weapons, LevelScene scene, bool reserveHalf)
    {
        if (reserveHalf) weapons.Slots.Reserve[1] = 7;
        scene.HeldPadWord = FirePad;
        Frame(scene);
        scene.HeldPadWord = 0;
        return Assert.Single(weapons.Shots);
    }

    private static void Fly(LevelScene scene, LevelWeapons weapons, Shot shot)
    {
        // One substep per frame: a zero-substep frame holds the shots (AdvanceSoloFrame).
        for (int frame = 0; frame < 80 && weapons.Shots.Contains(shot); frame++)
            Frame(scene);
    }

    private static void Frame(LevelScene level) =>
        level.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
}
