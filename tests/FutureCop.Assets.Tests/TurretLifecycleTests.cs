using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 36/68: the life cycle of a CONFT type-8 gun turret with its linked type-11 shell, from a
/// fresh solo scene through the retail load actions, production player projectiles, retirement and
/// the replacement of the registered spawner (func_800616A0 / 8006125C / 80061020).
/// </summary>
public sealed class TurretLifecycleTests
{
    private const int FrameTicks = RetailClock.TicksPerFrame;
    private const uint Fire = 0x00400000;

    /// <summary>Record 21: a team-2 start turret (tSAC raw delay -2250, max 1, flags 0).</summary>
    private const int StartTurret = 21;

    /// <summary>Record 85: a team-2 purchase turret (tSAC raw delay -1500, max 1, flags 1).</summary>
    private const int PurchaseTurret = 85;

    [ConftFact]
    public void LethalPlayerFireRetiresGunAndShellAndRebuildsAfterThePausedTimer()
    {
        var scene = FreshScene(out var spawner);
        var turret = WaitForUnit(scene, StartTurret);
        var linked = turret.LinkedTurret!;
        var slot = Slot(spawner, StartTurret);
        short maxHealth = turret.Health;
        Assert.Equal(500, maxHealth);

        // While the unit is alive the drain gate (sub->unk16 < sub->unk0E) holds the timer.
        int pausedTimer = slot.Timer;
        Assert.InRange(pausedTimer, 1, slot.RespawnDelay - FrameTicks);
        for (int i = 0; i < 100; i++) scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
        Assert.Equal(pausedTimer, slot.Timer);

        // Retail: the type-11 shell's health is the gun's (gHandleLinkedPropEntity.c case 14 syncs
        // +0x1C into +0x104), so both retire in one deferred pass and the sweep frees both.
        // The port draws shell and gun from the one unit; the exact primitive accounting lives in
        // the purchase-turret test, where no neighbouring gun steers between the renders.
        var (walker, camera, _) = AimAndRender(scene, turret, linked);
        FireUntilDead(scene, turret, linked);
        Assert.True(turret.Health < 0);
        Assert.True(turret.RuntimeId > 0);                                        // message 4 is deferred
        scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, turret.RuntimeId);                                        // gRetireEntity :59
        Assert.DoesNotContain(turret, scene.Entities!.Units);                     // gSweepRetiredEntities
        Assert.False(scene.ObjectRegistry.LiveObjects.Entries.Any(e => e.Id == turret.Id));
        Assert.Equal(0, slot.TotalSpawned);                                       // gRecordSpawnedUnitRetirement

        // The timer resumes from the value it was paused at and fires on the first drain that
        // takes it below 0 (800616A0.c:76-80): timer / dt + 1 drains from here.
        RenderAt(scene, turret, linked, camera);
        Assert.Equal(pausedTimer - FrameTicks, slot.Timer);                      // one drain since the sweep
        int expectedFrames = slot.Timer / FrameTicks + 1;
        (walker.X, walker.Y, walker.Z) = scene.MechWorld;                        // out of the neighbours' fire
        for (int i = 2; i < expectedFrames; i++)
        {
            scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
            Assert.Equal(0, slot.TotalSpawned);
        }
        int gone = RenderAt(scene, turret, linked, camera);
        Assert.Equal(0, slot.TotalSpawned);
        scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
        Assert.Equal(1, slot.TotalSpawned);
        var replacement = spawner.SpawnedUnits.Single(u => u.RecordId == StartTurret && u.RuntimeId > 0);
        Assert.NotSame(turret, replacement);
        Assert.Equal(maxHealth, replacement.Health);
        Assert.Equal((linked.BasePose.Tx, linked.BasePose.Ty, linked.BasePose.Tz),
            (replacement.LinkedTurret!.BasePose.Tx, replacement.LinkedTurret.BasePose.Ty, replacement.LinkedTurret.BasePose.Tz));

