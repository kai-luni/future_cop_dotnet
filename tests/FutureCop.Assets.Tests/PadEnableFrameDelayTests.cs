using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 204: command <c>0x7A</c> reaches a type-14 pad through its four <c>+0x0C</c> command slots
/// and is applied by the next frame's message 6, not inline in the script that issued it.
/// <c>gSendEntityCommand</c> stores the pair (<c>8004DA84.c:57-63</c>),
/// <c>gDispatchTriggerAttachmentEntity.c:123-126</c> runs <c>gProcessTriggerEntityCommands</c> on
/// message 6 (<c>gProcessTriggerEntityCommands.c:52-84</c>), and the solo frame broadcasts message 6
/// (<c>800271A4.c:180</c>) after the command pass (<c>:179</c>) and before the map-zone walk
/// (<c>:181</c>).
///
/// On <c>CONFT.MIS</c> the one-shot <c>Cfun</c> timer T30 (<c>tEXT</c> 0x342) sends <c>0x7A</c> arg 1
/// to the heavy pads 47 and 51 once P1's score word is above 49.
///
/// RED arm: restoring the inline <see cref="PurchasePadSystem.ApplyPadCommand7A"/> call in the tag
/// dispatch of <see cref="PurchasePadSystem"/> makes the firing frame open the pads, which turns <see cref="ConftHeavyPadsStayClosedWhileTheCommandIsQueuedAndOpenOnTheNextFrame"/> and
/// <see cref="ConftFiringFrameRefusesTheL1PressAndOpensOnTheNextFrame"/> red.
/// </summary>
public sealed class PadEnableFrameDelayTests
{
    private const int Dt = RetailClock.TicksPerFrame;

