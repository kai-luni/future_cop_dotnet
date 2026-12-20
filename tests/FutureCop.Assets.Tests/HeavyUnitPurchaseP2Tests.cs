using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Heavy-unit purchase controls: the P2 heavy pair on the missions the earlier rounds drove through solo frames only
/// (CONFT, OVMP, HK - pads 53/55, matched to player entity 16, opened by the T31 one-shot once P2's
/// own score word 26 is above 49). The HK blocker of the previous round (the second WALK spawn
/// <c>MechSpawn.CreateWalker</c> could not build) was fixed in package 1222 (commit f572915), so the
/// pair can now be bought through a real two-player session.
///
/// These regressions drive the shipped two-player entry of the front end - main menu -&gt; Precinct
/// Assault 2P -&gt; both players ready -&gt; split hub -&gt; zone list -&gt; Loadout2P -&gt; scene
/// (<c>gSelectPrecinctAssault2P</c>, <see cref="PrecinctAssaultFrontEnd.SelectPrecinctAssault2P"/>) -
/// and then every frame through the production host path <see cref="MenuFlow.Advance(double)"/>,
/// which runs <see cref="LevelScene.AdvanceSplitFrame"/> with both controller words
/// (tools/FcMainMenu/MenuFlow.cs:1230, <c>gRunSessionFrame.c:184-187</c>). P2's purchase input is its
/// own L1 on its own pad word (host key G, <see cref="MenuFlow.HandleKey"/>), the way
/// <c>SplitScreenFrameDriverTests.PlayerTwoDrivesOntoItsPadAndSpendsItsOwnBank</c> buys at a map zone.
/// Nothing is forced: no pad flag, timer field or VM word is written; the only body writes place P2
/// on its pad, as the existing split-frame purchase tests do. P1's bank stays pinned at 0, so T30
/// never opens the P1 pair and every debit below is P2's own word 26.
///
/// The asserted timing is the retail one (<c>gProcessTriggerEntityCommands.c:65-78</c>): the T31
/// action queues the <c>0x7A,1</c> pair on the timer frame T, the pads are still closed at the end
/// of T, and the next active message 6 clears bit 0x10 (<see cref="PurchasePadSystem.ApplyPadCommand7A"/>)
/// and consumes the pair. The buy itself spends 50 on word 26 and launches one unit through
/// <see cref="CsacUnitSpawner.ApplyCommand"/>'s <c>CommandQueueBurst</c> arm.
/// </summary>
public sealed class HeavyUnitPurchaseP2Tests
{
    private const uint Down = 116, Enter = 36, P2Ready = 43, P2L1 = 42;
    private const double FrameSeconds = 0.033;

    /// <summary>
    /// Below-gate frames: two full T31 periods (2 x 1525 ticks) at the host's ~10 ticks per frame,
    /// enough for two trigger evaluations whatever the loader's randomized start phase was
    /// (<c>gLoadScriptTimers.c:83-94</c>).
    /// </summary>
    private const int BelowGateFrames = 320;

    /// <summary>Cap for the gate-crossing wait: one full period plus the opening frame.</summary>
    private const int GateFramesCap = 400;

