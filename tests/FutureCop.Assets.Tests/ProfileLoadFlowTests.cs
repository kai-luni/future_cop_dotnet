using FcMainMenu;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>Production-path coverage for the retail Load Game panel and profile application.</summary>
public sealed class ProfileLoadFlowTests
{
    private const uint Up = 111, Down = 116, Enter = 36, Escape = 9;

    private static void Frame(MenuFlow flow, int count = 1)
    {
        for (int i = 0; i < count; i++) flow.AdvanceFrontEnd(1 / 60.0);
    }

    private static MenuFlow SaveProfile(string directory)
    {
        string card = Path.Combine(directory, "card.mcr");
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level,
            TextWriter.Null, TextWriter.Null, memoryCard: MemoryCardImage.Open(card, TextWriter.Null));
        foreach (uint key in new[] { Down, Down, Enter, Down, Enter, Down, Enter, Up, Enter, Down, Down, Down, Enter })
            flow.HandleKey(key);
        Assert.Equal(MenuScreen.Save, flow.Screen);
        Frame(flow, 90);
        flow.HandleKey(Up); // format prompt: Yes
        flow.HandleKey(Enter);
        Frame(flow, 90);
        flow.HandleKey(Enter); // slot 0
        flow.HandleKey(Enter); // accept the default label
        Frame(flow, 60);
        Assert.Equal(1, flow.Saves.Context[0x921]);
        Assert.NotEqual(0, flow.Saves.Context[0x424 + 4]);
        flow.HandleKey(Escape);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        return flow;
    }

    private static Dictionary<string, Dictionary<string, string>> Scenarios()
    {
        var scenarios = new Dictionary<string, Dictionary<string, string>>();
        Dictionary<string, string>? current = null;
        string path = Path.Combine(AppContext.BaseDirectory, "golden", "profile-save.vectors");
        foreach (string line in File.ReadLines(path))
        {
            if (line.StartsWith('#')) continue;
            string[] parts = line.Split(' ', 2);
            if (parts[0] == "scenario") scenarios[parts[1]] = current = new();
            else current![parts[0]] = parts.Length > 1 ? parts[1] : "";
        }
        return scenarios;
    }

    private static uint Key(string token) => token switch
    {
        "U" => Up, "D" => Down, "L" => 113, "R" => 114, "A" => Enter, "B" => Escape,
        "2U" => 25, "2D" => 39, "2L" => 38, "2R" => 40, "2A" => 43,
        _ => throw new InvalidDataException(token),
    };

    /// <summary>
    /// Produces the card with the production Save path and the exact pad script recorded by the
    /// retail two-player-names scenario. The scenario's record and card digest pin the fixture;
    /// this test then reopens that card through a new production host, rather than injecting a record.
    /// </summary>
    private static string SaveRetailTwoPlayerProfile(string directory)
    {
        var scenarios = Scenarios();
        var scenario = scenarios["two-player-names"];
        string path = Path.Combine(directory, "two-player.mcr");
        byte[] image = new byte[MemoryCardImage.SizeBytes];
        foreach (string run in scenario["init"].Split(' '))
            Convert.FromHexString(run.Split(':')[1]).CopyTo(image, Convert.ToInt32(run.Split(':')[0], 16));
        File.WriteAllBytes(path, image);
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level,
            TextWriter.Null, TextWriter.Null, memoryCard: MemoryCardImage.Open(path, TextWriter.Null));
        foreach (uint key in new[] { Down, Enter }) flow.HandleKey(key);
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        foreach (string token in scenario["script"].Split(' '))
        {
            if (int.TryParse(token, out int frames))
            {
                Frame(flow, frames);
                continue;
            }
            flow.HandleKey(Key(token));
            Frame(flow, 3);
        }
        Assert.Equal(MenuScreen.Save, flow.Screen);
        Assert.Equal(scenario["names"], Convert.ToHexString(flow.FrontEnd.PlayerNameTable).ToLowerInvariant());
        Assert.Equal(scenario["record"], Convert.ToHexString(flow.Saves.Context.Slice(0x424 + flow.Saves.Context[0x924] * 0x70, 0x70)).ToLowerInvariant());
        string digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        Assert.Equal(scenario["card"], digest);
        return path;
    }

    private static void OpenLoadFromMain(MenuFlow flow)
    {
        Assert.Equal(MenuScreen.Main, flow.Screen);
        while (flow.Menu.SelectedIndex != 6) flow.HandleKey(Down);
        flow.HandleKey(Enter);
    }

    private static void OpenLoad(MenuFlow flow)
    {
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        flow.HandleKey(Escape); // hub -> main menu
        OpenLoadFromMain(flow);
        Frame(flow, 90);
    }

    [Fact]
    public void MainMenuLoadGameOpensTheRetailProfileDetailPanel()
    {
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level,
            TextWriter.Null, TextWriter.Null);

        for (int i = 0; i < 4; i++) flow.HandleKey(Down); // 0 -> 1 -> 3 -> 4 -> 6 (LOAD GAME)
        Assert.Equal(6, flow.Menu.SelectedIndex);
        flow.HandleKey(Enter);

        Assert.Equal(0x800A36E8u, flow.FrontEnd.ActiveMenu);
        Assert.Equal(0, flow.Saves.Context[0x921]); // gResetProfileTransferFlags: load page
        Assert.Equal(MenuScreen.Save, flow.Screen);
    }

    [Fact]
    public void LoadAppliesTheSavedRecordAndRoutesToItsHub()
    {
        string directory = Directory.CreateTempSubdirectory("fc-load").FullName;
        try
        {
            var flow = SaveProfile(directory);
            flow.FrontEnd.SetupTitleScreenPlayerNames(null); // distinguish the loaded name from boot
            OpenLoad(flow);

            Assert.Equal(0x800A36E8u, flow.FrontEnd.ActiveMenu);
            Assert.Equal(0, flow.Saves.Context[0x921]);
            Assert.NotEqual(0, flow.Saves.Context[0x424 + 4]);
            string before = flow.FrontEnd.PlayerName(0);
            flow.HandleKey(Enter);

            Assert.Equal(MenuScreen.Hub, flow.Screen);
            Assert.Equal(PrecinctAssaultMenus.Hub1P, flow.FrontEnd.ActiveMenu);
            Assert.NotEqual(before, flow.FrontEnd.PlayerName(0));
            Assert.Equal(1, flow.FrontEnd.Session.Players);
            Assert.Equal(1, flow.FrontEnd.Session.Split);
            Assert.Equal(0, flow.FrontEnd.RowClear);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void LoadRestoresTheRetailTwoPlayerRecordThroughTheProductionCardPath()
    {
        string directory = Directory.CreateTempSubdirectory("fc-load-two-player").FullName;
        try
        {
            string path = SaveRetailTwoPlayerProfile(directory);
            var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level,
                TextWriter.Null, TextWriter.Null, memoryCard: MemoryCardImage.Open(path, TextWriter.Null));
            // Change the audio words through the existing audio-panel key path before loading.
            // Presets and rumble have no ported selection screen or actuator consumer; set those
            // adapter words directly so the load assertions cannot pass from their boot values.
            flow.FrontEnd.SetupTitleScreenPlayerNames(null);
            flow.FrontEnd.Session.PlayerOption = 3;
            flow.FrontEnd.Session.PlayerOption2 = 2;
            flow.FrontEnd.Session.Players = 1;
            flow.FrontEnd.Session.Split = 1;
            flow.FrontEnd.Session.LoadoutColumnUnlocked[0] = 9;
            flow.FrontEnd.Session.LoadoutColumnUnlocked[1] = 9;
            flow.FrontEnd.Session.LoadoutColumnUnlocked[2] = 9;
            var mixer = new SoundMixer();
            flow.FrontEndMixer = mixer;
            flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Enter); // PA 1P setup
            flow.HandleKey(Enter); // hub
            flow.HandleKey(Down); flow.HandleKey(Enter); // audio panel, row 1
            flow.HandleKey(113); // sfx 0x40 -> 0x3F
            flow.HandleKey(Down); flow.HandleKey(113); // vagm 0x40 -> 0x3F
            flow.HandleKey(113); // vagm 0x3F -> 0x3E
            flow.HandleKey(Down); flow.HandleKey(113); // voice 0x40 -> 0x3F
            flow.HandleKey(113); flow.HandleKey(113); // voice 0x3F -> 0x3D
            flow.HandleKey(Escape); // audio panel -> hub
            Assert.Equal((0x3F, 0x3E, 0x3D), (mixer.MusicVolume, mixer.VagmVolumeSetting, mixer.VoiceVolumeBase));
            IProfileOptionTarget options = flow;
            options.SetStereoSoundMode(0);
            options.SetPadRumbleEnabled(0, 0);
            options.SetPadRumbleEnabled(1, 0);
            flow.ApplyControllerPreset(0, 3);
            flow.ApplyControllerPreset(1, 2);
            OpenLoad(flow);
            flow.HandleKey(Down); flow.HandleKey(Down); // Load resets to slot 0; select record 2
            Assert.Equal(2, flow.FrontEnd.GetMenuByte(flow.FrontEnd.ActiveMenu));

            flow.HandleKey(Enter);

            Assert.Equal(MenuScreen.Hub, flow.Screen);
            Assert.Equal(PrecinctAssaultMenus.SetupNoSplit, flow.FrontEnd.ActiveMenu);
            Assert.Equal("Qlay 1", flow.FrontEnd.PlayerName(0));
            Assert.Equal("Omay 2", flow.FrontEnd.PlayerName(1));
            Assert.Equal(2, flow.FrontEnd.Session.Players);
            Assert.Equal(0, flow.FrontEnd.Session.Split);
            Assert.Equal(1, flow.FrontEnd.Session.PlayerOption);
            Assert.Equal(1, flow.FrontEnd.Session.PlayerOption2);
            Assert.Equal(new[] { 0, 0x10, 0x20, 0, 0x10, 0x20 }, flow.FrontEnd.Session.Loadout);
            // func_8008125C writes each unlock byte only when nonzero (0x80081994/0x800819C0/0x800819EC).
            // The retail record has 00/00/00, so all three live words retain their pre-load value.
            Assert.Equal(new[] { 9, 9, 9 }, flow.FrontEnd.Session.LoadoutColumnUnlocked);
            Assert.Equal(0x40, mixer.MusicVolume);
            Assert.Equal(0x40, mixer.VagmVolumeSetting);
            Assert.Equal(0x40, mixer.VoiceVolumeBase);
            Assert.True(mixer.StereoSoundMode);
            Assert.Equal(1, options.StereoSoundMode);
            Assert.Equal(0, flow.ControllerPresetIndex(0));
            Assert.Equal(0, flow.ControllerPresetIndex(1));
            // Adapter words only: this host has no pad actuator consumer for func_8001EC04.
            Assert.Equal(1, options.PadRumbleEnabled(0));
            Assert.Equal(1, options.PadRumbleEnabled(1));
            Assert.Equal(0, flow.Saves.Context[0x200 + 1]); // released, no card operation remains
            Assert.Equal(0, flow.FrontEnd.RowClear);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void LoadIgnoresAnEmptySlot()
    {
        string directory = Directory.CreateTempSubdirectory("fc-load-empty").FullName;
        try
        {
            var flow = SaveProfile(directory);
            OpenLoad(flow);
            flow.HandleKey(Down); // slot 1 is empty
            string before = flow.FrontEnd.PlayerName(0);
            flow.HandleKey(Enter);

            Assert.Equal(MenuScreen.Save, flow.Screen);
            Assert.Equal(0x800A36E8u, flow.FrontEnd.ActiveMenu);
            Assert.Equal(before, flow.FrontEnd.PlayerName(0));
        }
        finally { Directory.Delete(directory, true); }
    }
}
