using FcMainMenu;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The saved sound options on the production menu path: the VAGM stream arms of func_80080984
/// (gApplySavedAudioSettings.c:51-59) and of the options panel, the words handed to a level mixer, and
/// the boot transfer of the TV host.
/// </summary>
public sealed class SavedAudioSettingsTests
{
    private const uint Up = 111, Down = 116, Left = 113, Right = 114, Enter = 36, Escape = 9;

    private static string FrontEndPath() => Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "FE.MIS");

    private static MenuFlow NewFlow(string? card = null) =>
        new(FrontEndPath(), SceneKind.Level, TextWriter.Null, TextWriter.Null, enableLevelMovement: true,
            memoryCard: MemoryCardImage.Open(card, TextWriter.Null));

    private static SoundMixer Attach(MenuFlow flow)
    {
        var mixer = new SoundMixer(SoundBank.FromMisFile(FrontEndPath()), MenuMusic.SampleRate);
        flow.FrontEndMixer = mixer;
        return mixer;
    }

    /// <summary>Main menu -> Load Game -> slot 2 of the card.</summary>
    private static void LoadSlot2(MenuFlow flow)
    {
        Assert.Equal(MenuScreen.Main, flow.Screen);
        while (flow.Menu.SelectedIndex != 6) flow.HandleKey(Down);
        flow.HandleKey(Enter);
        for (int i = 0; i < 90; i++) flow.AdvanceFrontEnd(1 / 60.0);
        flow.HandleKey(Down); flow.HandleKey(Down);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
    }

    private static void WithDirectory(Action<string> body)
    {
        string directory = Directory.CreateTempSubdirectory("fc-saved-audio").FullName;
        try { body(directory); }
        finally { Directory.Delete(directory, true); }
    }

    private static bool Silent(MenuMusicLoop music)
    {
        var pcm = new short[2 * MenuMusic.SampleRate];     // one second; MenuTune1 has no silent second
        music.Fill(pcm);
        return pcm.All(sample => sample == 0);
    }

    // gApplySavedAudioSettings.c:51-54: volume 0 with an active stream calls func_80024630(0).
    // :55-59: a nonzero volume with an inactive stream calls func_8002A16C(1). Both arms leave the state
    // alone when it already fits.
    [RetailFact]
    public void LoadingAProfileStopsAndRestartsTheMenuMusicByItsVagmWord() => WithDirectory(directory =>
    {
        short[] samples = MenuMusic.Decode(File.ReadAllBytes(FrontEndPath()));

        var flow = NewFlow(ProfileLoadFlowTests.WriteCardWithVagmWords(directory, 0x3E, 0));
        var mixer = Attach(flow);
        var music = new MenuMusicLoop(samples, mixer);
        Assert.Equal(3, mixer.VagmCallGate);                // the module load started it (gStartVagmAudioStream.c:60-62)
        Assert.False(Silent(music));
        LoadSlot2(flow);
        Assert.Equal(0, mixer.VagmVolumeSetting);
        Assert.Equal(0, mixer.VagmCallGate);                // gResetVagmStreamState.c:41
        Assert.True(Silent(music));

        // The same muted machine loads a profile with VAGM 0x3E.
        var second = NewFlow(ProfileLoadFlowTests.WriteCardWithVagmWords(directory, 0, 0x3E));
        second.RunBootProfileTransfer();
        var secondMixer = Attach(second);
        var secondMusic = new MenuMusicLoop(samples, secondMixer);
        Assert.Equal(0, secondMixer.VagmCallGate);          // start refused at volume 0 (:58)
        Assert.True(Silent(secondMusic));
        LoadSlot2(second);
        Assert.Equal(0x3E, secondMixer.VagmVolumeSetting);
        Assert.Equal(3, secondMixer.VagmCallGate);
        Assert.False(Silent(secondMusic));

        // An active stream is not started again: a second start would move the gate to 4 (:64).
        second.HandleKey(Escape);
        LoadSlot2(second);
        Assert.Equal(3, secondMixer.VagmCallGate);
    });

    // gPrepareAndSubmitFrame.c:144 -> gSetAudioPlaybackEnabled.c:34-35 on every front-end load.
    [RetailFact]
    public void AttachingTheMenuMixerStartsTheStreamAtTheMenuTuneHeader()
    {
        byte[] archive = File.ReadAllBytes(FrontEndPath());
        var stream = new FrontEndModuleStream(archive);
        var mixer = new SoundMixer(SoundBank.FromMisBytes(archive), MenuMusic.SampleRate);
        stream.ModuleLoaded(mixer);
        Assert.True(stream.ReadStopped);
        Assert.True(stream.Start(mixer, 1));
        Assert.False(stream.ReadStopped);                                        // :68
        Assert.Equal("RVWS", Ascii(archive, stream.ReadPosition, 4));   // :69
        Assert.Equal("MenuTune1", Ascii(archive, stream.ReadPosition + 20, 9));

        // The read runs now, so another start is refused until the stream stops (:58-59).
        Assert.False(stream.Start(mixer, 1));
        mixer.ShutdownVagmAudioStream(0);
        Assert.True(stream.ReadStopped);                                         // gResetVagmStreamState.c:37-39
        Assert.True(stream.Start(mixer, 1));

        // An archive without a CTRL chunk leaves unk44 at 0, and nothing starts.
        var unarmed = new FrontEndModuleStream(new byte[0x40]);
        var idle = new SoundMixer();
        unarmed.ModuleLoaded(idle);
        Assert.False(unarmed.Start(idle, 1));
        Assert.Equal(0, idle.VagmCallGate);
    }

    // gInitOptionsScreen.c:67-69 starts a stopped stream with argument 0, which ignores the volume word;
    // gExitOptionsRestoreSound.c:57-61 stops it again only when the word is still 0.
    [RetailFact]
    public void OptionsPanelStartsAMutedStreamAndStopsItOnlyIfItStaysMuted() => WithDirectory(directory =>
    {
        short[] samples = MenuMusic.Decode(File.ReadAllBytes(FrontEndPath()));
        var flow = NewFlow(ProfileLoadFlowTests.WriteCardWithVagmWords(directory, 0, 0));
        flow.RunBootProfileTransfer();
        var mixer = Attach(flow);
        var music = new MenuMusicLoop(samples, mixer);
        LoadSlot2(flow);
        Assert.Equal(0, mixer.VagmCallGate);

        flow.HandleKey(Down); flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Audio, flow.Screen);
        Assert.Equal(3, mixer.VagmCallGate);
        Assert.True(music.Running);
        Assert.True(Silent(music));                         // running, but the word is still 0
        flow.HandleKey(Escape);
        Assert.Equal(0, mixer.VagmCallGate);

        flow.HandleKey(Enter);
        flow.HandleKey(Down);                               // row 2, the VAGM word
        flow.HandleKey(Right);
        Assert.Equal(1, mixer.VagmVolumeSetting);
        Assert.False(Silent(music));
        flow.HandleKey(Escape);
        Assert.Equal(3, mixer.VagmCallGate);
    });

    // gPlayMovieClip.c:45,57 brackets a clip with func_80047690: the halt stops the stream
    // (gSoundHaltAllVoices.c:72) and the enable starts it with argument 1, so a muted word stays silent.
    [RetailFact]
    public void MovieGuardRestartsTheStreamOnlyWithANonzeroWord()
    {
        foreach (int word in new[] { 0x40, 0 })
        {
            var flow = NewFlow();
            ((IProfileOptionTarget)flow).SetVagmVolume(word);
            var mixer = Attach(flow);
            var gates = new List<int>();
            flow.AudioPlaybackEnabledChanged += _ => gates.Add(mixer.VagmCallGate);
            flow.FrontEndMovies = new FrontEndMoviePlayer("/nonexistent", new NoFrames(), new StopwatchMovieClock());
            flow.PlayCrimeWarMissionMovies(3);
            Assert.NotEmpty(gates);
            Assert.All(gates.Where((_, i) => i % 2 == 0), gate => Assert.Equal(0, gate));
            Assert.All(gates.Where((_, i) => i % 2 == 1), gate => Assert.Equal(word == 0 ? 0 : 3, gate));
        }
    }

    [Fact]
    public void MenuMusicLoopKeepsItsPositionWhileStoppedAndAdvancesWhileMuted()
    {
        var mixer = new SoundMixer();
        mixer.StartVagmAudioStream(1, streamArmed: true, readStopped: true, loadBitSet: false);
        var music = new MenuMusicLoop(new short[] { 1, 2, 3, 4, 5, 6 }, mixer);
        var pcm = new short[4];
        music.Fill(pcm);
        Assert.Equal(new short[] { 1, 2, 3, 4 }, pcm);

        mixer.ShutdownVagmAudioStream(0);
        music.Fill(pcm);
        Assert.Equal(new short[4], pcm);
        mixer.StartVagmAudioStream(1, streamArmed: true, readStopped: true, loadBitSet: false);
        music.Fill(pcm);
        Assert.Equal(new short[] { 5, 6, 1, 2 }, pcm);      // wraps, and the stop did not advance it

        mixer.SetVagmVolumeSetting(0);
        music.Fill(pcm);
        Assert.Equal(new short[4], pcm);
        mixer.SetVagmVolumeSetting(1);
        music.Fill(pcm);
        Assert.Equal(new short[] { 1, 2, 3, 4 }, pcm);      // 3 4 5 6 passed silently

        music.Enabled = false;
        music.Fill(pcm);
        Assert.Equal(new short[4], pcm);
    }

    // The words are globals initialised once at boot (gInitSoundState.c:45-50), so a level plays with the
    // front end's words. The host attaches the level mixer in SceneEntered, after detaching the menu mixer.
    [RetailFact]
    public void LevelMixerReceivesTheLoadedWordsAndTheNextMenuMixerKeepsThem() => WithDirectory(directory =>
    {
        var flow = NewFlow(ProfileLoadFlowTests.WriteCardWithVagmWords(directory, 0x3E, 0x2A));
        flow.RunBootProfileTransfer();
        var levelMixers = new List<SoundMixer>();
        flow.SceneEntered += () =>
        {
            flow.FrontEndMixer = null;
            var mixer = new SoundMixer(SoundBank.FromMisFile(flow.Level!.MissionPath));
            flow.Level.SfxMixer = mixer;
            levelMixers.Add(mixer);
        };
        flow.SceneLeft += () => Attach(flow);
        Attach(flow);
        flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Enter); // Precinct Assault, one player
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        // The words of the live panel, not only the loaded ones, reach the level: SFX 0x3F -> 0x3E.
        flow.HandleKey(Down); flow.HandleKey(Enter); flow.HandleKey(Left); flow.HandleKey(Escape);
        flow.HandleKey(Up);
        foreach (uint key in new[] { Enter, Enter, Enter }) flow.HandleKey(key);
        Assert.Equal(MenuScreen.Scene, flow.Screen);

        var level = Assert.Single(levelMixers);
        Assert.Equal((0x3E, 0x3E, 0x3D, false),
            (level.MusicVolume, level.VagmVolumeSetting, level.VoiceVolumeBase, level.StereoSoundMode));

        flow.HandleKeyRelease(Enter);
        flow.HandleKey(Escape);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        var menu = flow.FrontEndMixer!;
        Assert.Equal((0x3E, 0x3E, 0x3D, false),
            (menu.MusicVolume, menu.VagmVolumeSetting, menu.VoiceVolumeBase, menu.StereoSoundMode));
        Assert.Equal(3, menu.VagmCallGate);                 // the front-end module was loaded again
    });

    // gGameMain.c:222-235: the transfer ends before the front-end module is loaded (:248).
    [RetailFact]
    public void TvStartLoadsTheSavedOptionsBeforeTheMenuMixerIsAttached() => WithDirectory(directory =>
    {
        string disc = LevelTerrainTests.FindDisc()!;
        string card = ProfileLoadFlowTests.WriteCardWithVagmWords(directory, 0, 0x3E);
        var flow = TvLevelControl.StartFlow(FrontEndPath(), Path.Combine(disc, "PA"), TextWriter.Null, TextWriter.Null, card);
        Assert.True(flow.Saves.IsBootProfileTransferDone);
        Assert.Equal(MenuFlow.BootProfileTransferMinTicks, flow.FrameTickCounter);
        Assert.Equal((0x3F, 0, 0x3D), (flow.VolumeWord(1), flow.VolumeWord(2), flow.VolumeWord(3)));
        Assert.Equal(3, flow.ControllerPresetIndex(0));
        Assert.Equal(MenuScreen.Main, flow.Screen);
        Assert.Equal(0, Attach(flow).VagmCallGate);

        // The NUI application itself cannot run here; pin that it starts through this path and attaches
        // its menu mixer, in this order.
        string source = File.ReadAllText(RepoFile("tools", "FcMainMenu.Tizen", "Program.cs"));
        int start = source.IndexOf("TvLevelControl.StartFlow(", StringComparison.Ordinal);
        int audio = source.IndexOf("            StartAudio();", StringComparison.Ordinal);
        Assert.InRange(start, 0, audio);
        Assert.Contains("flow.FrontEndMixer = frontEndMixer;", source);
        Assert.Contains("flow.FrontEndMixer = null;", source);
    });

    /// <summary>The clips are missing from the given directory, so no frame ever arrives.</summary>
    private sealed class NoFrames : IMovieFrameSink
    {
        public void Begin(MovieDrawRequest draw) { }
        public void Present(MdecFrame frame) { }
        public void End(MovieDrawRequest draw) { }
    }

    private static string Ascii(byte[] data, int offset, int count) =>
        System.Text.Encoding.ASCII.GetString(data, offset, count);

    private static string RepoFile(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string candidate = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException(Path.Combine(parts));
    }
}
