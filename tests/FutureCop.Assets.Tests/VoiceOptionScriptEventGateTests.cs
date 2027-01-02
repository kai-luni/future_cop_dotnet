using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 365: the voice option word <c>D_8009F338</c> the player accepts in the hub audio panel must
/// reach the script-event gate of the level the front end then loads. Retail keeps one global
/// (<c>gGetVoiceVolume.c:26-29</c> returns <c>gVoiceVolumeBase</c>) across the front-end -> module
/// transition, and both ring producers gate on it before any ring write (<c>gAppendScriptEvent.c:50-62</c>,
/// <c>gQueueScriptEvent.c:58-85</c>): a muted word keeps a script voice event out of the request queue
/// instead of only silencing its samples. These tests drive the real producer-to-consumer path: the
/// cooperative hub's own audio rows (<c>gHandleMusicPreviewMenu.c:92-116</c>), the accepted panel exit
/// (<c>gExitOptionsRestoreSound.c:53-56</c> keeps the words), the Crime War list route into
/// <c>CW/M2C.MIS</c> (<c>CrimeWarEntryTests</c>), the host's front-end mixer stop/detach on scene entry
/// (<c>Program.cs</c> <c>SceneEntered</c>), and then the shipped zone 377 of M2C.MIS, whose RPNS script
/// is <c>A7 0C 00</c> (push 39, <c>gAppendScriptEvent</c>, return) at RPNS offset <c>0x2CE</c> (file
/// offset <c>0x336</c>). The live player is moved into the zone and normal frames run; no event,
/// request, latch or zone state is injected. The muted opcode-13 busy-ring control stays in
/// <see cref="ScriptEventRingTests"/>.
/// </summary>
public sealed class VoiceOptionScriptEventGateTests
{
    private const uint Up = 111, Down = 116, Left = 113, Enter = 36, Escape = 9, P2Ready = 43;
    private const string Mission = "CW/M2C.MIS";

    /// <summary>The retail CW archive, or null in an asset-free checkout.</summary>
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

    /// <summary>One observed zone-377 run on the scene a <see cref="MenuFlow"/> created.</summary>
    private sealed class Zone377Run
    {
        public Zone377Run(LevelScene level, PurchasePad zone, ScriptEventRing ring,
            PortraitPlayback portrait, SoundMixer mixer, List<short> starts, MechBody walker)
        {
            Level = level; Zone = zone; Ring = ring; Portrait = portrait;
            Mixer = mixer; Starts = starts; Walker = walker;
        }
        public LevelScene Level { get; }
        public PurchasePad Zone { get; }
        public ScriptEventRing Ring { get; }
        public PortraitPlayback Portrait { get; }
        public SoundMixer Mixer { get; }
        public List<short> Starts { get; }
        public MechBody Walker { get; }
    }

