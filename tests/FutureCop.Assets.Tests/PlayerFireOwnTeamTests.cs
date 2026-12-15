using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 267, the own-fire question, pinned on the producing path. Retail has no rule that keeps the
/// player's fire off the player's own units: the pair sweep hands message 11 to both sides
/// unconditionally once the part test reports a hit (gTestEntityPairCollision.c:91-100), the object
/// gate only asks the two objects' message 10 when their flag word carries 0x800000
/// (gProcessCellCollisionPairs.c:49-55), that message is an identity answer rather than a team test
/// (gHandleLinkedPropEntity.c:141-149 for the type-8 unit, gHandleType11EntityMessages.c:70-78 for its
/// type-11 base), and the damage itself tests only flag 0x80 (gApplyEntityBaseDamage.c:86-103) - it
/// never reads the victim's team byte +0x18 against the shooter's. The team byte is compared only by
/// the AI target searches (gConsiderType26Target.c:79, gFindNearestOpposingEntity.c:67), the capture
/// guard (gTryCaptureObjective.c:138), and the three area passes already ported with an own-team skip
/// (gStepProjectileMotion.c:170-182, gUpdateDomeFieldEffect.c:308, gTraceWeaponSphereRays.c:101-104).
/// <para>
/// So this test drives the real frame fire path of <c>PA/CONFT.MIS</c> against the two shipped Csac
/// type-8 records of the same map and pins that the own unit takes exactly the damage the enemy unit
/// takes: if a team filter is ever added to the shot path, this test says so and names the C it
/// contradicts instead of silently changing enemy parity.
/// </para>
/// </summary>
public class PlayerFireOwnTeamTests
{
    private const uint FirePad = 0x00400000;

    /// <summary>CONFT Csac record of the player's side (type 8, team 1) and of the enemy's (team 2).</summary>
    private const int OwnRecordId = 26;
    private const int EnemyRecordId = 18;

    [RetailFact]
    public void OwnAndEnemyCsacUnitsTakeTheSameDamageFromThePlayersPrimarySlot()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var spawner = scene.CsacSpawner!;
        // Record 0x1A of the Csac section: a type-8 linked prop whose type-11 base (the turret) is
        // spawned at obj +0x104 (gInitObjectFromDef.c:280-301), i.e. the unit the report names.
        var own = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Slots.Single(s => s.Record.Id == OwnRecordId), 1));
        var enemy = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Slots.Single(s => s.Record.Id == EnemyRecordId), 1));
        Assert.Equal(8, own.EntityType);
        Assert.Equal(8, enemy.EntityType);
        Assert.Equal(scene.Weapons!.OwnerTeam, own.Team);               // obj+0x18, the player's side
        Assert.NotEqual(own.Team, enemy.Team);
        Assert.Equal((short)500, own.Health);
        Assert.Equal((short)500, enemy.Health);
        // gInitObjectFromDef.c:301: with a base spawned the parent carries 0x800000, so the pair loop
        // does ask its message 10 - and gets "not my child" back, i.e. approval.
        Assert.NotEqual(0u, own.Flags & LiveEntity.PairGateFlag);
        Assert.NotNull(own.LinkedBase);
        Assert.NotNull(enemy.LinkedBase);
        // Weapon slot 0 of the P1 loadout (0x00 = the primary gun), the slot the pad's fire button drives.
        Assert.Equal(0x00, scene.Weapons.Slots.SlotIds[WeaponSlots.PrimarySlot]);

        int ownDamage = FirstHit(scene, own);
        int enemyDamage = FirstHit(scene, enemy);

        // The 44a-class hit of the primary slot is 25 (weapon obj+0x00 -> the projectile's +0x1A,
        // gSpawnDirectShot.c:101, gProjectileInit.c:209) and lands on both sides unchanged; the type-11
        // base mirrors the unit's health word (gHandleLinkedPropEntity.c:150-169).
        Assert.Equal(25, ownDamage);
        Assert.Equal(ownDamage, enemyDamage);
        Assert.Equal(own.Health, own.LinkedBase!.Health);
        Assert.Equal(enemy.Health, enemy.LinkedBase!.Health);
    }

    /// <summary>
    /// Walks the mech to 0xE000 south of <paramref name="unit"/>, faces it and holds the fire button
    /// until the unit's health moves; returns the damage of that first contact.
    /// </summary>
    private static int FirstHit(LevelScene scene, SpawnedCsacUnit unit)
    {
        var walker = scene.Walker!;
        walker.X = unit.X;
        walker.Z = unit.Z - 0xE000;
        walker.Angle = 0;
        short before = unit.Health;
        for (int frame = 0; frame < 120; frame++)
        {
            scene.HeldPadWord = FirePad;
            scene.AdvanceWalker(1, 0, AnalogPad.Digital);
            if (unit.Health != before) break;
        }
        Assert.NotEqual(before, unit.Health);
        return before - unit.Health;
    }
}
