#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;

namespace FcMainMenu;

/// <summary>Screens of the Linux menu prototype.</summary>
public enum MenuScreen { Main, Setup, Hub, Audio, Loadout, Scene, Quit, Results, Password, Save, ControllerSetup }

/// <summary>Text panel of a sub-menu screen: heading, rows, highlighted row and key hint.</summary>
public sealed record MenuPanel(string Heading, IReadOnlyList<string> Entries, int Selected, string Hint)
{
    /// <summary>
    /// The solo round line the retail results screen prints on the centre header line
    /// (gDrawPlayerResultsScreen 80028164:108-118); null on every other panel.
    /// </summary>
    public string? Round { get; init; }

    /// <summary>Retail-positioned text of the panel; hosts draw it with <see cref="TextGlyphRaster"/>.</summary>
    public IReadOnlyList<TextGlyphSprite> TextSprites { get; init; } = Array.Empty<TextGlyphSprite>();

    /// <summary>Retail-positioned quads below <see cref="TextSprites"/>; hosts draw them with
    /// <see cref="FrontEndQuadRaster"/>.</summary>
    public IReadOnlyList<FrontEndQuad> Quads { get; init; } = Array.Empty<FrontEndQuad>();

    /// <summary>True when the quads and glyphs already show <see cref="Heading"/> and
    /// <see cref="Entries"/>; hosts then draw only the key hint as host text.</summary>
    public bool RetailFrame { get; init; }

    /// <summary>
    /// Per-frame prompts queued for this rendered panel (gQueueMenuPrompt, func_80078B34), e.g. the
    /// alternating prompt pair of gUpdatePasswordScreen.c:183-190. Bounded to the current frame.
    /// </summary>
    public IReadOnlyList<(int Id, int Slot)> QueuedPrompts { get; init; } = Array.Empty<(int Id, int Slot)>();

    /// <summary>
    /// Per-frame text palette updates emitted for this rendered panel (gSetTextPaletteEntry,
    /// func_800493C0), e.g. entry 0x11 before a pending password status text
    /// (gUpdatePasswordScreen.c:180-182). Bounded to the current frame.
    /// </summary>
    public IReadOnlyList<(int Index, int Blue, int Green, int Red)> TextPaletteEntrySets { get; init; } =
        Array.Empty<(int Index, int Blue, int Green, int Red)>();
}

/// <summary>Supplies the live panel and its retail backdrop to the launcher draw call.</summary>
public static class PanelBackdropPresentation
{
    public static void Draw(MenuFlow flow, MenuPanel panel, string? unavailableArchive,
        Func<int, FrontEndBackdrop?> resolveBackdrop,
        Action<MenuPanel, string?, string?, FrontEndBackdrop?> drawPanel)
    {
        // gActivateMenuPanel.c:82-85 selects the backdrop in gSetupFrontEndMenus.c:159-227;
        // gUpdateAndDrawFrontEndMenu.c:371 calls gComposeScreenSlices.c:120-157 each frame.
        // Results are drawn over the game frame, not the front-end backdrop.
        int? descriptor = flow.Screen == MenuScreen.Results ? null : flow.FrontEnd.Panels.BackdropIndex;
        drawPanel(panel, unavailableArchive, flow.LastLoadErrorPath,
            descriptor is int d ? resolveBackdrop(d) : null);
    }
}

/// <summary>What accepting the loadout opens.</summary>
public enum SceneKind
{
    /// <summary>The selected Precinct Assault map as <see cref="LevelScene"/> (terrain + walker).</summary>
    Level,
    /// <summary>The earlier mech-only <see cref="WireframeScene"/> preview with weapon test fire.</summary>
    Wireframe,
}

/// <summary>
/// Key handling of the Linux menu prototype, separated from the X11 window so tests can drive it
/// with the same keycodes. Prototype UI code: only the <see cref="PrecinctAssaultFrontEnd"/> calls
/// are ported; the screen sequence and key bindings are viewer conventions.
/// </summary>
public sealed class MenuFlow : IProfileOptionTarget
{
    // X11 keycodes (evdev + 8) as the window delivers them.
    private const uint KeyEscape = 9, KeyBackspace = 22, KeyDelete = 119, KeyTab = 23, KeyQ = 24, KeyEnter = 36, KeySpace = 65, KeyKpEnter = 104;
    /// <summary>X11 keycode (Tab = evdev 15 + 8) bound to <see cref="PadButtons.Select"/> for chase-camera preset cycling.</summary>
    public const uint CameraPresetKey = KeyTab;
    private const uint KeyUp = 111, KeyLeft = 113, KeyRight = 114, KeyDown = 116;
    // Fire buttons, mapped to the two pad buttons gWeaponSlotInput reads: X11 keycode 52 is Z and 53 is
    // X on the evdev+8 mapping this window delivers (xmodmap -pk confirms both).
    private const uint KeyZ = 52, KeyX = 53, KeyC = 54, KeyP = 33;
    // Keycodes 50/62 are the left and right Shift, 18 the E key; Q is already 24 above.
    private const uint KeyLeftShift = 50, KeyRightShift = 62, KeyEKey = 18;
    // Second player of a two-player session on the same keyboard (host convention, like the keys
    // above): W/A/S/D are the D-pad, G is L1 (the pad and capture button) and H is R1, so the G + H
    // chord changes the form. P2 has no ported weapon slots, so there are no fire keys.
    private const uint KeyW = 25, KeyA = 38, KeyS = 39, KeyD = 40, KeyG = 42, KeyH = 43;

    /// <summary>Open in-game options panels (retail gOpenPanelCount).</summary>
    public int OpenPanelCount { get; set; }
    /// <summary>Local player's in-game panel selector (+0x312); -1 permits the map button.</summary>
    public int PlayerPanelIndex { get; set; } = -1;
    private bool _radarMapVisible;
    private bool _startWasDown;

    private readonly string _frontEndPath;
    private readonly string _missionDir;
    private readonly string _crimeWarDir;
    private readonly SceneKind _kind;
    private readonly TextWriter _out, _err;
    private readonly bool _enableLevelMovement;
    private readonly HashSet<uint> _heldKeys = new();
    private readonly HashSet<uint> _suppressedUntilRelease = new();
    private readonly uint[] _padWords = new uint[2];
    private double _pendingWalkerTicks;
    private double _tickRemainder;
    private double _frontEndTickRemainder;
    private int _maxHealth;
    private int _maxHealthSecond;

    public MainMenu Menu => FrontEnd.MainMenu;
    public PrecinctAssaultFrontEnd FrontEnd { get; } = new PrecinctAssaultFrontEnd();
    public MenuScreen Screen { get; private set; } = MenuScreen.Main;
    /// <summary>Highlighted row of the setup and loadout panels.</summary>
    public int Selected { get; private set; }
    private int _secondSelected;
    /// <summary>The committed name of player 0: the C string in its D_800A6FE0 slot of the
    /// front-end name table (gDecodeGlyphsToName.c:34-46, gDrawLoadoutScreen.c:108).</summary>
    public string PlayerName => FrontEnd.PlayerName(0);
    /// <summary>The running mech preview when <see cref="SceneKind.Wireframe"/> was chosen.</summary>
    public WireframeScene? Preview { get; private set; }
    /// <summary>The running level when <see cref="SceneKind.Level"/> was chosen.</summary>
    public LevelScene? Level { get; private set; }
    /// <summary>Short diagnostic from the last failed mission load, cleared on menu change or load start.</summary>
    public string? LastLoadError => LastLoadErrorPath == null ? null : $"Cannot load {Path.GetFileName(LastLoadErrorPath)}.";

    /// <summary>Full path for the desktop extraction notice.</summary>
    public string? LastLoadErrorPath { get; private set; }

    /// <summary>
    /// Selected command row of the hub screen (<c>*D_8009F468</c>, the active descriptor's +0x00 item
    /// index). The one-player hub D_800A38C8 lists six rows in D_8009BE28 and the two-player hub
    /// D_800A3898 four in D_8009BDB8 (gSetupFrontEndMenus.c:195-217); row 0 hands over to the level
    /// list (func_8007B854) and row 1 carries the audio descriptor pointer D_800A3778 at +0x08
    /// (D_8009BE4C). The save and password rows carry D_800A36B8 and D_800A35F8 the same way; the
    /// briefing and end rows are not ported.
    /// </summary>
    public int HubRow { get; private set; }

    /// <summary>One-player hub rows (D_8009BE28) in table order with the label text id their record
    /// carries at +0x14 and the English text the archive holds for that id.</summary>
    private static readonly (ushort Id, string Name)[] HubRows1P =
    {
        (0x0bb8, "Select Zone"), (0x0bc2, "Options"), (0x0d66, "How To"), (0x0bcc, "Save"),
        (0x0bd1, "Password"), (0x0bd6, "End"),
    };
    /// <summary>Two-player hub rows (D_8009BDB8): the one-player table without the save and password
    /// rows.</summary>
    private static readonly (ushort Id, string Name)[] HubRows2P =
    {
        (0x0bb8, "Select Zone"), (0x0bc2, "Options"), (0x0d66, "How To"), (0x0bd6, "End"),
    };
    /// <summary>Item index of the options row in every hub table (D_8009BE4C, D_8009BDDC).</summary>
    private const int HubOptionsRow = 1;
    /// <summary>Text id of the password row, present in the six-row tables only.</summary>
    private const ushort HubPasswordRowId = 0x0bd1;
    /// <summary>Text id of the save row, present in the six-row tables only.</summary>
    private const ushort HubSaveRowId = 0x0bcc;

    /// <summary>The Save screen and the card manager it transfers through.</summary>
    public ProfileSaveSystem Saves { get; }
    private readonly MemoryCardManager _memoryCard;

    /// <summary>
    /// The command rows of the open hub descriptor, not of the session's player count: only the
    /// split two-player hub D_800A3898 is registered with the four rows of D_8009BDB8
    /// (gSetupFrontEndMenus.c:188), while the non-split hub D_800A3868 and the one-player hub
    /// D_800A38C8 both carry six (gSetupFrontEndMenus.c:180,195). The Crime War table D_8009BD10
    /// names the same six text ids as D_8009BE28, so a two-player Crime War session keeps six rows.
    /// </summary>
    private (ushort Id, string Name)[] HubRows =>
        FrontEnd.ActiveMenu == PrecinctAssaultMenus.Hub2PSplit ? HubRows2P : HubRows1P;

    /// <summary>
    /// The front-end sound system of the menu path: the three volume words D_8009F330/D_8009F334/
    /// D_8009F338 and the preview voice D_8009F91C that gHandleMusicPreviewMenu drives
    /// (gHandleMusicPreviewMenu.c:95-152). Retail has one set of audio words, initialised once at boot
    /// (gInitSoundState, 80044F8C.c:57-60) and then written by gApplySavedAudioSettings (func_80080984)
    /// and the panel. This host attaches a mixer after the boot profile transfer and replaces it around
    /// a level, so attaching writes the stereo flag D_8009F730 and the three volume words into the new
    /// mixer, and detaching takes them back from the old one. Without a mixer no preview starts.
    /// Each attached mixer stands for a freshly loaded front-end module, so attaching also makes the
    /// gSetAudioPlaybackEnabled(1) call that ends the load (gPrepareAndSubmitFrame.c:144): it starts the
    /// VAGM stream unless the VAGM word is 0.
    /// </summary>
    public SoundMixer? FrontEndMixer
    {
        get => _frontEndMixer;
        set
        {
            if (ReferenceEquals(_frontEndMixer, value)) return;
            if (_frontEndMixer is { } previous)
            {
                _stereoSoundMode = previous.StereoSoundMode;
                _sfxVolumeWord = previous.MusicVolume;
                _vagmVolumeWord = previous.VagmVolumeSetting;
                _voiceVolumeWord = previous.VoiceVolumeBase;
                previous.MarkVagmReaderStopped = null;
            }
            _frontEndMixer = value;
            if (value is null) return;
            new AudioSettingWords(_stereoSoundMode, _sfxVolumeWord, _vagmVolumeWord, _voiceVolumeWord).ApplyTo(value);
            _moduleStream.ModuleLoaded(value);
            EnableStreamPlayback(value);
        }
    }
    private SoundMixer? _frontEndMixer;

    /// <summary>The D_800A0B70 reader words of the front-end module.</summary>
    private FrontEndModuleStream _moduleStream = new(Array.Empty<byte>());

    /// <summary>The enable arm of func_80047690 (gSetAudioPlaybackEnabled.c:34-35).</summary>
    private void EnableStreamPlayback(SoundMixer mixer)
    {
        mixer.SetAudioPlaybackEnabled(true);
        _moduleStream.Start(mixer, 1);
    }

    /// <summary>The live sound option words, with or without an attached mixer.</summary>
    private AudioSettingWords AudioWords =>
        new(((IProfileOptionSource)this).StereoSoundMode != 0, VolumeWord(1), VolumeWord(2), VolumeWord(3));

    /// <summary>D_8009F468 +0x00 of the audio panel D_800A3778: the selected item index the volume
    /// switches of gHandleMusicPreviewMenu read (gHandleMusicPreviewMenu.c:87-115). Items 0 (accept) and
    /// 4 (sound mode) are not ported, so the panel starts on row 1 and steps through the three volume
    /// rows and <see cref="AudioControllerRow"/>.</summary>
    public int AudioRow { get; private set; } = 1;

    /// <summary>Item 5 of D_8009BA38, whose next panel is D_800A3748 (0x8009BACC).</summary>
    public const int AudioControllerRow = 5;

    /// <summary>The controller-setup panel D_800A3748.</summary>
    public ControllerSetupScreen ControllerSetup { get; } = new();

    /// <summary>gGetPadType (func_8001EF34) of both ports: the keyboard feeds the digital pad word, so
    /// each port answers like the digital pad, type 4.</summary>
    private const int DigitalPadType = 4;

    /// <summary>D_8009F468 +0x05 of the audio panel: gInitMenuDescriptor clears it
    /// (gInitMenuDescriptor.c:61) and gSetupFrontEndMenus.c:210-217 never writes it for D_800A3778, so
    /// the state gate of gHandleMusicPreviewMenu.c:86 is open. Hosts raise it to exercise the gate.</summary>
    public int AudioMenuState { get; set; }

    /// <summary>D_8009F920: the track id the preview voice was started for; gInitOptionsScreen.c:64
    /// primes it with 0x47. The stop branch leaves it untouched, like the C.</summary>
    public int PreviewTrack { get; private set; } = 0x47;

    /// <summary>D_8009F904: the value the store bit of <see cref="HandleAudioPanelInput"/> writes.</summary>
    public int AudioStoredValue { get; private set; }

    /// <summary>D_8009F908/D_8009F90C/D_8009F910: the three volume words gInitOptionsScreen snapshots
    /// when the panel opens (gInitOptionsScreen.c:58-60).</summary>
    public (int Sfx, int Vagm, int Voice) AudioEntryVolumes { get; private set; } = (0x40, 0x40, 0x40);

    /// <summary>
    /// gPlayMovieClip (func_80082DDC) of this menu path: the window's movie sink and the extracted disc
    /// root the pending movie name is read from. While it is null the host has no window to present
    /// into, so a pending movie is only reported; gUpdateAndDrawFrontEndMenu.c:376-382 plays it with
    /// layout 1 before the deferred-transition switch.
    /// </summary>
    public FrontEndMoviePlayer? FrontEndMovies { get; set; }

    // ---- gPlayMovieClip timing/audio guards (func_80082DDC, gPlayMovieClip.c:44-59) ----

    /// <summary>The +5 a retail frame callback adds to D_8009FA2C (gFrameCallback.c:60).</summary>
    public const int FrameTickStep = 5;

    /// <summary>Retail boot profile wait floor (gGameMain.c:227-228, asm/us/main.s:119048-119051):
    /// <c>D_8009FA2C + 0x5DC</c> = 1500 ticks = 300 vblanks at <see cref="FrameTickStep"/>.</summary>
    public const int BootProfileTransferMinTicks = 0x5DC;

    /// <summary>
    /// D_8009FA2C: retail's frame tick counter. The per-vblank frame callback adds 5 to it on every
    /// frame (gFrameCallback.c:60), whatever the screen state, including the vblanks a blocking movie
    /// playback waits through - the demux deadline spin of gMovieStreamDemux.c:185-187 calls
    /// gVSyncWait(0) once per pass. This port advances it by <see cref="FrameTickStep"/> per front-end
    /// frame (<see cref="AdvanceFrontEnd"/>), per scene frame (<see cref="Advance"/>) and per waited
    /// movie vblank (<see cref="AdvanceMovieWaitFrame"/>).
    /// </summary>
    public int FrameTickCounter { get; private set; }

    /// <summary>
    /// One waited vblank of a movie playback: gVSyncWait(0) in the demux deadline spin
    /// (gMovieStreamDemux.c:185-187) waits for the next vblank, whose frame callback adds
    /// <see cref="FrameTickStep"/> to D_8009FA2C (gFrameCallback.c:60). The host's movie clock calls
    /// this from each wait (<see cref="FrameTickMovieClock"/>).
    /// </summary>
    public void AdvanceMovieWaitFrame() => FrameTickCounter += FrameTickStep;

    // ---- interactive-loop frame pacing (func_80027E68, gWaitForInteractiveFrameTicks.c:37-55) ----

    private InteractiveFramePacing? _framePacing;

