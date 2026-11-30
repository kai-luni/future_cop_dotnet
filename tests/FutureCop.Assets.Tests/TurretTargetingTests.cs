using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Board todos 108 and 110, driven through the live scene only: a spawned CONFT linked turret
/// (type-8 record) steps its obj +0xA0 slot on message 6 of <see cref="LevelScene.AdvanceSoloFrame"/>,
/// acquires through func_8004E80C, fires through func_80060238/func_8005F6E8 into the army world's
/// shot queue, and LevelEnemyFire flies the bolt and delivers its contacts. The tests never touch
/// the slot target words, the shot gate or the health words by hand; they only arrange positions
/// and run frames.
/// </summary>
public sealed class TurretTargetingTests
{
    /// <summary>CONFT type-8 record on the player's team (1); its slot searches class 4, value 2.</summary>
    private const int OwnTurretRecord = 26;

    /// <summary>CONFT type-8 record on the enemy team (2); its slot searches class 4, value 1 (the player).</summary>
    private const int EnemyTurretRecord = 18;

    /// <summary>CONFT type-5 record re-registered as an enemy (team 2) with a fresh id: a quiet,
    /// targetable tank whose own slot (class 4, value 2) searches its own side, so it never fires
    /// at the walker.</summary>
    private const int TankBaseRecord = 75;