    /// <summary>
    /// Drives the real cooperative hub route with the voice row set to <paramref name="voice"/>:
    /// main menu -> 2 PLAYER COOPERATIVE -> both ready -> the non-split hub, hub row 1 (Options,
    /// <c>D_8009BE4C</c>) -> the audio panel, row 3 stepped down with the left key
    /// (<c>gHandleMusicPreviewMenu.c:92-116</c>), the accepted exit (Escape keeps the words), then
    /// the Crime War list confirm of m2c and both loadout readies into <c>CW/M2C.MIS</c>. With a
    /// mixer the <c>SceneEntered</c> handler mirrors the desktop host (<c>Program.cs</c>): the
    /// front-end mixer is stopped (<c>MenuAudio.Dispose</c> runs <c>sfxMixer.StopAll()</c>) and
    /// detached only after <c>StartScene</c> created the level, so the accepted word has to be
    /// carried through level creation, not read off the mixer afterwards. Without a mixer the panel
    /// words live in <see cref="MenuFlow"/>'s own mixer-free storage.
    /// </summary>
    private static MenuFlow StartCrimeWarM2C(string frontEnd, int voice, SoundMixer? frontEndMixer)
    {
        var flow = new MenuFlow(frontEnd, SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        flow.FrontEndMixer = frontEndMixer;
        if (frontEndMixer is not null)
        {
            flow.SceneEntered += () =>
            {
                frontEndMixer.StopAll();          // MenuAudio.Dispose (Program.cs) stops the mixer
                flow.FrontEndMixer = null;         // ... and the host detaches it on scene entry
            };
        }
        flow.HandleKey(Down);                       // main menu -> 2 PLAYER COOPERATIVE
        Assert.Equal(1, flow.Menu.SelectedIndex);
        flow.HandleKey(Enter);                      // -> setup
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        flow.HandleKey(Enter);
        flow.HandleKey(P2Ready);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Equal(PrecinctAssaultMenus.SetupNoSplit, flow.FrontEnd.ActiveMenu);

        // Hub row 1 is Options; the panel opens on volume row 1 (gInitOptionsScreen.c:58-64).
        flow.HandleKey(Down);
        Assert.Equal(1, flow.HubRow);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Audio, flow.Screen);
        flow.HandleKey(Down); flow.HandleKey(Down);
        Assert.Equal(3, flow.AudioRow);
        for (int word = 0x40; word > voice; word--) flow.HandleKey(Left);
        Assert.Equal(voice, flow.VolumeWord(3));
        if (frontEndMixer is not null) Assert.Equal(voice, frontEndMixer.VoiceVolumeBase);
        flow.HandleKey(Escape);                     // accepted exit: gExitOptionsRestoreSound keeps the words
        Assert.Equal(MenuScreen.Hub, flow.Screen);

        // Back to row 0 (Select Zone) and the Crime War list: m2c is row 0 of D_8009B724.
        flow.HandleKey(Up);
        Assert.Equal(0, flow.HubRow);
        flow.HandleKey(Enter);                      // open the list (func_8007B854)
        flow.HandleKey(Enter);                      // confirm m2c -> deferred transition -> Loadout2P
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
        flow.HandleKey(Enter);                      // P1 ready
        flow.HandleKey(P2Ready);                    // P2 ready -> gScreenState 5 -> StartScene

        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.Null(flow.LastLoadErrorPath);
        var level = Assert.IsType<LevelScene>(flow.Level);
        Assert.Equal("M2C.MIS", Path.GetFileName(level.MissionPath));
        Assert.Equal("CW", Path.GetFileName(Path.GetDirectoryName(level.MissionPath)));
        // The accepted word itself, carried through level creation before the front-end mixer was
        // stopped and detached above (a disposed mixer is never read for it).
        Assert.Equal(voice, level.ScriptVoiceVolume);
        if (frontEndMixer is not null)
            Assert.Null(flow.FrontEndMixer);         // detached only after the level was created
        return flow;
    }

    /// <summary>
    /// Wires the observers on the fresh scene and places the live player inside the shipped zone
    /// 377. The level mixer attach mirrors the host's scene-entry level audio (<c>Program.cs</c>
    /// sets <c>flow.Level.SfxMixer</c>); the portrait's VAGB upload, VAGM start and tracked voice
    /// run through it (<c>LevelScene.WirePortraitAudio</c>).
    /// </summary>
    private static Zone377Run EnterZone377(MenuFlow flow)
    {
        var level = Assert.IsType<LevelScene>(flow.Level);
        var mixer = new SoundMixer();
        level.SfxMixer = mixer;
        if (level.Walker is null && level.Parts.Count > 1)
            level.AttachWalker(MechSpawn.CreateWalker(level.Actor, level.Parts[0].Model, level.Map, level.Parts[1].Model));
        var pads = Assert.IsType<PurchasePadSystem>(level.PurchasePads);
        var zone = Assert.IsType<PurchasePad>(pads.FindPad(377));
        var portrait = Assert.IsType<PortraitPlayback>(level.Portrait);
        var walker = Assert.IsType<MechBody>(level.Walker);
        Assert.Equal(PurchasePadKind.MapZone, zone.Kind);
        Assert.Equal(-1, zone.TargetId); // this zone tests the player, not a cached entity
        Assert.Equal(0x2CE, zone.Script0Offset);
        Assert.Equal(new byte[] { 0xA7, 0x0C, 0x00 }, pads.Pool.Slice(zone.Script0Offset)[..3].ToArray());
        Assert.Null(zone.LastFire);
        var ring = pads.VmState.EventRing;
        Assert.Equal(0, ring.Count);
        var starts = new List<short>();
        level.OnScriptEvent = starts.Add;
        // Place the real player in the real zone. The normal frame performs the box test and
        // executes the shipped script; no request, latch, queue or parser state is injected.
        walker.X = zone.WorldX;
        walker.Y = zone.WorldY;
        walker.Z = zone.WorldZ;
        return new Zone377Run(level, zone, ring, portrait, mixer, starts, walker);
    }

    /// <summary>The frame dispatch <see cref="MenuFlow"/> itself uses for the scene (MenuFlow.cs:
    /// a two-player session runs the split frame, a solo one the solo frame).</summary>
    private static void AdvanceNormalFrame(LevelScene level)
    {
        if (level.SecondPlayer is not null)
            level.AdvanceSplitFrame(5, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        else
            level.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);
    }

