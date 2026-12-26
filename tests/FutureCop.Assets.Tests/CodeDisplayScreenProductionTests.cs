using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using FcMainMenu;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// pkg-1229 production reach of gDecodeCodeDisplay: MenuFlow navigation to the hub's Password row,
/// gPackCurrentProgressPassword/gPackInputRecord over the live session, and the command-0 draw of
/// gUpdatePasswordScreen into the frames the desktop and Tizen hosts present.
/// </summary>
/// <remarks>
/// The sprites and frame hashes come from interpreting SLUS_007.39 itself over the FE.MIS fonts and
/// texts: func_80077AD4, func_80078650(hub), func_80078650(D_800A35F8, 1), func_8007F1F8(0, ...), with
/// LoadImage captured into a modelled VRAM and the packets rasterised outside this port.
/// </remarks>
public sealed class CodeDisplayScreenProductionTests
{
    private const uint Escape = 9, Enter = 36, P2Accept = 43, Right = 114, Down = 116;

    private const string BootFrame = "ae014b68f590f4d21c2da8f2d645929d3f5a5f7d36a1cece20dc903040286224";
    private const string Progress1Frame = "ca61e65823000820207bfb96c493f5658ef1267fa405122e82e6ced7a1b1e5de";
    private const string Progress2Frame = "6907ccc3fd9b662d4a638968ec8fc8c37d3fe7c9dd25054c2ad245908c027188";

    private static string FrontEndPath() =>
        Path.Combine(Assert.IsType<string>(LevelTerrainTests.FindDisc()), "CW", "FE.MIS");

    private static MenuFlow Flow(TextWriter output) =>
        new(FrontEndPath(), SceneKind.Level, output, TextWriter.Null, enableLevelMovement: true);

    private static void SelectPasswordRow(MenuFlow flow)
    {
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        while (flow.HubRow != 4) flow.HandleKey(Right);
        Assert.Contains("> Password", flow.Panel((_, fallback) => fallback)!.Entries);
        flow.HandleKey(Enter);
    }

    private static MenuFlow PrecinctPassword(TextWriter output)
    {
        var flow = Flow(output);
        flow.HandleKey(Down);
        flow.HandleKey(Down);
        flow.HandleKey(Enter); // gSelectPrecinctAssault1P
        flow.HandleKey(Enter); // Ready
        SelectPasswordRow(flow);
        return flow;
    }

    private static MenuPanel PasswordPanel(MenuFlow flow)
    {
        Assert.Equal(MenuScreen.Password, flow.Screen);
        return Assert.IsType<MenuPanel>(flow.Panel((_, fallback) => fallback));
    }

    /// <summary>The desktop raster below the X11 strings, on the flat fill.</summary>
    private static byte[] DesktopFrame(MenuPanel panel)
    {
        var rgb = new byte[640 * 480 * 3];
        X11PanelLayout.RenderFrame(rgb, null, panel);
        return rgb;
    }

    private static string Hash(byte[] rgb) => Convert.ToHexString(SHA256.HashData(rgb)).ToLowerInvariant();

