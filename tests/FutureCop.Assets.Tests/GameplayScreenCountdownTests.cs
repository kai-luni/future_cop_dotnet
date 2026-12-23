using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Round-8 parity transfer of tests/host/leaf_entity_r8_harness.c:1042 (test_80027D9C) onto the
/// managed production path: func_80027D9C gAdvanceGameplayScreenCountdown
/// (gAdvanceGameplayScreenCountdown.c:50-95, asm/us/main.s func_80027D9C @ 0x80027D9C-0x80027E64) as
/// ported in LevelScene.AdvanceMatchResults (LevelSceneMatchResults.cs), driven through the real
/// frame path (LevelScene.AdvanceSoloFrame / AdvanceSplitFrame). Each vector is the harness vector
/// with the harness's recording stand-ins replaced by the production observables: the
/// gServiceStreamRequestQueue call by the script event ring consumer, the
/// gApplyAnimationSoundEvent(0x27, object) calls by MechWorld's func_80047088 model, the gScreenState
/// store by ObjectRegistry.ScreenState, the gScreenResetFlag word by the session pointer bank word 2
/// and the unconditional gLoadQueuedAssets tail by LevelScene.QueuedAssetTailPasses.
/// </summary>
public sealed class GameplayScreenCountdownTests
{
    private const int Delta = 5; // the harness's gFrameDelta = 5
    private const short Message = 0x03;
    private const string M2C = "CW/M2C.MIS";

