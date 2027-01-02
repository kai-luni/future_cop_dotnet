using FcMainMenu;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The one-player hub's options row and the audio panel behind it: the hub table D_8009BE28 with the
/// D_800A3778 descriptor pointer at D_8009BE4C (gSetupFrontEndMenus.c:195-217), the volume switches,
/// state gate and preview lifetime of gHandleMusicPreviewMenu (func_8007CACC,
/// gHandleMusicPreviewMenu.c:77-160) and the entry snapshot of gInitOptionsScreen (func_8007D18C,
/// gInitOptionsScreen.c:52-82). The flows drive the real PrecinctAssaultFrontEnd menu state and a real
/// <see cref="SoundMixer"/> over the retail front-end bank, not a stand-in.
/// </summary>
public class HubAudioOptionRowsTests
{
    private const uint Up = 111, Down = 116, Left = 113, Right = 114, Enter = 36, Escape = 9;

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

    private static MenuFlow NewFlow(string fe, out SoundMixer mixer)
    {
        var flow = new MenuFlow(fe, SceneKind.Level, TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        mixer = new SoundMixer(SoundBank.FromMisFile(fe), MenuMusic.SampleRate);
        flow.FrontEndMixer = mixer;
        return flow;
    }

    private static string Fallback(ushort id, string fallback) => fallback;

    /// <summary>Main menu -> Precinct Assault single player -> setup -> hub.</summary>
    private static void ToHub(MenuFlow flow)
    {
        flow.HandleKey(Down); flow.HandleKey(Down);    // 0 -> 1 -> 3 (2 is disabled)
        Assert.Equal(3, flow.Menu.SelectedIndex);
        flow.HandleKey(Enter);                         // player setup
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        flow.HandleKey(Enter);                         // hub D_800A38C8
        Assert.Equal(MenuScreen.Hub, flow.Screen);
    }

    /// <summary>Select the hub's options row (item 1, D_8009BE4C) and push the audio descriptor.</summary>
    private static void OpenOptions(MenuFlow flow)
    {
        Assert.Equal(0, flow.HubRow);
        flow.HandleKey(Down);
        Assert.Equal(1, flow.HubRow);
        flow.HandleKey(Enter);
    }

    // The hub's command rows are D_8009BE28 in table order; row 1 pushes D_800A3778, and the panel
    // behind it shows the live words of the front-end mixer (gDrawOptionsScreen.c:46-48).
    [RetailFact]
    public void HubOptionsRowOpensTheAudioPanelWithTheLiveMixerWords()
    {
        var flow = NewFlow(FrontEndPath()!, out var mixer);
        mixer.SetSfxVolume(0x31); mixer.SetVagmVolumeSetting(0x22); mixer.SetVoiceVolume(0x13);
        ToHub(flow);
        var hub = flow.Panel(Fallback)!;
        Assert.Equal("Select Zone", hub.Heading);
        Assert.Equal(new[] { "> Select Zone", "Options", "How To", "Save", "Password", "End" }, hub.Entries);
        Assert.Equal(0, hub.Selected);
        Assert.Equal("ENTER: ACTIVATE MAP   ESC: BACK", hub.Hint);

        flow.HandleKey(Down);
        hub = flow.Panel(Fallback)!;
        Assert.Equal("Options", hub.Heading);                       // item 1 of D_8009BE28
        Assert.Equal(1, hub.Selected);
        Assert.Equal("ENTER: OPEN OPTIONS   ESC: BACK", hub.Hint);

        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Audio, flow.Screen);
        Assert.Equal(1, flow.AudioRow);
        // gInitOptionsScreen.c:58-60 snapshots the three getters on entry.
        Assert.Equal((0x31, 0x22, 0x13), flow.AudioEntryVolumes);
        var panel = flow.Panel(Fallback)!;
        Assert.Equal("Volumes", panel.Heading);                     // text id 0xFA0
        Assert.Equal(new[] { "> 1: 49/127", "2: 34/127", "3: 19/127" }, panel.Entries);
        Assert.Equal(0, panel.Selected);

        // The three rows are the mixer's own words, not a copy of the snapshot.
        mixer.SetVoiceVolume(0x40);
        Assert.Equal("3: 64/127", flow.Panel(Fallback)!.Entries[2]);

        // Leaving stops the preview voice and keeps the words (gExitOptionsRestoreSound.c:53-56).
        // The active set also carries the two reserved D_800A1810 handles (gInitSoundPools.c:97-101).
        flow.HandleKey(Right);
        Assert.Equal(3, mixer.ActiveVoiceCount);
        flow.HandleKey(Escape);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Equal(1, flow.HubRow);
        Assert.Equal(2, mixer.ActiveVoiceCount);
        Assert.Equal(0x32, mixer.MusicVolume);
    }

