using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The hit-reaction control lock: a kind-0x10 message-14 hit writes 600 to info+0x31A and spawns
/// column 0xCD (func_800584BC:79-80), the player update steps the word down by the frame delta
/// (func_800588D4:223-225) and only then the mask test of gUpdatePlayerFormAndMotion.c:254 reads
/// it, so the frame that brings the word to 0 is already unmasked.
/// </summary>
public sealed class HitReactionControlLockTests
{
    /// <summary>0x1040000 is what the trigger holds; the mask of :253-264 keeps 0x40000 of it.</summary>
    private const uint PadWord = 0x1040000;

    private static LevelScene CreateScene()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        return scene;
    }

    /// <summary>
    /// The player unit takes message 14 directly. No production-path shot can deliver a kind-0x10
    /// hit to the player: enemy fire reaches the player with message 11 only (LevelEnemyFire's
    /// DeliverPlayerHit, the gTestEntityPairCollision exchange of 800620D8.c:91-100), which
    /// func_800584BC:82-86 handles without touching +0x31A whatever the kind; message 14 is the
    /// player's own beam callback (func_8006B23C:196-201), which goes to the lock target or the
    /// entities the beam segment touches, never to the player; and the one CONFT definition with
    /// kind 0x10 (weapon 0x14 half 1, action 0x03) is a projectile, which never produces a
    /// message-14 hit. <see cref="EnemyShotOnTheProductionPathDoesNotArmTheLock"/> covers the
    /// reachable half.
    /// </summary>
    private static void LandKind10Hit(LevelScene scene, PlayerUnit player)
    {
        player.HandleMessage(14, scene.Entities!, new DirectHit(0, 0, 0x10, null));
        Assert.Equal(600, player.HitFlash31A);

        // func_800584BC:80 gSpawnTypeAtOwner(object, 0xCD, 0, 1, 0): row 1, column 0xCD, at the
        // unit's position, recorded once through the shared spawn path like the retirement debris.
        var spawn = Assert.Single(scene.ArmyAttackWorld!.TypeAtOwnerSpawns);
        Assert.Equal(0xCD, spawn.Column);
        Assert.Equal(0, spawn.OwnerRet);
        Assert.Equal(new[] { player.WorldX, player.WorldY, player.WorldZ }, spawn.Position);
        Assert.Equal(EnemySpawnTable.Resolve(File.ReadAllBytes(scene.MissionPath), 1, 0xCD)?.Kind ?? 0,
            spawn.Kind);
    }

    [ConftTheory]
    [InlineData(1, 74)]   // one substep: 8 ticks a frame, 600 -> 0 on frame 75
    [InlineData(2, 37)]   // two substeps: 16 ticks a frame, 600 -> -8 on frame 38
    public void Kind10HitMasksExactlyTheCountdownFramesAndTheFrameThatReachesZeroIsUnmasked(
        int steps, int maskedFrames)
    {
        var scene = CreateScene();
        var player = scene.PlayerUnit!;
        LandKind10Hit(scene, player);
        int ticks = steps * RetailClock.LocomotionTicks;

        var masked = new List<bool>();
        var flash = new List<short>();
        for (int frame = 0; frame < maskedFrames + 3; frame++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, steps, PadWord, AnalogPad.Digital);
            masked.Add(scene.ProcessedPadWord == 0x40000u);
            flash.Add(player.HitFlash31A);
        }

        // The C's count: frames k with 600 - k * ticks > 0, i.e. the word is still positive after
        // :223-225 stepped it. The frame that steps it to zero or below already reads unmasked.
        Assert.Equal(maskedFrames, masked.Count(m => m));
        Assert.Equal(Enumerable.Repeat(true, maskedFrames), masked.Take(maskedFrames));
        Assert.Equal(Enumerable.Repeat(false, 3), masked.Skip(maskedFrames));
        Assert.Equal(unchecked((short)(600 - ticks * maskedFrames)), flash[maskedFrames - 1]);
        Assert.True(flash[maskedFrames - 1] > 0, "the last masked frame still carries a positive word");
        // :223-225 only steps a positive word, so an overshoot stays negative for good, as in the C.
        Assert.Equal(unchecked((short)(600 - ticks * (maskedFrames + 1))), flash[maskedFrames]);
        Assert.True(flash[maskedFrames] <= 0, "the first unmasked frame stepped the word to zero or below");
        Assert.True(scene.Walker!.HitControlBlock <= 0);
        Assert.Equal(0x1040000u, scene.ProcessedPadWord);
    }

    [ConftFact]
    public void EnemyShotOnTheProductionPathDoesNotArmTheLock()
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var player = scene.PlayerUnit!;
        int playerTeam = scene.Objectives!.Score.PlayerTeams[0];

        // A type-5 unit whose descriptor (record +0x24) selects attack key 6 and the player's
        // class: a rapid type-2 direct shot (W0A = 0, W0C = 50), as in EnemyFireSceneTests.
        var record = MissionEntities.Parse(File.ReadAllBytes(mission)).First(r =>
            r.Type == 5 && r.Container == EntityContainer.Csac &&
            r.U8(0x24) == 6 && r.U8(0x29) == 4 && r.U16(0x2A) == playerTeam);
        var spawner = scene.CsacSpawner!;
        var shooter = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(record)!, 1));

        // gSpawnDirectShot.c:90-103 through the flight queue: a one-tick path that ends on the walker.
        var (x, y, z) = scene.MechWorld;
        var slot = Assert.IsType<AttackSlot>(shooter.AttackSlot);
        scene.ArmyAttackWorld!.DirectShots.Add(new DirectSpawnArgs(slot,
            new AttackDefinition { Type = 2, W0C = 50, W12 = 0x100 },
            x - 0x1000, y, z, 0x10000, 0, 0, 0, 2, 0, 0, 0, 0, null)
        {
            ShooterRecordId = shooter.RecordId,
            Kind = (byte)shooter.Team,
        });
        short health = player.Health;
        var world = scene.Entities!;
        world.CullActive(x, z);
        var fire = scene.EnemyFire!;
        fire.Sync(spawner.SpawnedUnits, x, y, z, playerTeam);
        fire.Tick(1, player, new CollisionCoord(x, y, z, 0x400, 0x400, 0x400), world);

        Assert.Equal(1, fire.HitsDelivered);
        Assert.Equal(health - 50, player.Health);
        // func_800584BC:82-86: message 11 never writes +0x31A nor spawns column 0xCD.
        Assert.Equal(0, player.HitFlash31A);
        Assert.Empty(scene.ArmyAttackWorld.TypeAtOwnerSpawns);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, PadWord, AnalogPad.Digital);
        Assert.Equal(0x1040000u, scene.ProcessedPadWord);
    }
}
