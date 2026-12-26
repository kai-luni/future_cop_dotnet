using FutureCop.Assets;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// TODO 360: the ten-letter password screen of func_8007F1F8 (gUpdatePasswordScreen.c) and its commit
/// func_8007EA78 (gApplyPasswordUnlocks.c), driven through the real PrecinctAssaultFrontEnd methods.
/// The input mapping is pinned from the retail dispatcher gUpdateAndDrawFrontEndMenu.c (item handler
/// actions: right 1, left 2, accept 3, up 4, down 5, draw 0) and the jump table jtbl_800121A4
/// (asm/us/main.s:2697); the draw's input_baseX is the descriptor x 0xA0 (gInitMenuDescriptor.c,
/// item 0 of D_8009B744 carries no text or icon).
/// </summary>
public sealed class PasswordEntryScreenTests
{
    private static readonly byte[] HarnessHexTable = System.Text.Encoding.ASCII.GetBytes("PONMLKJIHGFEDCBA");
    private static readonly byte[] HarnessOctTable = System.Text.Encoding.ASCII.GetBytes("QRSTUVWX");

    private static PrecinctAssaultFrontEnd ActivatedPasswordScreen()
    {
        var pa = new PrecinctAssaultFrontEnd();
        pa.RegisterPasswordMenu();
        pa.ActiveMenu = PrecinctAssaultMenus.Hub1P;
        pa.Panels.Activate(PrecinctAssaultMenus.Password, true);
        return pa;
    }

    /// <summary>
    /// leaf_hw_free_a_harness.c:1039 test_8007E7A8: the alternating table transform over the synthetic
    /// alphabets, with the guard byte past the tenth letter untouched.
    /// </summary>
    [Fact]
    public void SeedMatchesTheOriginalHarnessVector()
    {
        byte[] hex = System.Text.Encoding.ASCII.GetBytes("ACEGIKMOQSUWYBDF");
        byte[] oct = System.Text.Encoding.ASCII.GetBytes("HJLNPRTV");
        byte[] src = { 0, 2, 14, 5, 11, 1, 7, 0, 9, 4 };
        byte[] expected = { 0, 13, 0, 7, 5, 19, 1, 21, 2, 17 };
        var letters = new byte[11];
        letters.AsSpan().Fill(0xEE);

        PrecinctAssaultFrontEnd.SeedPasswordLetters(letters, src, hex, oct);

        Assert.Equal(expected, letters[..10]);
        Assert.Equal(0xEE, letters[10]);
    }

    /// <summary>
    /// gInitModeDependentState.c:52-92 through the real enter callback: armed flag, the ten boot
    /// letters the retail tables produce from the all-zero packed bytes, the scalar cursor word 0
    /// cleared (word 1 untouched) and the status text cleared.
    /// </summary>
    [Fact]
    public void InitSeedsTheBootLettersAndClearsTheScalarCursorAndStatus()
    {
        var pa = new PrecinctAssaultFrontEnd();
        pa.RegisterPasswordMenu();
        pa.NameEntryCursor[1] = 5;
        pa.PasswordStatusTextId = 0x3AAC;
        pa.ActiveMenu = PrecinctAssaultMenus.Hub1P;

        pa.Panels.Activate(PrecinctAssaultMenus.Password, true);

        Assert.Equal(1, pa.ArmedFlag);
        // D_8009C1AC "STCFGMBHRJDKLNQP" / D_8009C1BC "EIARUYOL" over ten zero bytes with the +i
        // rotation: S I C R G Y B L R I as letter indices.
        Assert.Equal(new byte[] { 18, 8, 2, 17, 6, 24, 1, 11, 17, 8 }, pa.PasswordBuffer);
        Assert.Equal(0, pa.NameEntryCursor[0]);
        Assert.Equal(5, pa.NameEntryCursor[1]);
        Assert.Equal(0, pa.PasswordStatusTextId);
    }

