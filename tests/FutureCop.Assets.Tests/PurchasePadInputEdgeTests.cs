using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 111: a purchase-pad debit is gated by the contacted player's <em>own</em> L1 press edge, not
/// by zone occupancy and not by the other player's pad.
///
/// func_80055E10 (gWeaponSlotInput) decodes every player entity's own translated word into the
/// control-block special phase with the func_8005780C edge machine (idle -&gt; press on a new down,
/// press -&gt; held while down, held -&gt; released on up, otherwise idle), and the pad gate rejects a
/// type-1 candidate while that phase is off the press edge: gTestMapZoneTrigger.c:102
/// (<c>other-&gt;ptrAC-&gt;unk40 != 0</c>) and the gTestEntityFieldMatch.c:110-125 sweep of each
/// D_8009FA58 entry's <c>unkAC-&gt;unk40</c>.
///
/// These regressions drive the live production frame (<see cref="LevelScene.AdvanceSoloFrame"/>) and
/// the live input translation (<see cref="MechInput.RefreshPadWords"/> +
/// <see cref="MechInput.TranslatePadButtons"/>) rather than poking the phase directly, so they also
/// serve as the mutation proof: with the L1 gate removed the "no input" and "held" arms would
/// re-trigger the pad, and with the old shared-input bug the "P1 presses while far away" arm would
/// spend P2's bank.
///
/// Pads 47/53 run the one-shot dreadnought script (pool 0x63F / 0x67F; latch <c>ScriptVars[18]</c> /
/// <c>[20]</c>, see docs/precinct-assault-map-objects.md and
/// PurchasePathTests.Cact14DreadnoughtPadsRearmWhenTheirBoughtUnitRetires). The first press edge is
/// accepted and debits; every later press edge still <em>re-triggers</em> the pad - the input gate
/// passed - but the script denies it (sfx 73) until the bought unit retires. The arms below therefore
/// pin the input edge machine (the pad re-triggers on each fresh edge and never on idle/held), not a
/// second debit; re-arming after the unit dies is covered by PurchasePathTests.
/// </summary>
public sealed class PurchasePadInputEdgeTests
{
    private const int Dt = RetailClock.TicksPerFrame;

