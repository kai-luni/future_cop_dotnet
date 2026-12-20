using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 312: the 1P Precinct Assault round loop and the round-driven Sky Captain. One session word
/// carries the round and the Captain's strategy level - <c>gGameSession +0x4C</c> (session word 19,
/// <see cref="PrecinctAssaultSession.LevelRow"/>):
/// <list type="bullet">
/// <item>gGameMain.c:207 clears it at boot; the 1P level select writes the chosen row
/// (gHandleProfileListItem.c:150-180, clamped 0..9).</item>
/// <item>The first inline load script of every type-0x25 ladder record tests it, so only the record of
/// the current band reaches gLoadActorChunk (gCreateModuleAssetFromHeader.c:74-83; CONFT bands
/// &lt; 3 / 3..5 / 6..8 / &gt; 8 -> Cact 287 / 295 / 296 / 297, sky-captain census).</item>
/// <item>gInitStrategicDrone.c:134-139 clamps it to 0..9 and stores it back; :171-174 scale +0xF4,
/// :184-197 the health, :216-233 seed the Captain's production stock. (The angle-gate rewrites of
/// :141-147 / :155-162 stay a recorded deviation, todo 312 Open.)</item>
/// <item>The first 1P results draw formats word + 1 and increments it when the result words +0x40 and
/// +0x44 differ (gDrawPlayerResultsScreen.c:111-117); gFinishScreenModule state 9 maps the same
/// comparison to unk10 = 1, which runs the mission module again (gFinishScreenModule.c:115-121,
/// gGameMain.c:280-298 -> :263); gGameMain.c:274-276 sends a 1P PA session to the front end once
/// the word reached 10.</item>
/// </list>
/// The rounds below are won through the production chain PrecinctAssaultMatchEndTests establishes (the
/// real Csac dreadnought reaches the blue goal, the goal script starts the screen countdown, the
/// countdown expires into the results screen) and left through the production results key.
/// </summary>
public sealed class PrecinctAssaultRoundProgressionTests
{
    private const uint Enter = 36, Down = 116;
    private const int ConftRecordIndex = 3;          // D_8009B72C = {3, 7, 10, 15, 6}, CONFT first
    private const int RoundWord = 0x4C / 4;
    private const int ConftHealthWord = 0x18;

    private static string Disc() => Assert.IsType<string>(LevelTerrainTests.FindDisc());

