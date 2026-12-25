using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 258, Task 2: the animation-stream cue site func_80047088 (gApplyAnimationSoundEvent) bound to
/// the owner-carrying play path. gTickOnFootPhysics raises one request per 6-bit animation event
/// (gTickOnFootPhysics.c:886-892) and 0x27 on the track-index-0 clip end (:901-903), each with the
/// emitting entity as arg1; <see cref="MechWorld.ApplyAnimationSoundEvent"/> now carries that body
/// from <see cref="MechWalker.Tick"/> and raises the function's gPlayNonpositionalSoundEffect cues
/// (:73 track | 0x38, :78 stream->track + 0x32, :90 0x3D) through <see cref="MechWorld.Sound"/> with
/// the body as owner, so the level's binding plays them through PlayEffectForOwner and the split
/// origin mix pans them by the owner's +0xC1 byte (gComputeSpatialSoundAttenuation.c:69-87): player 1
/// at pan 0, player 2 (D_8009FA58[1], +0xC1 == 1) at 0x7F, and the centre 0x40 outside the
/// split/stereo condition.
/// <para>
/// The tests drive the live MenuFlow host path (CONFT mission, real player model clip tables) into
/// the level mixer, whose play log records the resolved pan, and read the owning entity back through
/// <see cref="LevelScene.OnPlayerOneShot"/>.
/// </para>
/// </summary>
public sealed class AnimationStreamCueOwnerTests
{
    private const uint Down = 116, Enter = 36, PlayerTwoReady = 43;

    /// <summary>The walk clip's footstep event of the CONFT player model requests track 2 (ev22), so
    /// the same-track re-trigger cue of gApplyAnimationSoundEvent.c:73 is 2 | 0x38 = 0x3A.</summary>
    private const int FootstepCue = 0x3A;

    /// <summary>The stop cue of :78 for a stream holding track 2: 2 + 0x32 = 0x34.</summary>
    private const int WalkStopCue = 0x34;

