using System.Security.Cryptography;
using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>Retail Password panel reached from the real host menu.</summary>
public sealed class PasswordHostTests
{
    private const uint Enter = 36, Left = 113, Right = 114, Up = 111, Down = 116;

    private static MenuFlow OpenPassword()
    {
        string fe = Path.Combine(Assert.IsType<string>(LevelTerrainTests.FindDisc()), "CW", "FE.MIS");
        var flow = new MenuFlow(fe, SceneKind.Level, TextWriter.Null, TextWriter.Null);
        flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Enter); flow.HandleKey(Enter);
        for (int i = 0; i < 4; i++) flow.HandleKey(Right);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Password, flow.Screen);
        return flow;
    }

    // gUpdatePasswordScreen.c:179-226; gDrawSlotStatusLine.c:37-60. The real host must
    // emit ten row glyphs, a highlight quad and both bottom-line prompts, not just queue IDs.
    [RetailFact]
    public void PanelRendersThePasswordRowHighlightAndPrompts()
    {
        var flow = OpenPassword();
        var panel = Assert.IsType<MenuPanel>(flow.Panel((_, fallback) => fallback));
        var quad = Assert.Single(panel.Quads);
        Assert.Equal((10, 80, 113, 15, 2, 128, 128, 128),
            (quad.Link, quad.X, quad.Y, quad.Width, quad.Height, quad.R, quad.G, quad.B));
        var row = panel.TextSprites.Where(s => s.Y >= 100 && s.Y < 112).ToArray();
        var font = flow.FrontEnd.Panels.Fonts.Banks[1];
        const string letters = "SICRGYBLRI";
        int[] x = { 82, 101, 113, 129, 145, 162, 177, 195, 209, 229 };
        Assert.Equal(letters.Length, row.Length);
        for (int i = 0; i < letters.Length; i++)
        {
            var glyph = font.Lookup((byte)letters[i]);
            Assert.Same(font, row[i].Bank);
            Assert.Equal((glyph.U, glyph.V, glyph.Width, glyph.Height, x[i] + glyph.OffsetX, 100 + glyph.OffsetY),
                (row[i].U, row[i].V, row[i].Width, row[i].Height, row[i].X, row[i].Y));
            Assert.Equal(i == 0 ? (124, 124, 124) : (52, 68, 96), (row[i].R, row[i].G, row[i].B));
        }
        Assert.Contains(panel.TextSprites, s => s.Y >= 0xC7 && s.Y < 0xD2);
        Assert.Contains(panel.TextSprites, s => s.Y >= 0xD2 && s.Y < 0xE0);
        Assert.Equal(new[] { (0x3AA2, 0), (0x10CC, 1) }, panel.QueuedPrompts);
        // SLUS_007.39 func_8007F1F8(0) packets and gDrawSlotStatusLine on FE.MIS fonts,
        // independently rasterised with the retail quad below link-0 text on the flat fill.
        var rgb = new byte[640 * 480 * 3];
        X11PanelLayout.RenderFrame(rgb, null, panel);
        Assert.Equal("f2f1d3c2b334ccc458edba1059b22a48aa8867349ecd7941f25b2ddbd9dd1aa6",
            Convert.ToHexString(SHA256.HashData(rgb)).ToLowerInvariant());
    }

    // gUpdateAndDrawFrontEndMenu.c:276-304 and jtbl_800121A4 (asm/us/main.s:2697-2703).
    // Every edit clears the error and plays 0x46 for letters, 0x47 for cursor movement.
    [RetailFact]
    public void DirectionKeysWrapLettersAndCursorAndClearStatus()
    {
        var flow = OpenPassword();
        string fe = Path.Combine(Assert.IsType<string>(LevelTerrainTests.FindDisc()), "CW", "FE.MIS");
        var mixer = new SoundMixer(SoundBank.FromMisFile(fe), MenuMusic.SampleRate);
        var starts = new List<bool>();
        flow.MenuSoundTriggered += id => starts.Add(mixer.PlayEffect(id));
        flow.HandleKey(Down); flow.HandleKey(Enter); // invalid
        Assert.Equal(0x3AAC, flow.FrontEnd.PasswordStatusTextId);
        int editStart = mixer.RecentPlays.Count;
        mixer.MixInto(new short[MenuMusic.SampleRate * 2]);
        for (int i = 0; i < 19; i++)
        {
            flow.HandleKey(Up); // T -> A
            mixer.MixInto(new short[MenuMusic.SampleRate * 2]);
            mixer.StepTicks(300);
        }
        Assert.Equal(0, flow.FrontEnd.PasswordBuffer[0]);
        Assert.Equal(0, flow.FrontEnd.PasswordStatusTextId);
        flow.HandleKey(Up); Assert.Equal(25, flow.FrontEnd.PasswordBuffer[0]);
        flow.HandleKey(Down); Assert.Equal(0, flow.FrontEnd.PasswordBuffer[0]);
        flow.HandleKey(Left); Assert.Equal(9, flow.FrontEnd.NameEntryCursor[0]);
        flow.HandleKey(Right); Assert.Equal(0, flow.FrontEnd.NameEntryCursor[0]);
        Assert.Equal(Enumerable.Repeat(0x46, 21).Concat(new[] { 0x47, 0x47 }),
            mixer.RecentPlays.Skip(editStart).Select(play => (int)play.Id));
        Assert.All(starts.Skip(editStart), Assert.True);
    }

    // leaf_gameplay_harness.c:1670-1671,1691-1707 gives decoded nibbles and fields;
    // encode those nibbles using retail tables D_8009C1AC/C1BC, entered only via host keys.
    [RetailFact]
    public void TenLetterCommitWritesRetailUnlocksAndPops()
    {
        var flow = OpenPassword();
        const string code = "ROPERERESU";
        string fe = Path.Combine(Assert.IsType<string>(LevelTerrainTests.FindDisc()), "CW", "FE.MIS");
        var mixer = new SoundMixer(SoundBank.FromMisFile(fe), MenuMusic.SampleRate);
        var starts = new List<bool>();
        flow.MenuSoundTriggered += id => starts.Add(mixer.PlayEffect(id));
        // Each key press is a separate front-end frame; allow retail voices to age as the host does.
        for (int i = 0; i < code.Length; i++)
        {
            int target = code[i] - 'A';
            int start = flow.FrontEnd.PasswordBuffer[i];
            for (int step = 0; step < (target - start + 26) % 26; step++)
            {
                flow.HandleKey(Down);
                mixer.StepTicks(5);
            }
            flow.HandleKey(Right);
            mixer.StepTicks(5);
        }
        Assert.Equal(code, new string(flow.FrontEnd.PasswordBuffer.Select(b => (char)('A' + b)).ToArray()));
        flow.HandleKey(Enter);
        Assert.Equal(new[] { 0x48, 0x4D }, mixer.RecentPlays.TakeLast(2).Select(p => (int)p.Id));
        Assert.All(starts.TakeLast(2), Assert.True);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Equal(PrecinctAssaultMenus.Hub1P, flow.FrontEnd.ActiveMenu);
        Assert.Equal(0, flow.FrontEnd.PasswordStatusTextId);
        Assert.Equal(5, flow.FrontEnd.CrimeWarProgress);
        Assert.Equal(5, flow.FrontEnd.SavedCrimeWarProgress);
        // The real PA list setup overwrites all five written records when f7 is set
        // (gSetupPrecinctAssaultMissionList.c:49-58); the C harness stubs that callee.
        foreach (int index in PrecinctAssaultData.PrecinctAssaultMissionList)
        {
            Assert.Equal(10, flow.FrontEnd.RecordState[index]);
            Assert.Equal(10, flow.FrontEnd.RecordState2[index]);
        }
        Assert.Equal(new[] { 1, 1, 0 }, flow.FrontEnd.Session.LoadoutColumnUnlocked);
        Assert.Equal(1, flow.FrontEnd.FrontEndListFlag);
        Assert.Equal(1, flow.FrontEnd.PlayerWrapLimit);
        Assert.Equal(1, flow.FrontEnd.LockedMenuFlag);
    }

    // gFrameCallback.c:57-60 increments the clock by 5 per frame; bit 9 selects the prompt pair.
    [RetailFact]
    public void FrontEndFramesAdvanceClockAndSwitchPrompts()
    {
        var flow = OpenPassword();
        for (int i = 0; i < 103; i++) flow.AdvanceFrontEnd(1.0 / 60);
        Assert.Equal(515, flow.FrontEnd.GameClock);
        var panel = Assert.IsType<MenuPanel>(flow.Panel((_, fallback) => fallback));
        Assert.Equal(new[] { (0x6E5, 0), (0x6E0, 1) }, panel.QueuedPrompts);
        Assert.Contains(panel.TextSprites, s => s.Y >= 0xC7 && s.Y < 0xD2);
        Assert.Contains(panel.TextSprites, s => s.Y >= 0xD2 && s.Y < 0xE0);
    }

    // gUpdateAndDrawFrontEndMenu.c:236-242,276-296; gUpdatePasswordScreen.c:127-162:
    // down increments S to T, breaking the checksum; the 0 low-byte path stays open with 0x4C.
    [RetailFact]
    public void InvalidCommitShowsStatusAndPlaysCuesOnMixer()
    {
        var flow = OpenPassword();
        string fe = Path.Combine(Assert.IsType<string>(LevelTerrainTests.FindDisc()), "CW", "FE.MIS");
        var mixer = new SoundMixer(SoundBank.FromMisFile(fe), MenuMusic.SampleRate);
        var starts = new List<bool>();
        flow.MenuSoundTriggered += id => starts.Add(mixer.PlayEffect(id));
        flow.HandleKey(Down);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Password, flow.Screen);
        Assert.Equal(0x3AAC, flow.FrontEnd.PasswordStatusTextId);
        Assert.Equal(new[] { 0x46, 0x48, 0x4C }, mixer.RecentPlays.Select(p => (int)p.Id));
        Assert.Equal(new[] { true, true, true }, starts);
        var panel = Assert.IsType<MenuPanel>(flow.Panel((_, fallback) => fallback));
        Assert.Equal(new[] { (0x11, 0x1F, 0x0A, 0x0A) }, panel.TextPaletteEntrySets);
        var status = panel.TextSprites.Where(s => s.Y >= 130 && s.Y < 145).ToArray();
        Assert.NotEmpty(status);
        Assert.All(status, s => Assert.Equal((124, 40, 40), (s.R, s.G, s.B)));
    }
}