    private static LevelScene CreateScene(params int[] allowedRecordIds)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        // Keep the ambient CONFT spawn wave out of the scenario: only the records under test spawn.
        var spawner = scene.CsacSpawner!;
        spawner.GatePredicate = (slot, _) => allowedRecordIds.Contains(slot.Record.Id);
        return scene;
    }

    private static SpawnedCsacUnit SpawnTurret(LevelScene scene, int recordId)
    {
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(recordId, CsacUnitSpawner.CommandQueueBurst, 1));
        Frame(scene);
        var turret = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == recordId));
        Assert.IsType<LinkedTurretPlacement>(turret.LinkedTurret);
        return turret;
    }

    private static SpawnedCsacUnit SpawnEnemyTank(LevelScene scene, int id)
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        var record = MissionEntities.Parse(File.ReadAllBytes(mission)).First(r =>
            r.Container == EntityContainer.Csac && r.Id == TankBaseRecord);
        var spawner = scene.CsacSpawner!;
        // InitialCount 0 disables the slot's timer spawns, so exactly one tank of this record
        // exists: the one TrySpawn returns.
        var parameters = new CsacSpawnerParameters(RespawnDelayRaw: -60, MaxConcurrent: 1, InitialFlags: 0, InitialCount: 0);
        return Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(
            spawner.Register(record with { Id = id, Team = 2 }, parameters)!, 1));
    }

    private static void Pin(SpawnedCsacUnit unit, int x, int y, int z)
    {
        unit.X = x;
        unit.Y = y;
        unit.Z = z;
    }

    private static void Frame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

    /// <summary>Shots the turret's slot fired so far, from the fire-tail ammo gate (8005F6E8.c:427-429).</summary>
    private static int FiredCount(LinkedTurretPlacement linked) =>
        unchecked((short)linked.Slot.Definition!.W02 - linked.Slot.AmmoGate20);

    [ConftFact]
    public void OwnTurretFiringAtAnEnemyBesideTheWalkerLeavesThePlayerHealthUnchanged()
    {
        // The allowed ids cover the own turret plus a wave of enemy tanks (0x1900+), so the
        // engagement lasts several kills while the walker stands at the muzzle.
        var scene = CreateScene(Enumerable.Range(0x1900, 8).Append(OwnTurretRecord).ToArray());
        var turret = SpawnTurret(scene, OwnTurretRecord);
        var linked = turret.LinkedTurret!;
        int playerTeam = scene.Objectives!.Score.PlayerTeams[0];
        Assert.Equal(playerTeam, turret.Team);

        int ex = turret.X + 0x8000, ez = turret.Z;
        var walker = scene.Walker!;
        var player = scene.PlayerUnit!;
        short start = player.Health;
        var enemies = new List<SpawnedCsacUnit> { SpawnEnemyTank(scene, 0x1900) };
        int nextId = 0x1901;

        // The turret engages the parked enemy; the walker stands at its muzzle, on the line of
        // fire. Every bolt the turret fires through AdvanceSoloFrame must pass over the walker
        // without touching it (todo 108: the shot carries the turret's team word +0x18, and the
        // projectile hit gates skip same-team entities, e.g. gStepProjectileMotion.c:182).
        // A destroyed tank is replaced by the next one of the wave.
        int fired = 0;
        for (int frame = 0; frame < 3000 && fired < 8; frame++)
        {
            foreach (var enemy in enemies.Where(e => e.RuntimeId != 0))
                Pin(enemy, ex, turret.Y, ez);
            if (enemies.All(e => e.RuntimeId == 0) && nextId < 0x1908)
            {
                enemies.Clear();
                enemies.Add(SpawnEnemyTank(scene, nextId++));
            }
            var muzzle = linked.ReferenceVertex;
            (walker.X, walker.Y, walker.Z) = (muzzle.X + 0x400, muzzle.Y, muzzle.Z);
            Frame(scene);
            fired = FiredCount(linked);
        }
        Assert.True(fired >= 8, $"the own turret never fired at the parked enemy (fired={fired})");
        Assert.Equal(start, player.Health);
        Assert.Equal(0, scene.EnemyFire!.HitsDelivered);
    }

    [ConftFact]
    public void EnemyTurretFiringAtTheWalkerStillDamagesThePlayer()
    {
        var scene = CreateScene(EnemyTurretRecord);
        var turret = SpawnTurret(scene, EnemyTurretRecord);
        var linked = turret.LinkedTurret!;
        int playerTeam = scene.Objectives!.Score.PlayerTeams[0];
        Assert.NotEqual(playerTeam, turret.Team);

        var walker = scene.Walker!;
        var player = scene.PlayerUnit!;
        short start = player.Health;

        // The enemy turret's team word differs from the player's, so its bolts are not vetoed
        // (the todo 108 gate must be side-specific): the shot reaches the player through the same
        // AdvanceSoloFrame path. The turret holds its authored heading, so the walker is parked
        // on that firing line, ahead of the muzzle.
        for (int frame = 0; frame < 2500 && player.Health == start; frame++)
        {
            var muzzle = linked.ReferenceVertex;
            int fx = linked.TurretPose.W[6], fz = linked.TurretPose.W[8];
            (walker.X, walker.Y, walker.Z) = (muzzle.X + (fx * 0x4000 >> 16), muzzle.Y,
                muzzle.Z + (fz * 0x4000 >> 16));
            Frame(scene);
        }

        Assert.True(player.Health < start,
            $"no enemy turret shot reached the player (health={player.Health}, start={start})");
    }

    [ConftFact]
    public void TurretStopsFiringAfterItsTargetIsDestroyedAndReacquiresANewTarget()
    {
        var scene = CreateScene(OwnTurretRecord, 0x1900, 0x1901);
        var turret = SpawnTurret(scene, OwnTurretRecord);
        var linked = turret.LinkedTurret!;

        var enemy = SpawnEnemyTank(scene, 0x1900);
        int ex = turret.X + 0x8000, ez = turret.Z;
        var walker = scene.Walker!;
        // Off the firing line and near enough to keep the tank in the active table (8004DF28.c:142).
        (walker.X, walker.Y, walker.Z) = (turret.X + 0x4000, turret.Y, turret.Z + 0x4000);

        // Phase 1: the turret engages the enemy and its own bolts destroy the 150-health tank
        // through the scene's contact path (message 11 -> 8002AA1C.c:103), and the deferred
        // update retires it (8004CE04.c:59-60 -> 8004D958.c:59 clears the id).
        for (int frame = 0; frame < 3000 && enemy.RuntimeId != 0; frame++)
        {
            Pin(enemy, ex, turret.Y, ez);
            Frame(scene);
        }
        Assert.True(FiredCount(linked) > 0, "the turret never fired at the enemy");
        Assert.Equal(0, enemy.RuntimeId);
        Assert.True(enemy.Health < 0, "the enemy was not destroyed by the turret's bolts");
        Assert.True((enemy.Flags & LiveEntity.RetiredFlag) != 0);

        // Let the retirement settle and the target invalidation land (func_8004D958.c:59 id clear
        // trips the cached pair 80060238.c:236-238 and the candidate scan 8004E80C.c:115).
        for (int frame = 0; frame < 8; frame++)
        {
            Pin(enemy, ex, turret.Y, ez);
            Frame(scene);
        }
        int firedAfterKill = FiredCount(linked);

        // Phase 2: with the target destroyed, the turret must fall silent in the same engagement.
        for (int frame = 0; frame < 700; frame++)
        {
            Pin(enemy, ex, turret.Y, ez);
            Frame(scene);
        }
        Assert.Equal(firedAfterKill, FiredCount(linked));

        // Phase 3: a new enemy in range is acquired normally and fired at again.
        var enemy2 = SpawnEnemyTank(scene, 0x1901);
        bool reacquired = false;
        for (int frame = 0; frame < 2500 && !reacquired; frame++)
        {
            Pin(enemy, ex, turret.Y, ez);
            Pin(enemy2, ex, turret.Y, ez);
            Frame(scene);
            reacquired = FiredCount(linked) > firedAfterKill;
        }
        Assert.True(reacquired, "the turret never re-acquired the new enemy");
    }
}
