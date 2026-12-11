using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The solo round counter the first results draw formats (gDrawPlayerResultsScreen func_80028164,
/// gDrawPlayerResultsScreen.c:108-118): session +0x4C plus one as the display, and that word
/// advanced by one only when the two result words differ (the victory case).
/// </summary>
public class SoloResultsRoundTests
{
    [Fact]
    public void SoloVictoryPresentsTheNextRoundAndAdvancesTheCounterOnce()
    {
        // tests/host/leaf_entity_harness.c:796-799 (@leaf 80028164) seeds round 5, observes format
        // argument 6 and a counter of 6 after the first winning solo draw.
        var session = new int[0x30];
        session[LevelScene.RoundWord] = 5;

        int round = LevelScene.LatchSoloRound(session, MatchOutcome.Victory);

        Assert.Equal(6, round);
        Assert.Equal(6, session[LevelScene.RoundWord]);
    }

    [Fact]
    public void SoloDefeatPresentsTheNextRoundButHoldsTheCounter()
    {
        // Same first-draw path with equal result words: gScratchBlockPtr[2] != 0 skips the increment
        // (gDrawPlayerResultsScreen.c:115-117), so the count stays at 5.
        var session = new int[0x30];
        session[LevelScene.RoundWord] = 5;

        int round = LevelScene.LatchSoloRound(session, MatchOutcome.Defeat);

        Assert.Equal(6, round);
        Assert.Equal(5, session[LevelScene.RoundWord]);
    }

    [Fact]
    public void RoundCounterIsTheSharedSessionWordAndNotASecondSlot()
    {
        // D_8009FA94 +0x4C is one word: func_80028164:114-116 formats and advances it,
        // func_800331CC:134-139 clamps the same word to 0..9, and
        // PurchasePadSystem.SyncFromEconomy copies it from DroneStrategy.Glob.S4C
        // (800336DC.c:62-82). The port must not add a private counter beside it.
        Assert.Equal(0x4C / 4, LevelScene.RoundWord);
        Assert.Equal(19, LevelScene.RoundWord);

        var session = new int[0x30];
        session[LevelScene.RoundWord] = 5;
        LevelScene.LatchSoloRound(session, MatchOutcome.Victory);
        Assert.Equal(0, session[LevelScene.RoundWord - 1]);
        Assert.Equal(0, session[LevelScene.RoundWord + 1]);
    }
}
