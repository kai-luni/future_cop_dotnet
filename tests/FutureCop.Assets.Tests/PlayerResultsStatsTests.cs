using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Result stat ids 12..14 of gGetPlayerResultsStat (func_80059E9C, gGetPlayerResultsStat.c:41-62):
/// session words 0x21/0x19/0x1F plus the signed player index, or 0x22/0x1A/0x20 without a player.
/// </summary>
public class PlayerResultsStatsTests
{
    [Fact]
    public void SessionWordIdsFollowTheCHostVectors()
    {
        // tests/host/leaf_hw_free_a_harness.c:823-825: every word distinct, 1000 + i * 7.
        var session = new int[0x30];
        for (int i = 0; i < session.Length; i++)
            session[i] = 1000 + i * 7;
        Assert.Equal(1000 + 0x22 * 7, session[0x22]);
        Assert.Equal(1000 + 0x1A * 7, session[0x1A]);
        Assert.NotEqual(session[0x21], session[0x22]);

        // func_80059E9C player index +1 (harness :847-849): base + index.
        Assert.Equal(session[0x22], PlayerResultsStats.Read(session, 1, 12));
        Assert.Equal(session[0x1A], PlayerResultsStats.Read(session, 1, 13));
        Assert.Equal(session[0x20], PlayerResultsStats.Read(session, 1, 14));

        // Player index 0 selects the slot-0 words, one below the index +1 words.
        Assert.Equal(session[0x21], PlayerResultsStats.Read(session, 0, 12));
        Assert.Equal(session[0x19], PlayerResultsStats.Read(session, 0, 13));
        Assert.Equal(session[0x1F], PlayerResultsStats.Read(session, 0, 14));

        // Signed index -1 (harness :850-852): the index is added as a signed s32.
        Assert.Equal(session[0x20], PlayerResultsStats.Read(session, -1, 12));
        Assert.Equal(session[0x18], PlayerResultsStats.Read(session, -1, 13));
        Assert.Equal(session[0x1E], PlayerResultsStats.Read(session, -1, 14));

        // No player (harness :853-855): the word after the slot-0 word, i.e. the player 1 side.
        Assert.Equal(new ResultStatColumn(session[0x22], session[0x1A], session[0x20]),
            PlayerResultsStats.ReadColumn(session, null));
        Assert.Equal(new ResultStatColumn(session[0x21], session[0x19], session[0x1F]),
            PlayerResultsStats.ReadColumn(session, 0));
        Assert.Equal(new ResultStatColumn(session[0x22], session[0x1A], session[0x20]),
            PlayerResultsStats.ReadColumn(session, 1));

        // Only ids 12..14 are session words; the reader does not guess the other families.
        Assert.Throws<ArgumentOutOfRangeException>(() => PlayerResultsStats.Read(session, 0, 11));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlayerResultsStats.Read(session, 0, 15));
    }

    [RetailFact]
    public void FinishedMatchPanelReadsIds12To14FromTheSessionWordsTheVmWrote()
    {
        string disc = Assert.IsType<string>(LevelTerrainTests.FindDisc());
        var flow = new MenuFlow(Path.Combine(disc, "CW", "FE.MIS"), SceneKind.Level,
            TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        const uint enter = 36, down = 116;
        foreach (uint key in new[] { down, down, enter, enter, enter, enter, enter })
        {
            flow.HandleKey(key);
            flow.HandleKeyRelease(key);
        }
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        var level = Assert.IsType<LevelScene>(flow.Level);
        Assert.Equal("CONFT.MIS", Path.GetFileName(level.MissionPath));
        var pads = Assert.IsType<PurchasePadSystem>(level.PurchasePads);
        var walker = level.Walker!;
        var spawner = level.CsacSpawner!;
        var vm = pads.VmState;
        const int goalId = 240, unitId = 75, team = 1, timerIndex = 2;
        var goal = pads.FindPad(goalId)!;
        Assert.Equal(unitId, goal.TargetId);
        var timer = pads.Timers[timerIndex];
        int timerCount = timer.Count;

        // The production path of PrecinctAssaultMatchEndTests: the real Csac unit enters the retail
        // goal zone, whose script starts the screen countdown.
        var slot = Assert.Single(spawner.Slots.Where(s => s.Record.Id == unitId));
        slot.Timer = -1;
        slot.Flags = 0;
        walker.X = goal.WorldX;
        walker.Y = goal.WorldY;
        walker.Z = goal.WorldZ;
        const double fiveTicks = 0.017;
        flow.Advance(fiveTicks);
        var unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.SourceSlot.Record.Id == unitId));
        Assert.Equal(team, unit.Team);
        unit.X = goal.WorldX;
        unit.Y = goal.WorldY;
        unit.Z = goal.WorldZ;
        goal.MapZoneTimer = 1;
        flow.Advance(fiveTicks);
        Assert.Same(unit, level.MapZoneTargetOf(goal));
        for (int frame = 0; frame < 200 && vm.SessionPointerBank[2] == 0; frame++)
            flow.Advance(fiveTicks);
        Assert.Equal(timerCount - 1, timer.Count);
        Assert.True(vm.SessionPointerBank[2] > 0);

        while (vm.SessionPointerBank[2] > 1)
        {
            int remaining = vm.SessionPointerBank[2];
            int ticks = Math.Min(60, remaining - 1);
            flow.Advance((ticks + 0.5) / RetailClock.TicksPerSecond);
            Assert.Equal(remaining - ticks, vm.SessionPointerBank[2]);
        }
        flow.HandleKey(enter);
        flow.Advance(1.5 / RetailClock.TicksPerSecond);
        Assert.Equal(-1, vm.SessionPointerBank[2]);
        Assert.Equal(MenuScreen.Results, flow.Screen);
        Assert.Equal(MatchOutcome.Victory, level.MatchResult);
        Assert.Equal(0, walker.Port);

        // Retail reads the words at draw time (80028164 -> 80027F80 -> 80059E9C on every frame), so
        // the panel data follows the live session bank. The frame row labels are the retail table
        // strings of D_8009F2C0 that the centre label stream D_8009ABF0 draws on the rows of stat ids
        // 12, 13 and 14. The frame loop re-copies S[25]/S[26] and S[31]/S[32] from the match score each
        // frame (SyncFromMatchScore), which is why the VM writes land after the result latched; the
        // results screen no longer steps the level.
        int[] written = WriteDistinctWordsThroughVm(vm);
        var panel = Assert.IsType<MenuPanel>(flow.Panel((_, fallback) => fallback));
        Assert.Equal("Victory", panel.Heading);
        // The panel is the eight rows of the middle stat stream D_8009AC2C: the three session rows and
        // the player-block rows of gGetPlayerResultsStat (ids 19, 15, 16, 17, 18 = Total Time, First
        // Death, First Outpost, Time as Walker, Time as Hovercraft of the D_8009F2C0 table). The block
        // of the player column is the live state block of the player entity (MechBody.Stats), which
        // func_800588D4:249-253 fed during this match: the ticks of the walker form at +0x28 (id 17)
        // and none of the hover form at +0x2C (id 18), so id 19 draws their a + b sum (:88-90). This
        // match never raised the player's claim word +0x84 + 4 * 0, so +0x24 (id 16) was not stamped
        // (:251-252) and +0x20 (id 15) has no writer. The no-player column answers 0 for 17/18
        // (:70-71), reads the empty defaults table of :86 for 15/16 and substitutes the active player's
        // block for 19 (:89), which is why its total repeats the player's.
        // The store of gUpdatePlayerEntity.c:250 adds arg1, this frame's gFrameDelta (the message 6
        // payload of gRunSoloSessionFrame.c:180), so the walker word counts the fifty frames of this
        // match with their own clock deltas and not their locomotion substeps: nineteen 0.017 s frames
        // of 5 ticks each with a sixth where the carried fraction fills (96, the host carries the
        // fraction of MenuFlow.Advance), twenty-nine countdown frames at the 0x3C cap of
        // gStepGameplayFrameTime.c:102-104 (29 x 60 = 1740) and the last two frames at 4 and 2 ticks.
        // 96 + 1740 + 4 + 2 = 1842, which the 300-tick conversion of gDrawResultsTextBlock.c:96-98
        // still renders as the 00:06 of the rows below.
        Assert.Equal(1842, walker.Stats.A);
        Assert.Equal(0, walker.Stats.B);
        Assert.Equal(0, walker.Stats.Word32(0x12));
        Assert.Equal(new[]
        {
            $"Outposts Claimed: {written[0x21]} - {written[0x22]}",
            $"Current Points: {written[0x19]} - {written[0x1A]}",
            $"Points Scored: {written[0x1F]} - {written[0x20]}",
            "Total Time: 00:06 - 00:06",
            "First Death: 00:00 - 00:00",
            "First Outpost: 00:00 - 00:00",
            "Time as Walker: 00:06 - 00:00",
            "Time as Hovercraft: 00:00 - 00:00",
        }, panel.Entries);
        Assert.Equal(new ResultStatColumn(written[0x21], written[0x19], written[0x1F]), level.ResultStats.Player);
        Assert.Equal(new ResultStatColumn(written[0x22], written[0x1A], written[0x20]), level.ResultStats.Opponent);

        // The panel words are the ones the first draw of the entry stored, so a second VM write does
        // not reach them (gDrawPlayerResultsScreen.c:201 -> gDrawResultsTextBlock.c:79-84). ResultStats
        // reads the live session bank and does follow the write.
        int[] rewritten = WriteDistinctWordsThroughVm(vm, 9000);
        panel = Assert.IsType<MenuPanel>(flow.Panel((_, fallback) => fallback));
        Assert.Equal($"Current Points: {written[0x19]} - {written[0x1A]}", panel.Entries[1]);
        Assert.NotEqual($"Current Points: {rewritten[0x19]} - {rewritten[0x1A]}", panel.Entries[1]);
        Assert.Equal(rewritten[0x22], level.ResultStats.Opponent.Stat12);
    }

    /// <summary>
    /// Writes a distinct value into every session word 0x17..0x23 through the VM's store opcode 29
    /// (gGameSession[a] = b, 80069D68.c:231-233), so the six stat words and all their neighbours
    /// differ. Returns the values written, indexed by word.
    /// </summary>
    private static int[] WriteDistinctWordsThroughVm(RpnsVmState vm, int baseValue = 5000)
    {
        var written = new int[0x24];
        var script = new List<byte>();
        for (int word = 0x17; word <= 0x23; word++)
        {
            int value = baseValue + word * 13;
            written[word] = value;
            script.Add(4); // 32-bit immediate
            script.Add((byte)(value >> 24));
            script.Add((byte)(value >> 16));
            script.Add((byte)(value >> 8));
            script.Add((byte)value);
            script.Add((byte)(0x80 | word)); // session index immediate
            script.Add(29); // gGameSession[index] = value
        }
        script.Add(0);
        RpnsScriptVm.Execute(script.ToArray(), vm);
        for (int word = 0x17; word <= 0x23; word++)
            Assert.Equal(written[word], vm.GameSession[word]);
        return written;
    }
}