    [RetailFact]
    public void PasswordRowDrawsTheBootCodeOfAPrecinctSession()
    {
        var flow = PrecinctPassword(TextWriter.Null);
        var pa = flow.FrontEnd;

        Assert.Equal(PrecinctAssaultMenus.Password, pa.ActiveMenu);
        Assert.Equal(PrecinctAssaultMenus.Hub1P, pa.MenuParent[PrecinctAssaultMenus.Password]);
        Assert.Equal(9, pa.Panels.BackdropIndex);
        Assert.Equal(1, pa.GetMenuByte(PrecinctAssaultMenus.Password + 5));
        Assert.Equal(new byte[10], pa.PackedPasswordBytes.ToArray());

        var panel = PasswordPanel(flow);
        var banks = pa.Panels.Fonts.Banks;
        Assert.Equal(3, banks.Count);
        Assert.Equal(40, panel.TextSprites.Count);
        // Draw order: "ENTER PASSWORD" in bank 1 and "Current Password" and the code in bank 2.
        Assert.All(panel.TextSprites.Take(14), s => Assert.Same(banks[1], s.Bank));
        Assert.All(panel.TextSprites.Skip(14), s => Assert.Same(banks[2], s.Bank));
        Assert.Equal((83, 61), (panel.TextSprites[0].X, panel.TextSprites[0].Y));
        Assert.Equal((105, 163), (panel.TextSprites[14].X, panel.TextSprites[14].Y));
        Assert.All(panel.TextSprites.Take(30), s => Assert.Equal((48, 96, 124), (s.R, s.G, s.B)));
        // SICRGYBLRI centred on 0xA0 at 0xAD in colour 0xF; the NUL ends it after ten glyphs.
        Assert.Equal(new[]
        {
            (123, 173, 44, 27), (132, 174, 248, 1), (134, 174, 226, 1), (144, 173, 34, 27), (153, 173, 204, 18),
            (161, 173, 244, 9), (170, 173, 158, 18), (179, 174, 10, 9), (186, 173, 34, 27), (195, 174, 248, 1),
        }, panel.TextSprites.Skip(30).Select(s => (s.X, s.Y, s.U, s.V)));
        Assert.All(panel.TextSprites.Skip(30), s => Assert.Equal((52, 68, 96), (s.R, s.G, s.B)));
        Assert.Equal(1, pa.Panels.Fonts.CurrentIndex); // bank 2 was switched back

        Assert.Equal(BootFrame, Hash(DesktopFrame(panel)));
    }

    /// <summary>
    /// gCrimeWarProgress moves only through played missions (gResumeFrontEndForReturnMode.c:65-83), and
    /// the code follows it: byte 9 plus its position wraps the octal table (2 + 9, 4 + 9).
    /// </summary>
    [RetailFact]
    public void CrimeWarMissionsChangeTheDisplayedCode()
    {
        var flow = Flow(TextWriter.Null);
        flow.HandleKey(Down);
        flow.HandleKey(Enter);    // gSelectCrimeWar2P
        flow.HandleKey(Enter);
        flow.HandleKey(P2Accept); // both ready: hub D_800A3868

        foreach (var (packed, frame) in new[]
        {
            ("00000000000000000000", BootFrame),
            ("01010100000000000002", Progress1Frame),
            ("02020200000000000004", Progress2Frame),
        })
        {
            SelectPasswordRow(flow);
            Assert.Equal(packed, Convert.ToHexString(flow.FrontEnd.PackedPasswordBytes).ToLowerInvariant());
            Assert.Equal(8, flow.FrontEnd.Panels.BackdropIndex);
            Assert.Equal(0, flow.FrontEnd.GetMenuByte(PrecinctAssaultMenus.Password + 5));
            Assert.Equal(frame, Hash(DesktopFrame(PasswordPanel(flow))));
            if (frame == Progress2Frame) break;

            flow.HandleKey(Escape);
            while (flow.HubRow != 0) flow.HandleKey(Right);
            flow.HandleKey(Enter);    // open the mission list
            flow.HandleKey(Enter);    // confirm the open mission
            Assert.Equal(MenuScreen.Loadout, flow.Screen);
            flow.HandleKey(Enter);
            flow.HandleKey(P2Accept);
            Assert.Equal(MenuScreen.Scene, flow.Screen);
            flow.HandleKeyRelease(P2Accept);
            flow.HandleKey(Escape);   // LeaveScene -> gResumeFrontEndForReturnMode
        }
    }

    /// <summary>
    /// The finished campaign through the front-end routines alone: byte 8 is 8, so its cell wraps the
    /// hex table (8 + 8), and gPausedMenuFlag latches on the eighth return.
    /// </summary>
    [Fact]
    public void FinishedCrimeWarPacksTheWrappingCode()
    {
        var pa = new PrecinctAssaultFrontEnd();
        pa.RegisterPasswordMenu();
        pa.SelectCrimeWar2P(3);
        pa.FinalizeMissionLoadout(3, 0);
        for (int mission = 0; mission < 8; mission++) pa.ResumeFrontEndForReturnMode();
        Assert.Equal((8, 1), (pa.CrimeWarProgress, pa.PausedMenuFlag));

        pa.Panels.Activate(PrecinctAssaultMenus.Password, true);

        Assert.Equal("00000102000000020802", Convert.ToHexString(pa.PackedPasswordBytes).ToLowerInvariant());
        Assert.Equal("SIFYGYBISR", DrawnCode(pa));
    }

