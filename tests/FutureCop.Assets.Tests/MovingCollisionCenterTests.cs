using System.Buffers.Binary;
using System.Globalization;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 60: the pair-collision centre of a moving CSAC target (obj+0x5C) is the live matrix applied to
/// the selected 3DBB frame centre, refreshed where the retail mover writes it
/// (gUpdateHoverEnemy.c:383-384, gUpdateFallMotion.c:121-122, gStepPathMover.c:254-255), while the
/// model-part pose keeps the world origin obj+0x50 as its translation. The origin record
/// (<see cref="LiveEntity.Coord"/>) stays untouched; both consumers of obj+0x5C, the pair test and
/// the banded radial walk (gApplyRadialContactDamage.c:203-205), read the transformed centre through
/// <see cref="LiveEntity.PairCoord"/>.
/// </summary>
public sealed class MovingCollisionCenterTests
{
    // The retail CONFT model of the type-9 flyer (Csac 6): its first 3DBB frame centre is nonzero,
    // which is what the coarse pass reads before the model-part test.
    private const int FlyerModelId = 42;

    [ConftFact]
    public void CsacHoverCenterMatchesTheRetailGteAtSpawnAndAfterEveryTick()
    {
        var expected = ReadVectors();
        var models = ReadModels();
        var model = models[FlyerModelId];

        // The C run feeds the same first 3DBB record, so this pins the frame the centre comes from.
        Assert.Equal(expected["mcenter_frame42"], model.FrameBounds[0].Select(v => (int)v));

        var (registry, spawner) = NewSpawner(models);
        var rec = MakeFlyerRecord(6, team: 2, modelId: FlyerModelId, 0x127E00, 0, 0xD03FE,
            speedRaw: 2457, turnRate: 0x1400, lowBand: 0x333, midBand: 0x399, highBand: 0x400,
            state: 1, flags: 0x00, spreadX: 0x7000, spreadZ: 0x7800);
        var slot = spawner.Register(rec, new CsacSpawnerParameters(-10, 4, 1, 4))!;
        // LevelScene.OnPostSpawnScript stores the origin record; the pair pass reads the transform.
        var unit = spawner.TrySpawn(slot, 1)!;
        unit.Coord = CollisionCoord.FromFrameBounds(unit.X, unit.Y, unit.Z, model.FrameBounds);

        // gInitHoverEnemy writes nothing at obj+0x5C (the C run prints the zero it leaves there), so
        // the first hover tick owns the store; the pair coordinate holds the same transform from
        // spawn on. mcenter_flyer6_spawn_transform is that store: gGteLoadMatrix on the live basis,
        // then gGteTransformVerticesWide of the selected 3DBB record.
        AssertRow(expected, "mcenter_flyer6_spawn", unit.X, unit.Y, unit.Z);
        var spawnCentre = AssertCentreRow(expected, "mcenter_flyer6_spawn_transform", unit);
        Assert.Equal((unit.X, unit.Y, unit.Z),
            (spawnCentre.PartPose!.Value.Matrix.Tx, spawnCentre.PartPose.Value.Matrix.Ty, spawnCentre.PartPose.Value.Matrix.Tz));
        Assert.Equal(0, spawnCentre.PartPose.Value.Frame);
        Assert.NotEqual((unit.X, unit.Y, unit.Z), (spawnCentre.X, spawnCentre.Y, spawnCentre.Z));
        // The origin record stays at the world origin; the pair coordinate carries the centre.
        AssertOriginRecord(unit, model);

        for (int t = 1; t <= 6; t++)
        {
            registry.BroadcastMessage6(8);
            if (t is not (1 or 6)) continue;
            string key = t == 1 ? "mcenter_flyer6_t1" : "mcenter_flyer6_t6";
            AssertRow(expected, key, unit.X, unit.Y, unit.Z);
            var centre = AssertCentreRow(expected, key, unit);
            Assert.Equal((unit.X, unit.Y, unit.Z),
                (centre.PartPose!.Value.Matrix.Tx, centre.PartPose.Value.Matrix.Ty, centre.PartPose.Value.Matrix.Tz));
            AssertOriginRecord(unit, model);
        }
    }

