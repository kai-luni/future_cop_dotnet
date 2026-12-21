using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 83: the secondary effect column of every player shot (def + 0x1B,
/// <see cref="ShotDefinition.SecondaryColumn"/>). Retail spawns it through gSpawnTypeAtOwner
/// (func_800402DC) at spawn row 1 - owned by the spawned projectile when the spawner returned an
/// object, otherwise anchored to the firing arm record (gWeaponFireDispatch.c:287-297) - and every
/// beam spawns its muzzle and impact effects the same way (gBeamPartUpdate.c:424-437). The port
/// resolves the columns through the shared <see cref="EnemySpawnTable"/> (D_800A7040) and records
/// the spawns in <see cref="LevelWeapons.EffectSpawns"/>; the scene draws a marker per spawn.
/// </summary>
public sealed class PlayerSecondaryEffectTests
{
    private static string FindMission()
    {
        foreach (var candidate in new[]
                 {
                     "build/disc/files/PA/CONFT.MIS", "../../../../build/disc/files/PA/CONFT.MIS",
                     "../../../../../build/disc/files/PA/CONFT.MIS",
                 })
            if (File.Exists(candidate)) return candidate;
        throw new FileNotFoundException("build/disc/files/PA/CONFT.MIS");
    }

    private static (LevelScene Scene, LevelWeapons Weapons, IReadOnlyList<PlayerPart> Parts) Level()
    {
        string mis = FindMission();
        var scene = new LevelScene(mis);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var parts = PlayerAssembly.Build(scene.Actor, new MisFile(mis).Models, mainFrame: 0);
        return (scene, scene.Weapons!, parts);
    }

    /// <summary>
    /// Data coverage over the shipped PA missions: each mission's registry holds 30 weapon-def
    /// halves and 26 of them carry a non-zero secondary column (130 of 150 across the five
    /// missions, the todo's own count), and every one of those columns - plus every beam impact
    /// column def + 0x1A - resolves to a row-1 spawn record of kind 0x57..0x5E, so gSpawnTypeAtOwner
    /// (gSpawnTypeAtOwner.c:88-90) never takes its early return for them.
    /// </summary>
    [ConftTheory]
    [InlineData("CONFT.MIS")]
    [InlineData("HK.MIS")]
    [InlineData("JOKE.MIS")]
    [InlineData("OVMP.MIS")]
    [InlineData("SLIM.MIS")]
    public void EveryShippedSecondaryColumnResolvesInSpawnRow1(string mis)
    {
        string? disc = LevelTerrainTests.FindDisc();
        Assert.NotNull(disc);
        string path = Path.Combine(disc!, "PA", mis);
        Assert.True(File.Exists(path));
        var bytes = File.ReadAllBytes(path);
        var file = new MisFile(path);
        int halves = 0, nonZero = 0;
        foreach (var record in WeaponCatalog.LoadRegistry(file).Values)
        foreach (var half in new[] { record.HalfA, record.HalfB })
        {
            if (half is null) continue;
            halves++;
            if (half.SecondaryColumn == 0) continue;
            nonZero++;
            // gWeaponFireDispatch.c:290/:296 and gBeamPartUpdate.c:428/:437 all spawn at row 1.
            var rec = EnemySpawnTable.ResolveRecord(bytes, 1, (byte)half.SecondaryColumn);
            Assert.NotNull(rec);
            Assert.InRange(rec!.Kind, 0x57, 0x5E);
            if (half.Action is 0x0A or 0x0B or 0x0C or 0x0E && half.ObjWord0E != 0)
            {
                // Beam impact column s3->unk1A (def + 0x1A), spawned at gBeamPartUpdate.c:424-428.
                var impact = EnemySpawnTable.ResolveRecord(bytes, 1, (byte)half.ObjWord0E);
                Assert.NotNull(impact);
                Assert.InRange(impact!.Kind, 0x57, 0x5E);
            }
        }
        Assert.Equal(30, halves);
        Assert.Equal(26, nonZero);
    }

    /// <summary>
    /// gWeaponFireDispatch.c:287-297: firing a shipped projectile weapon with a non-zero def + 0x1B
    /// spawns the secondary object through gSpawnTypeAtOwner at row 1. The spawner returned the
    /// projectile (result != 0 - the port's <see cref="Shot"/> is that object), so the effect is
    /// owned by the shot and starts at its position. Removing the spawn fails this test.
    /// </summary>
    [ConftFact]
    public void FiringAShippedProjectileWeaponSpawnsItsSecondaryEffectOnTheShot()
    {
        var (scene, weapons, parts) = Level();
        // Boot loadout slot 1 = registry id 0x10, a projectile weapon with a non-zero column.
        var half = weapons.RecordOf(1)!.HalfA;
        Assert.False(half.Action is 0x0A or 0x0B or 0x0C or 0x0E);
        Assert.NotEqual(0, half.SecondaryColumn);

        weapons.Slots.Timers[1] = 0;
        Assert.Equal(1, weapons.TryFireSlot(scene.Walker!, parts, 1));

        var shot = Assert.Single(weapons.Shots);
        var spawn = Assert.Single(weapons.EffectSpawns);
        Assert.Equal((byte)half.SecondaryColumn, spawn.Column);
        Assert.Equal(1, spawn.Row);
        var expected = EnemySpawnTable.ResolveRecord(File.ReadAllBytes(FindMission()), 1,
            (byte)half.SecondaryColumn);
        Assert.NotNull(expected);
        Assert.Equal(expected!.Kind, spawn.Kind);
        Assert.Same(shot, spawn.AnchorShot);
        Assert.Equal((shot.X, shot.Y, shot.Z), (spawn.X, spawn.Y, spawn.Z));
        Assert.Equal(weapons.MuzzleSide, spawn.ArmSide);
        Assert.False(spawn.NearPlayer);
    }

    /// <summary>
    /// The shot-owned secondary follows its projectile and dies with it: the effect is removed once
    /// the anchored shot has left <see cref="LevelWeapons.Shots"/> (the age pass of
    /// <see cref="LevelWeapons.AdvanceBeams"/>).
    /// </summary>
    [ConftFact]
    public void TheShotOwnedSecondaryFollowsTheShotAndDiesWithIt()
    {
        var (scene, weapons, parts) = Level();
        weapons.Slots.Timers[1] = 0;
        Assert.Equal(1, weapons.TryFireSlot(scene.Walker!, parts, 1));
        var shot = Assert.Single(weapons.Shots);
        var spawn = Assert.Single(weapons.EffectSpawns);
        Assert.Same(shot, spawn.AnchorShot);

        int frames = 0;
        while (weapons.Shots.Count > 0 && frames < 5000)
        {
            weapons.AdvanceShots(1);
            weapons.AdvanceBeams();
            frames++;
        }
        Assert.Empty(weapons.Shots);
        Assert.Empty(weapons.EffectSpawns);
    }

    /// <summary>
    /// gBeamPartUpdate.c:424-437: a beam produces both effect spawns - the impact effect (column
    /// s3-&gt;unk1A at the far end, unk49 = 5, unk00 = 0x800) when the trace hit, and the muzzle
    /// effect (id = s3-&gt;unk1B for a non-0x0B beam, unk49 = 0x60, anchored to the firing arm
    /// instance). Type 0x0A emits no beam geometry at all (:408 stores s7 only), which todo 84
    /// asserts separately.
    /// </summary>
    [ConftFact]
    public void AType0x0ABeamFiresItsMuzzleAndImpactEffectsThroughRow1()
    {
        var (scene, weapons, parts) = Level();
        // Boot loadout slot 0 = registry id 0x00: action 0x0A, the most-fired weapon family.
        weapons.Equip(new byte[] { 0x00, 0x00, 0x00 });
        var half = weapons.RecordOf(0)!.HalfA;
        Assert.Equal(0x0A, half.Action);
        Assert.NotEqual(0, half.SecondaryColumn);
        Assert.NotEqual(0, half.ObjWord0E);

        var body = scene.Walker!;
        // Straight down: func_8006B23C:346's map trace clips the segment (fp = 1).
        body.AxisX = 0;
        body.AxisY = -0x10000;
        body.AxisZ = 0;
        weapons.Slots.Timers[0] = 0;
        Assert.Equal(1, weapons.TryFireSlot(body, parts, 0));
        var beam = Assert.Single(weapons.Beams);

        weapons.AdvanceBeams();
        Assert.True(beam.ClippedToGround);

        var muzzle = Assert.Single(weapons.EffectSpawns, e => e.LifetimeTicks == BeamGeometry.MuzzleEffectParam);
        Assert.Equal((byte)half.SecondaryColumn, muzzle.Column);
        Assert.Equal(beam.ArmSide, muzzle.ArmSide);
        Assert.Equal((beam.X, beam.Y, beam.Z), (muzzle.X, muzzle.Y, muzzle.Z));
        Assert.Equal(0, muzzle.ParamWord);

        var impact = Assert.Single(weapons.EffectSpawns, e => e.ParamWord == BeamGeometry.ImpactEffectFlag);
        Assert.Equal((byte)half.ObjWord0E, impact.Column);
        Assert.Equal(BeamGeometry.ImpactEffectParam, impact.LifetimeTicks);
        Assert.Equal((beam.End.X, beam.End.Y, beam.End.Z), (impact.X, impact.Y, impact.Z));

        Assert.Empty(weapons.BeamPrimitives);
    }

    /// <summary>
    /// Scene side of type 0x0A (re-derived from C for todo 313): a clipped type-0x0A laser shot
    /// spawns two row-1 effects: the muzzle column 0x14 is kind 0x5D (gCreateLightObject,
    /// gPrependSpawnNodeByKind.c:42 bucket 0, never drawn by gRunViewScenePasses.c:90-94; the port
    /// materializes its D_8009F784 node in <see cref="LevelWeapons.LightObjectNodes"/> and retires
    /// its stand-in cross) and the impact column 0x15 is kind 0x5E (gAllocPeriodicParticleEmitter,
    /// bucket 3, drawn by gDrawPointTileList / <see cref="LevelScene.PeriodicParticleTiles"/>).
    /// Neither draws a <see cref="LevelScene.WeaponEffectLines"/> debug cross, type 0x0A queues no
    /// ribbon/tracer geometry (<see cref="LevelScene.BeamQuadPrimitives"/> == 0), and the player
    /// draw path emits the <c>gEmitObjectBeamSegment</c> laser quad (<see cref="LevelScene.PlayerBeamSegmentQuads"/> == 1,
    /// gDrawGlowDiscEffect.c:316).
    /// </summary>
    [ConftFact]
    public void TheSceneDrawsWeaponEffectMarkersButNoBeamQuadsForType0x0A()
    {
        var (scene, weapons, parts) = Level();
        weapons.Equip(new byte[] { 0x00, 0x00, 0x00 });
        var body = scene.Walker!;
        body.AxisX = 0;
        body.AxisY = -0x10000;
        body.AxisZ = 0;
        weapons.Slots.Timers[0] = 0;
        Assert.Equal(1, weapons.TryFireSlot(body, parts, 0));
        weapons.AdvanceBeams();

        var muzzle = Assert.Single(weapons.EffectSpawns, e => e.Column == 0x14);
        Assert.Equal(LightObjectEffect.SpawnKind, muzzle.Kind);
        Assert.NotNull(muzzle.LightObject);
        Assert.NotEmpty(weapons.LightObjectNodes);

        var impact = Assert.Single(weapons.EffectSpawns, e => e.Column == 0x15);
        Assert.Equal(0x5E, impact.Kind);
        Assert.NotNull(impact.PeriodicEmitter);

        int bestLines = 0, bestQuads = 0, bestSegments = 0, bestTiles = 0;
        for (int yaw = 0; yaw < 360; yaw += 45)
        {
            scene.Render(new LevelCamera(yaw, 20.0, 0x1200));
            bestLines = Math.Max(bestLines, scene.WeaponEffectLines);
            bestQuads = Math.Max(bestQuads, scene.BeamQuadPrimitives);
            bestSegments = Math.Max(bestSegments, scene.PlayerBeamSegmentQuads);
            bestTiles = Math.Max(bestTiles, scene.PeriodicParticleTiles);
        }
        Assert.Equal(0, bestLines);
        Assert.Equal(0, bestQuads);
        Assert.Equal(1, bestSegments);
        Assert.True(bestTiles > 0, "kind-0x5E impact periodic emitter drew no point tiles");
    }

    /// <summary>The projectile secondary is visible at the muzzle in the rendered frame.</summary>
    [ConftFact]
    public void TheSceneDrawsTheProjectileSecondaryMarkerAtTheMuzzle()
    {
        var (scene, weapons, parts) = Level();
        weapons.Slots.Timers[1] = 0;
        Assert.Equal(1, weapons.TryFireSlot(scene.Walker!, parts, 1));
        Assert.NotEmpty(weapons.EffectSpawns);

        int best = 0;
        for (int yaw = 0; yaw < 360; yaw += 45)
        {
            scene.Render(new LevelCamera(yaw, 20.0, 0x1200));
            best = Math.Max(best, scene.WeaponEffectLines);
        }
        Assert.True(best > 0, "no projectile secondary marker was drawn");
    }
}
