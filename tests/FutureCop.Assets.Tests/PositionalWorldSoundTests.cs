using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Positional world SFX and the todo-86 purchase/capture cue.
///
/// Positional world SFX: the mixer's position-aware entry <see cref="SoundMixer.PlayPositionalEffect"/> ports
/// gPlayPositionalSoundEffect (func_80047284.c) over gPlaySpatialSoundBankSlot (func_80046F9C.c)
/// with the spatial mix of gComputeSpatialSoundAttenuation (func_800458E8.c, single listener,
/// stereo pan) and gComputeSpatialSoundPan (func_800460D4.c); the producers
/// (LevelSceneArmy / LevelEnemyFire OnPlaySound, the Elevator end sound) are wired in the live
/// scene through <see cref="LevelScene.SfxMixer"/>.
///
/// 86: <see cref="LevelScene.PlaySessionSfx"/> ports gPlayPendingSessionSoundEffect
/// (func_80049260.c:28-34) - the frame-close consume-and-clear of session word 60
/// (gUpdateFrameCloseHud.c:45, pointer bound at gBindGameSessionPointers.c:48) - at the pad fire
/// call sites and at the frame close that covers the post-capture script.
///
/// The call-contract vectors of func_80047284 and func_80049260 are transferred from
/// tests/host/leaf_vsound_r5_harness.c in the PS1 repo (test_play_positional /
/// test_play_pending_session).
/// </summary>
public sealed class PositionalWorldSoundTests
{
    private static string Conft => LevelSceneRetirementTests.FindMission()!;
    private static SoundBank ConftBank() => SoundBank.FromMisFile(Conft);
    private static SoundMixer ConftMixer() => new(ConftBank());

    // ------------------------------------------------ func_80047284 call contract
    // (leaf_vsound_r5_harness.c test_play_positional: 0xFF aborts without a voice, otherwise the
    // starter gets (arg1, arg2, slot, 0, 1)).

    [ConftFact]
    public void PositionalUnresolvableIdAbortsWithoutVoice()
    {
        var mixer = ConftMixer();
        Assert.Null(ConftBank().LookupEffect(0x45)); // the resolver's 0xFF case (id 0x45 >= limit)
        bool started = mixer.PlayPositionalEffect(0x45, 0x111, 0x222, 0, 0, 0);
        Assert.False(started);
        // Only the two reserved D_800A1810 handles are active (gInitSoundPools.c:97-101); the
        // unresolvable id started no voice of its own.
        Assert.Equal(2, mixer.ActiveVoiceCount);
        var play = Assert.Single(mixer.RecentPlays);
        Assert.Equal(SoundMixer.SoundPlayKind.Positional, play.Kind);
        Assert.Equal(0x45, play.Id);
        Assert.Equal((0x111, 0x222), (play.SourceX, play.SourceZ)); // arg1/arg2 forwarded
        Assert.False(play.Started);
    }

    [ConftFact]
    public void PositionalFoundIdStartsOneShotVoiceAtTheSourcePosition()
    {
        var mixer = ConftMixer();
        Assert.NotNull(ConftBank().LookupEffect(0x2F));
        bool started = mixer.PlayPositionalEffect(0x2F, 0x111, 0x222, 0, 0, 0);
        Assert.True(started);
        Assert.Equal(3, mixer.ActiveVoiceCount); // the one-shot + the 2 reserved handles (gInitSoundPools.c:97-101)
        Assert.Equal(0, mixer.ActiveWeaponLoopCount); // trailing class word 1 = one-shot, not a loop
        var play = Assert.Single(mixer.RecentPlays);
        Assert.Equal(SoundMixer.SoundPlayKind.Positional, play.Kind);
        Assert.Equal(0x2F, play.Id);
        Assert.Equal((0x111, 0x222), (play.SourceX, play.SourceZ));
        Assert.True(play.Started);
        var mix = SpatialSound.ComputeAttenuation(0x111, 0x222, 0, 0, 0x40);
        Assert.True(mix.Audible);
        Assert.Equal(mix.Volume, play.Volume);
        Assert.Equal(SpatialSound.ComputePan(mix.Dx, mix.Dz, 0), play.Pan);
    }

