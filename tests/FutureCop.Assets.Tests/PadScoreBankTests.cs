using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class PadScoreBankTests
{
    [ConftTheory]
    [InlineData(107, 0, 12, 1)]
    [InlineData(109, 1, 16, 1)]
    [InlineData(47, 0, 12, 50)]
    [InlineData(53, 1, 16, 50)]
    public void PadFireReportsTheTargetPlayersBank(int padId, int buyer, int targetId, int price)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        // Keep the solo AI from spending out of word 26 before the split-screen pad pass.
        scene.SkyCaptain!.Drone!.Ai.TickTimer = 600;
        var pad = scene.PurchasePads!.FindPad(padId)!;
        Assert.Equal(targetId, pad.TargetId);

        var atPad = new MechBody { X = pad.WorldX, Y = pad.WorldY, Z = pad.WorldZ };
        var away = new MechBody { X = 0x200000, Z = 0x200000 };
        scene.AttachWalker(buyer == 0 ? atPad : away);
        scene.AttachSecondPlayer(buyer == 1 ? atPad : away, 16);
        if (pad.Kind == PurchasePadKind.MapZone)
            pad.MapZoneTimer = 0; // Let the frame's retail candidate scan acquire the target.
        else
            pad.Flags &= 0xEF; // Begin with the base offer already enabled.

        var score = scene.Objectives!.Score.Score;
        score[0] = 59;
        score[1] = 61;
        int before = score[buyer];
        int other = score[1 - buyer];

        // Retail triggers pass arg2 = actor id & 0x7FFF; the HUD score array starts at word 25.
        // Both the script's real debit and the production result must select that same bank.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);

        Assert.Equal(before - price, score[buyer]);
        Assert.Equal(other, score[1 - buyer]);
        var fire = Assert.IsType<PurchaseResult>(pad.LastFire);
        Assert.True(fire.Triggered);
        Assert.Equal((before, before - price), (fire.ScoreBefore, fire.ScoreAfter));
    }
}