    /// <summary>
    /// Wires the retail interactive-loop pacing boundary (gWaitForInteractiveFrameTicks,
    /// func_80027E68, gWaitForInteractiveFrameTicks.c:37-55) into the host loop with the host's
    /// game-clock reader and mapped-pad poll. The desktop host waits every frame through
    /// <see cref="WaitForInteractiveFrameTicks"/> (tools/FcMainMenu/Program.cs); the TV host runs
    /// one <see cref="PollInteractiveFrameTick"/> per NUI timer tick
    /// (tools/FcMainMenu.Tizen/TvLevelControl.cs), the timer repeating the poll that retail's
    /// do-while repeats internally.
    /// </summary>
    public void UseInteractiveFramePacing(Func<int> gameClock, Action pollMappedPads) =>
        _framePacing = new InteractiveFramePacing(gameClock, pollMappedPads);

    /// <summary>The wired pacing boundary; null until <see cref="UseInteractiveFramePacing"/> ran.</summary>
    public InteractiveFramePacing? FramePacing => _framePacing;

    /// <summary>
    /// One whole gWaitForInteractiveFrameTicks wait of the interactive screen loop: polls the
    /// mapped pads until five ticks passed since the base, publishing the frame time on every
    /// poll and capping only the stored delta. Returns 0 when no boundary is wired.
    /// </summary>
    public int WaitForInteractiveFrameTicks() => _framePacing?.WaitForInteractiveFrameTicks() ?? 0;

    /// <summary>
    /// One poll iteration of the pacing boundary for timer-driven hosts; false when the wait did
    /// not complete on this poll or no boundary is wired.
    /// </summary>
    public bool PollInteractiveFrameTick() => _framePacing?.PollInteractiveFrameTick() ?? false;

    /// <summary>
    /// D_8009F870: the front-end idle deadline. Retail resets it to the frame counter + 9000 on a
    /// button change of the front-end menu loop (gUpdateAndDrawFrontEndMenu.c:163-166, wired in
    /// <see cref="HandleKey"/>/<see cref="HandleKeyRelease"/>) and starts the attract loop once the
    /// counter passes it (:168-177, not ported); gPlayMovieClip.c:59 extends it by the playback's
    /// elapsed frame ticks so a watched clip does not count against the idle timeout.
    /// </summary>
    public int IdleDeadline { get => FrontEnd.Panels.IdleDeadline; set => FrontEnd.Panels.IdleDeadline = value; }

    /// <summary>
    /// D_8009F874: the composed-slice cache index of gComposeScreenSlices (gComposeScreenSlices.c:66
    /// caches the descriptor index there); -1 means no slice is cached. gSetupFrontEndMenus.c:153
    /// initializes it to -1 and gPlayMovieClip.c:58 resets it to -1 after every clip. Its reader is
    /// the compositor's cache check (gComposeScreenSlices.c:63-64, cur == idx skips the slice
    /// uploads), wired in <see cref="ComposeMenuBackdrop"/>.
    /// </summary>
    public sbyte OverlayDelay { get; set; } = -1;

    /// <summary>
    /// Whether audio playback is enabled (func_80047690, gSetAudioPlaybackEnabled.c:31-39): disable
    /// halts all voices (gSoundHaltAllVoices(0)), enable restarts the stream
    /// (gStartVagmAudioStream(1)). gPlayMovieClip.c:45,57 toggles it around every clip.
    /// </summary>
    public bool AudioPlaybackEnabled { get; private set; } = true;

    /// <summary>
    /// Raised by the gPlayMovieClip audio guard so the host can stop/restart its own audio transport
    /// (the menu music stream) around a clip: false after the voices are halted, true at the retail
    /// re-enable point (gPlayMovieClip.c:57).
    /// </summary>
    public event Action<bool>? AudioPlaybackEnabledChanged;

    /// <summary>Input command bits gHandleMusicPreviewMenu receives (gHandleMusicPreviewMenu.c:47-49).</summary>
    public const int AudioCommandStore = 0x40000000, AudioCommandVolumeDown = 0x800000, AudioCommandVolumeUp = 0x200000;

    /// <summary>arg1 of func_80046A58 for the preview voice (:125,143): priority shift 10, voice class 0.</summary>
    private const int PreviewPriorityShift = 10;

    /// <summary>D_8009F91C: the preview voice handle, null while no voice is allocated.</summary>
    private SoundMixer.SoundVoiceHandle? _previewVoice;

    // Boot words of gInitSoundState (80044F8C.c:57-60). An attached mixer holds the live words; these
    // carry them while none is attached and into the next one (see FrontEndMixer).
    private int _sfxVolumeWord = 0x40, _vagmVolumeWord = 0x40, _voiceVolumeWord = 0x40;

    /// <summary>
    /// One volume word: row 1 is D_8009F330 (gGetMusicVolume/gSetSfxVolume), row 2 D_8009F334
    /// (gGetVagmVolumeSetting/gSetVagmVolumeSetting), row 3 D_8009F338 (gGetVoiceVolume/gSetVoiceVolume)
    /// - the getter/setter pairs gHandleMusicPreviewMenu.c:92-116 switches on and the three gauges of
    /// gDrawOptionsScreen.c:46-48 read.
    /// </summary>
    public int VolumeWord(int row) => row switch
    {
        2 => FrontEndMixer?.VagmVolumeSetting ?? _vagmVolumeWord,
        3 => FrontEndMixer?.VoiceVolumeBase ?? _voiceVolumeWord,
        _ => FrontEndMixer?.MusicVolume ?? _sfxVolumeWord,
    };

    private void SetVolumeWord(int row, int volume)
    {
        // func_800451F8/func_80045238/func_80045294 clamp to 0..0x7F; the host words keep the same clamp.
        int clamped = volume < 0 ? 0 : volume > 0x7f ? 0x7f : volume;
        switch (row)
        {
            case 2:
                _vagmVolumeWord = clamped;
                FrontEndMixer?.SetVagmVolumeSetting(clamped);
                break;
            case 3:
                _voiceVolumeWord = clamped;
                FrontEndMixer?.SetVoiceVolume(clamped);
                break;
            default:
                _sfxVolumeWord = clamped;
                FrontEndMixer?.SetSfxVolume(clamped);
                break;
        }
    }

    /// <summary>Retail front-end menu SE ids (80078DD0.c:238-294, 8007C80C.c:59-74, FE.MIS D_800A18D0).</summary>
    public const byte MenuSoundMove = 0x46;
    public const byte MenuSoundChange = 0x47;
    public const byte MenuSoundConfirm = 0x48;
    public const byte MenuSoundBack = 0x49;
    /// <summary>func_800588D4.c:259-264: walker/hover transform SE id.</summary>
    public const byte TransformSoundId = 0x15;

    /// <summary>Raised after a scene replaced the menu (the window stops the menu music).</summary>
    public event Action? SceneEntered;
    /// <summary>Raised when gameplay freezes and the results panel opens.</summary>
    public event Action? MatchEnded;
    /// <summary>Raised after leaving the scene or results for loadout (music restarts).</summary>
    public event Action? SceneLeft;
    /// <summary>
    /// Raised with each new level scene right after it is constructed and before its mission state
    /// loads (the round loop's reload included), so a caller can configure the scene first.
    /// </summary>
    public event Action<LevelScene>? LevelCreated;
    /// <summary>Raised when a front-end menu action triggers a retail SE id (0x46..0x49).</summary>
    public event Action<byte>? MenuSoundTriggered;
    /// <summary>Raised after loading, for the menu confirmation that started a scene.</summary>
    public event Action<byte>? SceneStartSoundTriggered;
    /// <summary>Raised when level weapons or mech transform emit a retail SE/loop trigger.</summary>
    public event Action<WeaponSoundEvent>? WeaponSoundTriggered;
    /// <summary>Raised after level locomotion/weapons advance by retail ticks (for 30-tick loop expiry).</summary>
    public event Action<int>? LevelTicksAdvanced;
    /// <summary>Raised once per front-end frame with that frame's retail tick delta, so the host can
    /// run func_800462D0 (gUpdateSoundVoiceAssignments) on the front-end mixer
    /// (gRunInteractiveScreenLoop.c:57-59).</summary>
    public event Action<int>? FrontEndTicksAdvanced;

