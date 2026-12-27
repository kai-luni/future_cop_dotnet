using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 68 and the not-erected turrets: the life cycle of a CONFT type-8 gun turret with its linked type-11 shell, from a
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
    public void InitialSceneSpawnsTheSixteenRetailGunRecords()
    {
        FreshScene(out var spawner);
        var guns = spawner.SpawnedUnits.Where(u => u.EntityType == 8 && u.RuntimeId > 0)
            .OrderBy(u => u.RecordId).ToArray();
        // Retail CONFT first live sample: match type-8 gun x/z to CSAC records, not shells/outposts.
        Assert.Equal(new[] { 14, 18, 19, 20, 21, 22, 23, 25, 26, 27, 28, 29, 30, 31, 36, 38 },
            guns.Select(u => u.RecordId).ToArray());
        var gun14 = guns.Single(u => u.RecordId == 14);
        var gun23 = guns.Single(u => u.RecordId == 23);
        Assert.Equal((605680, 761904), (gun14.X, gun14.Z));
        Assert.Equal((605680, 721456), (gun23.X, gun23.Z));
    }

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

    /// <summary>
    /// Not-erected turrets: the record-85 enable arrives through the purchase input of the running frame, not
    /// through a direct spawner call. CONFT sign 152 (a type-14 pad with selector 1 value 1 that
    /// starts enabled) carries the pool's 0x147 block: a contacting entity other than player 12 gets
    /// entity command 0x7A arg 1 to tag 149 (gInterpretEntityScript.c:379-384, gSendCommandByTag).
    /// Message 6 of that pad consumes the pair in a later frame
    /// (gProcessTriggerEntityCommands.c:65-78), clears its tACT +0x28 bit 0x10 and runs its slot-2
    /// script, which hands 0x7A to pad 153. Pad 153's slot-2 script runs the pool's 0x1B2 block - the
    /// tail of pad 149's slot-0 block - and sends spawner command 0x46 arg 1 to record 85
    /// (gInterpretEntityScript.c:395-397 -> gApplySpawnerCommandById -> case 0x46 of
    /// gApplyRegisteredSpawnerCommand.c:47-56), which clears the pause bit and the timer, so the next
    /// drain of gUpdateRegisteredSpawners.c:70-76 spawns the turret through the timer branch (mode 1).
    /// </summary>
    [ConftFact]
    public void PurchaseInputOnTheConftSignEnablesTheRecord85TurretAndItRebuilds()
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

        // The sign that carries the enable and the two compound pads it hands the 0x7A to (149 and
        // 153, both authored on player entity 16). Only the sign starts open (tACT +0x28 bit 0x10).
        var pads = scene.PurchasePads!;
        var sign = pads.FindPad(152)!;
        var compound = pads.FindPad(149)!;
        var inner = pads.FindPad(153)!;
        Assert.Equal(PurchasePadKind.TriggerAttachment, sign.Kind);
        Assert.True(sign.IsEnabled);
        Assert.False(compound.IsEnabled);
        Assert.False(inner.IsEnabled);

        // P1 stands clear of every pad box but close enough that the cull keeps the pads in
        // D_800A8F90, the table whose message 6 consumes the queued 0x7A
        // (gDispatchTriggerAttachmentEntity.c:123-126). P2 is registered in D_8009FA58[1] on the sign
        // and presses L1 with his own pad word (gWeaponSlotInput.c:61-65).
        scene.EnableObjectives();
        scene.SkyCaptain!.Drone!.Ai.TickTimer = 600;
        var p1Body = scene.Walker!;
        (p1Body.X, p1Body.Y, p1Body.Z) = (sign.WorldX - 0x8000, 0, sign.WorldZ);
        scene.AttachWalker(p1Body);
        scene.AttachSecondPlayer(new MechBody { X = sign.WorldX, Y = sign.WorldY, Z = sign.WorldZ, Form = 0 }, 16);
        var score = scene.Objectives!.Score.Score;
        scene.SecondHeldPadWord = TranslatedPadWord(PadButtons.L1);
        for (int frame = 0; frame < 16 && spawner.SpawnedUnits.All(u => u.RecordId != PurchaseTurret); frame++)
        {
            score[0] = 500;                                                       // the sign's score gates
            score[1] = 500;
            scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
        }

        // The sign consumed P2's press edge; both hops of the chain then ran through the frame, and
        // the spawner command of the last one unpaused 85.
        Assert.True(sign.LastFire is { Triggered: true });
        Assert.True(compound.IsEnabled);
        Assert.True(inner.IsEnabled);
        Assert.Equal(0, slot.Flags & 1);
        var turret = spawner.SpawnedUnits.Single(u => u.RecordId == PurchaseTurret);
        Assert.Equal(1, turret.SpawnMode);
        Assert.Equal(500, turret.Health);

        // While the unit is alive the drain gate (sub->unk16 < sub->unk0E) holds the timer, which the
        // 0x46 command zeroed: one drain has passed since it spawned.
        int pausedTimer = slot.Timer;
        Assert.Equal(slot.RespawnDelay - FrameTicks, pausedTimer);
        for (int i = 0; i < 100; i++) scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
        Assert.Equal(pausedTimer, slot.Timer);
        scene.SecondHeldPadWord = 0;

        // Retail: the type-11 shell's health is the gun's (gHandleLinkedPropEntity.c case 14 syncs
        // +0x1C into +0x104), so both retire in one deferred pass and the sweep frees both.
        var linked = turret.LinkedTurret!;
        var world = scene.Entities!;
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        RestoreStance(scene.Walker!, turret, linked);
        scene.Walker!.Angle = 0;
        FireUntilDead(scene, turret, linked);
        Assert.True(turret.Health < 0);
        Assert.True(turret.RuntimeId > 0);                                        // message 4 is deferred

        // Standing and destroyed frames of the same location, one deferred pass apart: the drop is
        // exactly the two QueueModel submissions of this unit under this view (PlacedMatrix,
        // LevelScene.cs), so shell and gun both leave the draw list.
        scene.Render(camera);
        int alive = scene.SpawnedCsacUnitPrimitives;
        world.ProcessDeferredUpdates();                                           // gProcessDeferredEntityUpdates.c:54-60
        world.SweepRetired();
        Assert.Equal(0, turret.RuntimeId);                                        // gRetireEntity :59
        Assert.DoesNotContain(turret, scene.Entities!.Units);                     // gSweepRetiredEntities
        Assert.False(scene.ObjectRegistry.LiveObjects.Entries.Any(e => e.Id == turret.Id));
        Assert.Equal(0, slot.TotalSpawned);                                       // gRecordSpawnedUnitRetirement
        Assert.Equal(0, slot.Flags & 1);                                          // stays enabled
        scene.Render(camera);
        Assert.Equal(TurretPrimitives(scene, linked), alive - scene.SpawnedCsacUnitPrimitives);

        // The slot stays enabled after the kill, so the replacement comes from the timer: the drain
        // that takes tSAC +0x14 below 0 spawns (gUpdateRegisteredSpawners.c:70-76).
        int drainsToSpawn = slot.Timer / FrameTicks + 1;
        for (int i = 0; i < drainsToSpawn - 1; i++)
        {
            scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
            Assert.Equal(0, slot.TotalSpawned);
        }
        scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
        Assert.Equal(1, slot.TotalSpawned);
        var replacement = spawner.SpawnedUnits.Single(u => u.RecordId == PurchaseTurret && u.RuntimeId > 0);
        Assert.Equal(500, replacement.Health);
        Assert.Equal((linked.BasePose.Tx, linked.BasePose.Ty, linked.BasePose.Tz),
            (replacement.LinkedTurret!.BasePose.Tx, replacement.LinkedTurret.BasePose.Ty, replacement.LinkedTurret.BasePose.Tz));

        // Rebuilt: shell and gun are submitted again, and removing this unit drops exactly that pair
        // from the same frame's draw pass. One frame first: message 6 of gHandleType11EntityMessages
        // is what commits the new base's frame (gInitType11Entity.c:171-186), so the spawn frame
        // itself does not draw it yet.
        scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
        RestoreStance(scene.Walker!, turret, linked);
        scene.Walker!.Angle = 0;
        scene.Render(camera);
        int rebuilt = scene.SpawnedCsacUnitPrimitives;
        // Its own placement, not the retired turret's: the gun tracks the walker (gTickLinkedProp), so
        // the faces the view keeps are a function of the pose this instance carries.
        int rebuiltPrims = TurretPrimitives(scene, replacement.LinkedTurret!);
        LiveEntity.Retire(replacement, world);                                    // the call message 4 ends in
        world.SweepRetired();
        scene.Render(camera);
        Assert.Equal(rebuiltPrims, rebuilt - scene.SpawnedCsacUnitPrimitives);
    }

    /// <summary>
    /// Todo 68: the retire-script dispatch of a projectile kill. Retail spawns the type-11 shell
    /// through gSpawnQueuedEntity with a record whose script word +0xC is zero (asm 0x8002C620
    /// `sw $zero, 0x1C($sp)`), and gInitEntityBase zeroes +0x94..+0x9C on a null pointer
    /// (asm 0x8002A658-0x8002A660), so the shell carries no script at all. Only the gun's +0x98
    /// script runs, once, from gRetireEntity (8004D958.c:53-55) with arg1 = 1 (no 0x4000000) and
    /// arg2 = -1. CONFT record 21's script 1578 is `99 15 9F 15 81 0C 00`: session[25]++,
    /// session[31]++, gAppendScriptEvent(1). A second call with the gun's args - the reading of
    /// the C harness A9, whose reset() writes a shell +0x98 by hand - is not retail.
    /// </summary>
    [ConftFact]
    public void LethalProjectileHitRunsTheGunRetireScriptOnceAndNoScriptForTheShell()
    {
        var scene = FreshScene(out _);
        var turret = WaitForUnit(scene, StartTurret);
        var linked = turret.LinkedTurret!;
        var world = scene.Entities!;
        var session = scene.PurchasePads!.VmState.GameSession;
        var record = turret.SourceSlot.Record;
        Assert.Equal(new[] { 1585, 1578, 1807 }, record.Scripts);
        Assert.Equal(1578, turret.RetireScript);

        // Every gInterpretEntityScript of the entity world, with the real RPNS VM still running.
        var calls = new List<(LiveEntity Entity, int Script, int Arg1, int Arg2)>();
        var runScript = world.OnScript!;
        world.OnScript = (entity, script, arg1, arg2) =>
        {
            calls.Add((entity, script, arg1, arg2));
            runScript(entity, script, arg1, arg2);
        };

        // 21 landed production shots: the damage script runs per hit, lethal only on the last.
        FireUntilDead(scene, turret, linked);
        Assert.True(turret.Health < 0);
        var damage = calls.Where(c => c.Script == 1585).ToList();
        Assert.Equal(21, damage.Count);
        Assert.Equal(Enumerable.Repeat(0, 20), damage.Take(20).Select(c => c.Arg1));
        // gWeaponFireDispatch.c:230-231 / gSpawnDirectShot.c:73-74: +0x4000 identifies the companion.
        Assert.Equal(((LiveEntity)turret, 1585, 1, unchecked((int)(((uint)scene.Actor.Id | 0x4000) & 0x7FFF))), damage[^1]); // :96-98
        Assert.DoesNotContain(calls, c => c.Arg2 == -1 && c.Script is 1585 or 1578);

        // The deferred message 4 retires the gun: exactly one retire script, credited once.
        int score = session[RpnsVmState.SessionScoreP1];
        int word31 = session[31];
        scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, turret.RuntimeId);
        var retire = Assert.Single(calls.Where(c => c.Arg2 == -1 && c.Script is 1585 or 1578));
        Assert.Equal(((LiveEntity)turret, 1578, 1, -1), (retire.Entity, retire.Script, retire.Arg1, retire.Arg2));
        Assert.Equal(score + 1, session[RpnsVmState.SessionScoreP1]);
        Assert.Equal(word31 + 1, session[31]);

        // Repeat passes and a direct retire do not dispatch it again (8004D958.c:50-52).
        world.ProcessDeferredUpdates();
        world.SweepRetired();
        LiveEntity.Retire(turret, world);
        scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
        Assert.Equal(1, calls.Count(c => c.Arg2 == -1 && c.Script is 1585 or 1578));
        Assert.Equal(score + 1, session[RpnsVmState.SessionScoreP1]);
        Assert.Equal(word31 + 1, session[31]);
    }

    /// <summary>
    /// The guard of the same dispatch: obj +0x24 bit 0x8000000 skips the retire script
    /// (8004D958.c:53) while the damage script of the hit still runs.
    /// </summary>
    [ConftFact]
    public void NoRetireScriptFlagOnTheGunWithholdsTheRetireScriptCredit()
    {
        var scene = FreshScene(out _);
        var turret = WaitForUnit(scene, StartTurret);
        var world = scene.Entities!;
        var session = scene.PurchasePads!.VmState.GameSession;
        turret.Flags |= LiveEntity.NoRetireScriptFlag;

        var calls = new List<(int Script, int Arg1, int Arg2)>();
        var runScript = world.OnScript!;
        world.OnScript = (entity, script, arg1, arg2) =>
        {
            calls.Add((script, arg1, arg2));
            runScript(entity, script, arg1, arg2);
        };

        // One lethal message 11 from a player projectile, the delivery the production hit walk
        // makes once the pair test passes (LevelScene.DeliverShotContact), then the deferred pass.
        var shot = new ProjectileContact(scene.Actor.Id, (short)(turret.Health + 1), 0, turret.X, turret.Z);
        turret.HandleMessage(11, world, shot);
        Assert.True(turret.Health < 0);
        Assert.Equal(1, calls.Count(c => c.Script == 1585 && c.Arg1 == 1));
        Assert.Equal(1, scene.PurchasePads.VmState.ScriptVars[15]);                // 80 12 81 25 14 04 81 8F 20
        int score = session[RpnsVmState.SessionScoreP1];
        scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, turret.RuntimeId);
        Assert.DoesNotContain(calls, c => c.Arg2 == -1 && c.Script is 1585 or 1578);
        Assert.Equal(score, session[RpnsVmState.SessionScoreP1]);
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

    /// <summary>
    /// The translated pad word the live host feeds <see cref="LevelScene"/>: RefreshPadWords maps the
    /// raw button set through the CONFT.MIS mapping and TranslatePadButtons (func_800576A8) produces
    /// the word gWeaponSlotInput decodes; PadButtons.L1 lands on <see cref="WeaponInput.SpecialMask"/>.
    /// </summary>
    private static uint TranslatedPadWord(PadButtons buttons)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
        return MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
    }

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

    /// <summary>
    /// TODO 361: at the close 0x4C00 (19,456-unit) standoff in front of StartTurret (Record 21),
    /// the CONFT Sky Captain's real key-9/action-4 lob bombs (dmg = 200, w0e = 1638 -> blast radius
    /// 26,208 &gt; 19,456) land near the parked walker and deliver retail distance-scaled message-9
    /// radial splash to StartTurret (gUpdateLinkedDamageSource.c:62-64 -&gt;
    /// gApplyRadialContactDamage.c:185-240 has no team filter), retiring it before 21 player hits.
    /// Measures player hits (25 dmg, script 1585 arg2 = Actor.Id) and confirms positive Sky Captain
    /// splash damage and its source; exact QEMU-MIPS radial falloff is pinned in BaseEntityShotQueryTests.
    /// </summary>
    [ConftFact]
    public void CloseRangeEngagementMeasuresPlayerHitsAndSkyCaptainLobSplashIndependently()
    {
        var scene = FreshScene(out _);
        var turret = WaitForUnit(scene, StartTurret);
        var linked = turret.LinkedTurret!;
        var world = scene.Entities!;
        var sky = scene.SkyCaptain!;
        int skyRecordId = sky.Record!.Id;
        int playerRecordId = unchecked((int)(((uint)scene.Actor.Id | 0x4000) & 0x7FFF));
        var lobDef = Assert.Single(sky.AttackEnv.Table!.Entries, d => d.Key == 9);
        Assert.Equal(4, lobDef.Type);
        Assert.Equal(200, lobDef.W0C);
        int playerHits = 0, splashHits = 0, totalSplashDamage = 0;
        short lastObservedHp = turret.Health;
        var runScript = world.OnScript!;
        world.OnScript = (entity, script, arg1, arg2) =>
        {
            if (ReferenceEquals(entity, turret) && script == 1585)
            {
                int delta = lastObservedHp - turret.Health;
                lastObservedHp = turret.Health;
                if (arg2 == playerRecordId)
                {
                    Assert.Equal(25, delta);
                    playerHits++;
                }
                else
                {
                    Assert.Equal(skyRecordId, arg2);
                    Assert.InRange(delta, 1, 200);
                    splashHits++;
                    totalSplashDamage += delta;
                }
            }
            runScript(entity, script, arg1, arg2);
        };

        for (int i = 0; i < scene.Weapons!.Slots.Ammo.Length; i++) scene.Weapons.Slots.Ammo[i] = 100;
        for (int frame = 0; turret.Health >= 0 && frame < 6000; frame++)
        {
            RestoreStance(scene.Walker!, turret, linked); // 0x4C00 = 19,456 < 26,208 blast radius
            if (scene.PlayerUnit is { } player) player.Health = player.MaxHealth;
            scene.HeldPadWord = Fire;
            scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
            scene.HeldPadWord = 0;
            if (scene.Weapons.Shots.Count == 0) continue;
            int wait = 0;
            while (scene.Weapons.Shots.Count > 0 && wait < 200)
            {
                scene.AdvanceSoloFrame(FrameTicks, 1, 0, AnalogPad.Digital);
                wait++;
                frame++;
            }
        }

        Assert.True(turret.Health < 0);
        Assert.True(splashHits > 0, "real Sky Captain key-9 lob blasts must reach StartTurret at 0x4C00 standoff");
        Assert.True(totalSplashDamage > 0);
        Assert.Equal(500 - turret.Health, playerHits * 25 + totalSplashDamage);
        Assert.InRange(playerHits, 1, 20);
    }

    /// <summary>In front of the shell, below its centre: the stance the render camera uses.</summary>
    private static void RestoreStance(MechBody walker, SpawnedCsacUnit turret, LinkedTurretPlacement linked)
    {
        (walker.X, walker.Y, walker.Z) = (turret.X + 0x6C0, linked.BasePose.Ty - 0x11D0, turret.Z - 0x4C00);
        walker.Angle = 0;
    }

    /// <summary>
    /// Firing stance for player-weapon lifecycle isolation: 0xA000 (40,960) units in front of the
    /// turret — well inside slot 1's 0x20000 (131,072) leash range and far enough outside the CONFT
    /// Sky Captain's key-9 lob blast radius (1638 &lt;&lt; 4 = 26,208) that Sky Captain lob bombs aimed
    /// at the walker cannot splash the turret even when they land short of the walker.
    /// </summary>
    private static void RestoreFiringStance(MechBody walker, SpawnedCsacUnit turret, LinkedTurretPlacement linked)
    {
        (walker.X, walker.Y, walker.Z) = (turret.X + 0x6C0, linked.BasePose.Ty - 0x11D0, turret.Z - 0xA000);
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
        for (int frame = 0; turret.Health >= 0 && frame < 6000; frame++)
        {
            // Every locomotion step snaps the placed walker to the ground and turns it, so the
            // firing stance is restored before each trigger frame. Standing 0xA000 (40,960) units
            // away keeps the turret outside the Sky Captain's 26,208-unit key-9 lob blast radius
            // without disabling Sky Captain fire or adding a non-retail team filter. The walker
            // still stands in enemy fire for the whole engagement, so its health bar is refilled.
            RestoreFiringStance(scene.Walker!, turret, linked);
            if (scene.PlayerUnit is { } player) player.Health = player.MaxHealth;
            scene.HeldPadWord = Fire;
            scene.AdvanceSoloFrame(FrameTicks, 0, 0, AnalogPad.Digital);
            scene.HeldPadWord = 0;
            if (scene.Weapons.Shots.Count == 0) continue;                        // trigger in reload
            int wait = 0;
            while (scene.Weapons.Shots.Count > 0 && wait < 200)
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
