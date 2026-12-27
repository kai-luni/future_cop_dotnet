using FutureCop.Game;

namespace FutureCop.Assets;

/// <summary>Front-end menu descriptors named by their retail addresses (docs/precinct-assault-path.md).</summary>
public static class PrecinctAssaultMenus
{
    public const uint MainMenu = 0x800A3808;          // D_800A3808 gMenuDescriptor
    public const uint PlayerSetup = 0x800A37A8;       // D_800A37A8
    public const uint PlayerSetup2P = 0x800A37D8;     // D_800A37D8
    public const uint BriefingSkip = 0x800A3688;      // D_800A3688, bypassed by func_8007B004
    public const uint Hub1P = 0x800A38C8;             // D_800A38C8, pushed by func_8007A5F0 (1P split)
    public const uint Hub2PSplit = 0x800A3898;        // D_800A3898, pushed by func_8007A5F0 (2P menu)
    public const uint SetupNoSplit = 0x800A3868;      // D_800A3868, pushed by func_8007A5F0 when +0x5C == 0
    public const uint LevelSelect = 0x800A3838;       // D_800A3838 gScreenDescriptor
    public const uint Loadout1P = 0x800A3628;         // D_800A3628
    public const uint Loadout2P = 0x800A3658;         // D_800A3658
    public const uint AudioOptions = 0x800A3778;       // D_800A3778 gAudioOptionsMenuDescriptor
    public const uint ControllerSetup = 0x800A3748;   // D_800A3748 gControllerSetupMenuDescriptor
    public const uint Password = 0x800A35F8;          // D_800A35F8 gPasswordMenuDescriptor
    public const uint ProfileLoad = 0x800A36E8;       // D_800A36E8 gProfileDetailMenuDescriptor
    public const uint ProfileSave = 0x800A36B8;       // D_800A36B8 gProfileNameEntryMenuDescriptor
    public const uint MemoryCardPrompt = 0x800A3718;  // D_800A3718 gMenuActivationBlock
}

/// <summary>The 0xF4-byte session block behind gGameSession (D_8009FA94); only proven fields.</summary>
public sealed class PrecinctAssaultSession
{
    /// <summary>+0x08: player option copied to/from D_8009F8F0.</summary>
    public int PlayerOption { get; set; }
    /// <summary>+0x0C: player count (1 or 2).</summary>
    public int Players { get; set; }
    /// <summary>+0x28..+0x3C: six loadout values (columns 0..2 for player 0, then player 1).</summary>
    public int[] Loadout { get; } = new int[6];
    /// <summary>+0x4C: level row chosen in the level-select sub list.</summary>
    public int LevelRow { get; set; }
    /// <summary>+0x5C: game type, 1 for Precinct Assault, 0 for Crime War.</summary>
    public int Split { get; set; }
    /// <summary>+0x8C/+0x90/+0x94: when non-zero the loadout column minimum is 0, else 1.</summary>
    public int[] LoadoutColumnUnlocked { get; } = new int[3];
    /// <summary>+0x98: second player option copied to/from D_8009F8F4.</summary>
    public int PlayerOption2 { get; set; }
}

/// <summary>One gLoadoutTable (D_8009C0A8) entry: item list, row count, clamp bounds.</summary>
public sealed class PrecinctAssaultLoadoutColumn
{
    public uint Items { get; set; }
    public byte Count { get; set; }
    public byte Min { get; set; }
    public byte Max { get; set; }
}

/// <summary>gDrawAlignedString (func_80049100, gDrawAlignedString.c:42-65): one NUL-terminated string
/// drawn at (x, y) in a text palette colour. The password letter row emits one single-character string
/// per cell through this callee (gUpdatePasswordScreen.c:223).</summary>
public delegate void AlignedStringDraw(ReadOnlySpan<byte> text, int x, int y, int colour);

/// <summary>gEmitFlatQuadRect (func_80082EF0): an opaque flat quad (x, y, width, height, link, r, g, b).
/// The password letter row emits the highlight quad of the selected cell through this callee
/// (gUpdatePasswordScreen.c:218).</summary>
public delegate void FlatQuadRectDraw(int x, int y, int width, int height, int link, int r, int g, int b);

/// <summary>
/// The state-0 draw callees of func_8007F1F8 that stay external to the front end: gDrawAlignedString
/// and gEmitFlatQuadRect of the ten-letter row. The font metrics the row reads come from the
/// registered banks (FrontEndPanelService.Fonts), so they need no adapter. The current
/// tools/FcMainMenu/MenuFlow.cs host path passes null and draws everything except the letter row.
/// </summary>
public sealed class PasswordScreenDrawCallees
{
    public PasswordScreenDrawCallees(AlignedStringDraw drawAlignedString, FlatQuadRectDraw emitFlatQuadRect)
    {
        DrawAlignedString = drawAlignedString;
        EmitFlatQuadRect = emitFlatQuadRect;
    }
    public AlignedStringDraw DrawAlignedString { get; }
    public FlatQuadRectDraw EmitFlatQuadRect { get; }
}

/// <summary>
/// Single-player Precinct Assault front-end state, ported from the retail C units listed on
/// each method. UI-free: menu pushes, sounds and draw requests are recorded as events.
/// Fields mirror retail globals; defaults are the retail boot image.
/// </summary>
public sealed class PrecinctAssaultFrontEnd
{
    public PrecinctAssaultFrontEnd()
    {
        Panels = new FrontEndPanelService(this);
        Panels.RefreshUnlocks = UpdateMainMenuUnlocks;
    }
    public FrontEndPanelService Panels { get; }
    public PrecinctAssaultSession Session { get; } = new();