    /// <summary>
    /// main menu -> Precinct Assault 1P -> setup -> hub -> CONFT; with a saved progress of
    /// <paramref name="savedRounds"/> the level select opens the round row list on the first confirm
    /// (gHandleProfileListItem.c:155-171, row = the clamped progress) and the second confirm writes
    /// that row into +0x4C (:173-180).
    /// </summary>
    private static MenuFlow StartConft(byte savedRounds)
    {
        var flow = new MenuFlow(Path.Combine(Disc(), "CW", "FE.MIS"), SceneKind.Level,
            TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        flow.FrontEnd.RecordState[ConftRecordIndex] = savedRounds;
        var keys = new List<uint> { Down, Down, Enter, Enter, Enter, Enter };
        if (savedRounds != 0) keys.Add(Enter);
        keys.Add(Enter);
        foreach (uint key in keys)
        {
            flow.HandleKey(key);
            flow.HandleKeyRelease(key);
        }
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.Equal("CONFT.MIS", Path.GetFileName(flow.Level!.MissionPath));
        Assert.Equal(1, flow.FrontEnd.Session.Players);
        Assert.Equal(1, flow.FrontEnd.Session.Split);
        return flow;
    }

    /// <summary>
    /// The blue dreadnought (Csac unit 75) reaches the blue goal pad 240 of CONFT.MIS exactly as in
    /// PrecinctAssaultMatchEndTests: its goal script starts the screen countdown (RPNS op 30), which the
    /// frames run down into the results screen. +0x40 keeps the 0 the ladder record's second load
    /// script stored, +0x44 the 1, so the words differ - a won round.
    /// </summary>
    private static LevelScene WinRound(MenuFlow flow)
    {
        var level = Assert.IsType<LevelScene>(flow.Level);
        var pads = Assert.IsType<PurchasePadSystem>(level.PurchasePads);
        var vm = pads.VmState;
        var walker = level.Walker!;
        var spawner = level.CsacSpawner!;
        var goal = pads.FindPad(240)!;
        Assert.Equal(75, goal.TargetId);
        var slot = Assert.Single(spawner.Slots.Where(s => s.Record.Id == 75));
        slot.Timer = -1;
        slot.Flags = 0;
        walker.X = goal.WorldX;
        walker.Y = goal.WorldY;
        walker.Z = goal.WorldZ;
        const double fiveTicks = 0.017;
        flow.Advance(fiveTicks);
        var unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.SourceSlot.Record.Id == 75));
        unit.X = goal.WorldX;
        unit.Y = goal.WorldY;
        unit.Z = goal.WorldZ;
        goal.MapZoneTimer = 1;
        flow.Advance(fiveTicks);
        for (int frame = 0; frame < 200 && vm.SessionPointerBank[2] == 0; frame++)
            flow.Advance(fiveTicks);
        Assert.True(vm.SessionPointerBank[2] > 0, "the goal script never started the screen countdown");
        for (int frame = 0; frame < 4000 && flow.Screen == MenuScreen.Scene; frame++)
            flow.Advance(60.0 / RetailClock.TicksPerSecond);
        Assert.Equal(MenuScreen.Results, flow.Screen);
        Assert.Equal(MatchOutcome.Victory, level.MatchResult);
        Assert.Equal(0, vm.GameSession[0x40 / 4]);
        Assert.Equal(1, vm.GameSession[0x44 / 4]);
        return level;
    }

    /// <summary>Leaves the results panel with the production confirm key.</summary>
    private static void LeaveResults(MenuFlow flow)
    {
        flow.HandleKey(Enter);
        flow.HandleKeyRelease(Enter);
    }

    /// <summary>The CONFT ladder record of a round word (sky-captain census).</summary>
    private static (int Id, int Header) ConftLadder(int w) => w switch
    {
        < 3 => (287, 0x18AA98),
        < 6 => (295, 0x18AE64),
        < 9 => (296, 0x18AF94),
        _ => (297, 0x18B0C4),
    };

    /// <summary>
    /// The round-scaled spawn words of gInitStrategicDrone for round word <paramref name="w"/>, derived
    /// from the record bytes and the C lines alone: +0xF4 (80032180.c:232 +0x46 * 4096 / 300, then
    /// :171-174) and the health (:184-197).
    /// </summary>
    private static void AssertRoundScaledCaptain(SkyCaptainSystem sky, int w)
    {
        var record = sky.Record!;
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        Assert.Equal(w, sky.Difficulty);
        int f4 = ((short)record.U16(0x46) << 12) / 300;              // 80032180.c:232
        f4 = w < 3 ? f4 - ((3 - w) << 11) : f4 + (w - 3) * 1056;      // gInitStrategicDrone.c:171-174
        Assert.Equal(f4, sky.BaseF4);                                  // :177 ai+0x24
        int health = (short)record.U16(ConftHealthWord);
        if (w < 6) health -= ((7 - w) >> 1) * (health >> 2);           // :184-187
        if (w >= 8) health += (w - 7) * (health >> 3);                 // :193-196
        Assert.Equal(health, drone.Body.F1E);
    }

    /// <summary>
    /// Two consecutive rounds through the real results/finish transition, started from the level-select
    /// row 2: round word 2 builds Cact 287 at strategy level 2; the won round's results draw shows
    /// "Round 03" and advances the word to 3; the results key reloads the same mission (no front end in
    /// between) and the walk now builds the 3..5 band's Cact 295 at strategy level 3. The second round
    /// is won the same way and the third load carries word 4 with Cact 295 again.
    /// </summary>
    [RetailFact]
    public void TwoConsecutiveWonRoundsAdvanceTheRoundWordTheLadderRecordAndTheCaptainScaling()
    {
        var flow = StartConft(savedRounds: 2);
        int sceneLeft = 0;
        flow.SceneLeft += () => sceneLeft++;
        Assert.Equal(2, flow.FrontEnd.Session.LevelRow);

        var first = Assert.IsType<LevelScene>(flow.Level);
        Assert.Equal(2, first.SessionRoundWord);
        var sky = Assert.IsType<SkyCaptainSystem>(first.SkyCaptain);
        Assert.Equal(ConftLadder(2), (sky.Record!.Id, sky.Record.HeaderOffset));
        AssertRoundScaledCaptain(sky, 2);

        WinRound(flow);
        Assert.Equal(3, first.ResultRound);
        Assert.Equal("Round 03", Assert.IsType<MenuPanel>(flow.Panel((_, fallback) => fallback)).Round);
        Assert.Equal(3, first.SessionRoundWord);
        Assert.Equal(3, first.PurchasePads!.VmState.GameSession[RoundWord]);
        Assert.Equal(PrecinctAssaultRoundLoop.ReloadMission, first.FinishScreenNextState);

        LeaveResults(flow);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.Equal(0, sceneLeft);
        Assert.Equal(3, flow.FrontEnd.Session.LevelRow);
        var second = Assert.IsType<LevelScene>(flow.Level);
        Assert.NotSame(first, second);
        Assert.Equal("CONFT.MIS", Path.GetFileName(second.MissionPath));
        Assert.Equal(3, second.SessionRoundWord);
        sky = Assert.IsType<SkyCaptainSystem>(second.SkyCaptain);
        Assert.Equal(ConftLadder(3), (sky.Record!.Id, sky.Record.HeaderOffset));
        AssertRoundScaledCaptain(sky, 3);
        // gInitStrategicDrone.c:216-227 seeds the production stock for every word above 0:
        // v = (rng & 3) + 9 - w, capped at 10, into +0xB0/+0x74 and 10 - v into +0xB4/+0x78.
        Assert.InRange(sky.Economy.FB0, 6, 9);
        Assert.Equal(sky.Economy.FB0, sky.Economy.F74);
        Assert.Equal(10 - sky.Economy.FB0, sky.Economy.FB4);
        Assert.Equal(10 - sky.Economy.FB0, sky.Economy.F78);

        WinRound(flow);
        Assert.Equal(4, second.ResultRound);
        Assert.Equal(4, second.SessionRoundWord);
        LeaveResults(flow);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        var third = Assert.IsType<LevelScene>(flow.Level);
        Assert.Equal(4, third.SessionRoundWord);
        Assert.Equal(ConftLadder(4).Id, third.SkyCaptain!.Record!.Id);
        AssertRoundScaledCaptain(third.SkyCaptain, 4);
        Assert.Equal(0, sceneLeft);
    }

    /// <summary>
    /// The round-10 exit: started on the last row (word 9, Cact 297 at strategy level 9), a won round
    /// advances the word to 10, and although gFinishScreenModule asks for the reload (words differ),
    /// gGameMain.c:274-276 sends the 1P PA session to the front end - no eleventh round is loaded.
    /// </summary>
    [RetailFact]
    public void TheWonTenthRoundLeavesTheLoopWithoutLoadingAnEleventh()
    {
        var flow = StartConft(savedRounds: 9);
        int sceneLeft = 0, entered = 0;
        flow.SceneLeft += () => sceneLeft++;
        flow.SceneEntered += () => entered++;
        var level = Assert.IsType<LevelScene>(flow.Level);
        Assert.Equal(9, level.SessionRoundWord);
        var sky = Assert.IsType<SkyCaptainSystem>(level.SkyCaptain);
        Assert.Equal(ConftLadder(9), (sky.Record!.Id, sky.Record.HeaderOffset));
        AssertRoundScaledCaptain(sky, 9);

        WinRound(flow);
        Assert.Equal(10, level.ResultRound);
        Assert.Equal(10, level.SessionRoundWord);
        Assert.Equal(PrecinctAssaultRoundLoop.ReloadMission, level.FinishScreenNextState);

        LeaveResults(flow);
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
        Assert.Null(flow.Level);
        Assert.Equal(1, sceneLeft);
        Assert.Equal(0, entered);
        Assert.Equal(10, flow.FrontEnd.Session.LevelRow);
    }

    /// <summary>gGameMain.c:274-276 applies only to a 1P Precinct Assault session at word 10.</summary>
    [Fact]
    public void TheRoundLimitOverridesOnlyTheOnePlayerPrecinctAssaultReloadAtWordTen()
    {
        PrecinctAssaultSession Session(int row, int players, int split) =>
            new() { LevelRow = row, Players = players, Split = split };
        int reload = PrecinctAssaultRoundLoop.ReloadMission, front = PrecinctAssaultRoundLoop.FrontEnd;
        Assert.Equal(front, PrecinctAssaultRoundLoop.ApplyRoundLimit(reload, Session(10, 1, 1)));
        Assert.Equal(reload, PrecinctAssaultRoundLoop.ApplyRoundLimit(reload, Session(9, 1, 1)));
        Assert.Equal(reload, PrecinctAssaultRoundLoop.ApplyRoundLimit(reload, Session(11, 1, 1)));
        Assert.Equal(reload, PrecinctAssaultRoundLoop.ApplyRoundLimit(reload, Session(10, 2, 1)));
        Assert.Equal(reload, PrecinctAssaultRoundLoop.ApplyRoundLimit(reload, Session(10, 1, 0)));
        Assert.Equal(front, PrecinctAssaultRoundLoop.ApplyRoundLimit(front, Session(3, 1, 1)));
        // gFinishScreenModule.c:115-121.
        Assert.Equal(front, PrecinctAssaultRoundLoop.FinishResultsState(1, 1));
        Assert.Equal(reload, PrecinctAssaultRoundLoop.FinishResultsState(0, 1));
        Assert.Equal(reload, PrecinctAssaultRoundLoop.FinishResultsState(2, 1));
    }

    /// <summary>
    /// A fresh session's scene: round word 0 (gGameMain.c:207), the round-0 record Cact 287, strategy
    /// level 0 with its scaling, and no production stock (gInitStrategicDrone.c:228-233 zero +0xB0,
    /// +0x74, +0xB4, +0x78).
    /// </summary>
    [RetailFact]
    public void AFreshRoundZeroSessionUsesStrategyLevelZeroWithTheRoundZeroRecord()
    {
        var scene = new LevelScene(Path.Combine(Disc(), "PA", "CONFT.MIS"));
        scene.EnableObjectives();
        Assert.Equal(0, scene.SessionRoundWord);
        Assert.Equal(0, scene.PurchasePads!.VmState.GameSession[RoundWord]);
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        Assert.Equal(ConftLadder(0), (sky.Record!.Id, sky.Record.HeaderOffset));
        AssertRoundScaledCaptain(sky, 0);
        Assert.Equal(0, sky.Economy.FB0);
        Assert.Equal(0, sky.Economy.F74);
        Assert.Equal(0, sky.Economy.FB4);
        Assert.Equal(0, sky.Economy.F78);
    }

    /// <summary>
    /// The production load walk picks the record by the round word on every rung of the CONFT ladder,
    /// with the round's scaling, instead of the archive's first type-0x25 record.
    /// </summary>
    [RetailFact]
    public void EveryRoundWordBuildsItsOwnLadderRecordWithItsScaling()
    {
        string path = Path.Combine(Disc(), "PA", "CONFT.MIS");
        for (int w = 0; w <= 9; w++)
        {
            var scene = new LevelScene(path) { SessionRoundWord = w };
            scene.EnableObjectives();
            var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
            Assert.Equal(ConftLadder(w), (sky.Record!.Id, sky.Record.HeaderOffset));
            Assert.Equal(w, scene.SessionRoundWord);
            AssertRoundScaledCaptain(sky, w);
            // gInitStrategicDrone.c:243: the spawned record is gSinglePlayerEntity for the score.
            Assert.Equal(sky.Record.Id, scene.Objectives!.Score.SinglePlayerEntityId);
        }
    }
}
