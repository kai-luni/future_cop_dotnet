using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// <c>gDrawResultsTextBlock</c> (func_80027F80, gDrawResultsTextBlock.c:67-106) against the host vectors
/// of <c>tests/host/leaf_entity_harness.c:679-713</c> (@leaf 80027F80), and the retail table it reads.
/// </summary>
public class ResultsTextBlockTests
{
    /// <summary>
    /// func_80049340 fixture of the host harness (leaf_entity_harness.c:324-341): eight pixels per
    /// glyph. Its fake formatter emits a single glyph for a formatted number, so the five-glyph label
    /// measures 40 while both stat strings measure 8 - the widths 40/8/8 of the acceptance.
    /// </summary>
    private static int FixtureWidth(string text) => text == "Label" ? 40 : 8;

    /// <summary>The host stream of leaf_entity_harness.c:672-675, including its trailing stat code.</summary>
    private static byte[] HostStream() => new byte[] { 2, 0x19, 0x1A, 0x40, 0x4F, 0x1B, 0x40 };

    private static readonly string[] HostLabels = BuildHostLabels();

    private static string[] BuildHostLabels()
    {
        var labels = new string[ResultsTextBlockData.LabelCount];
        labels[2] = "Label";
        return labels;
    }

    [Fact]
    public void HostStreamDrawsOnlyAtThreePositionsAndTruncatesTheColour()
    {
        // leaf_entity_harness.c:679-701: x = 100, colour 0x12340008, stats 27 and 18450. Row 0 draws
        // the label at 100 - 40/4, the blank row consumes nine pixels, the tightened row five.
        var scratch = new ResultsTextBlockScratch { Cursor = 3 };
        var queried = new List<int>();
        var lines = new List<ResultsTextLine>();

        ResultsTextBlock.Draw(HostLabels, HostStream(), 100, unchecked((int)0x12340008),
            id => { queried.Add(id); return id == 15 ? 18450 : 27; }, FixtureWidth, scratch, lines);

        Assert.Equal(new[]
        {
            new ResultsTextLine("Label", 90, 33, 8),
            new ResultsTextLine("27", 98, 56, 8),
            new ResultsTextLine("01:02", 98, 65, 8),
        }, lines);
        // Each stat is queried once, and the terminated stream stops before its trailing code.
        Assert.Equal(new[] { 0, 15 }, queried);
        // Two stats consume two cache words and store the raw values, not the rendered ones.
        Assert.Equal(5, scratch.Cursor);
        Assert.Equal(27, scratch[3]);
        Assert.Equal(18450, scratch[4]);
    }

    [Fact]
    public void ReusedWordCachesRenderWithoutQueryingThePlayer()
    {
        // leaf_entity_harness.c:703-712: reuse flag 1, cursor 3, raw words 71 and 18000 (one minute).
        var scratch = new ResultsTextBlockScratch { Reuse = true, Cursor = 3 };
        scratch[3] = 71;
        scratch[4] = 18000;
        var queried = new List<int>();
        var lines = new List<ResultsTextLine>();

        ResultsTextBlock.Draw(HostLabels, HostStream(), 100, 2,
            id => { queried.Add(id); return -999; }, FixtureWidth, scratch, lines);

        Assert.Empty(queried);
        Assert.Equal(new[] { "Label", "71", "01:00" }, lines.Select(line => line.Text).ToArray());
        Assert.Equal(5, scratch.Cursor);
        // The time conversion rounds before it splits: (18450 + 150) / 300 = 62 ticks, not 61.
        Assert.Equal("01:02", ResultsTextBlock.FormatTimeMmSs(18450));
        Assert.Equal("01:00", ResultsTextBlock.FormatTimeMmSs(18000));
    }

    [Fact]
    public void TerminatorFirstDrawsNothingAndSkipCodesAdvanceTheLine()
    {
        // gDrawResultsTextBlock.c:73-76 returns before drawing when the block opens with 0x1B.
        var scratch = new ResultsTextBlockScratch { Cursor = 3 };
        var lines = new List<ResultsTextLine>();
        ResultsTextBlock.Draw(HostLabels, new byte[] { 0x1B, 0x40 }, 100, 8, _ => 1, FixtureWidth, scratch, lines);
        Assert.Empty(lines);
        Assert.Equal(3, scratch.Cursor);

        // 0x19 draws nothing but keeps the pitch: the only label lands on the second line.
        lines.Clear();
        ResultsTextBlock.Draw(HostLabels, new byte[] { 0x19, 0x02, 0x1B }, 100, 8, _ => 1, FixtureWidth, scratch, lines);
        Assert.Equal(new ResultsTextLine("Label", 90, 42, 8), Assert.Single(lines));
    }