    /// <summary>
    /// gUpdatePasswordScreen.c:136-178 through HandlePasswordScreenInput: letter steps wrap 0..0x19,
    /// the cursor wraps 0..9, every edit clears the status text and plays its sound, and states of 6
    /// and above do nothing. The edit states move the scalar cursor word 0 while the highlight word
    /// follows ActivePlayer (the relation the C source marks Unknown).
    /// </summary>
    [Fact]
    public void EditStatesStepLettersAndCursorWithRetailWraps()
    {
        var pa = ActivatedPasswordScreen();
        pa.PasswordStatusTextId = 0x3AAC;

        pa.HandlePasswordScreenInput(5);               // down: letter up
        Assert.Equal(19, pa.PasswordBuffer[0]);
        Assert.Equal(0, pa.PasswordStatusTextId);
        Assert.Equal(new[] { 0x46 }, pa.Sounds);

        for (int i = 0; i < 19; i++) pa.HandlePasswordScreenInput(4); // up: letter down to 0
        Assert.Equal(0, pa.PasswordBuffer[0]);
        pa.HandlePasswordScreenInput(4);               // wraps 0 to 0x19
        Assert.Equal(0x19, pa.PasswordBuffer[0]);
        pa.HandlePasswordScreenInput(5);               // wraps 0x1A to 0
        Assert.Equal(0, pa.PasswordBuffer[0]);

        for (int i = 0; i < 9; i++) pa.HandlePasswordScreenInput(1); // right: cursor to 9
        Assert.Equal(9, pa.NameEntryCursor[0]);
        pa.HandlePasswordScreenInput(1);               // wraps 10 to 0
        Assert.Equal(0, pa.NameEntryCursor[0]);
        pa.HandlePasswordScreenInput(2);               // left: wraps below 0 to 9
        Assert.Equal(9, pa.NameEntryCursor[0]);
        Assert.Equal(0x47, pa.Sounds[^1]);

        int sounds = pa.Sounds.Count;
        byte[] before = pa.PasswordBuffer.ToArray();
        pa.HandlePasswordScreenInput(6);               // states of 6 and above return immediately
        pa.HandlePasswordScreenInput(7);
        Assert.Equal(sounds, pa.Sounds.Count);
        Assert.Equal(before, pa.PasswordBuffer);
        Assert.Equal(9, pa.NameEntryCursor[0]);

        // The edit states move word 0 (gScalarCursor); the highlight word follows ActivePlayer.
        pa.ActivePlayer = 1;
        pa.NameEntryCursor[1] = 4;
        pa.HandlePasswordScreenInput(2);
        Assert.Equal(8, pa.NameEntryCursor[0]);
        Assert.Equal(4, pa.NameEntryCursor[1]);
    }

    /// <summary>
    /// The state-0 commit of gUpdatePasswordScreen.c:127-135 through the production path: one letter
    /// step breaks the first checksum, so the status text 0x3AAC and sound 0x4C follow, the panel
    /// stays and not one unlock write happens.
    /// </summary>
    [Fact]
    public void InvalidCommitSetsStatusAndSoundWithoutSideEffects()
    {
        var pa = ActivatedPasswordScreen();
        byte[] recordsBefore = pa.RecordState.ToArray();
        byte[] records2Before = pa.RecordState2.ToArray();

        pa.HandlePasswordScreenInput(5);               // letter 0: 18 -> 19, buf[0] becomes 1
        pa.HandlePasswordScreenInput(3);               // accept: commit

        Assert.Equal(0x3AAC, pa.PasswordStatusTextId);
        Assert.Equal(new[] { 0x46, 0x4C }, pa.Sounds);
        Assert.Equal(PrecinctAssaultMenus.Password, pa.ActiveMenu); // no panel pop
        AssertFreshStateUntouched(pa, recordsBefore, records2Before);
    }

