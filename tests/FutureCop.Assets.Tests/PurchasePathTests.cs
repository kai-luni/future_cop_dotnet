using System.Buffers.Binary;
using System.Globalization;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;
using Xunit.Abstractions;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Tests the retail RPNS purchase VM (<see cref="RpnsScriptVm"/>) and pad system
/// (<see cref="PurchasePadSystem"/>): C golden vector parity against unchanged PS1
/// <c>80069D68.c</c>, price-gate boundary checks across tiers 1/2/30/50, walker-mode gating,
/// and end-to-end <c>CONFT.MIS</c> pad -&gt; VM -&gt; <see cref="CsacUnitSpawner"/> dispatch.
/// </summary>
public sealed class PurchasePathTests
{
    private readonly ITestOutputHelper _output;

    public PurchasePathTests(ITestOutputHelper output) => _output = output;

    private static readonly string[] OutputFields =
    {
        "ret", "s25", "s26", "s27", "s28", "s29", "s30",
        "varVal", "sfx", "spwCnt", "spwId", "spwCmd", "spwArg2", "evtId",
    };

    public static IEnumerable<object[]> GoldenRows()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "golden", "rpns-purchase.vectors");
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length != 2 + 9 + 1 + OutputFields.Length || words[11] != "->")
                throw new FormatException($"Invalid rpns-purchase vector: {line}");
            yield return new object[]
            {
                words[0],
                Convert.FromHexString(words[1]),
                Array.ConvertAll(words[2..11], ParseInt),
                Array.ConvertAll(words[12..], ParseInt),
            };
        }
    }

    private static int ParseInt(string s) =>
        int.Parse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    [Fact]
    public void GoldenFixtureHasAllSixteenPurchaseCasesAndTheOp47Case() =>
        Assert.Equal(17, GoldenRows().Count());

    [Theory]
    [MemberData(nameof(GoldenRows))]
    public void RpnsScriptVm_MatchesOriginalMips(string name, byte[] script, int[] input, int[] expected)
    {
        int spwCount = 0, spwId = -1, spwCmd = -1, spwArg2 = -1, evtId = -1;
        var state = new RpnsVmState
        {
            OnSpawnerCommandById = (id, cmd, arg2) =>
            {
                spwCount++;
                spwId = id;
                spwCmd = cmd;
                spwArg2 = arg2;
            },
            OnAppendEvent = id => evtId = id,
        };

        state.GameSession[RpnsVmState.SessionScoreP1] = input[0];
        state.GameSession[RpnsVmState.SessionScoreP2] = input[1];
        state.GameSession[RpnsVmState.SessionTanksP1] = input[2];
        state.GameSession[RpnsVmState.SessionHelisP1] = input[3];
        state.GameSession[RpnsVmState.SessionTanksP2] = input[4];
        state.GameSession[RpnsVmState.SessionHelisP2] = input[5];
        int varIdx = input[6];
        state.ScriptVars[varIdx] = input[7];
        state.GameSession[RpnsVmState.SessionPlayerCount] = input[8];

        int ret = RpnsScriptVm.Execute(script, state);

        int[] actual =
        {
            ret,
            state.GameSession[RpnsVmState.SessionScoreP1],
            state.GameSession[RpnsVmState.SessionScoreP2],
            state.GameSession[RpnsVmState.SessionTanksP1],
            state.GameSession[RpnsVmState.SessionHelisP1],
            state.GameSession[RpnsVmState.SessionTanksP2],
            state.GameSession[RpnsVmState.SessionHelisP2],
            state.ScriptVars[varIdx],
            state.SessionPointerBank[RpnsVmState.PointerBankSfxSlot],
            spwCount, spwId, spwCmd, spwArg2, evtId,
        };

        var diffs = OutputFields.Select((f, i) => (f, i))
            .Where(x => actual[x.i] != expected[x.i])
            .Select(x => $"{x.f}: expected {expected[x.i]}, got {actual[x.i]}").ToArray();
        Assert.True(diffs.Length == 0, $"{name}: {string.Join(", ", diffs)}");
    }

    [RetailFact]
    public void ConftMis_LoadsPurchasePadsAndSpawnsHeliAndTankAndDreadnought()
    {
        byte[] bytes = File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!);
        var records = MissionEntities.Parse(bytes);
        var registry = new MapObjectRegistry();
        registry.InitMissionSpawnState();
        registry.LiveObjects.Allocate();
        var spawner = new CsacUnitSpawner(registry);
        spawner.RegisterFromRecords(records, r => MissionEntities.ReadSpawnerParameters(bytes, r));

        var purchase = PurchasePadSystem.LoadFromMission(bytes, spawner);
        Assert.NotNull(purchase);
        Assert.Equal(1808, purchase!.Pool.Length);

        // Main-base P1 helipad (Cact 106, type 95, cost 1 -> Csac 34)
        var heliPad = purchase.FindPad(106);
        Assert.NotNull(heliPad);
        Assert.Equal(PurchasePadKind.MapZone, heliPad!.Kind);
        Assert.True(heliPad.RequiresWalkerMode);
        Assert.True(heliPad.IsEnabled);

        // Hover mode (unkAC->unk40 != 0) must not trigger the pad (80031C74.c:102)
        purchase.VmState.GameSession[RpnsVmState.SessionScoreP1] = 5;
        var hoverRes = purchase.TryTriggerPad(heliPad, new PlayerTarget(12, 0, 0, 0, 0, busy: true));
        Assert.False(hoverRes.Triggered);
        Assert.Equal(5, purchase.VmState.GameSession[RpnsVmState.SessionScoreP1]);

        // Walker mode triggers purchase: deducts 1, increments P1 helis, queues burst on Csac 34
        var walkRes = purchase.TryTriggerPad(heliPad, new PlayerTarget(12, 0, 0, 0, 0, busy: false));
        Assert.True(walkRes.Triggered);
        Assert.True(walkRes.Accepted);
        Assert.Equal(RpnsVmState.SfxPurchaseAccepted, walkRes.SfxId);
        Assert.Equal(4, walkRes.ScoreAfter);
        Assert.Equal(1, purchase.VmState.GameSession[RpnsVmState.SessionHelisP1]);
        Assert.Equal(1, spawner.Drain(1));
        Assert.Equal(34, spawner.SpawnedUnits[^1].SourceSlot.Record.Id);

        // Main-base P1 tankpad (Cact 107, type 95, cost 1 -> ScriptVars[11]++ -> Cfun T18 -> Csac 75)
        // T18 has raw period 202 -> scaled 202 * 5 = 1010 (80049420.c:85-92), fires only at remaining < 0 (80049564.c:51).
        var tankPad = purchase.FindPad(107)!;
        var tankRes = purchase.TryTriggerPad(tankPad, new PlayerTarget(12, 0, 0, 0, 0, busy: false));
        Assert.True(tankRes.Accepted);
        Assert.Equal(3, tankRes.ScoreAfter);
        Assert.Equal(1, purchase.VmState.ScriptVars[11]);
        var t18 = purchase.Timers[18];
        Assert.Equal(1010, t18.Period);
        Assert.InRange(t18.Remaining, 0, 1009);
        int remToZero = t18.Remaining;
        purchase.TickTimers(remToZero); // remaining == 0 must NOT fire (80049564.c:51)
        Assert.Equal(0, t18.Remaining);
        Assert.Equal(1, purchase.VmState.ScriptVars[11]);
        purchase.TickTimers(1); // remaining == -1 < 0 fires and wraps to 1009
        Assert.Equal(1009, t18.Remaining);
        Assert.Equal(0, purchase.VmState.ScriptVars[11]);
        Assert.True(spawner.Drain(1) >= 1);
        Assert.Contains(spawner.SpawnedUnits, u => u.SourceSlot.Record.Id == 75);

        // Outpost P1 tankpad (Cact 150, type 14): starts disabled (bit 0x10); cmd 0x7A enables it and deducts 30
        var outpostPad = purchase.FindPad(150)!;
        Assert.False(outpostPad.IsEnabled);
        purchase.VmState.GameSession[RpnsVmState.SessionScoreP1] = 35;
        purchase.ApplyPadCommand7A(outpostPad, arg: 1);
        Assert.True(outpostPad.IsEnabled);
        Assert.Equal(5, purchase.VmState.GameSession[RpnsVmState.SessionScoreP1]);

        // Now trigger outpost pad (cost 2)
        var outRes = purchase.TryTriggerPad(outpostPad, new PlayerTarget(12, 0, 0, 0, 0, busy: false), frameTime: 100);
        Assert.True(outRes.Accepted);
        Assert.Equal(3, outRes.ScoreAfter);
        Assert.Equal(1, purchase.VmState.ScriptVars[0]);

        // Dreadnought pad (Cact 47, type 14, cost 50 -> Csac 7)
        var dreadPad = purchase.FindPad(47)!;
        Assert.False(dreadPad.IsEnabled);
        purchase.ApplyPadCommand7A(dreadPad, arg: 1);
        purchase.VmState.GameSession[RpnsVmState.SessionScoreP1] = 50;
        var dreadRes = purchase.TryTriggerPad(dreadPad, new PlayerTarget(12, 0, 0, 0, 0, busy: false), frameTime: 200);
        Assert.True(dreadRes.Accepted);
        Assert.Equal(0, dreadRes.ScoreAfter);
        Assert.Equal(1, purchase.VmState.ScriptVars[18]);
        Assert.True(spawner.Drain(1) >= 1);
        Assert.Contains(spawner.SpawnedUnits, u => u.SourceSlot.Record.Id == 7);
    }

    [Fact]
    public void MatchScoreSync_RoundTripsBothScoreWords()
    {
        var pool = new RpnsPool(Convert.FromHexString("991080239c1094252c140ea2c7803cbf831e99199c150804c9831e00"));
        var pad = new PurchasePad(106, PurchasePadKind.MapZone, 0, 0, 0, 100, 100, 100, 0x06, 12, 2, 0, -1);
        var sys = new PurchasePadSystem(pool, pads: new[] { pad });
        var score = new MatchScore(1, 2, 1, 12, 1);
        score.Score[0] = 3;
        score.Score[1] = 7;

        sys.SyncFromMatchScore(score);
        var res = sys.TryTriggerPad(pad, new PlayerTarget(12, 0, 0, 0, 0, busy: false));
        sys.SyncToMatchScore(score);

        Assert.True(res.Accepted);
        Assert.Equal(2, score.Score[0]);
        Assert.Equal(7, score.Score[1]);
    }

    /// <summary>
    /// Finding 3 of the review: the type-14 walk of 8003151C.c:105-122 tests <i>every</i> player entity
    /// of D_8009FA58, not only the P1 body. Slot 1 is the P2 entity (obj+0x14 = 16 in CONFT.MIS), and
    /// <see cref="LevelScene.AttachSecondPlayer"/> is what registers it. The observable is the pad's
    /// own <see cref="PurchasePad.LastTriggerFrame"/>: a pad accepts only the player inside its box, so
    /// a P1 body parked 0x200000 world units away never makes the pad fire, while the P2 body standing
    /// on the pad does — with the same pad, the same script offset and no second candidate.
    /// </summary>
    [RetailFact]
    public void SecondPlayerEntityDrivesTheType14TriggerWalk()
    {
        string path = LevelSceneRetirementTests.FindMission()!;

        // Negative arm: the type-14 pad is marked, P1 is far away and no P2 is registered. The pad
        // walk (and with it D_8009FA58) runs only with the spawner enabled and a walker attached.
        var solo = new LevelScene(path) { EnableCsacSpawner = true };
        solo.EnableObjectives();
        var soloPads = solo.PurchasePads!;
        solo.AttachWalker(new MechBody { X = 0x200000, Y = 0, Z = 0x200000, Form = 0 });
        int marked = -1;
        foreach (var candidate in soloPads.Pads)
        {
            if (candidate.Kind != PurchasePadKind.TriggerAttachment || !candidate.IsEnabled) continue;
            if (soloPads.Pads.Any(p => p != candidate && p.Kind == PurchasePadKind.MapZone && p.RecordId == candidate.RecordId)) continue;
            marked = candidate.RecordId;
            break;
        }
        Assert.True(marked >= 0, "CONFT has no standalone type-14 pad");
        var pad = soloPads.FindPad(marked)!;
        solo.AdvanceSkyCaptain(RetailClock.TicksPerFrame);
        Assert.Single(solo.PlayerTargets);                               // D_8009FA58: P1 only
        int frameAfterSolo = pad.LastTriggerFrame;

        // Positive arm: the same pad, the same far P1, and P2 standing on it.
        var dual = new LevelScene(path) { EnableCsacSpawner = true };
        dual.EnableObjectives();
        var dualPads = dual.PurchasePads!;
        dual.AttachWalker(new MechBody { X = 0x200000, Y = 0, Z = 0x200000, Form = 0 });
        var pad2 = dualPads.FindPad(marked)!;
        dual.AttachSecondPlayer(new MechBody { X = pad2.WorldX, Y = pad2.WorldY, Z = pad2.WorldZ, Form = 0 }, 16);
        // The type-14 pad gates on the L1 special phase of the CONTACTED player's own control block
        // (8002F8B8.c:110-125 sweeps each D_8009FA58 entry's unkAC->unk40). P2 is the buyer here, so
        // drive P2's own translated word (WeaponInput.SpecialMask, the L1 bit func_800576A8 produces)
        // through SecondHeldPadWord; this frame's player update decodes it into P2's phase. P1 stays
        // far away with no word of its own, so it can never stand in for P2's edge.
        dual.SecondHeldPadWord = WeaponInput.SpecialMask;
        dual.AdvanceWalker(0, 0, AnalogPad.Digital);
        dual.AdvanceSkyCaptain(RetailClock.TicksPerFrame);

        // D_8009FA58 now carries both entities (80031DE8.c:19): the P1 actor and the P2 actor 16.
        Assert.Equal(2, dual.PlayerTargets.Count);
        Assert.Contains(dual.PlayerTargets, t => t.RecordId == 16);
        Assert.Contains(dual.PlayerTargets, t => t.RecordId == dual.Actor.Id);
        // 8003151C.c:115 stamps the frame of the accepted test on the pad; the P2 entity supplied it.
        Assert.NotEqual(frameAfterSolo, pad2.LastTriggerFrame);
        Assert.Equal(dual.PurchaseFrameTime, pad2.LastTriggerFrame);
    }

    /// <summary>
    /// The scene walk of a map zone (func_80031DE8, 80031DE8.c:85-204): node 106 caches a D_800A8F90
    /// candidate of its node id 12 (:119-144, 106 is <c>id == 12</c> at tACT +0x1C, 800319D4.c:137)
    /// and tests it against its box every frame (:159-168 / 80031C74.c:84-100). Its script slot 0 is
    /// the raw RPNS offset 0, which is the pool's first script - the P1 helipad purchase body: the
    /// loader rebases the request's +0x24 word by the pool base before the zone loader copies it into
    /// <c>node-&gt;script</c> (gLoadQueuedAssets.c:145, gRegisterResourceWithBias.c:29,
    /// gLoadMapZone.c:115), so <c>node-&gt;script != 0</c> (gTestMapZoneTrigger.c:106) holds and the
    /// fire buys a helicopter (Csac 34) for one point of the session score.
    /// The old test read the score of a hover walker over the pad; the player is only ever a
    /// <i>candidate</i> of the scan now, never the tested target by its own right.
    /// </summary>
    [RetailFact]
    public void SceneWalkerPurchaseSpawnsHelicopterInTheSameTick()
    {
        string path = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(path) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        var pads = scene.PurchasePads!;
        var pad = pads.FindPad(106)!;
        var walker = new MechBody { X = pad.WorldX, Y = pad.WorldY, Z = pad.WorldZ, Form = 1 };
        scene.AttachWalker(walker);
        scene.Objectives!.Score.Score[0] = 5;

        // A busy candidate (hover mode, unkAC->unk40 != 0) is rejected by the flag-4 gate of
        // 80031C74.c:102: the node caches it, its box test runs and nothing fires.
        var player = new PlayerTarget(12, pad.WorldX, pad.WorldY, pad.WorldZ, busy: true);
        scene.AddMapZoneCandidate(player);
        Assert.True(ReferenceEquals(player, scene.MapZoneTargetOf(pad)));
        scene.AdvanceSkyCaptain(RetailClock.TicksPerFrame);
        Assert.Equal(5, scene.ScoreSession(new HudSession()).Score0);
        Assert.DoesNotContain(scene.CsacSpawner!.SpawnedUnits, u => u.SourceSlot.Record.Id == 34);
        Assert.Null(pad.LastFire);

        // Walker form, same cached target: the box test passes, the gate opens and 80031C74.c:104-115
        // runs the pool's helipad script: one point spent, one helicopter counted and spawned. The
        // node keeps flag 2 (:176-184 keeps it linked).
        player.Busy = false;
        walker.Form = 0;
        scene.AdvanceSkyCaptain(RetailClock.TicksPerFrame);
        var fire = pad.LastFire ?? throw new InvalidOperationException("zone 106 did not fire");
        Assert.Equal(12, pad.MapZoneTargetId);
        Assert.True(fire.Triggered);
        Assert.True(fire.Accepted);                                      // the helipad script bought
        Assert.Equal(63, fire.SfxId);                                    // purchase sfx
        Assert.Equal((5, 4), (fire.ScoreBefore, fire.ScoreAfter));       // one point spent
        Assert.Equal(1, pads.VmState.GameSession[RpnsVmState.SessionHelisP1]);
        // The counted helicopter is queued by the script in this tick; the next update's spawner
        // drain turns the queued burst into the live Csac 34 unit.
        scene.AdvanceSkyCaptain(RetailClock.TicksPerFrame);
        Assert.Contains(scene.CsacSpawner.SpawnedUnits, u => u.SourceSlot.Record.Id == 34);
        Assert.False(scene.IsMapZoneReleased(pad));                      // flags 2: the node stays linked
    }

    /// <summary>
    /// The normally drawn frame has no debug pad outlines, but the player's helipad node
    /// still fires and the HUD session carries the play mode. Node 106 stands on
    /// (-480, 0, 871944) with flag 2: the box test of 80031C74.c:84-100 accepts the player every
    /// frame, :104-115 returns 1, and the script of :106-108 runs - slot 0 is the raw RPNS offset 0,
    /// the pool's first script (the helipad purchase body), because the loader rebases the request's
    /// +0x24 word by the pool base before the zone loader copies it into <c>node-&gt;script</c>
    /// (gLoadQueuedAssets.c:145, gRegisterResourceWithBias.c:29, gLoadMapZone.c:115). So the fire of
    /// the first frame spends one point, counts one helicopter and spawns Csac 34.
    /// </summary>
    [RetailFact]
    public void SceneKeepsPadDetectionAndScoreSessionWithoutDebugOutlines()
    {
        string path = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(path) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        var pads = scene.PurchasePads!;
        var pad = pads.FindPad(106)!;
        // Original C leaf_systems ls_test_map_zone: the loader frees the source object
        // after publishing the trigger node; the node survives, not a live actor.
        Assert.DoesNotContain(scene.ObjectRegistry.LiveObjects.Entries, entry => entry.Id == 106);
        var walker = new MechBody { X = pad.WorldX, Y = pad.WorldY, Z = pad.WorldZ, Form = 0 };
        scene.AttachWalker(walker);
        scene.Objectives!.Score.Score[0] = 5;

        // The bought helicopter spawns airborne (high Y where the retail ground chase eye sits
        // below it looking down); restore the controlled caller elevation/boom for this unit-draw
        // inspection (same fixture pin as the other controlled-camera checks in this class).
        scene.UseOrbitElevationAndBoomForTests = true;
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.Equal(0, scene.SpawnedUnitPrimitives);
        Assert.Equal(0, scene.PadMarkerLines);

        // The walker itself is the node-12 candidate (obj+0x14 of the player entity is its record id
        // 12, PlayerTarget), standing on the pad centre.
        scene.AddMapZoneCandidate(new PlayerTarget(12, pad.WorldX, pad.WorldY, pad.WorldZ));
        Assert.Equal(12, scene.MapZoneTargetOf(pad)?.RecordId);
        scene.AdvanceSkyCaptain(RetailClock.TicksPerFrame);
        var fire = pad.LastFire ?? throw new InvalidOperationException("zone 106 did not fire");
        Assert.True(fire.Triggered);
        Assert.True(fire.Accepted);                                      // the helipad script bought
        Assert.Equal((5, 4), (fire.ScoreBefore, fire.ScoreAfter));

        // The stay node fires again on the next frame as well (800616A0 ahead of the node walk,
        // 80031DE8.c:90) and buys a second helicopter: the flagged Csac 34 spawner drains the
        // purchase burst into a live unit.
        scene.AdvanceSkyCaptain(RetailClock.TicksPerFrame);
        Assert.Contains(scene.CsacSpawner!.SpawnedUnits, u => u.SourceSlot.Record.Id == 34);
        // The bought helicopter is a live unit of D_800A8F90 now, so the normally drawn frame emits
        // its faces - the same Render the zero-primitive assertion above ran, with the camera on the
        // unit because the pad's spawn point is not the pad's own frame.
        var bought = scene.CsacSpawner!.SpawnedUnits.Single(u => u.SourceSlot.Record.Id == 34);
        walker.X = bought.X;
        walker.Y = bought.Y;
        walker.Z = bought.Z;
        scene.AttachWalker(walker);
        // The bought helicopter spawns airborne (high Y where the retail ground chase eye sits
        // below it looking down); restore the controlled caller elevation/boom for this unit-draw
        // inspection (same fixture pin as the other controlled-camera checks in this class).
        scene.UseOrbitElevationAndBoomForTests = true;
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.True(scene.SpawnedUnitPrimitives > 0,
            "the bought unit drew " + scene.SpawnedUnitPrimitives + " primitives");

        var session = scene.ScoreSession(new HudSession());
        Assert.Equal((1, 3), (session.Mode, session.Score0));
        Assert.Equal(3, pads.VmState.GameSession[RpnsVmState.SessionScoreP1]);
        Assert.Equal(2, pads.VmState.GameSession[RpnsVmState.SessionHelisP1]);
    }

    [ConftFact]
    public void TheGreenPadOutlineRequiresExplicitOptInForEachFrame()
    {
        var (scene, _) = SceneWithOnlyThisPadMarked(106);
        var camera = new LevelCamera(0.0, 20.0, 0x1200);

        scene.Render(camera);
        Assert.Equal(0, scene.PadMarkerLines);
        byte[] normal = scene.Rgb.ToArray();

        scene.ShowPadMarkers = true;
        scene.Render(camera);
        Assert.Equal(4, scene.PadMarkerLines);
        byte[] green = { 0x40, 0xFF, 0x40 };
        Assert.Contains(Enumerable.Range(0, LevelScene.Width * LevelScene.Height), i =>
            scene.Rgb.AsSpan(i * 3, 3).SequenceEqual(green) &&
            !normal.AsSpan(i * 3, 3).SequenceEqual(green));

        scene.ShowPadMarkers = false;
        scene.Render(camera);
        Assert.Equal(0, scene.PadMarkerLines);
        Assert.Equal(normal, scene.Rgb);
    }

    [RetailFact]
    public void PadMarkersExcludeNonWalkerZones()
    {
        var (scene, zone) = SceneWithOnlyThisPadMarked(235);
        scene.ShowPadMarkers = true;
        var camera = new LevelCamera(0.0, 20.0, 0x6000);
        Assert.Equal(PurchasePadKind.MapZone, zone.Kind);
        Assert.False(zone.RequiresWalkerMode);
        scene.Render(camera);
        Assert.Equal(0, scene.PadMarkerLines);

        zone.Flags |= 4;
        scene.Render(camera);
        Assert.Equal(4, scene.PadMarkerLines);
    }

    [RetailFact]
    public void PadMarkersCullAtTheHorizontalDistanceLimit()
    {
        var (scene, pad) = SceneWithOnlyThisPadMarked(152);
        scene.ShowPadMarkers = true;
        // Record-driven camera: controlled caller camera for the cull-boundary pins; the steep fixture
        // elevation keeps the pad projecting inside the 0x38000 box so the boundary is reachable,
        // and once the walker is attached the drawn view would otherwise take elevation and boom
        // from the chase record - the attribution switch restores the caller elevation and boom
        // (the record yaw still drives).
        scene.UseOrbitElevationAndBoomForTests = true;
        var camera = new LevelCamera(0.0, 70.0, 0x6000);
        foreach (var (dx, dz) in new[] { (1, 0), (0, 1) })
        {
            var walker = scene.Walker!;
            walker.X = pad.WorldX + dx * 0x37FFF;
            walker.Z = pad.WorldZ + dz * 0x37FFF;
            scene.AttachWalker(walker);
            scene.Render(camera);
            Assert.Equal(6, scene.PadMarkerLines);

            for (int distance = 0x38000; distance <= 0x38001; distance++)
            {
                walker.X = pad.WorldX + dx * distance;
                walker.Z = pad.WorldZ + dz * distance;
                scene.AttachWalker(walker);
                scene.Render(camera);
                Assert.Equal(0, scene.PadMarkerLines);
            }
        }
    }

    [RetailFact]
    public void RaisedPadMarkerDrawsAtThePlatformHeight()
    {
        var (scene, _) = SceneWithOnlyThisPadMarked(152);
        scene.ShowPadMarkers = true;
        // Record-driven camera: controlled caller camera for the projected marker rows ("with this camera"
        // below); once the walker is attached the drawn view takes elevation and boom from the
        // chase record, so the attribution switch restores the caller elevation and boom (the
        // record yaw still drives).
        scene.UseOrbitElevationAndBoomForTests = true;
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        scene.Render(camera);
        Assert.Equal(6, scene.PadMarkerLines);

        // The extent of the yellow outline with this camera on CONFT's raised platform.
        byte[] markerColour = { 0xFF, 0xD0, 0x20 };
        var yellow = Enumerable.Range(0, LevelScene.Width * LevelScene.Height)
            .Where(i => scene.Rgb.AsSpan(i * 3, 3).SequenceEqual(markerColour))
            .ToArray();
        Assert.NotEmpty(yellow);
        Assert.Equal((124, 178), (yellow.First() / LevelScene.Width, yellow.Last() / LevelScene.Width));
    }

    [RetailFact]
    public void RaisedPadTriggerUsesThePlatformHeight()
    {
        var (scene, pad) = SceneWithOnlyThisPadMarked(152);
        int ground = LevelGround.Height(scene.Map, pad.WorldX, 0x100000, pad.WorldZ, out _);
        Assert.True(ground > 0);
        Assert.Equal(ground, pad.WorldY); // the load snapped the trigger to the platform surface
        // The retail bind state for the pair test: gInitEntityBase.c:143 -> func_80013BD8 copies
        // gIdentityMatrix into obj+0x2C (gBindModelInstanceWithMatrix.c:55-64; MechSpawn.cs:47-48),
        // so the walker's obj+0x5C is the basis transform of its frame record
        // (gUpdatePlayerEntity.c:281-286) and the narrow phase sees a real basis.
        var walker = scene.Walker!;
        walker.Basis[0] = walker.Basis[4] = walker.Basis[8] = 0x10000;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital); // publish D_8009FA58
        var player = Assert.Single(scene.PlayerTargets);

        // The production type-14 gate (LevelScene.Type14PadPairGate, the predicate
        // AdvancePurchasePads runs) measures the walker's obj+0x5C against the pad's platform-height
        // coord. On the platform it accepts; one GTE word (16 units) below the top it still accepts;
        // from ground + ExtentY - 15 up it rejects. The height sum (614 + 189) << 4 = 12848 is
        // strict (800620D8.c:94) and obj+0x5C quantizes to 16-unit words through the GTE transform
        // (func_80010750/func_80010234), so the body-term top lands between ground + ExtentY - 16
        // and ground + ExtentY rather than at the old per-axis box's exact ground + ExtentY - 1.
        (walker.X, walker.Y, walker.Z) = (pad.WorldX, ground, pad.WorldZ);
        Assert.True(scene.Type14PadPairGate(pad, player));
        (walker.X, walker.Y, walker.Z) = (pad.WorldX, ground + pad.ExtentY - 16, pad.WorldZ);
        Assert.True(scene.Type14PadPairGate(pad, player));
        (walker.X, walker.Y, walker.Z) = (pad.WorldX, ground + pad.ExtentY - 15, pad.WorldZ);
        Assert.False(scene.Type14PadPairGate(pad, player));
        (walker.X, walker.Y, walker.Z) = (pad.WorldX, ground + pad.ExtentY, pad.WorldZ);
        Assert.False(scene.Type14PadPairGate(pad, player));
    }

    [ConftFact]
    public void LoadSnapsBothPadTypesToTheSelectedLowerSurface()
    {
        byte[] mission = File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!);
        var map = LevelMap.FromBytes(mission);
        var layeredTile = (
            from x in Enumerable.Range(0, (map.Header.Height - 1) * 16).Select(i => (i << 13) + 0x1000)
            from z in Enumerable.Range(0, (map.Header.Width - 1) * 16).Select(i => (i << 13) + 0x1000)
            let lower = LevelGround.PlacementHeight(map, x, z, -2)
            where lower.HasValue && lower < LevelGround.Height(map, x, 0x100000, z, out _)
            select (X: x, Z: z, Y: lower.Value)).First();

        foreach (var record in MissionEntities.Parse(mission).Where(r => r.Id is 106 or 152))
        {
            var source = mission.AsSpan(record.ChunkOffset + 8);
            BinaryPrimitives.WriteInt32LittleEndian(source[8..], layeredTile.X);
            BinaryPrimitives.WriteInt32LittleEndian(source[16..], layeredTile.Z);
            if (record.Type == 95)
                source[0x1A] = 1;
            else
                BinaryPrimitives.WriteInt16LittleEndian(source[0x26..], 1);
        }

        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, mission);
            var scene = new LevelScene(path);
            scene.EnableObjectives();
            // 800319D4.c:131–132 stores the selected surface height in a signed halfword.
            int mapZoneY = unchecked((short)(layeredTile.Y >> 8)) << 8;
            Assert.Equal(mapZoneY, scene.PurchasePads!.FindPad(106)!.WorldY);
            Assert.Equal(layeredTile.Y, scene.PurchasePads.FindPad(152)!.WorldY);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [RetailFact]
    public void RetiredClaimPadDisappearsFromMarkers()
    {
        var (scene, _) = SceneWithOnlyThisPadMarked(152);
        scene.ShowPadMarkers = true;
        scene.Objectives!.Score.Score[0] = 100;
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        scene.Render(camera);
        Assert.Equal(6, scene.PadMarkerLines);
        scene.AdvanceWalker(0, 0x02000000, AnalogPad.Digital);
        scene.AdvanceSkyCaptain(RetailClock.TicksPerFrame);
        // The claim frame only queues cmd 0x7A; the pads open and their slot-2 script deducts the 30
        // credits on the next frame (8004DA84.c:57-63, then gProcessTriggerEntityCommands.c:52-84).
        Assert.Equal(100, scene.ScoreSession(new HudSession()).Score0);
        scene.AdvanceSkyCaptain(RetailClock.TicksPerFrame);
        Assert.Equal(70, scene.ScoreSession(new HudSession()).Score0);
        scene.Render(camera);
        Assert.Equal(0, scene.PadMarkerLines);
    }

    private static (LevelScene Scene, PurchasePad Pad) SceneWithOnlyThisPadMarked(int tag)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        var pad = scene.PurchasePads!.FindPad(tag)!;
        foreach (var other in scene.PurchasePads.Pads)
            if (other != pad) other.Flags &= unchecked((byte)~4);
        int ground = LevelGround.Height(scene.Map, pad.WorldX, 0x100000, pad.WorldZ, out _);
        scene.AttachWalker(new MechBody { X = pad.WorldX, Y = ground, Z = pad.WorldZ, Form = 0 });
        return (scene, pad);
    }

    [RetailFact]
    public void ScenePostCaptureRunsTheRealOutpostScriptBeforeNotifyingObservers()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableObjectives();
        var field = scene.Objectives!;
        var objective = field.Objectives.Single(o => o.Id == 41);
        Assert.Equal(1595, objective.Script);
        field.Score.Score[0] = 35;

        // RPNS at 1595 is BF 83 1E 00: store 63 in pointer-bank word 3.
        var vm = scene.PurchasePads!.VmState;
        Assert.Equal(0, vm.SessionPointerBank[3]);
        var observed = new List<(int ObjectiveId, int ClaimantId, int Score, int ScriptValue)>();
        scene.OnPostCaptureScript = (o, claimantId) =>
            observed.Add((o.Id, claimantId, field.Score.Score[0], vm.SessionPointerBank[3]));

        Assert.Equal(1, field.Offer(objective,
            new CaptureCandidate(12, 1, 1, objective.X, objective.Y, objective.Z, 0)));
        Assert.Equal(36, field.Score.Score[0]);
        Assert.Equal(new[] { (41, 12, 36, 63) }, observed);
    }

    [RetailFact]
    public void SceneWalkerClaimsHelipadOnlyOnceAcrossSixFrames()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        var claim = scene.PurchasePads!.FindPad(152)!;
        var tankPad = scene.PurchasePads.FindPad(150)!;
        var helipad = scene.PurchasePads.FindPad(151)!;
        Assert.False(tankPad.IsEnabled);
        Assert.False(helipad.IsEnabled);
        var entity = Assert.Single(scene.Entities!.Units.Where(e => e.RecordId == claim.RecordId));
        Assert.NotEqual(0, entity.RuntimeId);
        scene.AttachWalker(new MechBody { X = claim.WorldX, Y = claim.WorldY, Z = claim.WorldZ, Form = 0 });
        scene.Objectives!.Score.Score[0] = 100;

        var frames = new List<(int Score, int Total1, int Total2)>();
        // Frame 1 fires the claim but only queues cmd 0x7A, so the 30-credit slot-2 deduction of the
        // opened pads (80031004.c:65-78) and the capture totals land on frame 2; six further frames
        // still show the spent claim, i.e. the helipad is claimed once.
        for (int frame = 0; frame <= 7; frame++)
        {
            if (frame > 0)
            {
                // Purchase pads gate on the L1 special phase (80031C74.c:102 / 8002F8B8.c:122);
                // decode the translated L1 word through the walker so AdvanceSkyCaptain's pad scan
                // sees the press edge on frame 1 and the held phase (blocked) on the rest.
                scene.AdvanceWalker(0, 0x02000000, AnalogPad.Digital);
                scene.AdvanceSkyCaptain(RetailClock.TicksPerFrame);
            }
            var session = scene.ScoreSession(new HudSession());
            frames.Add((session.Score0, session.Total1, session.Total2));
            _output.WriteLine($"Frame {frame}: Score0={session.Score0} Total1={session.Total1}");
        }

        Assert.True(tankPad.IsEnabled);
        Assert.True(helipad.IsEnabled);
        Assert.Equal(new[] { (100, 0, 0), (100, 0, 0) }.Concat(Enumerable.Repeat((70, 1, 0), 6)), frames);
        Assert.Equal(0, entity.RuntimeId);
        Assert.Equal(LiveEntity.ResetFlag, entity.Flags & (LiveEntity.ResetFlag | LiveEntity.NoRetireScriptFlag));

        scene.EnableMechMovement();
        scene.AdvanceWalker(1, 0, AnalogPad.Digital);
        Assert.DoesNotContain(entity, scene.Entities.Units);
    }

    [ConftFact]
    public void ConftWalkerClaimRetiresEveryTaggedEntity()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        scene.EnableMechMovement();
        var pads = scene.PurchasePads!;
        var claim = pads.FindPad(152)!;
        var world = scene.Entities!;
        var field = scene.Objectives!;
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (claim.WorldX, claim.WorldY, claim.WorldZ);
        Assert.Equal(0, walker.Form);
        field.Score.Score[0] = 100;

        int[] outpostTags = { 113, 119 };
        Assert.All(outpostTags, tag =>
        {
            Assert.Equal(2, world.Units.Count(e => e.RecordId == tag && e.RuntimeId != 0));
            Assert.Single(field.Objectives.Where(o => o.Id == tag));
        });
        var retireTags = new HashSet<int>();
        var dispatch = pads.VmState.OnCommandByTag;
        pads.VmState.OnCommandByTag = (tag, op, arg) =>
        {
            if (op == 0x3D) retireTags.Add(tag);
            dispatch?.Invoke(tag, op, arg);
        };

        var liveAfterClaim = Array.Empty<LiveEntity>();
        bool claimed = false;
        for (int frame = 0; frame <= 6; frame++)
        {
            if (frame > 0)
            {
                // The claim pad gates on the L1 special phase (8002F8B8.c:122 via 8003151C's
                // flag-0x04 arg), so the walker must drive the translated L1 word for the pad to fire.
                // One frame earlier than before todo 204: the claim now only queues cmd 0x7A, so the
                // pads open one frame later (8004DA84.c:57-63 -> gProcessTriggerEntityCommands.c:52-84)
                // and the one-shot group-50 burst of tEXT+824 still finds the freed slots.
                scene.AdvanceWalker(1, 0x02000000, AnalogPad.Digital);
                scene.AdvanceSkyCaptain(RetailClock.TicksPerFrame);
            }
            if (!claimed && claim.IsRetired)
            {
                claimed = true;
                liveAfterClaim = world.Units.Where(e => e.RuntimeId != 0 && retireTags.Contains(e.RecordId)).ToArray();
            }
            _output.WriteLine($"Frame {frame}: score={field.Score.Score[0]}, pad152.IsRetired={claim.IsRetired}, " +
                string.Join("; ", outpostTags.Select(tag =>
                    $"tag={tag} units={world.Units.Count(e => e.RecordId == tag)} " +
                    $"live={world.Units.Count(e => e.RecordId == tag && e.RuntimeId != 0)} " +
                    $"objectives={field.Objectives.Count(o => o.Id == tag)}")));
        }

        Assert.Equal(70, field.Score.Score[0]);
        Assert.True(claim.IsRetired);
        Assert.Contains(claim.RecordId, retireTags);
        Assert.All(outpostTags, tag => Assert.Contains(tag, retireTags));
        Assert.Empty(liveAfterClaim);
        // The claim retired the tagged entities, but they do not stay gone: with Cact 12's load
        // action zeroing countdown 6 (gCreateModuleAssetFromHeader.c:77-83), Cfun T29 fires within
        // the first 25 ticks and its op-61 group-50 burst (CONFT.MIS tEXT+824) respawns every
        // group-50 Csac slot, outposts 113/119 included - OnPostSpawnScript re-adds a fresh
        // CaptureObjective to the world and the objective field (LevelScene.cs:526-535).
        Assert.Contains(world.Units, e => e.RecordId == 113 && e.RuntimeId != 0);
        Assert.Contains(world.Units, e => e.RecordId == 119 && e.RuntimeId != 0);
        Assert.Contains(field.Objectives, o => o.Id == 113);
        Assert.Contains(field.Objectives, o => o.Id == 119);
    }

    [ConftFact]
    public void TaggedRetirementWithArgOneSetsBothEntityFlags()
    {
        byte[] mission = File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!);
        const int retireScript = 1595; // CONFT RPNS: store 63 in pointer-bank word 3.
        foreach (var record in MissionEntities.Parse(mission).Where(r => r.Id is 151 or 152))
            BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(record.HeaderOffset + 0x28), retireScript);

        var world = new EntityWorld();
        var pads = PurchasePadSystem.LoadFromMission(mission, world: world)!;
        var vm = pads.VmState;
        world.OnScript = (_, offset, arg1, arg2) =>
            RpnsScriptVm.Execute(pads.Pool.Slice(offset), vm, arg1, arg2);
        var entity = Assert.Single(world.Units.Where(e => e.RecordId == 152));
        Assert.Equal(retireScript, entity.RetireScript);
        vm.OnCommandByTag!(152, 0x3D, 1);

        // The command only fills the entity's entry slot (8004DA84.c:57-63); the retire runs on the
        // entry pass of 8004CECC.c:108-114, after the script that issued it returned. That pass walks
        // the frame's active table D_800A8F90, so the entity has to survive this frame's cull.
        Assert.NotEqual(0, entity.RuntimeId);
        world.CullActive(entity.GroundPosition.X, entity.GroundPosition.Z);
        Assert.Equal(1, pads.RunEntityCommands(world));
        Assert.Equal(0, entity.RuntimeId);
        const uint mask = LiveEntity.ResetFlag | LiveEntity.NoRetireScriptFlag;
        Assert.Equal(mask, entity.Flags & mask);
        Assert.Equal(0, vm.SessionPointerBank[3]);

        // The same slot-1 script runs if 0x3D does not set the skip flag.
        var other = Assert.Single(world.Units.Where(e => e.RecordId == 151));
        vm.OnCommandByTag!(151, 0x3D, 0);
        world.CullActive(other.GroundPosition.X, other.GroundPosition.Z);
        Assert.Equal(1, pads.RunEntityCommands(world));
        Assert.Equal(63, vm.SessionPointerBank[3]);
    }

    [RetailFact]
    public void EastHelipadClaimIncrementsOnlyTotal2()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableObjectives();
        var pads = scene.PurchasePads!;
        var helipad = pads.FindPad(153)!;
        Assert.False(helipad.IsEnabled);
        pads.VmState.GameSession[RpnsVmState.SessionScoreP2] = 100;

        // Exercise the east-side branch of 152 -> 149 -> 153 with the retail P2 tag. The claim script
        // only stores cmd 0x7A in the pads' +0x0C slots (8004DA84.c:57-63); the helipads open on the
        // next frame's message 6 (gProcessTriggerEntityCommands.c:52-84), which is what the pad phase
        // of a real frame runs through LevelScene.
        Assert.True(pads.TryTriggerPad(pads.FindPad(152)!, new PlayerTarget(16, 0, 0, 0, 0, busy: false)).Triggered);
        Assert.False(helipad.IsEnabled);
        // Message 6 rides the culled table D_800A8F90 (800271A4.c:178-180): the pad phase reaches the
        // helipad only when the frame's cull kept it, so cull from its own position first.
        scene.Entities!.CullActive(helipad.WorldX, helipad.WorldZ);
        pads.StepPadCommandSlots();
        Assert.True(helipad.IsEnabled);
        var session = scene.ScoreSession(new HudSession());
        Assert.Equal((0, 1), (session.Total1, session.Total2));
    }

    [Fact]
    public void CfunTimer_Opcode10OnClearedMissionTableClosesTriggerAcrossMissionLoads()
    {
        // The Cfun timer gate consumes the result of 83 0A 00; a nonzero result runs the action.
        byte[] mission = BuildSyntheticCfunMission(
            new[] { (count: -1, period: -1, rawRem: 0, trig: 0, act: 3) },
            new byte[] { 0x83, 0x0A, 0x00, 0x81, 0x80, 0x20, 0x00 });

        var first = PurchasePadSystem.LoadFromMission(mission)!;
        Assert.Single(first.Timers);
        Assert.Equal(0, first.TickTimers(6));
        Assert.Equal(4, first.Timers[0].Remaining);
        Assert.Equal(0, first.VmState.ScriptVars[0]);
        Assert.Equal(0, RpnsScriptVm.Execute(new byte[] { 0x83, 0x0A, 0x00 }, first.VmState));

        first.VmState.MissionTable[3] = -126; // Controlled state: a new mission must not inherit it.
        var reloaded = PurchasePadSystem.LoadFromMission(mission, vmState: first.VmState)!;
        Assert.Same(first.VmState, reloaded.VmState);
        Assert.Equal(0, RpnsScriptVm.Execute(new byte[] { 0x83, 0x0A, 0x00 }, reloaded.VmState));
        Assert.Equal(0, reloaded.TickTimers(6));
        first.VmState.MissionTable[3] = -126;
        var nextMission = PurchasePadSystem.LoadFromMission(mission)!;
        Assert.NotSame(first.VmState, nextMission.VmState);
        Assert.Equal(0, nextMission.VmState.MissionTable[3]);
        Assert.Equal(0, RpnsScriptVm.Execute(new byte[] { 0x83, 0x0A, 0x00 }, nextMission.VmState));
        Assert.Equal(0, nextMission.TickTimers(6));
        Assert.Equal(4, nextMission.Timers[0].Remaining);
        Assert.Equal(0, nextMission.VmState.ScriptVars[0]);
    }

    [Fact]
    public void RpnsOpcode10_SignedReadAndFollowingExpressionMatchOriginalCWithoutAdvancingRandom()
    {
        // The controlled table byte and scripts are also run by tests/host/rpns-purchase/harness.c.
        var rng = new RetailRandom(0x457);
        var reference = new RetailRandom(0x457);
        var state = new RpnsVmState();
        state.InitRetailRandomState(rng);
        var referenceState = new RpnsVmState();
        referenceState.InitRetailRandomState(reference);
        state.MissionTable[3] = -126;
        state.OpcodeTable[3] = 456;

        Assert.Equal(-126, RpnsScriptVm.Execute(new byte[] { 0x83, 0x0A, 0x00 }, state));
        Assert.Equal(-119, RpnsScriptVm.Execute(new byte[] { 0x87, 0x83, 0x0A, 0x27, 0x00 }, state));
        Assert.Equal(456, RpnsScriptVm.Execute(new byte[] { 0x83, 0x0B, 0x00 }, state));
        Assert.Equal(reference.Next(), rng.Next());
    }

    [Fact]
    public void CfunTimer_LoadScalingStartPhaseAndStrictlyNegativeFireThreshold()
    {
        // Build a minimal mission with an empty RPNS block and a Cfun block with two timers:
        // T0: rawPeriod = -40 (negative -> period=200, remaining=200, 80049420.c:87-89)
        // T1: rawPeriod = +60 (positive -> period=300, remaining=rand%300, 80049420.c:91)
        // Bytecode: trig=0 (push 1, end), act0=2 (ScriptVars[0]++), act1=5 (ScriptVars[1]++)
        byte[] mission = BuildSyntheticCfunMission(new (int count, int period, int rawRem, int trig, int act)[]
        {
            (-1, -40, 999, 0, 2),
            (-1, 60, 999, 0, 5),
        }, new byte[] { 0x81, 0x00, 0x80, 0x18, 0x00, 0x81, 0x18, 0x00 });

        var refRng = new RetailRandom(0x457);
        var refVm = new RpnsVmState();
        refVm.InitRetailRandomState(refRng);
        int expectedT1Rem = (int)((uint)refRng.Next() % 300u);

        var sys = PurchasePadSystem.LoadFromMission(mission, random: new RetailRandom(0x457))!;
        Assert.Equal(2, sys.Timers.Count);
        Assert.Equal(200, sys.Timers[0].Period);
        Assert.Equal(200, sys.Timers[0].Remaining);
        Assert.Equal(300, sys.Timers[1].Period);
        Assert.Equal(expectedT1Rem, sys.Timers[1].Remaining);

        // T0: ticking exactly 200 reaches Remaining == 0, which must NOT fire (80049564.c:51)
        sys.TickTimers(200);
        Assert.Equal(0, sys.Timers[0].Remaining);
        Assert.Equal(0, sys.VmState.ScriptVars[0]);
        // 1 more tick drops to -1 < 0 -> fires and wraps to 199
        sys.TickTimers(1);
        Assert.Equal(199, sys.Timers[0].Remaining);
        Assert.Equal(1, sys.VmState.ScriptVars[0]);
    }

    [Fact]
    public void RpnsScriptVm_Op13_Op61_Op56Self_Op11Random_AndDivZero()
    {
        int queued = -1, appended = -1;
        (int grp, int cmd, int arg2) spwGrp = (-1, -1, -1);
        (int op, int arg) selfCmd = (-1, -1);
        (int tag, int op, int arg) tagCmd = (-1, -1, -1);

        var state = new RpnsVmState
        {
            OnQueueEvent = id => queued = id,
            OnAppendEvent = id => appended = id,
            OnSpawnerCommandByGroup = (g, c, a) => spwGrp = (g, c, a),
            OnSelfEntityCommand = (op, arg) => selfCmd = (op, arg),
            OnCommandByTag = (t, op, arg) => tagCmd = (t, op, arg),
        };
        var rng = new RetailRandom(0x457);
        state.InitRetailRandomState(rng);

        // Op 13: push 25, op13 (0x0D) -> OnQueueEvent(25), not OnAppendEvent
        RpnsScriptVm.Execute(new byte[] { 0x99, 0x0D, 0x00 }, state);
        Assert.Equal(25, queued);
        Assert.Equal(-1, appended);

        // Op 61: push 50, push 71 (0x47), push 0, op61 (0x3D) -> OnSpawnerCommandByGroup(50, 71, 0)
        RpnsScriptVm.Execute(new byte[] { 0xB2, 0xC7, 0x80, 0x3D, 0x00 }, state);
        Assert.Equal((50, 71, 0), spwGrp);

        // Op 56 with c == 0 -> OnSelfEntityCommand(7, 3), not OnCommandByTag (80069D68.c:380-381)
        RpnsScriptVm.Execute(new byte[] { 0x80, 0x87, 0x83, 0x38, 0x00 }, state);
        Assert.Equal((7, 3), selfCmd);
        Assert.Equal((-1, -1, -1), tagCmd);

        // Op 56 with c != 0 -> OnCommandByTag(15, 7, 3) (80069D68.c:382-384)
        selfCmd = (-1, -1);
        RpnsScriptVm.Execute(new byte[] { 0x8F, 0x87, 0x83, 0x38, 0x00 }, state);
        Assert.Equal((-1, -1), selfCmd);
        Assert.Equal((15, 7, 3), tagCmd);

        // Op 11 non-negative lookup reads OpcodeTable filled by InitRetailRandomState (80069B58.c:52-54)
        int lutVal = RpnsScriptVm.Execute(new byte[] { 0x85, 0x0B, 0x00 }, state);
        Assert.Equal(state.OpcodeTable[5], lutVal);
        Assert.InRange(lutVal, 0, 999);

        // Op 11 negative draw (0 10 op40 op11) uses RandomSource and varies across draws
        var draws = new HashSet<int>();
        for (int i = 0; i < 16; i++)
        {
            int d = RpnsScriptVm.Execute(new byte[] { 0x80, 0x8A, 0x28, 0x0B, 0x00 }, state);
            Assert.InRange(d, 0, 9);
            draws.Add(d);
        }
        Assert.True(draws.Count > 1);

        // Op 42 / 43 divide-by-zero yields 0 in the managed port (documented deviation from MIPS break 7)
        Assert.Equal(0, RpnsScriptVm.Execute(new byte[] { 0x85, 0x80, 0x2A, 0x00 }, state));
        Assert.Equal(0, RpnsScriptVm.Execute(new byte[] { 0x85, 0x80, 0x2B, 0x00 }, state));
    }

    [RetailFact]
    public void ConftMis_TimerT56Geometry_Op61Group50Burst_AndOp11RandomState()
    {
        string path = LevelSceneRetirementTests.FindMission()!;
        byte[] bytes = File.ReadAllBytes(path);
        var records = MissionEntities.Parse(bytes);
        var registry = new MapObjectRegistry();
        registry.InitMissionSpawnState();
        registry.LiveObjects.Allocate();
        var spawner = new CsacUnitSpawner(registry, new RetailRandom(0x457));
        spawner.RegisterFromRecords(records, r => MissionEntities.ReadSpawnerParameters(bytes, r));

        var purchase = PurchasePadSystem.LoadFromMission(bytes, spawner, random: new RetailRandom(0x457))!;

        // T56 geometry: rawPeriod = 300 -> scaled 1500, remaining in [0, 1499] (80049420.c:85-92)
        var t56 = purchase.Timers[56];
        Assert.Equal(1500, t56.Period);
        Assert.InRange(t56.Remaining, 0, 1499);

        // OpcodeTable and RandomSource initialized per 80069B58.c:47-54
        Assert.NotNull(purchase.VmState.RandomSource);
        Assert.Contains(purchase.VmState.OpcodeTable, v => v != 0);
        Assert.All(purchase.VmState.OpcodeTable, v => Assert.InRange(v, 0, 999));

        // T29: count=1, rawPeriod=5 -> period=25, action = 50 71 0 op61 (group-50 burst spawn)
        // Trigger is Countdowns[6]/5 == 0; Cact 12's load action already zeroed it at load
        // (gCreateModuleAssetFromHeader.c:77-83, second load script of SHOC 0x181F80).
        var t29 = purchase.Timers[29];
        Assert.Equal(25, t29.Period);
        int group50Count = spawner.Slots.Count(s => s.Record.U8(0x1D) == 50);
        Assert.Equal(32, group50Count);
        Assert.Equal(0, purchase.VmState.Countdowns[6]);
        int t29Rem = t29.Remaining;
        purchase.TickTimers(t29Rem);
        Assert.Equal(1, t29.Count); // remaining == 0 must not fire
        purchase.TickTimers(1);
        Assert.Equal(0, t29.Count); // fired once and decremented count
        int spawned = spawner.Drain(1);
        Assert.True(spawned >= group50Count, $"Expected >= {group50Count} group-50 spawns, got {spawned}");
    }

    /// <summary>
    /// Todo 112: gCreateModuleAssetFromHeader (gCreateModuleAssetFromHeader.c:74-83) runs the two
    /// NUL-terminated load scripts inlined in every non-Csac request header - the first at +0x38,
    /// the second at +0x38 + the +0x30 length, only when the first returns a non-zero low byte.
    /// CONFT.MIS Cact 12 (SHOC 0x181F80) has an empty first script (returns 1), so its second
    /// script runs: <c>80 84 1f 81 97 1d 80 83 1f 80 86 1f 80 85 1f 80 89 1f 80 82 1f 00</c>
    /// zeroes countdowns 4, 3, 6, 5, 9, 2 (op 31 stores b*5) and stores 1 in GameSession[23]
    /// (op 29). Those zeroed countdowns are what the Cfun triggers T26..T29 test
    /// (<c>pushN op18 push0 op33</c>); with the default -10 they would read -2 and never fire.
    /// The other mutating load scripts (Cact 16/287/295/296/297) sit behind a first script whose
    /// low byte is 0, so gCreateModuleAssetFromHeader.c:79-81 skips their second script - their
    /// countdown writes (1, 8, 15, ...) must stay at the -10 default.
    /// </summary>
    [ConftFact]
    public void ConftMis_LoadActions_ZeroCact12CountdownsThatCfunTriggersTest()
    {
        byte[] bytes = File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!);
        var purchase = PurchasePadSystem.LoadFromMission(bytes)!;
        var vm = purchase.VmState;

        // Cact 12's second load script ran (its first is empty -> returns 1).
        foreach (int i in new[] { 2, 3, 4, 5, 6, 9 })
            Assert.Equal(0, vm.Countdowns[i]);
        Assert.Equal(1, vm.GameSession[23]);

        // Cact 16/287/295/296/297 first scripts return 0 -> second scripts skipped (c:79-81).
        foreach (int i in new[] { 0, 1, 7, 8, 10, 15, 16, 17 })
            Assert.Equal(-10, vm.Countdowns[i]);

        // T27: count=1, rawPeriod=5 -> scaled period 25 (80049420.c:85-91), remaining = rand % 25.
        // Its trigger tests Countdowns[3]/5 == 0 and its action dispatches SPWID(30,0x47,0) plus
        // 15 further turret orders (CONFT.MIS+0xA862C+697).
        var t27 = purchase.Timers[27];
        Assert.Equal(1, t27.Count);
        Assert.Equal(25, t27.Period);
        Assert.InRange(t27.Remaining, 0, 24);
        Assert.Equal(0, vm.Countdowns[3] / 5);
    }

    /// <summary>
    /// The two base dreadnought pads are not one-shot: the latch word they test (<c>80069D68.c</c>
    /// case 19, <c>ScriptVars[18]</c> for Cact 47 and <c>[20]</c> for Cact 51) is cleared by the retire
    /// script of the very unit the pad buys. CONFT.MIS pad 47 runs pool 1599 (0x63F) and queues
    /// spawner 7, whose Csac 7 record carries retire script 1739 (0x6CB) = <c>80 92 20 ... 00</c>,
    /// i.e. <c>ScriptVars[18] = 0</c> plus 5 points to the opposing session words. Pad 51 runs 1631
    /// (0x65F) and queues spawner 8; Csac 8 carries 1763 (0x6E3) = <c>ScriptVars[20] = 0</c>.
    /// <c>gRetireEntity</c> (8004D958.c:54) evaluates that word on the entity's +0x98, the record's
    /// second script slot (the request's +0x24/+0x28 words, gLoadMapZone.c:95); the port routes it
    /// through <see cref="EntityWorld.OnScript"/> (<see cref="LiveEntity.Retire"/>). So a second
    /// purchase is possible only once the first unit dies - and this test pins both halves: the
    /// refused second attempt while the unit lives, and the accepted one after message 4.
    /// </summary>
    [RetailFact]
    public void Cact14DreadnoughtPadsRearmWhenTheirBoughtUnitRetires()
    {
        byte[] bytes = File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!);
        var records = MissionEntities.Parse(bytes);
        var registry = new MapObjectRegistry();
        registry.InitMissionSpawnState();
        registry.LiveObjects.Allocate();
        var world = new EntityWorld();
        var spawner = new CsacUnitSpawner(registry, new RetailRandom(0x457), world);
        spawner.RegisterFromRecords(records, r => MissionEntities.ReadSpawnerParameters(bytes, r));
        // 8004D598.c:51-52: the retirement sweep frees the Csac slot of every 0x10000000 entity.
        world.OnSpawnedUnitRetired = spawner.RecordSpawnedUnitRetirement;
        var purchase = PurchasePadSystem.LoadFromMission(bytes, spawner,
            random: new RetailRandom(0x457), world: world)!;
        var vm = purchase.VmState;

        // 8002AA1C.c:128-130 / 8004D958.c:53-55: damage and retire scripts run on the pads' VM.
        world.OnScript = (_, script, arg1, arg2) =>
        {
            var slice = purchase.Pool.Slice(script);
            if (slice.IsEmpty || slice[0] == 0) return; // 80069D68.c:163-165
            RpnsScriptVm.Execute(slice, vm, arg1, arg2);
        };

        AssertRearm(purchase, spawner, world, vm, padId: 47, scriptOffset: 1599,
            latchVar: 18, spawnerId: 7, unitRecordId: 7, retireScript: 1739);

        // Same mechanism on the second base: Cact 51 -> pool 1631, latch word 20, spawner 8,
        // Csac 8 with retire script 1763.
        AssertRearm(purchase, spawner, world, vm, padId: 51, scriptOffset: 1631,
            latchVar: 20, spawnerId: 8, unitRecordId: 8, retireScript: 1763);
    }

    private static void AssertRearm(PurchasePadSystem purchase, CsacUnitSpawner spawner,
        EntityWorld world, RpnsVmState vm, int padId, int scriptOffset, int latchVar,
        int spawnerId, int unitRecordId, int retireScript)
    {
        var pad = purchase.FindPad(padId)!;
        Assert.Equal(PurchasePadKind.TriggerAttachment, pad.Kind);
        Assert.Equal(scriptOffset, pad.Script0Offset);
        Assert.False(pad.IsEnabled, "the pad starts disabled (flag 0x10)");
        purchase.ApplyPadCommand7A(pad, arg: 1);
        Assert.True(pad.IsEnabled);

        // First purchase: score 50, latch 0. The gate of 80069D68.c case 37 is `b < a` with
        // b = ScriptVars[latch] and a = 1, i.e. "not bought yet", so 0 passes and the tail
        // (`push 1; push latch; op 32`) stores exactly 1.
        vm.GameSession[RpnsVmState.SessionScoreP1] = 50;
        Assert.Equal(0, vm.ScriptVars[latchVar]);
        var first = purchase.TryTriggerPad(pad, new PlayerTarget(12, 0, 0, 0, 0, busy: false), frameTime: 40);
        Assert.True(first.Triggered);
        Assert.True(first.Accepted);
        Assert.Equal(RpnsVmState.SfxPurchaseAccepted, first.SfxId);
        Assert.Equal(0, first.ScoreAfter);
        Assert.Equal(1, vm.ScriptVars[latchVar]);

        int before = spawner.SpawnedUnits.Count;
        Assert.Contains(spawner.Slots, s => s.Record.Id == spawnerId); // the script's op-60 id
        Assert.True(spawner.Drain(1) >= 1);
        var unit = spawner.SpawnedUnits.Skip(before).Single(u => u.SourceSlot.Record.Id == unitRecordId);
        Assert.Equal(unitRecordId, unit.SourceSlot.Record.Id);
        Assert.Equal(retireScript, unit.RetireScript);
        Assert.Contains(unit, world.Units);
        int spawnCount = spawner.SpawnedUnits.Count;

        // Second attempt with the unit alive: the latch is 1, the gate fails and the else arm
        // stores 73 in pointer-bank word 3 (0xC9 83 1E). Nothing is queued, nothing spawns.
        var denied = purchase.TryTriggerPad(pad, new PlayerTarget(12, 0, 0, 0, 0, busy: false), frameTime: 41);
        Assert.True(denied.Triggered);
        Assert.False(denied.Accepted);
        Assert.Equal(RpnsVmState.SfxPurchaseDenied, denied.SfxId);
        Assert.Equal(1, vm.ScriptVars[latchVar]);
        spawner.Drain(1);
        Assert.Equal(spawnCount, spawner.SpawnedUnits.Count);

        // Message 4 -> gEntityBaseHandler -> gRetireEntity runs the unit's +0x98 script
        // (8004D958.c:53-55), which zeroes the latch and pays 5 to the opposing session words.
        int otherScoreBefore = vm.GameSession[RpnsVmState.SessionScoreP2];
        Assert.Equal(1, LiveEntity.BaseHandler(4, unit, world, null));
        Assert.Equal(0, vm.ScriptVars[latchVar]);
        Assert.Equal(5, vm.GameSession[RpnsVmState.SessionScoreP2] - otherScoreBefore);
        Assert.Equal(0, unit.RuntimeId);
        // 8004D598.c:39-71: the same frame's sweep unlinks the retiree, runs message 5 and lets
        // func_80061020 drop the spawner's live counter so the slot can spawn again.
        Assert.Equal(1, world.SweepRetired());
        Assert.DoesNotContain(unit, world.Units);

        // Third trigger after the retire: the same pad, the same word, a second unit this session.
        vm.GameSession[RpnsVmState.SessionScoreP1] = 50;
        var second = purchase.TryTriggerPad(pad, new PlayerTarget(12, 0, 0, 0, 0, busy: false), frameTime: 42);
        Assert.True(second.Accepted);
        Assert.Equal(1, vm.ScriptVars[latchVar]);
        Assert.True(spawner.Drain(1) >= 1);
        var again = spawner.SpawnedUnits.Skip(spawnCount).Single(u => u.SourceSlot.Record.Id == unitRecordId);
        Assert.NotSame(unit, again);
        Assert.Equal(retireScript, again.RetireScript);
        Assert.Equal(2, spawner.SpawnedUnits.Count(u => u.SourceSlot.Record.Id == unitRecordId));
    }

    internal static byte[] BuildSyntheticCfunMission(
        (int count, int period, int rawRem, int trig, int act)[] timers,
        byte[] timerBytecode)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        // RPNS SHDR (0x20) + SDAT (20 + 4)
        bw.Write(0x53484F43u); bw.Write(0x20u); bw.Write(0u); bw.Write(0u);
        bw.Write(0x53484452u); bw.Write(0u); bw.Write(0x52504E53u); bw.Write(1u);
        bw.Write(0x53484F43u); bw.Write(24u); bw.Write(0u); bw.Write(0u);
        bw.Write(0x53444154u); bw.Write(0u);
        // Cfun SHDR (0x30) + SDAT (20 + tFUN + tEXT)
        int tfunSize = 12 + timers.Length * 20;
        int paddedText = (timerBytecode.Length + 3) & ~3;
        int textSize = 12 + paddedText;
        bw.Write(0x53484F43u); bw.Write(0x30u); bw.Write(0u); bw.Write(0u);
        bw.Write(0x53484452u); bw.Write(0u); bw.Write(0x4366756Eu); bw.Write(42u);
        bw.Write(0u); bw.Write(0u); bw.Write(0u); bw.Write(0u);
        bw.Write(0x53484F43u); bw.Write((uint)(20 + tfunSize + textSize)); bw.Write(0u); bw.Write(0u);
        bw.Write(0x53444154u);
        // tFUN chunk
        bw.Write(0x7446554Eu); bw.Write((uint)tfunSize); bw.Write(42u);
        foreach (var t in timers)
        {
            bw.Write(t.count); bw.Write(t.period); bw.Write(t.rawRem); bw.Write(t.trig); bw.Write(t.act);
        }
        // tEXT chunk
        bw.Write(0x74455854u); bw.Write((uint)textSize); bw.Write(42u);
        bw.Write(timerBytecode);
        for (int i = timerBytecode.Length; i < paddedText; i++) bw.Write((byte)0);
        return ms.ToArray();
    }

    /// <summary>
    /// Todo 118: <see cref="LevelScene.EnableObjectives"/> seeds <c>gs[3] = 1</c> before
    /// <see cref="PurchasePadSystem.LoadFromMission"/> runs any inline load scripts, so
    /// <c>CONFT.MIS</c> <c>Cact</c> 287 (<c>gs[3] == 1 &amp;&amp; gs[0x13] &lt; 3</c>) executes its second
    /// script during load and writes the nonzero <c>gs[0x11]</c> and <c>gs[0x28..0x2B]</c> values.
    /// </summary>
    [ConftFact]
    public void ConftMis_ProductionLoad_SetsGs3BeforeLoadScriptsAndRunsCact287()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        var vm = scene.PurchasePads!.VmState;

        Assert.Equal(1, vm.GameSession[RpnsVmState.SessionPlayerCount]);
        // Countdowns[1/8] and ScriptVars[0xF/0x18] start at 0 in a fresh VM, so only the
        // nonzero gs[0x11] and gs[0x28..0x2B] writes distinguish whether Cact 287's second
        // script ran during LoadFromMission.
        Assert.Equal(1, vm.GameSession[0x11]);
        Assert.Equal(1, vm.GameSession[0x28]);
        Assert.Equal(2, vm.GameSession[0x29]);
        Assert.Equal(3, vm.GameSession[0x2A]);
        Assert.Equal(4, vm.GameSession[0x2B]);
    }

    /// <summary>
    /// Todo 118: <c>gCreateModuleAssetFromHeader.c:77-83</c> skips allocation and asset creation
    /// whenever a non-<c>Csac</c> record's first inline load script returns a zero low byte.
    /// Closing the gate on <c>CONFT.MIS</c> <c>Cact</c> 47 (SHOC <c>0x189B28</c>, type-14 pad)
    /// must produce neither a <see cref="PurchasePad"/> nor a spawned <see cref="LiveEntity"/>.
    /// </summary>
    [ConftFact]
    public void ConftMis_LoadAllocationGate_SkipsRecordWhenFirstScriptReturnsZero()
    {
        byte[] bytes = File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!);

        var openWorld = new EntityWorld();
        var openPads = PurchasePadSystem.LoadFromMission(bytes, world: openWorld)!;
        Assert.NotNull(openPads.FindPad(47));
        Assert.Contains(openWorld.Units, u => u.RecordId == 47);

        // Cact 47 SHOC header at 0x189B28 (hlen 0x3C): replace its +0x38 script with `80 00` (push 0; end).
        const int cact47ShocOffset = 0x189B28;
        byte[] gatedBytes = (byte[])bytes.Clone();
        gatedBytes[cact47ShocOffset + 0x38] = 0x80;
        gatedBytes[cact47ShocOffset + 0x39] = 0x00;

        var gatedWorld = new EntityWorld();
        var gatedPads = PurchasePadSystem.LoadFromMission(gatedBytes, world: gatedWorld)!;
        Assert.Null(gatedPads.FindPad(47));
        Assert.DoesNotContain(gatedWorld.Units, u => u.RecordId == 47);
    }
}
