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
/// The action-2 aim of :198-205 is the leading variant of that lock aim and is pinned here too.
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

        // The 50 (double) is retail-faithful, not a port artefact. Retail's grid gate
        // (gBuildSingleViewObjectGrid.c:136-143) skips flag 4 but admits an entity on a coverage hit
        // OR on flag 0x100; the stationary outpost parent carries 0x100 (record flags 0x00110148,
        // 0x148 & 0x100 != 0), so it enters the collision grid even without a coverage hit and is
        // paired with the projectile alongside its type-11 child. gTestEntityPairCollision.c:96-99
        // delivers message 11 to both paired entities, and the child also forwards its message 11 to
        // the parent (gHandleType11EntityMessages.c:86-87), so the parent takes 25 directly + 25
        // forwarded = 50. Pinned by the unchanged-C/QEMU golden child_pair_doubles_the_damage
        // (tests/host/outpost-retirement: 3 shots of 100 -> health -100 = 600 = double). Todo 127.
        int lost = health - outpost.Health;
        Assert.Equal(50, lost);
        Assert.Empty(weapons.Shots);
    }

    /// <summary>
    /// Todo 127: the fire button (R1) press edge cycles the lock through the production input path
    /// (gWeaponSlotInput.c:68-70 calls func_8006C34C gAcquirePlayerLockOnTarget before any slot update;
    /// gAcquirePlayerLockOnTarget.c:51-68 excludes the current target and takes the next nearest), and
    /// the firing path then aims at the cycled lock. Two stationary team-2 turrets sit ahead of the
    /// walker: the auto-acquire takes the nearer one, the R1 edge excludes it and takes the other, and
    /// the slot-2 shot flies the normalize(lockPoint - muzzle) line of gWeaponFireDispatch.c:170-176 to
    /// the new lock's +0x5C centre - not the old one.
    /// </summary>
    [ConftFact]
    public void FireButtonCycleMovesTheLockAndTheShotFollows()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        Assert.True(scene.CsacSpawner!.ApplyCommandById(21, CsacUnitSpawner.CommandQueueBurst, 1));
        Assert.True(scene.CsacSpawner!.ApplyCommandById(22, CsacUnitSpawner.CommandQueueBurst, 1));
        Frame(scene);
        var nearer = Assert.Single(scene.CsacSpawner.SpawnedUnits.Where(u => u.RecordId == 21));
        var farther = Assert.Single(scene.CsacSpawner.SpawnedUnits.Where(u => u.RecordId == 22));
        var walker = scene.Walker!;
        walker.Angle = 0;
        walker.AxisX = 0;
        walker.AxisZ = 0x10000;
        int baseX = walker.X, baseZ = walker.Z;
        // Both ahead on the facing axis, only 0x1000 to the side so they sit well inside the narrow
        // 0xF9EE acquire cone; the nearer one is strictly closer, so the auto-acquire takes it whatever
        // the iteration order.
        (nearer.X, nearer.Y, nearer.Z) = (baseX + 0x1000, walker.Y, baseZ + 0xC000);
        (farther.X, farther.Y, farther.Z) = (baseX + 0x1000, walker.Y, baseZ + 0x10000);
        // A spawn-time auto-acquire may already hold a lock at the record positions. Step the walker
        // out of the 0x18000 box so gUpdatePlayerTargetLock (PlayerAim.Validate) drops it, then back,
        // so the acquire re-runs on the placed positions and takes the strictly nearer turret.
        walker.X = baseX + 0x40000;
        Frame(scene);
        walker.X = baseX;
        for (int i = 0; i < 3; i++) Frame(scene);
        Assert.Same(nearer, weapons.LockedEntity!.Invoke());

        // The production cycle command: the R1 press edge (WeaponInput.FireMask), not a direct API call.
        scene.HeldPadWord = WeaponInput.FireMask;
        Frame(scene);
        scene.HeldPadWord = 0;
        Assert.Same(farther, weapons.LockedEntity!.Invoke());

        // The firing path consumes the cycled lock: the shot aims at its centre, not the old target's.
        var shot = Fire(weapons, scene, reserveHalf: false);
        Assert.Same(farther, weapons.LockedEntity!.Invoke());
        var lockPoint = scene.HudLockedTarget!.Value;
        var expected = new[] { lockPoint.X - shot.Muzzle.X, lockPoint.Y - shot.Muzzle.Y, lockPoint.Z - shot.Muzzle.Z };
        MechMath.Normalize(expected);
        Assert.Equal(expected, shot.Direction);
    }

    /// <summary>Registry id whose two halves are both action 2 (tACT 0x46, model 45, step 10240).</summary>
    private const byte LeadShotId = 0x13;

    /// <summary>
    /// gWeaponFireDispatch.c:198-205: slot 2 fired at a live lock with action 2 aims with
    /// gSolveLeadDirection instead of normalize(posB - posA). The target is the team-2 tank of Csac
    /// record 57, whose rail mover publishes the +0x78 heading and the +0x84 current speed
    /// (gStepPathMover.c:183, :248) that the call reads, so the solved vector leads the lock line.
    /// </summary>
    [ConftFact]
    public void LockedActionTwoSolvesTheLeadDirection()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        EquipLeadShot(weapons);

        var (tank, rail) = LockTank(scene);
        Assert.NotEqual(0, rail.CurrentSpeed);

        var shot = Fire(weapons, scene, reserveHalf: false);
        Assert.Equal(2, shot.Definition.Action);

        Assert.Same(tank, weapons.LockedEntity!.Invoke());
        var lockPoint = scene.HudLockedTarget!.Value;
        // The call shape of the dispatch: step = def + 0x12, max travel = def + 0x16 << 4, the
        // marched start is the lock's +0x5C, its +0x78 direction and its +0x84 scale. The step is the
        // registry copy of the word: the file carries 10240 and gRegistryLoad.c:85-86 ->
        // gScaleDefinitionSubrecordFields.c:33 stores 10240 / 300 = 34 back into def + 0x12
        // (gWeaponFireDispatch.c:199-203 reads that copy, not the file).
        Assert.Equal(34, shot.Definition.SpeedWord);
        var expected = new int[3];
        LeadDirectionSolver.Solve(
            new[] { shot.Muzzle.X, shot.Muzzle.Y, shot.Muzzle.Z }, expected,
            34, shot.Definition.ArcWord << 4,
            new[] { lockPoint.X, lockPoint.Y, lockPoint.Z },
            new[] { rail.Dir[0], rail.Dir[1], rail.Dir[2] }, rail.CurrentSpeed);
        Assert.Equal(expected, shot.Direction);

        // Not the plain lock line of :170-176, and not the facing axis of :146-151.
        var lockLine = new[] { lockPoint.X - shot.Muzzle.X, lockPoint.Y - shot.Muzzle.Y, lockPoint.Z - shot.Muzzle.Z };
        MechMath.Normalize(lockLine);
        Assert.NotEqual(lockLine, shot.Direction);
        var facing = new[] { 0, 0, 0x10000 };
        MechMath.Normalize(facing);
        Assert.NotEqual(facing, shot.Direction);
        // The dispatch passes t1 = the lock and t2 = 0, so the shot keeps the pursuit word only.
        Assert.Equal(1, shot.PursuitState);
    }

    /// <summary>
    /// A type-9 Csac aircraft is a lock candidate like any other unit (LevelScene offers every
    /// <c>SpawnedCsacUnit</c> with its team word to gAcquirePlayerLockOnTarget), and its pair is
    /// written at spawn: <c>obj-&gt;unk84 = obj-&gt;unkF4 &gt;&gt; 8</c> after
    /// <c>obj-&gt;unkF4 = (src-&gt;unk46 &lt;&lt; 12) / 300</c> (gInitHoverEnemy.c:232-233), with
    /// gUpdateHoverEnemy.c:346-356 advancing the <c>+0x78</c> accumulator and normalising it. The
    /// action-2 shot at a locked type-9 aircraft therefore marches the solver along
    /// <see cref="HoverEnemy.Dir"/> by the stored <see cref="HoverEnemy.F84"/>, not along the plain
    /// lock line. A CSAC flyer never has its <c>+0xF4</c> rescaled, so that word is its live
    /// <c>F4 &gt;&gt; 8</c> too.
    /// </summary>
    [ConftFact]
    public void LockedActionTwoLeadsAHoveringUnit()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        EquipLeadShot(weapons);

        var (flyer, hover) = LockHover(scene);
        Assert.NotEqual(0, hover.F84);
        Assert.Equal(hover.F4 >> 8, hover.F84);

        var shot = Fire(weapons, scene, reserveHalf: false);
        Assert.Equal(2, shot.Definition.Action);

        Assert.Same(flyer, weapons.LockedEntity!.Invoke());
        var lockPoint = scene.HudLockedTarget!.Value;
        // The dispatch's call shape, with the flyer's own +0x78/+0x84 pair as the C writes it.
        var expected = new int[3];
        LeadDirectionSolver.Solve(
            new[] { shot.Muzzle.X, shot.Muzzle.Y, shot.Muzzle.Z }, expected,
            shot.Definition.SpeedWord, shot.Definition.ArcWord << 4,
            new[] { lockPoint.X, lockPoint.Y, lockPoint.Z },
            new[] { hover.Dir[0], hover.Dir[1], hover.Dir[2] }, hover.F84);
        Assert.Equal(expected, shot.Direction);

        // Not the plain lock line of :170-176 (the answer of a block whose +0x84 is the zero of
        // gInitEntityBase.c:164), and not the facing axis of :146-151.
        var lockLine = new[] { lockPoint.X - shot.Muzzle.X, lockPoint.Y - shot.Muzzle.Y, lockPoint.Z - shot.Muzzle.Z };
        MechMath.Normalize(lockLine);
        Assert.NotEqual(lockLine, shot.Direction);
        var facing = new[] { 0, 0, 0x10000 };
        MechMath.Normalize(facing);
        Assert.NotEqual(facing, shot.Direction);
    }

    /// <summary>
    /// The Sky Captain is a lock candidate on the production path (LevelScene offers
    /// <see cref="SkyCaptainTarget"/> with the drone team to gAcquirePlayerLockOnTarget), and its
    /// +0x78/+0x84 pair is the hover pair of the body: func_800331CC inits it through
    /// gInitHoverEnemy (800331CC.c:148), whose 80032180.c:232-233 stores
    /// <c>obj-&gt;unk84 = obj-&gt;unkF4 &gt;&gt; 8</c>, and 800331CC.c:167-176 then rescales +0xF4 by
    /// the difficulty without touching +0x84. The action-2 march of gWeaponFireDispatch.c:198-205
    /// reads +0x84, so the aim leads along the Captain's live Dir by that spawn word - not by the
    /// live <c>+0xF4 &gt;&gt; 8</c>, and not by the zeros of an unwritten block
    /// (gInitEntityBase.c:164).
    /// </summary>
    [ConftFact]
    public void LockedActionTwoLeadsTheSkyCaptainByItsStoredScaleWord()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        EquipLeadShot(weapons);
        var captain = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target);
        var record = scene.SkyCaptain!.Record!;
        var body = scene.SkyCaptain!.Drone!.Body;
        unchecked
        {
            // 80032180.c:232 then :233, before the difficulty rescale of 800331CC.c:167-176.
            int spawnF4 = ((short)record.U16(0x46) << 12) / 300;
            Assert.Equal(spawnF4 >> 8, body.F84);
        }
        // The boot difficulty of the level is 4 (D_8009FA94 +0x4C, DroneStrategy.Glob.S4C), so
        // :174 added (4 - 3) * 1056 to +0xF4 and the stored word stays behind it.
        Assert.NotEqual(body.F84, body.F4 >> 8);

        ParkOnCaptainLane(scene, captain);
        Assert.Same(captain, weapons.LockedEntity!.Invoke());

        // The drone's message-6 tick is phase :180 of the frame and the player update that fires is
        // :183 (800271A4.c), so the Captain has already stepped when the dispatch reads its words and
        // nothing moves it afterwards: the pair and the aim point read here are the ones the call saw.
        var shot = Fire(weapons, scene, reserveHalf: false);
        Assert.Equal(2, shot.Definition.Action);
        Assert.Same(captain, weapons.LockedEntity!.Invoke());
        var dir = body.Dir;
        int scale = body.F84;
        var lockPoint = scene.HudLockedTarget!.Value;
        var expected = new int[3];
        LeadDirectionSolver.Solve(
            new[] { shot.Muzzle.X, shot.Muzzle.Y, shot.Muzzle.Z }, expected,
            shot.Definition.SpeedWord, shot.Definition.ArcWord << 4,
            new[] { lockPoint.X, lockPoint.Y, lockPoint.Z },
            dir, scale);
        Assert.Equal(expected, shot.Direction);

        // Not the plain lock line of :170-176, which is what a zero +0x84 answers.
        var lockLine = new[] { lockPoint.X - shot.Muzzle.X, lockPoint.Y - shot.Muzzle.Y, lockPoint.Z - shot.Muzzle.Z };
        MechMath.Normalize(lockLine);
        Assert.NotEqual(lockLine, shot.Direction);
        var facing = new[] { 0, 0, 0x10000 };
        MechMath.Normalize(facing);
        Assert.NotEqual(facing, shot.Direction);
    }

    /// <summary>
    /// Todo 127 default-slot gap: the Captain row above equips id 0x13 and checks aim only; this
    /// row fires the DEFAULT slot-2 id 0x10 (actions 3 / 0x12, nothing equipped) at a real lock on
    /// the Captain through the production frame path and proves the hit lands. The contact amount
    /// is the projectile's +0x1A word: gWeaponFireDispatch.c:223 passes obj = def + 0x0C to
    /// gSpawnDirectShot (:230-232), which stores obj->unk00 at args + 0x1A (gSpawnDirectShot.c:101)
    /// and gProjectileInit.c:209 copies it to self->unk1A; message 11 reads that word as
    /// hit->amount (gApplyEntityBaseDamage.c:95, the +0x1A field of struct Unk2AA1CHit) and
    /// subtracts it from the target's +0x1C (:103). Both halves of id 0x10 carry def + 0x0C = 25,
    /// the same word the ground-unit rows of this class lose per hit, so the Captain must drop by
    /// exactly 25 - no blast on top, because def + 0x0E = 0 fails the +0xD0 gate of
    /// func_80036624:164-174.
    /// </summary>
    [ConftTheory]
    [InlineData(0x03, false)]
    [InlineData(0x12, true)]
    public void DefaultSlotRocketHitReducesSkyCaptainHealth(int action, bool reserveHalf)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        // The default loadout, not an equipped record: slot 2 holds id 0x10.
        Assert.Equal(0x10, weapons.Slots.SlotIds[1]);
        var captain = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target);
        ParkOnCaptainLane(scene, captain);
        Assert.Same(captain, weapons.LockedEntity!.Invoke());
        short health = captain.Health;
        Assert.True(health > 0);

        var shot = Fire(weapons, scene, reserveHalf);
        Assert.Equal(action, shot.Definition.Action);
        Assert.Equal(25, shot.Definition.ObjWord00);
        Assert.Equal(0, shot.Definition.DamageWord);
        // gWeaponFireDispatch.c:170-176: normalize(posB - posA) from the muzzle to the lock point.
        var lockPoint = scene.HudLockedTarget!.Value;
        var expected = new[] { lockPoint.X - shot.Muzzle.X, lockPoint.Y - shot.Muzzle.Y, lockPoint.Z - shot.Muzzle.Z };
        MechMath.Normalize(expected);
        Assert.Equal(expected, shot.Direction);
        // gSpawnDirectShot.c:108-109 passes the lock for every action but 1: unkE0 = 1.
        Assert.Equal(1, shot.PursuitState);

        Fly(scene, weapons, shot);

        // The same 25 the turret rows above lose: message 11 subtracts the projectile's +0x1A word
        // (def + 0x0C) from the Captain's +0x1C, and the drone tick syncs the word back to the body.
        Assert.Equal(health - 25, captain.Health);
        Assert.Equal(captain.Health, scene.SkyCaptain!.Drone!.Body.F1C);
        Assert.Empty(weapons.Shots);
    }

    /// <summary>
    /// Parks the walker on the Captain's lane, 0x6000 to -X of it and facing +X, inside the 0x18000
    /// lock box and the 0xF9EE acquire cone (gCheckTargetRangeAndCone, which measures the horizontal
    /// offset only), so the drone block is the lock.
    /// </summary>
    private static void ParkOnCaptainLane(LevelScene scene, SkyCaptainTarget captain)
    {
        var (gx, gz) = captain.GroundPosition;
        var walker = scene.Walker!;
        walker.X = gx - 0x6000;
        walker.Z = gz;
        walker.Angle = 0x400;
        walker.AxisX = 0x10000;
        walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
        Frame(scene);
        Assert.NotNull(scene.HudLockedTarget);
    }

    /// <summary>
    /// The identification "slot 2 = the rocket" from the retail loadout data, not from the action
    /// family. gGameMain boots the heavy column of both players to 0x10 (gGameMain.c:195 holds the
    /// local and :199 writes the session word +0x2C from it), which is the id
    /// <see cref="WeaponSlots.DefaultSlotIds"/> puts in slot 2. The loadout screen draws the heavy
    /// column from D_8009C050 (gDrawLoadoutScreen.c:76): a row's byte +0 is the value
    /// gFindListEntryByValue matches the session word against (gInitSelectionIndices.c:66) and
    /// gFinalizeMissionLoadout stores back (gFinalizeMissionLoadout.c:84), bytes +1/+2 are the two
    /// icon sprites gDrawLoadoutListRow draws (:142-144) and the half-word at +4 is the name text id
    /// it hands to func_800788F0 (:212). The row holding 0x10 is the second one, and the text table
    /// of the same disc names it.
    /// </summary>
    [ConftFact]
    public void SlotTwoIsTheHeavyRowNamedHellfire2000Missile()
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        string disc = Path.GetDirectoryName(Path.GetDirectoryName(mission))!;
        var text = FrontEndText.FromMisFile(Path.Combine(disc, "CW", "FE.MIS"));

        // A slot id is a registry byte, so the loadout value of slot 2 is the byte the row carries.
        byte slotTwoId = WeaponSlots.DefaultSlotIds[WeaponSlots.SecondarySlot];
        Assert.Equal(0x10, slotTwoId);

        var rows = new List<byte[]>();
        for (int i = 0; i < 5; i++)
        {
            int offset = (int)(PrecinctAssaultData.LoadoutList1Address - PrecinctAssaultData.LoadoutRowsAddress) + i * 6;
            rows.Add(PrecinctAssaultData.LoadoutRows.AsSpan(offset, 6).ToArray());
        }
        Assert.Equal(new byte[] { 0x15, 0x10, 0x12, 0x13, 0x14 }, rows.Select(row => row[0]));

        int selected = rows.FindIndex(row => row[0] == slotTwoId);
        Assert.Equal(1, selected);
        var record = rows[selected];
        // The two icon sprites of the row (func_8007D7CC:142-144 draws +1 unless sel == 0).
        Assert.Equal(17, record[1]);
        Assert.Equal(16, record[2]);
        // +4 is the name text id of the row.
        ushort nameId = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(4));
        Assert.Equal(0x277E, nameId);
        Assert.Equal("Hellfire2000 Missile", text.Lookup(nameId)?.Replace('\n', ' '));
    }

    /// <summary>
    /// gWeaponFireDispatch.c:170-180: action 2 falls back to action 1 only without a lock, so the
    /// no-lock shot flies along the owner axis like every other direct action of :146-151.
    /// </summary>
    [ConftFact]
    public void ActionTwoWithoutLockFiresAlongTheFacingAxis()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        EquipLeadShot(weapons);
        var walker = scene.Walker!;
        walker.Angle = 0;
        walker.AxisX = 0;
        walker.AxisZ = 0x10000;
        for (int i = 0; i < 3; i++) Frame(scene);
        Assert.Null(weapons.LockedEntity!.Invoke());

        var shot = Fire(weapons, scene, reserveHalf: false);
        Assert.Equal(2, shot.Definition.Action);
        var facing = new[] { 0, 0, 0x10000 };
        MechMath.Normalize(facing);
        Assert.Equal(facing, shot.Direction);
        Assert.Equal(0, shot.PursuitState);
        Assert.Null(shot.PursuitTarget);
    }

    /// <summary>Puts the action-2 record of the registry into slot 2 (the second trigger).</summary>
    private static void EquipLeadShot(LevelWeapons weapons) =>
        weapons.Equip(new[] { WeaponSlots.DefaultSlotIds[0], LeadShotId, WeaponSlots.DefaultSlotIds[2] });

    /// <summary>
    /// Spawns Csac record 57 (team-2 type-0x1C tank) and puts the walker beside the facing axis inside
    /// the lock box, so the tank of that record is the lock while its rail mover keeps stepping.
    /// </summary>
    private static (SpawnedCsacUnit Tank, RailPathMover Rail) LockTank(LevelScene scene)
    {
        Assert.Equal(LeadShotId, scene.Weapons!.Slots.SlotIds[1]);
        Assert.True(scene.CsacSpawner!.ApplyCommandById(57, CsacUnitSpawner.CommandQueueBurst, 1));
        Frame(scene);
        var tank = Assert.Single(scene.CsacSpawner.SpawnedUnits.Where(unit => unit.RecordId == 57));
        var rail = tank.RailMover ?? throw new InvalidOperationException("the tank has no rail mover");
        var centre = tank.PairCoord ?? throw new InvalidOperationException("the tank has no pair coordinate");
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (centre.X - 0x3000, centre.Y, centre.Z - 0x10000);
        walker.Angle = 0;
        walker.AxisX = 0;
        walker.AxisZ = 0x10000;
        for (int i = 0; i < 3; i++) Frame(scene);
        Assert.Same(tank, scene.Weapons!.LockedEntity!.Invoke());
        return (tank, rail);
    }

    /// <summary>
    /// Spawns Csac record 99 (team-2 type-9 aircraft) and puts the walker behind and beside it, inside
    /// the 0x18000 lock box and the 0xF9EE cone, so the aircraft of that record is the lock while its
    /// hover tick keeps stepping and turning.
    /// </summary>
    private static (SpawnedCsacUnit Flyer, HoverEnemy Hover) LockHover(LevelScene scene)
    {
        Assert.Equal(LeadShotId, scene.Weapons!.Slots.SlotIds[1]);
        Assert.True(scene.CsacSpawner!.ApplyCommandById(99, CsacUnitSpawner.CommandQueueBurst, 1));
        Frame(scene);
        var flyer = Assert.Single(scene.CsacSpawner.SpawnedUnits.Where(unit => unit.RecordId == 99));
        Assert.Equal(BuildOrderSpawner.AircraftEntityType, flyer.EntityType);
        var hover = flyer.HoverMover ?? throw new InvalidOperationException("the aircraft has no hover mover");
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (hover.Pos[0] - 0x3000, walker.Y, hover.Pos[2] - 0x10000);
        walker.Angle = 0;
        walker.AxisX = 0;
        walker.AxisZ = 0x10000;
        for (int i = 0; i < 3; i++) Frame(scene);
        Assert.Same(flyer, scene.Weapons!.LockedEntity!.Invoke());
        return (flyer, hover);
    }

    /// <summary>
    /// gFindNearestOpposingEntity.c:65-90 walks D_800A8F90 with no type filter, and the two player
    /// entities of a split session are members of it with their record teams (gInitEntityBase.c:118:
    /// CONFT actor 12 team 1, actor 16 team 2) and counter ids (gSpawnQueuedEntity.c:57), so players
    /// facing each other inside the 0x18000 box and the 0xF9EE cone lock each other through the
    /// automatic acquisition of gUpdatePlayerEntity.c:276-278.
    /// </summary>
    [ConftFact]
    public void OpposingPlayersAcquireEachOtherThroughSplitFrame()
    {
        var scene = SplitScene();
        var p1 = scene.Walker!;
        var p2 = scene.SecondPlayer!;
        Assert.InRange(scene.PlayerUnit!.RuntimeId, 1, scene.Entities!.IdCounter);
        Assert.InRange(scene.SecondPlayerUnit!.RuntimeId, 1, scene.Entities.IdCounter);
        Assert.NotEqual(scene.PlayerUnit.RuntimeId, scene.SecondPlayerUnit.RuntimeId);
        Assert.Equal(1, scene.PlayerUnit.Team);
        Assert.Equal(2, scene.SecondPlayerUnit.Team);
        FacePlayers(scene, 0x10000);
        Assert.Null(scene.Weapons!.LockedEntity!.Invoke());
        Assert.Null(scene.SecondWeapons!.LockedEntity!.Invoke());

        SplitFrame(scene, 0);

        Assert.Same(scene.SecondPlayerUnit, scene.Weapons.LockedEntity.Invoke());
        Assert.Same(scene.PlayerUnit, scene.SecondWeapons.LockedEntity.Invoke());
        // The lock point is the other player's +0x5C centre, refreshed from its instance.
        var p1Aim = scene.Weapons.LockedTarget!.Invoke()!.Value;
        var p2Aim = scene.SecondWeapons.LockedTarget!.Invoke()!.Value;
        Assert.InRange(Math.Abs(p1Aim.X - p2.X) + Math.Abs(p1Aim.Z - p2.Z), 0, 0x2000);
        Assert.InRange(Math.Abs(p2Aim.X - p1.X) + Math.Abs(p2Aim.Z - p1.Z), 0, 0x2000);
    }

    /// <summary>
    /// The "target complete" arm of the pursuit (gGuidedProjectileUpdate.c:482-486): a direct shot in
    /// state 1 whose spawn target is a type-1 entity drops to state 0 once it is within 0x7FFF of the
    /// target while the target's info word +0x324 is positive. Player 1 locks player 2 and fires the
    /// default slot-2 rocket (id 0x10, action 3 / 0x12, gSpawnDirectShot.c:107-108 -> unkE0 = 1). In the
    /// cloaked rows P2 first walks onto a shipped 0x03040000 pickup of CONFT, whose payload bit 0x40000
    /// writes 0x34BC into its +0x324 (gApplyPlayerResupply.c:179). On the frame after the shot first
    /// ends a frame within 0x7FFF, the cloaked shot is in state 0 and then flies straight past a
    /// sidestep of P2, while the uncloaked shot keeps state 1 and turns after it.
    /// </summary>
    [ConftTheory]
    [InlineData(0x03, false, true)]
    [InlineData(0x12, true, true)]
    [InlineData(0x03, false, false)]
    [InlineData(0x12, true, false)]
    public void CloakedOpposingPlayerDropsTheRocketPursuit(int action, bool reserveHalf, bool cloaked)
    {
        var scene = SplitScene();
        var p2Unit = scene.SecondPlayerUnit!;
        if (cloaked)
        {
            var pickups = scene.Pickups!;
            var pickup = pickups.Items.First(p => (p.Payload & WeaponPickups.TimerA) != 0);
            Assert.Equal(0x03040000u, pickup.Payload);
            var p2Body = scene.SecondPlayer!;
            (p2Body.X, p2Body.Y, p2Body.Z) = (pickup.X, pickup.Y, pickup.Z);
            Assert.Equal(0, p2Unit.DamageTimer324);
            SplitFrame(scene, 0);
            Assert.True(pickup.Collected);
            Assert.Equal(WeaponPickups.TimerAValue, p2Unit.DamageTimer324);
        }
        FacePlayers(scene, 0x14000);
        SplitFrame(scene, 0);
        var weapons = scene.Weapons!;
        Assert.Same(p2Unit, weapons.LockedEntity!.Invoke());
        Assert.Equal(0x10, weapons.Slots.SlotIds[1]);

        if (reserveHalf) weapons.Slots.Reserve[1] = 7;
        SplitFrame(scene, FirePad);
        var shot = Assert.Single(weapons.Shots);
        Assert.Equal(action, shot.Definition.Action);
        Assert.Equal(1, shot.PursuitState);
        Assert.Same(p2Unit, shot.PursuitEntity);

        int Remaining()
        {
            var aim = weapons.LockedTarget!.Invoke()!.Value;
            return MechMath.NormalizeGetLength(new[] { aim.X - shot.X, aim.Y - shot.Y, aim.Z - shot.Z });
        }
        Assert.True(Remaining() > 0x7FFF);
        int frames = 0;
        while (Remaining() > 0x7FFF && frames++ < 60)
        {
            SplitFrame(scene, 0);
            Assert.Contains(shot, weapons.Shots);
            // A frame that still ends beyond 0x7FFF started every one of its ticks beyond it, and
            // the arm needs s4 <= 0x7FFF (:481), so the state holds for both rows.
            if (Remaining() > 0x7FFF) Assert.Equal(1, shot.PursuitState);
        }
        Assert.InRange(Remaining(), 0x0800, 0x7FFF);
        Assert.Equal(cloaked, p2Unit.DamageTimer324 > 0);

        // The ticks of the next frame all start within 0x7FFF: the cloaked target drops the state
        // (:486); the uncloaked one keeps pursuing (the shot is still far beyond the 8 of :495).
        SplitFrame(scene, 0);
        Assert.Contains(shot, weapons.Shots);
        Assert.InRange(Remaining(), 0x0400, 0x7FFF);
        Assert.Equal(cloaked ? 0 : 1, shot.PursuitState);

        // P2 sidesteps 0x2000 across the line of flight: state 0 flies straight on (:482-486 left
        // the pursuit), state 1 turns toward the moved +0x5C (:501-509).
        var before = (int[])shot.Direction.Clone();
        var p2 = scene.SecondPlayer!;
        p2.X += (int)(((long)p2.AxisZ * 0x2000) >> 16);
        p2.Z -= (int)(((long)p2.AxisX * 0x2000) >> 16);
        SplitFrame(scene, 0);
        if (cloaked) Assert.Equal(before, shot.Direction);
        else Assert.NotEqual(before, shot.Direction);
    }

    private static LevelScene SplitScene()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        scene.EnableSecondPlayer();
        return scene;
    }

    /// <summary>
    /// Puts player 2 <paramref name="distance"/> in front of player 1 along P1's facing axis, at the
    /// ground height there, and turns it to face player 1.
    /// </summary>
    private static void FacePlayers(LevelScene scene, int distance)
    {
        var p1 = scene.Walker!;
        var p2 = scene.SecondPlayer!;
        int x = p1.X + (int)(((long)p1.AxisX * distance) >> 16);
        int z = p1.Z + (int)(((long)p1.AxisZ * distance) >> 16);
        p2.X = x;
        p2.Y = MechGround.Probe(scene.Map, new Vec3(x, p1.Y, z)).Height;
        p2.Z = z;
        p2.Angle = (ushort)((p1.Angle + 0x800) & 0xFFF);
        (p2.AxisX, p2.AxisY, p2.AxisZ) = (-p1.AxisX, p1.AxisY, -p1.AxisZ);
    }

    private static void SplitFrame(LevelScene scene, uint p1Pad) =>
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, p1Pad, AnalogPad.Digital, 0, AnalogPad.Digital);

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