    /// <summary>
    /// A letter outside its position's alphabet (gApplyPasswordUnlocks.c:115-141) is rejected the same
    /// way: 'B' is not an octal digit of D_8009C1BC "EIARUYOL", reached here through the edit states.
    /// </summary>
    [Fact]
    public void DecodeMissCommitIsRejectedWithoutSideEffects()
    {
        var pa = ActivatedPasswordScreen();
        byte[] recordsBefore = pa.RecordState.ToArray();
        byte[] records2Before = pa.RecordState2.ToArray();

        pa.HandlePasswordScreenInput(1);               // cursor to letter 1
        for (int i = 0; i < 7; i++) pa.HandlePasswordScreenInput(4); // letter 1: 8 -> 1 ('B')
        Assert.Equal(1, pa.PasswordBuffer[1]);
        pa.HandlePasswordScreenInput(3);

        Assert.Equal(0x3AAC, pa.PasswordStatusTextId);
        Assert.Equal(0x4C, pa.Sounds[^1]);
        Assert.Equal(PrecinctAssaultMenus.Password, pa.ActiveMenu);
        AssertFreshStateUntouched(pa, recordsBefore, records2Before);
    }

    /// <summary>The no-side-effect check over a fresh front end: every unlock write target keeps its
    /// boot value and the mission records are byte-identical.</summary>
    private static void AssertFreshStateUntouched(PrecinctAssaultFrontEnd pa, byte[] recordsBefore,
        byte[] records2Before)
    {
        Assert.Equal(0, pa.FrontEndListFlag);
        Assert.Equal(0, pa.PlayerWrapLimit);
        Assert.Equal(0, pa.PausedMenuFlag);
        Assert.Equal(0, pa.LockedMenuFlag);
        Assert.Equal(0, pa.CrimeWarProgress);
        Assert.Equal(0, pa.SavedCrimeWarProgress);
        Assert.Equal(0, pa.SelectedMission);
        Assert.Equal(0, pa.ListMin);
        Assert.Equal(0, pa.ListMax);
        Assert.Equal(0, pa.ListMode);
        Assert.Equal(0, pa.ListCount);
        Assert.Equal(0u, pa.ListTable);
        Assert.Equal(0, pa.UnlockFlag);
        Assert.Equal(recordsBefore, pa.RecordState);
        Assert.Equal(records2Before, pa.RecordState2);
        Assert.All(pa.Session.LoadoutColumnUnlocked, v => Assert.Equal(0, v));
    }

    /// <summary>
    /// A successful commit through the production path: the packed progress round-trips through the
    /// seeded letters back into the same session values, sound 0x4D plays and the panel pops
    /// (gUpdatePasswordScreen.c:127-134). The packed bytes are gPackInputRecord over the seeded state.
    /// </summary>
    [Fact]
    public void ValidCommitRoundTripsThePackedProgressAndPopsThePanel()
    {
        var pa = new PrecinctAssaultFrontEnd();
        var list = PrecinctAssaultData.PrecinctAssaultMissionList;
        pa.CrimeWarProgress = 3;
        int[] stages = { 5, 4, 2, 6, 0 };
        for (int k = 0; k < 5; k++)
        {
            pa.RecordState[list[k]] = (byte)stages[k];
            pa.RecordState2[list[k]] = 9;              // the +0x20 writes must overwrite these
        }
        pa.RegisterPasswordMenu();
        pa.ActiveMenu = PrecinctAssaultMenus.Hub1P;
        pa.Panels.Activate(PrecinctAssaultMenus.Password, true);

        Assert.Equal(new byte[] { 8, 3, 4, 0, 4, 2, 2, 0, 5, 0 }, pa.PackedPasswordBytes.ToArray());

        pa.HandlePasswordScreenInput(3);               // accept: commit

        Assert.Equal(0, pa.PasswordStatusTextId);
        Assert.Equal(new[] { 0x4D }, pa.Sounds);
        Assert.Equal(PrecinctAssaultMenus.Hub1P, pa.ActiveMenu);       // gPopMenuPanel
        Assert.Equal(3, pa.CrimeWarProgress);                           // n0 round-trips
        Assert.Equal(3, pa.SavedCrimeWarProgress);
        for (int k = 0; k < 5; k++)
        {
            Assert.Equal(stages[k], pa.RecordState[list[k]]);           // +0x1F writes
            Assert.Equal(stages[k], pa.RecordState2[list[k]]);          // +0x20 writes
        }
        Assert.Equal(0, pa.FrontEndListFlag);                           // no flag was set
        Assert.Equal(0, pa.PlayerWrapLimit);
        Assert.Equal(0, pa.PausedMenuFlag);
        Assert.Equal(0, pa.LockedMenuFlag);
        Assert.Equal(0, pa.UnlockFlag);                                 // records are not all 10
        Assert.Equal((0, 3, 0, 3), (pa.ListMode, pa.ListMax, pa.ListMin, pa.SelectedMission));
        Assert.Equal(8, pa.ListCount);
    }