    public byte FrontEndListFlag;        // D_8009F3C0 unlock-all cheat
    /// <summary>
    /// D_8009F3C1 gPlayerWrapLimit. The executable image initializes it to 0, and the image stores to it
    /// at two places only: the password commit (0x8007EE44, gApplyPasswordUnlocks.c:233), ported as
    /// <see cref="ApplyPasswordUnlocks"/>, and applying a loaded profile (0x800819C0, gHandleProfileSlotWidget.c:300),
    /// now in <see cref="ProfileSaveSystem"/> (load confirm is within func_8008125C).
    /// </summary>
    public byte PlayerWrapLimit;
    public byte UnlockFlag;              // D_8009F3C2
    public sbyte SelectedMission;        // D_8009F880
    public sbyte ListMin;                // D_8009F881
    public sbyte ListMax;                // D_8009F882
    public uint ListTable;               // D_8009F884 (retail address of the active list)
    public byte ListCount;               // D_8009F888
    public byte ListMode;                // D_8009F889 (0 Crime War, 1 Precinct Assault)
    public byte CrimeWarProgress;        // D_8009F458
    public byte SavedCrimeWarProgress;   // D_8009F3F1
    public byte PrecinctProgress;        // D_8009F459
    public int SelectLock;               // D_800A35CC
    public byte BriefingShown;           // D_8009F3E6 gLayoutPointerFlagA
    public byte CrimeWarRulesShown;      // D_8009F3E7 gLayoutPointerFlagB
    public int DeferredTransition;       // D_8009F8C8
    public string? PendingMovie;         // D_8009F8C4
    public int PlayerSelection;          // D_8009F8F0
    public int PlayerSelection2;         // D_8009F8F4
    public int[] Ready = new int[2];     // D_8009F8E0 / D_8009F8E4
    public int ActivePlayer;             // D_8009F8B8
    public sbyte[] MenuDepth = new sbyte[2]; // D_8009F8C0 / D_8009F8C1 (also the per-player name-edit flag, gHandleNameEntryGrid.c:95-100)
    public sbyte SelectedRow;            // D_8009F87E
    public sbyte LineCount;              // D_8009F87F
    public byte UiHold;                  // D_8009F8BD
    public byte UiInteractionEnabled = 1; // D_8009F8BE (gSetupFrontEndMenus.c:270)
    /// <summary>
    /// D_800A6FE0: the front-end name table, nine bytes per player (eight characters plus the NUL
    /// gDecodeGlyphsToName writes at dst[len]). The field starts on the executable defaults
    /// D_8009F474/D_8009F47C (asm/us/main.s:167457-167465 holds "Play 1"/"Play 2"); boot replaces
    /// them with the text ids 0xC8/0xD2 when those resolve (gSetupTitleScreenPlayerNames.c:53-64).
    /// The loadout screen draws the slots (gDrawLoadoutScreen.c:79-81,108).
    /// </summary>
    public byte[] PlayerNameTable { get; } = BootNameTable();
    /// <summary>D_800A3928: the eight glyph cells per player the name edit session encodes into and
    /// decodes from (gHandleNameEntryGrid.c:97,102).</summary>
    public byte[] NameEntryCells { get; } = new byte[2 * NameEntryGlyphs.CellCount];
    /// <summary>D_8009F8F8: the glyph cursor word per player, zeroed when a session opens
    /// (gHandleNameEntryGrid.c:101). The password screen shares the same words: its edit states move
    /// the scalar gScalarCursor, which is word 0 (gUpdatePasswordScreen.c:11-12 declares both symbols
    /// at D_8009F8F8), while its draw highlights word ActivePlayer (:204-207).</summary>
    public int[] NameEntryCursor { get; } = new int[2];
    public string ModuleName = PrecinctAssaultData.InitialModuleName; // D_8009B300
    public string? PendingModule;        // D_8009F3EC
    public byte LoadScreen = PrecinctAssaultData.InitialLoadScreen;  // D_8009F3F0
    public byte ReturnMode;              // D_8009F45A (1 Crime War, 2 Precinct Assault)
    public byte RowClear;                // D_8009FA10
    public int ScreenState;              // D_8009FA00 (5 = leave the front end, start the level)
    /// <summary>
    /// D_8009F9A8: the mirror of the state block's unk10 that gGameMain refreshes every frame
    /// (gGameMain.c:150). It is 0 once the front end is interactive again, which is the value
    /// gResumeFrontEndForReturnMode.c:67 requires before it grows the progress window.
    /// </summary>
    public int PendingScreenState;
    /// <summary>D_8009F924/926/928: loadout row index [column, player].</summary>
    public sbyte[,] LoadoutSelection = new sbyte[3, 2];
    public PrecinctAssaultLoadoutColumn[] LoadoutTable = PrecinctAssaultData.InitialLoadoutTable
        .Select(t => new PrecinctAssaultLoadoutColumn { Items = t.Items, Count = t.Count, Min = t.Min, Max = t.Max })
        .ToArray();
    public short ScaleP1 = 100, ScaleP2 = 100;                 // D_8009BB66 / D_8009BBBA
    public short LoadoutScaleP1 = 100, LoadoutScaleP2 = 100;   // D_8009B7E6 / D_8009B856
    /// <summary>Mission record state bytes +0x1F/+0x20 (mutable; save data may change them).</summary>
    public byte[] RecordState = PrecinctAssaultData.MissionRecords.Select(r => r.InitialState).ToArray();
    public byte[] RecordState2 = PrecinctAssaultData.MissionRecords.Select(r => r.InitialState2).ToArray();

    /// <summary>D_8009F468: active menu descriptor address.</summary>
    public uint ActiveMenu = PrecinctAssaultMenus.MainMenu;
    /// <summary>Bytes of menu descriptors keyed by retail address (e.g. 0x800A37AB, 0x800A362B).</summary>
    public Dictionary<uint, byte> MenuBytes { get; } = new();
    /// <summary>Descriptor +0x24 parent links keyed by descriptor address.</summary>
    public Dictionary<uint, uint> MenuParent { get; } = new();
    /// <summary>Descriptor +0x10 enter callbacks keyed by descriptor address (gSetupFrontEndMenus.c unk10 stores).</summary>
    public Dictionary<uint, Action> MenuEnterCallbacks { get; } = new();
    /// <summary>Descriptor +0x14 exit callbacks keyed by descriptor address (gPopMenuPanel.c:44-46).</summary>
    public Dictionary<uint, Action> MenuExitCallbacks { get; } = new();
    /// <summary>Descriptors whose +0x10 is gEnterGameHubMenuCallback (D_8007B3F4); gActivateMenuPanel.c:78-80 re-runs it.</summary>
    public HashSet<uint> HubEnterDescriptors { get; } = new();

    // Events recorded instead of calling UI/sound code.
    public List<uint> PushedMenus { get; } = new();          // func_80078650(menu, 1)
    public List<int> Sounds { get; } = new();                // func_80046C84(id, 0)
    public List<(int Id, int Slot)> QueuedPrompts { get; } = new(); // func_80078B34
    public int ProfileSlotDraws;                             // func_8007B460
    /// <summary>gSetTextPaletteEntry (func_800493C0) calls, as (index, blue, green, red) in the C
    /// argument order; the password draw sets entry 0x11 before drawing a pending status text
    /// (gUpdatePasswordScreen.c:181).</summary>
    public List<(int Index, int Blue, int Green, int Red)> TextPaletteEntrySets { get; } = new();

    public byte GetMenuByte(uint address) => MenuBytes.TryGetValue(address, out var b) ? b : (byte)0;
    public void SetMenuByte(uint address, byte value) => MenuBytes[address] = value;
    private sbyte ActiveMenuByte(int offset) => (sbyte)GetMenuByte(ActiveMenu + (uint)offset);

    public MissionRecord SelectedRecord =>
        PrecinctAssaultData.MissionRecords[PrecinctAssaultData.MissionList(ListTable)[SelectedMission]];
    private int SelectedRecordIndex => SelectedRecord.Index;

    /// <summary>
    /// gCrimeWarProgress[gMissionListMode]: D_8009F458 is an array the list draw
    /// (gDrawProfileSlotList.c:157,190) and func_800782EC (:70-75) index with D_8009F889, so mode 0
    /// (Crime War) uses D_8009F458 and mode 1 (Precinct Assault) its neighbour D_8009F459.
    /// </summary>
    public byte ListProgress
    {
        get => ListMode == 0 ? CrimeWarProgress : PrecinctProgress;
        set { if (ListMode == 0) CrimeWarProgress = value; else PrecinctProgress = value; }
    }

    /// <summary>func_800776B8 gSetupCrimeWarMissionList.</summary>
    public void SetupCrimeWarMissionList()
    {
        SelectedMission = 0; ListMin = 0; ListMode = 0;
        if (FrontEndListFlag != 0) { ListMax = 7; CrimeWarProgress = 8; SavedCrimeWarProgress = 8; }
        else ListMax = 0;
        ListTable = PrecinctAssaultData.CrimeWarMissionListAddress;
        ListCount = 8;
    }