    /// <summary>
    /// The translated pad word the live host feeds <see cref="LevelScene"/>: the CONFT.MIS mapping
    /// turns L1 into <see cref="WeaponInput.SpecialMask"/>, the word func_80055E10 decodes into the
    /// control-block special phase the pad gate reads.
    /// </summary>
    private static uint TranslatedPadWord(PadButtons buttons)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
        return MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
    }

    private static LevelScene StartScene(out PurchasePadSystem pads)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        // Keep the solo Sky Captain AI from spending out of the shared bank mid-test, so the score
        // word the T30 trigger reads stays at the value this test pins each frame.
        scene.SkyCaptain!.Drone!.Ai.TickTimer = 600;
        pads = scene.PurchasePads!;
        return scene;
    }

    /// <summary>
    /// Advances one frame with P1's score word pinned at 50, the way the running session holds it
    /// until the next kill or capture (the pad clock syncs gGameSession[25] at the pad phase,
    /// 8002D1A0.c:218-230).
    /// </summary>
    private static void AdvancePinned(LevelScene scene)
    {
        scene.Objectives!.Score.Score[0] = 50;
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);
    }

    [ConftFact]
    public void ConftHeavyPadsStayClosedWhileTheCommandIsQueuedAndOpenOnTheNextFrame()
    {
        var scene = StartScene(out var pads);
        var heavyTank = pads.FindPad(47)!;
        var aircraft = pads.FindPad(51)!;
        var t30 = pads.Timers[30];
        Assert.Equal((0x33D, 0x342), (t30.TriggerOffset, t30.ActionOffset));
        Assert.Equal(1, t30.Count);
        Assert.True(t30.Remaining >= Dt, "the one-shot timer has not fired yet");

        // Stand on pad 47: an L1 press would be accepted there, so the frame assertions below are
        // about the pad gate and not about the player being out of reach.
        scene.AttachWalker(new MechBody { X = heavyTank.WorldX, Y = heavyTank.WorldY, Z = heavyTank.WorldZ, Form = 0 });
        Assert.False(heavyTank.IsEnabled);
        Assert.False(aircraft.IsEnabled);
        Assert.Equal(0, pads.QueuedCommandCount(heavyTank.Attachment!));

        // Frame T: T30's action runs (tEXT 0x342: op 56 cmd 0x7A arg 1 to tags 47 and 51) and the
        // pairs land in the pads' +0x0C slots. The pads stay closed for this frame.
        int firingFrame = 0;
        for (int frame = 1; frame <= 4000 && t30.Count > 0; frame++)
        {
            AdvancePinned(scene);
            firingFrame = frame;
        }
        Assert.Equal(0, t30.Count);
        Assert.True(firingFrame > 0);
        Assert.False(heavyTank.IsEnabled, "the pad must not open in the frame that sends cmd 0x7A");
        Assert.False(aircraft.IsEnabled, "the pad must not open in the frame that sends cmd 0x7A");
        // The pair is queued, not applied: gSendEntityCommand only fills the slots.
        Assert.Equal(1, pads.QueuedCommandCount(heavyTank.Attachment!));
        Assert.Equal(1, pads.QueuedCommandCount(aircraft.Attachment!));
        Assert.Null(heavyTank.LastFire);
        Assert.Null(aircraft.LastFire);

        // Frame T+1: message 6 consumes the slots and the pads open; nothing is left queued.
        AdvancePinned(scene);
        Assert.True(heavyTank.IsEnabled, "cmd 0x7A was not applied on the frame after it was sent");
        Assert.True(aircraft.IsEnabled, "cmd 0x7A was not applied on the frame after it was sent");
        Assert.Equal(0, pads.QueuedCommandCount(heavyTank.Attachment!));
        Assert.Equal(0, pads.QueuedCommandCount(aircraft.Attachment!));
    }

    [ConftFact]
    public void ConftFiringFrameRefusesTheL1PressAndOpensOnTheNextFrame()
    {
        var scene = StartScene(out var pads);
        var heavyTank = pads.FindPad(47)!;
        var t30 = pads.Timers[30];

        scene.AttachWalker(new MechBody { X = heavyTank.WorldX, Y = heavyTank.WorldY, Z = heavyTank.WorldZ, Form = 0 });
        uint l1 = TranslatedPadWord(PadButtons.L1);

        // Advance to the frame before the one T30 fires on: firing needs Remaining - dt < 0
        // (80049564.c:51 fires only on a negative remainder).
        for (int frame = 0; frame < 4000 && (t30.Count == 0 || t30.Remaining >= Dt); frame++)
            AdvancePinned(scene);
        Assert.Equal(1, t30.Count);
        Assert.True(t30.Remaining < Dt);
        int scoreBefore = scene.Objectives!.Score.Score[0];

        // Arm the L1 press edge one step ahead (the pad walk of 800271A4.c:181 runs before the frame
        // decodes the word of :183, so the edge has to be in the control block already) and run the
        // firing frame with the press held.
        scene.AdvanceWalker(0, l1, AnalogPad.Digital);
        AdvancePinned(scene);

        Assert.Equal(0, t30.Count);                       // this was the firing frame
        Assert.False(heavyTank.IsEnabled, "the pad opened on the frame that sent cmd 0x7A");
        Assert.Equal(1, pads.QueuedCommandCount(heavyTank.Attachment!));
        // The press was refused: no script ran, no sfx, nothing debited.
        Assert.Null(heavyTank.LastFire);
        Assert.Equal(scoreBefore, scene.Objectives.Score.Score[0]);
        Assert.Equal(0, pads.VmState.ScriptVars[18]);

        // Release the press and run one frame: message 6 opens the pad, no purchase happens.
        scene.AdvanceWalker(0, 0, AnalogPad.Digital);
        AdvancePinned(scene);
        Assert.True(heavyTank.IsEnabled, "the pad did not open on the frame after cmd 0x7A");
        Assert.Equal(0, pads.QueuedCommandCount(heavyTank.Attachment!));
        Assert.Null(heavyTank.LastFire);

        // The opened pad is a normal pad again: a fresh L1 press buys the heavy tank (script 0x63F
        // debits 50, latches ScriptVars[18] and queues Csac 7).
        scene.AdvanceWalker(0, l1, AnalogPad.Digital);
        scene.Objectives.Score.Score[0] = 50;
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);
        var fire = heavyTank.LastFire ?? throw new InvalidOperationException("pad 47 did not fire after it opened");
        Assert.True(fire.Triggered);
        Assert.True(fire.Accepted);
        Assert.Equal((50, 0), (fire.ScoreBefore, fire.ScoreAfter));
        Assert.Equal(1, pads.VmState.ScriptVars[18]);
    }

    /// <summary>
    /// The slot consumer itself: <c>gProcessTriggerEntityCommands</c> walks the pad's four
    /// <c>+0x0C</c> entries, applies <c>0x7A</c> (and the <c>0x78</c>/<c>0x79</c> arms of
    /// <c>gProcessTriggerEntityCommands.c:66-69</c>), removes each applied pair with
    /// <c>gRemoveEntityCommand</c> and leaves a kind it does not know queued. No shipped script sends
    /// <c>0x78</c> or <c>0x79</c>, so those two arms are covered here as code only, not as retail data.
    /// </summary>
    [ConftFact]
    public void PadSlotsAreConsumedByMessageSixOnly()
    {
        byte[] mission = File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!);
        var world = new EntityWorld();
        var pads = PurchasePadSystem.LoadFromMission(mission, world: world)!;
        var pad = pads.FindPad(47)!;
        var entity = Assert.IsType<PurchasePad.AttachmentEntity>(pad.Attachment);
        Assert.False(pad.IsEnabled);

        // Message 6 rides the culled table D_800A8F90 (800271A4.c:178-180), so the pad has to survive
        // this frame's cull; the origin sits on the pad, as the player does when it buys there.
        world.CullActive(pad.WorldX, pad.WorldZ);
        Assert.Contains(entity, world.Active);

        // Nothing queued: the pad phase's message 6 is a no-op.
        Assert.Equal(0, pads.QueuedCommandCount(entity));
        pads.StepPadCommandSlots();
        Assert.False(pad.IsEnabled);

        // A script's op 56 stores the pair in the slots; the pad stays closed until the pad phase's
        // message 6 runs, and the frame's own broadcast of message 6 does not consume it (the port
        // applies the slots after the pad phase's score push, see AttachmentEntity.PadPhaseMessage).
        pads.VmState.OnCommandByTag!(47, 0x7A, 1);
        Assert.Equal(1, pads.QueuedCommandCount(entity));
        Assert.False(pad.IsEnabled);
        Assert.Equal(0, entity.HandleMessage(6, world, null));
        Assert.False(pad.IsEnabled);
        Assert.Equal(1, pads.QueuedCommandCount(entity));
        pads.StepPadCommandSlots();
        Assert.True(pad.IsEnabled);
        Assert.Equal(0, pads.QueuedCommandCount(entity));

        // 0x78 rewrites +0xA2, 0x79 rewrites +0xA1, both consumed by the same walk.
        short targetId = pad.TargetId;
        byte selector = pad.MatchSelector;
        Assert.True(pads.SendEntityCommand(entity, 0x78, 9));
        Assert.True(pads.SendEntityCommand(entity, 0x79, 3));
        Assert.True(pads.SendEntityCommand(entity, 0x7A, 0));
        Assert.Equal(3, pads.QueuedCommandCount(entity));
        pads.StepPadCommandSlots();
        Assert.Equal((short)9, pad.TargetId);
        Assert.Equal((byte)3, pad.MatchSelector);
        Assert.False(pad.IsEnabled, "arg 0 of cmd 0x7A closes the pad again");
        Assert.Equal(0, pads.QueuedCommandCount(entity));
        Assert.NotEqual((targetId, selector), (pad.TargetId, pad.MatchSelector));

        // A kind without a handler stays queued, like the default arm of the C switch (:80-81).
        Assert.True(pads.SendEntityCommand(entity, 0x40, 1));
        pads.StepPadCommandSlots();
        Assert.Equal(1, pads.QueuedCommandCount(entity));
        Assert.Equal((0x40, 1), pads.CommandQueueOf(entity)[0]);
    }
}