    /// <summary>
    /// The translated pad word the live host feeds LevelScene: RefreshPadWords maps the raw button set
    /// through the CONFT.MIS mapping and TranslatePadButtons (func_800576A8) produces the word
    /// gWeaponSlotInput decodes. PadButtons.L1 lands on <see cref="WeaponInput.SpecialMask"/>.
    /// </summary>
    private static uint TranslatedPadWord(PadButtons buttons)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
        return MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
    }

    private static LevelScene StartPadScene(int padId, out PurchasePad pad)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        // Keep the solo Sky Captain AI from spending out of a session bank mid-test (PadScoreBankTests does the same).
        scene.SkyCaptain!.Drone!.Ai.TickTimer = 600;
        pad = scene.PurchasePads!.FindPad(padId)!;
        Assert.Equal(PurchasePadKind.TriggerAttachment, pad.Kind);
        pad.Flags &= 0xEF; // clear the offer-state bit 0x10 so IsEnabled is true; flag 0x04 (walker gate) stays
        Assert.True(pad.IsEnabled);
        Assert.True(pad.RequiresWalkerMode);
        var score = scene.Objectives!.Score.Score;
        score[0] = 500;
        score[1] = 500;
        return scene;
    }

    /// <summary>
    /// P1 on a type-14 pad: zone occupancy alone must not spend, a fresh press edge spends exactly
    /// once, a held button does not re-trigger the pad, and a later fresh press edge re-triggers it
    /// (the one-shot script then denies the re-purchase). Each arm is a mutation target: removing the
    /// L1 gate makes the "no input" and "held" arms re-trigger.
    /// </summary>
    [ConftFact]
    public void FirstPlayerDebitNeedsHisOwnPressEdgeAndDoesNotReSpendWhileHeld()
    {
        var scene = StartPadScene(47, out var pad);
        Assert.Equal(12, pad.TargetId);
        scene.AttachWalker(new MechBody { X = pad.WorldX, Y = pad.WorldY, Z = pad.WorldZ, Form = 0 });
        var score = scene.Objectives!.Score.Score;
        uint l1 = TranslatedPadWord(PadButtons.L1);

        // No input: the scan reads the idle phase (Busy) and the pad must not fire at all.
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);
        Assert.Null(pad.LastFire);
        Assert.Equal(500, score[0]);

        // Press and hold: frame 1 decodes the L1 down into the press edge (this frame's scan still saw
        // idle); frame 2's scan reads the press edge, spends and latches the one-shot script; frame 3's
        // scan reads the held phase and the gate blocks any re-trigger.
        scene.AdvanceSoloFrame(Dt, 0, l1, AnalogPad.Digital);
        Assert.Null(pad.LastFire);
        Assert.Equal(500, score[0]);
        scene.AdvanceSoloFrame(Dt, 0, l1, AnalogPad.Digital);
        Assert.True(pad.LastFire is { Triggered: true, Accepted: true });
        Assert.Equal(450, score[0]);
        int afterFirstBuy = pad.LastTriggerFrame;
        scene.AdvanceSoloFrame(Dt, 0, l1, AnalogPad.Digital);
        Assert.Equal(afterFirstBuy, pad.LastTriggerFrame); // held phase blocks the re-trigger
        Assert.Equal(450, score[0]);

        // Second press: release back through released to idle, then a fresh press edge re-triggers the
        // pad (the input gate passed). The one-shot script denies the re-purchase (sfx 73), so the bank
        // stays at 450 - the edge machine cycled, the script latch is what refuses.
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital); // held -> released
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital); // released -> idle
        scene.AdvanceSoloFrame(Dt, 0, l1, AnalogPad.Digital); // decode idle -> press
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital); // scan press -> re-trigger
        Assert.True(afterFirstBuy < pad.LastTriggerFrame); // fresh press edge re-triggered the pad
        Assert.True(pad.LastFire is { Triggered: true, Accepted: false }); // one-shot script denied
        Assert.Equal(450, score[0]);
    }

    /// <summary>
    /// The second player's debit is gated by P2's own control block, never P1's. P1 presses L1 while
    /// standing far away and P2's bank must stay untouched; P2's own press edge (driven through
    /// SecondHeldPadWord, the per-player word func_800576A8 stores at control +0x30) then spends P2's
    /// bank once, a held button does not re-trigger, and a later press re-triggers. This is the
    /// mutation proof for the per-player association: with the old shared-input bug the "P1 presses"
    /// arm would spend P2's bank, and with the gate removed the idle/held arms would re-trigger.
    /// </summary>
    [ConftFact]
    public void SecondPlayerDebitUsesHisOwnPressEdgeNotFirstPlayers()
    {
        var scene = StartPadScene(53, out var pad);
        Assert.Equal(16, pad.TargetId);
        // P1 (the required walker) stands far away with no pad under him; P2 stands on the pad.
        scene.AttachWalker(new MechBody { X = 0x200000, Y = 0, Z = 0x200000, Form = 0 });
        scene.AttachSecondPlayer(new MechBody { X = pad.WorldX, Y = pad.WorldY, Z = pad.WorldZ, Form = 0 }, 16);
        var score = scene.Objectives!.Score.Score;
        uint l1 = TranslatedPadWord(PadButtons.L1);

        // P1 presses L1 while far away: his edge must never reach P2's pad, and P2 has no word of his
        // own yet, so nothing spends. (Shared-input mutation: P1's edge would clear P2's Busy and the
        // pad under P2 would fire.)
        scene.AdvanceSoloFrame(Dt, 0, l1, AnalogPad.Digital);
        scene.AdvanceSoloFrame(Dt, 0, l1, AnalogPad.Digital);
        Assert.Null(pad.LastFire);
        Assert.Equal(500, score[1]);
        Assert.Equal(500, score[0]);

        // P2's own press edge spends P2's bank, then held blocks the re-trigger: drive P2's word
        // through SecondHeldPadWord and keep it down across the purchase.
        scene.SecondHeldPadWord = l1;
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital); // decode P2 idle->press; scan saw idle
        Assert.Null(pad.LastFire);
        Assert.Equal(500, score[1]);
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital); // scan P2 press -> spend; decode press->held
        Assert.True(pad.LastFire is { Triggered: true, Accepted: true });
        Assert.Equal(450, score[1]);
        Assert.Equal(500, score[0]); // P1's bank is untouched by P2's purchase
        int afterFirstBuy = pad.LastTriggerFrame;
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital); // scan P2 held -> gate blocks; decode held->held
        Assert.Equal(afterFirstBuy, pad.LastTriggerFrame);
        Assert.Equal(450, score[1]);

        // Second press: release back to idle, then a fresh edge re-triggers the pad (gate passed); the
        // one-shot script denies the re-purchase, so P2's bank stays at 450.
        scene.SecondHeldPadWord = 0;
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital); // decode held -> released
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital); // decode released -> idle
        scene.SecondHeldPadWord = l1;
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital); // decode idle -> press
        scene.SecondHeldPadWord = 0;
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital); // scan P2 press -> re-trigger; decode press->idle
        Assert.True(afterFirstBuy < pad.LastTriggerFrame); // fresh press edge re-triggered the pad
        Assert.True(pad.LastFire is { Triggered: true, Accepted: false }); // one-shot script denied
        Assert.Equal(450, score[1]);
        Assert.Equal(500, score[0]);
    }

    /// <summary>
    /// Todo 158. The P1 base helipad is a type-95 map zone (Cact 106) whose <c>Cact</c> slot 0 is the
    /// raw RPNS offset 0. Retail never stores that raw word in <c>node-&gt;script</c>: the queued
    /// request is rebased by the pool base before the tag switch (gLoadQueuedAssets.c:145,
    /// <c>gRegisterResourceWithBias.c:29</c>) and the zone loader copies the rebased value
    /// (gLoadMapZone.c:115), so <c>if (node-&gt;script != 0)</c> (gTestMapZoneTrigger.c:106) holds and
    /// pool byte 0 - the helipad purchase body - runs. Reading the raw 0 as "no script" made the pad
    /// fire without buying, which is the reported unresponsive small-aircraft purchase.
    ///
    /// This is the host-input regression: the pad is found by the real loader, the walker stands in
    /// its box, the node caches the player through the real D_800A8F90 scan, and only the translated
    /// L1 word of the player's own control block (func_800576A8 -&gt; gWeaponSlotInput -&gt;
    /// <c>ptrAC-&gt;unk40</c>, 80031C74.c:102) opens the gate. No pad flag is forced and
    /// <see cref="PurchasePadSystem.FireMapZone"/> is never called directly, so the trigger path, the
    /// debit and the launch are all production code.
    /// </summary>
    [ConftFact]
    public void MapZoneHelipadDebitsAndLaunchesOnTheOwnPressEdgeOnly()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        scene.SkyCaptain!.Drone!.Ai.TickTimer = 600;
        var pads = scene.PurchasePads!;
        var pad = pads.FindPad(106)!;
        Assert.Equal(PurchasePadKind.MapZone, pad.Kind);
        Assert.Equal(0, pad.Script0Offset);      // raw offset 0, i.e. the pool base script
        Assert.True(pad.IsEnabled);
        Assert.True(pad.RequiresWalkerMode);
        scene.AttachWalker(new MechBody { X = pad.WorldX, Y = pad.WorldY, Z = pad.WorldZ, Form = 0 });
        var score = scene.Objectives!.Score.Score;
        var session = pads.VmState.GameSession;
        var bank = session[RpnsVmState.SessionScoreP1];
        Assert.Equal(bank, score[0]);

        // 80031DE8.c:119-144: the node rescan is jittered by its u16 timer (800319D4.c:142), so the
        // cached target arrives after a random number of frames. Until then nothing can fire.
        for (int frame = 0; scene.MapZoneTargetOf(pad)?.RecordId != 12; frame++)
        {
            Assert.Null(pad.LastFire);
            Assert.True(frame < 600, "the node never cached the P1 player");
            scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);
        }

        // Standing on the pad is not a purchase: the flag-4 gate of 80031C74.c:102 refuses a busy
        // (idle-phase) player, so the walk fires nothing while L1 is untouched.
        for (int frame = 0; frame < 3; frame++)
        {
            scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);
            Assert.Null(pad.LastFire);
        }
        int s0 = score[0];
        Assert.Equal(0, session[RpnsVmState.SessionHelisP1]);

        // Press L1: the first frame decodes the press edge (the scan of that frame still saw idle),
        // the second frame's scan sees the press edge, opens the gate and runs the purchase body.
        uint l1 = TranslatedPadWord(PadButtons.L1);
        scene.AdvanceSoloFrame(Dt, 0, l1, AnalogPad.Digital);
        Assert.Null(pad.LastFire);
        Assert.Equal(s0, score[0]);
        scene.AdvanceSoloFrame(Dt, 0, l1, AnalogPad.Digital);
        Assert.True(pad.LastFire is { Triggered: true, Accepted: true });
        Assert.Equal(63, pad.LastFire!.Value.SfxId);           // purchase-accepted sfx
        Assert.Equal(s0 - 1, score[0]);                        // exactly one point
        Assert.Equal(1, session[RpnsVmState.SessionHelisP1]);

        // Held: the phase is off the press edge, so the gate blocks every further scan.
        for (int frame = 0; frame < 2; frame++)
        {
            scene.AdvanceSoloFrame(Dt, 0, l1, AnalogPad.Digital);
            Assert.Equal(s0 - 1, score[0]);
            Assert.Equal(1, session[RpnsVmState.SessionHelisP1]);
        }

        // The counted helicopter is queued by the script and drained into the live Csac 34 unit.
        for (int frame = 0; frame < 3; frame++)
            scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);
        Assert.Contains(scene.CsacSpawner!.SpawnedUnits, u => u.SourceSlot.Record.Id == 34);
        Assert.Equal(1, session[RpnsVmState.SessionHelisP1]);
    }
}