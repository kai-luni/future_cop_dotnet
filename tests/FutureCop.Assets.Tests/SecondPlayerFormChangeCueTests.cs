using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 258: the player-2 side of the owner-carrying form-change cue. gRunEntityWorldTick steps every
/// entity of D_8009FA58 in list order, so P2's own func_800588D4 reaches
/// <c>gPlayNonpositionalSoundEffect(0x15, object)</c> of gUpdatePlayerEntity.c:264 with P2's object as
/// the owner. P2 is D_8009FA58[1] with <c>+0xC1 == 1</c>, so the origin mix of a split frame
/// (gComputeSpatialSoundAttenuation.c:69-87) pans that cue hard right at 0x7F while player 1's own
/// transform keeps pan 0 and an owner-0 cue keeps the centre 0x40.
/// <para>
/// The tests drive the live MenuFlow host path: the split frame runs both player updates, and
/// <see cref="MenuFlow.WeaponSoundTriggered"/> plays through <see cref="LevelScene.PlayWeaponSound"/>
/// - the HandleWeaponSound boundary of the desktop and Tizen hosts - into the level mixer, whose play
/// log records the resolved pan.
/// </para>
/// </summary>
public sealed class SecondPlayerFormChangeCueTests
{
    private const uint Down = 116, Enter = 36;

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
    /// the scene's SfxMixer, and WeaponSoundTriggered plays through the shared HandleWeaponSound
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
    /// Player 2's L1 + R1 completes its own gStepPlayerFormOnScratchpad call (:196-268 of
    /// 80055988.c) inside the split frame, so func_800588D4:264 plays 0x15 for P2's entity and the
    /// split origin mix pans it by P2's +0xC1 byte 1: pan 0x7F. Player 1 held no chord in this frame,
    /// so the single 0x15 of the frame is P2's.
    /// </summary>
    [RetailFact]
    public void SecondPlayerFormChangeCuePansHardRightOfTheSplitMix()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartSplitConftLevel(out var mixer, events);
        int before = mixer.RecentPlays.Count;

        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital,
            PadButtons.L1 | PadButtons.R1);

        var play = SingleCue(mixer, before, MenuFlow.TransformSoundId);
        AssertOriginMix(mixer, play, SpatialSound.MaxPan);   // mode 1, gComputeSpatialSoundAttenuation.c:96-98
        var ev = Assert.Single(events, e => e.SoundId == MenuFlow.TransformSoundId);
        Assert.Same(flow.Level!.SecondPlayerUnit, ev.Owner);
        Assert.False(flow.Level.FormChanged, "player 1 held no chord, so its own latch stayed clear");
    }

    /// <summary>
    /// Both players transform in the same split frame: gRunEntityWorldTick runs P1's func_800588D4
    /// before P2's, so the frame logs two 0x15 cues - P1's at pan 0 and P2's at pan 0x7F - each
    /// carrying its own entity as the owner.
    /// </summary>
    [RetailFact]
    public void BothFormChangeCuesOfOneSplitFramePanByTheirOwnOwner()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartSplitConftLevel(out var mixer, events);
        int before = mixer.RecentPlays.Count;

        flow.Advance(0.033, PadButtons.L1 | PadButtons.R1, AnalogPad.Digital,
            PadButtons.L1 | PadButtons.R1);

        var plays = mixer.RecentPlays.Skip(before)
            .Where(p => p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == MenuFlow.TransformSoundId)
            .ToArray();
        Assert.Equal(2, plays.Length);
        AssertOriginMix(mixer, plays[0], 0);
        AssertOriginMix(mixer, plays[1], SpatialSound.MaxPan);
        var cues = events.Where(e => e.SoundId == MenuFlow.TransformSoundId).ToArray();
        Assert.Equal(2, cues.Length);
        Assert.Same(flow.Level!.PlayerUnit, cues[0].Owner);         // P1 first, list order of D_8009FA58
        Assert.Same(flow.Level.SecondPlayerUnit, cues[1].Owner);
        Assert.True(flow.Level.FormChanged);
        Assert.True(flow.Level.SecondFormChanged);
    }

    /// <summary>
    /// The latch is per frame and belongs to P2: a frame in which P2 completes no transform emits no
    /// second cue, and without a second player the solo frame leaves it clear.
    /// </summary>
    [RetailFact]
    public void SecondFormChangeLatchStaysClearWhenNoSecondTransformHappens()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartSplitConftLevel(out var mixer, events);
        int before = mixer.RecentPlays.Count;

        flow.Advance(0.033, PadButtons.L1 | PadButtons.R1, AnalogPad.Digital);   // P1's chord only

        Assert.False(flow.Level!.SecondFormChanged);
        Assert.DoesNotContain(events, e => e.SoundId == MenuFlow.TransformSoundId
            && ReferenceEquals(e.Owner, flow.Level.SecondPlayerUnit));
        AssertOriginMix(mixer, SingleCue(mixer, before, MenuFlow.TransformSoundId), 0);

        var solo = StartConftLevel();
        var soloMixer = new SoundMixer(SoundBank.FromMisFile(solo.Level!.MissionPath));
        solo.Level.SfxMixer = soloMixer;
        solo.WeaponSoundTriggered += ev => LevelScene.PlayWeaponSound(soloMixer, ev);
        solo.Advance(0.033, PadButtons.L1 | PadButtons.R1, AnalogPad.Digital);
        Assert.False(solo.Level.SecondFormChanged);
        Assert.Equal(1, soloMixer.SoundSpatialMode);
    }

    /// <summary>
    /// Owner-0 cues keep the centre pan in the same split frame: gPlayPendingSessionSoundEffect
    /// (func_80049260.c:34) calls func_80046C84(id, 0), and the origin mix needs a non-null owner to
    /// pan (gComputeSpatialSoundAttenuation.c:70).
    /// </summary>
    [RetailFact]
    public void OwnerlessSessionCueStaysCentredAfterTheSecondPlayerCue()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartSplitConftLevel(out var mixer, events);
        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital, PadButtons.L1 | PadButtons.R1);
        int before = mixer.RecentPlays.Count;

        flow.Level!.PlaySessionSfx(63);

        var play = SingleCue(mixer, before, 63);
        Assert.True(play.Started, "the session cue did not reach a mixer voice");
        Assert.Equal(SpatialSound.CenterPan, play.Pan);
    }
}