    private static string DrawnCode(PrecinctAssaultFrontEnd pa)
    {
        var calls = new List<string>();
        pa.DrawPasswordScreen((text, x, y, colour, id, alignX, alignY, font) =>
        {
            string value = text.IsEmpty ? "null" : Encoding.ASCII.GetString(text[..text.IndexOf((byte)0)]);
            calls.Add($"{value} {x:X} {y:X} {colour:X} {id:X} {alignX} {alignY} {font}");
        });
        // gUpdatePasswordScreen.c:191-193 and gDecodeCodeDisplay.c:97.
        Assert.Equal(3, calls.Count);
        Assert.Equal("null A0 3C 10 3A98 4 8 1", calls[0]);
        Assert.Equal("null A0 A2 10 3AB6 4 8 2", calls[1]);
        Assert.EndsWith(" A0 AD F 0 4 8 2", calls[2]);
        return calls[2].Split(' ')[0];
    }

    /// <summary>The init callback's backdrop and item mode per session (gInitModeDependentState.c:55-91).</summary>
    [Theory]
    [InlineData(1, 1, 9, 1)]
    [InlineData(2, 1, 3, 0)]
    [InlineData(1, 0, 1, 1)]
    [InlineData(2, 0, 8, 0)]
    [InlineData(3, 0, 8, 1)] // leaf_hw_free_a_harness.c: any other player count
    public void InitPicksTheBackdropAndItemModeOfTheSession(int players, int split, byte backdrop, byte mode)
    {
        var pa = new PrecinctAssaultFrontEnd();
        pa.RegisterPasswordMenu();
        pa.Session.Players = players;
        pa.Session.Split = split;
        pa.Panels.Activate(PrecinctAssaultMenus.Password, true);
        Assert.Equal(backdrop, pa.Panels.BackdropIndex);
        Assert.Equal(mode, pa.GetMenuByte(PrecinctAssaultMenus.Password + 5));
        Assert.Equal(1, pa.Panels.PanelSyncValue);
    }

    /// <summary>
    /// The producer cases of leaf_fewmore_a_harness.c:407-455 (func_8007F02C through the real packer)
    /// and the all-0xFF inputs, with the code the retail screen shows for them. The last row is the
    /// closest any producer input gets to the round-8 all-0xFF fixture: bytes 0, 2 and 8 stay below 16.
    /// </summary>
    [Theory]
    [InlineData(new byte[] { 3, 1, 4, 2, 9, 6, 3, 5, 8, 1, 1, 12, 0 }, "030D0B0A030505130506", "FONYHAKANL")]
    [InlineData(new byte[] { 3, 1, 4, 2, 9, 10, 10, 10, 10, 1, 1, 12, 0 }, "090D0D0A11050A130B02", "JOPYMASAFR")]
    [InlineData(new byte[] { 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255 },
        "0EFF0FFFFFFFFFFF03FF", "QETAFUMOKE")]
    public void ProducerGathersTheThirteenInputsInOrder(byte[] inputs, string packed, string code)
    {
        var pa = new PrecinctAssaultFrontEnd();
        var list = PrecinctAssaultData.PrecinctAssaultMissionList;
        for (int i = 0; i < 3; i++) pa.Session.LoadoutColumnUnlocked[i] = 0x100 | inputs[i]; // read as u8
        pa.FrontEndListFlag = inputs[3];
        pa.CrimeWarProgress = inputs[4];
        for (int i = 0; i < 4; i++) pa.RecordState[list[i]] = inputs[5 + i];
        pa.PlayerWrapLimit = inputs[9];
        pa.PausedMenuFlag = inputs[10];
        pa.RecordState[list[4]] = inputs[11];
        pa.LockedMenuFlag = inputs[12];

        pa.PackCurrentProgressPassword();

        Assert.Equal(packed, Convert.ToHexString(pa.PackedPasswordBytes));
        Assert.Equal(code, DrawnCode(pa));
    }