    /// <summary>The sentinel fixture of leaf_gameplay_harness.c:1638 pw_reset, mapped to the port.</summary>
    private static PrecinctAssaultFrontEnd HarnessFixture(byte[] password, int split)
    {
        var pa = new PrecinctAssaultFrontEnd();
        password.CopyTo(pa.PasswordBuffer, 0);
        pa.RecordState.AsSpan().Fill(0xA5);             // gWideTextTable filled 0xA5
        pa.RecordState2.AsSpan().Fill(0xA5);
        for (int i = 0; i < 3; i++) pa.Session.LoadoutColumnUnlocked[i] = 0x77777777;
        pa.Session.Split = split;                       // session +0x5C
        pa.FrontEndListFlag = 0x77;
        pa.PlayerWrapLimit = 0x77;
        pa.PausedMenuFlag = 0x77;
        pa.LockedMenuFlag = 0x77;
        pa.CrimeWarProgress = 0x77;
        pa.SavedCrimeWarProgress = 0x77;
        pa.SelectedMission = 0x77;
        pa.ListMin = 0x77;
        pa.ListMax = 0x77;
        pa.ListMode = 0x77;
        pa.ListCount = 0x77;
        pa.ListTable = 0x77777777;
        pa.UnlockFlag = 0x77;
        return pa;
    }

    /// <summary>pw_untouched of leaf_gameplay_harness.c:1656: no write and no callee effect at all.</summary>
    private static void AssertEqualUntouched(PrecinctAssaultFrontEnd pa, byte[] recordsBefore,
        byte[] records2Before)
    {
        Assert.Equal(0x77, pa.FrontEndListFlag);
        Assert.Equal(0x77, pa.PlayerWrapLimit);
        Assert.Equal(0x77, pa.PausedMenuFlag);          // proves gUpdateMainMenuUnlocks never ran
        Assert.Equal(0x77, pa.LockedMenuFlag);
        Assert.Equal(0x77, pa.CrimeWarProgress);
        Assert.Equal(0x77, pa.SavedCrimeWarProgress);
        Assert.Equal(0x77, pa.SelectedMission);
        Assert.Equal(0x77, pa.ListMin);
        Assert.Equal(0x77, pa.ListMax);
        Assert.Equal(0x77, pa.ListMode);                // proves the list setup never ran
        Assert.Equal(0x77, pa.ListCount);
        Assert.Equal(0x77777777u, pa.ListTable);
        Assert.Equal(0x77, pa.UnlockFlag);              // proves func_80077FFC never ran
        Assert.Equal(recordsBefore, pa.RecordState);
        Assert.Equal(records2Before, pa.RecordState2);
        Assert.All(pa.Session.LoadoutColumnUnlocked, v => Assert.Equal(0x77777777, v));
    }

