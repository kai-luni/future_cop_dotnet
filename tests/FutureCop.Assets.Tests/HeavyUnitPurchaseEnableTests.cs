using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Heavy-unit purchase controls: the heavy base units (heavy tank and large aircraft) are bought at two <c>Cact</c>
/// type-14 trigger attachments of the CONFT main base, not at the type-95 map zones of the small
/// units. The records are <c>47</c> (P1 heavy tank, script 0x63F) and <c>51</c> (P1 aircraft,
/// script 0x65F); the P2 pair is <c>53</c>/<c>55</c> (0x67F/0x69F). Each pad starts disabled
/// (tACT +0x28 bit 0x10, <c>gDispatchTriggerAttachmentEntity.c:105-107</c>) and is opened only by
/// the one-shot <c>Cfun</c> timer action of tEXT 0x342 (P1) / 0x358 (P2), which sends entity
/// command 0x7A arg 1 to the tags once that player's score word is above 49:
/// <c>gSendCommandByTag</c> (<c>gInterpretEntityScript.c</c> op 56) -&gt; <c>gProcessTriggerEntityCommands</c>
/// (<c>gProcessTriggerEntityCommands.c:65-79</c>, the 0x7A arm clearing <c>unkA0</c> bit 0x10).
///
/// These regressions drive only the production frame (<see cref="LevelScene.AdvanceSoloFrame"/>):
/// no pad is force-enabled (<c>pad.Flags</c> is never written), no timer is forced due
/// (<c>ScriptTimerEntry.Remaining</c> is never written) and <see cref="PurchasePadSystem.ApplyPadCommand7A"/>
/// is never called directly. The pads therefore open only through the retail timer bytecode and the
/// tag dispatch of the running frame, which is what the earlier
/// <c>PurchasePathTests.ConftMis_LoadsPurchasePadsAndSpawnsHeliAndTankAndDreadnought</c> and
/// <c>Todo53PurchasePadEndToEndTests</c> could not show (they call the pad or force the timer).
///
/// RED arm: opening the pads at load (dropping bit 0x10) or removing the op-56/0x7A tag dispatch in
/// <c>PurchasePadSystem.OnCommandByTag</c> turns <see cref="ConftHeavyUnitPadsStayClosedBelowTheScoreGateAndOpenFromTheCfunTimer"/>
/// red; removing that dispatch also turns
/// <see cref="ConftHeavyTankAndAircraftAreDebitedOnceAndLaunchedThroughTheSoloFrame"/> red.
/// </summary>
public sealed class HeavyUnitPurchaseEnableTests
{
    private const int Dt = RetailClock.TicksPerFrame;

    /// <summary>A <c>Cfun</c> timer period is 300*5 = 1500 ticks (gLoadScriptTimers.c:85-92).</summary>
    private const int FramesPerTimerPeriod = 1500 / Dt;

    /// <summary>
    /// One timer period plus slack: enough for at least one trigger evaluation of T30/T31 whatever
    /// the loader's <c>func_80019668() % period</c> start phase was.
    /// </summary>
    private const int FramesToEvaluateOnce = FramesPerTimerPeriod + 100;