    [RetailFact]
    public void RetailTableAndStreamsLoadFromTheDiscExecutable()
    {
        var data = ResultsTextBlockData.LoadFromExecutable(LoadSlus());

        // D_8009F2C0 points at the label pointer table; the pointers reach the strings of the image.
        Assert.Equal("W I N N E R", data.Labels[0]);
        Assert.Equal("L O S E R", data.Labels[1]);
        Assert.Equal("LEVEL 10", data.Labels[2]);
        Assert.Equal("Outposts Claimed", data.Labels[14]);
        Assert.Equal("Current Points", data.Labels[16]);
        Assert.Equal("Points Scored", data.Labels[17]);
        Assert.Equal("%ld", data.DecimalFormat);
        Assert.Equal("%02ld:%02ld", data.TimeMmSsFormat);

        // D_8009AC2C ends on the five time/point ids and the terminator the todo names.
        Assert.Equal(new byte[] { 0x53, 0x4F, 0x50, 0x51, 0x52, 0x1B }, data.MiddleStatCodes[^6..]);
        Assert.Equal(ResultsTextBlock.EndCode, data.MiddleStatCodes[^1]);
        Assert.Equal(ResultsTextBlock.EndCode, data.CenterLabelCodes[^1]);
    }

    [RetailFact]
    public void SoloResultsPanelDrawsThePlayerBlockRowsOfBothColumns()
    {
        string disc = Assert.IsType<string>(LevelTerrainTests.FindDisc());
        var level = new LevelScene(Path.Combine(disc, "PA", "CONFT.MIS"));
        level.EnableMechMovement();
        level.EnableObjectives();
        var pads = Assert.IsType<PurchasePadSystem>(level.PurchasePads);
        var walker = Assert.IsType<MechBody>(level.Walker);
        var vm = pads.VmState;
        vm.SessionPointerBank[2] = 1;
        vm.GameSession[0x40 / 4] = 0;
        level.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);
        Assert.Equal(MatchOutcome.Victory, level.MatchResult);

        // The middle stat stream D_8009AC2C is { 0x4C, 0x4D, 0x4E, 0x53, 0x4F, 0x50, 0x51, 0x52 }: the
        // session ids 12/13/14 and then the player-block ids 19 and 15..18 of gGetPlayerResultsStat
        // (:89-90 for 19, :78 for 15/16, :74-78 for 17/18). The centre label stream draws the rows
        // D_8009F2C0 names for them: ids 14/16/17 (Outposts Claimed, Current Points, Points Scored)
        // and 18/19/20/21/22 (Total Time, First Death, First Outpost, Time as Walker, Time as
        // Hovercraft).
        vm.GameSession[0x21] = 4212;
        vm.GameSession[0x19] = 6300;
        vm.GameSession[0x1F] = 7400;
        vm.GameSession[0x22] = 4213;
        vm.GameSession[0x1A] = 6301;
        vm.GameSession[0x20] = 7401;
        var rows = level.ResultRows;

        Assert.Equal(new[]
        {
            "Outposts Claimed", "Current Points", "Points Scored", "Total Time", "First Death",
            "First Outpost", "Time as Walker", "Time as Hovercraft",
        }, rows.Select(row => row.Label).ToArray());

        // The session rows follow the live words of both columns (0x21/0x19/0x1F and, without a
        // player, 0x22/0x1A/0x20 of gGetPlayerResultsStat.c:48-61).
        Assert.Equal(new[] { "4212", "6300", "7400" }, rows.Take(3).Select(row => row.Player).ToArray());
        Assert.Equal(new[] { "4213", "6301", "7401" }, rows.Take(3).Select(row => row.Opponent).ToArray());

        // The five player-block rows draw a line on both sides. No ported code writes the block words
        // yet (the writer audit of todo 223), so both columns render the zero of a fresh block: the
        // ids from 15 on print as the 300-tick time (gDrawResultsTextBlock.c:96-98). The no-player
        // column substitutes gPlayerEntities[0]->player for id 19 (:89), answers 0 for 17/18
        // (:70-71) and reads the module defaults table of :86 for 15/16, which the port holds empty.
        Assert.Equal(new[] { "00:00", "00:00", "00:00", "00:00", "00:00" },
            rows.Skip(3).Select(row => row.Player).ToArray());
        Assert.Equal(new[] { "00:00", "00:00", "00:00", "00:00", "00:00" },
            rows.Skip(3).Select(row => row.Opponent).ToArray());