    /// <summary>
    /// The four vectors of test_8007E8D8 (leaf_hw_free_a_harness.c:587-622) with their guard bytes:
    /// the plain path, the fold below, at and above six, and high bits outside the compared low byte.
    /// </summary>
    [Theory]
    [InlineData(0xA5, new uint[] { 1, 1, 2, 7, 9, 7, 4, 6, 11, 1, 1, 2, 1 },
        new byte[] { 15, 5, 13, 30, 4, 5, 6, 11, 5, 3 })]
    [InlineData(0x5A, new uint[] { 2, 0, 1, 1, 5, 10, 10, 10, 10, 0, 1, 4, 0 },
        new byte[] { 9, 9, 10, 5, 10, 4, 10, 6, 7, 4 })]
    [InlineData(0x3C, new uint[] { 0, 1, 3, 2, 12, 10, 10, 10, 10, 1, 0, 6, 1 },
        new byte[] { 10, 0, 14, 11, 11, 5, 10, 13, 3, 5 })]
    [InlineData(0xC3, new uint[] { 0, 1, 3, 2, 12, 0x10A, 0x20A, 0x0A, 0x30A, 1, 0, 0x109, 1 },
        new byte[] { 9, 0, 13, 11, 14, 5, 10, 13, 7, 3 })]
    public void PackerMatchesTheHarnessVectorsAndWritesTenBytes(byte guard, uint[] v, byte[] expected)
    {
        var buffer = new byte[14];
        buffer.AsSpan().Fill(guard);
        ProgressPasswordPacker.PackInputRecord(buffer.AsSpan(2), v[0], v[1], v[2], v[3], v[4], v[5], v[6],
            v[7], v[8], v[9], v[10], v[11], v[12]);
        Assert.Equal(expected, buffer[2..12]);
        Assert.All(buffer[..2].Concat(buffer[12..]), b => Assert.Equal(guard, b));
    }

    /// <summary>gPackInputRecord.c:97-108: only four values whose low byte is ten fold the fifth.</summary>
    [Theory]
    [InlineData(10, 10, 10, 10, 5, 15, 10)]
    [InlineData(10, 10, 10, 10, 6, 15, 11)]
    [InlineData(0x10A, 10, 10, 10, 0x105, 0x10F, 10)]
    [InlineData(9, 10, 10, 10, 6, 9, 10)]
    [InlineData(10, 9, 10, 10, 6, 10, 9)]
    [InlineData(10, 10, 9, 10, 6, 10, 10)]
    [InlineData(10, 10, 10, 9, 6, 10, 10)]
    public void AllTenFoldsTheFifthMapValue(uint f, uint g, uint h, uint i, uint l, uint foldedF, uint foldedG)
    {
        var output = new byte[12];
        ProgressPasswordPacker.PackInputRecord(output, 0, 0, 0, 0, 0, f, g, h, i, 0, 0, l, 0);
        Assert.Equal((byte)foldedG, output[4]);
        Assert.Equal((int)(foldedF & 3), output[2] >> 2);
        Assert.Equal((int)((foldedF >> 2) & 3), output[8] & 3);
        Assert.Equal((0, 0), (output[10], output[11]));
    }

    /// <summary>
    /// Both hosts present the sprites: the TV raster equals the desktop one everywhere except the
    /// panel's own hint line.
    /// </summary>
    [RetailFact]
    public void TizenPanelPresentsTheSameTextPixels()
    {
        var panel = PasswordPanel(PrecinctPassword(TextWriter.Null));
        byte[] desktop = DesktopFrame(panel);
        var tizen = new byte[BitmapPanel.Width * BitmapPanel.Height * 3];
        BitmapPanel.Render(tizen, panel);

        const int hintRow = 420 * 640 * 3;
        Assert.Equal(desktop.AsSpan(0, hintRow).ToArray(), tizen.AsSpan(0, hintRow).ToArray());
        Assert.False(desktop.AsSpan(hintRow).SequenceEqual(tizen.AsSpan(hintRow)));
    }