    private static string? FrontEndPath()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc == null ? null : Path.Combine(disc, "CW", "FE.MIS");
        if (path == null || !File.Exists(path))
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
            return null;
        }
        return path;
    }

    /// <summary>Main menu -> Precinct Assault -> setup -> hub -> zone list -> CONFT loadout -> scene.</summary>
    private static MenuFlow StartConftLevel()
    {
        var flow = new MenuFlow(FrontEndPath()!, SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        flow.HandleKey(Down);
        flow.HandleKey(Down);
        flow.HandleKey(Enter); // Setup
        flow.HandleKey(Enter); // Hub
        flow.HandleKey(Enter); // Zone list
        flow.HandleKey(Enter); // Loadout (CONFT)
        flow.HandleKey(Enter); // Scene
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.NotNull(flow.Level);
        return flow;
    }

    /// <summary>
    /// The split-session wiring of the desktop host (tools/FcMainMenu/Program.cs): the level mixer is
    /// the scene's SfxMixer and WeaponSoundTriggered plays through the shared HandleWeaponSound
    /// boundary. gSelectPrecinctAssault2P joins D_8009FA58[1] as the second player record.
    /// </summary>
    private static MenuFlow StartSplitConftLevel(out SoundMixer mixer, List<WeaponSoundEvent> events)
    {
        var flow = StartConftLevel();
        flow.Level!.EnableSecondPlayer();
        var levelMixer = new SoundMixer(SoundBank.FromMisFile(flow.Level.MissionPath));
        mixer = levelMixer;
        flow.Level.SfxMixer = levelMixer;
        flow.WeaponSoundTriggered += ev =>
        {
            events.Add(ev);
            LevelScene.PlayWeaponSound(levelMixer, ev);
        };
        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital);
        Assert.Equal(2, mixer.SoundSpatialMode);   // D_8009F734 == 2, gRunGameFrameLoop.c:161-184
        Assert.True(mixer.StereoSoundMode);        // D_8009F730, gInitSoundState (func_80044F8C)
        Assert.Equal((byte)0, flow.Level.PlayerUnit!.SlotC1);          // info +0xC1 of D_8009FA58[0]
        Assert.Equal((byte)1, flow.Level.SecondPlayerUnit!.SlotC1);    // info +0xC1 of D_8009FA58[1]
        return flow;
    }

    /// <summary>
    /// The shipped two-player entry of the front end: main menu -> Precinct Assault 2P -> both players
    /// ready -> split hub -> zone list -> CONFT two-player loadout (Loadout2P) -> scene.
    /// </summary>
    private static MenuFlow StartCompetitiveConftLevel()
    {
        var flow = new MenuFlow(FrontEndPath()!, SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        flow.HandleKey(Down);
        flow.HandleKey(Down);
        flow.HandleKey(Down);
        flow.HandleKey(Enter);              // gSelectPrecinctAssault2P
        flow.HandleKey(Enter);              // P1 ready
        flow.HandleKey(PlayerTwoReady);     // P2 ready -> split hub
        flow.HandleKey(Enter);              // zone list
        flow.HandleKey(Enter);              // loadout (CONFT, Loadout2P)
        flow.HandleKey(Enter);              // P1 confirms its three slots
        flow.HandleKey(PlayerTwoReady);     // P2 confirms -> scene
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.NotNull(flow.Level);
        Assert.Equal(2, flow.FrontEnd.Session.Players);
        Assert.NotNull(flow.Level!.SecondPlayer);
        return flow;
    }

    private static MenuFlow StartFiringCompetitiveLevel(out SoundMixer mixer, List<WeaponSoundEvent> events)
    {
        var flow = StartCompetitiveConftLevel();
        var levelMixer = new SoundMixer(SoundBank.FromMisFile(flow.Level!.MissionPath));
        mixer = levelMixer;
        flow.Level.SfxMixer = levelMixer;
        flow.WeaponSoundTriggered += ev =>
        {
            events.Add(ev);
            LevelScene.PlayWeaponSound(levelMixer, ev);
        };
        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital);
        Assert.Equal(2, mixer.SoundSpatialMode);
        Assert.True(mixer.StereoSoundMode);
        return flow;
    }

    private static SoundMixer.SoundPlay SingleCue(SoundMixer mixer, int before, int id) =>
        Assert.Single(mixer.RecentPlays.Skip(before), p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == id);

    private static void AssertOriginMix(SoundMixer mixer, SoundMixer.SoundPlay play, int pan)
    {
        Assert.True(play.Started, "the cue did not reach a mixer voice");
        Assert.Equal(pan, play.Pan);
        Assert.Equal((0, 0), (play.SourceX, play.SourceZ));
        Assert.Equal(mixer.MusicVolume, play.Volume); // full D_8009F330 word, no attenuation
    }

    /// <summary>
    /// Both players walk forward in one split session. The walk clip's footstep event requests
    /// track 2: the first request starts each entity's own stream loop (:85-88, through the level's
    /// LoopingSound binding into SetEntityLoop) and every later same-track request re-triggers with
    /// the cue 2 | 0x38 = 0x3A (:73). Each cue carries its emitting body through MechWorld.Sound, so
    /// the mixer logs player 1's at pan 0 and player 2's at 0x7F with the matching owner entity.
    /// </summary>
    [RetailFact]
    public void SplitWalkFootstepCuePansByEachOwnerAndStartsEachStream()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartSplitConftLevel(out var mixer, events);
        var level = flow.Level!;
        var p1 = level.PlayerUnit!;
        var p2 = level.SecondPlayerUnit!;
        var cues = new List<(byte Id, PlayerUnit? Owner)>();
        level.OnPlayerOneShot = (id, owner) => cues.Add((id, owner));
        var world = level.WalkerWorld!;
        var stick = new AnalogPad(7, 0x80, 0xFF); // full forward, centred horizontally
        int before = mixer.RecentPlays.Count;

        for (int i = 0; i < 60; i++)
            flow.Advance(0.033, PadButtons.None, stick, PadButtons.None, stick);

        // :85-88 started one loop per entity stream (D_800A1810[port] of each body).
        Assert.Equal(2, world.LoopingTracks[0]);
        Assert.True(world.StreamPlaying[0]);
        Assert.Equal(2, world.LoopingTracks[1]);
        Assert.True(world.StreamPlaying[1]);

        var plays = mixer.RecentPlays.Skip(before).Where(p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == FootstepCue).ToArray();
        Assert.True(plays.Length >= 2, $"no footstep cue fired ({plays.Length} plays)");
        var stepCues = cues.Where(c => c.Id == FootstepCue).ToArray();
        Assert.Equal(plays.Length, stepCues.Length);
        Assert.Contains(stepCues, c => ReferenceEquals(c.Owner, p1));
        Assert.Contains(stepCues, c => ReferenceEquals(c.Owner, p2));
        for (int i = 0; i < plays.Length; i++)
        {
            // The owner entity decides the pan, not the cue id: P2's +0xC1 == 1 pans hard right.
            int expectedPan = ReferenceEquals(stepCues[i].Owner, p2) ? SpatialSound.MaxPan
                : ReferenceEquals(stepCues[i].Owner, p1) ? 0 : SpatialSound.CenterPan;
            AssertOriginMix(mixer, plays[i], expectedPan);
        }
    }

    /// <summary>
    /// Walking, then releasing the stick. The idle transition raises a track-7 request (ev27 of the
    /// CONFT player model; the 0x27 clip-end of gTickOnFootPhysics.c:901-903 is the same request):
    /// with track 2 playing, :78 plays the stop cue stream->track + 0x32 = 0x34 with the emitting
    /// entity as owner, :79 releases the stream handle through the LoopingSound boundary and :80
    /// clears playing; :84 skips the restart for track 7, so the track word keeps its old value.
    /// </summary>
    [RetailFact]
    public void WalkToIdleStopCuePansByEachOwner()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartSplitConftLevel(out var mixer, events);
        var level = flow.Level!;
        var p1 = level.PlayerUnit!;
        var p2 = level.SecondPlayerUnit!;
        var cues = new List<(byte Id, PlayerUnit? Owner)>();
        level.OnPlayerOneShot = (id, owner) => cues.Add((id, owner));
        var world = level.WalkerWorld!;
        var stick = new AnalogPad(7, 0x80, 0xFF);
        for (int i = 0; i < 60; i++)
            flow.Advance(0.033, PadButtons.None, stick, PadButtons.None, stick);
        Assert.True(world.StreamPlaying[0] && world.StreamPlaying[1]);
        int before = mixer.RecentPlays.Count;
        int cueBefore = cues.Count;

        for (int i = 0; i < 60; i++)
            flow.Advance(0.033, PadButtons.None, AnalogPad.Digital, PadButtons.None, AnalogPad.Digital);

        var plays = mixer.RecentPlays.Skip(before).Where(p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == WalkStopCue).ToArray();
        Assert.Equal(2, plays.Length);              // one stop cue per player entity
        var stopCues = cues.Skip(cueBefore).Where(c => c.Id == WalkStopCue).ToArray();
        Assert.Equal(2, stopCues.Length);
        AssertOriginMix(mixer, plays[0], 0);         // P1 steps first (D_8009FA58 list order)
        AssertOriginMix(mixer, plays[1], SpatialSound.MaxPan);
        Assert.Same(p1, stopCues[0].Owner);
        Assert.Same(p2, stopCues[1].Owner);
        Assert.False(world.StreamPlaying[0]);       // :80 cleared playing
        Assert.False(world.StreamPlaying[1]);
        Assert.Equal(2, world.LoopingTracks[0]);    // :78-80 leave the track word untouched
        Assert.Equal(2, world.LoopingTracks[1]);
    }

    /// <summary>
    /// Both players hold Triangle while walking. The jump clip sequence requests track 6, and
    /// :84-90 answer it with the one-shot cue 0x3D carrying the emitting entity as owner - the
    /// stream's track word holds 6 and playing stays clear, which distinguishes this :90 cue from a
    /// 5 | 0x38 same-track re-trigger (that would leave track 5 playing). Each cue pans by its own
    /// owner's +0xC1 byte in the split mix.
    /// </summary>
    [RetailFact]
    public void TriangleTrackSixOneShotCuePansByItsOwner()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartSplitConftLevel(out var mixer, events);
        var level = flow.Level!;
        var p1 = level.PlayerUnit!;
        var p2 = level.SecondPlayerUnit!;
        var cues = new List<(byte Id, PlayerUnit? Owner)>();
        level.OnPlayerOneShot = (id, owner) => cues.Add((id, owner));
        var world = level.WalkerWorld!;
        var stick = new AnalogPad(7, 0x80, 0xFF);
        var owners = new List<PlayerUnit?>();

        for (int i = 0; i < 40; i++)
        {
            int before = mixer.RecentPlays.Count;
            int cueBefore = cues.Count;
            flow.Advance(0.033, PadButtons.Triangle, stick, PadButtons.Triangle, stick);
            var plays = mixer.RecentPlays.Skip(before).Where(p =>
                p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == 0x3D).ToArray();
            var frameCues = cues.Skip(cueBefore).Where(c => c.Id == 0x3D).ToArray();
            Assert.Equal(plays.Length, frameCues.Length);
            for (int k = 0; k < plays.Length; k++)
            {
                var owner = frameCues[k].Owner;
                owners.Add(owner);
                int stream = ReferenceEquals(owner, p2) ? 1 : 0;
                AssertOriginMix(mixer, plays[k],
                    ReferenceEquals(owner, p2) ? SpatialSound.MaxPan : 0);
                Assert.Equal(6, world.LoopingTracks[stream]);   // :85 wrote the requested track
                Assert.False(world.StreamPlaying[stream]);       // :90 does not set playing
            }
        }
        Assert.Contains(owners, o => ReferenceEquals(o, p1));
        Assert.Contains(owners, o => ReferenceEquals(o, p2));
    }

    /// <summary>
    /// The solo control: the same walk in a one-player session records the same footstep cue 0x3A
    /// with player 1's owner, but the origin mix needs the split/stereo condition to pan by the
    /// owner's +0xC1 byte (gComputeSpatialSoundAttenuation.c:69-87), so spatial mode 1 keeps the
    /// centre pan 0x40. The pan comes from the owner and the frame mode, not from the cue id.
    /// </summary>
    [RetailFact]
    public void SoloWalkFootstepCueStaysCentred()
    {
        var flow = StartConftLevel();
        var mixer = new SoundMixer(SoundBank.FromMisFile(flow.Level!.MissionPath));
        flow.Level.SfxMixer = mixer;
        var cues = new List<(byte Id, PlayerUnit? Owner)>();
        flow.Level.OnPlayerOneShot = (id, owner) => cues.Add((id, owner));
        var stick = new AnalogPad(7, 0x80, 0xFF);
        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital);
        Assert.Equal(1, mixer.SoundSpatialMode);
        int before = mixer.RecentPlays.Count;

        for (int i = 0; i < 60; i++)
            flow.Advance(0.033, PadButtons.None, stick);

        var plays = mixer.RecentPlays.Skip(before).Where(p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == FootstepCue).ToArray();
        Assert.True(plays.Length > 0, "no footstep cue fired in the solo walk");
        Assert.All(plays, play => AssertOriginMix(mixer, play, SpatialSound.CenterPan));
        var stepCues = cues.Where(c => c.Id == FootstepCue).ToArray();
        Assert.Equal(plays.Length, stepCues.Length);
        Assert.All(stepCues, c => Assert.Same(flow.Level.PlayerUnit, c.Owner));
    }

    /// <summary>
    /// The Task 1 acceptance recording at this head, consolidated in one split session driven
    /// through the production host path: player 2's weapon fire cue, empty-ammo cue 0x0D and
    /// form-change cue 0x15 all record at pan 0x7F with P2's entity as owner, player 1's own fire
    /// cue stays at pan 0, and an owner-0 session cue keeps the centre 0x40. (The dedicated classes
    /// SecondPlayerWeaponTests, SecondPlayerFormChangeCueTests and OwnerCueSplitPanTests pin each
    /// site individually.)
    /// </summary>
    [RetailFact]
    public void SplitSessionRecordsSecondPlayerFormFireAndEmptyCuesAtHardRight()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartFiringCompetitiveLevel(out var mixer, events);
        var level = flow.Level!;
        var firstCue = level.Weapons!.RecordOf(WeaponSlots.SecondarySlot)!.HalfA.SoundId;
        var secondCue = level.SecondWeapons!.RecordOf(WeaponSlots.SecondarySlot)!.HalfA.SoundId;
        Assert.NotEqual(0, firstCue);
        Assert.NotEqual(0, secondCue);

        // Both players fire slot 1 (gWeaponSlotInput.c:76-78): P1's cue at pan 0, P2's at 0x7F.
        int before = mixer.RecentPlays.Count;
        flow.Advance(0.033, PadButtons.Cross, AnalogPad.Digital, PadButtons.Cross);
        var firePlays = mixer.RecentPlays.Skip(before).Where(p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && (p.Id == firstCue || p.Id == secondCue)).ToArray();
        Assert.Equal(2, firePlays.Length);
        AssertOriginMix(mixer, firePlays[0], 0);
        AssertOriginMix(mixer, firePlays[1], SpatialSound.MaxPan);
        var fireCues = events.Where(e => e.Kind == WeaponSoundKind.OneShot
            && (e.SoundId == firstCue || e.SoundId == secondCue)).ToArray();
        Assert.Equal(2, fireCues.Length);
        Assert.Same(level.PlayerUnit, fireCues[0].Owner);
        Assert.Same(level.SecondPlayerUnit, fireCues[1].Owner);

        // P2's spent slot 1 (gWeaponSlotUpdate.c:180-182): the empty-ammo cue 0x0D with P2's owner.
        var second = level.SecondWeapons!;
        second.Slots.Timers[WeaponSlots.SecondarySlot] = 0;
        second.Slots.Ammo[WeaponSlots.SecondarySlot] = 0;
        second.Slots.Reserve[WeaponSlots.SecondarySlot] = 0;
        before = mixer.RecentPlays.Count;
        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital, PadButtons.Cross);
        AssertOriginMix(mixer, SingleCue(mixer, before, LevelWeapons.EmptyAmmoSoundId), SpatialSound.MaxPan);
        var empty = Assert.Single(events, e => e.SoundId == LevelWeapons.EmptyAmmoSoundId);
        Assert.Same(level.SecondPlayerUnit, empty.Owner);
        Assert.DoesNotContain(mixer.RecentPlays.Skip(before), p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == secondCue);

        // P2's own form chord (func_800588D4:264): the transform cue 0x15 with P2's owner at 0x7F.
        before = mixer.RecentPlays.Count;
        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital, PadButtons.L1 | PadButtons.R1);
        AssertOriginMix(mixer, SingleCue(mixer, before, MenuFlow.TransformSoundId), SpatialSound.MaxPan);
        var form = Assert.Single(events, e => e.SoundId == MenuFlow.TransformSoundId);
        Assert.Same(level.SecondPlayerUnit, form.Owner);

        // Owner-0 cues keep the centre pan in the same split session (func_80049260.c:34 passes 0).
        before = mixer.RecentPlays.Count;
        level.PlaySessionSfx(63);
        var session = SingleCue(mixer, before, 63);
        Assert.True(session.Started, "the session cue did not reach a mixer voice");
        Assert.Equal(SpatialSound.CenterPan, session.Pan);
    }

    // ------------------------------------------------ todo 258b arms

    /// <summary>
    /// The priority-trim arm of gApplyAnimationSoundEvent.c:74-76: a same-track request while the
    /// stream plays re-triggers with the cue track | 0x38 (:73) and the caller subtracts 0x64 from
    /// the returned voice's +0x08 priority word (asm 80047104-80047114). The cue voice is class 1,
    /// so its allocation stored volume + (unk13 &lt;&lt; 4) + 0x64; after the trim and one frame of
    /// func_800462D0 decay the word reads MusicVolume + (unk13 &lt;&lt; 4) - frameTicks - without the
    /// trim it would still carry the +0x64 class bonus.
    /// </summary>
    [RetailFact]
    public void WalkRetriggerTrimsTheReturnedVoicePriority()
    {
        var flow = StartSplitConftLevel(out var mixer, new List<WeaponSoundEvent>());
        var world = flow.Level!.WalkerWorld!;
        var bank = SoundBank.FromMisFile(flow.Level.MissionPath);
        var entry = Assert.IsType<SoundBankEntry>(bank.LookupEffect(FootstepCue));
        var stick = new AnalogPad(7, 0x80, 0xFF);
        int lastFrameTime = flow.Globals.FrameTime;
        for (int i = 0; i < 120; i++)
        {
            int generation = mixer.NextVoiceGeneration;
            int before = mixer.RecentPlays.Count;
            flow.Advance(0.033, PadButtons.None, stick, PadButtons.None, AnalogPad.Digital);
            int delta = flow.Globals.FrameTime - lastFrameTime;
            lastFrameTime = flow.Globals.FrameTime;
            if (!mixer.RecentPlays.Skip(before).Any(p =>
                p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == FootstepCue && p.Started)) continue;
            Assert.Equal(2, world.LoopingTracks[0]);
            Assert.True(world.StreamPlaying[0]);
            var voice = Assert.Single(mixer.ActiveVoices, v =>
                v.Generation >= generation && v.BankIndex == entry.BankIndex);
            Assert.Equal(mixer.MusicVolume + (entry.Flags4 << 4) - delta, voice.Priority);
            return;
        }
        Assert.Fail("no started walk retrigger cue");
    }

    /// <summary>
    /// The priority-trim arm of gApplyAnimationSoundEvent.c:91-93: the track-6 request answers with
    /// the one-shot cue 0x3D (:90) and trims the returned voice's priority word by 0x64
    /// (asm 80047198-800471A4), the same caller-side trim as the :73 retrigger.
    /// </summary>
    [RetailFact]
    public void TrackSixTrimsTheReturnedVoicePriority()
    {
        var flow = StartSplitConftLevel(out var mixer, new List<WeaponSoundEvent>());
        var world = flow.Level!.WalkerWorld!;
        var entry = Assert.IsType<SoundBankEntry>(SoundBank.FromMisFile(flow.Level.MissionPath).LookupEffect(0x3D));
        var stick = new AnalogPad(7, 0x80, 0xFF);
        int lastFrameTime = flow.Globals.FrameTime;
        for (int i = 0; i < 120; i++)
        {
            int generation = mixer.NextVoiceGeneration;
            int before = mixer.RecentPlays.Count;
            flow.Advance(0.033, PadButtons.Triangle, stick, PadButtons.None, AnalogPad.Digital);
            int delta = flow.Globals.FrameTime - lastFrameTime;
            lastFrameTime = flow.Globals.FrameTime;
            if (!mixer.RecentPlays.Skip(before).Any(p =>
                p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == 0x3D && p.Started)) continue;
            Assert.Equal(6, world.LoopingTracks[0]);
            Assert.False(world.StreamPlaying[0]);
            var voice = Assert.Single(mixer.ActiveVoices, v =>
                v.Generation >= generation && v.BankIndex == entry.BankIndex);
            Assert.Equal(mixer.MusicVolume + (entry.Flags4 << 4) - delta, voice.Priority);
            return;
        }
        Assert.Fail("no started track-six cue");
    }

    /// <summary>
    /// The D_800A1810 handle-release arm: the :79 stop reaches func_800243F8, which only queues the
    /// channel key-off (gQueueVoiceChannelRelease.c:29-30) - the reserved class-2 handle voice
    /// gInitSoundPools parked at init (gInitSoundPools.c:97-101) stays allocated across the stop and
    /// the next walk start re-keys the same handle, while the keyed-off handle mixes silence.
    /// </summary>
    [RetailFact]
    public void WalkStopRetainsReservedStreamVoiceForTheNextWalk()
    {
        var flow = StartSplitConftLevel(out var mixer, new List<WeaponSoundEvent>());
        var world = flow.Level!.WalkerWorld!;
        var reserved = mixer.ActiveVoices.Where(v => v.Class == 2 && v.BankIndex == 0xFF).ToArray();
        Assert.Equal(2, reserved.Length); // gInitSoundPools.c:97-101
        var stick = new AnalogPad(7, 0x80, 0xFF);
        for (int i = 0; i < 60 && !world.StreamPlaying[0]; i++)
            flow.Advance(0.033, PadButtons.None, stick);
        Assert.True(world.StreamPlaying[0]);
        short[] pcm = new short[8192];
        mixer.MixInto(pcm);
        Assert.Contains(pcm, sample => sample != 0);
        for (int i = 0; i < 60 && world.StreamPlaying[0]; i++)
            flow.Advance(0.033, PadButtons.None, AnalogPad.Digital);
        Assert.False(world.StreamPlaying[0]);
        // The stop kept both reserved handles allocated with their original generation words.
        Assert.Equal(reserved.Select(v => v.Generation), mixer.ActiveVoices
            .Where(v => v.Class == 2 && v.BankIndex == 0xFF).Select(v => v.Generation));
        // Drain the stop cue; the keyed-off handle must leave the looping sample silent.
        mixer.MixInto(new short[262144]);
        mixer.MixInto(pcm);
        Assert.All(pcm, sample => Assert.Equal(0, sample));
        for (int i = 0; i < 60 && !world.StreamPlaying[0]; i++)
            flow.Advance(0.033, PadButtons.None, stick);
        Assert.True(world.StreamPlaying[0]);
        // The next start re-keys the same retained handles, not fresh voices.
        Assert.Equal(reserved.Select(v => v.Generation), mixer.ActiveVoices
            .Where(v => v.Class == 2 && v.BankIndex == 0xFF).Select(v => v.Generation));
        mixer.MixInto(pcm);
        Assert.Contains(pcm, sample => sample != 0);
    }

    /// <summary>
    /// The owner-pan arm on the func_80047088 :87 loop start: the start passes the emitting entity to
    /// func_80046E88 (asm 80047160-8004716C), whose (0, 0) origin mix pans the loop by the owner's
    /// +0xC1 byte (gComputeSpatialSoundAttenuation.c:69-87). Player 2 walks alone in the split
    /// session, so its stream-1 loop keys on the retained handle with the hard-right pan: the mix
    /// carries right-channel energy and exactly zero left.
    /// </summary>
    [RetailFact]
    public void SecondPlayerWalkLoopUsesHardRightOriginMix()
    {
        var flow = StartSplitConftLevel(out var mixer, new List<WeaponSoundEvent>());
        var world = flow.Level!.WalkerWorld!;
        var stick = new AnalogPad(7, 0x80, 0xFF);
        for (int i = 0; i < 60 && !world.StreamPlaying[1]; i++)
            flow.Advance(0.033, PadButtons.None, AnalogPad.Digital, PadButtons.None, stick);
        Assert.True(world.StreamPlaying[1]);
        Assert.Equal(2, world.LoopingTracks[1]);
        short[] samples = new short[8192];
        mixer.MixInto(samples);
        long left = 0, right = 0;
        for (int i = 0; i < samples.Length; i += 2)
        {
            left += Math.Abs((int)samples[i]);
            right += Math.Abs((int)samples[i + 1]);
        }
        Assert.True(right > 0, "no audible right channel from the stream start");
        Assert.Equal(0, left);
    }
}