    /// <summary>func_80077708 gSetupPrecinctAssaultMissionList.</summary>
    public void SetupPrecinctAssaultMissionList()
    {
        SelectedMission = 0; ListMin = 0; ListMode = 1;
        if (FrontEndListFlag != 0)
        {
            foreach (var r in PrecinctAssaultData.PrecinctAssaultMissionList) { RecordState[r] = 10; RecordState2[r] = 10; }
            UpdatePrecinctUnlockFlag();
        }
        ListTable = PrecinctAssaultData.PrecinctAssaultMissionListAddress;
        ListMax = (sbyte)(UnlockFlag + 3);
        ListCount = (byte)(UnlockFlag + 4);
    }

    /// <summary>Latched unlock state used by gUpdateMainMenuUnlocks.c:48-61.</summary>
    public byte PausedMenuFlag, LockedMenuFlag;
    public MainMenu MainMenu { get; } = new();

    // gUpdateMainMenuUnlocks.c:46-62: once enabled, the two entries stay enabled.
    public void UpdateMainMenuUnlocks()
    {
        if (FrontEndListFlag != 0 || PausedMenuFlag != 0 || CrimeWarProgress == 8)
        {
            PausedMenuFlag = 1;
            MainMenu.Enable(2);
        }
        if (FrontEndListFlag != 0 || LockedMenuFlag != 0 ||
            PrecinctAssaultData.PrecinctAssaultMissionList.All(index => RecordState[index] == 10))
        {
            LockedMenuFlag = 1;
            MainMenu.Enable(5);
        }
    }

    /// <summary>D_800A3938 gPackedPasswordBytes, written by <see cref="PackCurrentProgressPassword"/> only.</summary>
    private readonly byte[] _packedPasswordBytes = new byte[CodeDisplayDecoder.PackedByteCount];
    public ReadOnlySpan<byte> PackedPasswordBytes => _packedPasswordBytes;

    /// <summary>D_800A3948 gPasswordBuffer: the ten letter indices 0..25 of the code entry
    /// (gUpdatePasswordScreen.c:13, gInitModeDependentState.c:63-77).</summary>
    public byte[] PasswordBuffer { get; } = new byte[10];
    /// <summary>D_8009F92A gStatusTextId: the pending status text id, 0 while no message is pending
    /// (gUpdatePasswordScreen.c:14).</summary>
    public int PasswordStatusTextId;
    /// <summary>D_8009FAC4 gArmedFlag, set to 1 by the password menu init before the pack
    /// (gInitModeDependentState.c:52).</summary>
    public byte ArmedFlag;
    /// <summary>D_8009FA60 gGameClock[0]: the frame counter the password draw reads for the prompt
    /// pair (gUpdatePasswordScreen.c:184-190) and the highlight shade (:220).</summary>
    public int GameClock;
    /// <summary>Byte-exact 8-byte copy of D_8009F3F8 (gHighlightShadeTable) from SLUS_007.39 at file
    /// offset 0x8FBF8 (0x8009F3F8 - 0x80010000 + 0x800): 00 20 40 60 7F 60 40 20.</summary>
    public static readonly byte[] HighlightShadeTableBytes = { 0x00, 0x20, 0x40, 0x60, 0x7F, 0x60, 0x40, 0x20 };

    /// <summary>
    /// The horizontal centre the retail draw pass hands func_8007F1F8 as input_baseX. Item 0 of
    /// gPasswordMenuItems (D_8009B744) carries the handler 0x8007F1F8 with no text and no icon, so
    /// gUpdateAndDrawFrontEndMenu.c's draw pass takes its else branch and passes the descriptor x;
    /// gInitMenuDescriptor.c sets that byte (unk0A) to 0xA0 and gSetupFrontEndMenus.c:237-242 does not
    /// override it for D_800A35F8.
    /// </summary>
    public const int PasswordScreenBaseX = 0xA0;

    /// <summary>func_8007F02C gPackCurrentProgressPassword (gPackCurrentProgressPassword.c:54-70).</summary>
    public void PackCurrentProgressPassword()
    {
        var list = PrecinctAssaultData.PrecinctAssaultMissionList;
        ProgressPasswordPacker.PackInputRecord(_packedPasswordBytes,
            (byte)Session.LoadoutColumnUnlocked[0], (byte)Session.LoadoutColumnUnlocked[1],
            (byte)Session.LoadoutColumnUnlocked[2], FrontEndListFlag, CrimeWarProgress,
            RecordState[list[0]], RecordState[list[1]], RecordState[list[2]], RecordState[list[3]],
            PlayerWrapLimit, PausedMenuFlag, RecordState[list[4]], LockedMenuFlag);
    }

    /// <summary>
    /// The D_800A35F8 registration of gSetupFrontEndMenus.c:237-242: font bank 1, backdrop 1 and the
    /// init callback func_8007E7A8.
    /// </summary>
    public void RegisterPasswordMenu()
    {
        SetMenuByte(PrecinctAssaultMenus.Password + 8, 1);
        SetMenuByte(PrecinctAssaultMenus.Password + 3, 1);
        MenuEnterCallbacks[PrecinctAssaultMenus.Password] = InitPasswordMenu;
    }

    /// <summary>
    /// func_8007E7A8 gInitModeDependentState (gInitModeDependentState.c:45-92), the +0x10 enter callback
    /// of D_800A35F8: arms the screen, packs the current progress, seeds the ten letter indices of
    /// D_800A3948 through the alternating digit tables, clears the edit cursor and the status text and
    /// picks the item mode and backdrop of the session.
    /// </summary>
    private void InitPasswordMenu()
    {
        ArmedFlag = 1;                                 // gInitModeDependentState.c:52
        SetMenuByte(PrecinctAssaultMenus.Password + 5, (byte)(Session.Players == 2 ? 0 : 1)); // :55-58
        PackCurrentProgressPassword();
        SeedPasswordLetters(PasswordBuffer, _packedPasswordBytes,
            CodeDisplayDecoder.HexDigitTable, CodeDisplayDecoder.OctalDigitTable);
        NameEntryCursor[0] = 0;                        // gScalarCursor, D_8009F8F8 (:84)
        PasswordStatusTextId = 0;                      // D_8009F92A (:86)
        SetMenuByte(PrecinctAssaultMenus.Password + 3, (byte)(Session.Split == 1
            ? Session.Players == 1 ? 9 : 3
            : Session.Players == 1 ? 1 : 8));          // :88-92
    }

    /// <summary>
    /// The alternating table transform of gInitModeDependentState.c:63-77: for each of the ten packed
    /// bytes the sum (byte + i) indexes the 16-entry table with &amp; 0xF at even positions and the
    /// 8-entry table with &amp; 7 at odd positions, and the looked-up letter minus 0x41 becomes the
    /// letter index. The tables are parameters because the original harness overwrites the retail
    /// globals with synthetic alphabets (leaf_hw_free_a_harness.c:1027-1032); production passes
    /// <see cref="CodeDisplayDecoder.HexDigitTable"/> and <see cref="CodeDisplayDecoder.OctalDigitTable"/>.
    /// </summary>
    public static void SeedPasswordLetters(Span<byte> letters, ReadOnlySpan<byte> packedBytes,
        ReadOnlySpan<byte> hexDigitTable, ReadOnlySpan<byte> octalDigitTable)
    {
        if (letters.Length < 10 || packedBytes.Length < 10)
            throw new ArgumentException("The password screen seeds ten letter indices from ten packed bytes.");
        if (hexDigitTable.Length < 16 || octalDigitTable.Length < 8)
            throw new ArgumentException("The seed reads the 16-entry and 8-entry digit tables.");
        for (int i = 0; i < 10; i++)
        {
            int sum = packedBytes[i] + i;
            int letter = (i & 1) != 0
                ? octalDigitTable[sum & 7]    // gInitModeDependentState.c:68-69
                : hexDigitTable[sum & 0xF];   // :70-71
            letters[i] = (byte)(letter - 0x41);
        }
    }