    /// <summary>
    /// Voice word 0 accepted on the mixer-backed panel: the word has to survive the front-end mixer
    /// stop/detach into the created scene, where the zone-377 append meets the
    /// <c>gGetVoiceVolume() != 0</c> gate of <c>gAppendScriptEvent.c:52-53</c>. The zone still fires
    /// (the box test and the script dispatch are not gated), but no event 39 callback, no
    /// <c>gOutStreamId</c> request, no stream deadline and no voice start may appear - observed on
    /// the callback and request state right after the firing frame, not on a drained count.
    /// </summary>
    [RetailFact]
    public void MixerBackedVoiceZero_MutesShippedZone377ScriptEvent()
    {
        string frontEnd = FrontEndPath()!;
        var flow = StartCrimeWarM2C(frontEnd, voice: 0,
            new SoundMixer(SoundBank.FromMisFile(frontEnd), MenuMusic.SampleRate));
        var run = EnterZone377(flow);

        AdvanceNormalFrame(run.Level);
        Assert.True(run.Zone.LastFire is { Triggered: true }, "the shipped zone 377 box test fired");
        Assert.Empty(run.Starts);                       // no event 39 callback
        Assert.Equal(-1, run.Portrait.OutStreamId);      // no gOutStreamId request
        Assert.Equal(0, run.Ring.Count);
        Assert.Equal(0, run.Ring.Flags);
        Assert.Equal(0, run.Ring.StreamDeadline);       // no stream start latched
        Assert.Equal(0, run.Ring.Latch);
        Assert.Equal(0, run.Mixer.VagmCallGate);        // no VAGM start
        Assert.False(run.Mixer.TrackedVoicePlaying);   // no voice start
        Assert.Equal(0, run.Portrait.AudioByteCount);

        // Nothing may arrive late either: the next frame delivers nothing and starts nothing.
        AdvanceNormalFrame(run.Level);
        Assert.Empty(run.Starts);
        Assert.Equal(-1, run.Portrait.OutStreamId);
        Assert.Equal(0, run.Ring.Count);
        Assert.Equal(0, run.Ring.StreamDeadline);
        Assert.False(run.Mixer.TrackedVoicePlaying);
        Assert.Equal(0, run.Portrait.AudioByteCount);
    }

    /// <summary>
    /// Voice word 1 accepted on the mixer-backed panel: the carried nonzero word opens the same
    /// gate, so the shipped zone-377 script produces exactly one event 39 with the normal stream
    /// request (<c>gServiceStreamRequestQueue.c:114-130</c>) and start behavior, observed on the
    /// callback and request state of the firing frame before any drain.
    /// </summary>
    [RetailFact]
    public void MixerBackedVoiceOne_StartsShippedZone377Stream()
    {
        string frontEnd = FrontEndPath()!;
        var flow = StartCrimeWarM2C(frontEnd, voice: 1,
            new SoundMixer(SoundBank.FromMisFile(frontEnd), MenuMusic.SampleRate));
        var run = EnterZone377(flow);

        AdvanceNormalFrame(run.Level);
        Assert.True(run.Zone.LastFire is { Triggered: true }, "the shipped zone 377 box test fired");
        Assert.Equal(new short[] { 39 }, run.Starts);   // exactly one event 39 callback
        Assert.Equal(39, run.Portrait.OutStreamId);     // the request latched gOutStreamId
        Assert.Equal(0x40, run.Ring.Flags);             // the busy latch of gServiceStreamRequestQueue.c:121
        Assert.Equal(5 + 0xBB8, run.Ring.StreamDeadline); // frame tick 5 + the retail load timeout

        // The next frame delivers the read range and starts the stream and its tracked voice
        // (gParseStreamedModuleChunks.c:158-176, gStartVagmAudioStream.c:67).
        AdvanceNormalFrame(run.Level);
        Assert.Equal(new short[] { 39 }, run.Starts);
        Assert.Equal(0x4600, run.Portrait.AudioByteCount);
        Assert.Equal(0, run.Ring.StreamDeadline);
        Assert.Equal(0x15, run.Ring.Flags);
        Assert.Equal(3, run.Mixer.VagmCallGate);
        Assert.True(run.Mixer.TrackedVoicePlaying);

        // Walk the player out of the zone so the box test cannot re-fire, then confirm no second
        // event 39 arrives while the voice runs.
        run.Walker.X = unchecked(run.Zone.WorldX + 0x400000);
        for (int i = 0; i < 10; i++) AdvanceNormalFrame(run.Level);
        Assert.Equal(new short[] { 39 }, run.Starts);
    }