    [ConftFact]
    public void PositionalZeroSourceIsNonPositionalFullVolumeCenterPan()
    {
        // func_800458E8.c:88-101: (0, 0) means "at the listener" - like func_80046C84(id, 0):
        // mix->volume = D_8009F330, which gInitSoundState (80044F8C.c:48) sets to 0x40.
        var mixer = ConftMixer();
        Assert.True(mixer.PlayPositionalEffect(0x2F, 0, 0, 0x12345, 0x6789, 0x400));
        var play = Assert.Single(mixer.RecentPlays);
        Assert.Equal(0x40, play.Volume);
        Assert.Equal(0x40, play.Pan);
        Assert.Equal(3, mixer.ActiveVoiceCount); // the one-shot + the 2 reserved handles
    }

    [ConftFact]
    public void PositionalBeyondMaxDistanceStartsNoVoice()
    {
        var mixer = ConftMixer();
        Assert.False(mixer.PlayPositionalEffect(0x2F, 0x20000, 0, 0, 0, 0));
        // Only the two reserved D_800A1810 handles are active (gInitSoundPools.c:97-101).
        Assert.Equal(2, mixer.ActiveVoiceCount);
        Assert.False(Assert.Single(mixer.RecentPlays).Started);
    }

    // ------------------------------------------------ pan / attenuation boundaries

    [Fact]
    public void ApproxLength2MatchesTheRetailPiecewiseFormula()
    {
        // func_8001A074: |a|,|b| swapped so a >= b; the (a>>1) < b branch replaces the pair.
        Assert.Equal(0, SpatialSound.ApproxLength2(0, 0));
        Assert.Equal(4, SpatialSound.ApproxLength2(3, 4));   // second branch: 618>>7=4, b=1 -> 4
        Assert.Equal(4, SpatialSound.ApproxLength2(-3, -4));
        Assert.Equal(0x20000, SpatialSound.ApproxLength2(0x20000, 0)); // first branch, b = 0
        Assert.Equal(0x1FFFF, SpatialSound.ApproxLength2(0, -0x1FFFF));
    }

    [Fact]
    public void AttenuationGatesAt0x1FFFFAndScalesLinearlyOver0x20000()
    {
        const int master = 0x7F;
        // (0,0) source: non-positional, full volume, center pan, no listener pan.
        var atListener = SpatialSound.ComputeAttenuation(0, 0, 0x9999, 0x8888, master);
        Assert.True(atListener.Audible);
        Assert.Equal(master, atListener.Volume);
        Assert.Equal(SpatialSound.CenterPan, atListener.Pan);
        Assert.False(atListener.PanFromListener);

        // Last audible distance: scaled = (0x1FFFF * 0x7F) >> 17 = 126, volume = 127 - 126 = 1.
        var edge = SpatialSound.ComputeAttenuation(0x1FFFF, 0, 0, 0, master);
        Assert.True(edge.Audible);
        Assert.Equal(1, edge.Volume);
        Assert.True(edge.PanFromListener);

        // One unit further: inaudible, volume 0 (func_800458E8.c:107-111).
        var beyond = SpatialSound.ComputeAttenuation(0x20000, 0, 0, 0, master);
        Assert.False(beyond.Audible);
        Assert.Equal(0, beyond.Volume);

        // Half range: scaled = (0x10000 * 0x7F) >> 17 = 63, volume = 64.
        var half = SpatialSound.ComputeAttenuation(0x10000, 0, 0, 0, master);
        Assert.True(half.Audible);
        Assert.Equal(0x40, half.Volume);

        // The master volume scales the attenuation (RAW macro uses D_8009F330).
        var scaled = SpatialSound.ComputeAttenuation(0x10000, 0, 0, 0, 0x40);
        Assert.Equal(0x20, scaled.Volume);

        // Listener-relative deltas are reported for the pan step.
        var rel = SpatialSound.ComputeAttenuation(0x1300, -0x40, 0x1000, 0, master);
        Assert.Equal((0x300, -0x40), (rel.Dx, rel.Dz));
    }