    /// <summary>
    /// The state-0 draw of func_8007F1F8 gUpdatePasswordScreen (gUpdatePasswordScreen.c:179-226): the
    /// pending status text with its palette entry (:180-182), the alternating prompt pair (:183-190),
    /// the heading 0x3A98 and caption 0x3AB6 (:191-192), the current progress code (:193) and the
    /// highlighted ten-letter row (:195-226). The menu dispatcher reaches this through item 0 of
    /// D_800A35F8's item table D_8009B744 with action 0 and input_baseX = <see cref="PasswordScreenBaseX"/>.
    /// </summary>
    /// <param name="draw">The func_800788F0 adapter the heading, caption, status and code draws go through.</param>
    /// <param name="callees">The gDrawAlignedString/gEmitFlatQuadRect adapters of the letter row. Null on
    /// the current tools/FcMainMenu/MenuFlow.cs host path, which cannot emit those two callees yet; the
    /// status text, prompts, heading, caption and code still draw without them.</param>
    public void DrawPasswordScreen(CodeDisplayDecoder.AlignedMultilineTextDraw draw,
        PasswordScreenDrawCallees? callees = null)
    {
        if (PasswordStatusTextId != 0)
        {
            // gSetTextPaletteEntry(0x11, 0x1F, 0x0A, 0x0A), then the status text at (0xA0, 0x82) (:180-182).
            TextPaletteEntrySets.Add((0x11, 0x1F, 0x0A, 0x0A));
            draw(default, 0xA0, 0x82, 0x11, PasswordStatusTextId, 4, 8, 1);
        }
        if (((GameClock >> 9) & 1) != 0)              // :183-190
        {
            QueuedPrompts.Add((0x6E5, 0)); QueuedPrompts.Add((0x6E0, 1));
        }
        else
        {
            QueuedPrompts.Add((0x3AA2, 0)); QueuedPrompts.Add((0x10CC, 1));
        }
        draw(default, 0xA0, 0x3C, 0x10, 0x3A98, 4, 8, 1);
        draw(default, 0xA0, 0xA2, 0x10, 0x3AB6, 4, 8, 2);
        CodeDisplayDecoder.DrawCodeDisplay(_packedPasswordBytes, 0xA0, 0xAD, 0xF, 2, 4, 8,
            CodeDisplayDecoder.HexDigitTable, CodeDisplayDecoder.OctalDigitTable, draw);
        if (callees is not null)
            DrawPasswordLetterRow(callees, PasswordScreenBaseX);
    }

    /// <summary>
    /// The ten-letter row of gUpdatePasswordScreen.c:195-226. The row reads the active font entry
    /// (gGetActiveFont, :196-198): +0x08 is the widest glyph width byte and +0x06 the tallest glyph
    /// height (gRegisterFontBank.c:117-131 track them per bank), and each cell measures its own glyph
    /// advance (gMeasureTextExtent.c:41-64 reads the signed byte at glyph offset +8). The highlighted
    /// column is word ActivePlayer of D_8009F8F8 (:204-207); the edit states move word 0, the scalar
    /// gScalarCursor, so the two coincide only for player 0 - the relation the C source marks Unknown.
    /// </summary>
    private void DrawPasswordLetterRow(PasswordScreenDrawCallees callees, int baseX)
    {
        var font = Panels.Fonts.CurrentFont ?? throw new InvalidOperationException(
            "The password letter row reads the active font entry (gGetActiveFont); no font bank is registered.");
        int cellWidth = 0, cellHeight = 0;
        foreach (var glyph in font.Glyphs)
        {
            if (glyph.Width > cellWidth) cellWidth = glyph.Width;
            if (glyph.Height > cellHeight) cellHeight = glyph.Height;
        }
        int highlight = NameEntryCursor[ActivePlayer];
        int x = baseX - 5 * (cellWidth + 1);
        Span<byte> text = stackalloc byte[2];
        text[1] = 0;
        for (int i = 0; i < 10; i++)
        {
            text[0] = (byte)(PasswordBuffer[i] + 0x41);
            int width = font.Lookup(text[0]).Advance;
            int colour;
            if (i == highlight)
            {
                int shade = HighlightShadeTableBytes[(GameClock >> 4) & 7] + 0x80;
                callees.EmitFlatQuadRect(x, 100 + cellHeight + 2, cellWidth, 2, 10, shade, shade, shade);
                colour = 8;
            }
            else colour = 0xF;
            callees.DrawAlignedString(text, x + (cellWidth - width) / 2, 100, colour);
            x += cellWidth + 1;
        }
    }

    /// <summary>
    /// The input states of func_8007F1F8 gUpdatePasswordScreen (gUpdatePasswordScreen.c:127-178). The
    /// retail dispatcher gUpdateAndDrawFrontEndMenu.c calls the item handler with the action as the
    /// first argument - right 1, left 2, accept 3, up 4, down 5 - and jtbl_800121A4 (asm/us/main.s:2697)
    /// maps them to the arms below; state 0 is the draw (<see cref="DrawPasswordScreen"/>) and values
    /// of 6 and above return immediately (:123-124). Every edit state first clears D_8009F92A; the commit
    /// does not.
    /// </summary>
    public void HandlePasswordScreenInput(int state)
    {
        switch (state)
        {
            case 1: // right: move the cursor right, wrapping 10 to 0 (source state_3, :163-170, sound 0x47)
                PasswordStatusTextId = 0;
                NameEntryCursor[0]++;
                if (NameEntryCursor[0] >= 10) NameEntryCursor[0] = 0;
                Sounds.Add(0x47);
                break;
            case 2: // left: move the cursor left, wrapping below 0 to 9 (source state_4, :171-178, sound 0x47)
                PasswordStatusTextId = 0;
                NameEntryCursor[0]--;
                if (NameEntryCursor[0] < 0) NameEntryCursor[0] = 9;
                Sounds.Add(0x47);
                break;
            case 3: // accept: commit (source state_0, :127-135)
                if ((ApplyPasswordUnlocks(CodeDisplayDecoder.HexDigitTable,
                        CodeDisplayDecoder.OctalDigitTable) & 0xFF) == 0)
                {
                    PasswordStatusTextId = 0x3AAC;
                    Sounds.Add(0x4C);
                }
                else
                {
                    Sounds.Add(0x4D);
                    Panels.Pop();
                }
                break;
            case 4: // up: step the letter down, wrapping 0 to 0x19 (source state_1, :136-149, sound 0x46)
                PasswordStatusTextId = 0;
                Sounds.Add(0x46);
                ref byte down = ref PasswordBuffer[NameEntryCursor[0]];
                if (down == 0) down = 0x19;
                else down--;
                break;
            case 5: // down: step the letter up, wrapping 0x1A to 0 (source state_2, :150-162, sound 0x46)
                PasswordStatusTextId = 0;
                Sounds.Add(0x46);
                ref byte up = ref PasswordBuffer[NameEntryCursor[0]];
                up++;
                if (up >= 0x1A) up = 0;
                break;
        }
    }