    /// <summary>
    /// leaf_gameplay_harness.c:1689 test_password, pw1: accepted with flags 1101011 and stages
    /// 5,3,4,2,6,0. The harness stubs the list setup and the unlock refresh, so its "untouched"
    /// assertions do not apply to the real callees: gSetupCrimeWarMissionList.c:54-58 raises the
    /// progress to 8 while D_8009F3C0 is set and gUpdateMainMenuUnlocks.c:48-61 latches both menu
    /// flags. The expectations below derive from those real C units; the mission records land on the
    /// retail list D_8009B72C = 3,7,10,15,6 where the harness used its synthetic 3,0,7,12,5.
    /// </summary>
    [Fact]
    public void HarnessPw1AppliesFlagsStagesAndTheRealCalleeEffects()
    {
        var pa = HarnessFixture(new byte[] { 0x07, 0x16, 0x00, 0x10, 0x07, 0x10, 0x07, 0x10, 0x0F, 0x14 }, 0);

        int result = pa.ApplyPasswordUnlocks(HarnessHexTable, HarnessOctTable);

        Assert.Equal(1, result);
        Assert.Equal(new[] { 1, 1, 0 }, pa.Session.LoadoutColumnUnlocked); // +0x8C, +0x90, +0x94 = f3
        Assert.Equal(1, pa.FrontEndListFlag);                               // f7
        Assert.Equal(1, pa.PlayerWrapLimit);                               // f4
        Assert.Equal(1, pa.LockedMenuFlag);                                 // f6
        Assert.Equal(1, pa.PausedMenuFlag);                                 // real gUpdateMainMenuUnlocks
        var list = PrecinctAssaultData.PrecinctAssaultMissionList;
        int[] stages = { 3, 4, 2, 6, 0 };                                   // n1..n5
        for (int k = 0; k < 5; k++)
        {
            Assert.Equal(stages[k], pa.RecordState[list[k]]);
            Assert.Equal(stages[k], pa.RecordState2[list[k]]);
        }
        Assert.Equal(0xA5, pa.RecordState[1]);                              // entries outside the list
        Assert.Equal(8, pa.CrimeWarProgress);                               // real list setup, flag set
        Assert.Equal(8, pa.SavedCrimeWarProgress);
        Assert.Equal((0, 7, 0, 7), (pa.ListMode, pa.ListMax, pa.ListMin, pa.SelectedMission));
        Assert.Equal(0, pa.UnlockFlag);
    }

    /// <summary>
    /// pw2 with session +0x5C == 1: the all-ten promotion folds n2 + n1 - 20 into n5 and the real
    /// Precinct Assault list setup (D_8009F3C0 still 0x77 from the fixture) resets all five records
    /// to 10, which the stubbed harness list setup did not do.
    /// </summary>
    [Fact]
    public void HarnessPw2PromotesTheAllTenCaseThroughThePrecinctList()
    {
        var pa = HarnessFixture(new byte[] { 0x06, 0x14, 0x08, 0x15, 0x0F, 0x11, 0x0F, 0x17, 0x00, 0x13 }, 1);

        int result = pa.ApplyPasswordUnlocks(HarnessHexTable, HarnessOctTable);

        Assert.Equal(1, result);
        Assert.All(pa.Session.LoadoutColumnUnlocked, v => Assert.Equal(0x77777777, v)); // no flag set
        Assert.Equal(0x77, pa.FrontEndListFlag);
        Assert.Equal(8, pa.CrimeWarProgress);                               // n0 11 clamped to 8
        Assert.Equal(8, pa.SavedCrimeWarProgress);
        var list = PrecinctAssaultData.PrecinctAssaultMissionList;
        foreach (int record in list)
        {
            Assert.Equal(10, pa.RecordState[record]);                       // real PA setup, flag set
            Assert.Equal(10, pa.RecordState2[record]);
        }
        Assert.Equal(1, pa.UnlockFlag);
        Assert.Equal((1, 4, 0, 0), (pa.ListMode, pa.ListMax, pa.ListMin, pa.SelectedMission));
        Assert.Equal(5, pa.ListCount);
        Assert.Equal(1, pa.PausedMenuFlag);                                 // real unlock refresh
        Assert.Equal(1, pa.LockedMenuFlag);
    }

