using System.Buffers.Binary;
using System.Security.Cryptography;
using FcMainMenu;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>Production-path coverage for the retail Load Game panel (D_800A36E8) and profile application (func_8008125C).</summary>
public sealed class ProfileLoadFlowTests
{
    private const uint Up = 111, Down = 116, Enter = 36, Escape = 9;
    private const int CardPayloadBase = 0x2000 - ProfileSaveSystem.ImageOffset;
    private const int GlobalOptionsOffset = CardPayloadBase + 0x40C;
    private const int Slot2RecordOffset = CardPayloadBase + 0x424 + 2 * 0x70;
    private const string RichValidCardSha256 = "9129e76064738f7b0527bb941a14bc5962b690adc7c0087974c3894e8d01d65c";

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
        string digest = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        Assert.Equal(scenario["card"], digest);
        return path;
    }

    private static void WriteChecksums(byte[] cardImage)
    {
        WriteBlockChecksum(cardImage, GlobalOptionsOffset, 0x10);
        WriteBlockChecksum(cardImage, Slot2RecordOffset, 0x68);
    }

    private static void WriteBlockChecksum(byte[] cardImage, int offset, int length)
    {
        var (sum, other) = ProfileSaveSystem.ComputeDualChecksum(cardImage.AsSpan(offset, length));
        BinaryPrimitives.WriteUInt32LittleEndian(cardImage.AsSpan(offset + length, 4), sum);
        BinaryPrimitives.WriteUInt32LittleEndian(cardImage.AsSpan(offset + length + 4, 4), other);
    }

    /// <summary>
    /// Builds the MIPS-oracle-verified rich card image (SHA256 9129e760...) from the production
    /// two-player-names card by writing distinct nonzero values into slot 2 and repairing checksums.
    /// </summary>
    private static byte[] BuildRichValidCardBytes(string directory)
    {
        string basePath = SaveRetailTwoPlayerProfile(directory);
        byte[] image = File.ReadAllBytes(basePath);
        new byte[] { 0x09, 0x02, 0x03, 0x04, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x02, 0x03, 0x01, 0x02, 0x03, 0x04 }
            .CopyTo(image, Slot2RecordOffset + 0x34);
        new byte[] { 0x00, 0x01, 0x01, 0x01, 0x05, 0x01, 0x07, 0x01, 0x02 }
            .CopyTo(image, Slot2RecordOffset + 0x44);
        byte[] options = { 0x3F, 0x3E, 0x3D, 0x00, 0x03, 0x02, 0x00, 0x01 };
        options.CopyTo(image, Slot2RecordOffset + 0x54);
        options.CopyTo(image, GlobalOptionsOffset + 4);
        WriteChecksums(image);
        Assert.Equal(RichValidCardSha256, Convert.ToHexString(SHA256.HashData(image)).ToLowerInvariant());
        return image;
    }

    /// <summary>The rich card with its own VAGM bytes (block +5) in the global options and in slot 2.</summary>
    internal static string WriteCardWithVagmWords(string directory, byte global, byte slot2)
    {
        byte[] image = BuildRichValidCardBytes(directory);
        image[GlobalOptionsOffset + 5] = global;
        image[Slot2RecordOffset + 0x55] = slot2;
        WriteChecksums(image);
        string path = Path.Combine(directory, $"vagm-{global:X2}-{slot2:X2}.mcr");
        File.WriteAllBytes(path, image);
        return path;
    }

    private static byte[] BuildFormattedCard(params (int Slot, string Name)[] files)
    {
        byte[] image = new byte[MemoryCardImage.SizeBytes];
        void FrameWrite(int sector, byte[] body)
        {
            byte[] full = new byte[0x80];
            Array.Copy(body, full, body.Length);
            byte xor = 0;
            for (int i = 0; i < 0x7F; i++) xor ^= full[i];
            full[0x7F] = xor;
            Array.Copy(full, 0, image, sector * 0x80, 0x80);
        }
        FrameWrite(0, System.Text.Encoding.ASCII.GetBytes("MC"));
        for (int s = 1; s < 16; s++)
            FrameWrite(s, new byte[] { 0xA0, 0, 0, 0, 0, 0, 0, 0, 0xFF, 0xFF });
        foreach (var (slot, name) in files)
        {
            byte[] entry = new byte[0x80];
            entry[0] = 0x51;
            BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(4), 0x2000);
            BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(8), 0xFFFF);
            System.Text.Encoding.ASCII.GetBytes(name).CopyTo(entry, 10);
            FrameWrite(slot, entry);
        }
        return image;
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
        Assert.True(flow.Saves.CardArmed);
        Assert.Equal(0, flow.FrontEnd.GetMenuByte(flow.FrontEnd.ActiveMenu));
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
            Assert.True(flow.Saves.CardArmed);
            string before = flow.FrontEnd.PlayerName(0);
            flow.HandleKey(Enter);

            Assert.Equal(MenuScreen.Hub, flow.Screen);
            Assert.Equal(PrecinctAssaultMenus.Hub1P, flow.FrontEnd.ActiveMenu);
            Assert.NotEqual(before, flow.FrontEnd.PlayerName(0));
            Assert.Equal(1, flow.FrontEnd.Session.Players);
            Assert.Equal(1, flow.FrontEnd.Session.Split);
            Assert.Equal(0, flow.FrontEnd.RowClear);
            Assert.False(flow.Saves.CardArmed);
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
            // func_8008125C writes each unlock byte only when nonzero (0x80081718/0x80081758/0x80081798).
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
            Assert.False(flow.Saves.CardArmed);
            Assert.Equal(0, flow.FrontEnd.RowClear);
        }
        finally { Directory.Delete(directory, true); }
    }

    /// <summary>
    /// Verifies every restored field of func_8008125C against the MIPS-oracle rich valid card
    /// (SHA256 9129e760...) with distinct nonzero values across all session words, interleaved loadout,
    /// zero-gated unlocks/flags, five PA maps, progress clamp, audio/stereo/presets/rumble, and mode routing.
    /// </summary>
    [Fact]
    public void LoadRestoresRichValidCardWithDistinctNonzeroValues()
    {
        string directory = Directory.CreateTempSubdirectory("fc-load-rich").FullName;
        try
        {
            byte[] richBytes = BuildRichValidCardBytes(directory);
            string cardPath = Path.Combine(directory, "rich.mcr");
            File.WriteAllBytes(cardPath, richBytes);

            var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level,
                TextWriter.Null, TextWriter.Null, memoryCard: MemoryCardImage.Open(cardPath, TextWriter.Null));
            var mixer = new SoundMixer();
            flow.FrontEndMixer = mixer;
            // Distinct pre-load state so no assertion can pass from boot defaults.
            flow.FrontEnd.Session.PlayerOption = 0;
            flow.FrontEnd.Session.PlayerOption2 = 1;
            flow.FrontEnd.Session.Players = 1;
            flow.FrontEnd.Session.Split = 1;
            flow.FrontEnd.RowClear = 1;
            for (int i = 0; i < 6; i++) flow.FrontEnd.Session.Loadout[i] = 0x50 + i;
            flow.FrontEnd.Session.LoadoutColumnUnlocked[0] = 0;
            flow.FrontEnd.Session.LoadoutColumnUnlocked[1] = 0;
            flow.FrontEnd.Session.LoadoutColumnUnlocked[2] = 0;
            Assert.False(flow.Menu.Entries[2].Enabled);
            Assert.False(flow.Menu.Entries[5].Enabled);

            OpenLoadFromMain(flow);
            Frame(flow, 90);
            Assert.Equal(PrecinctAssaultMenus.ProfileLoad, flow.FrontEnd.ActiveMenu);
            Assert.Equal(1, flow.FrontEnd.UiHold);
            flow.HandleKey(Down); flow.HandleKey(Down);
            flow.HandleKey(Enter);

            var fe = flow.FrontEnd;
            var s = fe.Session;
            Assert.Equal(MenuScreen.Hub, flow.Screen);
            Assert.Equal(PrecinctAssaultMenus.SetupNoSplit, fe.ActiveMenu);
            Assert.Equal(0, fe.GetMenuByte(PrecinctAssaultMenus.SetupNoSplit + 5)); // visible = 0 (2P Crime War)
            Assert.Equal(0, fe.GetMenuByte(0x800A377D)); // gAudioOptionsMenuMode = 0 (2P)
            Assert.Equal("Qlay 1", fe.PlayerName(0));
            Assert.Equal("Omay 2", fe.PlayerName(1));
            // Verified 0x3E/0x3F/0x4C/0x44 session mappings (asm/us/main.s:131421-131450)
            Assert.Equal(2, s.PlayerOption);   // record[0x3E] -> session+0x08
            Assert.Equal(3, s.PlayerOption2);  // record[0x3F] -> session+0x98
            Assert.Equal(2, s.Players);        // record[0x4C] -> session+0x0C
            Assert.Equal(0, s.Split);          // record[0x44] -> session+0x5C
            // Interleaved loadout: record[0x38..0x3D] = 1,2,3,4,5,6 -> physical +28..+3C = 1,3,5,2,4,6
            Assert.Equal(new[] { 1, 3, 5, 2, 4, 6 }, s.Loadout);
            // Nonzero unlocks replace live words
            Assert.Equal(new[] { 2, 3, 4 }, s.LoadoutColumnUnlocked);
            // Crime War progress 9 clamps SelectedMission/ListMax to 7, ListMin = 0, ListCount = 8, ListMode = 0
            Assert.Equal(9, fe.CrimeWarProgress);
            Assert.Equal(9, fe.SavedCrimeWarProgress);
            Assert.Equal(7, fe.SelectedMission);
            Assert.Equal(0, fe.ListMin);
            Assert.Equal(7, fe.ListMax);
            Assert.Equal(8, fe.ListCount);
            Assert.Equal(0, fe.ListMode);
            // Unconditional + zero-gated flags
            Assert.Equal(1, fe.FrontEndListFlag);
            Assert.Equal(5, fe.PlayerWrapLimit);
            Assert.Equal(1, fe.PausedMenuFlag);
            Assert.Equal(1, fe.LockedMenuFlag);
            Assert.Equal(1, fe.BriefingShown);
            Assert.Equal(1, fe.CrimeWarRulesShown);
            Assert.Equal(0, fe.RowClear);
            Assert.Equal(0, fe.UnlockFlag);
            // RouteMode refreshed MainMenu unlocks (entries 2 and 5 enabled)
            Assert.True(flow.Menu.Entries[2].Enabled);
            Assert.True(flow.Menu.Entries[5].Enabled);
            // Five PA maps: 0..3 from record[0x40..0x43] = 1,2,3,4; map 4 from record[0x4A] = 7
            var maps = PrecinctAssaultData.PrecinctAssaultMissionList;
            Assert.Equal(new byte[] { 1, 2, 3, 4, 7 }, maps.Select(m => fe.RecordState[m]).ToArray());
            Assert.Equal(new byte[] { 1, 2, 3, 4, 7 }, maps.Select(m => fe.RecordState2[m]).ToArray());
            // Audio / stereo / presets / rumble (real SoundMixer + MenuFlow adapter)
            IProfileOptionTarget options = flow;
            Assert.False(mixer.StereoSoundMode);
            Assert.Equal(0, options.StereoSoundMode);
            Assert.Equal(0x3F, mixer.MusicVolume);
            Assert.Equal(0x3E, mixer.VagmVolumeSetting);
            Assert.Equal(0x3D, mixer.VoiceVolumeBase);
            Assert.Equal(3, flow.ControllerPresetIndex(0));
            Assert.Equal(2, flow.ControllerPresetIndex(1));
            Assert.Equal(0, options.PadRumbleEnabled(0));
            Assert.Equal(1, options.PadRumbleEnabled(1));
            Assert.False(flow.Saves.CardArmed);
        }
        finally { Directory.Delete(directory, true); }
    }

    /// <summary>
    /// Zero control: zero bytes in 0x35..0x37 (unlocks) and 0x45/0x48/0x49/0x4B (list/wrap/paused/locked)
    /// must leave existing live values unchanged, while unconditional 0x46/0x47 (briefing/rules) overwrite to 0.
    /// </summary>
    [Fact]
    public void LoadPreservesLiveWordsWhenZeroGatedRecordBytesAreZero()
    {
        string directory = Directory.CreateTempSubdirectory("fc-load-zero-gate").FullName;
        try
        {
            byte[] card = BuildRichValidCardBytes(directory);
            // Clear all 7 zero-gated bytes AND unconditional briefing/rules (0x46, 0x47).
            card[Slot2RecordOffset + 0x35] = 0;
            card[Slot2RecordOffset + 0x36] = 0;
            card[Slot2RecordOffset + 0x37] = 0;
            card[Slot2RecordOffset + 0x45] = 0;
            card[Slot2RecordOffset + 0x46] = 0;
            card[Slot2RecordOffset + 0x47] = 0;
            card[Slot2RecordOffset + 0x48] = 0;
            card[Slot2RecordOffset + 0x49] = 0;
            card[Slot2RecordOffset + 0x4B] = 0;
            WriteChecksums(card);

            string cardPath = Path.Combine(directory, "zero-gate.mcr");
            File.WriteAllBytes(cardPath, card);
            var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level,
                TextWriter.Null, TextWriter.Null, memoryCard: MemoryCardImage.Open(cardPath, TextWriter.Null));
            var fe = flow.FrontEnd;
            fe.Session.LoadoutColumnUnlocked[0] = 7;
            fe.Session.LoadoutColumnUnlocked[1] = 8;
            fe.Session.LoadoutColumnUnlocked[2] = 9;
            fe.FrontEndListFlag = 1;
            fe.PlayerWrapLimit = 4;
            fe.PausedMenuFlag = 1;
            fe.LockedMenuFlag = 1;
            fe.BriefingShown = 1;
            fe.CrimeWarRulesShown = 1;

            OpenLoadFromMain(flow);
            Frame(flow, 90);
            flow.HandleKey(Down); flow.HandleKey(Down);
            flow.HandleKey(Enter);

            Assert.Equal(new[] { 7, 8, 9 }, fe.Session.LoadoutColumnUnlocked);
            Assert.Equal(1, fe.FrontEndListFlag);
            Assert.Equal(4, fe.PlayerWrapLimit);
            Assert.Equal(1, fe.PausedMenuFlag);
            Assert.Equal(1, fe.LockedMenuFlag);
            // Unconditional loads overwrite to 0:
            Assert.Equal(0, fe.BriefingShown);
            Assert.Equal(0, fe.CrimeWarRulesShown);
        }
        finally { Directory.Delete(directory, true); }
    }

    /// <summary>
    /// Verifies signed negative Crime War progress clamp (0xFE -> selected/max 0), signed negative preset
    /// (0xFF = -1 -> clamped 0, distinguishing lb from lbu), volume clamping to 0x7F, 1P Crime War routing
    /// (visible = 1, audio mode = 1), and 2P Precinct Assault routing with fifth-map unlock (UnlockFlag = 1).
    /// </summary>
    [Fact]
    public void LoadHandlesNegativeProgressSignedPresetsClampsAndPrecinctAssaultRouting()
    {
        string directory = Directory.CreateTempSubdirectory("fc-load-edge").FullName;
        try
        {
            // Part A: negative progress 0xFE (-2), signed preset 0xFF (-1) & 5, volume > 0x7F, 1P Crime War.
            byte[] cardA = BuildRichValidCardBytes(directory);
            cardA[Slot2RecordOffset + 0x34] = 0xFE; // (sbyte)-2
            cardA[Slot2RecordOffset + 0x45] = 0;    // FrontEndListFlag = 0
            cardA[Slot2RecordOffset + 0x4C] = 1;    // 1P
            new byte[] { 0x90, 0x00, 0xA0, 1, 0xFF, 0x05, 0x02, 0x00 }.CopyTo(cardA, Slot2RecordOffset + 0x54);
            WriteChecksums(cardA);
            string pathA = Path.Combine(directory, "edge-a.mcr");
            File.WriteAllBytes(pathA, cardA);

            var flowA = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level,
                TextWriter.Null, TextWriter.Null, memoryCard: MemoryCardImage.Open(pathA, TextWriter.Null));
            var mixerA = new SoundMixer();
            flowA.FrontEndMixer = mixerA;
            flowA.ApplyControllerPreset(0, 2); // distinct non-zero pre-load preset
            OpenLoadFromMain(flowA);
            Frame(flowA, 90);
            flowA.HandleKey(Down); flowA.HandleKey(Down);
            flowA.HandleKey(Enter);

            Assert.Equal(PrecinctAssaultMenus.SetupNoSplit, flowA.FrontEnd.ActiveMenu);
            Assert.Equal(1, flowA.FrontEnd.GetMenuByte(PrecinctAssaultMenus.SetupNoSplit + 5)); // visible = 1 (1P)
            Assert.Equal(1, flowA.FrontEnd.GetMenuByte(0x800A377D)); // gAudioOptionsMenuMode = 1
            Assert.Equal(0xFE, flowA.FrontEnd.CrimeWarProgress);
            Assert.Equal(0xFE, flowA.FrontEnd.SavedCrimeWarProgress);
            Assert.Equal(0, flowA.FrontEnd.SelectedMission);
            Assert.Equal(0, flowA.FrontEnd.ListMin);
            Assert.Equal(0, flowA.FrontEnd.ListMax);
            Assert.Equal(0, flowA.ControllerPresetIndex(0)); // (sbyte)0xFF == -1 -> clamped 0, NOT 3!
            Assert.Equal(3, flowA.ControllerPresetIndex(1)); // (sbyte)5 -> clamped 3
            Assert.Equal(0x7F, mixerA.MusicVolume);
            Assert.Equal(0x00, mixerA.VagmVolumeSetting);
            Assert.Equal(0x7F, mixerA.VoiceVolumeBase);
            Assert.True(mixerA.StereoSoundMode);
            IProfileOptionTarget optA = flowA;
            Assert.Equal(1, optA.PadRumbleEnabled(0)); // 0x02 normalized to 1
            Assert.Equal(0, optA.PadRumbleEnabled(1));

            // Part B: 2P Precinct Assault with first 4 maps at 10 (unlocks 5th map), map 5 at 7, FrontEndListFlag = 0.
            byte[] cardB = BuildRichValidCardBytes(directory);
            new byte[] { 10, 10, 10, 10 }.CopyTo(cardB, Slot2RecordOffset + 0x40);
            cardB[Slot2RecordOffset + 0x44] = 1; // Split = 1 (PA)
            cardB[Slot2RecordOffset + 0x45] = 0; // FrontEndListFlag = 0 so map 5 keeps 7
            cardB[Slot2RecordOffset + 0x4A] = 7; // 5th map = 7
            cardB[Slot2RecordOffset + 0x4C] = 2; // 2P
            WriteChecksums(cardB);
            string pathB = Path.Combine(directory, "edge-b.mcr");
            File.WriteAllBytes(pathB, cardB);

            var flowB = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level,
                TextWriter.Null, TextWriter.Null, memoryCard: MemoryCardImage.Open(pathB, TextWriter.Null));
            flowB.FrontEnd.PrecinctProgress = 4;
            flowB.FrontEnd.Ready[0] = 1;
            flowB.FrontEnd.Ready[1] = 1;
            OpenLoadFromMain(flowB);
            Frame(flowB, 90);
            flowB.HandleKey(Down); flowB.HandleKey(Down);
            flowB.HandleKey(Enter);

            Assert.Equal(MenuScreen.Hub, flowB.Screen);
            Assert.Equal(PrecinctAssaultMenus.Hub2PSplit, flowB.FrontEnd.ActiveMenu);
            Assert.Equal(0, flowB.FrontEnd.PrecinctProgress);
            Assert.Equal(1, flowB.FrontEnd.UnlockFlag);
            Assert.Equal(4, flowB.FrontEnd.ListMax);
            Assert.Equal(5, flowB.FrontEnd.ListCount);
            Assert.Equal(1, flowB.FrontEnd.ListMode);
            Assert.Equal(new[] { 0, 0 }, flowB.FrontEnd.Ready);
            Assert.Equal(0, flowB.FrontEnd.GetMenuByte(0x800A377D));
            var maps = PrecinctAssaultData.PrecinctAssaultMissionList;
            Assert.Equal(new byte[] { 10, 10, 10, 10, 7 }, maps.Select(m => flowB.FrontEnd.RecordState[m]).ToArray());
            Assert.Equal(new byte[] { 10, 10, 10, 10, 7 }, maps.Select(m => flowB.FrontEnd.RecordState2[m]).ToArray());
        }
        finally { Directory.Delete(directory, true); }
    }

    /// <summary>
    /// Verifies Load-page (page 0) transfer messages, UiHold gating, status-line blink, and Escape back
    /// against MIPS-oracle observations for empty formatted, full, corrupt, missing, and valid cards.
    /// </summary>
    [Fact]
    public void LoadPageMessagesStatusLineAndUiHoldMatchRetailOracle()
    {
        string directory = Directory.CreateTempSubdirectory("fc-load-ui").FullName;
        try
        {
            // 1. Empty formatted card: UiHold = 0, Message = 0x3782, Info = 0, StatusLine = (0, 0x3908).
            string emptyPath = Path.Combine(directory, "empty.mcr");
            File.WriteAllBytes(emptyPath, BuildFormattedCard());
            var emptyFlow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level,
                TextWriter.Null, TextWriter.Null, memoryCard: MemoryCardImage.Open(emptyPath, TextWriter.Null));
            OpenLoadFromMain(emptyFlow);
            Frame(emptyFlow, 90);
            Assert.Equal(0, emptyFlow.FrontEnd.UiHold);
            Assert.Equal(1, emptyFlow.FrontEnd.UiInteractionEnabled);
            Assert.Equal(0x3782, emptyFlow.Saves.Message);
            Assert.Equal(0, emptyFlow.Saves.Info);
            Assert.Equal(new[] { 0, 0x3908 }, emptyFlow.Saves.StatusLine);

            // 2. Full formatted card with no save file: UiHold = 0, Message = 0x3782 (NOT Save's 0x37B4).
            var fullFiles = Enumerable.Range(1, 15).Select(i => (i, $"BASLUS-{i:D5}")).ToArray();
            string fullPath = Path.Combine(directory, "full.mcr");
            File.WriteAllBytes(fullPath, BuildFormattedCard(fullFiles));
            var fullFlow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level,
                TextWriter.Null, TextWriter.Null, memoryCard: MemoryCardImage.Open(fullPath, TextWriter.Null));
            OpenLoadFromMain(fullFlow);
            Frame(fullFlow, 90);
            Assert.Equal(0, fullFlow.FrontEnd.UiHold);
            Assert.Equal(0x3782, fullFlow.Saves.Message);
            Assert.Equal(new[] { 0, 0x3908 }, fullFlow.Saves.StatusLine);

            // 3. Corrupt save file: UiHold = 0, Message = 0x376E (NOT Save's 0x37C8), StatusLine = (0, 0x3908).
            byte[] corruptBytes = BuildRichValidCardBytes(directory);
            corruptBytes[Slot2RecordOffset + 10] ^= 0xFF; // corrupt slot 2 without updating checksum
            string corruptPath = Path.Combine(directory, "corrupt.mcr");
            File.WriteAllBytes(corruptPath, corruptBytes);
            var corruptFlow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level,
                TextWriter.Null, TextWriter.Null, memoryCard: MemoryCardImage.Open(corruptPath, TextWriter.Null));
            OpenLoadFromMain(corruptFlow);
            Frame(corruptFlow, 90);
            Assert.Equal(0, corruptFlow.FrontEnd.UiHold);
            Assert.Equal(0x376E, corruptFlow.Saves.Message);
            Assert.Equal(new[] { 0, 0x3908 }, corruptFlow.Saves.StatusLine);

            // 4. Valid card: status line on empty slot 0 stays (0x44C, 0x3908); occupied slot 2 blinks 0x44C <-> 0x3912 on clock bit 9.
            byte[] validBytes = BuildRichValidCardBytes(directory);
            string validPath = Path.Combine(directory, "valid.mcr");
            File.WriteAllBytes(validPath, validBytes);
            var validFlow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level,
                TextWriter.Null, TextWriter.Null, memoryCard: MemoryCardImage.Open(validPath, TextWriter.Null));
            OpenLoadFromMain(validFlow);
            Frame(validFlow, 90);
            Assert.Equal(1, validFlow.FrontEnd.UiHold);
            Assert.Equal(0, validFlow.Saves.Message);
            validFlow.Saves.UpdateDetailScreen(0);
            Assert.Equal(new[] { 0x44C, 0x3908 }, validFlow.Saves.StatusLine);
            validFlow.Saves.UpdateDetailScreen(0x200);
            Assert.Equal(new[] { 0x44C, 0x3908 }, validFlow.Saves.StatusLine); // slot 0 empty: never blinks 0x3912

            validFlow.HandleKey(Down); validFlow.HandleKey(Down); // slot 2 occupied
            validFlow.Saves.UpdateDetailScreen(0);
            Assert.Equal(new[] { 0x44C, 0x3908 }, validFlow.Saves.StatusLine);
            validFlow.Saves.UpdateDetailScreen(0x200);
            Assert.Equal(new[] { 0x3912, 0x3908 }, validFlow.Saves.StatusLine);

            // Escape from Load returns to Main menu and releases the armed card transfer.
            validFlow.HandleKey(Escape);
            Assert.Equal(MenuScreen.Main, validFlow.Screen);
            Assert.Equal(PrecinctAssaultMenus.MainMenu, validFlow.FrontEnd.ActiveMenu);
            Assert.False(validFlow.Saves.CardArmed);
        }
        finally { Directory.Delete(directory, true); }
    }

    /// <summary>
    /// Verifies func_80080984 setter call order (asm/us/main.s:130385-130442) through the real
    /// ProfileSaveSystem Load confirm path: stereo, SFX, VAGM, voice, rumble(0), rumble(1), preset(0), preset(1).
    /// </summary>
    [Fact]
    public void ApplySelectedProfileCallsOptionSettersInRetailOrder()
    {
        string directory = Directory.CreateTempSubdirectory("fc-load-order").FullName;
        try
        {
            byte[] richBytes = BuildRichValidCardBytes(directory);
            string cardPath = Path.Combine(directory, "order.mcr");
            File.WriteAllBytes(cardPath, richBytes);

            var fe = new PrecinctAssaultFrontEnd();
            fe.Panels.SetupDescriptors();
            var card = new MemoryCardManager(MemoryCardImage.Open(cardPath, TextWriter.Null));
            var recorder = new RecordingOptionTarget();
            var saves = new ProfileSaveSystem(fe, card, _ => null, recorder);

            fe.Panels.Activate(PrecinctAssaultMenus.MainMenu, false);
            fe.Panels.Activate(PrecinctAssaultMenus.ProfileLoad, true);
            for (int i = 0; i < 90; i++)
            {
                saves.UpdateDetailScreen(i * 5);
                card.VBlank();
            }
            saves.HandleInput(5); // slot 1
            saves.HandleInput(5); // slot 2
            saves.HandleInput(3); // accept -> ApplySelectedProfile

            Assert.Equal(new[]
            {
                "stereo:0",
                "sfx:63",
                "vagm:62",
                "voice:61",
                "rumble:0:0",
                "rumble:1:1",
                "preset:0:3",
                "preset:1:2",
                "vagm-start:1",   // gApplySavedAudioSettings.c:55-58, volume 0x40 and no active stream
            }, recorder.Calls);
        }
        finally { Directory.Delete(directory, true); }
    }

    /// <summary>
    /// Verifies boot profile transfer (gGameMain.c:222-235, gStepBootProfileTransfer.c:25-44,
    /// gApplySavedOptionsIfValid.c:32-39) across all six MIPS-oracle card states: rich valid card
    /// (applies global +0x40C options without modifying session/names, and carries into FrontEndMixer),
    /// corrupt options block, corrupt slot-2 record only (whole-image checksum failure skips
    /// ApplySavedOptionsIfValid), empty formatted card, unformatted card, and no card.
    /// </summary>
    [Fact]
    public void BootProfileTransferMatchesRetailOracleAcrossValidCorruptEmptyUnformattedAndMissingCards()
    {
        string directory = Directory.CreateTempSubdirectory("fc-boot-transfer").FullName;
        try
        {
            byte[] richCard = BuildRichValidCardBytes(directory);
            string richPath = Path.Combine(directory, "rich.mcr");
            File.WriteAllBytes(richPath, richCard);

            // 1. Rich valid card: applies global +0x40C options (3F/3E/3D, stereo=0, presets 3/2, rumble 0/1)
            // without touching names/session, waits out the retail 0x5DC-tick (300 vblank) minimum deadline
            // (gGameMain.c:227-230, gMcWatchdogTick.c:60 -> gFrameCallback.c:60), releases card, and syncs
            // into attached SoundMixer.
            var richFlow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null,
                memoryCard: MemoryCardImage.Open(richPath, TextWriter.Null));
            int richSteps = richFlow.RunBootProfileTransfer();
            Assert.Equal(300, richSteps);
            Assert.Equal(0x5DC, richFlow.FrameTickCounter);
            Assert.True(richFlow.Saves.IsBootProfileTransferDone);
            Assert.Equal(3, richFlow.Saves.BootTransferState);
            Assert.False(richFlow.Saves.CardArmed);
            Assert.Equal(PrecinctAssaultMenus.MainMenu, richFlow.FrontEnd.ActiveMenu);
            Assert.Equal(1, richFlow.FrontEnd.UiHold);
            Assert.Equal(1, richFlow.FrontEnd.UiInteractionEnabled);
            Assert.Equal(2, richFlow.Saves.Context[0x200]); // state 2 (idle)
            Assert.Equal(0, richFlow.Saves.Context[0x201]); // operation 0
            Assert.Equal(1, richFlow.Saves.Context[0x205]); // file valid
            Assert.Equal(1, richFlow.Saves.Context[0x923]); // options block valid
            // Boot transfer only applies global +0x40C options, NOT slot 2's names or session:
            Assert.Equal("Play 1", richFlow.FrontEnd.PlayerName(0));
            Assert.Equal(0, richFlow.FrontEnd.Session.Players);
            IProfileOptionTarget richOpts = richFlow;
            Assert.Equal(0x3F, richOpts.SfxVolume);
            Assert.Equal(0x3E, richOpts.VagmVolume);
            Assert.Equal(0x3D, richOpts.VoiceVolume);
            Assert.Equal(0, richOpts.StereoSoundMode);
            Assert.Equal(3, richFlow.ControllerPresetIndex(0));
            Assert.Equal(2, richFlow.ControllerPresetIndex(1));
            Assert.Equal(0, richOpts.PadRumbleEnabled(0));
            Assert.Equal(1, richOpts.PadRumbleEnabled(1));
            // A SoundMixer attached after boot (Program.cs order) inherits the boot-loaded audio/stereo words:
            var bootMixer = new SoundMixer();
            richFlow.FrontEndMixer = bootMixer;
            Assert.Equal(0x3F, bootMixer.MusicVolume);
            Assert.Equal(0x3E, bootMixer.VagmVolumeSetting);
            Assert.Equal(0x3D, bootMixer.VoiceVolumeBase);
            Assert.False(bootMixer.StereoSoundMode);

            // 2. Corrupt global options block: ImageValid == 0, FileStatus == 2, boot defaults preserved.
            byte[] corruptOpt = (byte[])richCard.Clone();
            corruptOpt[GlobalOptionsOffset + 4] ^= 0xFF;
            string corruptOptPath = Path.Combine(directory, "corrupt-opt.mcr");
            File.WriteAllBytes(corruptOptPath, corruptOpt);
            var corruptOptFlow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null,
                memoryCard: MemoryCardImage.Open(corruptOptPath, TextWriter.Null));
            corruptOptFlow.RunBootProfileTransfer();
            Assert.Equal(3, corruptOptFlow.Saves.BootTransferState);
            Assert.Equal(2, corruptOptFlow.Saves.Context[0x205]);
            Assert.Equal(0, corruptOptFlow.Saves.Context[0x923]);
            Assert.Equal(0x40, corruptOptFlow.VolumeWord(1));
            Assert.Equal(0, corruptOptFlow.ControllerPresetIndex(0));

            // 3. Corrupt slot-2 record ONLY (options block still valid, ImageValid == 1):
            // Retail gVerifySaveImageChecksums returns 0 -> gApplySavedOptionsIfValid is NOT called!
            byte[] corruptSlot = (byte[])richCard.Clone();
            corruptSlot[Slot2RecordOffset + 10] ^= 0xFF;
            string corruptSlotPath = Path.Combine(directory, "corrupt-slot.mcr");
            File.WriteAllBytes(corruptSlotPath, corruptSlot);
            var corruptSlotFlow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null,
                memoryCard: MemoryCardImage.Open(corruptSlotPath, TextWriter.Null));
            corruptSlotFlow.RunBootProfileTransfer();
            Assert.Equal(3, corruptSlotFlow.Saves.BootTransferState);
            Assert.Equal(2, corruptSlotFlow.Saves.Context[0x205]);
            Assert.Equal(1, corruptSlotFlow.Saves.Context[0x923]);
            Assert.Equal(0x40, corruptSlotFlow.VolumeWord(1));
            Assert.Equal(0, corruptSlotFlow.ControllerPresetIndex(0));

            // 4. Empty formatted card: completes cleanly, FileStatus == 0, boot defaults preserved.
            string emptyPath = Path.Combine(directory, "empty.mcr");
            File.WriteAllBytes(emptyPath, BuildFormattedCard());
            var emptyFlow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null,
                memoryCard: MemoryCardImage.Open(emptyPath, TextWriter.Null));
            emptyFlow.RunBootProfileTransfer();
            Assert.Equal(3, emptyFlow.Saves.BootTransferState);
            Assert.Equal(2, emptyFlow.Saves.Context[0x200]);
            Assert.Equal(0, emptyFlow.Saves.Context[0x205]);
            Assert.False(emptyFlow.Saves.CardArmed);
            Assert.Equal(0x40, emptyFlow.VolumeWord(1));

            // 5. Unformatted card: completes cleanly, does not leave MemoryCardPrompt active on MainMenu.
            string unfmtPath = Path.Combine(directory, "unfmt.mcr");
            File.WriteAllBytes(unfmtPath, new byte[MemoryCardImage.SizeBytes]);
            var unfmtFlow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null,
                memoryCard: MemoryCardImage.Open(unfmtPath, TextWriter.Null));
            unfmtFlow.RunBootProfileTransfer();
            Assert.Equal(3, unfmtFlow.Saves.BootTransferState);
            Assert.Equal(3, unfmtFlow.Saves.Context[0x200]);
            Assert.False(unfmtFlow.Saves.CardArmed);
            Assert.Equal(PrecinctAssaultMenus.MainMenu, unfmtFlow.FrontEnd.ActiveMenu);
            Assert.Equal(MenuScreen.Main, unfmtFlow.Screen);

            // 6. No card inserted: completes cleanly, state 0, boot defaults preserved, still waits 0x5DC ticks.
            var noCardFlow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);
            int noCardSteps = noCardFlow.RunBootProfileTransfer();
            Assert.Equal(300, noCardSteps);
            Assert.Equal(0x5DC, noCardFlow.FrameTickCounter);
            Assert.Equal(3, noCardFlow.Saves.BootTransferState);
            Assert.Equal(0, noCardFlow.Saves.Context[0x200]);
            Assert.False(noCardFlow.Saves.CardArmed);
            Assert.Equal(PrecinctAssaultMenus.MainMenu, noCardFlow.FrontEnd.ActiveMenu);
        }
        finally { Directory.Delete(directory, true); }
    }

    /// <summary>
    /// Verifies retail gGameMain.c:227-230 (asm/us/main.s:119048-119065) deadline boundary behavior
    /// (s0 = gFrameTickCounter + 0x5DC; while (gFrameTickCounter &lt; s0 || !done)) through the real
    /// MenuFlow + MemoryCardManager + MemoryCardImage production path:
    /// - completion 1 vblank below 0x5DC (299) still holds until 300 vblanks (0x5DC ticks);
    /// - completion at exact 0x5DC (300) exits at 300 vblanks (0x5DC ticks);
    /// - completion 1 vblank above 0x5DC (301) continues past 300 and exits at 301 vblanks (0x5DC + 5 ticks);
    /// - nonzero starting FrameTickCounter captures start + 0x5DC relative to start, not literal 0x5DC.
    /// Independently derived op count for rich valid card: 34 BIOS ops (new-card CardInfo, Write 0x3F,
    /// CardInfo, CardLoad, 16 system-area ReadSectors, CardInfo dispatch, 13 file ReadSectors).
    /// </summary>
    [Fact]
    public void BootProfileTransferDeadlineBoundaryAndNonzeroStartMatchRetailTicks()
    {
        string directory = Directory.CreateTempSubdirectory("fc-boot-deadline").FullName;
        try
        {
            byte[] richCard = BuildRichValidCardBytes(directory);
            string richPath = Path.Combine(directory, "rich.mcr");
            File.WriteAllBytes(richPath, richCard);

            // 33 ops * 8 vblanks + final op (34th) delay => total transfer completion vblank:
            // 264 + 35 = 299 (below 300), 264 + 36 = 300 (equal), 264 + 37 = 301 (above). All < 0x3D watchdog.
            foreach (var (finalOpDelay, expectedSteps, expectedTicks) in new[]
            {
                (35, 300, 0x5DC),
                (36, 300, 0x5DC),
                (37, 301, 0x5DC + MenuFlow.FrameTickStep),
            })
            {
                var delayed = new DelayedCardBios(MemoryCardImage.Open(richPath, TextWriter.Null),
                    opIndex => opIndex == 34 ? finalOpDelay : 8);
                var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null,
                    memoryCard: delayed);
                int steps = flow.RunBootProfileTransfer();
                Assert.Equal(expectedSteps, steps);
                Assert.Equal(expectedTicks, flow.FrameTickCounter);
                Assert.True(flow.Saves.IsBootProfileTransferDone);
                Assert.Equal(3, flow.Saves.BootTransferState);
                Assert.False(flow.Saves.CardArmed);
                Assert.Equal(0x3F, flow.VolumeWord(1));
                Assert.Equal(0x3E, flow.VolumeWord(2));
                Assert.Equal(0x3D, flow.VolumeWord(3));
            }

            // Nonzero starting FrameTickCounter: 7 front-end frames advance FrameTickCounter to 35;
            // deadline must be 35 + 0x5DC = 1535 (300 boot vblanks), not literal 0x5DC (1500).
            var offsetFlow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null,
                memoryCard: MemoryCardImage.Open(richPath, TextWriter.Null));
            Frame(offsetFlow, 7);
            Assert.Equal(35, offsetFlow.FrameTickCounter);
            int offsetSteps = offsetFlow.RunBootProfileTransfer();
            Assert.Equal(300, offsetSteps);
            Assert.Equal(35 + 0x5DC, offsetFlow.FrameTickCounter);
            Assert.True(offsetFlow.Saves.IsBootProfileTransferDone);
            Assert.False(offsetFlow.Saves.CardArmed);
            Assert.Equal(0x3F, offsetFlow.VolumeWord(1));
        }
        finally { Directory.Delete(directory, true); }
    }

    /// <summary>
    /// Proves that an incomplete boot transfer past the former host-only 600-step cap is NOT released
    /// early as though complete: 34 BIOS ops * 20 vblanks/op (&lt; 0x3D watchdog) = 680 vblanks &gt; 600.
    /// Retail gGameMain.c:228 loops while (gFrameTickCounter &lt; s0 || gIsBootProfileTransferDone() == 0),
    /// so the transfer must finish at step 680 (3400 ticks), apply global options, and only then release.
    /// </summary>
    [Fact]
    public void BootProfileTransferDoesNotReleaseIncompleteTransferAtFormer600StepCap()
    {
        string directory = Directory.CreateTempSubdirectory("fc-boot-past-600").FullName;
        try
        {
            byte[] richCard = BuildRichValidCardBytes(directory);
            string richPath = Path.Combine(directory, "rich.mcr");
            File.WriteAllBytes(richPath, richCard);

            var slowBios = new DelayedCardBios(MemoryCardImage.Open(richPath, TextWriter.Null), _ => 20);
            var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null,
                memoryCard: slowBios);
            int steps = flow.RunBootProfileTransfer();

            Assert.Equal(680, steps);
            Assert.Equal(680 * MenuFlow.FrameTickStep, flow.FrameTickCounter);
            Assert.True(flow.Saves.IsBootProfileTransferDone);
            Assert.Equal(3, flow.Saves.BootTransferState);
            Assert.False(flow.Saves.CardArmed);
            Assert.Equal(1, flow.Saves.Context[0x205]);
            Assert.Equal(1, flow.Saves.Context[0x923]);
            IProfileOptionTarget opts = flow;
            Assert.Equal(0x3F, opts.SfxVolume);
            Assert.Equal(0x3E, opts.VagmVolume);
            Assert.Equal(0x3D, opts.VoiceVolume);
            Assert.Equal(0, opts.StereoSoundMode);
            Assert.Equal(3, flow.ControllerPresetIndex(0));
            Assert.Equal(2, flow.ControllerPresetIndex(1));
            Assert.Equal(0, opts.PadRumbleEnabled(0));
            Assert.Equal(1, opts.PadRumbleEnabled(1));
        }
        finally { Directory.Delete(directory, true); }
    }

    /// <summary>
    /// Demonstrates bounded termination without a fabricated host cap: an unresponsive card BIOS
    /// triggers retail gMcWatchdogTick (func_80020024, threshold 0x3D = 61 pre-increment -&gt; fires on
    /// vblank 62 with OperationResult = -3), finishing the transfer as no-card/failed while still
    /// honoring the retail 0x5DC-tick (300 vblank) minimum wait.
    /// </summary>
    [Fact]
    public void BootProfileTransferUnresponsiveCardTimesOutViaWatchdogAndSatisfiesDeadline()
    {
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null,
            memoryCard: new SilentCardBios());
        int steps = flow.RunBootProfileTransfer();

        Assert.Equal(300, steps);
        Assert.Equal(0x5DC, flow.FrameTickCounter);
        Assert.True(flow.Saves.IsBootProfileTransferDone);
        Assert.Equal(3, flow.Saves.BootTransferState);
        Assert.Equal(0, flow.Saves.Context[0x200]);
        Assert.False(flow.Saves.CardArmed);
        Assert.Equal(0x40, flow.VolumeWord(1));
    }

    /// <summary>
    /// Verifies that VSync slot-4 chaining (gMcWatchdogTick -&gt; savedCallback = gFrameCallback) does not
    /// double-advance FrameTickCounter during AdvanceFrontEnd when the memory-card callback lock is held,
    /// and that MemoryCardManager.VBlank directly invokes its chained VSync callback only while locked.
    /// </summary>
    [Fact]
    public void VSyncCallbackChainingAdvancesFrameTickOncePerVBlankWhenLockedOrUnlocked()
    {
        int ticks = 0;
        var card = new MemoryCardManager(new SilentCardBios(), savedVSyncCallback: () => ticks += MenuFlow.FrameTickStep);
        card.VBlank();
        Assert.Equal(0, ticks); // unlocked: gMcWatchdogTick not installed
        card.Reset();
        card.VBlank();
        Assert.Equal(MenuFlow.FrameTickStep, ticks); // locked: gMcWatchdogTick chains to savedCallback
        card.ReleaseServices();
        card.VBlank();
        Assert.Equal(MenuFlow.FrameTickStep, ticks); // released: savedCallback cleared

        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);
        Assert.Equal(0, flow.FrameTickCounter);
        Frame(flow, 3);
        Assert.Equal(3 * MenuFlow.FrameTickStep, flow.FrameTickCounter);
        OpenLoadFromMain(flow);
        Assert.True(flow.Saves.CardArmed);
        Frame(flow, 4);
        Assert.Equal(7 * MenuFlow.FrameTickStep, flow.FrameTickCounter); // +5/frame, never +10/frame
    }

    /// <summary>
    /// Boot transfer of a card with a muted global VAGM word (0x00), with the retail FE.MIS and its sound
    /// bank: the word reaches the mixer the host attaches after boot (Program.cs startup order).
    /// <see cref="SavedAudioSettingsTests"/> covers the VAGM stream arms, including the unmuted card.
    /// </summary>
    [RetailFact]
    public void BootProfileTransferCarriesMutedGlobalVagmWordIntoMixerAttachedAfterBoot()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? fePath = disc == null ? null : Path.Combine(disc, "CW", "FE.MIS");
        if (fePath == null || !File.Exists(fePath))
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
            return;
        }
        string directory = Directory.CreateTempSubdirectory("fc-boot-vagm-muted").FullName;
        try
        {
            byte[] card = BuildRichValidCardBytes(directory);
            card[GlobalOptionsOffset + 5] = 0x00; // global VAGM = 0
            WriteBlockChecksum(card, GlobalOptionsOffset, 0x10);
            string cardPath = Path.Combine(directory, "boot-muted.mcr");
            File.WriteAllBytes(cardPath, card);

            var flow = new MenuFlow(fePath, SceneKind.Level, TextWriter.Null, TextWriter.Null,
                memoryCard: MemoryCardImage.Open(cardPath, TextWriter.Null));
            flow.RunBootProfileTransfer();
            Assert.Equal(0, flow.VolumeWord(2));

            var mixer = new SoundMixer(SoundBank.FromMisFile(fePath), MenuMusic.SampleRate);
            flow.FrontEndMixer = mixer;
            Assert.Equal(0, mixer.VagmVolumeSetting);
            Assert.Equal(0x3F, mixer.MusicVolume);
            Assert.Equal(0x3D, mixer.VoiceVolumeBase);
            Assert.False(mixer.StereoSoundMode);
            // The module-load start refuses a zero volume word (gStartVagmAudioStream.c:58), so the call
            // gate D_8009F6DC keeps its initial 0.
            Assert.Equal(0, mixer.VagmCallGate);
            // gApplySavedAudioSettings never calls gSetAudioPlaybackEnabled (func_80047690), so the
            // movie-guard flag keeps its boot value.
            Assert.True(flow.AudioPlaybackEnabled);
        }
        finally { Directory.Delete(directory, true); }
    }

    /// <summary>
    /// Retail initialises the audio words once at boot (gInitSoundState), so they outlive a level. The
    /// host detaches the menu mixer on SceneEntered and attaches a new one on SceneLeft (Program.cs):
    /// the words, including changes made on the old mixer itself, must reach the new mixer.
    /// </summary>
    [Fact]
    public void AudioWordsSurviveReplacingTheFrontEndMixer()
    {
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);
        IProfileOptionTarget options = flow;
        var first = new SoundMixer();
        flow.FrontEndMixer = first;
        Assert.Equal((0x40, 0x40, 0x40, true),
            (first.MusicVolume, first.VagmVolumeSetting, first.VoiceVolumeBase, first.StereoSoundMode));
        options.SetSfxVolume(0x11);
        options.SetVagmVolume(0x22);
        options.SetVoiceVolume(0x33);
        options.SetStereoSoundMode(0);
        Assert.Equal((0x11, 0x22, 0x33, false),
            (first.MusicVolume, first.VagmVolumeSetting, first.VoiceVolumeBase, first.StereoSoundMode));
        first.SetSfxVolume(0x12);
        first.SetVagmVolumeSetting(0x23);
        first.SetVoiceVolume(0x34);
        first.SetStereoSoundMode(1);

        flow.FrontEndMixer = null;
        Assert.Equal((0x12, 0x23, 0x34, 1),
            (options.SfxVolume, options.VagmVolume, options.VoiceVolume, options.StereoSoundMode));
        options.SetVagmVolume(0);
        options.SetStereoSoundMode(0);

        var second = new SoundMixer();
        flow.FrontEndMixer = second;
        Assert.Equal((0x12, 0, 0x34, false),
            (second.MusicVolume, second.VagmVolumeSetting, second.VoiceVolumeBase, second.StereoSoundMode));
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
            Assert.True(flow.Saves.CardArmed);
        }
        finally { Directory.Delete(directory, true); }
    }

    private sealed class RecordingOptionTarget : IProfileOptionTarget
    {
        public List<string> Calls { get; } = new();
        public int SfxVolume => 0x40;
        public int VagmVolume => 0x40;
        public int VoiceVolume => 0x40;
        public int StereoSoundMode => 1;
        public int PadRumbleEnabled(int port) => 1;
        public int ControllerPresetIndex(int port) => 0;
        public void SetStereoSoundMode(int mode) => Calls.Add($"stereo:{mode}");
        public void SetSfxVolume(int volume) => Calls.Add($"sfx:{volume}");
        public void SetVagmVolume(int volume) => Calls.Add($"vagm:{volume}");
        public void SetVoiceVolume(int volume) => Calls.Add($"voice:{volume}");
        public void SetPadRumbleEnabled(int port, int enabled) => Calls.Add($"rumble:{port}:{enabled}");
        public void ApplyControllerPreset(int port, int preset) => Calls.Add($"preset:{port}:{preset}");
        public bool VagmStreamActive => false;
        public void ShutdownVagmAudioStream(int defer) => Calls.Add($"vagm-stop:{defer}");
        public void StartVagmAudioStream(int arg0) => Calls.Add($"vagm-start:{arg0}");
    }

    private sealed class DelayedCardBios : IMemoryCardBios
    {
        private readonly IMemoryCardBios _inner;
        private readonly Func<int, int> _vblanksForOp;
        private int _opCount;
        private int _remaining;
        public DelayedCardBios(IMemoryCardBios inner, Func<int, int> vblanksForOp) =>
            (_inner, _vblanksForOp) = (inner, vblanksForOp);

        private bool Begin(bool started)
        {
            if (started) _remaining = Math.Max(1, _vblanksForOp(++_opCount));
            return started;
        }

        public bool CardInfo(int channel) => Begin(_inner.CardInfo(channel));
        public bool CardLoad(int channel) => Begin(_inner.CardLoad(channel));
        public bool ReadSector(int channel, int sector, Memory<byte> buffer) => Begin(_inner.ReadSector(channel, sector, buffer));
        public bool WriteSector(int channel, int sector, ReadOnlyMemory<byte> buffer) => Begin(_inner.WriteSector(channel, sector, buffer));
        public void AllowNewCard() => _inner.AllowNewCard();

        public (int Software, int Hardware) CompleteOperation()
        {
            if (_remaining <= 0) return (0, 0);
            if (--_remaining > 0) return (0, 0);
            return _inner.CompleteOperation();
        }
    }

    private sealed class SilentCardBios : IMemoryCardBios
    {
        public bool CardInfo(int channel) => true;
        public bool CardLoad(int channel) => true;
        public bool ReadSector(int channel, int sector, Memory<byte> buffer) => true;
        public bool WriteSector(int channel, int sector, ReadOnlyMemory<byte> buffer) => true;
        public void AllowNewCard() { }
        public (int Software, int Hardware) CompleteOperation() => (0, 0);
    }
}
