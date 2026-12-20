using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 258: the cross-kind cue order of one frame. Retail emits each entity's cues inside its own
/// func_800588D4 step, in D_8009FA58 list order: the form-change cue of gUpdatePlayerEntity.c:264
/// plays before that entity's gWeaponSlotInput (:290) drains its weapon cues
/// (gWeaponSlotUpdate.c:181/:186, gWeaponFireDispatch.c:163). The form-transition mask of
/// func_80055988 (padWord &amp;= 0x54C0000, MechPlayer.Update) keeps the Square (0x04000000), Cross
/// (0x00400000) and Circle (0x01000000) fire bits while masking out only the L1/R1 chord itself, so
/// one frame can carry both kinds for the same entity. The host must therefore report P1's form cue,
/// then P1's weapon cues, then P2's form cue, then P2's weapon cues - not all weapon cues first and
/// all form cues after.
/// <para>
/// The tests drive the live MenuFlow host path into a real 2 Player Competitive session
/// (gSelectPrecinctAssault2P -> Loadout2P -> CONFT): the split frame runs both player updates and
/// <see cref="MenuFlow.WeaponSoundTriggered"/> plays through <see cref="LevelScene.PlayWeaponSound"/>
/// into the level mixer. The events list records the emission order of the host.
/// </para>
/// </summary>
public sealed class FormWeaponCueOrderTests
{
    private const uint Down = 116, Enter = 36, PlayerTwoReady = 43;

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

    /// <summary>
    /// The split-session wiring of the desktop host (tools/FcMainMenu/Program.cs): the level mixer is
    /// the scene's SfxMixer and WeaponSoundTriggered plays through the shared HandleWeaponSound
    /// boundary. The frame before the test's frame brings both bodies up and the mixer into the
    /// two-listener mode (gRunGameFrameLoop.c:161-184, D_8009F734 == 2).
    /// </summary>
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

    /// <summary>
    /// A solo frame in which player 1 holds the form chord (L1+R1) and Cross together. func_80055988
    /// starts the form change (out word bit 0 -> func_800588D4:264 plays 0x15) and masks the pad word
    /// to 0x54C0000, which keeps the Cross bit (0x00400000); the same frame's gWeaponSlotInput
    /// (:290) therefore fires slot 1. Retail plays the form cue first (:264 before :290); the host
    /// must emit 0x15 before the fire cue.
    /// </summary>
    [RetailFact]
    public void SoloFrameFormCuePrecedesWeaponCueOfTheSamePlayer()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartFiringCompetitiveLevel(out var mixer, events);
        var level = flow.Level!;
        var fireCue = level.Weapons!.RecordOf(WeaponSlots.SecondarySlot)!.HalfA.SoundId;
        Assert.NotEqual(0, fireCue);
        events.Clear();

        // Solo frame: second player pad is not passed, so only P1's word drives the frame.
        flow.Advance(0.033, PadButtons.L1 | PadButtons.R1 | PadButtons.Cross, AnalogPad.Digital);

