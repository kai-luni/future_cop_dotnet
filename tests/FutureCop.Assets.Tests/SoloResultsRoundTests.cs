using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The solo round counter the first results draw formats (gDrawPlayerResultsScreen func_80028164,
/// gDrawPlayerResultsScreen.c:108-118): the completed-round counter plus one as the display, and
/// that counter advanced by one only when the two result words differ (the victory case).
/// </summary>
public class SoloResultsRoundTests
{
    [Fact]
    public void SoloVictoryPresentsTheNextRoundAndAdvancesTheCounterOnce()
    {
        // tests/host/leaf_entity_harness.c:796-799 (@leaf 80028164) seeds round 5, observes format
        // argument 6 and a counter of 6 after the first winning solo draw.
        int counter = 5;

        int round = LevelScene.LatchSoloRound(ref counter, MatchOutcome.Victory);

        Assert.Equal(6, round);
        Assert.Equal(6, counter);
    }

    [Fact]
    public void SoloDefeatPresentsTheNextRoundButHoldsTheCounter()
    {
        // Same first-draw path with equal result words: gScratchBlockPtr[2] != 0 skips the increment
        // (gDrawPlayerResultsScreen.c:115-117), so the count stays at 5.
        int counter = 5;

        int round = LevelScene.LatchSoloRound(ref counter, MatchOutcome.Defeat);

        Assert.Equal(6, round);
        Assert.Equal(5, counter);
    }

    [RetailFact]
    public void LevelSceneVictorySeamFromSeed5PresentsRound6AndAdvancesTheSharedRoundWord() =>
        AssertLevelSceneSeamFromSeed5(MatchOutcome.Victory, expectedCounter: 6);

    [RetailFact]
    public void LevelSceneDefeatSeamFromSeed5PresentsRound6AndHoldsTheSharedRoundWord() =>
        AssertLevelSceneSeamFromSeed5(MatchOutcome.Defeat, expectedCounter: 5);

    /// <summary>
    /// The results latch on the production scene. Retail has one word for the round and the Captain's
    /// strategy level: <c>gGameSession +0x4C</c> (session word 19), cleared at boot (gGameMain.c:207),
    /// read by gInitStrategicDrone.c:134-139 and advanced by the first 1P results draw
    /// (gDrawPlayerResultsScreen.c:111-117). A fresh scene therefore starts at word 0 with strategy
    /// level 0, and the results increment is visible through the session bank, the scene's round word
    /// and the Captain's level alike.
    /// </summary>
    private static void AssertLevelSceneSeamFromSeed5(MatchOutcome outcome, int expectedCounter)
    {
        string disc = Assert.IsType<string>(LevelTerrainTests.FindDisc());
        var level = new LevelScene(Path.Combine(disc, "PA", "CONFT.MIS"));
        level.EnableObjectives();
        var vm = level.PurchasePads!.VmState;
        Assert.Equal(0, level.SessionRoundWord);
        Assert.Equal(0, vm.GameSession[19]);
        Assert.Equal(0, level.SkyCaptain!.Difficulty);

        vm.SessionPointerBank[2] = 1;
        vm.GameSession[0x40 / 4] = outcome == MatchOutcome.Victory ? 0 : 1;
        // The harness seed (tests/host/leaf_entity_harness.c:796-799): round word 5.
        level.SessionRoundWord = 5;

        level.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);

        Assert.Equal(outcome, level.MatchResult);
        Assert.Equal(6, level.ResultRound);
        Assert.Equal(expectedCounter, level.SessionRoundWord);
        Assert.Equal(expectedCounter, vm.GameSession[19]);
        Assert.Equal(expectedCounter, level.SkyCaptain.Difficulty);

        // Repeated frame advances after match end neither change the snapshot nor advance again.
        level.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);
        Assert.Equal(6, level.ResultRound);
        Assert.Equal(expectedCounter, level.SessionRoundWord);
    }
}