    /// <summary>
    /// The same mute proof through the menu's mixer-free option storage: no front-end mixer is
    /// attached at any point, the panel words live in <see cref="MenuFlow"/>'s own three words
    /// (<c>MenuFlow.cs</c> <c>SetVolumeWord</c> fallback), and the accepted zero still has to reach
    /// the created scene's gate.
    /// </summary>
    [RetailFact]
    public void MixerFreeVoiceZero_MutesShippedZone377ScriptEvent()
    {
        var flow = StartCrimeWarM2C(FrontEndPath()!, voice: 0, frontEndMixer: null);
        var run = EnterZone377(flow);

        AdvanceNormalFrame(run.Level);
        Assert.True(run.Zone.LastFire is { Triggered: true }, "the shipped zone 377 box test fired");
        Assert.Empty(run.Starts);
        Assert.Equal(-1, run.Portrait.OutStreamId);
        Assert.Equal(0, run.Ring.Count);
        Assert.Equal(0, run.Ring.Flags);
        Assert.Equal(0, run.Ring.StreamDeadline);
        Assert.Equal(0, run.Ring.Latch);
        Assert.Equal(0, run.Mixer.VagmCallGate);
        Assert.False(run.Mixer.TrackedVoicePlaying);
        Assert.Equal(0, run.Portrait.AudioByteCount);

        AdvanceNormalFrame(run.Level);
        Assert.Empty(run.Starts);
        Assert.Equal(-1, run.Portrait.OutStreamId);
        Assert.Equal(0, run.Ring.StreamDeadline);
        Assert.False(run.Mixer.TrackedVoicePlaying);
    }

    /// <summary>The mixer-free storage at voice word 1 opens the gate like the mixer-backed word.</summary>
    [RetailFact]
    public void MixerFreeVoiceOne_StartsShippedZone377Stream()
    {
        var flow = StartCrimeWarM2C(FrontEndPath()!, voice: 1, frontEndMixer: null);
        var run = EnterZone377(flow);

        AdvanceNormalFrame(run.Level);
        Assert.True(run.Zone.LastFire is { Triggered: true }, "the shipped zone 377 box test fired");
        Assert.Equal(new short[] { 39 }, run.Starts);
        Assert.Equal(39, run.Portrait.OutStreamId);
        Assert.Equal(0x40, run.Ring.Flags);
        Assert.Equal(5 + 0xBB8, run.Ring.StreamDeadline);

        AdvanceNormalFrame(run.Level);
        Assert.Equal(new short[] { 39 }, run.Starts);
        Assert.Equal(0x4600, run.Portrait.AudioByteCount);
        Assert.Equal(3, run.Mixer.VagmCallGate);
        Assert.True(run.Mixer.TrackedVoicePlaying);

        run.Walker.X = unchecked(run.Zone.WorldX + 0x400000);
        for (int i = 0; i < 10; i++) AdvanceNormalFrame(run.Level);
        Assert.Equal(new short[] { 39 }, run.Starts);
    }

    /// <summary>
    /// Control: with no options visit at all the scene keeps the boot word
    /// <c>gInitSoundState.c:50</c> (<c>0x40</c>), so the shipped zone-377 event still reaches the
    /// queue exactly as before the option existed.
    /// </summary>
    [RetailFact]
    public void UntouchedOptions_KeepBootVoiceWordAndZone377Event()
    {
        var flow = new MenuFlow(FrontEndPath()!, SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        flow.HandleKey(Down);
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);
        flow.HandleKey(P2Ready);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        flow.HandleKey(Enter);                      // row 0 opens the Crime War list
        flow.HandleKey(Enter);                      // confirm m2c
        flow.HandleKey(Enter);                      // P1 ready
        flow.HandleKey(P2Ready);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.Equal(0x40, flow.VolumeWord(3));     // the boot word, no panel visit
        var level = Assert.IsType<LevelScene>(flow.Level);
        Assert.Equal(0x40, level.ScriptVoiceVolume); // the scene kept the boot default

        var run = EnterZone377(flow);
        AdvanceNormalFrame(run.Level);
        Assert.True(run.Zone.LastFire is { Triggered: true }, "the shipped zone 377 box test fired");
        Assert.Equal(new short[] { 39 }, run.Starts);
        Assert.Equal(39, run.Portrait.OutStreamId);
        Assert.Equal(0x40, run.Ring.Flags);
    }
}