    /// <summary>
    /// The desktop window is not compiled into this project, so its two call sites are read from the
    /// source: the panel draw hands its panel to the raster that goes into XPutImage.
    /// </summary>
    [Fact]
    public void DesktopWindowUploadsThePanelRaster()
    {
        string source = File.ReadAllText(Path.Combine(CodeDisplayProductionCallerTests.RepoRoot(),
            "tools", "FcMainMenu", "Program.cs"));
        int background = source.IndexOf("private void DrawMenuBackground(", StringComparison.Ordinal);
        int render = source.IndexOf("X11PanelLayout.RenderFrame(menuRgb, backdrop, panel);", background, StringComparison.Ordinal);
        int blit = source.IndexOf("FrameBlit.RgbToBgrx(menuRgb,", background, StringComparison.Ordinal);
        int put = source.IndexOf("XPutImage(display, Target, DrawGc, menuImage", background, StringComparison.Ordinal);
        Assert.True(background >= 0 && background < render && render < blit && blit < put);
        int drawPanel = source.IndexOf("public void DrawPanel(MenuPanel panel", StringComparison.Ordinal);
        int call = source.IndexOf("DrawMenuBackground(backdrop, panel);", drawPanel, StringComparison.Ordinal);
        Assert.True(drawPanel >= 0 && call > drawPanel && call < source.IndexOf("public void DrawScene(", StringComparison.Ordinal));
    }

    /// <summary>
    /// Host residual of TODO 360: the FrontEnd entry is ported (PasswordEntryScreenTests), but
    /// tools/FcMainMenu/MenuFlow.cs - owned by another assignment - still prints
    /// "Not implemented: password entry" instead of dispatching the input states, so accept and the
    /// direction keys change nothing on this host path and back returns to the Password row.
    /// </summary>
    [RetailFact]
    public void EntryKeysNeitherCommitNorEditAndBackReturnsToThePasswordRow()
    {
        using var output = new StringWriter();
        var flow = PrecinctPassword(output);
        var sounds = new List<byte>();
        flow.MenuSoundTriggered += sounds.Add;
        string before = Hash(DesktopFrame(PasswordPanel(flow)));

        foreach (uint key in new uint[] { 111, 113, Right, Down, Enter }) flow.HandleKey(key);

        Assert.Equal(before, Hash(DesktopFrame(PasswordPanel(flow))));
        Assert.Empty(sounds);
        Assert.Contains("Not implemented: password entry", output.ToString());
        Assert.Equal((0, 0, 0, 0), (flow.FrontEnd.FrontEndListFlag, flow.FrontEnd.PlayerWrapLimit,
            flow.FrontEnd.PausedMenuFlag, flow.FrontEnd.LockedMenuFlag));

        flow.HandleKey(Escape);
        Assert.Equal((MenuScreen.Hub, 4), (flow.Screen, flow.HubRow));
        Assert.Equal(PrecinctAssaultMenus.Hub1P, flow.FrontEnd.ActiveMenu);
        Assert.Equal(1, flow.FrontEnd.Panels.BackdropIndex);
        Assert.Equal(new[] { MenuFlow.MenuSoundBack }, sounds);
    }

    /// <summary>
    /// The lifecycle of D_8009F3C1 in the executable: image value 0, and two stores in the whole text,
    /// inside the password commit (now ported as ApplyPasswordUnlocks) and the card profile load
    /// (still unported with TODO 340). The other flag inputs start at 0 as well.
    /// </summary>
    [RetailFact]
    public void PlayerWrapLimitIsTheImageByteWithTwoImageWriters()
    {
        byte[] exe = File.ReadAllBytes(Environment.GetEnvironmentVariable("FUTURECOP_SLUS")
            ?? Path.Combine(LevelTerrainTests.FindDisc()!, "SLUS_007.39"));
        static int Offset(uint address) => (int)(address - 0x80010000u + 0x800u);
        var pa = new PrecinctAssaultFrontEnd();
        Assert.Equal(exe[Offset(0x8009F3C1)], pa.PlayerWrapLimit);
        Assert.Equal(exe[Offset(0x8009F3C0)], pa.FrontEndListFlag);
        Assert.Equal(exe[Offset(0x8009F3C3)], pa.PausedMenuFlag);
        Assert.Equal(exe[Offset(0x8009F3C4)], pa.LockedMenuFlag);
        Assert.Equal(exe[Offset(0x8009F458)], pa.CrimeWarProgress);

        // sb rt, 0x1AD($gp) with $gp = 0x8009F214.
        var stores = new List<uint>();
        for (int o = 0x800; o + 4 <= exe.Length; o += 4)
            if ((BinaryPrimitives.ReadUInt32LittleEndian(exe.AsSpan(o)) & 0xFFE0FFFFu) == 0xA38001ADu)
                stores.Add((uint)(o - 0x800) + 0x80010000u);
        Assert.Equal(new[] { 0x8007EE44u, 0x800819C0u }, stores);
    }

