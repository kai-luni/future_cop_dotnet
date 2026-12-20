using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The own-fire question, pinned on the producing path. Retail has no rule that keeps the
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
    /// Gap 2 of the own-fire question: the player's own rocket blast. The direct-shot projectile runs
    /// gApplyRadialContactDamage when its own message 4 arrives
    /// (<c>gHandleDirectShotProjectile.c:163-174</c>: the amount is the projectile's <c>+0x1A</c>
    /// scaled by the distance from its spawn words, the radius is <c>+0xD0 &lt;&lt; 8</c>), and that
    /// walk tests only the id and the flag word <c>0x200080</c> before falling off with the planar
    /// distance (<c>gApplyRadialContactDamage.c:191-196</c>, <c>:201</c>, <c>:227-240</c>) - it never
    /// reads the recipient's team byte <c>+0x18</c>. So the player's own unit inside the blast takes
    /// the falloff amount exactly like an enemy one.
    /// <para>
    /// CONFT's only blasting <em>direct shot</em> is registry id <c>0x14</c> (action 3 on both
    /// halves): its half b carries def + 0x0E 1024, i.e. <c>+0xD0</c> 64 and a 0x4000 blast radius,
    /// and def + 0x0C 150 as the <c>+0x1A</c> amount. The test equips it in slot 1, aims it at one of
    /// the two own Csac units and places the other one 0x2000 to the side: outside the pair reach of
    /// <c>gTestEntityPairCollision.c:73</c>, <c>:91</c>, inside the blast of
    /// <c>gApplyRadialContactDamage.c:201</c>. The pair pass therefore never touches the second unit
    /// (it keeps its health on the impact frame) and its whole loss is the blast.
    /// </para>
    /// </summary>
    [ConftFact]
    public void OwnUnitTakesThePlayersRocketBlastDamage()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        // Half b is the blasting one; a positive reserve counter selects it (func_8006BA50:172-185).
        weapons.Equip(new[] { WeaponSlots.DefaultSlotIds[0], BlastSlotId, WeaponSlots.DefaultSlotIds[2] });
        weapons.Slots.Reserve[WeaponSlots.SecondarySlot] = 7;
        var definition = weapons.Registry[BlastSlotId].HalfB!;
        Assert.Equal(0x03, definition.Action);
        Assert.Equal(1024, definition.DamageWord);   // def + 0x0E -> +0xD0 = (1024 << 4) >> 8 = 64
        Assert.Equal(150, definition.ObjWord00);     // def + 0x0C -> +0x1A

        var spawner = scene.CsacSpawner!;
        var slot = spawner.Slots.Single(s => s.Record.Id == OwnRecordId);
        var target = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(slot, 1));
        var victim = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(
            spawner.Register(slot.Record with { Id = BlastVictimRecordId })!, 1));
        Assert.Equal(weapons.OwnerTeam, target.Team);
        Assert.Equal(weapons.OwnerTeam, victim.Team);
        Assert.Equal((short)500, target.Health);
        Assert.Equal((short)500, victim.Health);
        (victim.X, victim.Y, victim.Z) = (target.X + BlastVictimOffset, target.Y, target.Z);

        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (target.X, target.Y, target.Z - 0x6000);
        walker.Angle = 0;
        walker.AxisX = 0;
        walker.AxisZ = 0x10000;
        for (int i = 0; i < 3; i++) Frame(scene);

        short targetBefore = target.Health;
        short victimBefore = victim.Health;
        scene.HeldPadWord = FirePad;
        Frame(scene);
        scene.HeldPadWord = 0;
        var shot = Assert.Single(weapons.Shots);
        Assert.Equal(0x03, shot.Definition.Action);

        // The shot flies into the own target: its pair delivers message 11, i.e. the projectile's
        // +0x1A (gApplyEntityBaseDamage.c:95-103), and only the target is in pair reach.
        var world = weapons.BeamHitWorld!;
        ProjectileContact? impact = null;
        for (int frame = 0; frame < 60 && impact is null; frame++)
        {
            Frame(scene);
            impact = world.Units.OfType<ProjectileContact>().FirstOrDefault();
        }
        Assert.NotNull(impact);
        Assert.Equal(-1, impact!.Health);                                  // 80036624.c:155-156
        Assert.Equal(150, targetBefore - target.Health);
        Assert.Equal(victimBefore, victim.Health);
        var shotCoord = CollisionCoord.FromModel(impact.Position.X, impact.Position.Y, impact.Position.Z,
            shot.Model, basis: ShotMotion.FlightBasis(shot.Direction));
        Assert.False(EntityPairCollision.ReachesPartTest(victim.Coord!.Value, shotCoord));

        int victimPlanar = EnemyMath.ApproxDistanceXz(
            new[] { impact.Position.X, impact.Position.Y, impact.Position.Z }, new[] { victim.X, 0, victim.Z });
        Assert.True(victimPlanar < BlastRadius);

        // The next frame's deferred updates send the projectile message 4: blast, then retire.
        Frame(scene);
        Assert.Empty(world.Units.OfType<ProjectileContact>());

        int expected = BlastFalloff(BlastAmount(shot, definition, impact.Position), BlastRadius, victimPlanar);
        Assert.True(expected > 0);
        Assert.Equal(victimBefore - expected, victim.Health);
        // The own unit is damaged by the player's own blast: no team gate anywhere in the walk.
        Assert.Equal(weapons.OwnerTeam, victim.Team);
    }

    /// <summary>Registry id of the blasting direct shot (CONFT tACT 0x14, both halves action 3).</summary>
    private const byte BlastSlotId = 0x14;

    /// <summary>Csac id the blast victim is registered under, so the two own units are distinct.</summary>
    private const int BlastVictimRecordId = 25;

    /// <summary>Lateral offset of the blast victim from the target: inside 0x4000, outside pair reach.</summary>
    private const int BlastVictimOffset = 0x2000;

    /// <summary>gHandleDirectShotProjectile.c:173 <c>self-&gt;strength &lt;&lt; 8</c>, with +0xD0 = def + 0x0E.</summary>
    private const int BlastRadius = (1024 << 4) >> 8 << 8;

    /// <summary>
    /// The message-4 amount of gHandleDirectShotProjectile.c:164-172: the <c>+0x1A</c> word less
    /// <c>(((len &lt;&lt; 2) &gt;&gt; 8) * +0x1A / +0xA6</c>, where <c>len</c> is the sqrt12 length from the
    /// spawn words <c>+0xA0/+0xA2/+0xA4</c> (the muzzle <c>&gt;&gt; 8</c>, s16) back to the position the
    /// blast is centred on and <c>+0xA6</c> is <c>def + 0x16 &lt;&lt; 4 &gt;&gt; 8</c>.
    /// </summary>
    private static int BlastAmount(Shot shot, ShotDefinition definition, (int X, int Y, int Z) position)
    {
        int vx = unchecked((int)((short)(shot.Muzzle.X >> 8) << 8) - position.X);
        int vy = unchecked((int)((short)(shot.Muzzle.Y >> 8) << 8) - position.Y);
        int vz = unchecked((int)((short)(shot.Muzzle.Z >> 8) << 8) - position.Z);
        int length = MechMath.Sqrt12(MechMath.SumSquares3(vx, vy, vz));
        int scaleRadius = (definition.ArcWord << 4) >> 8;
        int scaled = unchecked(((length << 2) >> 8) * definition.ObjWord00) / scaleRadius;
        return definition.ObjWord00 - scaled;
    }

    /// <summary>
    /// The message-9 strength of gApplyRadialContactDamage.c:227-233, straight from the C macros:
    /// <c>s0 = radius - d</c>, MUL16 with the factor of :146-166, then <c>&gt;&gt; 16</c>.
    /// </summary>
    private static int BlastFalloff(int strength, int radius, int d)
    {
        unchecked
        {
            int a0 = strength << 16;
            int half = radius >> 1;
            uint r = (uint)(((ulong)(uint)(a0 < 0 ? -a0 : a0) * (0x80000000u / (uint)half)) >> 16);
            int s0 = radius - d;
            s0 = (int)(((long)s0 * (int)r) >> 16);
            return s0 >> 16;
        }
    }

    /// <summary>One frame with the pad word the caller stored in <see cref="LevelScene.HeldPadWord"/>.</summary>
    private static void Frame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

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