    /// <summary>
    /// func_8007EA78 gApplyPasswordUnlocks (gApplyPasswordUnlocks.c:70-266), the validator and unlock
    /// writer the commit state calls. It decodes the ten letter indices of D_800A3948 through the digit
    /// tables - position i looks its letter up in the 16-entry table at even positions and the 8-entry
    /// table at odd positions and stores (index - i) masked to 0xF/7, so the +i rotation
    /// gInitModeDependentState seeded cancels out (:115-141) - unpacks the six stage values n0..n5 and
    /// seven option flags f1..f7 (:154-189), promotes the all-ten case into n5 (:191-201), clamps
    /// (:203-208) and checks three modular checksums (:211-221). Only when all three pass does it write
    /// the session words, the unlock flags, the progress counters and the five Precinct Assault mission
    /// records (+0x1F then +0x20, :222-252), refresh the unlock flag, rebuild the mission list of the
    /// session mode and refresh the main menu unlocks (:253-265). Any decode miss or checksum mismatch
    /// returns 0 with no side effect.
    /// </summary>
    /// <param name="hexDigitTable">The 16-entry even-position table (D_8009C1AC). A parameter because
    /// the original harness overwrites the retail globals with synthetic alphabets
    /// (leaf_gameplay_harness.c:1641-1642); production passes <see cref="CodeDisplayDecoder.HexDigitTable"/>.</param>
    /// <param name="octalDigitTable">The 8-entry odd-position table (D_8009C1BC); production passes
    /// <see cref="CodeDisplayDecoder.OctalDigitTable"/>.</param>
    public int ApplyPasswordUnlocks(ReadOnlySpan<byte> hexDigitTable, ReadOnlySpan<byte> octalDigitTable)
    {
        if (hexDigitTable.Length < 16 || octalDigitTable.Length < 8)
            throw new ArgumentException("The password decode reads the 16-entry and 8-entry digit tables.");
        Span<byte> buf = stackalloc byte[12];          // the C local u8 buf[12]; only 0..9 are used
        int i;
        for (i = 0; i < 10; i++)
        {
            int c = PasswordBuffer[i] + 0x41;
            if ((i & 1) != 0)
            {
                int j = 0;
                for (; j < 8; j++)
                    if (c == octalDigitTable[j]) { buf[i] = (byte)((j - i) & 7); break; }
                if (j == 8) break;
            }
            else
            {
                int j = 0;
                for (; j < 16; j++)
                    if (c == hexDigitTable[j]) { buf[i] = (byte)((j - i) & 0xF); break; }
                if (j == 16) break;
            }
        }
        if (i < 10) return 0;                          // :139-141 a letter outside its position's alphabet

        int b0 = buf[0], b1 = buf[1], b2 = buf[2], b3 = buf[3], b4 = buf[4];
        int b5 = buf[5], b6 = buf[6], b7 = buf[7], b8 = buf[8], b9 = buf[9];
        int c0 = b0 & 3;
        int c1 = (b9 >> 1) & 3;
        int c2 = (b2 & 3) | (b8 & 0xC);
        int f1 = (b1 >> 2) & 1;
        int f2 = b5 & 1;
        int f3 = (b7 >> 2) & 1;
        int f4 = b7 & 1;
        int f5 = (b7 >> 1) & 1;
        int f6 = b9 & 1;
        int f7 = (b3 >> 2) & 1;
        int n0 = (b1 & 3) | ((b3 & 3) << 2);
        int n1 = ((b2 >> 2) & 3) | ((b8 & 3) << 2);
        int n2 = b4;
        int n3 = b6;
        int n4 = ((b0 >> 2) & 3) | ((b5 << 1) & 0xC);
        int n5 = 0;
        if (n1 >= 10 && (sbyte)n2 >= 10 && (sbyte)n3 == 10 && n4 == 10)
        {
            n5 = n2 + (n1 - 20);                       // :191-201 promotion of the all-ten case
            n1 = 10;
            n2 = 10;
        }
        n0 = ClampPasswordValue(n0, 8);                // CLAMPN, :203-208
        n1 = ClampPasswordValue(n1, 10);
        n2 = ClampPasswordValue(n2, 10);
        n3 = ClampPasswordValue(n3, 10);
        n4 = ClampPasswordValue(n4, 10);
        n5 = ClampPasswordValue(n5, 10);

        int sum = (sbyte)n0 + (sbyte)n1 + (sbyte)n2 + (sbyte)n3 + (sbyte)n4 + (sbyte)n5;
        if (c0 != (sum & 3)) return 0;                 // :211-212 first checksum
        sum += f1 + f2 + f3 + f4 + f5 + f6 + f7;       // :213-219 the flags join the sum
        if (c1 != (sum & 3)) return 0;                 // :220 second checksum
        if (c2 != (sum & 0xF)) return 0;               // :221 third checksum

        if (f1 != 0) Session.LoadoutColumnUnlocked[0] = f1;           // :222-224 session +0x8C
        if (f2 != 0)                                                // :225-228 +0x90 and +0x94
        {                                                               // (+0x94 takes f3 inside the f2 gate)
            Session.LoadoutColumnUnlocked[1] = f2;
            Session.LoadoutColumnUnlocked[2] = f3;
        }
        if (f7 != 0) FrontEndListFlag = (byte)f7;                      // :229-231 D_8009F3C0
        if (f4 != 0) PlayerWrapLimit = (byte)f4;                       // :232-234 D_8009F3C1
        if (f5 != 0) PausedMenuFlag = (byte)f5;                        // :235-237 D_8009F3C3
        if (f6 != 0) LockedMenuFlag = (byte)f6;                        // :238-240 D_8009F3C4
        CrimeWarProgress = (byte)n0;                                   // :241-242
        SavedCrimeWarProgress = (byte)n0;
        var list = PrecinctAssaultData.PrecinctAssaultMissionList;      // gFrontEndListTable D_8009B72C
        int[] stages = { n1, n2, n3, n4, n5 };
        for (int k = 0; k < 5; k++) RecordState[list[k]] = (byte)stages[k];    // :243-247 +0x1F
        for (int k = 0; k < 5; k++) RecordState2[list[k]] = (byte)stages[k];  // :248-252 +0x20
        UpdatePrecinctUnlockFlag();                                    // :253 func_80077FFC
        if (Session.Split == 1)                                        // :254-255 session +0x5C
        {
            SetupPrecinctAssaultMissionList();
        }
        else
        {
            SetupCrimeWarMissionList();                                // :257
            int v = (sbyte)CrimeWarProgress;                           // :258-259 min(progress, 7)
            if (v < 0) v = 0;
            else if (v >= 8) v = 7;
            ListMax = (sbyte)v;                                        // :260
            ListMin = 0;                                               // :261
            SelectedMission = (sbyte)v;                                // :262
        }
        UpdateMainMenuUnlocks();                                       // :264 func_8007A168
        return 1;                                                     // :265
    }

