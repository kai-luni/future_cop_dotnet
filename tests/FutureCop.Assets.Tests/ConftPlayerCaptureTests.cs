using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class ConftPlayerCaptureTests
{
    [ConftFact]
    public void OutpostRequiresFreshSpecialPressWhileInRange()
    {
        var scene = StartScene();
        var field = scene.Objectives!;
        var outpost = field.Objectives.Single(o => o.Id == 113);

        PlacePlayer(scene, outpost);
        Frame(scene, PadButtons.None);
        Assert.Equal(0, outpost.CaptureMode);
        Assert.Equal(0, field.Score.Score[0]);

        // Press outside, on a frame with no locomotion step; entering on the next frame
        // must not turn that held button into a fresh press.
        PlacePlayer(scene, outpost, 0x40000);
        Frame(scene, PadButtons.L1, steps: 0);
        Assert.Equal(0, field.Score.Score[0]);
        PlacePlayer(scene, outpost);
        Frame(scene, PadButtons.L1);
        Assert.Equal(0, outpost.CaptureMode);
        Assert.Equal(0, field.Score.Score[0]);

        // After a hold the first up frame is Released, not Idle. A press directly out
        // of Released becomes Held, so even that re-press cannot claim the outpost.
        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.L1);
        Assert.Equal(0, outpost.CaptureMode);
        Assert.Equal(0, field.Score.Score[0]);
        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.None);

        Frame(scene, PadButtons.L1, steps: 0);
        Assert.Equal(1, outpost.CaptureMode);
        Assert.Equal(1, outpost.Team);
        Assert.Equal(1, field.Score.Score[0]);
        Assert.Equal(1, field.Score.Total[0]);
        Assert.Equal(1, field.Score.Captures[0]);

        Frame(scene, PadButtons.L1);
        Assert.Equal(1, field.Score.Score[0]);
        Assert.Equal(1, field.Score.Total[0]);
        Assert.Equal(1, field.Score.Captures[0]);
    }

    [ConftFact]
    public void SpecialPressRunsTheRetailOutpostScriptOnceAfterScoring()
    {
        var scene = StartScene();
        var field = scene.Objectives!;
        var outpost = field.Objectives.Single(o => o.Id == 113);
        var vm = scene.PurchasePads!.VmState;
        var calls = new List<(int Outpost, int Claimant, int Score, int ScriptValue)>();
        scene.OnPostCaptureScript = (objective, claimant) =>
            calls.Add((objective.Id, claimant, field.Score.Score[0], vm.SessionPointerBank[3]));
        Assert.Equal(1595, outpost.Script);
        Assert.Equal(0, vm.SessionPointerBank[3]);

        PlacePlayer(scene, outpost);
        Frame(scene, PadButtons.None);
        Assert.Empty(calls);
        Assert.Equal(0, vm.SessionPointerBank[3]);

        Frame(scene, PadButtons.L1);
        Assert.Equal(1, outpost.CaptureMode);
        Assert.Equal((113, scene.Actor.Id, 1, 63), Assert.Single(calls));

        Frame(scene, PadButtons.L1);
        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.L1);
        Assert.Single(calls);
        Assert.Equal(1, field.Score.Score[0]);
    }

    [ConftFact]
    public void PaidClaimStillPurchasesWithoutSpecialPress()
    {
        var scene = StartScene();
        var pads = scene.PurchasePads!;
        var claim = pads.FindPad(152)!;
        var tank = pads.FindPad(150)!;
        var heli = pads.FindPad(151)!;
        var score = scene.Objectives!.Score;
        score.Score[0] = 100;
        Assert.False(tank.IsEnabled);
        Assert.False(heli.IsEnabled);

        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (claim.WorldX, claim.WorldY, claim.WorldZ);
        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.None);

        var hud = scene.ScoreSession(new HudSession());
        Assert.Equal((70, 1, 0), (hud.Score0, hud.Total1, hud.Total2));
        Assert.True(claim.IsRetired);
        Assert.True(tank.IsEnabled);
        Assert.True(heli.IsEnabled);
    }

    [ConftTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void SpecialPhaseDoesNotAdvanceWhileControlsAreLocked(bool enableFiring)
    {
        var scene = StartScene(enableFiring);
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        PlacePlayer(scene, outpost);

        var walker = scene.Walker!;
        walker.Frozen = 1;
        Frame(scene, PadButtons.L1);
        Assert.Equal(0, outpost.CaptureMode);

        // Polling a locked frame would consume this press; retail leaves the phase idle.
        walker.Frozen = 0;
        Frame(scene, PadButtons.L1);
        Assert.Equal(1, outpost.CaptureMode);
    }

    [ConftFact]
    public void CaptureDecodesTheMaskedPadWordRatherThanRawButtons()
    {
        var scene = StartScene();
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        PlacePlayer(scene, outpost);

        var walker = scene.Walker!;
        walker.ControlBlock = 1;
        Frame(scene, PadButtons.L1, steps: 0);
        Assert.Equal(0, outpost.CaptureMode);

        // The input didn't reach the decoder while masked, so now it is a press.
        walker.ControlBlock = 0;
        Frame(scene, PadButtons.L1);
        Assert.Equal(1, outpost.CaptureMode);
    }

    private static LevelScene StartScene(bool enableFiring = true)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        if (enableFiring) scene.EnableFiring();
        else scene.EnableObjectives();
        return scene;
    }

    private static void PlacePlayer(LevelScene scene, CaptureObjective objective, int offsetX = 0)
    {
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (objective.X + offsetX, objective.Y, objective.Z);
    }

    private static void Frame(LevelScene scene, PadButtons buttons, int steps = 1)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
        uint translated = MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
        scene.HeldButtons = buttons;
        scene.HeldPadWord = translated;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, steps, translated, AnalogPad.Digital);
    }
}