    // gHandleMusicPreviewMenu.c:92-116: the left bit is tested first and only the selected row's word
    // moves; its setter saturates at 0..0x7F.
    [RetailFact]
    public void VolumeRowsStepOnlyTheSelectedWordWithinZeroTo127()
    {
        var flow = NewFlow(FrontEndPath()!, out var mixer);
        ToHub(flow);
        OpenOptions(flow);
        Assert.Equal(MenuScreen.Audio, flow.Screen);

        flow.HandleKey(Right);
        Assert.Equal((0x41, 0x40, 0x40), (mixer.MusicVolume, mixer.VagmVolumeSetting, mixer.VoiceVolumeBase));
        flow.HandleKey(Left); flow.HandleKey(Left);
        Assert.Equal((0x3F, 0x40, 0x40), (mixer.MusicVolume, mixer.VagmVolumeSetting, mixer.VoiceVolumeBase));
        Assert.Equal(new[] { "> 1: 63/127", "2: 64/127", "3: 64/127" }, flow.Panel(Fallback)!.Entries);

        flow.HandleKey(Down);
        Assert.Equal(2, flow.AudioRow);
        flow.HandleKey(Right);
        Assert.Equal((0x3F, 0x41, 0x40), (mixer.MusicVolume, mixer.VagmVolumeSetting, mixer.VoiceVolumeBase));

        flow.HandleKey(Down);
        Assert.Equal(3, flow.AudioRow);
        flow.HandleKey(Right); flow.HandleKey(Right);
        Assert.Equal((0x3F, 0x41, 0x42), (mixer.MusicVolume, mixer.VagmVolumeSetting, mixer.VoiceVolumeBase));

        // Saturation: 0x3F steps down reach 0, one more stays there, and the up side stops at 0x7F.
        flow.HandleKey(Up); flow.HandleKey(Up);
        Assert.Equal(1, flow.AudioRow);
        for (int i = 0; i < 0x40; i++) flow.HandleKey(Left);
        Assert.Equal(0, mixer.MusicVolume);
        flow.HandleKey(Left);
        Assert.Equal(0, mixer.MusicVolume);
        for (int i = 0; i < 0x80; i++) flow.HandleKey(Right);
        Assert.Equal(0x7F, mixer.MusicVolume);
        Assert.Equal((0x7F, 0x41, 0x42), (mixer.MusicVolume, mixer.VagmVolumeSetting, mixer.VoiceVolumeBase));
        Assert.Equal("> 1: 127/127", flow.Panel(Fallback)!.Entries[0]);
    }

    // gHandleMusicPreviewMenu.c:83-91: the store bit writes D_8009F904, the body runs only in state 0
    // or state 1 with a zero arg1, and the left branch wins when both volume bits are set.
    [Fact]
    public void AudioStateGateAndLeftPriorityFollowTheCallback()
    {
        // No archive and no mixer: the hub route and the three words work from the boot state
        // gInitSoundState leaves (0x40, 80044F8C.c:57-60).
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);
        ToHub(flow);
        OpenOptions(flow);
        Assert.Equal(MenuScreen.Audio, flow.Screen);
        Assert.Equal((0x40, 0x40, 0x40), flow.AudioEntryVolumes);

        flow.AudioMenuState = 1;
        Assert.Equal(MenuFlow.AudioCommandVolumeUp, flow.HandleAudioPanelInput(MenuFlow.AudioCommandVolumeUp, 5));
        Assert.Equal(0x40, flow.VolumeWord(1));                    // state 1 with a non-zero arg1 gates out
        flow.HandleAudioPanelInput(MenuFlow.AudioCommandVolumeUp, 0);
        Assert.Equal(0x41, flow.VolumeWord(1));

        flow.AudioMenuState = 2;
        flow.HandleAudioPanelInput(MenuFlow.AudioCommandVolumeUp, 0);
        Assert.Equal(0x41, flow.VolumeWord(1));

        flow.AudioMenuState = 0;
        flow.HandleAudioPanelInput(MenuFlow.AudioCommandVolumeDown | MenuFlow.AudioCommandVolumeUp, 0);
        Assert.Equal(0x40, flow.VolumeWord(1));