    [Fact]
    public void PanRotatesByListenerYawAndClampsTo0x7F()
    {
        // Angle 0: cos = Sine(0x400) << 1 = 0x10000, sin = 0, so x survives unchanged.
        Assert.Equal(0x41, SpatialSound.ComputePan(0x400, 0, 0));   // (0x400 >> 10) + 0x40 = 0x41
        Assert.Equal(0x42, SpatialSound.ComputePan(0x800, 0, 0));   // (0x800 >> 10) + 0x40 = 0x42
        Assert.Equal(0x3E, SpatialSound.ComputePan(-0x800, 0, 0));  // (-0x800 >> 10) + 0x40 = 0x3E
        Assert.Equal(80, SpatialSound.ComputePan(0x4000, 0, 0));    // leaf_flow_harness.c:692: (0x4000 >> 10) + 0x40 = 80
        Assert.Equal(0, SpatialSound.ComputePan(-0x20000, 0, 0));   // leaf_flow_harness.c:705: -128 + 64 clamps to 0
        Assert.Equal(127, SpatialSound.ComputePan(0x200000, 0, 0)); // leaf_flow_harness.c:711: 2048 + 64 clamps to 0x7F
        Assert.Equal(0x7F, SpatialSound.ComputePan(0x40000000, 0, 0));  // clamp high
        Assert.Equal(0, SpatialSound.ComputePan(-0x40000000, 0, 0));     // clamp low
        // Quarter turn (0x400): sin = 0xFFFE, cos = 0, so a +x source rotates to center pan.
        Assert.Equal(0x40, SpatialSound.ComputePan(0x10000, 0, 0x400));
        // Half turn: +x becomes -x.
        Assert.Equal(0, SpatialSound.ComputePan(0x40000000, 0, 0x800));
    }

    // ------------------------------------------------ func_80049260 call contract
    // (leaf_vsound_r5_harness.c test_play_pending_session: zero id is a no-op, id < 0x82 plays via
    // func_80046C84(id, 0), id >= 0x82 skips the call, every nonzero id is cleared.)