        // The block of the column is the live player unit of that side: the panel is the port's
        // player block, not a second copy of the session words.
        Assert.Equal(0, walker.Port);
    }

    [RetailFact]
    public void ResultsWordRowsFreezeOnTheFirstDrawAndTheNextEntryClearsThem()
    {
        string disc = Assert.IsType<string>(LevelTerrainTests.FindDisc());
        var level = new LevelScene(Path.Combine(disc, "PA", "CONFT.MIS"));
        level.EnableMechMovement();
        level.EnableObjectives();
        var pads = Assert.IsType<PurchasePadSystem>(level.PurchasePads);
        var vm = pads.VmState;
        vm.SessionPointerBank[2] = 1;
        vm.GameSession[0x40 / 4] = 0;
        level.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);
        Assert.Equal(MatchOutcome.Victory, level.MatchResult);

        // The frame loop re-copies the score words from the match every frame, so the words the draw
        // reads are written after the entry frame, like the VM writes of the production path.
        vm.GameSession[0x19] = 6300;

        // The first draw of the entry fetches the raw words (gDrawPlayerResultsScreen.c:121 resets the
        // cursor, :201 leaves word 0 zero), so this read is retail's first results frame.
        Assert.Equal("6300", level.ResultRows[1].Player);

        // gDrawPlayerResultsScreen.c:201 sets word 0 after that frame, so the later frames re-render
        // the words of gDrawResultsTextBlock.c:79-84 instead of re-reading the session bank.
        vm.GameSession[0x19] = 6301;
        Assert.Equal("6300", level.ResultRows[1].Player);

        // A new entry re-allocates the block (gDrawPlayerResultsScreen.c:108-111), so the next draw is
        // a fetch frame again and follows the live words.
        level.ResetResultsTextBlock();
        Assert.Equal("6301", level.ResultRows[1].Player);
    }

    [Fact]
    public void AnUnansweredStatWordStillStepsTheCursorSoTheNextRowKeepsItsIndex()
    {
        // A stream whose first stat code is an id the port cannot answer (0x4F = 15, the defaults
        // table word of a no-player column) and whose second is a modelled one (0x51 = 17, the
        // walker time word). gDrawResultsTextBlock.c:85 steps the raw-word cursor for both.
        byte[] stream = { 0x4F, 0x51, 0x1B };
        var scratch = new ResultsTextBlockScratch { Cursor = 3 };
        var queried = new List<int>();
        var first = new List<ResultsTextLine>();

        ResultsTextBlock.Draw(HostLabels, stream, 100, 8,
            id => { queried.Add(id); return id == 0x11 ? 9000 : null; }, FixtureWidth, scratch, first);

        Assert.Equal(new[] { 15, 17 }, queried);
        // The unanswered row draws nothing (deviation, see Draw) but stores no word; the modelled one
        // lands on the word the cursor had reached.
        Assert.Equal(new ResultsTextLine("00:30", 98, 42, 8), Assert.Single(first));
        Assert.Equal(5, scratch.Cursor);
        Assert.Equal(0, scratch[3]);
        Assert.Equal(9000, scratch[4]);

        // The re-render of the same entry starts at word 3 again and reads the words back at the same
        // indices: the modelled row keeps its value, the unanswered one shows the unwritten word.
        scratch.Cursor = 3;
        scratch.Reuse = true;
        var reuse = new List<ResultsTextLine>();
        ResultsTextBlock.Draw(HostLabels, stream, 100, 8, id => { queried.Add(id); return null; },
            FixtureWidth, scratch, reuse);

        Assert.Equal(new[] { 15, 17 }, queried);
        Assert.Equal(new[]
        {
            new ResultsTextLine("00:00", 98, 33, 8),
            new ResultsTextLine("00:30", 98, 42, 8),
        }, reuse);
        Assert.Equal(5, scratch.Cursor);
    }

    [Fact]
    public void PlayerBlockIdsFollowTheCHostVectors()
    {
        // tests/host/leaf_hw_free_a_harness.c:803-880 (@leaf 80059E9C): one player block with -1501 at
        // +0x20, 1602 at +0x24, a = 700, b = -250 and index 1; a defaults table with 0x4321 at
        // values[5] and 1555/-1666 at +0x48/+0x4C; the fallback block with a = 3000, b = 450.
        var session = new int[0x30];
        for (int i = 0; i < session.Length; i++) session[i] = 1000 + i * 7;
        var block = new PlayerStatWords { A = 700, B = -250 };
        SetWord32(block, 0x10, -1501);
        SetWord32(block, 0x12, 1602);
        block[5] = 0xBEEF;
        var defaults = new PlayerStatWords();
        defaults[5] = 0x4321;
        SetWord32(defaults, 0x10, 1555);
        SetWord32(defaults, 0x12, -1666);
        var fallback = new PlayerStatWords { A = 3000, B = 450 };

        // Ids below 15: the zero-extended u16 of the block, or of the defaults table without a player
        // (gGetPlayerResultsStat.c:65-66).
        Assert.Equal(0xBEEF, PlayerResultsStats.Resolve(session, 1, block, fallback, defaults, 5));
        Assert.Equal(0x4321, PlayerResultsStats.Resolve(session, null, null, fallback, defaults, 5));

        // Ids 12..14 are session words indexed by the signed block index (:48-61), 0x22/0x1A/0x20
        // without a player.
        Assert.Equal(session[0x22], PlayerResultsStats.Resolve(session, 1, block, fallback, defaults, 12));
        Assert.Equal(session[0x1A], PlayerResultsStats.Resolve(session, 1, block, fallback, defaults, 13));
        Assert.Equal(session[0x20], PlayerResultsStats.Resolve(session, 1, block, fallback, defaults, 14));
        Assert.Equal(session[0x22], PlayerResultsStats.Resolve(session, null, null, fallback, defaults, 12));

        // Ids 15/16: the s32 at +0x20/+0x24 of the block (:78) or at +0x48/+0x4C of the defaults
        // table (:86), aliasing two u16 value words.
        Assert.Equal(-1501, PlayerResultsStats.Resolve(session, 1, block, fallback, defaults, 15));
        Assert.Equal(1602, PlayerResultsStats.Resolve(session, 1, block, fallback, defaults, 16));
        Assert.Equal(1555, PlayerResultsStats.Resolve(session, null, null, fallback, defaults, 15));
        Assert.Equal(-1666, PlayerResultsStats.Resolve(session, null, null, fallback, defaults, 16));
        // Without the defaults table those two ids have no word to print.
        Assert.Null(PlayerResultsStats.Resolve(session, null, null, fallback, null, 15));
        Assert.Null(PlayerResultsStats.Resolve(session, null, null, fallback, null, 16));

        // Ids 17/18: a and b of the block, 0 without a player (:70-71, :74-78).
        Assert.Equal(700, PlayerResultsStats.Resolve(session, 1, block, fallback, defaults, 17));
        Assert.Equal(-250, PlayerResultsStats.Resolve(session, 1, block, fallback, defaults, 18));
        Assert.Equal(0, PlayerResultsStats.Resolve(session, null, null, fallback, defaults, 17));
        Assert.Equal(0, PlayerResultsStats.Resolve(session, null, null, fallback, defaults, 18));

        // From 19 on the sum a + b, substituting gPlayerEntities[0]->player without a column (:88-90).
        Assert.Equal(450, PlayerResultsStats.Resolve(session, 1, block, fallback, defaults, 19));
        Assert.Equal(3450, PlayerResultsStats.Resolve(session, null, null, fallback, defaults, 19));
        Assert.Equal(450, PlayerResultsStats.Resolve(session, 1, block, fallback, defaults, 25));
    }

    /// <summary>Writes the two u16 value words the ids 15 and 16 alias (gGetPlayerResultsStat.c:78).</summary>
    private static void SetWord32(PlayerStatWords block, int firstValue, int value)
    {
        block[firstValue] = unchecked((ushort)value);
        block[firstValue + 1] = unchecked((ushort)(value >> 16));
    }

    private static byte[] LoadSlus()
    {
        var candidates = new[]
        {
            Environment.GetEnvironmentVariable("FUTURECOP_SLUS"),
            LevelTerrainTests.FindDisc() is string disc ? Path.Combine(disc, "SLUS_007.39") : null,
        };
        foreach (var candidate in candidates)
            if (!string.IsNullOrEmpty(candidate) && File.Exists(candidate)) return File.ReadAllBytes(candidate);
        throw new InvalidOperationException("SLUS_007.39 is not available.");
    }
}