    /// <summary>
    /// Repeated rendering through the real MenuFlow password seam (MenuFlow.Panel ->
    /// PasswordScreenFrame -> FrontEnd.DrawPasswordScreen) must produce bounded per-frame prompt
    /// pairs and palette updates without growing FrontEnd.QueuedPrompts or
    /// FrontEnd.TextPaletteEntrySets and without clearing prior unrelated FrontEnd event history
    /// (gUpdatePasswordScreen.c:180-190).
    /// </summary>
    [RetailFact]
    public void RepeatedPasswordPanelRenderStaysBoundedWithoutClearingPriorEventHistory()
    {
        var flow = PrecinctPassword(TextWriter.Null);
        var pa = flow.FrontEnd;

        // Seed unrelated event history through the real LevelSelect producer before password draws,
        // plus a sentinel palette entry to prove neither shared list is cleared unconditionally.
        pa.ActiveMenu = PrecinctAssaultMenus.LevelSelect;
        pa.HandleProfileListItem(0);
        pa.ActiveMenu = PrecinctAssaultMenus.Password;
        var priorPrompts = new[] { (0x44C, 0), (0x10CC, 1) };
        var priorPalette = new[] { (0x10, 1, 2, 3) };
        pa.TextPaletteEntrySets.Add(priorPalette[0]);
        Assert.Equal(priorPrompts, pa.QueuedPrompts.ToArray());
        Assert.Equal(priorPalette, pa.TextPaletteEntrySets.ToArray());

        for (int frame = 0; frame < 5; frame++)
        {
            pa.GameClock = 0;
            pa.PasswordStatusTextId = 0;
            var panel = PasswordPanel(flow);
            Assert.Equal(40, panel.TextSprites.Count);
            Assert.Equal(BootFrame, Hash(DesktopFrame(panel)));
            Assert.Equal(new[] { (0x3AA2, 0), (0x10CC, 1) }, panel.QueuedPrompts.ToArray());
            Assert.Empty(panel.TextPaletteEntrySets);
            Assert.Equal(priorPrompts, pa.QueuedPrompts.ToArray());
            Assert.Equal(priorPalette, pa.TextPaletteEntrySets.ToArray());
        }

        for (int frame = 0; frame < 5; frame++)
        {
            pa.GameClock = 0x200;
            pa.PasswordStatusTextId = 0x3AAC;
            var panel = PasswordPanel(flow);
            Assert.True(panel.TextSprites.Count > 40);
            Assert.Equal(new[] { (0x6E5, 0), (0x6E0, 1) }, panel.QueuedPrompts.ToArray());
            Assert.Equal(new[] { (0x11, 0x1F, 0x0A, 0x0A) }, panel.TextPaletteEntrySets.ToArray());
            Assert.Equal(priorPrompts, pa.QueuedPrompts.ToArray());
            Assert.Equal(priorPalette, pa.TextPaletteEntrySets.ToArray());
        }

        // Clearing the status text drops the per-frame palette update on the next rendered frame.
        pa.PasswordStatusTextId = 0;
        var clearedPanel = PasswordPanel(flow);
        Assert.Equal(new[] { (0x6E5, 0), (0x6E0, 1) }, clearedPanel.QueuedPrompts.ToArray());
        Assert.Empty(clearedPanel.TextPaletteEntrySets);
        Assert.Equal(priorPrompts, pa.QueuedPrompts.ToArray());
        Assert.Equal(priorPalette, pa.TextPaletteEntrySets.ToArray());
    }
}
