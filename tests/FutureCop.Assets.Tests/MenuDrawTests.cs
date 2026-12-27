using System.Security.Cryptography;
using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// TODO 322: the packets of the player-setup and controller-setup screens against
/// tests/golden/menu-draw.vectors, which tests/host/menu-draw/menu_draw_oracle.py reads out of the pools
/// of the running SLUS_007.39. Every case replays the oracle's pad script through
/// <see cref="MenuFlow.HandleKey"/> and draws through <see cref="MenuFlow.Panel"/>.
/// </summary>
public sealed class MenuDrawTests
{
    private const uint Up = 111, Down = 116, Left = 113, Right = 114, Enter = 36, Escape = 9, Delete = 119;
    private const uint KeyW = 25, KeyA = 38, KeyS = 39, KeyD = 40, KeyH = 43;

    private static readonly Dictionary<string, Dictionary<string, string>> Scenarios = Load();

    /// <summary>The oracle routes. The host skips the briefing panel D_800A3688 of both Precinct Assault
    /// entries, so the accept that leaves it is replayed as its three frames.</summary>
    private static readonly Dictionary<string, string> Routes = new()
    {
        ["1p"] = "4 A 4 D D A 4 3 4",
        ["2p"] = "4 A 4 D A 4",
        ["precinct2p"] = "4 A 4 D D D A 4 3 4",
    };

    /// <summary>The screens whose every packet is ported; the save screen has its own test.</summary>
    public static IEnumerable<object[]> ScenarioNames() =>
        Scenarios.Keys.Where(name => !name.StartsWith("save-")).Select(name => new object[] { name });