    private static LevelScene ConftScene()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableObjectives();
        return scene;
    }

    private static LevelScene ConftSceneWithWalker()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableObjectives();
        return scene;
    }

    private static PurchasePadSystem Pads(LevelScene scene) =>
        Assert.IsType<PurchasePadSystem>(scene.PurchasePads);

    /// <summary>RPNS op 12 of the mission VM: gAppendScriptEvent pushes the id onto the scene's ring.</summary>
    private static void Request(PurchasePadSystem pads, short id) =>
        RpnsScriptVm.Execute(new byte[] { (byte)(0x80 | id), 0x0C, 0x00 }, pads.VmState);

    /// <summary>
    /// Harness: gWasSuspended = 1 with state 4 and countdown 3 - one call only (the asset tail), the
    /// countdown frozen and no stream service (tests/host/leaf_entity_r8_harness.c:1042).
    /// </summary>
    [ConftFact]
    public void SuspendedFrameFreezesTheCountdownAndSkipsTheStreamService()
    {
        var scene = ConftScene();
        var vm = Pads(scene).VmState;
        Assert.Equal(0, vm.EventRing.Count);
        vm.SessionPointerBank[2] = 3;
        var serviced = new List<short>();
        scene.OnScriptEvent = serviced.Add;
        Request(Pads(scene), Message);
        Assert.Equal(1, vm.EventRing.Count);

        scene.WasSuspended = true;
        int tails = scene.QueuedAssetTailPasses;
        scene.AdvanceSoloFrame(Delta, 0, 0, AnalogPad.Digital);

        Assert.Equal(3, vm.SessionPointerBank[2]);          // countdown frozen
        Assert.Equal(1, vm.EventRing.Count);                 // stream service skipped
        Assert.Empty(serviced);
        Assert.Equal(tails + 1, scene.QueuedAssetTailPasses); // the asset tail still ran
        Assert.Equal(MapObjectRegistry.ScreenStateImmediatePlay, scene.ObjectRegistry.ScreenState);
        Assert.Null(scene.MatchResult);

        // The pending event is really there: clearing the byte services it on the next frame, which
        // also decrements the countdown (3 - 1 = 2, still positive, no expiry).
        scene.WasSuspended = false;
        scene.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, vm.EventRing.Count);
        Assert.Equal(new short[] { Message }, serviced);
        Assert.Equal(2, vm.SessionPointerBank[2]);
        Assert.Null(scene.MatchResult);
    }

    /// <summary>
    /// Harness: gScreenState = 3 with countdown 3 - assets only, the countdown frozen and no stream
    /// service (tests/host/leaf_entity_r8_harness.c:1042).
    /// </summary>
    [ConftFact]
    public void OtherScreenStateFreezesTheCountdownAndSkipsTheStreamService()
    {
        var scene = ConftScene();
        var vm = Pads(scene).VmState;
        Assert.Equal(0, vm.EventRing.Count);
        vm.SessionPointerBank[2] = 3;
        var serviced = new List<short>();
        scene.OnScriptEvent = serviced.Add;
        Request(Pads(scene), Message); // pushed in state 4; the producer gate needs state < 5
        Assert.Equal(1, vm.EventRing.Count);

        scene.ObjectRegistry.ScreenState = 3;
        int tails = scene.QueuedAssetTailPasses;
        scene.AdvanceSoloFrame(Delta, 0, 0, AnalogPad.Digital);

        Assert.Equal(3, vm.SessionPointerBank[2]);          // countdown frozen
        Assert.Equal(1, vm.EventRing.Count);                 // stream service skipped
        Assert.Empty(serviced);
        Assert.Equal(tails + 1, scene.QueuedAssetTailPasses); // the asset tail still ran
        Assert.Equal(3, scene.ObjectRegistry.ScreenState);   // the gate writes no state
        Assert.Null(scene.MatchResult);

        // Back in state 4 the pending event is serviced and the countdown resumes.
        scene.ObjectRegistry.ScreenState = MapObjectRegistry.ScreenStateImmediatePlay;
        scene.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, vm.EventRing.Count);
        Assert.Equal(new short[] { Message }, serviced);
        Assert.Equal(2, vm.SessionPointerBank[2]);
    }

    /// <summary>
    /// Harness: countdown 0 (and -1) in state 4 - the stream queue still runs, zero is not
    /// decremented and does not expire (tests/host/leaf_entity_r8_harness.c:1042).
    /// </summary>
    [ConftFact]
    public void IdleCountdownStillRunsTheStreamServiceWithoutExpiring()
    {
        var scene = ConftScene();
        var vm = Pads(scene).VmState;
        Assert.Equal(0, vm.EventRing.Count);
        var serviced = new List<short>();
        scene.OnScriptEvent = serviced.Add;
        int tails = scene.QueuedAssetTailPasses;

        vm.SessionPointerBank[2] = 0;
        Request(Pads(scene), Message);
        scene.AdvanceSoloFrame(Delta, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, vm.SessionPointerBank[2]);          // zero is not decremented
        Assert.Equal(0, vm.EventRing.Count);                 // the stream service ran
        Assert.Equal(new short[] { Message }, serviced);
        Assert.Equal(MapObjectRegistry.ScreenStateImmediatePlay, scene.ObjectRegistry.ScreenState);
        Assert.Null(scene.MatchResult);                      // zero does not expire
        Assert.Equal(tails + 1, scene.QueuedAssetTailPasses);

        // The -1 expiry marker is equally "not started": a fresh scene, countdown -1.
        var second = ConftScene();
        var vm2 = Pads(second).VmState;
        Assert.Equal(0, vm2.EventRing.Count);
        var serviced2 = new List<short>();
        second.OnScriptEvent = serviced2.Add;
        vm2.SessionPointerBank[2] = -1;
        Request(Pads(second), Message);
        second.AdvanceSoloFrame(Delta, 0, 0, AnalogPad.Digital);
        Assert.Equal(-1, vm2.SessionPointerBank[2]);
        Assert.Equal(new short[] { Message }, serviced2);
        Assert.Null(second.MatchResult);
        Assert.Equal(MapObjectRegistry.ScreenStateImmediatePlay, second.ObjectRegistry.ScreenState);
    }

    /// <summary>
    /// Harness: countdown 6 with delta 5 subtracts one frame delta to 1 and keeps running
    /// (tests/host/leaf_entity_r8_harness.c:1042).
    /// </summary>
    [ConftFact]
    public void PositiveCountdownDecrementsByTheFrameDelta()
    {
        var scene = ConftScene();
        var vm = Pads(scene).VmState;
        vm.SessionPointerBank[2] = 6;
        int tails = scene.QueuedAssetTailPasses;

        scene.AdvanceSoloFrame(Delta, 0, 0, AnalogPad.Digital);

        Assert.Equal(1, vm.SessionPointerBank[2]);          // 6 - 5
        Assert.Equal(MapObjectRegistry.ScreenStateImmediatePlay, scene.ObjectRegistry.ScreenState);
        Assert.Null(scene.MatchResult);                      // still running
        Assert.Equal(tails + 1, scene.QueuedAssetTailPasses);
    }

    /// <summary>
    /// Harness: session mode 0 (W(session, 0x5C) = 0), countdown 5 with delta 5 reaches exactly zero
    /// and expires - the -1 marker is stored, the state becomes 0xB and no player sound runs
    /// (tests/host/leaf_entity_r8_harness.c:1042). CONFT's load scripts set +0x5C = 1 (Cact 12 script
    /// 2, PurchasePathTests), so the mode-0 branch is seeded the way the harness seeds it.
    /// </summary>
    [ConftFact]
    public void ExpiryStoresMinusOneAndSelectsState0xBWithoutPlayerSounds()
    {
        var scene = ConftSceneWithWalker();
        var vm = Pads(scene).VmState;
        Assert.Equal(1, vm.GameSession[RpnsVmState.SessionGameMode]);
        vm.GameSession[RpnsVmState.SessionGameMode] = 0;
        vm.SessionPointerBank[2] = 5;
        var events = new List<int>();
        scene.WalkerWorld!.SoundEvent = events.Add;
        int tails = scene.QueuedAssetTailPasses;

        scene.AdvanceSoloFrame(Delta, 0, 0, AnalogPad.Digital);

        Assert.Equal(-1, vm.SessionPointerBank[2]);         // the expiry marker
        Assert.Equal(MapObjectRegistry.ScreenStateCountdownExit, scene.ObjectRegistry.ScreenState);
        Assert.DoesNotContain(0x27, events);                 // no gApplyAnimationSoundEvent on 0xB
        Assert.Equal(tails + 1, scene.QueuedAssetTailPasses);
        // The port's results-subset latch still runs on this synthetic branch (retail PA always
        // carries +0x5C == 1); what follows a retail 0xB is the untraced finish-module path.
    }

    /// <summary>
    /// Harness: session mode 1 (W(session, 0x5C) = 1) with countdown 1 - the expiry calls
    /// gApplyAnimationSoundEvent(0x27, object) on each present gPlayerEntities entry and selects
    /// state 0xD (tests/host/leaf_entity_r8_harness.c:1042). A solo scene has only slot 0 present,
    /// so exactly one call runs, and it stops the walker's looping track through the production
    /// func_80047088 model (gApplyAnimationSoundEvent.c:67-90: request bit 0x20, track 7 = stop).
    /// </summary>
    [ConftFact]
    public void SessionModeOneExpiryStopsThePresentPlayerTrackAndSelectsState0xD()
    {
        var scene = ConftSceneWithWalker();
        var vm = Pads(scene).VmState;
        Assert.Equal(1, vm.GameSession[RpnsVmState.SessionGameMode]);
        Assert.Null(scene.SecondPlayer);
        var world = scene.WalkerWorld!;
        var events = new List<int>();
        world.SoundEvent = events.Add;
        var cues = new List<(byte Id, int Slot)>();
        scene.OnPlayerOneShot = (id, owner) => cues.Add((id, owner?.SlotC1 ?? -1));
        world.SetLoopingSound(0, 3); // func_800471C4: a track loop playing on the walker's stream
        Assert.True(world.StreamPlaying[0]);
        vm.SessionPointerBank[2] = 1;
        int tails = scene.QueuedAssetTailPasses;

        scene.AdvanceSoloFrame(Delta, 0, 0, AnalogPad.Digital);

        Assert.Equal(-1, vm.SessionPointerBank[2]);
        Assert.Equal(MapObjectRegistry.ScreenStateImmediateAlt, scene.ObjectRegistry.ScreenState);
        Assert.Single(events.Where(e => e == 0x27));         // one 0x27 call, for the present slot
        Assert.False(world.StreamPlaying[0]);                 // the loop stop (:79-80)
        var cue = Assert.Single(cues.Where(c => c.Id == (byte)(3 + 0x32))); // stop cue track + 0x32
        Assert.Equal(0, cue.Slot);                            // on the walker's own entity
        Assert.Equal(tails + 1, scene.QueuedAssetTailPasses);
    }

    /// <summary>
    /// Harness: session mode 1 with both player slots present - one 0x27 call per present player in
    /// slot order, then state 0xD (tests/host/leaf_entity_r8_harness.c:1042). The split scene drives
    /// the real two-player frame path (AdvanceSplitFrame) with a loop playing on each player's
    /// stream, so the slot order is pinned by the stop cues' owners.
    /// </summary>
    [ConftFact]
    public void SplitModeExpiryStopsBothPlayerTracksInSlotOrderAndSelectsState0xD()
    {
        var scene = ConftSceneWithWalker();
        scene.EnableSecondPlayer();
        var vm = Pads(scene).VmState;
        Assert.Equal(1, vm.GameSession[RpnsVmState.SessionGameMode]);
        Assert.NotNull(scene.SecondPlayer);
        var world = scene.WalkerWorld!;
        Assert.Equal(2, world.Players);
        var events = new List<int>();
        world.SoundEvent = events.Add;
        var cues = new List<(byte Id, int Slot)>();
        scene.OnPlayerOneShot = (id, owner) => cues.Add((id, owner?.SlotC1 ?? -1));
        world.SetLoopingSound(0, 3);
        world.SetLoopingSound(1, 5);
        vm.SessionPointerBank[2] = 1;
        int tails = scene.QueuedAssetTailPasses;

        scene.AdvanceSplitFrame(Delta, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

        Assert.Equal(-1, vm.SessionPointerBank[2]);
        Assert.Equal(MapObjectRegistry.ScreenStateImmediateAlt, scene.ObjectRegistry.ScreenState);
        Assert.Equal(2, events.Count(e => e == 0x27));        // one call per present player
        Assert.False(world.StreamPlaying[0]);
        Assert.False(world.StreamPlaying[1]);
        var stops = cues.Where(c => c.Id == (byte)(3 + 0x32) || c.Id == (byte)(5 + 0x32)).ToList();
        Assert.Equal(2, stops.Count);
        Assert.Equal((byte)(3 + 0x32), stops[0].Id);                 // slot 0 first ...
        Assert.Equal(0, stops[0].Slot);
        Assert.Equal((byte)(5 + 0x32), stops[1].Id);                 // ... then slot 1
        Assert.Equal(1, stops[1].Slot);
        Assert.Equal(tails + 1, scene.QueuedAssetTailPasses);
    }

    /// <summary>
    /// Harness: a missing first player does not hide the second - gPlayerEntities[0] = 0 with slot 1
    /// present still calls gApplyAnimationSoundEvent(0x27) for slot 1
    /// (tests/host/leaf_entity_r8_harness.c:1042). The scene API cannot construct a second player
    /// without a first, so the slot-skip vector pins the production helper directly; the frame-path
    /// tests above pin the wiring.
    /// </summary>
    [ConftFact]
    public void AMissingFirstSlotDoesNotHideTheSecondPlayerTrackStop()
    {
        var scene = ConftSceneWithWalker();
        scene.EnableSecondPlayer();
        var world = scene.WalkerWorld!;
        var events = new List<int>();
        world.SoundEvent = events.Add;
        world.SetLoopingSound(0, 3);
        world.SetLoopingSound(1, 5);

        LevelScene.StopPresentPlayerTracks(world, null, scene.SecondPlayer);

        Assert.Equal(new[] { 0x27 }, events);                 // exactly one call
        Assert.True(world.StreamPlaying[0]);                  // slot 0 untouched
        Assert.False(world.StreamPlaying[1]);                 // slot 1 stopped
    }

    /// <summary>
    /// The port's results subset stays scoped to the Sky Captain match: on a Crime War mission (no
    /// Captain record) the frame path still runs the stream service and the unconditional asset tail
    /// but never decrements the countdown word (todo 312 scope; the CW match end is not ported).
    /// </summary>
    [MissionFact(M2C)]
    public void CrimeWarFrameRunsTheServiceAndTheTailButNotTheCountdown()
    {
        var scene = new LevelScene(RetailMissions.Find(M2C)!);
        scene.EnableObjectives();
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        var vm = pads.VmState;
        Assert.Null(scene.SkyCaptain?.Record);
        vm.SessionPointerBank[2] = 6;
        var serviced = new List<short>();
        scene.OnScriptEvent = serviced.Add;
        Assert.Equal(0, vm.EventRing.Count);
        Request(pads, Message);
        int tails = scene.QueuedAssetTailPasses;

        scene.AdvanceSoloFrame(Delta, 0, 0, AnalogPad.Digital);

        Assert.Equal(6, vm.SessionPointerBank[2]);           // no countdown outside the subset
        Assert.Equal(0, vm.EventRing.Count);                 // the stream service still ran
        Assert.Equal(new short[] { Message }, serviced);
        Assert.Null(scene.MatchResult);
        Assert.Equal(tails + 1, scene.QueuedAssetTailPasses); // the asset tail still ran
    }
}
