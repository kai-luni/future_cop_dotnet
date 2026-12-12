using FutureCop.Assets;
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
        Frame(scene, PadButtons.L1);
        Frame(scene, PadButtons.L1);
        // The claim script queues its retire command while it runs; gDispatchQueuedEntityCommands
        // only acts on it at the top of the next frame, so one more frame is needed before
        // IsRetired flips. L1 is released here, so the held phase blocks any second purchase.
        // The pads the claim enables only take cmd 0x7A on the following frame
        // (gProcessTriggerEntityCommands.c:52-84), which is why the retire needs one frame past that.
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

    [ConftTheory]
    [InlineData(77, 0x1800, 2, 2, 0, 1, 0, 1, 0, 1)]
    [InlineData(75, 0x1800, 1, 1, 1, 0, 1, 0, 1, 0)]
    public void AiUnitStandingOnAnOutpostCapturesWithoutSpecialPress(
        int recordId, int spawnId, int team, int mode, int score0, int score1, int total0, int total1,
        int playerCaptures, int singlePlayerCaptures)
    {
        // Retail: the pair sweep offers every actor to a touching outpost (message 10) and
        // 8002D1A0.c:150 accepts type 5 without the special-press gate of :140-149. Team 2 is the
        // strategic drone's team in CONFT, so its capture takes the gSinglePlayerEntity branch of
        // RecordCapture (8002D1A0.c:204-210; vector 1p_capturer_id_mismatch); team 1 is the human
        // player's, so it takes the player loop (:211-224; vector 1p_human_capture).
        var scene = StartScene();
        var field = scene.Objectives!;
        var outpost = field.Objectives.Single(o => o.Id == 113);
        var record = MissionEntities.Parse(File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!))
            .Single(r => r.Id == recordId && r.Container == EntityContainer.Csac);
        Assert.Equal(5, record.Type);
        var unit = Assert.IsType<SpawnedCsacUnit>(scene.CsacSpawner!.TrySpawn(
            scene.CsacSpawner.Register(record with { Id = spawnId })!, 1));
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        drone.Ai.Limit = short.MaxValue; // no strategy spend on this tick
        drone.Ai.TickTimer = 500;

        // Off the outpost: the frame must book nothing.
        (unit.X, unit.Y, unit.Z) = (outpost.X, outpost.Y, outpost.Z + 0x80000);
        Frame(scene, PadButtons.None);
        Assert.Equal(0, outpost.CaptureMode);
        Assert.Equal(0, field.Score.Score[0] + field.Score.Score[1]);

        (unit.X, unit.Y, unit.Z) = (outpost.X, outpost.Y, outpost.Z);
        var offered = Assert.Single(scene.NonPlayerCaptureCandidates());
        Assert.Equal((unit.Id, 5, team, unit.PairCoord!.Value.X, unit.PairCoord.Value.Z),
            (offered.Id, offered.Type, offered.Team, offered.X, offered.Z));
        Frame(scene, PadButtons.None);

        Assert.Equal(mode, outpost.CaptureMode);
        Assert.Equal(team, outpost.Team);
        Assert.Equal(4, outpost.StateA6);
        Assert.Equal(4, outpost.StateDE);
        Assert.Equal(team, outpost.ChildPart!.Team);
        Assert.Equal((score0, score1), (field.Score.Score[0], field.Score.Score[1]));
        Assert.Equal((total0, total1), (field.Score.Total[0], field.Score.Total[1]));
        Assert.Equal((playerCaptures, singlePlayerCaptures),
            (field.Score.Captures[0], field.Score.SinglePlayerCaptures));
        // e->unk134->unk18 = 0 (:221) through OnSinglePlayerCapture; the message-6 tick keeps counting otherwise.
        Assert.True(singlePlayerCaptures == 0 ? drone.Ai.TickTimer > 0 : drone.Ai.TickTimer == 0);

        // Latched: a second frame books nothing more, and the next drone tick mirrors score[1].
        Frame(scene, PadButtons.None);
        Assert.Equal((score0, score1), (field.Score.Score[0], field.Score.Score[1]));
        Assert.Equal(score1, sky.Economy.F68);
    }

    [ConftFact]
    public void NonPlayerCaptureCandidates_OmitTypesRetailRejects()
    {
        // 8002D1A0.c:150-152: only types 5 and 0x25 pass; the type-9 flyer is not offered.
        var scene = StartScene();
        var flyer = MissionEntities.Parse(File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!))
            .First(r => r.Type == 9 && r.Container == EntityContainer.Csac);
        Assert.IsType<SpawnedCsacUnit>(scene.CsacSpawner!.TrySpawn(scene.CsacSpawner.Register(flyer)!, 1));
        Assert.Empty(scene.NonPlayerCaptureCandidates());
    }

    [ConftFact]
    public void DroneOnAnOutpostCapturesThroughTheSoloFrame_BooksTheSinglePlayerBranch()
    {
        // The strategic drone is gSinglePlayerEntity (func_800331CC:243); its capture runs the
        // 1P branch of MatchScore.RecordCapture (8002D1A0.c:204-210; vector 1p_drone_capture).
        var scene = StartScene();
        var field = scene.Objectives!;
        var outpost = field.Objectives.Single(o => o.Id == 113);
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        Assert.Equal(sky.Team, field.Score.SinglePlayerTeam);
        drone.Body.Pos[0] = outpost.X;
        drone.Body.Pos[2] = outpost.Z;
        drone.Ai.TickTimer = 500;
        drone.Ai.Limit = short.MaxValue;

        Frame(scene, PadButtons.None);

        Assert.Equal(2, outpost.CaptureMode);
        Assert.Equal(sky.Team, outpost.Team);
        Assert.Equal((0, 1), (field.Score.Score[0], field.Score.Score[1]));
        Assert.Equal((0, 1), (field.Score.Total[0], field.Score.Total[1]));
        Assert.Equal(1, field.Score.SinglePlayerCaptures);
        Assert.Equal(0, field.Score.Captures[0]);
        Assert.Equal(1, sky.Economy.F68);
        Assert.Equal(6, sky.Economy.FE0);
        Assert.Equal(0, drone.Ai.TickTimer);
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