    private static Dictionary<string, Dictionary<string, string>> Load()
    {
        var all = new Dictionary<string, Dictionary<string, string>>();
        Dictionary<string, string>? current = null;
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "golden", "menu-draw.vectors")))
        {
            if (line.StartsWith('#')) continue;
            string[] parts = line.Split(' ', 2);
            if (parts[0] == "scenario") all[parts[1]] = current = new Dictionary<string, string>();
            else current![parts[0]] = parts[1];
        }
        return all;
    }

    private static MenuFlow NewFlow(IMemoryCardBios? card = null)
    {
        string fe = Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "FE.MIS");
        return new MenuFlow(fe, SceneKind.Level, TextWriter.Null, TextWriter.Null, enableLevelMovement: true,
            memoryCard: card)
        {
            FrontEndMixer = new SoundMixer(SoundBank.FromMisFile(fe), MenuMusic.SampleRate),
        };
    }

    /// <summary>One oracle step: a number runs idle frames, a press takes three frames.</summary>
    private static void Run(MenuFlow flow, string script)
    {
        foreach (string step in script.Split(' '))
        {
            if (int.TryParse(step, out int frames)) { Frames(flow, frames); continue; }
            flow.HandleKey(step switch
            {
                "U" => Up, "D" => Down, "L" => Left, "R" => Right, "A" => Enter, "B" => Escape, "S" => Delete,
                "2U" => KeyW, "2D" => KeyS, "2L" => KeyA, "2R" => KeyD, "2A" => KeyH,
                _ => throw new InvalidDataException(step),
            });
            Frames(flow, 3);
        }
    }

    private static void Frames(MenuFlow flow, int count)
    {
        for (int i = 0; i < count; i++) flow.AdvanceFrontEnd(1.0 / 60);
    }

    /// <summary>The oracle boots through the title screen, which the host skips: its first accept and the
    /// four frames around it are run as idle frames.</summary>
    private static MenuFlow Replay(Dictionary<string, string> scenario, IMemoryCardBios? card = null)
    {
        var flow = NewFlow(card);
        Frames(flow, 4 + 3 + 4);
        Run(flow, Routes[scenario["route"]]["4 A 4 ".Length..]);
        Run(flow, scenario["script"]);
        return flow;
    }

    private static string Quads(IEnumerable<FrontEndQuad> quads)
    {
        string text = string.Join(' ', quads.Select(q =>
            $"{(q.Atlas is null ? "F4" : "FT4")},{q.Link},{q.X},{q.Y},{q.Width},{q.Height},{q.R},{q.G},{q.B}" +
            (q.Atlas is null ? "" : $",{q.Entry.U},{q.Entry.V},{q.Entry.Clut},{q.Entry.Texpage}")));
        return text.Length == 0 ? "-" : text;
    }

    private static string Glyphs(MenuFlow flow, IReadOnlyList<TextGlyphSprite> sprites)
    {
        var banks = flow.FrontEnd.Panels.Fonts.Banks;
        string lines = string.Join('\n', sprites.Select(s =>
            $"{s.X},{s.Y},{s.Width},{s.Height},{s.U},{s.V},{banks.ToList().IndexOf(s.Bank)},{s.R},{s.G},{s.B}"));
        byte[] hash = SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(lines));
        return $"{sprites.Count} {Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    [MechRetailTheory]
    [MemberData(nameof(ScenarioNames))]
    public void PacketsMatchTheRetailPools(string name)
    {
        var expected = Scenarios[name];
        var flow = Replay(expected);
        var pa = flow.FrontEnd;
        Assert.Equal(expected["menu"], pa.ActiveMenu.ToString("X8"));
        Assert.Equal(int.Parse(expected["clock"]), pa.GameClock);
        Assert.Equal(expected["cells"], Convert.ToHexString(pa.NameEntryCells).ToLowerInvariant());
        Assert.Equal(expected["names"], Convert.ToHexString(pa.PlayerNameTable.AsSpan(0, 18)).ToLowerInvariant());

        var panel = flow.Panel((_, fallback) => fallback)!;
        Assert.True(panel.RetailFrame);
        var (quads, sprites) = (panel.Quads, panel.TextSprites);
        if (expected["padtype"] == "7")
        {
            // The keyboard host always answers as a digital pad (type 4), so the analog drawing of the
            // same live screen is requested from the ported draw function itself.
            string path = Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "FE.MIS");
            var disc = File.ReadAllBytes(path);
            var text = FrontEndText.FromMisFile(path);
            var frame = new FrontEndFrame(pa, id => text.Lookup(id) is { } s ? System.Text.Encoding.ASCII.GetBytes(s) : null,
                FutureCop.View.InGameHud.TextColour, FrontEndAtlas.TryLoad(disc));
            flow.ControllerSetup.Draw(pa, frame, 7);
            (quads, sprites) = (frame.Quads, frame.Text.Sprites);
        }
        Assert.Equal(expected["quads"], Quads(quads));
        Assert.Equal(expected["glyphs"], Glyphs(flow, sprites));
    }

    // gHandleProfileSlotWidget.c:387-430: the label session of the save screen has its own cursor bar, one
    // pixel high. The other retail quads there - the two backdrop tiles of link 500 and the separator of
    // gDrawProfileDetailScreen - are not ported.
    [RetailFact]
    public void SaveLabelSessionDrawsItsCursorBar()
    {
        string path = Path.Combine(Path.GetTempPath(), $"fc-menu-draw-{Guid.NewGuid():N}.mcr");
        try
        {
            File.WriteAllBytes(path, FormattedCard());
            var expected = Scenarios["save-label-session"];
            var flow = Replay(expected, new MemoryCardImage(path));
            Assert.Equal(expected["menu"], flow.FrontEnd.ActiveMenu.ToString("X8"));
            Assert.Equal(int.Parse(expected["clock"]), flow.FrontEnd.GameClock);
            Assert.True(flow.Saves.EditingLabel);
            Assert.Equal(expected["cells"], Convert.ToHexString(flow.FrontEnd.NameEntryCells).ToLowerInvariant());
            string bar = Quads(flow.Panel((_, fallback) => fallback)!.Quads);
            Assert.Equal("F4,10,65,84,10,1,192,192,192", bar);
            Assert.Contains(bar, expected["quads"].Split(' '));
        }
        finally { File.Delete(path); }
    }

    /// <summary>An empty card as func_80020B64 formats it: the header and 15 free directory frames.</summary>
    private static byte[] FormattedCard()
    {
        var image = new byte[0x20000];
        for (int frame = 0; frame < 16; frame++)
        {
            var sector = image.AsSpan(frame * 0x80, 0x80);
            if (frame == 0) { sector[0] = (byte)'M'; sector[1] = (byte)'C'; }
            else { sector[0] = 0xA0; sector[8] = sector[9] = 0xFF; }
            foreach (byte b in sector[..0x7F]) sector[0x7F] ^= b;
        }
        return image;
    }

    // gDrawVehicleSchematic.c:119 reads D_800A6FE0 + slot * 9: a name committed in the editor heads the
    // screen, and the second pad gets the second slot. The glyphs of "AB" are those of the name row.
    [RetailFact]
    public void ControllerSetupHeaderShowsTheEditedNameOfTheOpeningPad()
    {
        var flow = NewFlow();
        Run(flow, "D A 4");
        Run(flow, "2D 2A 2U 2A 2U 4");                     // P2 renames "Player 2" through the grid
        string edited = flow.FrontEnd.PlayerName(1);
        Assert.NotEqual("Player 2", edited);
        Run(flow, "A 2A 4 D A 4 U 2A 4");
        Assert.Equal(MenuScreen.ControllerSetup, flow.Screen);
        Assert.Equal(1, flow.ControllerSetup.Slot);

        var sprites = flow.Panel((_, fallback) => fallback)!.TextSprites;
        var font = flow.FrontEnd.Panels.Fonts.Banks[2];
        for (int i = 0; i < edited.Length; i++)
        {
            var glyph = font.Lookup((byte)edited[i]);
            Assert.Equal((glyph.U, glyph.V), (sprites[i].U, sprites[i].V));
        }
        Assert.Equal(0x34, sprites[0].Y - font.Lookup((byte)edited[0]).OffsetY);
    }

    // gHandleControllerSetupAction.c:50-77 and gApplyControllerPreset: only the opening pad stages, accept
    // alone writes the port's mapping, and back drops the staged preset. Sounds: 0x47 change, 0x46 view,
    // 0x48 accept, 0x49 back.
    [RetailFact]
    public void ControllerSetupStagesUntilAcceptAndReturnsToTheOptionsPanel()
    {
        var flow = NewFlow();
        var sounds = new List<byte>();
        Run(flow, "D A 4 A 2A 4 D A 4 U 2A 4");
        flow.MenuSoundTriggered += sounds.Add;

        Run(flow, "R D");                                  // pad 0 did not open the screen
        Assert.Empty(sounds);
        Assert.Equal((0, 0), (flow.ControllerSetup.StagedPreset(0), flow.ControllerSetup.StagedPreset(1)));

        Run(flow, "2L 2D");
        Assert.Equal((3, 1), (flow.ControllerSetup.StagedPreset(1), flow.ControllerSetup.View(1)));
        Assert.Equal(0, flow.ControllerPresetIndex(1));
        Run(flow, "B");
        Assert.Equal(MenuScreen.Audio, flow.Screen);
        Assert.Equal(PrecinctAssaultMenus.AudioOptions, flow.FrontEnd.ActiveMenu);
        Assert.Equal(MenuFlow.AudioControllerRow, flow.AudioRow);
        Assert.Equal(0, flow.ControllerPresetIndex(1));

        Run(flow, "2A 2R 2R 2A");
        Assert.Equal(MenuScreen.Audio, flow.Screen);
        Assert.Equal((0, 2), (flow.ControllerPresetIndex(0), flow.ControllerPresetIndex(1)));
        Assert.Equal(new byte[] { 0x47, 0x46, 0x49, 0x48, 0x47, 0x47, 0x48 }, sounds);

        // Reopening stages the confirmed presets again (gSnapshotControllerPresets.c:42-43).
        Run(flow, "A");
        Assert.Equal((0, 2, 0), (flow.ControllerSetup.Slot, flow.ControllerSetup.StagedPreset(1), flow.ControllerSetup.View(1)));
    }

    // Both hosts rasterise the same packets: the cursor bar of the name grid is a 15x2 block of the shade
    // the oracle recorded (F4,10,128,111,15,2,224), doubled into 640x480.
    [RetailFact]
    public void BothHostsRasteriseTheNameGridCursorBar()
    {
        var flow = Replay(Scenarios["setup-1p-name-session"]);
        var panel = flow.Panel((_, fallback) => fallback)!;
        var desktop = new byte[640 * 480 * 3];
        var tv = new byte[640 * 480 * 3];
        X11PanelLayout.RenderFrame(desktop, null, panel);
        BitmapPanel.Render(tv, panel);
        foreach (byte[] rgb in new[] { desktop, tv })
        {
            for (int y = 110 * 2; y < 114 * 2; y++)
                for (int x = 127 * 2; x < 144 * 2; x++)
                {
                    bool inside = x >= 128 * 2 && x < 143 * 2 && y >= 111 * 2 && y < 113 * 2;
                    int p = (y * 640 + x) * 3;
                    bool bar = rgb[p] == 224 && rgb[p + 1] == 224 && rgb[p + 2] == 224;
                    Assert.True(bar == inside, $"({x},{y}) = {rgb[p]},{rgb[p + 1]},{rgb[p + 2]}");
                }
        }
    }

    // gDrawAtlasSprite with code 0x2C: the controller picture is modulated by 0x80, so a texel keeps its
    // colour, and texel 0 leaves the black panel of gDrawProfileSlotScreen.c:56 visible.
    [RetailFact]
    public void ControllerPictureIsSampledFromTheAtlas()
    {
        var flow = Replay(Scenarios["controller-1p"]);
        var panel = flow.Panel((_, fallback) => fallback)!;
        var picture = Assert.Single(panel.Quads, q => q.Atlas is not null);
        var rgb = new byte[640 * 480 * 3];
        FrontEndQuadRaster.Draw(rgb, panel.Quads.Where(q => q.Link != 10).ToArray());
        var texels = picture.Atlas!.Vram.Sampler(picture.Entry.Texpage, picture.Entry.Clut);
        int opaque = 0;
        for (int row = 0; row < picture.Height; row++)
            for (int col = 0; col < picture.Width; col++)
            {
                var texel = Vram.Abgr1555ToRgb(texels.Sample(picture.Entry.U + col, picture.Entry.V + row));
                int p = ((picture.Y + row) * 2 * 640 + (picture.X + col) * 2) * 3;
                var expected = texel.Transparent ? ((byte)0, (byte)0, (byte)0) : (texel.R, texel.G, texel.B);
                Assert.Equal(expected, (rgb[p], rgb[p + 1], rgb[p + 2]));
                if (!texel.Transparent) opaque++;
            }
        Assert.InRange(opaque, picture.Width * picture.Height / 4, picture.Width * picture.Height - 1);
    }

    // Without the archive neither fonts nor atlas exist; the panel keeps its host text rows.
    [Fact]
    public void WithoutAnArchiveTheSetupPanelFallsBackToTextRows()
    {
        var flow = new MenuFlow("/nonexistent/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        Run(flow, "D D A");
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        var panel = flow.Panel((_, fallback) => fallback)!;
        Assert.False(panel.RetailFrame);
        Assert.Empty(panel.Quads);
        Assert.Contains("Name: Play 1", panel.Entries);
    }
}