    /// <summary>
    /// The translated pad word the live host feeds <see cref="LevelScene"/>: the CONFT.MIS mapping
    /// turns L1 into <see cref="WeaponInput.SpecialMask"/>, the word func_80055E10 decodes into the
    /// control-block special phase the pad gate reads.
    /// </summary>
    private static uint TranslatedPadWord(PadButtons buttons)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
        return MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
    }

    private static LevelScene StartScene(out PurchasePadSystem pads) =>
        StartScene(LevelSceneRetirementTests.FindMission()!, out pads);

    private static LevelScene StartScene(string mission, out PurchasePadSystem pads)
    {
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        // Keep the solo Sky Captain AI from spending out of the shared bank mid-test
        // (PurchasePadInputEdgeTests does the same).
        scene.SkyCaptain!.Drone!.Ai.TickTimer = 600;
        pads = scene.PurchasePads!;
        return scene;
    }

    /// <summary>
    /// Advances frames with the player's score word pinned, the way the running session holds it
    /// until the next kill or capture: the pad clock syncs gGameSession[25] from
    /// <see cref="MatchScore"/> at the start of every pad phase (8002D1A0.c:218-230).
    /// </summary>
    private static void AdvancePinned(LevelScene scene, int score, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            scene.Objectives!.Score.Score[0] = score;
            scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);
        }
    }

    [RetailFact]
    public void ConftHeavyUnitPadsStayClosedBelowTheScoreGateAndOpenFromTheCfunTimer()
    {
        byte[] bytes = File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!);
        var records = MissionEntities.Parse(bytes);
        // Identification from the mission data, not from the small units' records: pads 47/51 are
        // type-14 trigger attachments, and the units their scripts queue are Csac 7 (type 0x1C heavy
        // ground unit, model 37) and Csac 8 (type 0x09 flyer, model 42). The helicopters of the same
        // map are type 0x09 model 22, so "large aircraft" is the model-42 record.
        Assert.Equal(14, Assert.Single(records, r => r.Container == EntityContainer.Cact && r.Id == 47).Type);
        Assert.Equal(14, Assert.Single(records, r => r.Container == EntityContainer.Cact && r.Id == 51).Type);
        Assert.Equal(0x1C, Assert.Single(records, r => r.Container == EntityContainer.Csac && r.Id == 7).Type);
        Assert.Equal(0x09, Assert.Single(records, r => r.Container == EntityContainer.Csac && r.Id == 8).Type);
        Assert.Equal(37, Assert.Single(records, r => r.Container == EntityContainer.Csac && r.Id == 7).Model());
        Assert.Equal(42, Assert.Single(records, r => r.Container == EntityContainer.Csac && r.Id == 8).Model());

        var scene = StartScene(out var pads);
        var heavyTank = pads.FindPad(47)!;
        var aircraft = pads.FindPad(51)!;
        // Both heavy pads: type 14 (not the type-95 small-unit zones 106/107), selector 2 / value 12
        // (the P1 player entity, gTestEntityFieldMatch.c:76-81), walker/L1 gate bit 0x04, and the
        // slot-0 script from the Cact header word +0x24.
        Assert.Equal(PurchasePadKind.MapZone, pads.FindPad(106)!.Kind);
        foreach (var pad in new[] { heavyTank, aircraft })
        {
            Assert.Equal(PurchasePadKind.TriggerAttachment, pad.Kind);
            Assert.Equal((short)12, pad.TargetId);
            Assert.Equal(2, pad.MatchSelector);
            Assert.True(pad.RequiresWalkerMode);
            Assert.False(pad.IsEnabled, "the pad starts closed (tACT +0x28 bit 0x10)");
        }
        Assert.Equal((0x63F, 0x65F), (heavyTank.Script0Offset, aircraft.Script0Offset));
        // The tEXT 0x342 one-shot is timer 30 of the Cfun table and its trigger is score word 25.
        var t30 = pads.Timers[30];
        Assert.Equal((0x33D, 0x342), (t30.TriggerOffset, t30.ActionOffset));
        Assert.Equal(1, t30.Count);

        // Stand on the heavy tank pad: message 6 rides the culled table D_800A8F90 (800271A4.c:178-180,
        // 8004DF28.c:142), which only keeps entities within 0x38000 of the player. Pad 51 is 55680
        // units from pad 47, inside the same range.
        scene.AttachWalker(new MechBody { X = heavyTank.WorldX, Y = heavyTank.WorldY, Z = heavyTank.WorldZ, Form = 0 });

        // Arm 1: 49 credits. The timer's trigger (tEXT 0x33D: push 25; load; push 49; op 35 = 49 <
        // score) is false, so the action never runs and both pads stay closed across more than one
        // full timer period. Mutation target: opening the pads at load turns this red.
        AdvancePinned(scene, 49, FramesToEvaluateOnce);
        Assert.False(heavyTank.IsEnabled);
        Assert.False(aircraft.IsEnabled);
        Assert.Equal(1, t30.Count); // the one-shot was never consumed

        // Arm 2: 50 credits. The same timer bytecode now sends op-56 command 0x7A arg 1 to tags 47
        // and 51 (tEXT 0x342: af fa 81 38 / b3 fa 81 38), which clears bit 0x10 of each pad. No
        // pad flag and no timer field is written by this test.
        AdvancePinned(scene, 50, FramesToEvaluateOnce);
        Assert.True(heavyTank.IsEnabled, "Cfun T30 did not open pad 47 through the tag dispatch");
        Assert.True(aircraft.IsEnabled, "Cfun T30 did not open pad 51 through the tag dispatch");
        Assert.Equal(0, t30.Count); // the one-shot fired exactly once
        // The window stays open: the timer is spent, nothing closes the pads again.
        AdvancePinned(scene, 50, FramesToEvaluateOnce);
        Assert.True(heavyTank.IsEnabled);
        Assert.True(aircraft.IsEnabled);
    }

    [RetailFact]
    public void ConftHeavyTankAndAircraftAreDebitedOnceAndLaunchedThroughTheSoloFrame()
    {
        var scene = StartScene(out var pads);
        var heavyTank = pads.FindPad(47)!;
        var aircraft = pads.FindPad(51)!;
        // Stand on the heavy tank pad: message 6 rides the culled table D_800A8F90 (800271A4.c:178-180,
        // 8004DF28.c:142), which only keeps entities within 0x38000 of the player. Pad 51 is 55680
        // units from pad 47, inside the same range.
        scene.AttachWalker(new MechBody { X = heavyTank.WorldX, Y = heavyTank.WorldY, Z = heavyTank.WorldZ, Form = 0 });

        // A whole period below threshold, then let T30 fire naturally at 50.
        AdvancePinned(scene, 49, FramesToEvaluateOnce);
        var t30 = pads.Timers[30];
        Assert.Equal(1, t30.Count);
        AdvancePinned(scene, 50, t30.Remaining / Dt);
        Assert.Equal(1, t30.Count);
        uint l1 = TranslatedPadWord(PadButtons.L1);
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (heavyTank.WorldX, heavyTank.WorldY, heavyTank.WorldZ);
        scene.Objectives!.Score.Score[0] = 50;
        // T: the player update decodes L1 after the pad scan; the timer then queues 0x7A.
        scene.AdvanceSoloFrame(Dt, 0, l1, AnalogPad.Digital);
        Assert.Equal(0, t30.Count);
        Assert.False(heavyTank.IsEnabled);
        Assert.False(aircraft.IsEnabled);
        Assert.Null(heavyTank.LastFire);
        Assert.Equal(50, scene.Objectives.Score.Score[0]);
        Assert.DoesNotContain(scene.CsacSpawner!.SpawnedUnits, u => u.SourceSlot.Record.Id == 7);

        // T+1: message 6 opens both pads before the scan sees that press edge.
        int spawnedBefore = scene.CsacSpawner.SpawnedUnits.Count;
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);

        Assert.True(heavyTank.IsEnabled);
        Assert.True(aircraft.IsEnabled);
        var tankFire = heavyTank.LastFire ?? throw new InvalidOperationException("pad 47 did not fire");
        Assert.True(tankFire.Triggered);
        Assert.True(tankFire.Accepted);
        Assert.Equal(RpnsVmState.SfxPurchaseAccepted, tankFire.SfxId);
        Assert.Equal((50, 0), (tankFire.ScoreBefore, tankFire.ScoreAfter));
        Assert.Equal(0, pads.VmState.GameSession[RpnsVmState.SessionScoreP1]);
        Assert.Equal(0, scene.Objectives.Score.Score[0]); // SyncToMatchScore wrote the debit back
        Assert.Equal(1, pads.VmState.ScriptVars[18]);
        var tankUnit = Assert.Single(scene.CsacSpawner.SpawnedUnits.Skip(spawnedBefore),
            u => u.SourceSlot.Record.Id == 7);
        Assert.Equal(0x1C, tankUnit.EntityType);
        Assert.Equal(37, tankUnit.ModelId);

        // The heavy tank's own pad is spent until its unit retires; the aircraft pad is a different
        // script with its own latch word (20) and its own spawner (Csac 8, model 42).
        Assert.Equal(0, pads.VmState.ScriptVars[20]);
        (walker.X, walker.Y, walker.Z) = (aircraft.WorldX, aircraft.WorldY, aircraft.WorldZ);
        scene.Objectives.Score.Score[0] = 50;
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital); // release back to idle
        scene.AdvanceSoloFrame(Dt, 0, l1, AnalogPad.Digital); // fresh press edge
        Assert.Null(aircraft.LastFire);
        Assert.Equal(50, scene.Objectives.Score.Score[0]);
        spawnedBefore = scene.CsacSpawner.SpawnedUnits.Count;
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);

        var aircraftFire = aircraft.LastFire ?? throw new InvalidOperationException("pad 51 did not fire");
        Assert.True(aircraftFire.Triggered);
        Assert.True(aircraftFire.Accepted);
        Assert.Equal(RpnsVmState.SfxPurchaseAccepted, aircraftFire.SfxId);
        Assert.Equal((50, 0), (aircraftFire.ScoreBefore, aircraftFire.ScoreAfter));
        Assert.Equal(0, scene.Objectives.Score.Score[0]);
        Assert.Equal(1, pads.VmState.ScriptVars[20]);
        var aircraftUnit = Assert.Single(scene.CsacSpawner.SpawnedUnits.Skip(spawnedBefore),
            u => u.SourceSlot.Record.Id == 8);
        Assert.Equal(0x09, aircraftUnit.EntityType);
        Assert.Equal(42, aircraftUnit.ModelId);

        // Each unit was bought exactly once: a further press edge on the aircraft pad re-triggers it
        // (the input gate passes) but the one-shot script denies it with sfx 73 and spends nothing.
        scene.Objectives.Score.Score[0] = 50;
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);
        scene.AdvanceSoloFrame(Dt, 0, l1, AnalogPad.Digital);
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);
        Assert.True(aircraft.LastFire is { Triggered: true, Accepted: false });
        Assert.Equal(RpnsVmState.SfxPurchaseDenied, aircraft.LastFire!.Value.SfxId);
        Assert.Equal(50, scene.Objectives.Score.Score[0]);
        Assert.Single(scene.CsacSpawner.SpawnedUnits, u => u.SourceSlot.Record.Id == 8);
        Assert.Single(scene.CsacSpawner.SpawnedUnits, u => u.SourceSlot.Record.Id == 7);
    }

    /// <summary>
    /// Pins the only visible cue the original gives at a heavy pad. Neither the type-14 handler
    /// (<c>gDispatchTriggerAttachmentEntity.c</c>, invisible volume) nor any 2D file reaches the pad
    /// records - <c>gDrawInGameHud.c:176-313</c> draws health bars, score, the four counters, the
    /// objective label, the stage line and the markers, and no pad prompt exists. What a player
    /// sees instead is the pad it stands on plus the two type-0x0B props the enable action itself
    /// spawns at the pads: the same T30 action that sends <c>cmd 0x7A</c> to tags 47 and 51 also
    /// runs <c>op 60</c> (<c>gInterpretEntityScript.c:395-397</c> -> <c>gApplySpawnerCommandById</c>
    /// <c>func_8006158C</c> -> <c>gApplyRegisteredSpawnerCommand</c> <c>func_800614BC</c>) for spawners
    /// 50 and 52 (<c>tEXT 0x342</c>:
    /// <c>B2 C7 80 3C</c> / <c>B4 C7 80 3C</c>). Those are Csac 50 (model 35) and Csac 52 (model 36),
    /// type 11 (<c>gGetEntityHandlerForType.c:72-73</c> -> <c>gType11EntityHandler</c>), so they are
    /// ordinary drawn props, and the port queues them through the live entity list
    /// (<c>LevelScene.cs:3259-3285</c>).
    /// <para>
    /// RED arm: dropping the <c>op 60</c> arm of <see cref="RpnsScriptVm"/> leaves both pads
    /// enabled but unmarked, which turns the post-gate assertions red.
    /// </para>
    /// </summary>
    [RetailFact]
    public void ConftHeavyPadsSpawnTheirGeneratorPropsOnlyWhenTheScoreGateOpens()
    {
        var scene = StartScene(out var pads);
        var heavyTank = pads.FindPad(47)!;
        var aircraft = pads.FindPad(51)!;
        // Stand on the heavy tank pad: message 6 rides the culled table D_800A8F90 (800271A4.c:178-180,
        // 8004DF28.c:142), which only keeps entities within 0x38000 of the player. Pad 51 is 55680
        // units from pad 47, inside the same range.
        scene.AttachWalker(new MechBody { X = heavyTank.WorldX, Y = heavyTank.WorldY, Z = heavyTank.WorldZ, Form = 0 });

        // Both cue props resolve to a real model, so the cue is renderable at all.
        Assert.NotNull(scene.ModelById(35));
        Assert.NotNull(scene.ModelById(36));

        // Arm 1: below the gate neither generator exists; the pads are just the base floor.
        AdvancePinned(scene, 49, FramesToEvaluateOnce);
        Assert.DoesNotContain(scene.CsacSpawner!.SpawnedUnits, u => u.SourceSlot.Record.Id is 50 or 52);

        // Arm 2: crossing the gate spawns both generators at the pads they belong to, in the same
        // frame the pads open.
        AdvancePinned(scene, 50, FramesToEvaluateOnce);
        Assert.True(heavyTank.IsEnabled);
        Assert.True(aircraft.IsEnabled);
        var tankCue = Assert.Single(scene.CsacSpawner.SpawnedUnits, u => u.SourceSlot.Record.Id == 50);
        Assert.Equal(0x0B, tankCue.EntityType);
        Assert.Equal(35, tankCue.ModelId);
        // Inside pad 47's own trigger box: the player standing on the pad sees it at their feet.
        Assert.InRange(Math.Abs(heavyTank.WorldX - tankCue.X), 0, heavyTank.ExtentX);
        Assert.InRange(Math.Abs(heavyTank.WorldZ - tankCue.Z), 0, heavyTank.ExtentZ);

        var aircraftCue = Assert.Single(scene.CsacSpawner.SpawnedUnits, u => u.SourceSlot.Record.Id == 52);
        Assert.Equal(0x0B, aircraftCue.EntityType);
        Assert.Equal(36, aircraftCue.ModelId);
        Assert.InRange(Math.Abs(aircraft.WorldX - aircraftCue.X), 0, aircraft.ExtentX);
        Assert.InRange(Math.Abs(aircraft.WorldZ - aircraftCue.Z), 0, aircraft.ExtentZ);
    }

    /// <summary>
    /// The same production purchase path on the other solo missions. OVMP and HK carry the same pair of
    /// type-14 pads (47 heavy tank, 51 aircraft) with their own slot-0 scripts, their own <c>Cfun</c>
    /// offsets and their own <c>Csac</c> templates - Csac 7 model 36 and Csac 8 model 41 rather than
    /// CONFT's 37/42 (<c>HeavyUnitRecordCensusTests</c> pins every shipped record). Nothing is forced:
    /// the pads open from their own timer bytecode at score 50 and the buy is the translated L1 word.
    /// </summary>
    [ConftTheory]
    [InlineData("OVMP.MIS", 47, 51, 7, 8, 36, 41)]
    [InlineData("HK.MIS", 47, 51, 7, 8, 36, 41)]
    public void HeavyTankAndAircraftAreBoughtThroughTheSoloFrameOnEachSoloMission(
        string mission, int tankPad, int aircraftPad, int tankUnit, int aircraftUnit,
        int tankModel, int aircraftModel)
    {
        var scene = StartScene(Path.Combine(LevelTerrainTests.FindDisc()!, "PA", mission), out var pads);
        var tank = pads.FindPad(tankPad)!;
        var aircraft = pads.FindPad(aircraftPad)!;
        var walker = new MechBody { X = tank.WorldX, Y = tank.WorldY, Z = tank.WorldZ, Form = 0 };
        scene.AttachWalker(walker);

        // Below the score gate nothing is offered and nothing is bought.
        AdvancePinned(scene, 49, FramesToEvaluateOnce);
        Assert.False(tank.IsEnabled);
        Assert.False(aircraft.IsEnabled);
        Assert.DoesNotContain(scene.CsacSpawner!.SpawnedUnits, u => u.SourceSlot.Record.Id == tankUnit);

        AdvancePinned(scene, 50, FramesToEvaluateOnce);
        Assert.True(tank.IsEnabled);
        Assert.True(aircraft.IsEnabled);

        uint l1 = TranslatedPadWord(PadButtons.L1);
        void Buy(PurchasePad pad, int unitId, int type, int model)
        {
            (walker.X, walker.Y, walker.Z) = (pad.WorldX, pad.WorldY, pad.WorldZ);
            int before = scene.CsacSpawner.SpawnedUnits.Count;
            scene.Objectives!.Score.Score[0] = 50;
            scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);  // release to idle
            scene.Objectives!.Score.Score[0] = 50;
            scene.AdvanceSoloFrame(Dt, 0, l1, AnalogPad.Digital); // fresh press edge
            scene.Objectives!.Score.Score[0] = 50;
            scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);  // the frame the pad gate scans it

            var fire = pad.LastFire ?? throw new InvalidOperationException($"pad {pad.RecordId} did not fire");
            Assert.True(fire is { Triggered: true, Accepted: true }, $"{mission} pad {pad.RecordId} refused the buy");
            Assert.Equal(RpnsVmState.SfxPurchaseAccepted, fire.SfxId);
            Assert.Equal((50, 0), (fire.ScoreBefore, fire.ScoreAfter));
            Assert.Equal(0, pads.VmState.GameSession[RpnsVmState.SessionScoreP1]);
            Assert.Equal(0, scene.Objectives.Score.Score[0]); // SyncToMatchScore wrote the debit back
            var unit = Assert.Single(scene.CsacSpawner.SpawnedUnits.Skip(before),
                u => u.SourceSlot.Record.Id == unitId);
            Assert.Equal(type, unit.EntityType);
            Assert.Equal(model, unit.ModelId);
        }

        Buy(tank, tankUnit, 0x1C, tankModel);
        Buy(aircraft, aircraftUnit, 0x09, aircraftModel);
        // Each unit was launched once: the two buys are the map's only heavy units.
        Assert.Single(scene.CsacSpawner.SpawnedUnits, u => u.SourceSlot.Record.Id == tankUnit);
        Assert.Single(scene.CsacSpawner.SpawnedUnits, u => u.SourceSlot.Record.Id == aircraftUnit);
    }

    /// <summary>
    /// SLIM and JOKE carry the heavy pair at different records - pads 8/10, units Csac 17 (type 0x1C,
    /// model 36 on SLIM and 35 on JOKE) and Csac 24 (type 0x09, model 42 / 41) - and the split frame is
    /// the shipped mode of both maps. P1 buys through the split frame exactly as on the solo maps,
    /// while P2's bank stays at 0 so T31 never opens the other pair.
    /// </summary>
    [ConftTheory]
    [InlineData("SLIM.MIS", 8, 10, 14, 17, 24, 36, 42)]
    [InlineData("JOKE.MIS", 8, 10, 14, 17, 24, 35, 41)]
    public void HeavyTankAndAircraftAreBoughtThroughTheSplitFrameOnEachSplitMission(
        string mission, int tankPad, int aircraftPad, int otherTankPad, int tankUnit, int aircraftUnit,
        int tankModel, int aircraftModel)
    {
        var scene = StartScene(Path.Combine(LevelTerrainTests.FindDisc()!, "PA", mission), out var pads);
        var tank = pads.FindPad(tankPad)!;
        var aircraft = pads.FindPad(aircraftPad)!;
        // Keep P2's base in the active set by standing P2 on its own heavy pad; its bank stays at 0.
        var otherTank = pads.FindPad(otherTankPad)!;
        var walker = new MechBody { X = tank.WorldX, Y = tank.WorldY, Z = tank.WorldZ, Form = 0 };
        scene.AttachWalker(walker);
        scene.EnableSecondPlayer();
        var second = scene.SecondPlayer!;
        (second.X, second.Y, second.Z) = (otherTank.WorldX, otherTank.WorldY, otherTank.WorldZ);
        var score = scene.Objectives!.Score.Score;

        void Frame(uint flags)
        {
            scene.AdvanceSplitFrame(Dt, 0, flags, AnalogPad.Digital, 0, AnalogPad.Digital);
        }

        for (int i = 0; i < FramesToEvaluateOnce; i++)
        {
            score[0] = 49;
            score[1] = 0;
            Frame(0);
        }
        Assert.False(tank.IsEnabled);
        Assert.False(aircraft.IsEnabled);
        Assert.DoesNotContain(scene.CsacSpawner!.SpawnedUnits, u => u.SourceSlot.Record.Id == tankUnit);

        for (int i = 0; i < FramesToEvaluateOnce; i++)
        {
            score[0] = 50;
            score[1] = 0;
            Frame(0);
        }
        Assert.True(tank.IsEnabled);
        Assert.True(aircraft.IsEnabled);

        uint l1 = TranslatedPadWord(PadButtons.L1);
        void Buy(PurchasePad pad, int unitId, int type, int model)
        {
            (walker.X, walker.Y, walker.Z) = (pad.WorldX, pad.WorldY, pad.WorldZ);
            int before = scene.CsacSpawner.SpawnedUnits.Count;
            score[0] = 50;
            score[1] = 0;
            Frame(0);       // release to idle
            score[0] = 50;
            score[1] = 0;
            Frame(l1);      // fresh press edge
            score[0] = 50;
            score[1] = 0;
            Frame(0);       // the frame the pad gate scans it

            var fire = pad.LastFire ?? throw new InvalidOperationException($"pad {pad.RecordId} did not fire");
            Assert.True(fire is { Triggered: true, Accepted: true }, $"{mission} pad {pad.RecordId} refused the buy");
            Assert.Equal(RpnsVmState.SfxPurchaseAccepted, fire.SfxId);
            Assert.Equal((50, 0), (fire.ScoreBefore, fire.ScoreAfter));
            Assert.Equal(0, pads.VmState.GameSession[RpnsVmState.SessionScoreP1]);
            Assert.Equal(0, scene.Objectives.Score.Score[0]); // SyncToMatchScore wrote the debit back
            var unit = Assert.Single(scene.CsacSpawner.SpawnedUnits.Skip(before),
                u => u.SourceSlot.Record.Id == unitId);
            Assert.Equal(type, unit.EntityType);
            Assert.Equal(model, unit.ModelId);
        }

        Buy(tank, tankUnit, 0x1C, tankModel);
        Buy(aircraft, aircraftUnit, 0x09, aircraftModel);
        Assert.Single(scene.CsacSpawner.SpawnedUnits, u => u.SourceSlot.Record.Id == tankUnit);
        Assert.Single(scene.CsacSpawner.SpawnedUnits, u => u.SourceSlot.Record.Id == aircraftUnit);
    }

    /// <summary>
    /// Player 2 buys its own heavy pair through its own input on the split frame - the case no test
    /// exercised before (the P1 split test above parks P2 on its pad with its bank at 0). SLIM and
    /// JOKE carry the P2 pair at pads 14 (heavy tank, script 0x649) and 6 (aircraft, script 0x675),
    /// matched to player entity 16, opened by the T31 one-shot (tEXT 0x346 -&gt; 0x34B) once P2's own
    /// score word 26 is above 49, and spending on Csac 23 (type 28) and Csac 5 (type 9) - the same
    /// models as the mission's P1 pair (36/42 on SLIM, 35/41 on JOKE, read from the disc records by
    /// <see cref="HeavyUnitRecordCensusTests"/>). P1's bank stays at 0 throughout, so T30 never
    /// opens the P1 pair and every debit below is P2's own word 26; the purchase input is P2's
    /// translated L1 in the second pad word of <see cref="LevelScene.AdvanceSplitFrame"/>, which
    /// <c>gRunSessionFrame.c:184-187</c> decodes from P2's own pad and P2's control block then
    /// reads for the pad gate. Firing is armed the way the production host arms it (MenuFlow calls
    /// <see cref="LevelScene.EnableFiring"/>), so P2's word is polled through its own weapon block
    /// each split frame. Nothing is forced: no pad flag, timer field or VM word is written here.
    /// </summary>
    [ConftTheory]
    [InlineData("SLIM.MIS", 14, 6, 23, 5, 36, 42)]
    [InlineData("JOKE.MIS", 14, 6, 23, 5, 35, 41)]
    public void PlayerTwoHeavyTankAndAircraftAreDebitedOnceAndLaunchedThroughTheSplitFrame(
        string mission, int tankPad, int aircraftPad, int tankUnit, int aircraftUnit,
        int tankModel, int aircraftModel)
    {
        var scene = StartScene(Path.Combine(LevelTerrainTests.FindDisc()!, "PA", mission), out var pads);
        var p1Tank = pads.FindPad(8)!;
        var p1Aircraft = pads.FindPad(10)!;
        var tank = pads.FindPad(tankPad)!;
        var aircraft = pads.FindPad(aircraftPad)!;
        Assert.Equal(16, tank.TargetId);
        Assert.Equal(16, aircraft.TargetId);
        // P1 stands on its own heavy pad with its bank at 0; P2 stands on its own tank pad.
        var walker = new MechBody { X = p1Tank.WorldX, Y = p1Tank.WorldY, Z = p1Tank.WorldZ, Form = 0 };
        scene.AttachWalker(walker);
        scene.EnableSecondPlayer();
        scene.EnableFiring();
        var second = scene.SecondPlayer!;
        (second.X, second.Y, second.Z) = (tank.WorldX, tank.WorldY, tank.WorldZ);
        var score = scene.Objectives!.Score.Score;

        void Frame(uint p1Word, uint p2Word) =>
            scene.AdvanceSplitFrame(Dt, 0, p1Word, AnalogPad.Digital, p2Word, AnalogPad.Digital);

        // Below P2's gate nothing opens and nothing is bought, across more than one T31 period.
        for (int i = 0; i < FramesToEvaluateOnce; i++)
        {
            score[0] = 0;
            score[1] = 49;
            Frame(0, 0);
        }
        Assert.False(tank.IsEnabled);
        Assert.False(aircraft.IsEnabled);
        Assert.Null(tank.LastFire);
        Assert.Null(aircraft.LastFire);

        // P2's bank crosses 49: T31 queues 0x7A to tags 14/6 and the next active message 6 opens
        // them. P1's pair never opens - its bank never left 0.
        for (int i = 0; i < FramesToEvaluateOnce; i++)
        {
            score[0] = 0;
            score[1] = 50;
            Frame(0, 0);
        }
        Assert.True(tank.IsEnabled);
        Assert.True(aircraft.IsEnabled);
        Assert.False(p1Tank.IsEnabled);
        Assert.False(p1Aircraft.IsEnabled);

        uint l1 = TranslatedPadWord(PadButtons.L1);
        void Buy(PurchasePad pad, int unitId, int type, int model)
        {
            (second.X, second.Y, second.Z) = (pad.WorldX, pad.WorldY, pad.WorldZ);
            int before = scene.CsacSpawner!.SpawnedUnits.Count;
            score[0] = 0; score[1] = 50;
            Frame(0, 0);       // release to idle
            score[0] = 0; score[1] = 50;
            Frame(0, l1);      // P2's own fresh press edge
            score[0] = 0; score[1] = 50;
            Frame(0, 0);       // the frame the pad gate scans it

            var fire = pad.LastFire ?? throw new InvalidOperationException($"{mission} P2 pad {pad.RecordId} did not fire");
            Assert.True(fire is { Triggered: true, Accepted: true }, $"{mission} P2 pad {pad.RecordId} refused the buy");
            Assert.Equal(RpnsVmState.SfxPurchaseAccepted, fire.SfxId);
            Assert.Equal((50, 0), (fire.ScoreBefore, fire.ScoreAfter));
            Assert.Equal(0, pads.VmState.GameSession[RpnsVmState.SessionScoreP2]);
            Assert.Equal(0, score[1]); // SyncToMatchScore wrote the debit back to P2's bank
            Assert.Equal(0, score[0]); // P1's bank is untouched
            var unit = Assert.Single(scene.CsacSpawner.SpawnedUnits.Skip(before),
                u => u.SourceSlot.Record.Id == unitId);
            Assert.Equal(type, unit.EntityType);
            Assert.Equal(model, unit.ModelId);
        }

        Buy(tank, tankUnit, 0x1C, tankModel);
        Buy(aircraft, aircraftUnit, 0x09, aircraftModel);
        Assert.Single(scene.CsacSpawner!.SpawnedUnits, u => u.SourceSlot.Record.Id == tankUnit);
        Assert.Single(scene.CsacSpawner.SpawnedUnits, u => u.SourceSlot.Record.Id == aircraftUnit);
        // The whole purchase came from P2's own input path: P1's pads never fired and its bank
        // never moved.
        Assert.Null(p1Tank.LastFire);
        Assert.Null(p1Aircraft.LastFire);
        Assert.Equal(0, score[0]);
    }
}