    private static LevelScene StartScene()
    {
        var scene = new LevelScene(Conft) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        return scene;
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

    [ConftFact]
    public void PendingSessionSfxZeroIdIsANoOp()
    {
        var scene = StartScene();
        var mixer = ConftMixer();
        scene.SfxMixer = mixer;
        var vm = scene.PurchasePads!.VmState;
        vm.SessionPointerBank[RpnsVmState.PointerBankSfxSlot] = 0;
        scene.PlaySessionSfx(0);
        Assert.Empty(mixer.RecentPlays);
        Assert.Equal(0, vm.SessionPointerBank[RpnsVmState.PointerBankSfxSlot]);
    }

    [ConftFact]
    public void PendingSessionSfxBelow0x82PlaysOnceAndClears()
    {
        var scene = StartScene();
        var mixer = ConftMixer();
        scene.SfxMixer = mixer;
        var vm = scene.PurchasePads!.VmState;
        vm.SessionPointerBank[RpnsVmState.PointerBankSfxSlot] = 63; // SfxPurchaseAccepted resolves in CONFT
        scene.PlaySessionSfx(63);
        var play = Assert.Single(mixer.RecentPlays);
        Assert.Equal(SoundMixer.SoundPlayKind.Effect, play.Kind); // func_80046C84(id, 0)
        Assert.Equal(63, play.Id);
        Assert.True(play.Started);
        Assert.Equal(0, vm.SessionPointerBank[RpnsVmState.PointerBankSfxSlot]); // consumed
    }

    [ConftFact]
    public void PendingSessionSfxAtLeast0x82SkipsThePlayButStillClears()
    {
        var scene = StartScene();
        var mixer = ConftMixer();
        scene.SfxMixer = mixer;
        var vm = scene.PurchasePads!.VmState;
        vm.SessionPointerBank[RpnsVmState.PointerBankSfxSlot] = 0x82;
        scene.PlaySessionSfx(0x82);
        Assert.Empty(mixer.RecentPlays); // range gate skips func_80046C84
        Assert.Equal(0, vm.SessionPointerBank[RpnsVmState.PointerBankSfxSlot]); // still cleared
    }

    [ConftFact]
    public void PendingSessionSfxNotFoundIdStartsNoVoiceButIsConsumed()
    {
        var scene = StartScene();
        var mixer = ConftMixer();
        scene.SfxMixer = mixer;
        var vm = scene.PurchasePads!.VmState;
        Assert.Null(ConftBank().LookupEffect(0x45));
        vm.SessionPointerBank[RpnsVmState.PointerBankSfxSlot] = 0x45;
        scene.PlaySessionSfx(0x45);
        var play = Assert.Single(mixer.RecentPlays); // the play entry ran (resolver 0xFF: no voice)
        Assert.Equal(SoundMixer.SoundPlayKind.Effect, play.Kind);
        Assert.False(play.Started);
        Assert.Equal(0, vm.SessionPointerBank[RpnsVmState.PointerBankSfxSlot]);
    }

    // ------------------------------------------------ todo 86 wiring through the scene

    [ConftFact]
    public void PadFirePlaysAccept63ThenDeny73AndConsumesTheSessionWord()
    {
        var scene = StartScene();
        var mixer = ConftMixer();
        scene.SfxMixer = mixer;
        var pads = scene.PurchasePads!;
        var pad = pads.FindPad(47)!;
        pads.ApplyPadCommand7A(pad, arg: 1); // op 0x7A: enable the pad (flag 0x10)
        Assert.True(pad.IsEnabled);
        scene.Objectives!.Score.Score[0] = 50;
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (pad.WorldX, pad.WorldY, pad.WorldZ);

        // func_80055E10 decodes the walker's own L1 edge every frame and the type-14 gate
        // (8002F8B8.c:110-125) only lets the buyer through on the fresh press edge, so each purchase
        // needs its own press/release cycle: press (decoded), release (the scan spends), press again,
        // release again. The first purchase accepts (63) and spends the bank; the second is denied
        // (73) because the bank no longer covers the price.
        Frame(scene, PadButtons.L1);   // press decoded, phase -> press edge
        Frame(scene, PadButtons.None); // scan reads the press edge: first purchase accepts
        Assert.Contains(mixer.RecentPlays, p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == RpnsVmState.SfxPurchaseAccepted && p.Started);
        Assert.Equal(0, pads.VmState.SessionPointerBank[RpnsVmState.PointerBankSfxSlot]);

        Frame(scene, PadButtons.L1);   // phase returned to idle after the release; press again
        Frame(scene, PadButtons.None); // second purchase: denied by the now-empty bank
        Assert.Contains(mixer.RecentPlays, p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == RpnsVmState.SfxPurchaseDenied && p.Started);
        Assert.Equal(0, pads.VmState.SessionPointerBank[RpnsVmState.PointerBankSfxSlot]);
    }

    [ConftFact]
    public void MapZoneFirePlaysAccept63ThroughTheScene()
    {
        // CONFT map zone 107 (script 28) writes 63 to session word 60 on a box hit; the scene
        // fires it through pads.FireMapZone in UpdateMapZoneTriggers (80031C74.c:106-108).
        var scene = StartScene();
        var mixer = ConftMixer();
        scene.SfxMixer = mixer;
        var pads = scene.PurchasePads!;
        var zone = pads.FindPad(107)!;
        Assert.Equal(PurchasePadKind.MapZone, zone.Kind);
        Assert.Equal(12, zone.TargetId); // the P1 player entity record id: the walker is the candidate
        scene.Objectives!.Score.Score[0] = 100;
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (zone.WorldX, zone.WorldY, zone.WorldZ);
        zone.MapZoneTimer = 0; // force the first frame's rescan so the walker is cached as the target
        // func_80055E10 decodes the walker's own L1 edge; the map-zone gate (80031C74.c:102) only
        // accepts the type-1 candidate while that word is on the fresh press edge. Press on frame 1
        // (decoded), release on frame 2 so the box test reads the press edge and the script fires.
        for (int i = 0; i < 4; i++) Frame(scene, i == 0 ? PadButtons.L1 : PadButtons.None);
        Assert.Contains(mixer.RecentPlays, p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == RpnsVmState.SfxPurchaseAccepted && p.Started);
        Assert.Equal(0, pads.VmState.SessionPointerBank[RpnsVmState.PointerBankSfxSlot]);
    }

    [ConftFact]
    public void OutpostCapturePlaysAccept63AtFrameClose()
    {
        var scene = StartScene();
        var mixer = ConftMixer();
        scene.SfxMixer = mixer;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (outpost.X, outpost.Y, outpost.Z);
        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.L1);
        Assert.Equal(1, outpost.CaptureMode);
        Assert.Equal(1, outpost.Team);
        // The post-capture script's op-30 word is consumed by the frame-close hook.
        Assert.Contains(mixer.RecentPlays, p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == RpnsVmState.SfxPurchaseAccepted && p.Started);
        Assert.Equal(0, scene.PurchasePads!.VmState.SessionPointerBank[RpnsVmState.PointerBankSfxSlot]);
    }

    // ------------------------------------------------ positional world sfx wiring through the scene