    /// <param name="missionDirectory">Directory of the Precinct Assault maps; default is the disc
    /// layout, i.e. "PA" next to the "CW" directory that holds <paramref name="frontEndPath"/>.</param>
    /// <param name="memoryCard">The card in slot 1; null is an empty slot.</param>
    public MenuFlow(string frontEndPath, SceneKind kind, TextWriter output, TextWriter error,
        string? missionDirectory = null, bool enableLevelMovement = false, IMemoryCardBios? memoryCard = null)
    {
        _frontEndPath = frontEndPath;
        _kind = kind;
        _enableLevelMovement = enableLevelMovement;
        _out = output;
        _err = error;
        _missionDir = missionDirectory
            ?? Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(frontEndPath))
                                                    ?? Directory.GetCurrentDirectory())
                            ?? Directory.GetCurrentDirectory(), "PA");
        // The front-end archive lives in the disc's "CW" directory, the one func_800833A8 returns for
        // every module name outside D_8009C1CC (gResolveModulePrefix.c:49-63).
        _crimeWarDir = Path.GetDirectoryName(Path.GetFullPath(frontEndPath)) ?? Directory.GetCurrentDirectory();
        FrontEnd.Session.PlayerOption = FrontEnd.Session.PlayerOption2 = 1;
        FrontEnd.Panels.SetupDescriptors();
        FrontEnd.RegisterPasswordMenu();
        _memoryCard = new MemoryCardManager(memoryCard ?? new MemoryCardImage(null),
            savedVSyncCallback: () => FrameTickCounter = unchecked(FrameTickCounter + FrameTickStep));
        Saves = new ProfileSaveSystem(FrontEnd, _memoryCard, LookupTextBytes, this);
        try
        {
            byte[] archive = File.ReadAllBytes(_frontEndPath);
            _moduleStream = new FrontEndModuleStream(archive);
            FrontEnd.Panels.Fonts.Load(archive);
            _atlas = FrontEndAtlas.TryLoad(archive);
            // gLoadQueuedAssets hands the "Cmic" record to gUploadSaveProfileIcon (func_80082358).
            if (FrontEndBackdrop.ReadStreamedResource(archive, "Cmic", 1) is { } icon) Saves.LoadIcon(icon);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        SetupPlayerNames();
        // The host boots past the retail title screen (a host-only input convenience; the title
        // router itself stays in the panel service, gUpdateTitleScreenTimeout.c:37-49): the main
        // descriptor D_800A3808 is active from the first frame, which is the state retail reaches
        // when the title timeout fires (gUpdateTitleScreenTimeout.c:44-47).
        FrontEnd.Panels.Activate(PrecinctAssaultMenus.MainMenu, false);
        IdleDeadline = unchecked(FrameTickCounter + 0x2328);
        for (int p = 0; p < 2; p++)
        {
            FrontEnd.Session.Loadout[p * 3] = 0;
            FrontEnd.Session.Loadout[p * 3 + 1] = 0x10;
            FrontEnd.Session.Loadout[p * 3 + 2] = 0x20;
        }
    }

    /// <summary>
    /// gSetupTitleScreenPlayerNames (func_8007799C) as the front end boots it
    /// (gSetupTitleScreenPlayerNames.c:53-64): the text ids 0xC8/0xD2 from the front-end archive
    /// when it reads and holds a string shorter than nine bytes, otherwise the executable defaults
    /// D_8009F474/D_8009F47C. An unreadable archive is gLookupTextString returning 0, so both
    /// names keep the defaults.
    /// </summary>
    private void SetupPlayerNames()
    {
        FrontEndText? text = null;
        try { text = FrontEndText.FromMisFile(_frontEndPath); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
        FrontEnd.SetupTitleScreenPlayerNames(text is null ? null : id => text.Lookup(id));
        _frontEndText = text;
    }

    /// <summary>D_8009F518: the loaded front-end text table; null keeps gLookupTextString at 0.</summary>
    private FrontEndText? _frontEndText;
    private readonly FrontEndAtlas? _atlas;

    private byte[]? LookupTextBytes(ushort id) =>
        _frontEndText?.Lookup(id) is { } text ? System.Text.Encoding.ASCII.GetBytes(text) : null;

    int IProfileOptionSource.SfxVolume => VolumeWord(1);
    int IProfileOptionSource.VagmVolume => VolumeWord(2);
    int IProfileOptionSource.VoiceVolume => VolumeWord(3);
    // gInitSoundState (func_80044F8C) boots stereo on; the option row that changes it is not ported.
    int IProfileOptionSource.StereoSoundMode => FrontEndMixer?.StereoSoundMode == true || FrontEndMixer is null && _stereoSoundMode ? 1 : 0;
    // gInitPadActuators (func_8001E87C) enables both ports; no pad actuator consumer exists in this host,
    // so the adapter retains only the normalized enabled flags (func_8001EB2C / func_8001EC04).
    int IProfileOptionSource.PadRumbleEnabled(int port) => _padRumbleEnabled[port < 0 ? 0 : port > 1 ? 1 : port];
    private readonly int[] _padRumbleEnabled = { 1, 1 };
    private bool _stereoSoundMode = true;

    void IProfileOptionTarget.SetSfxVolume(int volume) => SetVolumeWord(1, volume);
    void IProfileOptionTarget.SetVagmVolume(int volume) => SetVolumeWord(2, volume);
    void IProfileOptionTarget.SetVoiceVolume(int volume) => SetVolumeWord(3, volume);
    void IProfileOptionTarget.SetStereoSoundMode(int mode)
    {
        _stereoSoundMode = mode != 0;
        FrontEndMixer?.SetStereoSoundMode(mode);
    }
    // Without a mixer no front-end module is running, so its stream words read as inactive and unarmed.
    bool IProfileOptionTarget.VagmStreamActive => FrontEndMixer?.VagmStreamActive == true;
    void IProfileOptionTarget.ShutdownVagmAudioStream(int defer) => FrontEndMixer?.ShutdownVagmAudioStream(defer);
    void IProfileOptionTarget.StartVagmAudioStream(int arg0)
    {
        if (FrontEndMixer is { } mixer) _moduleStream.Start(mixer, arg0);
    }
    void IProfileOptionTarget.ApplyControllerPreset(int port, int preset) => ApplyControllerPreset(port, preset);
    void IProfileOptionTarget.SetPadRumbleEnabled(int port, int enabled) =>
        _padRumbleEnabled[port < 0 ? 0 : port > 1 ? 1 : port] = enabled != 0 ? 1 : 0;

    /// <summary>D_8009B3D4 gMenuHighlightColorCycle: eight palette-entry-0x11 colours as blue, green,
    /// red (SLUS_007.39 file offset 0x8BBD4). Entry 4 is gMenuDepthHighlightRgb (D_8009B3E0).</summary>
    private static readonly byte[] MenuHighlightColourCycle =
    {
        0x14, 0x14, 0x1F, 0x18, 0x18, 0x1F, 0x1C, 0x1C, 0x1F, 0x1F, 0x1F, 0x1F,
        0x1C, 0x1C, 0x1F, 0x18, 0x18, 0x1F, 0x14, 0x14, 0x1F, 0x10, 0x10, 0x1F,
    };

    /// <summary>Text of the Save panel. The selected row uses palette entry 0x11, which
    /// gUpdateAndDrawFrontEndMenu.c:331-335 rewrites every frame.</summary>
    private (IReadOnlyList<TextGlyphSprite> Sprites, IReadOnlyList<FrontEndQuad> Quads) SaveScreenFrame()
    {
        var fonts = FrontEnd.Panels.Fonts;
        int entry = (FrontEnd.MenuDepth[0] != 0 ? 4 : (FrontEnd.GameClock >> 4) & 7) * 3;
        // The palette word is blue << 10 | green << 5 | red; see InGameHud.TextColour for the split.
        var highlight = (MenuHighlightColourCycle[entry] << 2, MenuHighlightColourCycle[entry + 1] << 2,
            MenuHighlightColourCycle[entry + 2] << 2);
        var text = new AlignedMultilineText(fonts, () => FrontEnd.Panels.PanelSyncValue, LookupTextBytes,
            index => index == 0x11 ? highlight : InGameHud.TextColour(index));
        var quads = new List<FrontEndQuad>();
        Saves.Draw(text.Draw, character => fonts.CurrentFont?.Lookup(character).Advance ?? 0,
            (x, y, w, h, link, r, g, b) => quads.Add(new FrontEndQuad(link, x, y, w, h, r, g, b)),
            fonts.CurrentFont?.Glyphs.Max(glyph => glyph.Height) ?? 0);
        return (text.Sprites, quads);
    }

    /// <summary>
    /// Runs one input action of the Save panel or its card prompt and raises the sounds it played.
    /// The panel returns to the hub when it pops itself.
    /// </summary>
    private void HandleSaveInput(uint key)
    {
        // D_800A36E8 and D_800A3718 keep mode 0; D_800A36B8 +0x05 is 0 for two players, which merges both pads (gUpdateAndDrawFrontEndMenu.c:203).
        if (FrontEnd.GetMenuByte(FrontEnd.ActiveMenu + 5) == 0)
            key = key switch { KeyW => KeyUp, KeyS => KeyDown, KeyA => KeyLeft, KeyD => KeyRight, KeyH => KeyEnter, _ => key };
        int action = key switch
        {
            KeyRight => 1, KeyLeft => 2, KeyEnter or KeyKpEnter or KeySpace => 3, KeyUp => 4, KeyDown => 5, _ => 0,
        };
        int before = FrontEnd.Sounds.Count;
        if (key == KeyEscape) Saves.Back();
        else if (action != 0) Saves.HandleInput(action);
        for (int i = before; i < FrontEnd.Sounds.Count; i++) MenuSoundTriggered?.Invoke((byte)FrontEnd.Sounds[i]);
        if (!Saves.Active)
        {
            Screen = FrontEnd.ActiveMenu == PrecinctAssaultMenus.MainMenu ? MenuScreen.Main : MenuScreen.Hub;
            Selected = _secondSelected = HubRow = 0;
        }
    }

    /// <summary>
    /// One frame of func_8007F1F8 through func_800788F0 on the registered font banks. Drains only
    /// the prompt and text-palette events appended by this draw call so repeated host frames keep
    /// bounded per-frame output without clearing earlier unrelated FrontEnd event history.
    /// </summary>
    private (IReadOnlyList<TextGlyphSprite> Sprites, IReadOnlyList<FrontEndQuad> Quads,
        IReadOnlyList<(int Id, int Slot)> Prompts,
        IReadOnlyList<(int Index, int Blue, int Green, int Red)> PaletteEntrySets) PasswordScreenFrame()
    {
        // gSetTextPaletteEntry.c:33-36 packs blue in bits 14..10, green 9..5, red 4..0.
        // gEmitFontGlyphSprite reads the packed word in that order (InGameHud.TextColour).
        var text = new AlignedMultilineText(FrontEnd.Panels.Fonts, () => FrontEnd.Panels.PanelSyncValue,
            LookupTextBytes, index => index == 0x11 && FrontEnd.PasswordStatusTextId != 0
                ? (0x1F << 2, 0x0A << 2, 0x0A << 2) : InGameHud.TextColour(index));
        var quads = new List<FrontEndQuad>();
        var callees = new PasswordScreenDrawCallees(
            (value, x, y, colour) => text.DrawString(value[..value.IndexOf((byte)0)], x, y, colour),
            (x, y, w, h, link, r, g, b) => quads.Add(new FrontEndQuad(link, x, y, w, h, r, g, b)));
        int promptStart = FrontEnd.QueuedPrompts.Count;
        int paletteStart = FrontEnd.TextPaletteEntrySets.Count;
        (int Id, int Slot)[] prompts;
        (int Index, int Blue, int Green, int Red)[] paletteEntries;
        try
        {
            FrontEnd.DrawPasswordScreen(text.Draw, callees);
        }
        finally
        {
            prompts = DrainAppended(FrontEnd.QueuedPrompts, promptStart);
            paletteEntries = DrainAppended(FrontEnd.TextPaletteEntrySets, paletteStart);
        }
        // gDrawSlotStatusLine.c:37-60 draws the queued primary pair after the panel.
        foreach (var (id, slot) in prompts)
            if (id != 0) text.Draw(default, 0xA0, 0xC7 + slot * 11, id == 0x521C ? 12 : 16, id, 4, 8, 2);
        return (text.Sprites, quads, prompts, paletteEntries);
    }

    private static T[] DrainAppended<T>(List<T> list, int start)
    {
        int count = list.Count - start;
        if (count <= 0) return Array.Empty<T>();
        var items = new T[count];
        list.CopyTo(start, items, 0, count);
        list.RemoveRange(start, count);
        return items;
    }

    /// <summary>FC_MENU_SCENE value: "wireframe" (any case) keeps the old preview, anything else is the level.</summary>
    public static SceneKind SceneKindFrom(string? value) =>
        string.Equals(value, "wireframe", StringComparison.OrdinalIgnoreCase) ? SceneKind.Wireframe : SceneKind.Level;

    /// <summary>
    /// Tizen NUI key to the X11 keycode <see cref="HandleKey"/> takes. Accept known key names even
    /// when the reported numeric code differs; otherwise retain the original numeric fallback.
    /// </summary>
    public static uint KeyFromTizen(string name, int code) => name switch
    {
        "Up" => KeyUp,
        "Down" => KeyDown,
        "Left" => KeyLeft,
        "Right" => KeyRight,
        "Return" or "XF86Select" => KeyEnter,
        "space" or "Space" => KeySpace,
        "KP_Enter" => KeyKpEnter,
        "Tab" => KeyTab,
        "Escape" or "XF86Back" => KeyEscape,
        _ => code == KeyTizenBack ? KeyEscape : (uint)code,
    };

    private const int KeyTizenBack = 166;

    public void HandleKey(uint key)
    {
        if (_suppressedUntilRelease.Contains(key)) return;
        // gUpdateAndDrawFrontEndMenu.c:163-166: on the front-end menu loop a button change resets
        // D_8009F870 to the frame counter + 9000 (the menu-descriptor font-bank arm; the port draws
        // no other bank). The scene loop (gRunSessionFrame) does not run this menu update.
        if (Screen != MenuScreen.Scene) IdleDeadline = FrameTickCounter + 9000;
        var pa = FrontEnd;
        if (key == KeyDelete && Screen is MenuScreen.Setup or MenuScreen.Save)
        {
            // Delete stands for Square of both pads, player 1's session first like Escape.
            int before = pa.Sounds.Count;
            pa.ResetNameEntryState(pa.MenuDepth[0] == 0 && pa.MenuDepth[1] != 0 ? 1 : 0);
            for (int i = before; i < pa.Sounds.Count; i++) MenuSoundTriggered?.Invoke((byte)pa.Sounds[i]);
            return;
        }
        // Quitting during a transfer would leave a half-written card.
        if (key == KeyQ && Screen == MenuScreen.Save && pa.UiInteractionEnabled == 0) return;
        if (key == KeyQ && !(Screen == MenuScreen.Setup && FrontEnd.MenuDepth[0] != 0)) { ClearHeldKeys(); _suppressedUntilRelease.Clear(); Screen = MenuScreen.Quit; return; }
        bool accept = key == KeyEnter || key == KeyKpEnter || key == KeySpace, back = key == KeyEscape;
        int vertical = key == KeyUp ? -1 : key == KeyDown ? 1 : 0;
        int horizontal = key == KeyLeft ? -1 : key == KeyRight ? 1 : 0;
        switch (Screen)
        {
            case MenuScreen.Main:
                if (vertical != 0)
                {
                    int before = Menu.SelectedIndex;
                    Menu.Move(vertical);
                    if (Menu.SelectedIndex != before) MenuSoundTriggered?.Invoke(MenuSoundMove);
                }
                else if (accept && Menu.SelectedIndex is 1 or 3 or 4)
                {
                    MenuSoundTriggered?.Invoke(MenuSoundConfirm);
                    // Entry 1 is gSelectCrimeWar2P (8007A450), entry 3 gSelectPrecinctAssault1P and
                    // entry 4 gSelectPrecinctAssault2P: the session's player count (+0x0C) is what
                    // makes the level start the split frame.
                    if (Menu.SelectedIndex == 1) pa.SelectCrimeWar2P(3);
                    else if (Menu.SelectedIndex == 3) pa.SelectPrecinctAssault1P(3);
                    else pa.SelectPrecinctAssault2P(3);
                    // gUpdateAndDrawFrontEndMenu.c:376-382 plays the captured movie (gPlayMovieClip,
                    // layout 1) before the deferred-transition switch below.
                    PlayPendingMovie(pa);
                    if (pa.DeferredTransition is 4 or 5)
                    {
                        // gUpdateAndDrawFrontEndMenu.c:401-404 (transition 4) and :405-413 (transition
                        // 5) both activate the player-setup descriptor of the session's player count;
                        // gSetupFrontEndMenus.c:171-179 registers it with item mode 2 for two players.
                        uint setup = pa.Session.Players == 2 ? PrecinctAssaultMenus.PlayerSetup2P : PrecinctAssaultMenus.PlayerSetup;
                        if (pa.Session.Players == 2) pa.SetMenuByte(setup + 5, 2);
                        pa.Panels.Activate(setup, true);
                        pa.DeferredTransition = 0;
                        Screen = MenuScreen.Setup; Selected = _secondSelected = 0;
                        if (pa.Session.Players == 2) ResetSetupFocus();
                    }
                }
                else if (accept && Menu.SelectedIndex == 6)
                {
                    MenuSoundTriggered?.Invoke(MenuSoundConfirm);
                    // Entry 6 links D_800A36E8; its init arms the card and selects load page 0.
                    pa.Panels.Activate(PrecinctAssaultMenus.ProfileLoad, true);
                    Screen = MenuScreen.Save;
                }
                else if (accept) _out.WriteLine($"Not implemented: {Menu.Entries[Menu.SelectedIndex].Text}");
                else if (back) { MenuSoundTriggered?.Invoke(MenuSoundBack); Screen = MenuScreen.Quit; }
                break;
            case MenuScreen.Setup:
                if (pa.Session.Players == 2 && HandleCompetitiveSetupKey(key)) break;
                if (accept)
                {
                    // gUpdateAndDrawFrontEndMenu.c:241 dispatches action 3 to the selected item's
                    // handler; the confirm sound (:238) precedes it.
                    if (Selected == 0)
                    {
                        MenuSoundTriggered?.Invoke(MenuSoundConfirm);
                        pa.HandlePlayerJoinSelection(3, 0); pa.ActiveMenu = PrecinctAssaultMenus.Hub1P;
                        pa.MenuDepth[0] = 0; Screen = MenuScreen.Hub; Selected = 0; HubRow = 0;
                    }
                    else if (Selected == 1)
                    {
                        MenuSoundTriggered?.Invoke(MenuSoundConfirm);
                        HandleNameEntryAction(3, 0);
                    }
                }
                else if (back)
                {
                    // gUpdateAndDrawFrontEndMenu.c:258-266: back decrements the per-player depth
                    // byte first, so it cancels an open name edit session without the decode
                    // (the decode runs only on accept, gHandleNameEntryGrid.c:97) before any
                    // screen change. Escape is both players' back key on this host; the retail
                    // loop takes player 0 first (:234).
                    int editing = pa.MenuDepth[0] != 0 ? 0 : pa.MenuDepth[1] != 0 ? 1 : -1;
                    if (editing >= 0)
                    {
                        pa.MenuDepth[editing]--;
                        if (pa.MenuDepth[editing] < 0) pa.MenuDepth[editing] = 0;
                        MenuSoundTriggered?.Invoke(MenuSoundBack);
                    }
                    else
                    {
                        MenuSoundTriggered?.Invoke(MenuSoundBack);
                        pa.Panels.Pop();
                        Screen = MenuScreen.Main; Selected = 0;
                    }
                }
                else if (vertical != 0)
                {
                    // :279/:290 gate the selection move on the edit flag; :285/:296 still dispatch
                    // actions 4/5 to the selected item's handler, which gates itself.
                    if (pa.MenuDepth[0] == 0)
                    {
                        Selected = (Selected + vertical + 3) % 3;
                        MenuSoundTriggered?.Invoke(MenuSoundMove);
                    }
                    if (Selected == 1) HandleNameEntryAction(vertical < 0 ? 4 : 5, 0);
                }
                else if (horizontal != 0)
                {
                    // :300/:304 dispatch actions 2/1 to the selected item's handler.
                    if (Selected == 1) HandleNameEntryAction(horizontal < 0 ? 2 : 1, 0);
                    else if (Selected == 2) { pa.PlayerSelection = (pa.PlayerSelection + (horizontal > 0 ? -1 : 1) + 3) % 3; MenuSoundTriggered?.Invoke(MenuSoundChange); }
                }
                else if (Selected == 1 && pa.MenuDepth[0] != 0 && key == KeyBackspace) DeleteNameCharacter(0);
                else if (Selected == 1 && pa.MenuDepth[0] != 0 && key is >= 10 and <= 61)
                {
                    char ch = KeyName(key);
                    if (ch != '\0') TypeNameCharacter(0, ch);
                }
                break;
            case MenuScreen.Hub:
                // The host hub keys dispatch on player 0; the last scene action may have been P2.
                pa.ActivePlayer = 0;
                if (back)
                {
                    MenuSoundTriggered?.Invoke(MenuSoundBack);
                    if (pa.MenuDepth[0] > 0) pa.MenuDepth[0]--;
                    else
                    {
                        if (pa.Panels.Pop())
                        {
                            Screen = pa.ActiveMenu == PrecinctAssaultMenus.MainMenu ? MenuScreen.Main : MenuScreen.Setup;
                            Selected = _secondSelected = 0;
                        }
                    }
                }
                else if (vertical != 0 || horizontal != 0)
                {
                    int step = (vertical != 0 ? vertical : horizontal) > 0 ? 1 : -1;
                    if (pa.MenuDepth[0] > 0)
                    {
                        pa.HandleProfileListItem(step > 0 ? 5 : 4);
                        MenuSoundTriggered?.Invoke(MenuSoundMove);
                    }
                    else
                    {
                        // The hub's command rows: func_800787D8 (gSelectEnabledMenuItem) steps the item
                        // index of the active hub descriptor and wraps at both ends.
                        int rows = HubRows.Length;
                        HubRow = ((HubRow + step) % rows + rows) % rows;
                        MenuSoundTriggered?.Invoke(MenuSoundMove);
                    }
                }
                else if (accept)
                {
                    MenuSoundTriggered?.Invoke(MenuSoundConfirm);
                    if (pa.MenuDepth[0] == 0 && HubRow == HubOptionsRow)
                    {
                        // Row 1 of every hub table carries the audio descriptor D_800A3778 (+0x08 of the
                        // row record, D_8009BE4C); gActivateMenuPanel (func_80078650) pushes it and runs
                        // gInitOptionsScreen (func_8007D18C) as the new screen's init callback.
                        pa.Panels.Activate(0x800A3778, true);
                        EnterAudioPanel(); Screen = MenuScreen.Audio;
                        break;
                    }
                    if (pa.MenuDepth[0] == 0 && HubRows[HubRow].Id == HubPasswordRowId)
                    {
                        // The row record has no handler and D_800A35F8 at +0x08 (D_8009BE28 / D_8009BD10
                        // item 4), so accept only pushes the panel (gUpdateAndDrawFrontEndMenu.c:244-249).
                        pa.Panels.Activate(PrecinctAssaultMenus.Password, true);
                        Screen = MenuScreen.Password;
                        break;
                    }
                    if (pa.MenuDepth[0] == 0 && HubRows[HubRow].Id == HubSaveRowId)
                    {
                        // Item 3 of D_8009BE28 / D_8009BD10 has no handler and D_800A36B8 at +0x08.
                        pa.Panels.Activate(PrecinctAssaultMenus.ProfileSave, true);
                        Screen = MenuScreen.Save;
                        break;
                    }
                    if (pa.MenuDepth[0] == 0 && HubRow != 0)
                    {
                        _out.WriteLine($"Not implemented: {HubRows[HubRow].Name}");
                        break;
                    }
                    int before = pa.PushedMenus.Count;
                    pa.HandleProfileListItem(3);
                    // A two-player session pushes Loadout2P (ConfirmLevel reads gGameSession +0x0C).
                    if (pa.PushedMenus.Count > before && pa.PushedMenus[^1] is PrecinctAssaultMenus.Loadout1P
                            or PrecinctAssaultMenus.Loadout2P)
                    {
                        EnterLoadout(pa.PushedMenus[^1]);
                    }
                    else if (pa.DeferredTransition == 1)
                    {
                        // gHandleProfileListItem.c:192-195 defers transition 1 with the row's briefing movie
                        // instead of pushing, which is the non-split (Crime War) confirm; the driver then
                        // activates the loadout descriptor of the session's player count
                        // (gUpdateAndDrawFrontEndMenu.c:384-400). +0x5C (stage) is 0 here, so :393-399 takes
                        // the direct branch and the row captures its movie at :376-382 like any other.
                        PlayPendingMovie(pa);
                        uint loadout = pa.Session.Players == 2 ? PrecinctAssaultMenus.Loadout2P : PrecinctAssaultMenus.Loadout1P;
                        pa.Panels.Activate(loadout, true);
                        EnterLoadout(loadout);
                    }
                }
                break;
            case MenuScreen.Audio:
            {
                // gRouteFrontEndModeMenu.c:60,64: D_800A3778 +0x05 is 0 for two players, which merges both pads.
                int pad = pa.Session.Players == 2 && key is KeyW or KeyA or KeyS or KeyD or KeyH ? 1 : 0;
                if (pad == 1)
                {
                    accept = key == KeyH;
                    vertical = key == KeyW ? -1 : key == KeyS ? 1 : 0;
                    horizontal = key == KeyA ? -1 : key == KeyD ? 1 : 0;
                }
                if (back)
                {
                    // gExitOptionsRestoreSound (gExitOptionsRestoreSound.c:53-56) stops the preview voice;
                    // the snapshot restore at :47-52 is the cancel path, which this host does not port.
                    MenuSoundTriggered?.Invoke(MenuSoundBack);
                    LeaveAudioPanel();
                    pa.Panels.Pop();
                    Screen = MenuScreen.Hub; AudioRow = 1;
                }
                else if (vertical != 0)
                {
                    int index = (Math.Min(AudioRow, 4) - 1 + vertical + 4) % 4 + 1;   // rows 1, 2, 3, 5
                    AudioRow = index == 4 ? AudioControllerRow : index;
                    MenuSoundTriggered?.Invoke(MenuSoundMove);
                }
                else if (accept && AudioRow == AudioControllerRow)
                {
                    // The panel's update callback stores the accepting pad in D_8009F904 first; the item
                    // handler gStopOptionsPreview (func_8007D150) then runs before the push
                    // (gUpdateAndDrawFrontEndMenu.c:236-249). Pushing runs no exit callback, so the
                    // options snapshot survives.
                    HandleAudioPanelInput(AudioCommandStore, pad);
                    MenuSoundTriggered?.Invoke(MenuSoundConfirm);
                    StopPreviewVoice();
                    pa.Panels.Activate(PrecinctAssaultMenus.ControllerSetup, true);
                    pa.SetMenuByte(PrecinctAssaultMenus.ControllerSetup + 5,
                        ControllerSetup.Open(AudioStoredValue, ControllerPresetIndex(0), ControllerPresetIndex(1)));
                    Screen = MenuScreen.ControllerSetup;
                }
                else if (horizontal != 0)
                {
                    // Left steps the selected word down and right steps it up (gHandleMusicPreviewMenu.c:92-116).
                    HandleAudioPanelInput(horizontal < 0 ? AudioCommandVolumeDown : AudioCommandVolumeUp, 0);
                }
                break;
            }
            case MenuScreen.ControllerSetup:
                HandleControllerSetupKey(key);
                break;
            case MenuScreen.Save:
                HandleSaveInput(key);
                break;
            case MenuScreen.Password:
            {
                // Mode 0 merges both pads into player 0 (gUpdateAndDrawFrontEndMenu.c:210-232).
                if (pa.GetMenuByte(pa.ActiveMenu + 5) == 0)
                    key = key switch { KeyW => KeyUp, KeyS => KeyDown, KeyA => KeyLeft, KeyD => KeyRight, KeyH => KeyEnter, _ => key };
                int action = key switch
                {
                    KeyRight => 1, KeyLeft => 2, KeyEnter or KeyKpEnter or KeySpace => 3, KeyUp => 4, KeyDown => 5, _ => 0,
                };
                if (key == KeyEscape)
                {
                    // D_800A35F8 has no cancel callback (gUpdateAndDrawFrontEndMenu.c:267-274).
                    pa.Panels.Pop();
                    MenuSoundTriggered?.Invoke(MenuSoundBack);
                    Screen = MenuScreen.Hub;
                }
                else if (action != 0)
                {
                    // The dispatcher plays 0x48 before the item handler on accept (:236-242).
                    if (action == 3) MenuSoundTriggered?.Invoke(MenuSoundConfirm);
                    int before = pa.Sounds.Count;
                    pa.ActivePlayer = 0;
                    pa.HandlePasswordScreenInput(action);
                    for (int i = before; i < pa.Sounds.Count; i++) MenuSoundTriggered?.Invoke((byte)pa.Sounds[i]);
                    if (pa.ActiveMenu != PrecinctAssaultMenus.Password) Screen = MenuScreen.Hub;
                }
                break;
            }
            case MenuScreen.Loadout:
                if (pa.Session.Players == 2 && HandleCompetitiveLoadoutKey(key)) break;
                if (back) { MenuSoundTriggered?.Invoke(MenuSoundBack); LastLoadErrorPath = null; pa.Panels.Pop(); Screen = MenuScreen.Hub; pa.ActivePlayer = 0; Selected = 0; HubRow = 0; }
                else if (vertical != 0) { LastLoadErrorPath = null; Selected = (Selected + vertical + 4) % 4; MenuSoundTriggered?.Invoke(MenuSoundMove); }
                else if (horizontal != 0 && Selected > 0)
                {
                    LastLoadErrorPath = null;
                    int col = Selected - 1; var c = pa.LoadoutTable[col];
                    int value = pa.LoadoutSelection[col, 0] + horizontal;
                    if (value < c.Min) value = c.Count - 1; else if (value >= c.Count) value = c.Min;
                    pa.LoadoutSelection[col, 0] = (sbyte)value;
                    MenuSoundTriggered?.Invoke(MenuSoundMove);
                }
                else if (accept && Selected == 0)
                {
                    pa.FinalizeMissionLoadout(3, 0);
                    if (pa.ScreenState == 5) StartScene(key);
                    if (Screen == MenuScreen.Scene) SceneStartSoundTriggered?.Invoke(MenuSoundConfirm);
                    else MenuSoundTriggered?.Invoke(MenuSoundConfirm);
                }
                break;
            case MenuScreen.Scene:
                if (back)
                {
                    LeaveScene();
                    MenuSoundTriggered?.Invoke(MenuSoundBack);
                }
                else if (Preview != null)
                {
                    if (horizontal != 0) Preview.Select(horizontal);
                    else if (accept) Preview.Fire();
                    else if (vertical != 0) Preview.CycleWeapon(vertical);
                }
                else if (_enableLevelMovement && Level != null)
                {
                    if (SceneButton(key) != PadButtons.None || SceneButton2(key) != PadButtons.None) _heldKeys.Add(key);
                }
                break;
            case MenuScreen.Results:
                if (accept || back)
                {
                    FinishResults(key);
                    _suppressedUntilRelease.Add(key);
                    MenuSoundTriggered?.Invoke(back ? MenuSoundBack : MenuSoundConfirm);
                }
                break;
        }
    }

    /// <summary>
    /// One key on D_800A3748. Its mode byte lets only the pad that opened it act; accept applies the
    /// staged preset (gHandleControllerSetupAction.c:53-56) and pops, because the item's next panel is
    /// -1 (0x8009BA24, gUpdateAndDrawFrontEndMenu.c:236-246). Escape is every pad's back key here.
    /// </summary>
    private void HandleControllerSetupKey(uint key)
    {
        int pad = key is KeyW or KeyA or KeyS or KeyD or KeyH ? 1 : 0;
        int action = key switch
        {
            KeyRight or KeyD => 1,
            KeyLeft or KeyA => 2,
            KeyEnter or KeyKpEnter or KeySpace or KeyH => 3,
            KeyUp or KeyW => 4,
            KeyDown or KeyS => 5,
            _ => 0,
        };
        bool leave = key == KeyEscape;
        if (leave) MenuSoundTriggered?.Invoke(MenuSoundBack);
        else if (action != 0 && pad == ControllerSetup.Slot)
        {
            if (action == 3) MenuSoundTriggered?.Invoke(MenuSoundConfirm);
            int sound = ControllerSetup.HandleAction(action, pad, ApplyControllerPreset);
            if (sound != 0) MenuSoundTriggered?.Invoke((byte)sound);
            leave = action == 3;
        }
        if (!leave) return;
        FrontEnd.Panels.Pop();
        Screen = MenuScreen.Audio;
    }

    private void ResetSetupFocus()
    {
        // The retail table has P1 Ready at item 1 and P2 Ready at item 4
        // (asm/us/main.s:162737-162795); gSelectEnabledMenuItem chooses each group.
        FrontEnd.SetMenuByte(FrontEnd.ActiveMenu, 1);
        FrontEnd.SetMenuByte(FrontEnd.ActiveMenu + 1, 4);
    }

    private bool HandleCompetitiveSetupKey(uint key)
    {
        var pa = FrontEnd;
        int player = key is KeyW or KeyA or KeyS or KeyD or KeyH ? 1 : 0;
        int vertical = player == 1 ? (key == KeyW ? -1 : key == KeyS ? 1 : 0)
                                   : (key == KeyUp ? -1 : key == KeyDown ? 1 : 0);
        int horizontal = player == 1 ? (key == KeyA ? -1 : key == KeyD ? 1 : 0)
                                     : (key == KeyLeft ? -1 : key == KeyRight ? 1 : 0);
        bool accept = player == 1 ? key == KeyH : key is KeyEnter or KeyKpEnter or KeySpace;
        if (key == KeyEscape) return false;
        int row = player == 0 ? Selected : _secondSelected;
        pa.ActivePlayer = player;
        int readyItem = player == 0 ? 1 : 4;
        if (accept)
        {
            // gUpdateAndDrawFrontEndMenu.c:241 dispatches action 3 to the selected item's handler.
            if (row == 0)
            {
                MenuSoundTriggered?.Invoke(MenuSoundConfirm);
                int before = pa.PushedMenus.Count;
                pa.HandlePlayerJoinSelection(3, readyItem);
                if (pa.PushedMenus.Count > before)
                {
                    pa.ActiveMenu = pa.PushedMenus[^1];
                    pa.MenuDepth[0] = 0; pa.ActivePlayer = 0; Screen = MenuScreen.Hub; Selected = 0; HubRow = 0;
                }
                else pa.HandlePlayerJoinSelection(0, readyItem);
            }
            else if (row == 1)
            {
                MenuSoundTriggered?.Invoke(MenuSoundConfirm);
                HandleNameEntryAction(3, player);
            }
        }
        else if (vertical != 0)
        {
            // :279/:290 gate the selection move on the player's own edit flag; :285/:296 still
            // dispatch actions 4/5 to the selected item's handler, which gates itself.
            if (pa.MenuDepth[player] == 0)
            {
                row = (row + vertical + 3) % 3;
                if (player == 0) Selected = row; else _secondSelected = row;
                pa.SetMenuByte(pa.ActiveMenu + (uint)player, (byte)(readyItem + row));
                // gUpdateAndDrawFrontEndMenu.c:308-365 invokes the Ready item's draw callback.
                pa.HandlePlayerJoinSelection(0, readyItem);
                MenuSoundTriggered?.Invoke(MenuSoundMove);
            }
            if (row == 1) HandleNameEntryAction(vertical < 0 ? 4 : 5, player);
        }
        else if (horizontal != 0)
        {
            // :300/:304 dispatch actions 2/1 to the selected item's handler.
            if (row == 1) HandleNameEntryAction(horizontal < 0 ? 2 : 1, player);
            else if (row == 2)
            {
                if (player == 0) pa.PlayerSelection = (pa.PlayerSelection + (horizontal > 0 ? -1 : 1) + 3) % 3;
                else pa.PlayerSelection2 = (pa.PlayerSelection2 + (horizontal > 0 ? -1 : 1) + 3) % 3;
                MenuSoundTriggered?.Invoke(MenuSoundChange);
            }
        }
        else if (player == 0 && row == 1 && pa.MenuDepth[0] != 0 && key == KeyBackspace) DeleteNameCharacter(0);
        else if (player == 0 && row == 1 && pa.MenuDepth[0] != 0 && key is >= 10 and <= 61)
        {
            char ch = KeyName(key);
            if (ch != '\0') TypeNameCharacter(0, ch);
        }
        return true;
    }

    /// <summary>
    /// Dispatches one action to the name-entry widget (func_8007ABBC gHandleNameEntryGrid, ported
    /// as PrecinctAssaultFrontEnd.HandleNameEntryGrid) and raises the menu sounds it played
    /// (func_80046C84 ids 0x46/0x47, recorded in FrontEnd.Sounds at gHandleNameEntryGrid.c:109,
    /// :123, :140, :150) for the host.
    /// </summary>
    private void HandleNameEntryAction(int action, int player)
    {
        var pa = FrontEnd;
        int before = pa.Sounds.Count;
        pa.HandleNameEntryGrid(action, player);
        for (int i = before; i < pa.Sounds.Count; i++) MenuSoundTriggered?.Invoke((byte)pa.Sounds[i]);
    }

    /// <summary>
    /// Host keyboard entry inside the retail edit session (retail has no keyboard): retail edits
    /// the eight glyph cells of D_800A3928 + player * 8 (gHandleNameEntryGrid.c:97,102), so a ninth
    /// character has no cell and characters outside the 64-entry table (gInitNameEntryAlphabet.c:34-35)
    /// are not stored. The cells reach the name table only when the session commits (action 3,
    /// gHandleNameEntryGrid.c:97), so typing here never writes D_800A6FE0 directly.
    /// </summary>
    private void TypeNameCharacter(int player, char ch)
    {
        var cells = FrontEnd.NameEntryCells.AsSpan(player * NameEntryGlyphs.CellCount, NameEntryGlyphs.CellCount);
        int cell = NameEntryGlyphs.UsedCells(cells, NameEntryGlyphs.Alphabet);
        int glyph = NameEntryGlyphs.IndexOfGlyph((byte)ch, NameEntryGlyphs.Alphabet);
        if (cell >= cells.Length || glyph < 0) return;
        cells[cell] = (byte)glyph;
    }

    /// <summary>Backspace clears the last written cell; the commit decode then drops its padding
    /// (gDecodeGlyphsToName.c:34-46).</summary>
    private void DeleteNameCharacter(int player)
    {
        var cells = FrontEnd.NameEntryCells.AsSpan(player * NameEntryGlyphs.CellCount, NameEntryGlyphs.CellCount);
        int cell = NameEntryGlyphs.UsedCells(cells, NameEntryGlyphs.Alphabet);
        if (cell == 0) return;
        cells[cell - 1] = (byte)NameEntryGlyphs.IndexOfGlyph(0x20, NameEntryGlyphs.Alphabet);
    }

    /// <summary>
    /// The open name grid of gHandleNameEntryGrid.c:153-206 as the text panel prints it: the eight
    /// glyph cells of D_800A3928 + player * 8 with the cursor cell (D_8009F8F8 + player) framed in
    /// brackets - retail draws that cell as a gouraud box with its glyph in colour 8 and the other
    /// cells in colour 15 (:175-196).
    /// </summary>
    private string NameGridText(int player)
    {
        var pa = FrontEnd;
        var cells = pa.NameEntryCells.AsSpan(player * NameEntryGlyphs.CellCount, NameEntryGlyphs.CellCount);
        var alphabet = NameEntryGlyphs.Alphabet;
        Span<char> chars = stackalloc char[cells.Length * 3];
        int n = 0;
        for (int i = 0; i < cells.Length; i++)
        {
            if (i == pa.NameEntryCursor[player]) chars[n++] = '[';
            chars[n++] = (char)alphabet[cells[i]];
            if (i == pa.NameEntryCursor[player]) chars[n++] = ']';
        }
        return new string(chars[..n]);
    }

    private void ResetLoadoutFocus()
    {
        // asm/us/main.s:162465-162535: P1 Ready is item 0, P2 Ready item 4.
        FrontEnd.SetMenuByte(FrontEnd.ActiveMenu, 0);
        FrontEnd.SetMenuByte(FrontEnd.ActiveMenu + 1, 4);
    }

    /// <summary>
    /// gActivateMenuPanel(loadout descriptor, 1) of gHandleProfileListItem.c:184-188 and of
    /// gUpdateAndDrawFrontEndMenu.c:384-400, followed by the screen init gInitSelectionIndices
    /// (func_8007D408) gSetupFrontEndMenus installs on that descriptor.
    /// </summary>
    private void EnterLoadout(uint menu)
    {
        var pa = FrontEnd;
        pa.ActiveMenu = menu; pa.MenuDepth[0] = 0;
        // gSetupFrontEndMenus.c:225-231 registers the 2P loadout descriptor with item mode 2.
        if (menu == PrecinctAssaultMenus.Loadout2P) pa.SetMenuByte(menu + 5, 2);
        pa.DeferredTransition = 0; pa.InitSelectionIndices(); Screen = MenuScreen.Loadout; Selected = _secondSelected = 0;
        if (menu == PrecinctAssaultMenus.Loadout2P) ResetLoadoutFocus();
    }

    /// <summary>
    /// gUpdateAndDrawFrontEndMenu.c:376-382: while a deferred transition is pending, the captured movie
    /// is played through gPlayMovieClip(gPendingRowCapture, 1) before the transition switch. The capture
    /// itself is only ever set once per latch (gSelectCrimeWar2P.c:61-65, gHandleProfileListItem.c:189-194),
    /// so re-entry into the same screen plays nothing. A name the disc does not carry is skipped the way
    /// gPlayVideoFile.c:149-153 returns 0 for it.
    /// </summary>
    private void PlayPendingMovie(PrecinctAssaultFrontEnd pa)
    {
        if (pa.PendingMovie is not { } name) return;
        FrontEndMoviePlay? play = PlayMovieClip(name, FrontEndMovie.SmallLayout);
        if (play == null) return; // no movie player: the helper already reported the request
        if (play.Path == null) _out.WriteLine($"Movie missing from the disc: {name}");
        else _out.WriteLine($"Movie {name}: {play.Result!.FramesPresented} frames");
    }

    /// <summary>
    /// One gPlayMovieClip call (func_80082DDC) with the guards of gPlayMovieClip.c:44-59: the frame
    /// counter is saved and audio playback disabled before the draw (:44-45), then re-enabled (:57),
    /// the composed-slice cache dropped (:58) and the idle deadline extended by the ticks the
    /// playback waited through (:59), in that order. A host without a movie player only reports the
    /// request and runs no guards. The draw's layer open clears D_8009F4E0 (gOpenVideoLayer.c:100)
    /// and the demux sets it again when the watched Cross bit is newly pressed at video chunk 4 or
    /// later (gMovieStreamDemux.c:107-110), which is what <see cref="MovieAbortFlag"/> models.
    /// </summary>
    private FrontEndMoviePlay? PlayMovieClip(string name, int layout)
    {
        if (FrontEndMovies == null)
        {
            _out.WriteLine($"Movie not yet played: {name}");
            return null;
        }

        // gPlayMovieClip.c:44-45: save D_8009FA2C and disable audio playback before the draw.
        int start = FrameTickCounter;
        SetAudioPlaybackEnabled(false);
        MovieAbortFlag = false; // gOpenVideoLayer.c:100 clears D_8009F4E0 at the draw's layer open
        FrontEndMoviePlay play = FrontEndMovies.Play(name, layout);
        // gMovieStreamDemux.c:107-110: the demux sets the flag on the aborting Cross press. The
        // port's demux result covers both watched bits (Cross | Start), but the host's skip poll
        // only ever reports the Cross word (BootMovieSequence.SkipPadWord), so the result matches
        // the retail flag on the production path.
        if (play.Result?.Result == WveDemuxResult.Aborted) MovieAbortFlag = true;
        // gPlayMovieClip.c:57-59: re-enable audio playback, drop the composed-slice cache and extend
        // the idle deadline by the elapsed frame ticks, in that order.
        SetAudioPlaybackEnabled(true);
        OverlayDelay = -1;
        IdleDeadline += FrameTickCounter - start;
        return play;
    }

    /// <summary>D_80011E60: the credits movie both mission-movie loops play after their list when
    /// nothing aborted (gPlayCrimeWarMissionMovies.c:54-55, gPlayPrecinctMissionMovies.c:51-52).</summary>
    public const string CreditsMovieName = "credits.wve";

    /// <summary>
    /// D_8009F4E0 (gMovieAbortFlag): cleared at each clip's layer open (gOpenVideoLayer.c:100) and
    /// set by the demux on the aborting Cross press (gMovieStreamDemux.c:107-110). The mission-movie
    /// loops read it after every clip (gPlayCrimeWarMissionMovies.c:48,
    /// gPlayPrecinctMissionMovies.c:45) and before the credits movie (:54, :51).
    /// </summary>
    public bool MovieAbortFlag { get; private set; }

    /// <summary>
    /// func_80079FE0 (gPlayCrimeWarMissionMovies.c:37-58), the retail main-menu item table's entry 2
    /// handler (D_8009BBF8, "CASE REVIEWS"): action 3 walks the eight entries of D_8009B724, plays
    /// each record's nonzero +0x08 reel movie through gPlayMovieClip with layout 2 (:45-47), returns
    /// early when D_8009F4E0 is set (:48-50) and plays the D_80011E60 credits movie with layout 0
    /// when nothing aborted (:54-55).
    /// </summary>
    public void PlayCrimeWarMissionMovies(int action)
    {
        if (action != 3) return;
        PlayMissionMovieList(PrecinctAssaultData.CrimeWarMissionList);
    }

    /// <summary>
    /// func_8007A0A4 (gPlayPrecinctMissionMovies.c:34-55), the main-menu item table's entry 5 handler
    /// (D_8009BBF8, "VICTORY PARADES"): the same loop over the five entries of D_8009B72C.
    /// </summary>
    public void PlayPrecinctMissionMovies(int action)
    {
        if (action != 3) return;
        PlayMissionMovieList(PrecinctAssaultData.PrecinctAssaultMissionList);
    }

    /// <summary>The shared loop of func_80079FE0/func_8007A0A4 over one fixed mission-list table.</summary>
    private void PlayMissionMovieList(sbyte[] list)
    {
        foreach (sbyte record in list)
        {
            // gWideTextTable[table[i]].unk08: the record's +0x08 reel-movie pointer; 0 means no clip.
            string? movie = PrecinctAssaultData.MissionRecords[record].ReelMovie;
            if (movie == null) continue;
            PlayMovieClip(movie, 2);
            if (MovieAbortFlag) return;
        }
        if (!MovieAbortFlag) PlayMovieClip(CreditsMovieName, 0);
    }

    /// <summary>
    /// func_80047690 (gSetAudioPlaybackEnabled.c:31-39) as gPlayMovieClip.c:45,57 calls it: disable
    /// halts every front-end voice (gSoundHaltAllVoices(0), ported as the attached mixer's StopAll)
    /// and raises <see cref="AudioPlaybackEnabledChanged"/> so the host stops its music stream;
    /// enable only restarts the stream (gStartVagmAudioStream(1)) - retail does not revive the
    /// halted effect voices.
    /// </summary>
    private void SetAudioPlaybackEnabled(bool enabled)
    {
        AudioPlaybackEnabled = enabled;
        if (FrontEndMixer is { } mixer)
        {
            if (enabled) EnableStreamPlayback(mixer);
            else mixer.SetAudioPlaybackEnabled(false);
        }
        AudioPlaybackEnabledChanged?.Invoke(enabled);
    }

    private bool HandleCompetitiveLoadoutKey(uint key)
    {
        if (key == KeyEscape) return false;
        var pa = FrontEnd;
        int player = key is KeyW or KeyA or KeyS or KeyD or KeyH ? 1 : 0;
        int vertical = player == 1 ? (key == KeyW ? -1 : key == KeyS ? 1 : 0)
                                   : (key == KeyUp ? -1 : key == KeyDown ? 1 : 0);
        int horizontal = player == 1 ? (key == KeyA ? -1 : key == KeyD ? 1 : 0)
                                     : (key == KeyLeft ? -1 : key == KeyRight ? 1 : 0);
        bool accept = player == 1 ? key == KeyH : key is KeyEnter or KeyKpEnter or KeySpace;
        int row = player == 0 ? Selected : _secondSelected;
        int readyItem = player * 4;
        pa.ActivePlayer = player;
        if (vertical != 0)
        {
            LastLoadErrorPath = null;
            row = (row + vertical + 4) % 4;
            if (player == 0) Selected = row; else _secondSelected = row;
            pa.SetMenuByte(pa.ActiveMenu + (uint)player, (byte)(readyItem + row));
            // gFinalizeMissionLoadout.c:92-110 runs on the Ready item's draw callback.
            pa.FinalizeMissionLoadout(0, readyItem);
            MenuSoundTriggered?.Invoke(MenuSoundMove);
        }
        else if (horizontal != 0 && row > 0)
        {
            LastLoadErrorPath = null;
            int col = row - 1; var c = pa.LoadoutTable[col];
            int value = pa.LoadoutSelection[col, player] + horizontal;
            if (value < c.Min) value = c.Count - 1; else if (value >= c.Count) value = c.Min;
            pa.LoadoutSelection[col, player] = (sbyte)value;
            MenuSoundTriggered?.Invoke(MenuSoundMove);
        }
        else if (accept && row == 0)
        {
            // gFinalizeMissionLoadout.c:56-90 commits and transitions only when both are ready.
            pa.FinalizeMissionLoadout(3, readyItem);
            if (pa.ScreenState == 5) StartScene(key);
            else pa.FinalizeMissionLoadout(0, readyItem);
            if (Screen == MenuScreen.Scene) SceneStartSoundTriggered?.Invoke(MenuSoundConfirm);
            else MenuSoundTriggered?.Invoke(MenuSoundConfirm);
        }
        return true;
    }

    /// <summary>
    /// gInitOptionsScreen (func_8007D18C, gInitOptionsScreen.c:52-82): snapshots the three volume words,
    /// clears the preview handle and primes the track id with 0x47. The sound-mode snapshot, the toggle
    /// label and the menu flag byte belong to the rows this host does not port.
    /// </summary>
    private void EnterAudioPanel()
    {
        AudioEntryVolumes = (VolumeWord(1), VolumeWord(2), VolumeWord(3));
        _previewVoice = null;      // :63 - the C clears the word without stopping the voice
        PreviewTrack = 0x47;       // :64
        AudioStoredValue = 0;      // :66
        // :67-69: argument 0 starts the stream even with the VAGM word at 0, so row 2 is audible once
        // the player raises it.
        if (FrontEndMixer is { VagmStreamActive: false } mixer) _moduleStream.Start(mixer, 0);
        AudioMenuState = 0;        // gInitMenuDescriptor.c:61
        AudioRow = 1;
    }

    /// <summary>
    /// The accepted exit of the audio panel: gExitOptionsRestoreSound stops the preview voice
    /// (gExitOptionsRestoreSound.c:53-56), leaves the three words as the player set them and stops the
    /// VAGM stream when its word is 0 (:57-61). The restore branch at :47-52 belongs to the cancel path,
    /// which this host does not port.
    /// </summary>
    private void LeaveAudioPanel()
    {
        StopPreviewVoice();
        if (FrontEndMixer is { VagmVolumeSetting: 0, VagmStreamActive: true } mixer) mixer.ShutdownVagmAudioStream(0);
    }

    /// <summary>
    /// gHandleMusicPreviewMenu (func_8007CACC, gHandleMusicPreviewMenu.c:77-160): the audio panel's
    /// update callback. The body runs only in state 0, or state 1 with a zero arg1 (:86). The left bit
    /// is tested first, so a frame with both bits steps the selected word down only (:92-116); the mode
    /// switch then maps row 1 to preview track 0x4A, row 3 to 0x4B and every other row to a stop
    /// (:117-158). The volume step happens before the preview branch, so a start or remix uses the new
    /// word.
    /// </summary>
    /// <param name="flags">Command bits: <see cref="AudioCommandStore"/>,
    /// <see cref="AudioCommandVolumeDown"/>, <see cref="AudioCommandVolumeUp"/>.</param>
    /// <param name="arg1">Value stored under the store bit; also the state-1 gate operand.</param>
    /// <returns>The flags argument, unmodified.</returns>
    public int HandleAudioPanelInput(int flags, int arg1)
    {
        if ((flags & AudioCommandStore) != 0) AudioStoredValue = arg1;   // :83-85
        if (AudioMenuState != 0 && !(AudioMenuState == 1 && arg1 == 0)) return flags;
        int mode = AudioRow == 1 ? 1 : AudioRow == 3 ? 2 : 0;            // :87-91
        if ((flags & AudioCommandVolumeDown) != 0) StepSelectedWord(-1);
        else if ((flags & AudioCommandVolumeUp) != 0) StepSelectedWord(+1);
        if (mode == 1) UpdatePreviewVoice(1, 0x4a);
        else if (mode == 2) UpdatePreviewVoice(3, 0x4b);
        else StopPreviewVoice();
        return flags;
    }

    /// <summary>The three-way volume switch of gHandleMusicPreviewMenu.c:93-103 (down) and :105-115
    /// (up): only the selected row's word moves, and its setter clamps it to 0..0x7F.</summary>
    private void StepSelectedWord(int step)
    {
        switch (AudioRow)
        {
            case 1: SetVolumeWord(1, VolumeWord(1) + step); break;
            case 2: SetVolumeWord(2, VolumeWord(2) + step); break;
            case 3: SetVolumeWord(3, VolumeWord(3) + step); break;
        }
    }

    /// <summary>
    /// The preview branch of one volume row. A voice started for the other track is stopped first
    /// (gHandleMusicPreviewMenu.c:118-122,136-140); a missing voice is allocated with
    /// func_80046A58(volume, 10, 0, track) and started with func_80046E88, which records the track
    /// (:124-132,142-150). A refused allocation returns with no handle and no track change. An existing
    /// voice of this track is remixed in place with func_80047800 (:134,152).
    /// </summary>
    private void UpdatePreviewVoice(int row, byte track)
    {
        var mixer = FrontEndMixer;
        if (mixer is null) return;
        if (_previewVoice is not null && PreviewTrack != track)
        {
            mixer.StopVoiceHandle(_previewVoice);
            _previewVoice = null;
        }
        if (_previewVoice is null)
        {
            _previewVoice = mixer.AllocVoiceForSoundId(VolumeWord(row), PreviewPriorityShift, 0, track);
            if (_previewVoice is null) return;
            mixer.PlaySoundIdOnVoice(_previewVoice, track);
            PreviewTrack = track;
            return;
        }
        mixer.UpdateVoiceMix(_previewVoice, VolumeWord(row));
    }

    /// <summary>gHandleMusicPreviewMenu.c:153-158: any other row stops the preview voice.</summary>
    private void StopPreviewVoice()
    {
        if (_previewVoice is null) return;
        FrontEndMixer?.StopVoiceHandle(_previewVoice);
        _previewVoice = null;
    }

    /// <summary>
    /// Leaves the results panel the way the module ends: gFinishScreenModule state 9 maps the two result
    /// words to the next screen state (gFinishScreenModule.c:115-121), the session block - and with it the
    /// round word +0x4C the first results draw advanced (gDrawPlayerResultsScreen.c:111-117) - survives the
    /// module, and gGameMain overrides the state to the front end once a 1P Precinct Assault run reached
    /// round word 10 (gGameMain.c:274-276). State 1 runs the same mission module again
    /// (gGameMain.c:280-298 -> :263), i.e. the next round loads with the advanced word; every other state
    /// returns to the front end.
    /// </summary>
    private void FinishResults(uint key)
    {
        if (Screen != MenuScreen.Results || Level is not { } level)
        {
            LeaveScene();
            return;
        }
        int next = level.FinishScreenNextState ?? PrecinctAssaultRoundLoop.FrontEnd;
        FrontEnd.Session.LevelRow = level.SessionRoundWord;
        next = PrecinctAssaultRoundLoop.ApplyRoundLimit(next, FrontEnd.Session);
        if (next != PrecinctAssaultRoundLoop.ReloadMission)
        {
            LeaveScene();
            return;
        }
        // The next round: the mission module runs again without the front end in between.
        ClearHeldKeys();
        _suppressedUntilRelease.Clear();
        LastLoadErrorPath = null;
        Preview = null;
        Level = null;
        Camera = Camera with { PresetState = 0 };
        SecondCamera = SecondCamera with { PresetState = 0 };
        StartScene(key);
    }

    internal void LeaveScene()
    {
        if (Screen is not (MenuScreen.Scene or MenuScreen.Results)) return;
        ClearHeldKeys();
        _suppressedUntilRelease.Clear();
        LastLoadErrorPath = null;
        Screen = MenuScreen.Hub;
        FrontEnd.ScreenState = 0;
        // The front end is set up again after a module, and gSetupFrontEndMenus ends with
        // gResumeFrontEndForReturnMode (gSetupFrontEndMenus.c:276): a Crime War session advances its
        // progress window there (gResumeFrontEndForReturnMode.c:65-83) and both return modes 1 and 2
        // route the mode menu (gResumeFrontEndForReturnMode.c:82,109).
        FrontEnd.ResumeFrontEndForReturnMode();
        Selected = _secondSelected = 0;
        HubRow = FrontEnd.GetMenuByte(FrontEnd.ActiveMenu);
        Preview = null;
        Level = null;
        Camera = Camera with { PresetState = 0 };
        SecondCamera = SecondCamera with { PresetState = 0 };
        SceneLeft?.Invoke();
    }

    /// <summary>
    /// Path of the selected module: func_800833A8 (gResolveModulePrefix) compares the name against the
    /// five D_8009C1CC entries and picks the "PA\" prefix for them and "CW\" for every other module, and
    /// func_80024E3C builds the load path as "%s%s" (gStartModuleByName.c:59-66) after gGameMain appended
    /// ".mis" to the name buffer (gGameMain.c:150-152). So a Crime War mission - the eight names of
    /// D_8009B724 - loads from the front-end archive's own "CW" directory, not from the "PA" one the
    /// Precinct Assault maps live in.
    /// </summary>
    private string MissionPath()
    {
        string module = FrontEnd.ModuleName;
        string dir = ModulePath.Prefix(module + ".mis") == ModulePath.PrecinctAssaultPrefix ? _missionDir : _crimeWarDir;
        return Path.Combine(dir, module.ToUpperInvariant() + ".MIS");
    }

    private void StartScene(uint? confirmKey = null)
    {
        LastLoadErrorPath = null;
        string mission = MissionPath();
        try
        {
            if (_kind == SceneKind.Wireframe)
                Preview = new WireframeScene(mission, new ViewerOptions(Assembly: true, Textured: true, AutoFire: false));
            else
            {
                // D_8009F338 is one global across the front-end -> module transition in retail
                // (gGetVoiceVolume.c:26-29 reads it at every gAppendScriptEvent/gQueueScriptEvent),
                // so carry the accepted option word into the scene here, while the front-end mixer
                // is still attached: the host stops and detaches it on SceneEntered (Program.cs),
                // and a mixer-free host keeps the word in this flow's own option storage, which
                // VolumeWord falls back to.
                // The other sound words outlive the transition the same way (AudioSettingWords); the
                // scene hands all of them to the mixer the host attaches.
                var level = new LevelScene(mission, VolumeWord(3))
                {
                    EnableCsacSpawner = _enableLevelMovement,
                    AudioWords = AudioWords,
                };
                LevelCreated?.Invoke(level);
                if (_enableLevelMovement) level.EnableMechMovement();
                if (_enableLevelMovement) level.EnableFiring(FrontEnd.Session);
                // gGameSession +0x0C == 2 (gSelectPrecinctAssault2P): the mission's second player
                // record joins as D_8009FA58[1] and the frames below run the split frame.
                if (_enableLevelMovement && FrontEnd.Session.Players == 2) level.EnableSecondPlayer();
                Level = level;
                Camera = Camera with { PresetState = level.ChaseCamera.State };
                SecondCamera = SecondCamera with { PresetState = level.SecondChaseCamera.State };
                _maxHealth = level.Walker?.Health ?? 0;
                _maxHealthSecond = level.SecondPlayer?.Health ?? 0;
                _pendingWalkerTicks = 0;
                _tickRemainder = 0;
                _radarMapVisible = _startWasDown = false;
                OpenPanelCount = 0;
                PlayerPanelIndex = -1;
                // D_800A8EA4 and the mission's VRAM: what makes the slot sprites real icons instead
                // of solid blocks (func_8006BF44 reads the page word, the sprite samples VRAM).
                Globals = Globals with { EnvMapTexpageWord = level.HudTexpageWord };
                ClearHeldKeys();
                _suppressedUntilRelease.Clear();
                if (confirmKey is uint suppressed) _suppressedUntilRelease.Add(suppressed);
            }
            Screen = MenuScreen.Scene;
            SceneEntered?.Invoke();
            string what = _kind == SceneKind.Wireframe ? "mission preview" : "level";
            _out.WriteLine($"Started {what}: {mission}; loadout {string.Join(", ", FrontEnd.Session.Loadout.Take(3))}");
        }
        catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
        {
            LastLoadErrorPath = Path.GetFullPath(mission);
            _err.WriteLine($"Cannot load mission {mission}: {ex.Message}"); FrontEnd.ScreenState = 0;
        }
    }

    /// <summary>
    /// Backdrop descriptor index (<c>D_8009B32C</c> entry) of a launcher screen, or null when retail
    /// draws no front-end backdrop behind it and the panel keeps the flat fill. The index is the
    /// retail menu descriptor's +3 (unk03) that <c>gActivateMenuPanel.c:82-85</c> copies into
    /// D_8009F875; values from <c>gSetupFrontEndMenus.c</c>: main D_800A3808 unk03 = 1 (:159), 1P
    /// player setup D_800A37A8 unk03 = 1 (:164) and 2P player setup D_800A37D8 unk03 = 3 (:173),
    /// the hub descriptors D_800A3868/D_800A3898/D_800A38C8 unk03 = 1 (:182,190,197), audio options
    /// D_800A3778 unk03 = 1 (:215), controller setup D_800A3748 unk03 = 1 (:207), 1P loadout D_800A3628 unk03 = 2 (:220) and 2P loadout
    /// D_800A3658 unk03 = 4 (:227). The results panel has no front-end descriptor (retail draws it
    /// over the game frame, gDrawPlayerResultsScreen), so it stays flat. MenuScreen.Main is already
    /// wired in the launcher and listed here for completeness. The password panel is not listed: its
    /// init callback picks +3 from the session, which only the live BackdropIndex carries.
    /// </summary>
    public static int? BackdropDescriptorFor(MenuScreen screen, int players) => screen switch
    {
        MenuScreen.Main => FrontEndBackdrop.MainMenuDescriptor,
        MenuScreen.Setup => players == 2 ? 3 : FrontEndBackdrop.MainMenuDescriptor,
        MenuScreen.Hub => FrontEndBackdrop.MainMenuDescriptor,
        MenuScreen.Audio or MenuScreen.ControllerSetup => FrontEndBackdrop.MainMenuDescriptor,
        MenuScreen.Loadout => players == 2 ? 4 : 2,
        _ => null,
    };

    /// <summary>The VRAM pages the last successful slice compose left, keyed by <see cref="OverlayDelay"/>.</summary>
    private FrontEndBackdrop? _composedSlices;

    /// <summary>
    /// func_800826A0's per-frame fragment into gComposeScreenSlices (asm/us/main.s:122589,
    /// 132416-132425) with the D_8009F874 slice cache: the frame loads <see cref="OverlayDelay"/>
    /// and the requested descriptor, and the compositor reads the cache first - a hit
    /// (gComposeScreenSlices.c:64, cur == idx) skips the slice uploads and re-emits the tail sprites
    /// from the pages the previous compose left, a miss uploads the slices and caches the index
    /// (:66). gPlayMovieClip.c:58 resets the word to -1 after every clip, which is what forces the
    /// re-compose on the next frame. Returns the composed picture, or null when the archive cannot
    /// compose it (the caller keeps its flat fill); a failed compose leaves the cache untouched.
    /// </summary>
    public FrontEndBackdrop? ComposeMenuBackdrop(string? misPath, int descriptorIndex)
    {
        if (OverlayDelay == (sbyte)descriptorIndex && _composedSlices != null)
            return _composedSlices; // cache hit: the slices are still in VRAM, no re-upload (:64)
        FrontEndBackdrop? composed = FrontEndBackdrop.TryLoad(misPath, descriptorIndex);
        if (composed != null)
        {
            _composedSlices = composed;
            OverlayDelay = (sbyte)descriptorIndex; // gComposeScreenSlices.c:66 caches the index
        }
        return composed;
    }

    /// <summary>
    /// Panel of the current submenu or match results; null on the main menu and in the scene.
    /// <paramref name="label"/> resolves a front-end text id (FE.MIS Ctrs) with a fallback string.
    /// </summary>
    public MenuPanel? Panel(Func<ushort, string, string> label)
    {
        var pa = FrontEnd;
        switch (Screen)
        {
            case MenuScreen.Setup:
            {
                if (pa.Session.Players == 2)
                {
                    string[] rows = { label(0x10c, "Ready"), label(0x5dc, "Name"), label(0x5e6, "Skill") };
                    var entries = new List<string>();
                    for (int p = 0; p < 2; p++)
                    {
                        int selected = p == 0 ? Selected : _secondSelected;
                        int skillValue = p == 0 ? pa.PlayerSelection : pa.PlayerSelection2;
                        ushort skillId = skillValue == 2 ? (ushort)0x640 : skillValue == 1 ? (ushort)0x64a : (ushort)0x654;
                        for (int i = 0; i < rows.Length; i++)
                        {
                            // gHandleNameEntryGrid.c:153-206: while that player's edit session is
                            // open the widget draws the glyph grid with the framed cursor cell.
                            string value = i == 0 ? (pa.Ready[p] != 0 ? " *" : "")
                                : i == 1 ? $": {(pa.MenuDepth[p] != 0 ? NameGridText(p) : pa.PlayerName(p))}"
                                : $": {label(skillId, "Normal")}";
                            entries.Add($"P{p + 1} {(selected == i ? "> " : "")}{rows[i]}{value}");
                        }
                    }
                    return SetupFrame(new MenuPanel(label(0x438, "Precinct Assault"), entries, -1,
                        "P1: ARROWS/ENTER   P2: WASD/H   ESC: BACK"));
                }
                ushort skill = pa.PlayerSelection == 2 ? (ushort)0x640 : pa.PlayerSelection == 1 ? (ushort)0x64a : (ushort)0x654;
                // gHandleNameEntryGrid.c:153-206: while the edit session is open the widget draws
                // the glyph grid with the framed cursor cell instead of the plain name.
                string name = pa.MenuDepth[0] != 0
                    ? $"{label(0x5dc, "Name")}: {NameGridText(0)}"
                    : $"{label(0x5dc, "Name")}: {pa.PlayerName(0)}";
                return SetupFrame(new MenuPanel(label(0x438, "Precinct Assault"),
                    new[] { label(0x10c, "Ready"), name, $"{label(0x5e6, "Skill")}: {label(skill, "Normal")}" },
                    Selected, "ARROWS: SELECT / CHANGE   ENTER: ACCEPT   ESC: BACK"));
            }
            case MenuScreen.Hub:
            {
                var rows = HubRows;
                if (pa.MenuDepth[0] == 0)
                {
                    // The hub's command rows (D_8009BE28 / D_8009BDB8 / D_8009BD10). Retail draws the
                    // level list beside them, so the zone list stays the body of the panel below.
                    var commands = rows.Select((row, i) => $"{(i == HubRow ? "> " : "")}{label(row.Id, row.Name)}").ToArray();
                    return new MenuPanel(label(rows[HubRow].Id, rows[HubRow].Name), commands, HubRow,
                        HubRow == 0 ? "ENTER: ACTIVATE MAP   ESC: BACK"
                            : HubRow == HubOptionsRow ? "ENTER: OPEN OPTIONS   ESC: BACK"
                            : rows[HubRow].Id == HubSaveRowId ? "ENTER: OPEN MEMORY CARD   ESC: BACK"
                            : rows[HubRow].Id == HubPasswordRowId ? "ENTER: SHOW PASSWORD   ESC: BACK"
                            : "NOT IMPLEMENTED   ESC: BACK");
                }
                // func_8007B460 draws the list body beside the board (gDrawGameHubMenu.c:95-96): the
                // row window is i = D_8009F881 .. (s8)(D_8009F882 - D_8009F881 + 1) - 1
                // (gDrawProfileSlotList.c:131-133,217) and each row is the record
                // D_8009B4E4[D_8009F884[i]] of the *active* list table (:138) whose name text id is
                // the half-word at +0x10 (:154). gSelectCrimeWar2P binds D_8009B724 through
                // func_800776B8, so a Crime War hub lists its own mission names over its progress
                // window instead of the Precinct Assault table D_8009B72C.
                var list = PrecinctAssaultData.MissionList(pa.ListTable);
                int end = pa.ListMax - pa.ListMin + 1;
                var entries = new List<string>();
                for (int i = pa.ListMin; i < end; i++)
                {
                    // A window past the end of the bound list is corrupt front-end state; the port
                    // skips that row instead of naming a record the list never held.
                    if (i < 0 || i >= list.Length) continue;
                    entries.Add(SlotListRow(pa, i, PrecinctAssaultData.MissionRecords[list[i]], label));
                }
                return new MenuPanel(label(rows[0].Id, rows[0].Name), entries, pa.SelectedMission,
                    "ARROWS: CHANGE ZONE   ENTER: ACCEPT   ESC: BACK");
            }
            case MenuScreen.Audio:
            {
                // gDrawOptionsScreen (func_8007CFA0, gDrawOptionsScreen.c:40-58): the 0xFA0 heading over
                // three gauges that read the live getters with the 0x7F limit. Retail draws the gauges
                // unlabelled; the port numbers them by their item index and marks the selected row.
                var entries = new List<string>();
                for (int row = 1; row <= 3; row++)
                    entries.Add($"{(row == AudioRow ? "> " : "")}{row}: {VolumeWord(row)}/127");
                bool controller = AudioRow == AudioControllerRow;
                var panel = new MenuPanel(label(0xfa0, "Volumes"), entries, controller ? -1 : AudioRow - 1,
                    controller ? "ENTER: CONTROLLER SETUP   ESC: BACK" : "ARROWS: SELECT / CHANGE   ESC: BACK");
                if (NewRetailFrame() is not { } frame) return panel;
                ControllerOptionItem.Draw(pa, frame, controller);
                return panel with { TextSprites = frame.Text.Sprites };
            }
            case MenuScreen.ControllerSetup:
            {
                int slot = ControllerSetup.Slot;
                var panel = new MenuPanel(pa.PlayerName(slot),
                    new[] { $"{label(0x12f2, "Configuration")} {ControllerSetup.StagedPreset(slot) + 1}" }, 0,
                    slot == 1 ? "A/D: CHANGE   W/S: VIEW   H: ACCEPT   ESC: BACK"
                        : "ARROWS: CHANGE / VIEW   ENTER: ACCEPT   ESC: BACK");
                if (NewRetailFrame() is not { } frame) return panel;
                ControllerSetup.Draw(pa, frame, DigitalPadType);
                return panel with { RetailFrame = true, Quads = frame.Quads, TextSprites = frame.Text.Sprites };
            }
            case MenuScreen.Save:
            {
                string hint = pa.UiInteractionEnabled == 0 ? ""
                    : Saves.EditingLabel ? "ARROWS: EDIT   ENTER: SAVE   ESC: CANCEL"
                    : pa.UiHold != 0 ? "ARROWS: SELECT   ENTER: ACCEPT   ESC: BACK" : "ESC: BACK";
                var (sprites, quads) = SaveScreenFrame();
                return new MenuPanel("", Array.Empty<string>(), -1, hint)
                {
                    TextSprites = sprites,
                    Quads = quads,
                    QueuedPrompts = Saves.StatusLine.Select((id, line) => (Id: id, Slot: line)).Where(p => p.Id != 0).ToArray(),
                };
            }
            case MenuScreen.Password:
            {
                var (sprites, quads, prompts, paletteEntries) = PasswordScreenFrame();
                return new MenuPanel("", Array.Empty<string>(), -1, "")
                {
                    RetailFrame = true,
                    TextSprites = sprites,
                    Quads = quads,
                    QueuedPrompts = prompts,
                    TextPaletteEntrySets = paletteEntries,
                };
            }
            case MenuScreen.Loadout:
            {
                var entries = new List<string>();
                int players = pa.Session.Players == 2 ? 2 : 1;
                ushort[] captions = { 0x271a, 0x2724, 0x272e };
                for (int player = 0; player < players; player++)
                {
                    int selected = player == 0 ? Selected : _secondSelected;
                    string prefix = players == 2 ? $"P{player + 1} " : "";
                    // gDrawLoadoutScreen.c:79-81 (2P) and :108 (1P) draw the committed name table
                    // D_800A6FE0 with the rows; the panel lists the name first in each player's
                    // block (retail 1P draws it at y 0x3C between the Ready row and the weapons,
                    // :108-113).
                    entries.Add($"{prefix}{pa.PlayerName(player)}");
                    string marker = players == 2 && selected == 0 ? "> " : "";
                    entries.Add($"{prefix}{marker}{label(0x64, "Ready")}{(players == 2 && pa.Ready[player] != 0 ? " *" : "")}");
                    for (int col = 0; col < 3; col++)
                    {
                        var c = pa.LoadoutTable[col];
                        int offset = (int)(c.Items - PrecinctAssaultData.LoadoutRowsAddress) + pa.LoadoutSelection[col, player] * 6;
                        // The 6-byte row record of func_8007D7CC: +2 is the weapon definition id the slot
                        // fires (func_8006AAEC looks it up) and +4 is the text id func_8007D7CC:225 hands
                        // to func_800788F0, the routine that draws the entry's name. The name therefore
                        // comes from +4, never from the definition id.
                        bool valid = offset >= 0 && offset + 6 <= PrecinctAssaultData.LoadoutRows.Length;
                        var row = valid ? PrecinctAssaultData.LoadoutRows.AsSpan(offset, 6) : default;
                        ushort nameId = valid
                            ? System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(row.Slice(4))
                            : (ushort)0;
                        ushort weaponId = valid
                            ? System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(row.Slice(2))
                            : (ushort)0;
                        // A row outside the retail table is corrupt menu state; it must still print
                        // something honest rather than a name that was never in the archive.
                        string name = valid
                            ? label(nameId, $"id 0x{weaponId:X2}")
                            : $"id 0x{weaponId:X2}";
                        marker = players == 2 && selected == col + 1 ? "> " : "";
                        entries.Add($"{prefix}{marker}{label(captions[col], "Weapon")}: {name}");
                    }
                }
                return new MenuPanel(label(0x2710, "Weapons"), entries, players == 2 ? -1 : Selected + 1,
                    players == 2 ? "P1: ARROWS/ENTER   P2: WASD/H   ESC: BACK" : "ARROWS: SELECT / CHANGE   ENTER: START   ESC: BACK");
            }
            case MenuScreen.Results when Level?.MatchResult is MatchOutcome outcome:
            {
                // The retail results table, decoded from the disc's label and stat streams by
                // gDrawResultsTextBlock (func_80027F80) with the live session words: one line per row
                // that has a value on either player side. gGetPlayerResultsStat's player-block ids
                // (values[], the walker/hover time words) are not ported, so those rows are omitted.
                string[] entries = Level.ResultRows
                    .Select(row => $"{row.Label}: {row.Player} - {row.Opponent}")
                    .ToArray();
                return new MenuPanel(outcome == MatchOutcome.Victory ? "Victory" : "Defeat",
                    entries, -1, "ENTER / ESC: RETURN TO MENU")
                {
                    // func_80028164:114 writes the round text through gResultsRoundFormat (%02d,
                    // D_8009F300) into the six-byte prefix of the solo centre header; the snapshot is
                    // taken on the first draw, so reading the panel again reports the same round.
                    Round = Level.ResultRound is int round ? $"Round {round:00}" : null,
                };
            }
            default:
                return null;
        }
    }

    /// <summary>An empty retail frame, or null when the archive has no font bank or text table to draw
    /// it with; the panel then falls back to its host text rows.</summary>
    private FrontEndFrame? NewRetailFrame() =>
        FrontEnd.Panels.Fonts.CurrentFont is null || _frontEndText is null ? null
            : new FrontEndFrame(FrontEnd, LookupTextBytes, InGameHud.TextColour, _atlas);

    /// <summary>The player-setup panel with the packets of its retail draw pass.</summary>
    private MenuPanel SetupFrame(MenuPanel rows)
    {
        if (NewRetailFrame() is not { } frame) return rows;
        PlayerSetupScreen.Draw(FrontEnd, frame, Selected, _secondSelected);
        return rows with { RetailFrame = true, Quads = frame.Quads, TextSprites = frame.Text.Sprites };
    }

    /// <summary>
    /// One row of func_8007B460 (gDrawProfileSlotList.c:112-218) as the text panel prints it. Retail
    /// draws, at the same place, the state marker at (0x97,0xA9), the row name at (0x97,0xB1), the
    /// "%d" level badge at (e->unk1C, e->unk1E) and the bar sprite at (e->unk16, e->unk18). The two
    /// markers and the badge are split-mode fields - :164-166 needs D_8009FA94 +0x5C == 1, :169-181
    /// and :196-213 need +0x5C == 1 and +0x0C == 1 - while the bar of :215 is drawn for every row of
    /// the window. Only the cursor row reaches the marker code: every other row leaves through
    /// :184-187 with colour 0x80. A text row has no sprite position, so the port names the bar's
    /// sprite id and spells the badge out; the free text roles come from the archive like every other
    /// id here, with the draw's own id as the fallback.
    /// </summary>
    private static string SlotListRow(PrecinctAssaultFrontEnd pa, int i, MissionRecord rec,
        Func<ushort, string, string> label)
    {
        byte state = pa.RecordState[rec.Index];
        byte progress = pa.ListProgress;
        ushort nameId = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(rec.Raw.AsSpan(0x10));
        // :140-148: the cursor row needs a zero descriptor byte of the drawing player and a non-zero
        // edit depth; any other row is drawn from the plain path.
        bool cursor = pa.GetMenuByte(pa.ActiveMenu + (uint)pa.ActivePlayer) == 0
            && pa.MenuDepth[pa.ActivePlayer] != 0 && i == pa.SelectedMission;
        bool twoPlayerLayout = pa.Session.Split == 1 && pa.Session.Players == 1;   // :169,196
        string row = (i == pa.SelectedMission ? "> " : "") + label(nameId, rec.Name);
        bool cleared = false;
        if (cursor)
        {
            if (i < progress) cleared = true;                                      // :157-160
            else if (i == 0 && pa.Session.Split == 1 && state != 0xA)              // :161-166
                row += " " + label(0x5226, "id 0x5226");
            if (twoPlayerLayout && state == 0xA) cleared = true;                   // :169-177
            if (cleared) row += " " + label(0xc8a, "id 0xc8a");                    // :179-181
        }
        int bar = RecordHalfWord(rec, i < progress ? 0x12 : 0x14);                 // :190-194
        if (twoPlayerLayout)
        {
            // :196-209: clamp(state + 1, 1, 0xA) rendered through the "%d" format D_8009F484.
            int n = state + 1;
            int level = n >= 1 ? (n < 0xB ? n : 0xA) : 1;
            row += $" level {level}";
            if (state == 0xA) bar = RecordHalfWord(rec, 0x12);                     // :210-212
        }
        return row + $" bar 0x{bar:x2}";                                           // :215
    }

    private static int RecordHalfWord(MissionRecord rec, int offset) =>
        System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(rec.Raw.AsSpan(offset));

    public void HandleKeyRelease(uint key)
    {
        // A release changes the polled pad word too, so it takes the same
        // gUpdateAndDrawFrontEndMenu.c:166 reset as a press.
        if (Screen != MenuScreen.Scene) IdleDeadline = FrameTickCounter + 9000;
        _heldKeys.Remove(key);
        _suppressedUntilRelease.Remove(key);
    }

    public void ClearHeldKeys()
    {
        _heldKeys.Clear();
        // Focus loss can hide a release; keep the start key suppressed until a release is observed.
        Array.Clear(_padWords, 0, _padWords.Length);
    }

    private PadButtons HeldPadButtons()
    {
        PadButtons buttons = PadButtons.None;
        foreach (uint key in _heldKeys) buttons |= SceneButton(key);
        return buttons;
    }

    private PadButtons HeldPadButtons2()
    {
        PadButtons buttons = PadButtons.None;
        foreach (uint key in _heldKeys) buttons |= SceneButton2(key);
        return buttons;
    }

    /// <summary>
    /// True for keys the level scene holds as pad buttons (arrows, Enter/Space/KP_Enter). Escape/Back and
    /// all other keys are not pad buttons; Escape leaves the scene.
    /// </summary>
    internal static bool IsScenePadKey(uint key) =>
        SceneButton(key) != PadButtons.None || SceneButton2(key) != PadButtons.None;

    /// <summary>True for keys that step back or quit (Escape/Back, Q) on menus and leave the level scene.</summary>
    internal static bool IsLeaveKey(uint key) => key == KeyEscape || key == KeyQ;

    /// <summary>The second player's pad buttons of a held key (see the P2 key constants).</summary>
    private static PadButtons SceneButton2(uint key) => key switch
    {
        KeyW => PadButtons.Up,
        KeyS => PadButtons.Down,
        KeyA => PadButtons.Left,
        KeyD => PadButtons.Right,
        KeyG => PadButtons.L1,
        KeyH => PadButtons.R1,
        _ => PadButtons.None,
    };

    private static PadButtons SceneButton(uint key) => key switch
    {
        KeyUp => PadButtons.Up,
        KeyDown => PadButtons.Down,
        KeyLeft => PadButtons.Left,
        KeyRight => PadButtons.Right,
        KeySpace or KeyEnter or KeyKpEnter => PadButtons.Triangle,
        // gWeaponSlotInput fires slot 0 on Square and slot 1 on Cross. The keyboard maps them to the
        // two keys the HUD already uses for actions, so a player can shoot without a pad.
        KeyZ => PadButtons.Square,
        KeyX => PadButtons.Cross,
        // The third slot (49a, the lob) sits on Circle; C is the free key next to Z and X.
        KeyC => PadButtons.Circle,
        // func_80055988 changes the mech's form on the L1 + R1 chord (:177-189). On the keyboard the
        // shoulders are the two shift keys, so the chord is both of them at once.
        KeyLeftShift => PadButtons.L1,
        KeyRightShift => PadButtons.R1,
        // gUpdatePlayerFormAndMotion masks with L2 + R2 too (:266-269); they cancel both strafe
        // bits. Q and E are free next to the movement keys.
        KeyQ => PadButtons.L2,
        KeyEKey => PadButtons.R2,
        // gResetActorAndPlaceView (800573A4.c:238) binds chase-camera preset cycling to translated
        // bit 0x40000 (PadButtons.Select via MechInput.cs:44,97,124).
        KeyTab => PadButtons.Select,
        KeyP => PadButtons.Start,
        _ => PadButtons.None,
    };

    // func_8007BFCC gApplyControllerPreset state: D_8009FA98 (the confirmed preset index per
    // port) and D_800AAC50 (the 14 button masks per port that func_80057864 builds the pad
    // words from). Boot applies preset 0 to both ports (func_80076A2C), which is
    // PadMapping.Default; a confirmed controller-setup selection (gHandleControllerSetupAction.c:50-55)
    // or the saved settings (gApplySavedAudioSettings.c:48-49) replace one port's masks only.
    private readonly int[] _controllerPresetIndex = new int[2];
    private readonly PadMapping[] _controllerMapping = { PadMapping.Default, PadMapping.Default };

    /// <summary>
    /// func_8007BFCC gApplyControllerPreset(port, value): applies one confirmed preset to one
    /// port. The port clamps to 0..1 and the preset to 0..3 (the @leaf 8007BFCC check in
    /// tests/host/leaf_fewmore_a_harness.c:371-390 probes both boundaries); the clamped index
    /// lands in the per-port preset block and only that port's 14 button masks are rewritten
    /// from the preset tables, so the other port keeps its mapping and its index. Preset 0 is
    /// the boot default and equals <see cref="PadMapping.Default"/>. <see cref="ControllerSetup"/> and a
    /// loaded profile are the callers.
    /// </summary>
    public void ApplyControllerPreset(int port, int preset)
    {
        int p = port < 0 ? 0 : port > 1 ? 1 : port;
        int v = preset < 0 ? 0 : preset > 3 ? 3 : preset;
        _controllerPresetIndex[p] = v;
        _controllerMapping[p] = PadMapping.Preset(v);
    }

    /// <summary>D_8009FA98[port]: the confirmed controller preset index of one port.</summary>
    public int ControllerPresetIndex(int port) => _controllerPresetIndex[port];

    /// <summary>D_800AAC50 + port * 56: the button mapping one port's pad word is built with.</summary>
    public PadMapping ControllerMapping(int port) => _controllerMapping[port];

    /// <summary>
    /// D_8009F7C0[port]: the mapped pad word func_80057864 refreshed for one port on the last
    /// advanced frame, before func_800576A8 translates it.
    /// </summary>
    public uint MappedPadWord(int port) => _padWords[port];

    /// <summary>Advances the running scene by elapsed seconds.</summary>
    public void Advance(double seconds) => Advance(seconds, PadButtons.None, AnalogPad.Digital);

    /// <summary>
    /// Advances the running scene by elapsed seconds, merging external hardware pad buttons with
    /// the key-driven pad state and passing <paramref name="externalPad"/> into the PS1 input path.
    /// </summary>
    public void Advance(double seconds, PadButtons externalButtons, AnalogPad externalPad,
        PadButtons externalButtons2 = PadButtons.None, AnalogPad? externalPad2 = null)
    {
        if (Screen != MenuScreen.Scene || !double.IsFinite(seconds) || seconds <= 0) return;
        // gFrameCallback.c:60: the per-vblank callback adds 5 to D_8009FA2C on every frame whatever
        // the screen state, so a scene frame advances the counter like a front-end frame does.
        FrameTickCounter += FrameTickStep;
        Preview?.Advance(seconds);
        if (Level == null || !_enableLevelMovement) return;

        // func_8002703C caps each frame at 0x3C clock ticks; func_800588D4 carries the
        // remainder and passes one locomotion substep per eight ticks to func_800549F0.
        PadButtons buttons = HeldPadButtons() | externalButtons;
        bool startDown = (buttons & PadButtons.Start) != 0;
        // gRunSessionFrame.c:186-211: opening the map and suspending the world are separate.
        if (startDown && !_startWasDown && Globals.ScreenState == 4 && PlayerPanelIndex == -1)
            _radarMapVisible = !_radarMapVisible;
        _startWasDown = startDown;
        bool mapActive = _radarMapVisible && Level.PlayerUnit?.Dead != true;
        if (mapActive && (FrontEnd.Session.Split == 0 || OpenPanelCount != 0)) return;
        // gUpdatePlayerFormAndMotion.c:172-175: an open map consumes the player's controls.
        if (mapActive)
        {
            buttons = PadButtons.None;
            externalPad = AnalogPad.Digital;
        }

        // func_8002703C (gStepGameplayFrameTime.c:67-72) samples the raw gGameClock difference into
        // gFrameTime inside its wait loop, before any smoothing; only gFrameDelta is capped at 0x3C
        // (:93-95). The host's dt is a wall-clock duration, so the fractional part is carried into
        // the next frame instead of being dropped: truncating it every frame made the clock run slow
        // at 144 Hz and stop entirely above 300 Hz. The raw whole-tick difference therefore advances
        // the clock, while the capped delta drives the simulation and the locomotion substeps
        // (gUpdatePlayerEntity.c:238-242: the unkB6 accumulator counts arg1 = gFrameDelta, not the
        // raw diff), so a hitch above 60 ticks keeps its full excess in the clock only.
        _tickRemainder += seconds * RetailClock.TicksPerSecond;
        int rawTicks = (int)_tickRemainder;
        _tickRemainder -= rawTicks;
        int frameTicks = rawTicks > 0x3C ? 0x3C : rawTicks;
        _pendingWalkerTicks += frameTicks;
        // D_8009FAA4 (gFrameTime) is a monotonically growing s32 clock in retail (8002703C.c:15,71).
        // HUD consumers test bit 0x40 (8006BF44.c:79, 8006C080.c:72), bit 0x80 (80047F30.c:194,217,256;
        // 80047BE8.c:18,78-79 via u8 load >= 0x80), and bits 0x180 (8005A9C4.c:125), so do not truncate
        // the clock to 8 bits. The scene's raw-clock channel (gFrameTime readers: the model waves,
        // map-light grid, proximity and pad clocks) receives the same raw diff below.
        int frameTime = unchecked(Globals.FrameTime + rawTicks);
        Globals = Globals with { FrameTime = frameTime };
        int steps = (int)(_pendingWalkerTicks / 8);
        _pendingWalkerTicks -= steps * 8;
        // func_80057864 builds both pad words from the per-port mapping blocks D_800AAC50: port
        // zero drives the gameplay word, port one keeps its own mapping for the second word the
        // single-player translate OR-es in. The confirmed preset of each port (func_8007BFCC) is
        // what the host polls with; boot preset 0 is PadMapping.Default.
        var pad2 = externalPad2 ?? AnalogPad.Digital;
        bool twoPlayers = Level.SecondPlayer is not null;
        // gUpdateMappedPadWords.c:32-33 refreshes both ports whatever the player count, so the second
        // supplied button set is retained in solo too: gTranslatePadButtons.c:101-112 merges its three
        // weapon bits (Square/Cross/Circle) into the one-player translate. Discarding the port-1 word
        // in solo dropped every second-pad action before the translator could merge it.
        MechInput.RefreshPadWords(_padWords, buttons, _controllerMapping[0],
            HeldPadButtons2() | externalButtons2, _controllerMapping[1]);
        int players = twoPlayers ? 2 : 1;
        uint flags = MechInput.TranslatePadButtons(_padWords[0], players, _padWords[1]);
        // gWeaponSlotInput reads the translated word, not the raw buttons: pass the same one the
        // walker just received from func_800576A8.
        Level.HeldButtons = buttons;
        Level.HeldPadWord = flags;
        if (twoPlayers)
        {
            // gRunSessionFrame.c:184-187 decodes both controller words: P2's is the translated word
            // of its own pad (port 1), which the split frame hands to the second player entity. The
            // session frame steps both game records and draws both sub-screens (:216-231 has no
            // +0x5C term, only the pause/map gate :207,211 and the pause sound :327 read it), so
            // every two-player session drives this entry.
            uint secondFlags = MechInput.TranslatePadButtons(_padWords[1], players, 0);
            Level.AdvanceSplitFrame(frameTicks, steps, flags, externalPad, secondFlags, pad2, rawTicks);
        }
        else
        {
            // One solo frame with the retail phase order (800271A4.c:177-217): gFrameDelta stays the
            // frame's own capped clock delta, the substeps only say how much locomotion the frame
            // carries, and the raw diff steps the gFrameTime channel (8002703C.c:71).
            // The scene owns cull, message 6, map zones, deferred updates, spawners and the sweep.
            Level.AdvanceSoloFrame(frameTicks, steps, flags, externalPad, rawTicks);
        }
        Camera = Camera with { PresetState = Level.ChaseCamera.State };
        SecondCamera = SecondCamera with { PresetState = Level.SecondChaseCamera.State };
        // Retail emits each entity's cues inside its own func_800588D4 step, in D_8009FA58 list
        // order: the form-change cue of gUpdatePlayerEntity.c:264 plays before that entity's
        // gWeaponSlotInput (:290) drains its weapon cues (gWeaponSlotUpdate.c:181/:186,
        // gWeaponFireDispatch.c:163). The form-transition mask of func_80055988 (padWord &= 0x54C0000)
        // keeps the Square/Cross/Circle fire bits, so one frame can carry both kinds for the same
        // entity; the host therefore reports P1's form cue, then P1's weapon cues, then P2's form
        // cue, then P2's weapon cues.
        if (Level.FormChanged)
            // func_800588D4 (gUpdatePlayerEntity.c:264) plays 0x15 with the transforming player
            // object as the cue's owner; the split origin mix pans it by that entity's +0xC1 byte
            // (gComputeSpatialSoundAttenuation.c:69-87).
            WeaponSoundTriggered?.Invoke(new WeaponSoundEvent(WeaponSoundKind.OneShot, TransformSoundId, -1, Level.PlayerUnit));
        if (Level.Weapons != null)
        {
            foreach (var ev in Level.Weapons.DrainSoundEvents())
                WeaponSoundTriggered?.Invoke(ev);
        }
        if (Level.SecondFormChanged)
            // The same cue for the second player entity: gRunEntityWorldTick steps every entry of
            // D_8009FA58 in list order, so its own func_800588D4 calls func_80046C84(0x15, object)
            // with P2's object (gUpdatePlayerEntity.c:264). P2's +0xC1 byte is 1, which pans the
            // split origin mix hard right (gComputeSpatialSoundAttenuation.c:69-87).
            WeaponSoundTriggered?.Invoke(new WeaponSoundEvent(WeaponSoundKind.OneShot, TransformSoundId, -1, Level.SecondPlayerUnit));
        // One weapon state block per player entity (gWeaponSlotInput.c:60-64,
        // gWeaponSlotUpdate.c:145): each entity's own gWeaponSlotInput plays its cues inside that
        // entity's step, after its form cue and before the next entity's form cue.
        if (Level.SecondWeapons != null)
        {
            foreach (var ev in Level.SecondWeapons.DrainSoundEvents())
                WeaponSoundTriggered?.Invoke(ev);
        }
        LevelTicksAdvanced?.Invoke(steps * RetailClock.LocomotionTicks);
        if (Level.MatchResult.HasValue)
        {
            _suppressedUntilRelease.UnionWith(_heldKeys);
            ClearHeldKeys();
            Screen = MenuScreen.Results;
            MatchEnded?.Invoke();
        }
    }

    /// <summary>
    /// Advances one front-end frame by the elapsed seconds and raises
    /// <see cref="FrontEndTicksAdvanced"/> with the frame's retail tick delta. Retail's interactive
    /// screen loop (gRunInteractiveScreenLoop, func_80027EE4, gRunInteractiveScreenLoop.c:49-60) runs
    /// gUpdateSoundVoiceAssignments (func_800462D0) every front-end frame before
    /// gUpdateAndDrawFrontEndMenu, so menu voices age and their D_8009F744 priorities decay by the
    /// frame delta (gUpdateSoundVoiceAssignments.c:153-173, :216-225). The delta is carried like
    /// <see cref="Advance"/>'s frame clock and clamped by the mixer (0..0x12C); the scene's own frame
    /// loop runs that update on the level mixer, so a frame of the scene is not a front-end frame.
    /// The audio panel's own update callback (the +0x0C slot gSetupFrontEndMenus.c:213 installs,
    /// gHandleMusicPreviewMenu) runs once per front-end frame as well, with no command bits: a row
    /// change ends or restarts the preview voice on the next frame even without input.
    /// </summary>
    public void AdvanceFrontEnd(double seconds)
    {
        if (Screen == MenuScreen.Scene || !double.IsFinite(seconds) || seconds <= 0) return;
        // gFrameCallback.c:60: D_8009FA2C gains 5 on every frame callback, so each front-end frame
        // advances the counter even when the frame's tick delta rounds down to zero.
        FrameTickCounter = unchecked(FrameTickCounter + FrameTickStep);
        // gFrameCallback.c:57-59: gGameClock gains the same 5 while the front end runs.
        FrontEnd.GameClock = unchecked(FrontEnd.GameClock + FrameTickStep);
        FrontEnd.Panels.PrepareMenuFrame(FrameTickCounter);
        FrontEnd.Panels.SyncFont();
        // gUpdateTitleScreenTimeout (func_800778E4) is the title descriptor D_800A38F8's draw
        // callback (gSetupFrontEndMenus.c), so it runs only while that panel is active; the host
        // boots past the title screen and never activates it.
        if (FrontEnd.ActiveMenu == FrontEndPanelService.TitlePanel)
            FrontEnd.Panels.UpdateTitleTimeout(0, FrameTickCounter);
        if (Screen == MenuScreen.Audio) HandleAudioPanelInput(0, 0);
        if (Screen == MenuScreen.Save) Saves.UpdateDetailScreen(FrameTickCounter);
        // This frame already ran gFrameCallback's +5 above before PrepareMenuFrame/UpdateDetailScreen,
        // so pass invokeSavedVSyncCallback: false to avoid double-ticking when the card lock is held.
        _memoryCard.VBlank(invokeSavedVSyncCallback: false);
        _frontEndTickRemainder += seconds * RetailClock.TicksPerSecond;
        int frameTicks = (int)_frontEndTickRemainder;
        _frontEndTickRemainder -= frameTicks;
        if (frameTicks <= 0) return;
        FrontEndTicksAdvanced?.Invoke(frameTicks);
    }

    /// <summary>
    /// Runs the retail boot profile transfer (<c>gGameMain.c:222-235</c>, <c>asm/us/main.s:119044-119070</c>):
    /// arms the card transfer with no front-end menu active (<c>D_8009F468 == 0</c>), captures the
    /// <c>D_8009FA2C + 0x5DC</c> minimum tick deadline (1500 ticks = 300 vblanks), and pumps
    /// <see cref="MemoryCardManager.VBlank"/> (whose locked <c>gMcWatchdogTick</c> chains to
    /// <c>gFrameCallback</c> for +5 ticks/vblank) and <see cref="ProfileSaveSystem.StepBootProfileTransfer"/>
    /// while <c>FrameTickCounter &lt; deadline || !Saves.IsBootProfileTransferDone</c>, then releases
    /// the card operation (<c>gReleaseProfileCardOperation</c>, <c>func_8007FACC</c>) and restores
    /// front-end menu/UI flags (<c>gSetupFrontEndMenus.c:268-277</c> host approximation).
    /// </summary>
    /// <returns>The number of vblank/transfer steps pumped.</returns>
    public int RunBootProfileTransfer()
    {
        uint savedMenu = FrontEnd.ActiveMenu;
        FrontEnd.ActiveMenu = 0;
        Saves.BeginBootProfileTransfer();
        int deadline = unchecked(FrameTickCounter + BootProfileTransferMinTicks);
        int steps = 0;
        while (FrameTickCounter < deadline || !Saves.IsBootProfileTransferDone)
        {
            _memoryCard.VBlank();
            Saves.StepBootProfileTransfer();
            steps++;
        }
        Saves.ReleaseBootProfileTransfer();
        FrontEnd.ActiveMenu = savedMenu != 0 ? savedMenu : PrecinctAssaultMenus.MainMenu;
        FrontEnd.MenuParent.Remove(PrecinctAssaultMenus.MemoryCardPrompt);
        FrontEnd.UiHold = 1;
        FrontEnd.UiInteractionEnabled = 1;
        return steps;
    }

    /// <summary>
    /// Match state of the running level (<c>D_8009FA94</c>) and the HUD globals (<c>D_8009FA00</c>,
    /// <c>D_8009FA0C</c>, <c>D_8009FAA4</c>). The score block appears only with
    /// <see cref="HudSession.Mode"/> 1: the running level paints it with the live words of
    /// <see cref="LevelScene.ScoreSession"/> laid over this base session.
    /// </summary>
    public HudSession Session { get; set; } = new() { Mode = 0 };

    /// <summary>The globals the HUD gate reads; the frame stamp drives the blink phase.</summary>
    public HudGlobals Globals { get; set; } = new();

    /// <summary>
    /// The player block of the running level. The two gauge words (+0x58/+0x5C) are not filled by the
    /// port yet, so the gauge height is derived from the health fraction instead.
    /// </summary>
    public HudPlayerBlock Player { get; set; } = new() { Value64 = 2 };

    /// <summary>
    /// The HUD game block of player slot <paramref name="side"/> (+0xC1). Retail runs
    /// <c>gDrawInGameHud</c> once per view (<c>gRunSessionFrame.c:250-251,288-289</c>);
    /// <see cref="RenderScene"/> paints slot 1 into the right sub-screen of a split frame.
    /// The gauge animation word +0x64 is the state byte of that player's own gauge record, which
    /// sits at <c>+0x54</c> of its control block with the state at <c>+0x10</c>
    /// (<c>gDrawInGameHud.c:195,199</c> reads <c>player-&gt;value64</c> as the "low on health" flag).
    /// </summary>
    internal HudGameBlock BuildHud(int side = 0)
    {
        var walker = Level?.Walker;
        var second = Level?.SecondPlayer;
        var unit = side == 0 ? Level?.PlayerUnit : Level?.SecondPlayerUnit;
        // The armour gauge reads the entity's +0x1C health word, the one the damage path subtracts
        // (80058210.c:101-102); +0x1E is the fixed fall-damage scale MechWalker:886 multiplies.
        int health = unit?.Health ?? 0;
        int startHealth = side == 0 ? _maxHealth : _maxHealthSecond;
        int max = startHealth > 0 ? startHealth : Math.Max(health, 1);
        // The gauge record scales its value onto 0..0x60: value * (0x600000 / divisor) >> 16. Feeding the
        // health and the reciprocal of max health reproduces the retail height, so the port uses the
        // same two words instead of inventing a third quantity.
        int reciprocal = max > 0 ? 0x600000 / max : 0;

        // object->unkB0 (8005A9C4.c:24,111) is the same 12-bit 0..0xFFF heading updated by
        // gTickOnFootPhysics (800549F0.c:437,460-462) and gTickHoverPhysics (80053A74.c:281,297-299).
        // func_8005A9C4 reads the drawing player's own entity.
        RadarReference? radar = Level is null
            ? null
            : side == 0
                ? new RadarReference(Level.MechWorld.X, Level.MechWorld.Z, unchecked((short)(walker?.Angle ?? 0)))
                : second is { } body ? new RadarReference(body.X, body.Z, unchecked((short)body.Angle)) : null;

        // Retail object->unkAC->unkC1 is a single s8 player-slot field assigned once at spawn
        // (gInitPlayerUnit, 800579D4.c:190) and shared by analog stick/port reads (800538C8.c:56),
        // weapon sound voice slots (80046CF0.c:76), surface/invulnerability checks (80053188.c:160-195,223),
        // HUD layout/scoring (80047F30.c:207,210,214,229), and radar side origin selection
        // (8005A9C4.c:109: side 1 -> 0x780000, otherwise 0x280000). walker.Port models that +0xC1 field.
        int slot = (side == 0 ? walker?.Port : second?.Port) ?? Player.ValueC1;

        // func_8006C080 reads the three slot ids at +0x90 and their counters at +0x84/+0x8A straight
        // out of the player control block, so the bar shows the live loadout of the fire path.
        var slots = side == 0 ? Level?.Weapons?.Slots : Level?.Pickups?.Players.ElementAtOrDefault(1)?.Slots;
        // object->unkAC->unk300 (8005A9C4.c:18): the type-35 marker entity attached to this player's
        // info target, as the marker node func_8005A9C4 walks. Null until the marker's first
        // message 6 attached it (and after its message 5), which leaves the radar without blips.
        var radarMarkers = Level?.RadarMarkerNodeFor(slot);
        var player = Player with
        {
            Value58 = health,
            Value5C = reciprocal,
            Value64 = side == 0
                ? Level?.PlayerGaugeState ?? Player.Value64
                : Level?.SecondPlayerGaugeState ?? Player.Value64,
            ValueC1 = slot,
            RadarMarkers = radarMarkers,
        };
        if (unit is not null)
        {
            var (index, ticks) = Level!.HudLabel(side);
            player = player with { ValueA4 = index, ValueAe = ticks };
        }
        if (slots is not null)
        {
            player = player with
            {
                Value84 = slots.Ammo.ToArray(),
                Value8A = slots.Reserve.ToArray(),
                Value90 = slots.SlotIds.Select(id => (int)id).ToArray(),
            };
        }

        return new HudGameBlock
        {
            Health = health,
            MaxHealth = max,
            Radar = radar,
            Partner = Level?.HudPartner(side),
            RadarFrame = Level?.BuildRadarFrame(slot, _radarMapVisible && unit?.Dead != true),
            Player = player,
        };
    }

    /// <summary>Set from FC_FRAME_LOG: fills the per-section timing fields of the scene render.</summary>
    public static bool Profile;

    /// <summary>Split of the last <see cref="RenderScene"/> call: raster, HUD and window blit (ms).</summary>
    public static double MsLevel, MsHud, MsBlit;

    /// <summary>Allocation of the last <see cref="RenderScene"/> call per section (bytes).</summary>
    public static long BytesLevel, BytesHud, BytesBlit;

    /// <summary>Primitive and cell counters of the last level frame.</summary>
    public static int Packets, Cells;

    /// <summary>Renders the running scene into a BGRX window buffer, scaled by <paramref name="scale"/>.</summary>
    public void RenderScene(byte[] bgrx, int scale)
    {
        if (Preview != null) { Preview.Render(0); Preview.CopyToBgrx(bgrx, scale); }
        else if (Level != null)
        {
            if (!Profile)
            {
                RenderLevelViews();
                PaintLevelHud();
                FrameBlit.RgbToBgrx(Level.Rgb, LevelScene.Width, LevelScene.Height, bgrx, scale);
                return;
            }
            long t = Stopwatch.GetTimestamp();
            long a = GC.GetAllocatedBytesForCurrentThread();
            RenderLevelViews();
            BytesLevel = GC.GetAllocatedBytesForCurrentThread() - a;
            MsLevel = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            Packets = Level.TilePackets;
            Cells = Level.VisibleCells;
            t = Stopwatch.GetTimestamp();
            a = GC.GetAllocatedBytesForCurrentThread();
            PaintLevelHud();
            BytesHud = GC.GetAllocatedBytesForCurrentThread() - a;
            MsHud = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            t = Stopwatch.GetTimestamp();
            a = GC.GetAllocatedBytesForCurrentThread();
            FrameBlit.RgbToBgrx(Level.Rgb, LevelScene.Width, LevelScene.Height, bgrx, scale);
            BytesBlit = GC.GetAllocatedBytesForCurrentThread() - a;
            MsBlit = Stopwatch.GetElapsedTime(t).TotalMilliseconds;
        }
    }

    /// <summary>
    /// The view layout of the frame follows the player count, not the session word: gPlayerCount 2
    /// runs <c>gRunSessionFrame</c> instead of <c>gRunSoloSessionFrame</c>
    /// (<c>gRunGameFrameLoop.c:130-134</c>), and that frame runs both sub-screens unconditionally
    /// (<c>gRunSessionFrame.c:236-313</c>): each one opens a 0xA0-wide draw area on the two-player
    /// geometry of <c>gSetGeomOffsetAndH((gPlayerCount == 1) ? 0xA0 : 0x50, 0x78, 0x200)</c>
    /// (<c>gRunScreenModule.c:80</c>, <c>gSubmitRenderFrame.c:251-290</c>) and
    /// <c>gDrawInGameHud.c:210-211</c> draws the centre divider. <c>gGameSession-&gt;unk5C</c>
    /// (<c>D_8009FA94</c> + 0x5C) is the game-mode word - 0 Crime War (<c>gSelectCrimeWar2P.c:54</c>),
    /// 1 Precinct Assault (<c>gSelectPrecinctAssault1P.c:57</c>, <c>gSelectPrecinctAssault2P.c:52</c>)
    /// and the value <c>gDrawInGameHud.c:213</c> tests for the score block - not a layout flag: the
    /// session frame reads it only to freeze both players together while a map or a panel is open
    /// (<c>gRunSessionFrame.c:207,211</c>) and to pick the pause sound's owner (<c>:327</c>).
    /// </summary>
    private bool SplitView => Level?.SecondPlayer is not null;

    /// <summary>
    /// The region passes of the frame: one view solo, or both sub-screens of the split frame
    /// (gRunSessionFrame.c:236-313) from the same simulation frame.
    /// </summary>
    private void RenderLevelViews() => RenderLevelViews(Level!, Camera, SplitView ? SecondCamera : null);

    /// <summary>Draws the captured views of one level, including both region passes when split.</summary>
    internal static void RenderLevelViews(LevelScene level, LevelCamera first, LevelCamera? second)
    {
        if (second is not null) level.RenderSplit(first, second);
        else level.Render(first);
    }

    /// <summary>
    /// gDrawInGameHud and gEmitHudPanelSprite of each view: the solo HUD and face, or per sub-screen
    /// the HUD of that player's slot and its half of the face through the sub-screen's draw offset
    /// and area (gRunSessionFrame.c:251,274 for sub-screen 0, :289,307 for sub-screen 1).
    /// </summary>
    private void PaintLevelHud() => PaintLevelHud(Level!.Rgb);

    /// <summary>
    /// <see cref="PaintLevelHud()"/> into <paramref name="rgb"/> (320x240, 3 bytes per pixel) instead
    /// of the level's own frame: the GPU front end draws the scene on the GL side and paints the
    /// HUD into separate layers it lays over that frame.
    /// </summary>
    public void PaintLevelHud(byte[] rgb)
    {
        ArgumentNullException.ThrowIfNull(rgb);
        var level = Level ?? throw new InvalidOperationException("No mission is running.");
        if (level.SecondPlayer is null)
        {
            InGameHud.Paint(rgb, BuildHud(), level.ScoreSession(Session),
                level.HudGlobals(Globals), level.Vram);
            level.PaintPortraitPanel(rgb, 0);
            return;
        }
        for (int side = 0; side < 2; side++)
        {
            InGameHud.Paint(rgb, BuildHud(side), level.ScoreSession(Session),
                level.HudGlobals(Globals), level.Vram, HudViewport.For(side));
            level.PaintPortraitPanel(rgb, side);
        }
    }

    /// <summary>
    /// Camera of the level view: orbit around the walker layered with the retail chase-camera
    /// preset state (<c>info-&gt;state</c> 0..6, <c>src/game/800569EC.c:228-246</c>), synced from
    /// <see cref="LevelScene.ChaseCamera"/> on every <see cref="Advance"/> call.
    /// </summary>
    public LevelCamera Camera { get; set; } = new LevelCamera();

    /// <summary>
    /// Camera of player 2's view in a split frame: the same orbit, with the preset state of
    /// <see cref="LevelScene.SecondChaseCamera"/> synced on every <see cref="Advance"/> call.
    /// </summary>
    public LevelCamera SecondCamera { get; set; } = new LevelCamera();

    private static char KeyName(uint code) => code switch
    {
        >= 10 and <= 18 => (char)('1' + (code - 10)), 19 => '0',
        >= 24 and <= 33 => "QWERTYUIOP"[(int)code - 24],
        >= 38 and <= 46 => "ASDFGHJKL"[(int)code - 38],
        >= 52 and <= 58 => "ZXCVBNM"[(int)code - 52], _ => '\0'
    };
}