    /// <summary>CLAMPN(x, m) of gApplyPasswordUnlocks.c:41: a value negative as s8 clamps to 0, one
    /// above max clamps to max, anything else passes through unchanged.</summary>
    private static int ClampPasswordValue(int value, int max)
    {
        if ((sbyte)value < 0) return 0;
        return (sbyte)value > max ? max : value;
    }

    /// <summary>func_80077FFC gUpdatePrecinctUnlockFlag: the fifth map unlocks when the first four are state 10.</summary>
    public void UpdatePrecinctUnlockFlag()
    {
        var l = PrecinctAssaultData.PrecinctAssaultMissionList;
        UnlockFlag = (byte)(RecordState[l[0]] == 10 && RecordState[l[1]] == RecordState[l[0]]
            && RecordState[l[2]] == RecordState[l[1]] && RecordState[l[3]] == RecordState[l[2]] ? 1 : 0);
    }

    /// <summary>
    /// func_800782EC gResumeFrontEndForReturnMode (gResumeFrontEndForReturnMode.c:50-110).
    /// Retail runs it from gSetupFrontEndMenus.c:276 when the front end is set up again, i.e. after a
    /// mission was left: D_8009F45A == 1 is the Crime War return mode gFinalizeMissionLoadout writes for
    /// +0x5C == 0 (gFinalizeMissionLoadout.c:70-75). While D_8009F9A8 is 0 (:67) and the cursor stands on
    /// the row the progress counter has reached (:70), the counter of the active list mode advances and
    /// the window grows by one row unless that exhausts the list (:71-75). A moved counter raises
    /// D_8009FA10 (:78-81), the flag that makes the hub clear the row. Both mode 1 and mode 2 end in
    /// gRouteFrontEndModeMenu (:82,:109); the mode-2 record scan (:84-103) is not ported (no host path
    /// writes those records), and modes 3/0 activate the title descriptor D_800A38F8 (:106-108), which
    /// the host does not port because it boots past the title screen.
    /// </summary>
    public void ResumeFrontEndForReturnMode()
    {
        switch (ReturnMode)
        {
            case 1:
                if (PendingScreenState == 0)
                {
                    if (SelectedMission == (sbyte)ListProgress && SelectedMission < (sbyte)ListCount)
                    {
                        ListProgress = (byte)(ListProgress + 1);
                        if ((sbyte)ListProgress < (sbyte)ListCount)
                        {
                            SelectedMission++;
                            ListMax++;
                        }
                    }
                }
                if (SavedCrimeWarProgress != CrimeWarProgress) RowClear = 1;
                Panels.RouteMode();
                break;
            case 2:
                Panels.RouteMode();
                break;
        }
    }

    /// <summary>func_8007B3F4 gEnterGameHubMenu (gEnterGameHubMenu.c:46-55), the +0x10 enter callback
    /// of the three hub descriptors: reparent the active descriptor to the main menu D_800A3808 and,
    /// when D_8009FA10 is set with a non-split or one-player session, re-select from item 3. The
    /// descriptor byte 0 writes model the gSelectEnabledMenuItem results the host reads as its hub
    /// row (the default focus pass leaves item 0, the gated re-selection item 3).</summary>
    public void EnterGameHubMenu()
    {
        MenuParent[ActiveMenu] = PrecinctAssaultMenus.MainMenu;
        SetMenuByte(ActiveMenu, 0);
        if (RowClear != 0 && (Session.Split == 0 || Session.Players == 1))
            SetMenuByte(ActiveMenu, 3);
    }

    /// <summary>func_8007A4CC gSelectPrecinctAssault1P (main-menu entry 3).</summary>
    public void SelectPrecinctAssault1P(int action)
    {
        if (action != 3) return;
        if (SelectLock != 0) { Sounds.Add(0x4C); return; }
        Session.Players = 1; Session.Split = 1;
        SetMenuByte(0x800A377D, 1);
        PrecinctProgress = 0;
        SetupPrecinctAssaultMissionList();
        QueueBriefing();
        SetMenuByte(0x800A368B, 9);
    }

    /// <summary>func_8007A56C gSelectPrecinctAssault2P (main-menu entry 4).</summary>
    public void SelectPrecinctAssault2P(int action)
    {
        if (action != 3) return;
        Session.Players = 2; Session.Split = 1;
        SetMenuByte(0x800A377D, 0);
        PrecinctProgress = 0;
        SetupPrecinctAssaultMissionList();
        QueueBriefing();
        SetMenuByte(0x800A368B, 5);
    }

    /// <summary>D_80012088 (gCwRulesMovieName), queued once by <see cref="SelectCrimeWar2P"/>.</summary>
    public const string CrimeWarRulesMovieName = "cwrules.wve";

    /// <summary>func_8007A450 gSelectCrimeWar2P (main-menu entry 1): two players, non-split Crime
    /// War, transition 4 and the one-shot rules movie. Leaves state unchanged for other selectors.</summary>
    public void SelectCrimeWar2P(int action)
    {
        if (action != 3) return;
        SavedCrimeWarProgress = 0;
        Session.Players = 2; Session.Split = 0;
        SetMenuByte(0x800A377D, 0);   // gAudioOptionsMenuMode
        SetMenuByte(0x800A386D, 0);   // gCrimeWarHubMenuInputMode
        CrimeWarProgress = 0;
        SetupCrimeWarMissionList();
        DeferredTransition = 4;
        PendingMovie = null;
        if (CrimeWarRulesShown == 0) { CrimeWarRulesShown = 1; PendingMovie = CrimeWarRulesMovieName; }
    }

    private void QueueBriefing()
    {
        DeferredTransition = 5;
        PendingMovie = null;
        if (BriefingShown == 0) { BriefingShown = 1; PendingMovie = PrecinctAssaultData.MultiBrfMovieName; }
    }

    /// <summary>func_8007B004 gInitMissionSelectState (player-setup screen init).</summary>
    public void InitMissionSelectState()
    {
        PlayerSelection = Session.PlayerOption;
        Ready[0] = 0; Ready[1] = 0;
        ScaleP1 = 100; ScaleP2 = 100;
        PlayerSelection2 = Session.PlayerOption2;
        if (MenuParent.TryGetValue(ActiveMenu, out var parent) && parent == PrecinctAssaultMenus.BriefingSkip)
            MenuParent[ActiveMenu] = MenuParent.TryGetValue(parent, out var up) ? up : 0;
        if (Session.Split == 1)
        {
            if (Session.Players == 1) SetMenuByte(0x800A37AB, 9); else SetMenuByte(0x800A37DB, 3);
        }
        else
        {
            if (Session.Players == 1) SetMenuByte(0x800A37AB, 1); else SetMenuByte(0x800A37DB, 8);
        }
    }

    /// <summary>
    /// func_8007AB0C gResetNameEntryState, the +0x0C input callback of the player-setup and save
    /// descriptors, for a frame with a fresh Square press: an open session loses all its letters.
    /// </summary>
    public void ResetNameEntryState(int player)
    {
        if (MenuDepth[player] == 0) return;
        NameEntryCursor[player] = 0;
        NameEntryGlyphs.Encode(new[] { (byte)' ' }, NameEntryCells.AsSpan(player * NameEntryGlyphs.CellCount, NameEntryGlyphs.CellCount),
            NameEntryGlyphs.Alphabet);
        Sounds.Add(0x48);
    }