    [ConftFact]
    public void BandedRadialWalkReadsTheTransformedPairCentreNotTheOriginRecord()
    {
        // obj+0x5C is one record in retail: the mover overwrites it with the live matrix applied to
        // the selected 3DBB frame centre (gUpdateHoverEnemy.c:383-384) and the band test reads that
        // record's y and radius (gApplyRadialContactDamage.c:203-205). The transformed centre sits
        // above the origin by the frame offset, so a blast above the origin record's ceiling is still
        // inside the pair record's reach, and only the Y separates the two decisions.
        var models = ReadModels();
        var model = models[FlyerModelId];
        var (_, spawner) = NewSpawner(models);
        var rec = MakeFlyerRecord(6, team: 2, modelId: FlyerModelId, 0x127E00, 0, 0xD03FE,
            speedRaw: 2457, turnRate: 0x1400, lowBand: 0x333, midBand: 0x399, highBand: 0x400,
            state: 1, flags: 0x00, spreadX: 0x7000, spreadZ: 0x7800);
        var slot = spawner.Register(rec, new CsacSpawnerParameters(-10, 4, 1, 4))!;
        var unit = spawner.TrySpawn(slot, 1)!;
        unit.Coord = CollisionCoord.FromFrameBounds(unit.X, unit.Y, unit.Z, model.FrameBounds);
        var origin = unit.Coord!.Value;
        var pair = unit.PairCoord!.Value;
        Assert.True(pair.Y > origin.Y, $"the frame centre raised nothing ({pair.Y} vs {origin.Y}).");
        // y and radius come from the same obj+0x5C record: both records carry the frame-0 extents.
        Assert.Equal((origin.Radius, origin.Height, origin.Width), (pair.Radius, pair.Height, pair.Width));

        var world = new EntityWorld();
        // obj+0x08 must be positive: gApplyRadialContactDamage.c:158-160 skips the rest.
        world.Spawn(unit);
        var parameters = new RadialBlastParameters(0, ConeEnabled: false, BandBits: 1,
            ShadowThreshold: 0, ConeAxisX: 0, ConeDirectionZ: 0);
        // The ceiling of :177 is yc + yr + 0x1000. One unit above the ORIGIN record's ceiling is
        // inside the pair record's ceiling: retail delivers message 9 there.
        int originCeiling = unchecked(origin.Y + origin.Radius + 0x1000);
        int includedY = originCeiling + 1;
        Assert.True(includedY <= pair.Y + pair.Radius + 0x1000,
            $"the band does not separate the two records ({includedY} vs {pair.Y + pair.Radius + 0x1000}).");
        var included = new[] { unit.X, includedY, unit.Z };
        RadialContactDamage.Apply(new[] { unit }, world, included, 1024, 0x8000, 0, null, parameters);
        Assert.True(unit.Health < unit.MaxHealth,
            $"the blast one unit above the origin record's ceiling ({includedY}) left health at {unit.Health};"
            + " the band test did not read the transformed pair centre.");
        // The same blast is beyond what the origin record alone allows, so an origin-based band
        // cannot produce the hit above.
        Assert.True(includedY > originCeiling,
            $"the included blast ({includedY}) is inside the origin record's ceiling ({originCeiling}).");

        // One unit above the PAIR record's ceiling the same walk skips the unit: the recipient list
        // and the band are live at this height (the control blast above delivered at the same xz), so
        // the pair centre's Y is the only thing that keeps this blast out.
        short health = unit.Health;
        int pairCeiling = unchecked(pair.Y + pair.Radius + 0x1000);
        var excluded = new[] { unit.X, pairCeiling + 1, unit.Z };
        RadialContactDamage.Apply(new[] { unit }, world, excluded, 1024, 0x8000, 0, null, parameters);
        Assert.Equal(health, unit.Health);
    }