        Assert.True(level.FormChanged, "the L1+R1 chord started P1's form change this frame");
        var formIdx = events.FindIndex(e => e.SoundId == MenuFlow.TransformSoundId);
        var fireIdx = events.FindIndex(e => e.SoundId == fireCue);
        Assert.True(formIdx >= 0, "the form-change cue 0x15 was not emitted");
        Assert.True(fireIdx >= 0, "the weapon fire cue was not emitted");
        Assert.True(formIdx < fireIdx,
            $"retail plays the form cue (:264) before the weapon cue (:290); got form at {formIdx}, fire at {fireIdx}");
        Assert.Same(level.PlayerUnit, events[formIdx].Owner);
        Assert.Same(level.PlayerUnit, events[fireIdx].Owner);
    }

    /// <summary>
    /// A split frame in which both players hold the form chord and Cross together. gRunEntityWorldTick
    /// steps D_8009FA58 in list order and each entity's func_800588D4 plays its own form cue (:264)
    /// before its own gWeaponSlotInput (:290), so the frame's cue order is P1 form, P1 fire, P2 form,
    /// P2 fire - each cue carrying its own entity as the owner.
    /// </summary>
    [RetailFact]
    public void SplitFrameInterleavesFormAndWeaponCuesPerEntity()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartFiringCompetitiveLevel(out var mixer, events);
        var level = flow.Level!;
        var firstFireCue = level.Weapons!.RecordOf(WeaponSlots.SecondarySlot)!.HalfA.SoundId;
        var secondFireCue = level.SecondWeapons!.RecordOf(WeaponSlots.SecondarySlot)!.HalfA.SoundId;
        Assert.NotEqual(0, firstFireCue);
        Assert.NotEqual(0, secondFireCue);
        events.Clear();

        var chord = PadButtons.L1 | PadButtons.R1 | PadButtons.Cross;
        flow.Advance(0.033, chord, AnalogPad.Digital, chord);

        Assert.True(level.FormChanged, "P1's chord started its form change this frame");
        Assert.True(level.SecondFormChanged, "P2's chord started its form change this frame");

        // The expected retail order: P1 form, P1 fire, P2 form, P2 fire.
        var order = events
            .Where(e => e.SoundId == MenuFlow.TransformSoundId
                || e.SoundId == firstFireCue || e.SoundId == secondFireCue)
            .ToArray();
        Assert.Equal(4, order.Length);

        Assert.Equal(MenuFlow.TransformSoundId, order[0].SoundId);
        Assert.Same(level.PlayerUnit, order[0].Owner);

        Assert.Equal(firstFireCue, order[1].SoundId);
        Assert.Same(level.PlayerUnit, order[1].Owner);

        Assert.Equal(MenuFlow.TransformSoundId, order[2].SoundId);
        Assert.Same(level.SecondPlayerUnit, order[2].Owner);

        Assert.Equal(secondFireCue, order[3].SoundId);
        Assert.Same(level.SecondPlayerUnit, order[3].Owner);
    }

    /// <summary>
    /// The same split frame viewed through the mixer's play log: the resolved pan of each cue follows
    /// its owner's +0xC1 byte, so the interleaved order is visible in the pan sequence as well -
    /// P1 form (pan 0), P1 fire (pan 0), P2 form (pan 0x7F), P2 fire (pan 0x7F).
    /// </summary>
    [RetailFact]
    public void SplitFramePlayLogShowsInterleavedPansPerEntity()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartFiringCompetitiveLevel(out var mixer, events);
        var level = flow.Level!;
        var firstFireCue = level.Weapons!.RecordOf(WeaponSlots.SecondarySlot)!.HalfA.SoundId;
        var secondFireCue = level.SecondWeapons!.RecordOf(WeaponSlots.SecondarySlot)!.HalfA.SoundId;
        int before = mixer.RecentPlays.Count;

        var chord = PadButtons.L1 | PadButtons.R1 | PadButtons.Cross;
        flow.Advance(0.033, chord, AnalogPad.Digital, chord);

        var plays = mixer.RecentPlays.Skip(before)
            .Where(p => p.Kind == SoundMixer.SoundPlayKind.Effect
                && (p.Id == MenuFlow.TransformSoundId || p.Id == firstFireCue || p.Id == secondFireCue))
            .ToArray();
        Assert.Equal(4, plays.Length);

        // P1 form, P1 fire: both pan hard left (owner +0xC1 == 0).
        Assert.Equal(MenuFlow.TransformSoundId, plays[0].Id);
        Assert.Equal(0, plays[0].Pan);
        Assert.Equal(firstFireCue, plays[1].Id);
        Assert.Equal(0, plays[1].Pan);

        // P2 form, P2 fire: both pan hard right (owner +0xC1 == 1).
        Assert.Equal(MenuFlow.TransformSoundId, plays[2].Id);
        Assert.Equal(SpatialSound.MaxPan, plays[2].Pan);
        Assert.Equal(secondFireCue, plays[3].Id);
        Assert.Equal(SpatialSound.MaxPan, plays[3].Pan);
    }
}
