using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todos 81/82: the enemy visuals of a firing CONFT turret (record 26, attack key 3) through the
/// production frame path (<see cref="LevelScene.AdvanceSoloFrame"/> + <see cref="LevelScene.Render"/>).
///
/// 81: the direct shot's bolt model - the attack definition's +0x20 aRSL entry (Cobj 14 for key 3,
/// ResolvedW20, resolved by 80060838.c:85-95 and passed to gSpawnDirectShot at 8005F6E8.c:415) - is
/// carried on the port's enemy shot record and drawn in the scene entity pass for the whole flight.
///
/// 82: the same fire also records the gSpawnTypeAtOwner muzzle spawn (8005F6E8.c:431-441, CONFT
/// column 0xDC row 0 = kind 0x5C dome effect, child 0xDD emitter) at the func_80017668 part-vertex
/// muzzle (the barrel end), and the scene draws it there. The C argument forwarding asserted here
/// mirrors tests/host/map_objects_harness.c in the PS1 repo, which records gSpawnTypeAtOwner's
/// (object, column, arg2, bank, arg4) call against the unchanged decomp unit.
/// </summary>
public class EnemyBoltAndMuzzleTests
{
    private static void AdvanceOneSoloFrame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

    private static LevelScene SpawnTurretScene(out SpawnedCsacUnit unit, out LinkedTurretPlacement linked)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        // Only the turret under test spawns (todo 183): an ambient turret's shot must not be the
        // one read back as Shots[0].
        var spawner = scene.CsacSpawner!;
        spawner.GatePredicate = (slot, _) => slot.Record.Id == 26;
        Assert.True(spawner.ApplyCommandById(26, CsacUnitSpawner.CommandQueueBurst, 1));
        AdvanceOneSoloFrame(scene); // drain: the burst spawns the unit
        unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 26));
        linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        // Anchor the orbit camera on the turret so the bolt is in view.
        // The walker stands 0x2000 beside the turret, not on it (todo 183): the player pair runs the
        // retail part test (gTestEntityPairCollision.c:91-95, gTestPartPairHit 80061CAC.c:126-162)
        // and the bolt model's box extends 4480 units (extent 280 << 4) behind its position along the
        // flight, so a walker on the turret's base takes the first bolt on its spawn frame and the
        // flight these tests follow never exists. 0x2000 keeps the camera anchor on the turret.
        scene.Walker!.X = unit.X - 0x2000;
        scene.Walker.Y = unit.Y;
        scene.Walker.Z = unit.Z;
        scene.AttachWalker(scene.Walker);
        return scene;
    }

    /// <summary>
    /// Runs frames until the turret delivered a shot, pinning the drone target like
    /// TurretFireDeliveryTests. Returns the tick the shot appeared on and, through
    /// <paramref name="poseAtFire"/>, the turret pose entering that frame: the turret is still
    /// turning towards the off-axis pair centre when the angle gate first passes (todo 183), so the
    /// fire-tick pose is the one the muzzle was transformed under.
    /// </summary>
    private static int RunUntilShot(LevelScene scene, SpawnedCsacUnit unit, LinkedTurretPlacement linked,
        out int[] poseAtFire)
    {
        var drone = scene.SkyCaptain!.Drone!;
        var fire = scene.EnemyFire!;
        poseAtFire = Array.Empty<int>();
        for (int tick = 0; tick < 600; tick++)
        {
            drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = unit.X + 28000;
            drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = unit.Y + 3000;
            drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = unit.Z + 19000;
            poseAtFire = linked.TurretPose.W.ToArray();
            AdvanceOneSoloFrame(scene);
            Assert.Empty(scene.ArmyAttackWorld!.DirectShots);
            if (fire.ShotCount > 0) return tick;
        }
        return -1;
    }

    /// <summary>
    /// Renders from eight yaws and returns the best enemy-bolt draw count of the frame: queued
    /// faces plus on-top line segments. The CONFT key-3 bolt (Cobj 14) is a type-7 line-only
    /// model, so its faces are drawn as segments (DrawEnemyShotLines); other missions' bolts
    /// (Cobj 13/42-59) queue faces through WalkTextured. Either counts as the bolt drawn.
    /// </summary>
    private static int BestEnemyShotDrawn(LevelScene scene)
    {
        int best = 0;
        for (int yaw = 0; yaw < 360; yaw += 45)
        {
            scene.Render(new LevelCamera(yaw, 20.0, 0x1200));
            int drawn = scene.EnemyShotPrimitives + scene.EnemyShotLines;
            if (drawn > best) best = drawn;
        }
        return best;
    }

    [ConftFact]
    public void ConftTurret26BoltIsCarriedOnTheShotAndDrawnForTheWholeFlight()
    {
        var scene = SpawnTurretScene(out var unit, out var linked);
        var fire = scene.EnemyFire!;
        int shotFrame = RunUntilShot(scene, unit, linked, out _);
        Assert.True(shotFrame >= 0, "the linked turret never delivered a shot through AdvanceSoloFrame");

        // Todo 81 task 1: the bolt model id rides on the enemy shot record - the attack def's +0x20
        // aRSL entry (Cobj 14 for CONFT key 3).
        Assert.All(fire.ShotViews, v => Assert.Equal(linked.Slot.Definition!.ResolvedW20, v.ModelId));
        Assert.Equal(14, fire.ShotViews[0].ModelId);

        // Todo 81 task 2: every frame with a shot in flight queues the bolt model faces in the
        // scene entity pass, and the bolt moves along its direction (the whole flight, not one frame).
        // With the drone's pair centre as the aim point (todo 183) the pinned drone is 0x8000
        // beyond the muzzle on the old +0x50 aim and the bolt now reaches it: the flight may end in
        // a contact, which retires the shot like retail's message 11 (80036624.c:155-156). The
        // contact is left to TurretSkyCaptainDamageTests; here the bolt is followed while it flies.
        var first = fire.ShotViews[0];
        var last = first;
        int framesWithShot = 0;
        int framesDrawn = 0;
        for (int f = 0; f < 40 && fire.ShotCount > 0; f++)
        {
            AdvanceOneSoloFrame(scene);
            if (fire.ShotCount == 0) break;
            last = fire.ShotViews[0];
            framesWithShot++;
            if (BestEnemyShotDrawn(scene) > 0) framesDrawn++;
        }
        Assert.True(framesWithShot >= 2, $"shot lived only {framesWithShot} frames");
        Assert.Equal(framesWithShot, framesDrawn);
        Assert.NotEqual((first.X, first.Y, first.Z), (last.X, last.Y, last.Z));
        // A bolt that left the list did so through the drone contact; one still flying has not.
        Assert.Equal(fire.ShotCount > 0, scene.SkyCaptain!.Target!.Health == 750);

        // The damage path is untouched: the shot still delivers through the same contact gate.
        Assert.True(scene.ArmySounds.Count > 0, "the scheduler never fired func_8005F6E8");
    }

    [ConftFact]
    public void ConftTurret26MuzzleEffectIsRecordedAtTheBarrelEndAndDrawn()
    {
        var scene = SpawnTurretScene(out var unit, out var linked);
        var fire = scene.EnemyFire!;
        int shotFrame = RunUntilShot(scene, unit, linked, out var poseAtFire);
        Assert.True(shotFrame >= 0, "the linked turret never fired");

        // Todo 82 task 1: the fire tail's gSpawnTypeAtOwner(owner, W1B=0xDC, arg2, row 0, 0) is
        // drained into a live muzzle effect at the recorded muzzle position.
        var effect = Assert.Single(fire.MuzzleEffects.Where(e => e.Column == 0xDC));
        Assert.Equal(SpawnTableEntry.KindDomeMeshEffect, effect.EffectKind);
        var muzzle = PlayerAssembly.Point(linked.GunModel!, 0, linked.Slot.Part23,
            linked.TurretPose with { W = poseAtFire });
        Assert.Equal(muzzle, (effect.X, effect.Y, effect.Z));
        // ...at the barrel end, not at the base attachment point (the actor origin).
        Assert.NotEqual((unit.X, unit.Y, unit.Z), (effect.X, effect.Y, effect.Z));

        // Drawn in the scene pass while alive (regression: dropping the TypeAtOwnerSpawn drain
        // empties MuzzleEffects; reverting the part transform moves the marker to the base).
        int lines = 0;
        for (int yaw = 0; yaw < 360; yaw += 45)
        {
            scene.Render(new LevelCamera(yaw, 20.0, 0x1200));
            lines = Math.Max(lines, scene.EnemyMuzzleEffectLines);
        }
        Assert.True(lines > 0, "the muzzle effect produced no marker lines in the scene pass");

        // Retail lifetime window: the effect expires after MuzzleEffectLifetime ticks.
        int guard = 0;
        while (fire.MuzzleEffectCount > 0 && guard++ < 100) AdvanceOneSoloFrame(scene);
        Assert.Equal(0, fire.MuzzleEffectCount);
    }

    /// <summary>
    /// What CONFT column 0xDC row 0 is: the standalone tACT stream installs a kind-0x5C record
    /// (gSpawnDomeMeshEffect, gSpawnObjectFromTable.c:321-323) with child column 0xDD (kind 0x57
    /// emitter). Row 1 holds a kind-0x5B record there, which the spawn switch maps to no object
    /// (gSpawnObjectFromTable.c:339-341). Same stream in all five shipped PA missions.
    /// </summary>
    [ConftTheory]
    [InlineData("CONFT.MIS")]
    [InlineData("HK.MIS")]
    [InlineData("JOKE.MIS")]
    [InlineData("OVMP.MIS")]
    [InlineData("SLIM.MIS")]
    public void SpawnTableRow0ColumnDcResolvesToTheDomeEffectRecord(string mis)
    {
        string? disc = LevelTerrainTests.FindDisc();
        Assert.NotNull(disc);
        string path = Path.Combine(disc!, "PA", mis);
        Assert.True(File.Exists(path));
        var bytes = File.ReadAllBytes(path);
        var entry = EnemySpawnTable.Resolve(bytes, 0, 0xDC);
        Assert.NotNull(entry);
        Assert.Equal(0x5C, entry!.Kind);
        Assert.Equal(0xDD, entry.ChildColumn);
        // The fire tail always passes row 0 (8005F6E8.c:432-441), so the bank-1 record is not it.
        var row1 = EnemySpawnTable.Resolve(bytes, 1, 0xDC);
        Assert.Equal(0x5B, row1!.Kind);
    }

    /// <summary>
    /// The fire-tail spawn record's argument shape against the C call gSpawnTypeAtOwner(owner,
    /// s2->unk1B, arg2ptr, 0, 0) (8005F6E8.c:432-441), with the (object, column, arg2, bank, arg4)
    /// forwarding that tests/host/map_objects_harness.c asserts on the unchanged decomp unit:
    /// column = W1B, bank/row = 0, arg4 = 0, and the position buffer is the muzzle when the owner
    /// return is 0 (objBuf+0x10 path, objBuf[0x59] = 4).
    /// </summary>
    [Fact]
    public void FireTailTypeAtOwnerSpawnCarriesColumnRowAndMuzzlePosition()
    {
        var env = new EnemyWorld(0, 64)
        {
            Table = new AttackDefinitionTable(new[]
            {
                new AttackDefinition { Key = 3, Type = 2, W0C = 100, W1B = 0xDC, W1C = 0x50 },
            }),
            Random = () => 0u,
        };
        var actor = new EnemyEntity { Id = 7, Type18 = 1, Word14 = 26 };
        // Mode16 1 with the hit-flash timer set takes the direct-aim branch (8005F6E8.c:245-249);
        // Flags 0 skips the angle gate, which EnemyWeaponFireTests covers separately.
        var target = new EnemyEntity { Id = 1_000_000, Mode16 = 1, Timer324 = 1, Vec5CX = 90000, Vec5CY = 4000, Vec5CZ = 70000 };
        var slot = new AttackSlot
        {
            Definition = env.Table.Entries[0],
            Flags = 0,
            TargetClass06 = 4,
            Value08 = 2,
            AmmoGate20 = 1,
            Target18 = target,
            Target18Value = target.Id,
        };
        env.TransformPartVertex = (_, a) => (a.PositionX + 111, a.PositionY + 222, a.PositionZ + 333);
        env.OnTraceMapRay = (_, _, _) => 0;
        env.OnSpawnDirectShot = _ => 0;   // the scene stub: owner ret 0 -> position branch
        env.OnPlaySound = (_, _, _, _) => { };
        actor.PositionX = 5000; actor.PositionY = 1000; actor.PositionZ = 6000;
        actor.FacingX = 0x10000; actor.FacingZ = 0;

        int ret = EnemyWeaponFire.Fire(slot, actor, null, 1, env);
        Assert.Equal(1, ret);
        var spawn = Assert.Single(env.TypeAtOwnerSpawns);
        Assert.Equal(0xDC, spawn.Column);       // s2->unk1B as the column argument
        Assert.Equal(4, spawn.Kind);            // objBuf[0x59] = 4
        Assert.Equal(0, spawn.OwnerRet);        // owner = ret = 0
        Assert.Equal(4, spawn.MarkerWord);
        // arg2 = objBuf+0x10 carrying the muzzle pos (8005F6E8.c:436-438).
        Assert.Equal(new[] { 5111, 1222, 6333 }, spawn.Position);
    }
}