        flow.HandleAudioPanelInput(MenuFlow.AudioCommandStore, 0x10e);
        Assert.Equal(0x10e, flow.AudioStoredValue);                // D_8009F904
        Assert.Equal(new[] { "> 1: 64/127", "2: 64/127", "3: 64/127" }, flow.Panel(Fallback)!.Entries);
    }

    // gHandleMusicPreviewMenu.c:117-158: row 1 previews track 0x4A, row 3 track 0x4B, an existing voice
    // of the same track is remixed with func_80047800, the other track is stopped before the switch and
    // any other row stops the voice.
    [RetailFact]
    public void PreviewVoiceFollowsTheVolumeRowsThroughTheRetailBank()
    {
        var flow = NewFlow(FrontEndPath()!, out var mixer);
        ToHub(flow);
        OpenOptions(flow);
        Assert.Equal(0x47, flow.PreviewTrack);                     // gInitOptionsScreen.c:64

        flow.HandleKey(Right);
        Assert.Equal(0x4A, flow.PreviewTrack);
        Assert.Equal(0x4A, mixer.LastPlay!.Value.Id);
        // The active set also carries the two reserved D_800A1810 handles (gInitSoundPools.c:97-101);
        // the preview voice is the newest allocation.
        Assert.Equal(3, mixer.ActiveVoiceCount);
        int generation = mixer.ActiveVoices[^1].Generation;

        // The same row remixes the live voice instead of allocating a second one.
        flow.HandleKey(Right);
        Assert.Equal(0x4A, flow.PreviewTrack);
        Assert.Equal(3, mixer.ActiveVoiceCount);
        Assert.Equal(generation, mixer.ActiveVoices[^1].Generation);
        Assert.Equal(mixer.MusicVolume, mixer.ActiveVoices[^1].Volume);

        // Row 2 stops the preview on the next front-end frame and leaves the track word alone.
        flow.HandleKey(Down);
        Assert.Equal(3, mixer.ActiveVoiceCount);
        flow.AdvanceFrontEnd(1.0 / 60);
        Assert.Equal(2, flow.AudioRow);
        Assert.Equal(2, mixer.ActiveVoiceCount);
        Assert.Equal(0x4A, flow.PreviewTrack);

        // Row 3 previews track 0x4B.
        flow.HandleKey(Down);
        flow.HandleKey(Right);
        Assert.Equal(3, flow.AudioRow);
        Assert.Equal(0x4B, flow.PreviewTrack);
        Assert.Equal(0x4B, mixer.LastPlay!.Value.Id);
        Assert.Equal(3, mixer.ActiveVoiceCount);
        int secondGeneration = mixer.ActiveVoices[^1].Generation;
        Assert.NotEqual(generation, secondGeneration);

        // Switching back stops the 0x4B voice before the 0x4A voice is allocated.
        flow.HandleKey(Up); flow.HandleKey(Up);
        Assert.Equal(1, flow.AudioRow);
        flow.HandleKey(Right);
        Assert.Equal(0x4A, flow.PreviewTrack);
        Assert.Equal(3, mixer.ActiveVoiceCount);
        Assert.NotEqual(secondGeneration, mixer.ActiveVoices[^1].Generation);
    }

    // gHandleMusicPreviewMenu.c:124-132: a refused gAllocVoiceForSoundId returns before the track word
    // and the handle are written, so the next row switch has no stale handle to stop.
    [RetailFact]
    public void RefusedPreviewAllocationLeavesNoStaleHandle()
    {
        var flow = NewFlow(FrontEndPath()!, out var mixer);
        ToHub(flow);
        OpenOptions(flow);

        // Fill the pool with class-1 voices of priority 0x7F + (15 << 4); the preview request
        // (volume + 10 << 4) cannot steal them (gAllocPrioritySoundVoice.c:70-78). Two of the 24
        // voices are the reserved D_800A1810 handles (gInitSoundPools.c:97-101), so 22 fills complete
        // the pool.
        for (int i = 0; i < SoundMixer.MaxVoices - 2; i++)
            Assert.True(mixer.AllocPriorityVoice(0x7F, 15, 4, 1, SoundMixer.AnyBankSlot));
        Assert.Equal(SoundMixer.MaxVoices, mixer.ActiveVoiceCount);

        flow.HandleKey(Right);
        Assert.Equal(0x41, flow.VolumeWord(1));                    // the volume step precedes the allocation
        Assert.Equal(0x47, flow.PreviewTrack);
        Assert.Equal(SoundMixer.MaxVoices, mixer.ActiveVoiceCount);

        // Nothing was recorded, so the next frame allocates again instead of remixing a stale handle.
        flow.HandleKey(Right);
        Assert.Equal(0x42, flow.VolumeWord(1));
        Assert.Equal(0x47, flow.PreviewTrack);
        Assert.Equal(SoundMixer.MaxVoices, mixer.ActiveVoiceCount);
        Assert.DoesNotContain(mixer.RecentPlays, p => p.Id is 0x4A or 0x4B);
    }
}
