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
        // func_80055E10 decodes the special (L1) edge of the contacted player's OWN control block
        // every frame, and the pad gate (gTestMapZoneTrigger.c:102, gTestEntityFieldMatch.c:110-125)
        // only lets the type-1 buyer through while that word is on the fresh press edge. Drive the
        // buyer's own translated L1 through the live input chain on the first frame, then release it:
        // the second frame's scan reads the buyer's own press edge and spends the buyer's bank -
        // never the other player's word (P1 via the frame flags, P2 via SecondHeldPadWord).
        uint l1 = TranslatedPadWord(PadButtons.L1);
        if (buyer == 0)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, l1, AnalogPad.Digital); // press decoded
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);  // scan spends
        }
        else
        {
            scene.SecondHeldPadWord = l1; // P2's own control-block word (func_800576A8 per player)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
            scene.SecondHeldPadWord = 0;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        }

        Assert.Equal(before - price, score[buyer]);
        Assert.Equal(other, score[1 - buyer]);
        var fire = Assert.IsType<PurchaseResult>(pad.LastFire);
        Assert.True(fire.Triggered);
        Assert.Equal((before, before - price), (fire.ScoreBefore, fire.ScoreAfter));
    }

    /// <summary>
    /// The translated pad word the live host feeds LevelScene: <see cref="MechInput.RefreshPadWords"/>
    /// maps the raw button set through the CONFT.MIS mapping and <see cref="MechInput.TranslatePadButtons"/>
    /// (func_800576A8) produces the word gWeaponSlotInput decodes. <see cref="PadButtons.L1"/> lands on
    /// the special mask <see cref="WeaponInput.SpecialMask"/> (0x02000000).
    /// </summary>
    private static uint TranslatedPadWord(PadButtons buttons)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
        return MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
    }
}