    /// <summary>pw2 again with session +0x5C == 0: the Crime War branch caps the list at min(8, 7).</summary>
    [Fact]
    public void HarnessPw2CrimeWarBranchCapsTheListAtSeven()
    {
        var pa = HarnessFixture(new byte[] { 0x06, 0x14, 0x08, 0x15, 0x0F, 0x11, 0x0F, 0x17, 0x00, 0x13 }, 0);

        int result = pa.ApplyPasswordUnlocks(HarnessHexTable, HarnessOctTable);

        Assert.Equal(1, result);
        Assert.Equal(8, pa.CrimeWarProgress);
        Assert.Equal((0, 7, 0, 7), (pa.ListMode, pa.ListMax, pa.ListMin, pa.SelectedMission));
        var list = PrecinctAssaultData.PrecinctAssaultMissionList;
        int[] stages = { 10, 10, 10, 10, 5 };                               // n1..n5 after promotion
        for (int k = 0; k < 5; k++)
            Assert.Equal(stages[k], pa.RecordState[list[k]]);
    }

    /// <summary>pw8: the promotion also fires at n1 exactly 10 (n5 = 12 + 10 - 20 = 2).</summary>
    [Fact]
    public void HarnessPw8PromotesAtExactlyTen()
    {
        var pa = HarnessFixture(new byte[] { 0x06, 0x14, 0x04, 0x13, 0x0F, 0x11, 0x0F, 0x17, 0x09, 0x13 }, 0);

        int result = pa.ApplyPasswordUnlocks(HarnessHexTable, HarnessOctTable);

        Assert.Equal(1, result);
        var list = PrecinctAssaultData.PrecinctAssaultMissionList;
        int[] stages = { 10, 10, 10, 10, 2 };
        for (int k = 0; k < 5; k++)
            Assert.Equal(stages[k], pa.RecordState[list[k]]);
        Assert.Equal(8, pa.CrimeWarProgress);                               // real list setup, flag set
    }

    /// <summary>
    /// pw3/pw4/pw7 (second, third and first checksum mismatch) and pw5/pw6 (letter outside the odd
    /// and even alphabets): all return 0 with no side effect, the pw_untouched fixture check.
    /// </summary>
    [Theory]
    [InlineData(new byte[] { 0x07, 0x16, 0x00, 0x10, 0x07, 0x10, 0x07, 0x10, 0x0F, 0x12 })] // pw3
    [InlineData(new byte[] { 0x07, 0x16, 0x00, 0x10, 0x07, 0x10, 0x07, 0x10, 0x0B, 0x14 })] // pw4
    [InlineData(new byte[] { 0x07, 0x16, 0x00, 0x00, 0x07, 0x10, 0x07, 0x10, 0x0F, 0x14 })] // pw5
    [InlineData(new byte[] { 0x10, 0x16, 0x00, 0x10, 0x07, 0x10, 0x07, 0x10, 0x0F, 0x14 })] // pw6
    [InlineData(new byte[] { 0x06, 0x16, 0x00, 0x10, 0x07, 0x10, 0x07, 0x10, 0x0F, 0x14 })] // pw7
    public void HarnessRejectedVectorsReturnZeroWithoutSideEffects(byte[] password)
    {
        var pa = HarnessFixture(password, 0);
        byte[] recordsBefore = pa.RecordState.ToArray();
        byte[] records2Before = pa.RecordState2.ToArray();

        int result = pa.ApplyPasswordUnlocks(HarnessHexTable, HarnessOctTable);

        Assert.Equal(0, result);
        AssertEqualUntouched(pa, recordsBefore, records2Before);
    }

