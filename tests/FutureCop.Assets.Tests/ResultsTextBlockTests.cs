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
    public void SoloResultsPanelDecodesTheRetailColumnWithTheLiveSessionWords()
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

        // Retail reads the words at draw time (80028164:164 -> 80027F80:84 -> 80059E9C:41), so the
        // rows follow the live session bank of the running match.
        vm.GameSession[0x21] = 4212;
        vm.GameSession[0x19] = 6300;
        vm.GameSession[0x1F] = 7400;
        var rows = level.ResultRows;

        // Only the three session-word ids are ported; the player-block rows of the stream draw
        // nothing and are omitted (see the deviation on ResultsTextBlock.Draw, todo 223).
        Assert.Equal(new[] { "Outposts Claimed", "Current Points", "Points Scored" },
            rows.Select(row => row.Label).ToArray());
        Assert.Equal(new[] { "4212", "6300", "7400" }, rows.Select(row => row.Player).ToArray());
        Assert.Equal(new[]
        {
            vm.GameSession[0x22].ToString(), vm.GameSession[0x1A].ToString(), vm.GameSession[0x20].ToString(),
        }, rows.Select(row => row.Opponent).ToArray());

        // A second write shows through the same call: nothing is latched by the panel. Deviation from
        // retail, which reuses the words of its first drawn frame (gDrawPlayerResultsScreen.c:201 ->
        // gDrawResultsTextBlock.c:79-84, todo 223).
        vm.GameSession[0x19] = 6301;
        Assert.Equal("6301", level.ResultRows[1].Player);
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