    private static LevelScene SpawnTurretScene(out SpawnedCsacUnit unit, out LinkedTurretPlacement linked)
    {
        var scene = StartScene();
        // Only the turret under test spawns (todo 183): the fire sound read back below must be
        // this turret's, not an ambient turret's that acquired the drone first.
        var spawner = scene.CsacSpawner!;
        spawner.GatePredicate = (slot, _) => slot.Record.Id == 26;
        Assert.True(spawner.ApplyCommandById(26, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 26));
        linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        // The walker stands 0x2000 beside the turret, not on it (todo 183): the player pair runs the
        // retail part test (gTestEntityPairCollision.c:91-95, gTestPartPairHit 80061CAC.c:126-162)
        // and the bolt model's box extends 4480 units (extent 280 << 4) behind its position along the
        // flight, so a walker on the turret's base takes the first bolt on its spawn frame and the
        // flight these tests follow never exists. 0x2000 keeps the camera anchor on the turret.
        scene.Walker!.X = unit.X - 0x2000;
        scene.Walker.Y = unit.Y;
        scene.Walker.Z = unit.Z;
        scene.AttachWalker(scene.Walker);
        return scene;
    }

    [ConftFact]
    public void TurretFirePlaysTheFireSoundPositionallyAtTheShooter()
    {
        var scene = SpawnTurretScene(out var unit, out var linked);
        var mixer = ConftMixer();
        scene.SfxMixer = mixer;
        // Listener 0x800 east of the shooter: the pan must reflect the shooter's position.
        scene.SoundListener = () => (unit.X + 0x800, unit.Z, 0);
        var drone = scene.SkyCaptain!.Drone!;
        var fire = scene.EnemyFire!;
        int shotFrame = -1;
        for (int tick = 0; tick < 600; tick++)
        {
            drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = unit.X + 28000;
            drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = unit.Y + 3000;
            drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = unit.Z + 19000;
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            if (fire.ShotCount > 0) { shotFrame = tick; break; }
        }
        Assert.True(shotFrame >= 0, "the linked turret never fired");
        Assert.True(scene.ArmySounds.Count > 0, "the scheduler never produced func_80047284 requests");

        var play = Assert.Single(mixer.RecentPlays.Where(p => p.Kind == SoundMixer.SoundPlayKind.Positional));
        Assert.Equal(linked.Slot.Definition!.W1C & 0xFF, play.Id); // attack def +0x1C (8005F6E8.c:452)
        Assert.Equal((unit.X, unit.Z), (play.SourceX, play.SourceZ)); // the shooter's +0x50/+0x58
        Assert.True(play.Started);
        Assert.True(mixer.ActiveVoiceCount > 0, "the fire sound is not audible");
        // Attenuated and panned by the 0x800 offset: volume < full, pan off center.
        Assert.True(play.Volume < 0x7F, $"volume {play.Volume} should be attenuated");
        Assert.NotEqual(0x40, play.Pan);
        Assert.Equal(SpatialSound.ComputePan(-0x800, 0, 0), play.Pan);
    }

    [ConftFact]
    public void ElevatorStopChangePlaysTheEndSoundPositionallyThroughTheScene()
    {
        var scene = StartScene();
        var mixer = ConftMixer();
        scene.SfxMixer = mixer;
        var bank = ConftBank();
        var lift = scene.ObjectRegistry.Elevators.First(l =>
            l.StopSound != 0 && bank.LookupEffect(l.StopSound) != null);
        Assert.NotNull(lift.PlaySound); // wired by the scene (BindElevatorSounds, 80041880.c:255)
        int x = lift.X, z = lift.Z;
        var walker = scene.Walker!;
        // Beside the shaft: a lift that comes down on the player counts the contact in +0xC4
        // (gHandleElevatorEntityMessages.c:52-56) and holds above him instead of reaching its stop.
        (walker.X, walker.Y, walker.Z) = (lift.X + 0x6000, lift.Y, lift.Z);
        scene.ObjectRegistry.CullActiveElevators(lift.X, lift.Z);
        lift.TryQueueCommand(0x52, 12); // seek/snap stop 1 (80041728.c:88-136, arg >= 11 snaps)

        bool played = false;
        for (int i = 0; i < 600 && !played; i++)
        {
            Frame(scene, PadButtons.None);
            played = mixer.RecentPlays.Any(p =>
                p.Kind == SoundMixer.SoundPlayKind.Positional && p.Id == lift.StopSound && p.Started);
        }
        Assert.True(played, "the elevator end sound never reached the mixer");
        var play = mixer.RecentPlays.First(p =>
            p.Kind == SoundMixer.SoundPlayKind.Positional && p.Id == lift.StopSound);
        Assert.Equal((x, z), (play.SourceX, play.SourceZ));
    }
}