        // Gone and rebuilt: the turret is drawn again (the exact shell-plus-gun accounting is in
        // the purchase-turret test; the neighbouring guns here steer between the two renders).
        Assert.True(RenderAt(scene, turret, linked, camera) > gone);
    }

    [ConftFact]
    public void PurchaseTurretStaysGoneUntilTheRetailEnableCommandThenRebuilds()
    {
        var scene = FreshScene(out var spawner);
        var slot = Slot(spawner, PurchaseTurret);
        Assert.Equal(1, slot.Flags & 1);                                          // tSAC +0x10 bit 0: paused
        Assert.Equal(7500, slot.RespawnDelay);

        // Paused slot: the timer branch of func_800616A0 never runs; 10000 ticks cover more than
        // one delay period (the C harness ran 30000 without a spawn).
        for (int i = 0; i < 10000 / FrameTicks; i++) scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
        Assert.False(scene.MatchResult.HasValue);
        Assert.Empty(spawner.SpawnedUnits.Where(u => u.RecordId == PurchaseTurret));
        Assert.Equal(7500, slot.Timer);

        // CONFT script 1450: spawner command 0x46 (set enabled) with arg 1 on record 85 clears the
        // pause bit and zeroes the timer (gApplyRegisteredSpawnerCommand.c case 0x46), so the
        // next drain spawns through the timer branch (mode 1).
        Assert.True(spawner.ApplyCommandById(PurchaseTurret, CsacUnitSpawner.CommandSetEnabled, 1));
        Assert.Equal(0, slot.Flags & 1);
        Assert.Equal(0, slot.Timer);
        scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
        var turret = spawner.SpawnedUnits.Single(u => u.RecordId == PurchaseTurret);
        Assert.Equal(1, turret.SpawnMode);
        int pausedTimer = slot.Timer;
        Assert.Equal(slot.RespawnDelay - FrameTicks, pausedTimer);

        var linked = turret.LinkedTurret!;
        var (walker, camera, alive) = AimAndRender(scene, turret, linked);
        FireUntilDead(scene, turret, linked);
        Assert.True(turret.Health < 0);
        scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, turret.RuntimeId);
        Assert.Equal(0, slot.TotalSpawned);
        Assert.Equal(0, slot.Flags & 1);                                          // stays enabled

        // Shell and gun are both gone from the draw list: the drop equals the two QueueModel
        // submissions of this unit under the same view (PlacedMatrix, LevelScene.cs).
        int dead = RenderAt(scene, turret, linked, camera);
        Assert.Equal(TurretPrimitives(scene, linked), alive - dead);
        Assert.True(dead < alive);

        // The slot stays enabled after the kill, so the replacement comes from the timer
        // (timer / dt + 1 drains, see the start-turret test).
        Assert.Equal(pausedTimer - FrameTicks, slot.Timer);   // one drain since the sweep
        int expectedFrames = slot.Timer / FrameTicks + 1;
        for (int i = 2; i < expectedFrames; i++)
        {
            scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
            Assert.Equal(0, slot.TotalSpawned);
        }
        // Still gone on the eve of the replacement, rendered from the same stance.
        int gone = RenderAt(scene, turret, linked, camera);
        Assert.Equal(0, slot.TotalSpawned);
        scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
        Assert.Equal(1, slot.TotalSpawned);
        var replacement = spawner.SpawnedUnits.Single(u => u.RecordId == PurchaseTurret && u.RuntimeId > 0);
        Assert.Equal(500, replacement.Health);

        // Rebuilt: shell and gun are submitted again.
        int rebuilt = RenderAt(scene, turret, linked, camera);
        Assert.Equal(TurretPrimitives(scene, replacement.LinkedTurret!), rebuilt - gone);
    }

    private static LevelScene FreshScene(out CsacUnitSpawner spawner)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        spawner = scene.CsacSpawner!;
        // The CONFT load actions (Cfun T27/T29) queue the start turrets through command 0x47; no
        // burst is issued by hand here.
        WaitForUnit(scene, StartTurret);
        Assert.Empty(spawner.Slots.Where(s => (s.Flags & 1) != 0 && s.TotalSpawned != 0));
        return scene;
    }

    private static CsacSpawnerSlot Slot(CsacUnitSpawner spawner, int recordId) =>
        spawner.Slots.Single(s => s.Record.Id == recordId);

    private static SpawnedCsacUnit WaitForUnit(LevelScene scene, int recordId)
    {
        var spawner = scene.CsacSpawner!;
        for (int frame = 0; frame < 600; frame++)
        {
            var unit = spawner.SpawnedUnits.FirstOrDefault(u => u.RecordId == recordId && u.RuntimeId > 0);
            if (unit is not null) return unit;
            scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
        }
        throw new InvalidOperationException($"record {recordId} did not spawn");
    }

    /// <summary>
    /// Puts the walker in front of the shell, below its centre, and renders once. Returns the
    /// walker, the camera and the submitted Csac primitives with the turret alive.
    /// </summary>
    private static (MechBody Walker, LevelCamera Camera, int Primitives) AimAndRender(
        LevelScene scene, SpawnedCsacUnit turret, LinkedTurretPlacement linked)
    {
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        return (scene.Walker!, camera, RenderAt(scene, turret, linked, camera));
    }

    /// <summary>
    /// Renders the scene from <paramref name="camera"/> with the walker placed in front of the
    /// turret. One locomotion step first: it publishes the walker position the draw loop's
    /// <c>PlacedMatrix</c> measures against (<see cref="LevelScene.MechWorld"/>), so every call
    /// yields the same view and the same relative placement.
    /// </summary>
    private static int RenderAt(LevelScene scene, SpawnedCsacUnit turret, LinkedTurretPlacement linked, LevelCamera camera)
    {
        RestoreStance(scene.Walker!, turret, linked);
        scene.AdvanceSoloFrame(FrameTicks, 1, 0, AnalogPad.Digital);
        scene.Render(camera);
        return scene.SpawnedCsacUnitPrimitives;
    }

    /// <summary>In front of the shell, below its centre: the stance the slot-1 muzzle needs (TurretDamageTests).</summary>
    private static void RestoreStance(MechBody walker, SpawnedCsacUnit turret, LinkedTurretPlacement linked)
    {
        (walker.X, walker.Y, walker.Z) = (turret.X + 0x6C0, linked.BasePose.Ty - 0x11D0, turret.Z - 0x4C00);
        walker.Angle = 0;
    }

    /// <summary>
    /// Fires the production slot-1 weapon at the shell until the gun's health is negative: one
    /// trigger frame without locomotion (the walker keeps its placed stance), then the projectile
    /// flies through the region pass (800623FC) on its own; the walker's own step snaps it to
    /// the ground afterwards, so the trigger frame must not run locomotion.
    /// </summary>
    private static void FireUntilDead(LevelScene scene, SpawnedCsacUnit turret, LinkedTurretPlacement linked)
    {
        short maxHealth = turret.Health;
        // The walker's magazine: 500 health need 21 hits of 25 and the loadout carries 14 rounds.
        for (int i = 0; i < scene.Weapons!.Slots.Ammo.Length; i++) scene.Weapons.Slots.Ammo[i] = 100;
        int landed = 0;
        for (int frame = 0; turret.Health >= 0 && frame < 1200; frame++)
        {
            // Every locomotion step snaps the placed walker to the ground and turns it, so the
            // stance is restored before each trigger frame.
            RestoreStance(scene.Walker!, turret, linked);
            scene.HeldPadWord = Fire;
            scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
            scene.HeldPadWord = 0;
            if (scene.Weapons.Shots.Count == 0) continue;                        // trigger in reload
            int wait = 0;
            while (scene.Weapons.Shots.Count > 0 && wait < 60)
            {
                scene.AdvanceSoloFrame(FrameTicks, 1, 0, AnalogPad.Digital);  // the shot flies
                wait++;
                frame++;
            }
            Assert.Empty(scene.Weapons.Shots);                                   // the shot landed
            landed++;
        }
        Assert.True(turret.Health < 0);
        Assert.Equal(maxHealth / 25 + 1, landed);
    }

    /// <summary>
    /// The primitives the draw loop submits for one linked turret through <see cref="LevelScene.QueueModel"/>:
    /// the shell at <see cref="LinkedTurretPlacement.BasePose"/> and the gun at its unit matrix,
    /// both with the matrices of the last render (<c>PlacedMatrix</c>, LevelScene.cs).
    /// </summary>
    private static int TurretPrimitives(LevelScene scene, LinkedTurretPlacement linked)
    {
        var view = scene.LastView ?? throw new InvalidOperationException("render first");
        int order = 0;
        int Count(Model model, int[] basis, int x, int y, int z) => scene.QueueModel(model, model.Vertices[1], 0,
            ScriptRender.Compose(new Gte.Mat(basis, ((x - scene.MechWorld.X) >> 4) << 4,
                ((y - scene.MechWorld.Y) >> 4) << 4, ((z - scene.MechWorld.Z) >> 4) << 4), view), 0xFF, ref order);
        int count = Count(linked.BaseModel, linked.BasePose.W, linked.BasePose.Tx, linked.BasePose.Ty, linked.BasePose.Tz);
        return count + Count(linked.GunModel!, linked.TurretPose.W, linked.TurretPose.Tx, linked.TurretPose.Ty, linked.TurretPose.Tz);
    }
}