/// <summary>
/// Movie clock decorator that accounts every waited vblank in <see cref="MenuFlow.FrameTickCounter"/>.
/// The demux deadline spin of gMovieStreamDemux.c:185-187 calls gVSyncWait(0) once per pass, each
/// wait passes one vblank, and that vblank's frame callback adds 5 to D_8009FA2C
/// (gFrameCallback.c:60) - so gPlayMovieClip.c:59 can correct the idle deadline by the playback's
/// elapsed frame ticks instead of a host stopwatch. The audio transport calls delegate to the inner
/// clock, so wrapping an <see cref="IMovieAudioClock"/> keeps the clip's audio chunks flowing to the
/// mixer; wrapping a plain <see cref="IMovieClock"/> leaves them counted only, as before.
/// </summary>
public sealed class FrameTickMovieClock : IMovieAudioClock
{
    private readonly MenuFlow _flow;
    private readonly IMovieClock _inner;

    public FrameTickMovieClock(MenuFlow flow, IMovieClock inner)
    {
        _flow = flow ?? throw new ArgumentNullException(nameof(flow));
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    }

    public uint Read() => _inner.Read();

    public void Reset() => _inner.Reset();

    public void Wait()
    {
        _inner.Wait();
        _flow.AdvanceMovieWaitFrame();
    }

    public void PushAudio(ReadOnlyMemory<byte> chunk) => (_inner as IMovieAudioClock)?.PushAudio(chunk);

    public void PushSplitAudio(ReadOnlyMemory<byte> chunk) => (_inner as IMovieAudioClock)?.PushSplitAudio(chunk);

    public void StartAudio() => (_inner as IMovieAudioClock)?.StartAudio();

    public void EnableClock() => (_inner as IMovieAudioClock)?.EnableClock();

    public void StopAudio() => (_inner as IMovieAudioClock)?.StopAudio();
}
