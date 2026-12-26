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
        var record = LoadTankRecord();
        return SpawnTank(scene, record with { Id = id, Team = 2 });
    }

    private static EntityRecord LoadTankRecord() =>
        MissionEntities.Parse(File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!)).First(r =>
            r.Container == EntityContainer.Csac && r.Id == TankBaseRecord);

    private static SpawnedCsacUnit SpawnTank(LevelScene scene, EntityRecord record)
    {
        var spawner = scene.CsacSpawner!;
        // InitialCount 0 disables the slot's timer spawns, so exactly one tank of this record
        // exists: the one TrySpawn returns.
        var parameters = new CsacSpawnerParameters(RespawnDelayRaw: -60, MaxConcurrent: 1, InitialFlags: 0, InitialCount: 0);
        return Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(record, parameters)!, 1));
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
    public void OwnTurretDirectShotHitsTheWalkerInItsLineOfFire()
    {
        var scene = CreateScene(OwnTurretRecord, 0x1900);
        var turret = SpawnTurret(scene, OwnTurretRecord);
        var linked = turret.LinkedTurret!;
        Assert.Equal(scene.Objectives!.Score.PlayerTeams[0], turret.Team);

        var enemy = SpawnEnemyTank(scene, 0x1900);
        var walker = scene.Walker!;
        var player = scene.PlayerUnit!;
        short start = player.Health;

        // Both CONFT turret teams use key 3 (type-2 direct shot). The shot's +0x24 lacks
        // 0x40, so it can damage the player through message 11 (gHandlePlayerHitMessage.c:83).
        // Put the walker in the path of a shot actually aimed at the enemy.
        for (int frame = 0; frame < 3000 && player.Health == start; frame++)
        {
            Pin(enemy, turret.X + 0x8000, turret.Y, turret.Z);
            var muzzle = linked.ReferenceVertex;
            (walker.X, walker.Y, walker.Z) = (muzzle.X + 0x400, muzzle.Y, muzzle.Z);
            Frame(scene);
        }

        Assert.True(FiredCount(linked) > 0, "the own turret never fired at the parked enemy");
        Assert.Equal(start - 100, player.Health);
        Assert.Equal(1, scene.EnemyFire!.HitsDelivered);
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

        // The opposing turret has the same shot flags. Park the walker on its authored
        // firing line ahead of the muzzle and expect the same message-11 damage.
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
    public void OwnArmyTankDirectShotUsesTheSamePlayerContactRule()
    {
        const int enemyId = 0x1900;
        var scene = CreateScene(TankBaseRecord, enemyId);
        var shooter = SpawnTank(scene, LoadTankRecord());
        var enemy = SpawnEnemyTank(scene, enemyId);
        Assert.Equal(scene.Objectives!.Score.PlayerTeams[0], shooter.Team);
        Assert.NotEqual(shooter.Team, enemy.Team);
        var slot = Assert.IsType<AttackSlot>(shooter.AttackSlot);
        short ammo = slot.AmmoGate20;

        var walker = scene.Walker!;
        var player = scene.PlayerUnit!;
        short start = player.Health;
        // The tank's slot fires late in this fixture: the map ray from the tank's obj+0x5C to the
        // parked enemy's obj+0x5C (gFindTargetEntity.c:157) is blocked for an enemy 0x8000 along +X,
        // so the slot only fires once the free-roaming Sky Captain drifts into view (target 287,
        // frame 2662, measured with the base production code). Since the pair test's part gate (todo 183) the
        // drone's own bolt is no longer consumed by the coarse gate alone on its way to the walker
        // and reaches the walker first (frame 2022, 25 damage), which ends the loop before the tank
        // fires. The parked enemy therefore stands 0x8000 along +Z, where the world's own probe
        // shows the ray clear at ground level (measured over eight directions and three ranges):
        // the tank holds that enemy from the start and fires at frame 121.
        int x = walker.X, y = walker.Y, z = walker.Z;
        for (int frame = 0; frame < 3000 && player.Health == start; frame++)
        {
            Pin(shooter, x, y, z);
            shooter.DirX = 0;
            shooter.DirZ = 0x10000;
            Pin(enemy, x, y, z + 0x8000);
            // In the line of fire and clear of the tank's hull: touching hulls cost both sides their
            // contact damage every frame (gTestEntityPairCollision.c:91-100).
            (walker.X, walker.Y, walker.Z) = (x, y, z + 0x3000);
            Frame(scene);
        }

        // The slot's cached target is the parked enemy (the view follows the unit's ticked
        // position, a few hundred units off the pin), not the drone or another candidate.
        var target = Assert.IsType<EnemyEntity>(slot.Target18);
        Assert.InRange(Math.Abs(target.PositionX - x) + Math.Abs(target.PositionZ - (z + 0x8000)), 0, 0x400);
        Assert.True(slot.AmmoGate20 < ammo, "the friendly tank never fired at the parked enemy");
        Assert.Equal(start - 50, player.Health);
        Assert.Equal(1, scene.EnemyFire!.HitsDelivered);
    }

    /// <summary>
    /// Runs the tank fixture of <see cref="OwnArmyTankDirectShotUsesTheSamePlayerContactRule"/> with
    /// the walker at (<paramref name="walkerDx"/>, +Z <paramref name="walkerDz"/>) from the tank and
    /// returns the frame the player's health first changed (-1 when it never did), the number of
    /// bolts whose position passed the coarse gate (gTestEntityPairCollision.c:45-94) against the
    /// walker's instance coordinate, and the shot count at the end.
    /// </summary>
    private static (int HitFrame, int CoarsePasses, int PartHits) RunTankFixture(int walkerDx, int walkerDz)
    {
        const int enemyId = 0x1900;
        var scene = CreateScene(TankBaseRecord, enemyId);
        var shooter = SpawnTank(scene, LoadTankRecord());
        var enemy = SpawnEnemyTank(scene, enemyId);
        var slot = Assert.IsType<AttackSlot>(shooter.AttackSlot);
        short ammo = slot.AmmoGate20;
        var walker = scene.Walker!;
        var player = scene.PlayerUnit!;
        short start = player.Health;
        var walkerModel = scene.Parts[0].Model;
        int x = walker.X, y = walker.Y, z = walker.Z;
        int coarsePasses = 0, partHits = 0, hitFrame = -1;
        for (int frame = 0; frame < 400 && hitFrame < 0 && enemy.Health >= 0; frame++)
        {
            Pin(shooter, x, y, z);
            shooter.DirX = 0;
            shooter.DirZ = 0x10000;
            Pin(enemy, x, y, z + 0x8000);
            (walker.X, walker.Y, walker.Z) = (x + walkerDx, y, z + walkerDz);
            Frame(scene);
            if (player.Health != start) hitFrame = frame;
            // The pair the scene hands LevelEnemyFire (CollisionCoord.FromModel: obj+0x5C through
            // obj+0x2C, frame-0 radius/height/width, the frame record of obj+0x70) against the
            // bolt's model box (LevelEnemyFire.AdvanceShots).
            var walkerCoord = CollisionCoord.FromModel(walker.X, walker.Y, walker.Z, walkerModel,
                walker.InstanceFrame, walker.Basis);
            foreach (var bolt in scene.EnemyFire!.ShotViews)
            {
                var boltModel = new MisFile(LevelSceneRetirementTests.FindMission()!).Models.First(m => m.Id == bolt.ModelId);
                var boltCoord = CollisionCoord.FromModel(bolt.X, bolt.Y, bolt.Z, boltModel, 0,
                    ShotMotion.FlightBasis(new[] { bolt.DirX, bolt.DirY, bolt.DirZ }));
                if (!EntityPairCollision.ReachesPartTest(walkerCoord, boltCoord)) continue;
                coarsePasses++;
                if (EntityPairCollision.PartHitMask(walkerCoord, boltCoord) != 0) partHits++;
            }
        }
        Assert.True(slot.AmmoGate20 < ammo, "the friendly tank never fired at the parked enemy");
        return (hitFrame, coarsePasses, partHits);
    }

    [ConftFact]
    public void OwnTankShotThatPassesTheCoarseGateBesideTheWalkerPartsLeavesThePlayerUntouched()
    {
        // The walker stands 0xBB8 beside the tank's firing line and 0x2000 ahead of it. The bolt's
        // ground distance to obj+0x5C is under the width slab (211 + 262) << 4 and its 3D distance
        // under the summed radii, so gTestEntityPairCollision.c:91-94 reaches gTestPartPairHit; the
        // bolt's model-12 box has no x/y extent (3DBB record {0, 0, 3, 0, 0, 262, 262, 262}) and
        // the walker's frame record spans +-132 in x ({0, 189, 16, 132, 189, 164, 283, 211}), so
        // the case-3 test (80061CAC.c:126-146) finds no overlapping pair and message 11 is not
        // exchanged (:98-100). A coarse-gate-only player branch (the previous port) damages here.
        var (hitFrame, coarsePasses, partHits) = RunTankFixture(walkerDx: 0xBB8, walkerDz: 0x2000);
        Assert.True(coarsePasses > 0, "no bolt reached the coarse gate against the walker's instance box");
        Assert.Equal(0, partHits);
        Assert.Equal(-1, hitFrame);
    }

    [ConftFact]
    public void OwnTankShotInsideAWalkerPartDamagesThePlayerOnTheRetailsFirstAcceptedFrame()
    {
        // The same fixture with the walker on the firing line, 0x2000 ahead of the tank (the
        // tank+0x2000 case of the todo 183 retail-binary probe, obj/todo183-player): the SLUS pair
        // chain (func_800623FC -> func_800620D8 -> func_80061CAC under qemu-mipsel) rejects the
        // bolt's frame-120 position and accepts its frame-121 position with part mask 0x80008000,
        // so the port's first contact is frame 121. The previous 0x400 shot box reached its coarse
        // gate only at frame 122. (The consuming bolt is retired on its contact frame, so the
        // in-flight survey of the fixture sees no bolt here; the hit frame is the assertion.)
        var (hitFrame, _, _) = RunTankFixture(walkerDx: 0, walkerDz: 0x2000);
        Assert.Equal(121, hitFrame);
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

        // The id cleared at retirement invalidates the slot pair on its next step
        // (gStepAttackScheduler.c:236-238). Count every subsequent frame.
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