    /// <summary>
    /// The full state-0 draw of gUpdatePasswordScreen.c:179-226 over the real FE.MIS font banks: the
    /// prompt pair on the clock bit, the heading, caption and code draws, and the ten-letter row with
    /// its highlight quad. Bank 1 is active (descriptor +8 = 1 via gSyncMenuFontBank); its widest
    /// glyph is 15 and its tallest 11 (the Cfnt records of CW/FE.MIS), the boot letters spell
    /// SICRGYBLRI, and the row starts at 0xA0 - 5 * (15 + 1) = 80 with a 16-pixel pitch.
    /// </summary>
    [RetailFact]
    public void DrawQueuesPromptsAndDrawsTheHighlightedLetterRow()
    {
        string feMis = Path.Combine(Assert.IsType<string>(LevelTerrainTests.FindDisc()), "CW", "FE.MIS");
        var pa = new PrecinctAssaultFrontEnd();
        pa.RegisterPasswordMenu();
        pa.Panels.Fonts.Load(File.ReadAllBytes(feMis));
        pa.ActiveMenu = PrecinctAssaultMenus.Hub1P;
        pa.Panels.Activate(PrecinctAssaultMenus.Password, true);
        Assert.Equal(1, pa.Panels.Fonts.CurrentIndex);   // descriptor +8 = 1

        var texts = new List<string>();
        var strings = new List<(string Text, int X, int Y, int Colour)>();
        var quads = new List<(int X, int Y, int W, int H, int Link, int R)>();
        var callees = new PasswordScreenDrawCallees(
            (text, x, y, colour) => strings.Add((System.Text.Encoding.ASCII.GetString(text[..1]), x, y, colour)),
            (x, y, w, h, link, r, g, b) => quads.Add((x, y, w, h, link, r)));

        pa.DrawPasswordScreen((text, x, y, colour, id, alignX, alignY, font) =>
            texts.Add($"{x:X} {y:X} {colour:X} {id:X} {alignX} {alignY} {font}"), callees);

        Assert.Equal(new[] { "A0 3C 10 3A98 4 8 1", "A0 A2 10 3AB6 4 8 2" }, texts.Take(2).ToArray());
        Assert.Equal(3, texts.Count);                    // heading, caption, code
        Assert.Equal(new[] { (0x3AA2, 0), (0x10CC, 1) }, pa.QueuedPrompts.ToArray());
        Assert.Equal(new[]
        {
            ("S", 82, 100, 8), ("I", 101, 100, 0xF), ("C", 113, 100, 0xF), ("R", 129, 100, 0xF),
            ("G", 145, 100, 0xF), ("Y", 162, 100, 0xF), ("B", 177, 100, 0xF), ("L", 195, 100, 0xF),
            ("R", 209, 100, 0xF), ("I", 229, 100, 0xF),
        }, strings.ToArray());
        Assert.Equal(new[] { (80, 113, 15, 2, 10, 0x80) }, quads.ToArray());

        // The prompt pair alternates on bit 9 of D_8009FA60 and the shade on bits 4..6.
        pa.GameClock = 0x210;
        pa.DrawPasswordScreen((text, x, y, colour, id, alignX, alignY, font) => { }, callees);
        Assert.Equal(new[] { (0x6E5, 0), (0x6E0, 1) }, pa.QueuedPrompts.Skip(2).ToArray());
        Assert.Equal(0xA0, quads[^1].R);                 // table[1] 0x20 + 0x80

        // A pending status text is recoloured and drawn first (gUpdatePasswordScreen.c:180-182).
        pa.PasswordStatusTextId = 0x3AAC;
        texts.Clear();
        pa.DrawPasswordScreen((text, x, y, colour, id, alignX, alignY, font) =>
            texts.Add($"{x:X} {y:X} {colour:X} {id:X} {alignX} {alignY} {font}"), callees);
        Assert.Equal((0x11, 0x1F, 0x0A, 0x0A), pa.TextPaletteEntrySets[^1]);
        Assert.Equal("A0 82 11 3AAC 4 8 1", texts[0]);

        // The highlight column is word ActivePlayer of D_8009F8F8, not the edited scalar word 0.
        pa.ActivePlayer = 1;
        pa.NameEntryCursor[1] = 3;
        strings.Clear(); quads.Clear();
        pa.DrawPasswordScreen((text, x, y, colour, id, alignX, alignY, font) => { }, callees);
        Assert.Equal(("R", 129, 100, 8), strings[3]);
        Assert.Equal((128, 113, 15, 2, 10, 0xA0), quads[^1]);
        Assert.All(strings.Where((s, i) => i != 3), s => Assert.Equal(0xF, s.Colour));
    }
}