    private static string? FrontEndPath()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc == null ? null : Path.Combine(disc, "CW", "FE.MIS");
        if (path == null || !File.Exists(path))
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
            return null;
        }
        return path;
    }

    /// <summary>
    /// The shipped two-player entry of the front end into the scene of the PA zone list row
    /// <paramref name="zoneDowns"/> below CONFT (the list order is CONFT, SLIM, HK, OVMP, JOKE -
    /// <see cref="PrecinctAssaultData.PrecinctAssaultMissionList"/>; the first four rows are
    /// selectable without the unlock-all flag). Mirrors
    /// <see cref="SplitScreenFrameDriverTests.StartConftLevel"/> with the zone-list step added.
    /// </summary>
    private static MenuFlow StartTwoPlayerLevel(int zoneDowns)
    {
        var flow = new MenuFlow(FrontEndPath()!, SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        for (int i = 0; i < 3; i++) flow.HandleKey(Down);
        flow.HandleKey(Enter);              // gSelectPrecinctAssault2P
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        flow.HandleKey(Enter);              // P1 ready
        flow.HandleKey(P2Ready);            // P2 ready -> split hub
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        flow.HandleKey(Enter);              // open the zone list (menu depth 0 -> 1)
        for (int i = 0; i < zoneDowns; i++) flow.HandleKey(Down);
        flow.HandleKey(Enter);              // confirm the zone -> Loadout2P
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
        flow.HandleKey(Enter);              // P1 confirms its three slots
        flow.HandleKey(P2Ready);            // P2 confirms -> scene
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.NotNull(flow.Level);
        Assert.Equal(2, flow.FrontEnd.Session.Players);
        Assert.NotNull(flow.Level!.SecondPlayer);
        return flow;
    }

    /// <summary>
    /// P2 buys its own heavy pair through the menu-driven split frame on the missions the earlier
    /// rounds could only drive solo. CONFT/OVMP/HK carry the P2 pair at pads 53 (heavy tank, script
    /// 0x67F/0x67B/0x697) and 55 (aircraft, 0x69F/0x69B/0x6B7), spending on Csac 57 (type 28) and
    /// Csac 6 (type 9) with the mission's own models (37/42 on CONFT, 36/41 on OVMP and HK, read from
    /// the disc records by <see cref="HeavyUnitRecordCensusTests"/>). P1 never leaves its spawn and
    /// its bank stays at 0, so T30 never opens the P1 pair and P1's pads never fire.
    /// </summary>
    [ConftTheory]
    [InlineData("CONFT.MIS", 0, 37, 42)]
    [InlineData("OVMP.MIS", 3, 36, 41)]
    [InlineData("HK.MIS", 2, 36, 41)]
    public void PlayerTwoHeavyTankAndAircraftAreDebitedOnceAndLaunchedThroughTheMenuSplitFrame(
        string mission, int zoneDowns, int tankModel, int aircraftModel)
    {
        var flow = StartTwoPlayerLevel(zoneDowns);
        var level = flow.Level!;
        var pads = level.PurchasePads!;
        var p1Tank = pads.FindPad(47)!;
        var p1Aircraft = pads.FindPad(51)!;
        var tank = pads.FindPad(53)!;
        var aircraft = pads.FindPad(55)!;
        Assert.Equal(16, tank.TargetId);
        Assert.Equal(16, aircraft.TargetId);

        // Data anchor: the P2 unit templates are the mission's own heavy records, not invented ids.
        var records = MissionEntities.Parse(File.ReadAllBytes(
            Path.Combine(LevelTerrainTests.FindDisc()!, "PA", mission)));
        Assert.Equal(28, Assert.Single(records, r => r.Container == EntityContainer.Csac && r.Id == 57).Type);
        Assert.Equal(9, Assert.Single(records, r => r.Container == EntityContainer.Csac && r.Id == 6).Type);
        Assert.Equal(tankModel, Assert.Single(records, r => r.Container == EntityContainer.Csac && r.Id == 57).Model());
        Assert.Equal(aircraftModel, Assert.Single(records, r => r.Container == EntityContainer.Csac && r.Id == 6).Model());

        // P2 stands on its own tank pad from the first frame (the existing split-frame purchase tests
        // place the body the same way). The 1P Sky Captain shares P2's bank word (gs[26]) and its
        // strategy tick buys from it, so its re-think timer is parked beyond the frames of this test,
        // the way SplitScreenFrameDriverTests parks it in the same menu-driven session.
        var second = level.SecondPlayer!;
        (second.X, second.Y, second.Z) = (tank.WorldX, tank.WorldY, tank.WorldZ);
        level.SkyCaptain!.Drone!.Ai.TickTimer = int.MaxValue / 4;
        var score = level.Objectives!.Score.Score;
        var t31 = pads.Timers[31];
        Assert.Equal(1, t31.Count);

        void Frame(int bank1, int bank2, bool p2L1 = false)
        {
            score[0] = bank1;
            score[1] = bank2;
            if (p2L1) flow.HandleKey(P2L1);
            flow.Advance(FrameSeconds);
            if (p2L1) flow.HandleKeyRelease(P2L1);
        }

        // Arm 1: below P2's gate nothing opens and nothing is bought, across two full T31 periods.
        for (int i = 0; i < BelowGateFrames; i++) Frame(0, 49);
        Assert.Equal(1, t31.Count); // the one-shot was never consumed
        Assert.False(tank.IsEnabled);
        Assert.False(aircraft.IsEnabled);
        Assert.Null(tank.LastFire);
        Assert.Null(aircraft.LastFire);
        Assert.False(p1Tank.IsEnabled);
        Assert.False(p1Aircraft.IsEnabled);

        // Arm 2: P2's bank crosses 49. Frame T is the timer evaluation: the T31 action queues the
        // 0x7A,1 pair to tags 53/55 and the pads are still closed at the end of T (the message-6 pass
        // of T ran before Cfun). The next active frame applies the pair and opens them.
        int t = 0;
        for (; t < GateFramesCap && t31.Count != 0; t++) Frame(0, 50);
        Assert.Equal(0, t31.Count); // the one-shot fired exactly once
        Assert.True(t < GateFramesCap, $"{mission} T31 never evaluated at bank 50");
        Assert.False(tank.IsEnabled, "the pad must still be closed on the timer frame itself");
        Assert.False(aircraft.IsEnabled);
        foreach (var pad in new[] { tank, aircraft })
        {
            var queue = pads.CommandQueueOf(pad.Attachment!);
            Assert.Equal(1, queue.Count);
            Assert.Equal(((byte)0x7A, (byte)1), queue[0]);
        }
        Frame(0, 50); // T+1: the next active message 6 consumes the pair and clears bit 0x10
        Assert.True(tank.IsEnabled, $"{mission} T31 did not open pad 53 through the tag dispatch");
        Assert.True(aircraft.IsEnabled, $"{mission} T31 did not open pad 55 through the tag dispatch");
        Assert.Equal(0, pads.QueuedCommandCount(tank.Attachment!));
        Assert.Equal(0, pads.QueuedCommandCount(aircraft.Attachment!));
        Assert.False(p1Tank.IsEnabled); // P1's bank never left 0, so T30 never ran
        Assert.False(p1Aircraft.IsEnabled);

        void Buy(PurchasePad pad, int unitId, int type, int model)
        {
            (second.X, second.Y, second.Z) = (pad.WorldX, pad.WorldY, pad.WorldZ);
            int before = level.CsacSpawner!.SpawnedUnits.Count;
            Frame(0, 50);            // release to idle
            Frame(0, 50, p2L1: true); // P2's own fresh press edge on its own pad word
            Frame(0, 50);            // the frame the pad gate scans it

            var fire = pad.LastFire ?? throw new InvalidOperationException($"{mission} P2 pad {pad.RecordId} did not fire");
            Assert.True(fire is { Triggered: true, Accepted: true }, $"{mission} P2 pad {pad.RecordId} refused the buy");
            Assert.Equal(RpnsVmState.SfxPurchaseAccepted, fire.SfxId);
            Assert.Equal((50, 0), (fire.ScoreBefore, fire.ScoreAfter));
            Assert.Equal(0, pads.VmState.GameSession[RpnsVmState.SessionScoreP2]);
            Assert.Equal(0, score[1]); // SyncToMatchScore wrote the debit back to P2's bank
            Assert.Equal(0, score[0]); // P1's bank is untouched
            var unit = Assert.Single(level.CsacSpawner.SpawnedUnits.Skip(before),
                u => u.SourceSlot.Record.Id == unitId);
            Assert.Equal(type, unit.EntityType);
            Assert.Equal(model, unit.ModelId);
        }

        Buy(tank, 57, 0x1C, tankModel);
        Buy(aircraft, 6, 0x09, aircraftModel);
        Assert.Single(level.CsacSpawner!.SpawnedUnits, u => u.SourceSlot.Record.Id == 57);
        Assert.Single(level.CsacSpawner.SpawnedUnits, u => u.SourceSlot.Record.Id == 6);
        // The whole purchase came from P2's own input path: P1's pads never fired and its bank
        // never moved.
        Assert.Null(p1Tank.LastFire);
        Assert.Null(p1Aircraft.LastFire);
        Assert.Equal(0, score[0]);
    }
}