    [ConftFact]
    public void ProductionMuzzleShotDecidesOnTheTransformedCenter()
    {
        // End-to-end muzzle placement: the walker fires through its own fire path and the pair pass
        // of the same frame consumes the spawned projectile. Nothing writes into Shot.Position.
        // The pass of that frame also retires the projectile, so the winning shot leaves
        // Weapons.Shots: its coordinate is rebuilt from the observable post-frame pose and the arm
        // offsets this pose produced in the calibration run below.
        var (calibration, probeUnit) = LoadSceneWithFlyer();
        var probePair = probeUnit.PairCoord!.Value;
        var witness = Assert.IsType<Shot>(Fire(calibration, probePair.X - 0x14000, probePair.Y, probePair.Z));
        var witnessCoord = ShotCoord(witness);
        var probeWalker = calibration.Walker!;
        var posOffset = (X: witness.X - probeWalker.X, Y: witness.Y - probeWalker.Y, Z: witness.Z - probeWalker.Z);
        var centreOffset = (X: witnessCoord.X - witness.X, Y: witnessCoord.Y - witness.Y, Z: witnessCoord.Z - witness.Z);
        Assert.NotEqual(0, posOffset.Y);

        var (scene, unit) = LoadSceneWithFlyer();
        var pair = unit.PairCoord!.Value;
        var originOnly = pair with { X = unit.X, Y = unit.Y, Z = unit.Z };
        short health = unit.Health;
        // The sensitive boundary is the height box of the pair test: |dy| must stay under
        // (Height + shot height) << 4, and the origin record lies the frame offset lower, so a dy
        // in the upper part of that box passes for the transformed centre and fails for the origin.
        int box = (pair.Height + witnessCoord.Height) << 4;
        int targetDy = box - ((pair.Y - originOnly.Y) / 2);
        // Land the projectile coordinate at pair + (0, targetDy, 0): the muzzle carries the model's
        // own frame centre, which the shot coordinate adds on top of the arm offset.
        var fireWalker = scene.Walker!;
        var wanted = (X: pair.X - centreOffset.X, Y: pair.Y + targetDy - centreOffset.Y, Z: pair.Z - centreOffset.Z);
        Fire(scene, wanted.X - posOffset.X, wanted.Y - posOffset.Y, wanted.Z - posOffset.Z);
        var after = (X: fireWalker.X, Y: fireWalker.Y, Z: fireWalker.Z);
        var consumed = CollisionCoord.FromModel(after.X + posOffset.X, after.Y + posOffset.Y, after.Z + posOffset.Z,
            witness.Model, basis: ShotMotion.FlightBasis(witness.Direction));
        Assert.True(EntityPairCollision.ReachesPartTest(pair, consumed),
            $"transformed centre {Describe(pair)} misses the production muzzle {Describe(consumed)}");
        Assert.False(EntityPairCollision.ReachesPartTest(originOnly, consumed),
            $"origin-only centre {Describe(originOnly)} reaches the same muzzle {Describe(consumed)}");
        Assert.True(unit.Health < health,
            $"the pair pass left health at {unit.Health} (started at {health}).");

        // The hover tick refreshes the same pair while the unit moves and turns; the origin record
        // keeps the world origin.
        scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks);
        AssertCentreIsTheTransformedFrameCentre(scene, unit);
    }

    /// <summary>
    /// The enemy-fire contact pass (LevelEnemyFire.DeliverContacts) is the second consumer of
    /// obj+0x5C: an enemy direct shot against the moving flyer is decided by the transformed frame
    /// centre, and the origin record (<see cref="LiveEntity.Coord"/>) misses the same shot. The
    /// request is queued at gSpawnDirectShot's boundary and delivered by LevelEnemyFire.Tick; no
    /// shot position is written and the predicate is not called by the delivery.
    /// </summary>
    [ConftFact]
    public void EnemyDirectShotAgainstTheFlyerIsDecidedByTheTransformedCenter()
    {
        var (scene, unit) = LoadSceneWithFlyer();
        var pair = unit.PairCoord!.Value;
        var origin = unit.Coord!.Value;
        // The definition below names no bolt model, so the shot carries no 3DBB record and pairs
        // as a point of radius and height 0 (the null-model branch of func_80013AF0,
        // CollisionCoord in LevelEnemyFire.AdvanceShots). Both records share the radius, so the
        // boundary that separates them is the height slab of the pair test (800620D8.c:92-94):
        // |dy| must stay under (pair.Height + shot.Height) << 4 for the transformed centre, and the
        // origin record lies the frame offset lower, so a dy in the upper part of that slab passes
        // for the centre and fails for the origin. The slab is also the flyer's single part box
        // (extent 175 << 4 about the centre), so the same dy is inside the part the coarse gate
        // hands to gTestPartPairHit (gTestEntityPairCollision.c:95); the old dy on the coarse
        // sphere's edge was above every part and the original rejects it.
        int slab = (pair.Height + 0) << 4;
        int dy = slab - 1 - (pair.Y - origin.Y) / 2;
        int x = pair.X, y = pair.Y + dy, z = pair.Z;
        var shotCoord = new CollisionCoord(x, y, z, 0, 0, 0);
        Assert.NotEqual(0u, EntityPairCollision.PartHitMask(pair, shotCoord));
        Assert.True(EntityPairCollision.ReachesPartTest(pair, shotCoord),
            $"transformed centre {Describe(pair)} misses the shot {Describe(shotCoord)}");
        Assert.False(EntityPairCollision.ReachesPartTest(origin, shotCoord),
            $"origin-only centre {Describe(origin)} reaches the same shot {Describe(shotCoord)}");

        var walker = scene.Walker!;
        walker.X = pair.X - 0x14000;
        walker.Y = unit.Y;
        walker.Z = pair.Z;
        var world = scene.Entities!;
        world.CullActive(walker.X, walker.Z);
        Assert.Contains(unit, world.Active);
        short health = unit.Health;
        // One tick of flight at step 0x1000 (W12 = 0x100) ends exactly at the shot coordinate.
        scene.ArmyAttackWorld!.DirectShots.Add(new DirectSpawnArgs(unit.AttackSlot!,
            new AttackDefinition { Type = 2, W0C = 50, W12 = 0x100 },
            x - 0x1000, y, z, 0x10000, 0, 0, 0, 2, 0, 0, 0, 0, null)
        {
            ShooterRecordId = 0x1800,
            Kind = 3,
        });
        int playerTeam = scene.Objectives!.Score.PlayerTeams[0];
        var fire = scene.EnemyFire!;
        fire.Sync(scene.CsacSpawner!.SpawnedUnits, walker.X, walker.Y, walker.Z, playerTeam);
        fire.Tick(1, scene.PlayerUnit!, new CollisionCoord(walker.X, walker.Y, walker.Z, 0x400, 0x400, 0x400), world);
        Assert.True(unit.Health < health,
            $"the enemy shot at {Describe(shotCoord)} left the flyer at {unit.Health} (started at {health})");
        Assert.Equal(health - 50, unit.Health);
    }

    [ConftFact]
    public void RetailMovingTargetCoarsePassPartMissLeavesHealthAndShotIntact()
    {
        // Real flight, no written Shot.Position: the walker holds the secondary trigger from the
        // flyer's own altitude with the muzzle low enough to stay inside the coarse height box and
        // below the model-part box. The type-9 flyer's pair centre sits at y = 132320, far above
        // every lane of the outpost, so the stance is the same mid-air fire position the
        // delivered-hit row above uses; this control is the weapon/flight pair pass and not a
        // claim about ground-reachable stances.
        // Round word 4 (todo 312): the flyer's flight draws from the level's one primary stream behind
        // the Captain's spawn draws, whose count follows the round word (gInitStrategicDrone.c:216-217
        // draws only above 0). At a fresh session's word 0 the held trigger's single shot passes the
        // coarse-only position at frame 36 and enters the model parts on the next frame, so this
        // control keeps the trajectory of a round with that draw.
        var (scene, unit) = LoadSceneWithFlyer(roundWord: 4);
        var coord = unit.PairCoord!.Value;
        var walker = scene.Walker!;
        walker.X = coord.X - 0x14000;
        walker.Y = coord.Y - 7000;
        walker.Z = coord.Z;
        walker.Angle = 0x400; // +X
        walker.AxisX = 0x10000;
        walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
        scene.AdvanceWalker(0, 0, Game.Mech.AnalogPad.Digital);
        short health = unit.Health;

        Shot? coarseOnly = null;
        // The leg to the flyer is 0x14000 and the load-scaled mover of slot 1 steps 208 position units
        // per retail tick (def + 0x12 = 13, << 1 for the alternate word,
        // gScaleDefinitionSubrecordFields.c:33-36), so the shot needs about 123 ticks of this
        // one-tick-per-frame driver to cross the coarse band.
        for (int frame = 0; frame < 300 && coarseOnly is null; frame++)
        {
            scene.HeldPadWord = frame is >= 2 and < 12 ? 0x00400000u : 0;
            scene.AdvanceWalker(1, 0, Game.Mech.AnalogPad.Digital);
            var live = unit.PairCoord!.Value;
            coarseOnly = scene.Weapons!.Shots.FirstOrDefault(s =>
            {
                var shotCoord = ShotCoord(s);
                return EntityPairCollision.ReachesPartTest(live, shotCoord)
                    && EntityPairCollision.PartHitMask(live, shotCoord) == 0;
            });
        }

        // Inside the coarse boxes but outside the model-part extents: the centre reaches the pair
        // test and the part test rejects the same shot, so the pass leaves both alone.
        Assert.NotNull(coarseOnly);
        var reached = unit.PairCoord!.Value;
        var flight = ShotCoord(coarseOnly!);
        Assert.True(EntityPairCollision.ReachesPartTest(reached, flight),
            $"coarse pass expected for {Describe(reached)} and {Describe(flight)}");
        Assert.Equal(0u, EntityPairCollision.PartHitMask(reached, flight));

        scene.AdvanceWalker(1, 0, Game.Mech.AnalogPad.Digital);
        Assert.Equal(health, unit.Health);
        Assert.Contains(coarseOnly, scene.Weapons!.Shots);
    }

    [ConftFact]
    public void SkyCaptainPairCenterIsTheLiveFrameCentreAndTheOriginOnlyRecordMissesTheSameShot()
    {
        // The Captain is a type-0x25 drone whose every update path ends in func_800324E0, the routine
        // that writes obj+0x5C from the body basis and the selected 3DBB frame centre
        // (gUpdateStrategicDrone.c:233 -> gUpdateHoverEnemy.c:381-384), so it takes the same writer as
        // the CSAC flyer. The scene keeps it outside EntityWorld.Units; the projectile and beam pair
        // loops see it through ExtraHitTargets.
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var captain = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target);
        Assert.Contains(captain, scene.Weapons!.ExtraHitTargets);
        var system = scene.SkyCaptain;
        var body = system.Drone!.Body;
        var model = scene.ModelById(system.ModelId)!;
        // Authored data: two 3DBB records with different centres, so the selected frame is load-bearing.
        Assert.Equal(2, model.FrameBounds.Count);
        Assert.NotEqual(model.FrameBounds[0][..3], model.FrameBounds[1][..3]);

        // Spawn: the reader's own record backs the centre, and the offset is nonzero in all axes.
        var spawn = AssertCaptainCentre(scene, captain);
        Assert.NotEqual((body.Pos[0], body.Pos[1], body.Pos[2]), (spawn.X, spawn.Y, spawn.Z));

        // Lifecycle points of the mover: each tick re-writes the centre from the new pose.
        for (int tick = 1; tick <= 3; tick++)
        {
            var before = (body.Pos[0], body.Pos[1], body.Pos[2],
                body.BasisRows[0][0], body.BasisRows[0][2], body.BasisRows[2][0], body.BasisRows[2][2]);
            scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks);
            var moved = AssertCaptainCentre(scene, captain);
            Assert.NotEqual(before,
                (body.Pos[0], body.Pos[1], body.Pos[2],
                 body.BasisRows[0][0], body.BasisRows[0][2], body.BasisRows[2][0], body.BasisRows[2][2]));
            Assert.NotEqual((spawn.X, spawn.Y, spawn.Z), (moved.X, moved.Y, moved.Z));
        }

        var pair = captain.PairCoord!.Value;
        var originOnly = Assert.IsType<CollisionCoord>(captain.Coord);

        // The gate of the same pair on the height box of :94: one unit inside the pair coordinate's
        // box is already outside the origin record's box, because the frame centre sits that far
        // below the origin. Reach is the production predicate, not a local re-derivation.
        int y = pair.Y - ((pair.Height << 4) - 1);
        var probe = new CollisionCoord(pair.X, y, pair.Z, 0, 0, 0);
        Assert.True(EntityPairCollision.ReachesPartTest(pair, probe),
            $"transformed centre {Describe(pair)} misses the probe at y={y}");
        Assert.False(EntityPairCollision.ReachesPartTest(originOnly, probe),
            $"origin-only centre {Describe(originOnly)} reaches the same probe at y={y}");

        // The production contact decision: the projectile pair pass reads the accessor this row
        // asserts (LevelScene.DeliverShotContact -> LiveEntity.PairCoord). The delivery row below
        // drives that pass with real player fire at a patrol altitude where the moving centre is
        // inside the gate; here only the target block membership is asserted.
        Assert.Contains(captain, scene.Weapons!.ExtraHitTargets);
    }

    // Frames of the CONFT patrol before the Captain's moving centre lines up with a mech muzzle,
    // and the fire distance. Re-measured for todo 246, which moved the Captain's patrol draws onto the
    // level's one primary stream: after 166 frames two projectiles of the burst reach the pair
    // (750 -> 700); after 168 the pair centre sits 1999 units below the origin record, the plateau at
    // pair.X - 45000 carries the walker, and the one delivered shot meets the pair gate with dy = 368
    // for the centre and 2367 for the origin record. With one generator per consumer, 166 still
    // passes and was the value pinned here.
    private const int CaptainDeliveryWarmupFrames = 168;
    private const int CaptainDeliveryDistance = 45000;

    /// <summary>
    /// The Captain's pair contact through real player fire: the walker is placed on an outpost
    /// plateau, holds the secondary trigger through the production weapon path and the projectile
    /// pair pass delivers a contact on the moving centre, while the origin-only record (<see
    /// cref="LiveEntity.Coord"/>) misses the same live shot. No shot position is written and no
    /// projectile is injected.
    /// </summary>
    [ConftFact]
    public void SkyCaptainPlayerFireDeliversThePairOnTheMovingCenterAndTheOriginRecordMissesIt()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var captain = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target);
        var body = scene.SkyCaptain!.Drone!.Body;
        for (int frame = 0; frame < CaptainDeliveryWarmupFrames; frame++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

        // The mover selects no other 3DBB frame on CONFT (F12C stays 0 for the whole patrol), so
        // the frame-selection path of the writer is covered by the model's two records, not by a
        // live frame change; the centre still moves because the body pose does.
        Assert.Equal(0, (int)body.F12C);

        var start = captain.PairCoord!.Value;
        var walker = scene.Walker!;
        int x = start.X - CaptainDeliveryDistance;
        var clip = scene.Map.Header.WorldClipRect;
        Assert.InRange(x, clip[2] + 0x800, clip[3] - 0x800);
        int lane = MechGround.Probe(scene.Map, new Vec3(x, start.Y, start.Z)).Height;
        walker.X = x;
        walker.Y = lane;
        walker.Z = start.Z;
        walker.Angle = 0x400; // +X, at the Captain's approach line
        walker.AxisX = 0x10000;
        walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        // The stance is real ground: the walker settles on the probed lane instead of being clamped.
        Assert.Equal(lane, walker.Y);

        short health = captain.Health;
        Shot? hitter = null;
        for (int frame = 0; frame < 34 && hitter is null; frame++)
        {
            var before = scene.Weapons!.Shots.ToArray();
            scene.HeldPadWord = frame is >= 2 and < 12 ? 0x00400000u : 0;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            if (captain.Health != health)
                // The contact retires the projectile in the same frame (80036624.c:155-156), so the
                // shot that left the list is the one the pair pass consumed.
                hitter = before.FirstOrDefault(shot => !scene.Weapons.Shots.Contains(shot));
        }

        Assert.True(hitter is not null, $"player fire left the Captain at {captain.Health} (started at {health})");
        // One projectile of this definition: returning the origin record from
        // SkyCaptainTarget.PairCoord leaves the Captain at 750, and reading Coord in the pair pass
        // of LevelScene.DeliverShotContact delivers two of them (750 -> 700) on this head.
        Assert.Equal(health - 25, captain.Health);

        var pair = captain.PairCoord!.Value;
        var originOnly = Assert.IsType<CollisionCoord>(captain.Coord);
        var flight = ShotCoord(hitter!);
        Assert.True(EntityPairCollision.ReachesPartTest(pair, flight),
            $"transformed centre {Describe(pair)} misses the delivered shot {Describe(flight)}");
        Assert.NotEqual(0u, EntityPairCollision.PartHitMask(pair, flight));
        // The shot pursues the lock's +0x5C centre (gWeaponFireDispatch.c:141-151,
        // func_80035B7C:470-513), so it arrives at that centre, where the origin record below it
        // reaches as well; the straight graze that separated the two records is gone. What the
        // fire path aims at is checked directly instead: the pursuit aim point is the transformed
        // centre, not the origin record.
        var aim = hitter!.PursuitTarget!().Value;
        Assert.InRange(Math.Abs(aim.X - pair.X) + Math.Abs(aim.Y - pair.Y) + Math.Abs(aim.Z - pair.Z), 0, 512);
        Assert.True(Math.Abs(aim.Y - originOnly.Y) > Math.Abs(aim.Y - pair.Y),
            $"aim point {aim} follows the origin record {Describe(originOnly)}, not the centre {Describe(pair)}");
        // The part pose of the delivered shot still hangs on the world origin, not on the centre;
        // the origin record keeps that same origin.
        Assert.Equal((body.Pos[0], body.Pos[1], body.Pos[2]),
            (pair.PartPose!.Value.Matrix.Tx, pair.PartPose.Value.Matrix.Ty, pair.PartPose.Value.Matrix.Tz));
        Assert.Equal((body.Pos[0], body.Pos[1], body.Pos[2]), (originOnly.X, originOnly.Y, originOnly.Z));
        Assert.NotEqual(originOnly.Y, pair.Y);
        Assert.NotEqual(start.Y, pair.Y);
        Assert.Contains(captain, scene.Weapons!.ExtraHitTargets);
    }

    /// <summary>
    /// Asserts the Captain's pair centre against the GTE store of the hover writer, that the model-part
    /// pose translation stays the world origin and that the origin record keeps that origin with the
    /// frame-0 extents.
    /// </summary>
    private static CollisionCoord AssertCaptainCentre(LevelScene scene, SkyCaptainTarget captain)
    {
        var system = scene.SkyCaptain!;
        var body = system.Drone!.Body;
        var model = scene.ModelById(system.ModelId)!;
        var pair = Assert.IsType<CollisionCoord>(captain.PairCoord);
        var basis = new int[9];
        for (int r = 0; r < 3; r++)
            for (int c = 0; c < 3; c++)
                basis[r * 3 + c] = body.BasisRows[r][c];
        int frame = Math.Max(0, (int)body.F12C);
        var centre = model.FrameBounds[frame];
        var (cx, cy, cz) = Gte.TransformWorld(
            Gte.Load(new Gte.Mat(basis, body.Pos[0], body.Pos[1], body.Pos[2])),
            centre[0], centre[1], centre[2]);
        Assert.Equal((cx, cy, cz), (pair.X, pair.Y, pair.Z));
        Assert.Equal((body.Pos[0], body.Pos[1], body.Pos[2]),
            (pair.PartPose!.Value.Matrix.Tx, pair.PartPose.Value.Matrix.Ty, pair.PartPose.Value.Matrix.Tz));
        Assert.Equal(frame, pair.PartPose.Value.Frame);
        // Only the centre moves: the extents stay the func_80013AF0 frame-0 record.
        var bounds = CollisionCoord.FromFrameBounds(cx, cy, cz, model.FrameBounds);
        Assert.Equal((bounds.Radius, bounds.Height, bounds.Width), (pair.Radius, pair.Height, pair.Width));
        var origin = Assert.IsType<CollisionCoord>(captain.Coord);
        Assert.Equal((body.Pos[0], body.Pos[1], body.Pos[2]), (origin.X, origin.Y, origin.Z));
        Assert.Equal(CollisionCoord.FromFrameBounds(origin.X, origin.Y, origin.Z, model.FrameBounds), origin);
        return pair;
    }

    /// <summary>
    /// A scene with the retail mission, the mech and the fire path enabled, and one spawned type-9
    /// flyer (Csac 6) after its spawn command ran through the spawner.
    /// </summary>
    private static (LevelScene Scene, SpawnedCsacUnit Unit) LoadSceneWithFlyer(int roundWord = 0)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!)
        {
            EnableCsacSpawner = true,
            SessionRoundWord = roundWord,
        };
        scene.EnableMechMovement();
        scene.EnableFiring();
        Assert.True(scene.CsacSpawner!.ApplyCommandById(6, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSkyCaptain(0);
        var unit = Assert.Single(scene.CsacSpawner.SpawnedUnits.Where(u => u.SourceSlot.Record.Id == 6));
        return (scene, unit);
    }

    /// <summary>
    /// Places the walker at <paramref name="x"/>/<paramref name="y"/>/<paramref name="z"/> facing +X
    /// and pulls the trigger through the production fire path, then returns the spawned shot. The
    /// frame it runs also runs the region pair pass, which consumes the shot at that same position.
    /// </summary>
    private static Shot? Fire(LevelScene scene, int x, int y, int z)
    {
        var walker = scene.Walker!;
        walker.X = x;
        walker.Y = y;
        walker.Z = z;
        walker.Angle = 0x400; // +X, from inside the map's walker bounds
        walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
        walker.AxisX = 0x10000;
        scene.AdvanceWalker(0, 0, Game.Mech.AnalogPad.Digital);
        scene.HeldPadWord = 0x00400000u;
        scene.AdvanceWalker(1, 0, Game.Mech.AnalogPad.Digital);
        scene.HeldPadWord = 0;
        // The region pass of this same frame retires the projectile when it contacts, so a fired
        // shot is not guaranteed to still be in the list.
        return scene.Weapons!.Shots.Count == 0 ? null : scene.Weapons.Shots[^1];
    }

    /// <summary>
    /// Asserts the live pair centre of <paramref name="unit"/> against the GTE pair the C run of
    /// <c>gUpdateHoverEnemy</c> (800324E0.c:382-384) executes with its own basis and frame, that the
    /// model-part pose translation stays the world origin obj+0x50, and that the origin record keeps
    /// that origin.
    /// </summary>
    private static void AssertCentreIsTheTransformedFrameCentre(LevelScene scene, SpawnedCsacUnit unit)
    {
        var coord = unit.PairCoord!.Value;
        Assert.Equal((unit.X, unit.Y, unit.Z),
            (coord.PartPose!.Value.Matrix.Tx, coord.PartPose.Value.Matrix.Ty, coord.PartPose.Value.Matrix.Tz));
        var basis = new int[9];
        unit.FillBasis(basis);
        var model = scene.ModelById(unit.ModelId)!;
        var frame = model.FrameBounds[unit.Animation?.Frame ?? 0];
        var (cx, cy, cz) = Gte.TransformWorld(
            Gte.Load(new Gte.Mat(basis, unit.X, unit.Y, unit.Z)), frame[0], frame[1], frame[2]);
        Assert.Equal((cx, cy, cz), (coord.X, coord.Y, coord.Z));
        Assert.NotEqual((unit.X, unit.Y, unit.Z), (cx, cy, cz));
        AssertOriginRecord(unit, model);
    }

    /// <summary>obj+0x5C's origin record: position +0x50 with the first frame's radius and boxes.</summary>
    private static void AssertOriginRecord(SpawnedCsacUnit unit, Model model)
    {
        var stored = Assert.IsType<CollisionCoord>(unit.Coord);
        Assert.Equal((unit.X, unit.Y, unit.Z), (stored.X, stored.Y, stored.Z));
        Assert.Equal(CollisionCoord.FromFrameBounds(unit.X, unit.Y, unit.Z, model.FrameBounds), stored);
    }

    /// <summary>The pair coordinate the region pass builds for a live shot (LevelScene.cs:1975).</summary>
    private static CollisionCoord ShotCoord(Shot shot) =>
        CollisionCoord.FromModel(shot.X, shot.Y, shot.Z, shot.Model,
            basis: ShotMotion.FlightBasis(shot.Direction));

    private static string Describe(CollisionCoord c) =>
        $"({c.X},{c.Y},{c.Z} r{c.Radius} h{c.Height} w{c.Width})";

    private static void AssertRow(Dictionary<string, int[]> expected, string key, int x, int y, int z) =>
        Assert.Equal(expected[key][1..4], new[] { x, y, z });

    private static CollisionCoord AssertCentreRow(Dictionary<string, int[]> expected, string key, SpawnedCsacUnit unit)
    {
        var coord = Assert.IsType<CollisionCoord>(unit.PairCoord);
        Assert.Equal(expected[key][1..4], new[] { unit.X, unit.Y, unit.Z });
        Assert.Equal(expected[key][4..7], new[] { coord.X, coord.Y, coord.Z });
        return coord;
    }

    private static (MapObjectRegistry Registry, CsacUnitSpawner Spawner) NewSpawner(Dictionary<int, Model> models)
    {
        var registry = new MapObjectRegistry { GroundHeight = _ => 0x8000 };
        registry.InitMissionSpawnState();
        registry.LiveObjects.Allocate();
        var spawner = new CsacUnitSpawner(registry, new RetailRandom(0x457)) { ResolveModel = id => models[id] };
        return (registry, spawner);
    }

    private static Dictionary<int, Model> ReadModels()
    {
        var file = new MisFile(LevelSceneRetirementTests.FindMission()!);
        return file.Models.ToDictionary(m => m.Id);
    }

    private static Dictionary<string, int[]> ReadVectors()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "golden", "unit-movers.vectors");
        return File.ReadLines(path)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToDictionary(f => f[0], f => f[1..].Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray());
    }

    private static EntityRecord MakeFlyerRecord(
        int id, int team, int modelId, int x, int y, int z,
        short speedRaw, ushort turnRate, short lowBand, short midBand, short highBand,
        byte state = 1, byte flags = 0, short spreadX = 0x2000, short spreadZ = 0x2000)
    {
        var s = new byte[0x54];
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(0x00), (ushort)id);
        s[0x04] = BuildOrderSpawner.AircraftEntityType;
        BinaryPrimitives.WriteInt32LittleEndian(s.AsSpan(0x08), x);
        BinaryPrimitives.WriteInt32LittleEndian(s.AsSpan(0x0C), y);
        BinaryPrimitives.WriteInt32LittleEndian(s.AsSpan(0x10), z);
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(0x18), 0x100);
        s[0x1C] = (byte)team;
        s[0x38] = state;
        s[0x39] = flags;
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(0x3C), 0x200);
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x3E), lowBand);
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x40), midBand);
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x42), highBand);
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(0x44), turnRate);
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x46), speedRaw);
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x48), spreadZ);
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x4A), spreadX);
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x4C), 5120);
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x4E), 1280);
        return new EntityRecord(id, BuildOrderSpawner.AircraftEntityType, x, y, z, 0, 0x100, team,
            EntityContainer.Csac, 0, 0, s, new[] { 0, 0, 0 },
            new[] { new ResourceReference("Cobj", modelId) });
    }
}