    /// <summary>func_8007A5F0 gHandlePlayerJoinSelection (player-setup item callback).</summary>
    public void HandlePlayerJoinSelection(int action, int item)
    {
        if (action == 0) { HoverReadyScale(item, ref ScaleP1, ref ScaleP2); return; }
        if (action != 3) return;
        Session.PlayerOption = PlayerSelection;
        Session.PlayerOption2 = PlayerSelection2;
        if (ActiveMenuByte(5) == 2)
        {
            Ready[ActivePlayer] = 1;
            if (Ready[0] == 0 || Ready[1] == 0) return;
            Ready[0] = 0; Ready[1] = 0;
            ScaleP1 = 100; ScaleP2 = 100;
            if (Session.Split == 0) { Session.PlayerOption2 = PlayerSelection; Push(PrecinctAssaultMenus.SetupNoSplit); }
            else Push(PrecinctAssaultMenus.Hub2PSplit);
        }
        else Push(Session.Split == 0 ? PrecinctAssaultMenus.SetupNoSplit : PrecinctAssaultMenus.Hub1P);
    }

    private void HoverReadyScale(int item, ref short p1, ref short p2)
    {
        int player = ActivePlayer;
        if (ActiveMenuByte(player) != item)
        {
            Ready[player] = 0;
            if (player == 1) p2 = 100; else p1 = 100;
        }
        if (Ready[player] != 0)
        {
            if (player == 1) p2 = 110; else p1 = 110;
        }
    }

    /// <summary>D_8009F474/D_8009F47C: the executable default player names copied when the text
    /// ids 0xC8/0xD2 do not resolve (asm/us/main.s:167457-167465 holds "Play 1"/"Play 2").</summary>
    public const string DefaultPlayer1Name = "Play 1";
    public const string DefaultPlayer2Name = "Play 2";

    private static byte[] BootNameTable()
    {
        var table = new byte[18];
        CopyName(table, 0, DefaultPlayer1Name);
        CopyName(table, 1, DefaultPlayer2Name);
        return table;
    }

    /// <summary>gBiosStrcpy into one nine-byte slot: the bytes plus the NUL; the rest of the slot
    /// keeps its previous content (zero in the boot image).</summary>
    private static void CopyName(byte[] table, int player, string name)
    {
        int slot = player * 9;
        for (int i = 0; i < name.Length; i++) table[slot + i] = (byte)name[i];
        table[slot + name.Length] = 0;
    }

    /// <summary>func_8007799C gSetupTitleScreenPlayerNames (gSetupTitleScreenPlayerNames.c:53-64):
    /// resolves the text ids 0xC8/0xD2 into the two name-table slots when the string exists and
    /// is shorter than nine bytes, otherwise copies the executable defaults. <paramref name="lookup"/>
    /// is gLookupTextString (func_80089914); null means it returned 0, so both names take the
    /// defaults (:57,:64).</summary>
    public void SetupTitleScreenPlayerNames(Func<ushort, string?>? lookup)
    {
        for (int player = 0; player < 2; player++)
        {
            string? text = lookup?.Invoke((ushort)(player == 0 ? 0xC8 : 0xD2));
            CopyName(PlayerNameTable, player,
                text is { Length: < 9 } ? text : player == 0 ? DefaultPlayer1Name : DefaultPlayer2Name);
        }
    }

    /// <summary>The committed name of one player: the C string in its nine-byte D_800A6FE0 slot
    /// (gDecodeGlyphsToName writes the characters and the NUL at dst[len], gDecodeGlyphsToName.c:34-46;
    /// boot strcpy writes its own NUL). This is the string gDrawLoadoutScreen.c:79-81,108 draws.</summary>
    public string PlayerName(int player)
    {
        var slot = PlayerNameTable.AsSpan(player * 9, 9);
        int len = slot.IndexOf((byte)0);
        if (len < 0) len = slot.Length;
        Span<char> chars = stackalloc char[len];
        for (int i = 0; i < len; i++) chars[i] = (char)slot[i];
        return new string(chars);
    }

    /// <summary>func_8007ABBC gHandleNameEntryGrid, state actions (gHandleNameEntryGrid.c:94-151);
    /// the draw (action 0, :153-206) reads NameEntryCells/NameEntryCursor/MenuDepth. The player
    /// index is D_8009F8B8 and every field is per player: the edit flag is MenuDepth[player]
    /// (D_8009F8C0), the cursor NameEntryCursor[player] (D_8009F8F8), the cells NameEntryCells
    /// (D_800A3928 + player * 8) and the name PlayerNameTable (D_800A6FE0 + player * 9). Actions:
    /// 3 toggles the edit session, 4/5 step the glyph under the cursor, 1/2 move the cursor;
    /// 4/5/1/2 are gated on the edit flag being set.</summary>
    public void HandleNameEntryGrid(int action, int player)
    {
        switch (action)
        {
            case 3: // accept: toggle the edit session (:94-103)
                if (MenuDepth[player] != 0)
                {
                    // Leaving decodes the cells back into the name table and clears the flag (:97-98).
                    NameEntryGlyphs.Decode(PlayerNameTable.AsSpan(player * 9, 9),
                        NameEntryCells.AsSpan(player * NameEntryGlyphs.CellCount, NameEntryGlyphs.CellCount),
                        NameEntryGlyphs.CellCount, NameEntryGlyphs.Alphabet);
                    MenuDepth[player] = 0;
                }
                else
                {
                    MenuDepth[player] = 1;                 // :100
                    NameEntryCursor[player] = 0;           // :101
                    NameEntryGlyphs.Encode(PlayerNameTable.AsSpan(player * 9, 9),
                        NameEntryCells.AsSpan(player * NameEntryGlyphs.CellCount, NameEntryGlyphs.CellCount),
                        NameEntryGlyphs.Alphabet);         // :102
                }
                break;
            case 4: // up: step the glyph down, wrapping 0 to D_8009F87C - 1 (:106-118)
                if (MenuDepth[player] != 0)
                {
                    Sounds.Add(0x46);                      // :109
                    ref byte down = ref NameEntryCells[player * NameEntryGlyphs.CellCount + NameEntryCursor[player]];
                    if (down != 0) down--;
                    else down = (byte)(NameEntryGlyphs.Alphabet.Length - 1);
                }
                break;
            case 5: // down: step the glyph up, wrapping D_8009F87C to 0 (:120-131)
                if (MenuDepth[player] != 0)
                {
                    Sounds.Add(0x46);                      // :123
                    ref byte up = ref NameEntryCells[player * NameEntryGlyphs.CellCount + NameEntryCursor[player]];
                    up++;
                    if (up >= NameEntryGlyphs.Alphabet.Length) up = 0;
                }
                break;
            case 1: // right: move the cursor right, wrapping 8 to 0 (:133-141)
                if (MenuDepth[player] != 0)
                {
                    NameEntryCursor[player]++;
                    if (NameEntryCursor[player] >= NameEntryGlyphs.CellCount) NameEntryCursor[player] = 0;
                    Sounds.Add(0x47);                      // :140
                }
                break;
            case 2: // left: move the cursor left, wrapping below 0 to 7 (:143-151)
                if (MenuDepth[player] != 0)
                {
                    NameEntryCursor[player]--;
                    if (NameEntryCursor[player] < 0) NameEntryCursor[player] = NameEntryGlyphs.CellCount - 1;
                    Sounds.Add(0x47);                      // :150
                }
                break;
        }
    }

