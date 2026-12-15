using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 237: the remaining owner-carrying non-positional cues of the fire and form paths reach
/// gPlayNonpositionalSoundEffect (func_80046C84) with the firing player entity, and a split frame
/// pans them by that entity's <c>+0xC1</c> byte (gComputeSpatialSoundAttenuation.c:69-87):
/// <list type="bullet">
/// <item>the form-change cue 0x15 of gUpdatePlayerEntity.c:264 (func_800588D4), owner <c>object</c>;</item>
/// <item>the weapon fire cue of gWeaponFireDispatch.c:163 (func_8006ACB0), owner <c>owner</c>;</item>
/// <item>the empty-ammo cue 0x0D and low-ammo cue 0x0E of gWeaponSlotUpdate.c:181/:186
/// (func_8006BA50), owner <c>obj</c>.</item>
/// </list>
/// Player 1 is D_8009FA58[0], whose +0xC1 mode byte is 0, so the origin mix pans its cues hard
/// left (0); an owner-0 cue keeps the centre pan 0x40. The tests drive the live MenuFlow host path:
/// MenuFlow.Advance drains LevelWeapons.DrainSoundEvents and reports LevelScene.FormChanged through
/// WeaponSoundTriggered, and the subscription plays through <see cref="LevelScene.PlayWeaponSound"/>
/// - the same HandleWeaponSound boundary the desktop and Tizen hosts use - into the level mixer.
/// Player 2's form-change cue 0x15 is ported and pans 0x7F through the same path, covered by
/// <see cref="SecondPlayerFormChangeCueTests"/>; player 2 still has no ported weapon fire or aim, so
/// the 0x7F side of the fire / 0x0D / 0x0E cues stays open (docs/todo/258, Open).
/// </summary>
public sealed class WeaponOwnerCueSplitPanTests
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
    /// The split-session wiring of the desktop host (tools/FcMainMenu/Program.cs): the scene's
    /// SfxMixer is the level audio mixer, and WeaponSoundTriggered plays through the shared
    /// HandleWeaponSound boundary. gSelectPrecinctAssault2P (gGameSession+0x0C == 2) joins the
    /// second player record as D_8009FA58[1].
    /// </summary>
    private static MenuFlow StartSplitConftLevel(out SoundMixer mixer, List<WeaponSoundEvent>? events = null)
    {
        var flow = StartConftLevel();
        flow.Level!.EnableSecondPlayer();
        var levelMixer = new SoundMixer(SoundBank.FromMisFile(flow.Level.MissionPath));
        mixer = levelMixer;
        flow.Level.SfxMixer = levelMixer;
        flow.WeaponSoundTriggered += ev =>
        {
            events?.Add(ev);
            LevelScene.PlayWeaponSound(levelMixer, ev);
        };
        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital);
        Assert.Equal(2, mixer.SoundSpatialMode);   // gRunGameFrameLoop.c:161-184, D_8009F734 == 2
        Assert.True(mixer.StereoSoundMode);        // D_8009F730 from gInitSoundState (func_80044F8C)
        Assert.Equal((byte)0, flow.Level.PlayerUnit!.SlotC1);   // info +0xC1 of D_8009FA58[0]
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

    // ------------------------------------------------ gUpdatePlayerEntity.c:264 (0x15)

    /// <summary>
    /// func_800588D4:260-264 plays 0x15 with the transforming player object as the owner when
    /// gStepPlayerFormOnScratchpad starts the L1+R1 form change. Player 1's +0xC1 byte is 0, so the
    /// split origin mix pans the cue hard left.
    /// </summary>
    [RetailFact]
    public void PlayerOneFormChangeCuePansHardLeftOfTheSplitMix()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartSplitConftLevel(out var mixer, events);
        int before = mixer.RecentPlays.Count;

        flow.Advance(0.033, PadButtons.L1 | PadButtons.R1, AnalogPad.Digital);

        var play = SingleCue(mixer, before, MenuFlow.TransformSoundId);
        AssertOriginMix(mixer, play, 0);            // mode 0, gComputeSpatialSoundAttenuation.c:96-98
        var ev = Assert.Single(events, e => e.SoundId == MenuFlow.TransformSoundId);
        Assert.Same(flow.Level!.PlayerUnit, ev.Owner);
    }

    /// <summary>
    /// The same cue without a second player: gRunSoloSessionFrame sets the spatial mode to the live
    /// entity count 1 (gRunGameFrameLoop.c:143-170), so func_800458E8 keeps the centre pan even
    /// though the owner travels with the cue.
    /// </summary>
    [RetailFact]
    public void FormChangeCueStaysCentredWithoutASecondPlayer()
    {
        var flow = StartConftLevel();
        var mixer = new SoundMixer(SoundBank.FromMisFile(flow.Level!.MissionPath));
        flow.Level.SfxMixer = mixer;
        flow.WeaponSoundTriggered += ev => LevelScene.PlayWeaponSound(mixer, ev);
        flow.Advance(0.033, PadButtons.None, AnalogPad.Digital);
        Assert.Equal(1, mixer.SoundSpatialMode);
        int before = mixer.RecentPlays.Count;

        flow.Advance(0.033, PadButtons.L1 | PadButtons.R1, AnalogPad.Digital);

        var play = SingleCue(mixer, before, MenuFlow.TransformSoundId);
        AssertOriginMix(mixer, play, SpatialSound.CenterPan);
    }

    // ------------------------------------------------ gWeaponFireDispatch.c:163 (fire cue)

    /// <summary>
    /// func_8006ACB0:159-163 plays the firing half's def+0x1C cue with the player entity as owner
    /// before the action dispatch. The boot loadout's slot 1 (Heavy) fires one-shot 0x2D on the
    /// Cross press edge (gWeaponSlotInput, 80055E10.c:76-78); player 1's +0xC1 byte 0 pans it hard
    /// left of the split mix.
    /// </summary>
    [RetailFact]
    public void PlayerOneWeaponFireCuePansHardLeftOfTheSplitMix()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartSplitConftLevel(out var mixer, events);
        var weapons = flow.Level!.Weapons!;
        Assert.Equal(0x2D, weapons.RecordOf(1)!.HalfA.SoundId);
        int before = mixer.RecentPlays.Count;

        flow.Advance(0.033, PadButtons.Cross, AnalogPad.Digital);

        var play = SingleCue(mixer, before, 0x2D);
        AssertOriginMix(mixer, play, 0);
        var ev = Assert.Single(events, e => e.Kind == WeaponSoundKind.OneShot && e.SoundId == 0x2D);
        Assert.Same(flow.Level.PlayerUnit, ev.Owner);
    }

    // ------------------------------------------------ gWeaponSlotUpdate.c:181/:186 (0x0D / 0x0E)

    /// <summary>
    /// func_8006BA50:180-182 plays the empty-ammo click 0x0D with the player entity as owner and
    /// returns without a shot. Slot 1 with an empty counter, fired through the live Cross press
    /// edge, pans hard left by player 1's +0xC1 byte 0.
    /// </summary>
    [RetailFact]
    public void PlayerOneEmptyAmmoCuePansHardLeftOfTheSplitMix()
    {
        var events = new List<WeaponSoundEvent>();
        var flow = StartSplitConftLevel(out var mixer, events);
        var weapons = flow.Level!.Weapons!;
        weapons.Slots.Timers[1] = 0;
        weapons.Slots.Ammo[1] = 0;
        weapons.Slots.Reserve[1] = 0;
        int before = mixer.RecentPlays.Count;

        flow.Advance(0.033, PadButtons.Cross, AnalogPad.Digital);

        var play = SingleCue(mixer, before, LevelWeapons.EmptyAmmoSoundId);
        AssertOriginMix(mixer, play, 0);
        var ev = Assert.Single(events, e => e.SoundId == LevelWeapons.EmptyAmmoSoundId);
        Assert.Same(flow.Level.PlayerUnit, ev.Owner);
        Assert.DoesNotContain(mixer.RecentPlays.Skip(before), p =>
            p.Kind == SoundMixer.SoundPlayKind.Effect && p.Id == 0x2D);   // :182 returns before the dispatch
    }

    /// <summary>
    /// func_8006BA50:185-187 plays the low-ammo warning 0x0E with the player entity as owner when
    /// the counter is exactly 5, then falls through to the dispatch. Both cues of the frame carry
    /// player 1 and pan hard left.
    /// </summary>
    [RetailFact]
    public void PlayerOneLowAmmoCuePansHardLeftOfTheSplitMix()
    {
        var flow = StartSplitConftLevel(out var mixer);
        var weapons = flow.Level!.Weapons!;
        weapons.Slots.Timers[1] = 0;
        weapons.Slots.Ammo[1] = 5;
        weapons.Slots.Reserve[1] = 0;
        int before = mixer.RecentPlays.Count;

        flow.Advance(0.033, PadButtons.Cross, AnalogPad.Digital);

        AssertOriginMix(mixer, SingleCue(mixer, before, LevelWeapons.LowAmmoSoundId), 0);
        AssertOriginMix(mixer, SingleCue(mixer, before, 0x2D), 0);
    }

    // ------------------------------------------------ owner-0 cues keep the centre mix

    /// <summary>
    /// gPlayPendingSessionSoundEffect (func_80049260.c:34) calls func_80046C84(id, 0): the session
    /// cue carries no owner, so even in this split frame the origin mix centres it
    /// (gComputeSpatialSoundAttenuation.c:70 needs extra != 0).
    /// </summary>
    [RetailFact]
    public void OwnerlessSessionCueStaysCentredInTheSplitFrame()
    {
        var flow = StartSplitConftLevel(out var mixer);
        int before = mixer.RecentPlays.Count;

        flow.Level!.PlaySessionSfx(63);

        var play = SingleCue(mixer, before, 63);
        Assert.True(play.Started, "the session cue did not reach a mixer voice");
        Assert.Equal(SpatialSound.CenterPan, play.Pan);
    }
}