    /// <summary>func_8007B854 gHandleProfileListItem (level select). Messages: 0 draw,
    /// 1/5 next, 2/4 previous, 3 confirm.</summary>
    public void HandleProfileListItem(int message)
    {
        switch (message)
        {
            case 3: ConfirmLevel(); break;
            case 2: case 4: StepLevel(-1); break;
            case 1: case 5: StepLevel(+1); break;
            case 0:
                if (ActiveMenu == PrecinctAssaultMenus.LevelSelect)
                {
                    QueuedPrompts.Add((0x44C, 0)); QueuedPrompts.Add((0x10CC, 1));
                    ProfileSlotDraws++;
                }
                break;
        }
    }

    private void StepLevel(int direction)
    {
        if (MenuDepth[ActivePlayer] == 0) return;
        Sounds.Add(0x46);
        if (MenuDepth[ActivePlayer] == 2)
        {
            SelectedRow = (sbyte)(SelectedRow + direction);
            if (direction < 0 && SelectedRow < 0) SelectedRow = LineCount;
            if (direction > 0 && SelectedRow > LineCount) SelectedRow = 0;
        }
        else
        {
            SelectedMission = (sbyte)(SelectedMission + direction);
            if (direction < 0 && SelectedMission < ListMin) SelectedMission = ListMax;
            if (direction > 0 && SelectedMission > ListMax) SelectedMission = ListMin;
        }
    }

    private void ConfirmLevel()
    {
        ref sbyte depth = ref MenuDepth[ActivePlayer];
        byte special = 0;
        if (depth == 0) { depth = 1; return; }
        if (Session.Split == 1)
        {
            bool ready;
            if (Session.Players == 1)
            {
                ready = true;
                int value;
                if (depth == 1)
                {
                    value = RecordState[SelectedRecordIndex];
                    if (value != 0)
                    {
                        // Promote to the per-map row list; the row count is clamped to 0..9.
                        depth = 2;
                        sbyte limit = (sbyte)value;
                        sbyte clamped = limit < 0 ? (sbyte)0 : limit >= 10 ? (sbyte)9 : limit;
                        LineCount = clamped;
                        SelectedRow = clamped;
                        UiHold = 0;
                        ready = false;
                    }
                }
                else value = SelectedRow;
                if (ready) Session.LevelRow = value;
            }
            else ready = true;
            if (ready)
            {
                Push(Session.Players == 1 ? PrecinctAssaultMenus.Loadout1P : PrecinctAssaultMenus.Loadout2P);
                DeferredTransition = 2;
                PendingMovie = null;
                if (RecordState[SelectedRecordIndex] == 10) special = SelectedRecord.FinishedLoadScreen;
            }
        }
        else
        {
            DeferredTransition = 1;
            PendingMovie = SelectedRecord.BriefingMovie;
        }
        if (DeferredTransition != 0)
        {
            var record = SelectedRecord;
            ModuleName = record.Name;
            PendingModule = ModuleName == PrecinctAssaultData.Lax1ModuleName ? PrecinctAssaultData.Lax2ModuleName : null;
            if (special != 0) LoadScreen = special;
            else if (record.LoadScreen != 0) LoadScreen = (byte)record.LoadScreen;
        }
    }

    /// <summary>func_8007D39C gFindListEntryByValue: row index of <paramref name="value"/> or 0.</summary>
    public byte FindListEntryByValue(int column, byte value)
    {
        var c = LoadoutTable[column];
        byte i = 0;
        while (i < c.Count && PrecinctAssaultData.LoadoutRowValue(c.Items, i) != value) i++;
        return i == c.Count ? (byte)0 : i;
    }

    /// <summary>func_8007D408 gInitSelectionIndices (loadout screen init).</summary>
    public void InitSelectionIndices()
    {
        if (Session.Split == 1)
        {
            LoadoutTable[2].Items = PrecinctAssaultData.LoadoutList2SplitOnAddress; LoadoutTable[2].Count = 4;
            SetMenuByte(0x800A362B, 7); LoadoutTable[1].Count = 4;
        }
        else
        {
            LoadoutTable[2].Items = PrecinctAssaultData.LoadoutList2SplitOffAddress; LoadoutTable[2].Count = 5;
            SetMenuByte(0x800A362B, 2); LoadoutTable[1].Count = 5;
        }
        for (int col = 0; col < 3; col++)
            for (int p = 0; p < 2; p++)
                LoadoutSelection[col, p] = (sbyte)FindListEntryByValue(col, (byte)Session.Loadout[p * 3 + col]);
        var rec = SelectedRecord;
        byte[] max = { rec.LoadoutMax0, rec.LoadoutMax1, rec.LoadoutMax2 };
        for (int col = 0; col < 3; col++)
        {
            var c = LoadoutTable[col];
            c.Min = (byte)(Session.LoadoutColumnUnlocked[col] != 0 ? 0 : 1);
            c.Max = max[col];
            for (int p = 0; p < 2; p++)
            {
                int x = LoadoutSelection[col, p];
                LoadoutSelection[col, p] = (sbyte)(x < c.Min ? c.Min : x > c.Max ? c.Max : x);
            }
        }
        Ready[0] = 0; Ready[1] = 0;
        LoadoutScaleP1 = 100; LoadoutScaleP2 = 100;
    }

    /// <summary>func_8007D2DC gClampLoadoutSelections. Mode 0 spares the row focused by each player.</summary>
    public void ClampLoadoutSelections(int mode)
    {
        for (int i = 0; i < 2; i++)
            for (int j = 0; j < 3; j++)
            {
                var c = LoadoutTable[j];
                if ((byte)LoadoutSelection[j, i] <= c.Max) continue;
                if (mode == 0)
                {
                    if (i == 0 && j == ActiveMenuByte(0) - 1) continue;
                    if (i == 1 && j == ActiveMenuByte(1) - 5) continue;
                }
                LoadoutSelection[j, i] = (sbyte)c.Min;
            }
    }

    /// <summary>func_8007E3EC gFinalizeMissionLoadout: on confirm writes the six loadout values
    /// and sets gScreenState = 5, which leaves the front end and starts the selected module.</summary>
    public void FinalizeMissionLoadout(int action, int item)
    {
        if (action == 0)
        {
            if (ActiveMenuByte(5) == 2) HoverReadyScale(item, ref LoadoutScaleP1, ref LoadoutScaleP2);
            return;
        }
        if (action != 3) return;
        if (ActiveMenuByte(5) == 2)
        {
            Ready[ActivePlayer] = 1;
            if (Ready[0] == 0 || Ready[1] == 0) return;
        }
        ReturnMode = (byte)(Session.Split == 1 ? 2 : 1);
        ClampLoadoutSelections(1);
        for (int p = 0; p < 2; p++)
            for (int col = 0; col < 3; col++)
            {
                uint list = col == 2 ? LoadoutTable[2].Items
                    : col == 0 ? PrecinctAssaultData.LoadoutList0Address : PrecinctAssaultData.LoadoutList1Address;
                Session.Loadout[p * 3 + col] = PrecinctAssaultData.LoadoutRowValue(list, LoadoutSelection[col, p]);
            }
        RowClear = 0;
        ScreenState = 5;
    }

    private void Push(uint menu)
    {
        PushedMenus.Add(menu);
        Panels.Activate(menu, true);
    }
}
