using System.Buffers.Binary;
using System.Text;
using FutureCop.Assets;

namespace FutureCop.Game;

/// <summary>The live audio and pad settings func_80080A5C gPackAudioAndPadSettings reads.</summary>
public interface IProfileOptionSource
{
    int SfxVolume { get; }                   // func_8004522C, D_8009F330
    int VagmVolume { get; }                  // func_80045288, D_8009F334
    int VoiceVolume { get; }                 // func_800452C8, D_8009F338
    int StereoSoundMode { get; }             // func_800451E0, D_8009F730
    int PadRumbleEnabled(int port);          // func_8001EB2C
    int ControllerPresetIndex(int port);     // D_8009FA98 / D_8009FA99
}

/// <summary>The setters of func_80080984 gApplySavedAudioSettings, bound by the production host.</summary>
public interface IProfileOptionTarget : IProfileOptionSource
{
    void SetSfxVolume(int volume);
    void SetVagmVolume(int volume);
    void SetVoiceVolume(int volume);
    void SetStereoSoundMode(int mode);
    void SetPadRumbleEnabled(int port, int enabled);
    void ApplyControllerPreset(int port, int preset);
    bool VagmStreamActive { get; }            // func_8002A58C, D_8009F6DC != 0
    void ShutdownVagmAudioStream(int defer);  // func_80024630
    void StartVagmAudioStream(int arg0);      // func_8002A16C
}

/// <summary>
/// The front-end profile panels: the 0x948-byte profile context D_8009F92C, the load/save panels
/// D_800A36E8/D_800A36B8 with card prompt D_800A3718, and func_80080B70, which writes the selected
/// profile to the card. Host input goes to <see cref="HandleInput"/> and <see cref="Back"/>; one
/// front-end frame is <see cref="UpdateDetailScreen"/>; <see cref="Draw"/> repeats the text draws
/// without changing state. The host binds live option words through <see cref="IProfileOptionSource"/>
/// and, for Load, <see cref="IProfileOptionTarget"/>; an option source without setters leaves those
/// words unchanged rather than claiming an unbound hardware effect.
/// </summary>
/// <remarks>
/// Not ported: the atlas sprites and quads of gDrawProfileDetailScreen and the cursor quad of the
/// label grid.
/// </remarks>
public sealed class ProfileSaveSystem
{
    public const int ContextBytes = 0x948;
    public const int SlotCount = 10;
    /// <summary>The file image is +0x20C..+0x884 of the context.</summary>
    public const int ImageOffset = 0x20C, ImageBytes = 0x678;
    private const int OptionsOffset = 0x40C, RecordsOffset = 0x424, RecordBytes = 0x70;

    // Context bytes (gStepProfileTransfer.c, gDrawProfileDetailScreen.c).
    private const int State = 0x200, Operation = 0x201, Outcome = 0x202, PreviousState = 0x203,
        PreviousOperation = 0x204, FileStatus = 0x205, CardFull = 0x206, Formatting = 0x207, LastResult = 0x208,
        Page = 0x921, Attempts = 0x922, ImageValid = 0x923, SelectedSlot = 0x924, Label = 0x925,
        InfoText = 0x942, ShowPassword = 0x944, MessageFont = 0x945;

    // Record bytes from the start of a 0x70-byte record.
    private const int RecordLabel = 4, RecordName1 = 0x1C, RecordName2 = 0x28, RecordProgress = 0x34,
        RecordOptions = 0x50;

    /// <summary>D_800120A4, the card file name.</summary>
    private static readonly byte[] FileName = Encoding.ASCII.GetBytes("BASLUS-00739FCOPLAPD\0");
    /// <summary>D_800120E0, the title gUploadSaveProfileIcon writes before the text table is loaded.</summary>
    private static readonly byte[] BootTitle = Encoding.ASCII.GetBytes("FUTURE COP: L.A.P.D.\0");
    /// <summary>D_8009C1C4 indexed by the saved player option: easy, normal, difficult, invincible are
    /// stored in table order 2, 1, 0, 3 (gDrawProfileDetailScreen.c:283-289).</summary>
    private static readonly int[] SkillText = { 0x38B8, 0x38AE, 0x38A4, 0x38C2 };

    private readonly PrecinctAssaultFrontEnd _frontEnd;
    private readonly MemoryCardManager _card;
    private readonly ProfileCardAdapter _files;
    private readonly Func<ushort, byte[]?> _lookupText;
    private readonly IProfileOptionSource _options;
    private readonly byte[] _context = new byte[ContextBytes];
    private bool _cardArmed;          // D_8009F496

    /// <summary>func_8007F9CC gOpenProfileSaveSubsystem and the panel registrations of
    /// gSetupFrontEndMenus.c:248-263.</summary>
    /// <param name="lookupText">gLookupTextString (func_80089914), without the NUL; null when missing.</param>
    public ProfileSaveSystem(PrecinctAssaultFrontEnd frontEnd, MemoryCardManager card,
        Func<ushort, byte[]?> lookupText, IProfileOptionSource options)
    {
        _frontEnd = frontEnd;
        _card = card;
        _files = new ProfileCardAdapter(card);
        _lookupText = lookupText;
        _options = options;
        WriteInt32(LastResult, 3);
        _context[MessageFont] = 2;
        _context[State] = 1;

        foreach (uint panel in new[] { PrecinctAssaultMenus.ProfileLoad, PrecinctAssaultMenus.ProfileSave,
            PrecinctAssaultMenus.MemoryCardPrompt })
        {
            frontEnd.SetMenuByte(panel + 8, 0);
            frontEnd.SetMenuByte(panel + 3, 0xFF);     // keeps the backdrop of the parent panel
        }
        frontEnd.MenuEnterCallbacks[PrecinctAssaultMenus.ProfileLoad] = InitProfileDetailMenu;
        frontEnd.MenuExitCallbacks[PrecinctAssaultMenus.ProfileLoad] = ReleaseProfileCardOperation;
        frontEnd.MenuEnterCallbacks[PrecinctAssaultMenus.ProfileSave] = InitProfileNameEntryMenu;
        frontEnd.MenuExitCallbacks[PrecinctAssaultMenus.ProfileSave] = ReleaseProfileCardOperation;
        frontEnd.MenuExitCallbacks[PrecinctAssaultMenus.MemoryCardPrompt] = UpdateMemoryCardPromptOnExit;
    }

    /// <summary>D_8009F92C. +0x904 (the manager pointer) stays zero.</summary>
    public ReadOnlySpan<byte> Context => _context;
    /// <summary>The text id drawn in the message box this frame, 0 for none.</summary>
    public int Message { get; private set; }
    /// <summary>+0x942: the text id drawn below the box, 0 for none.</summary>
    public int Info => ReadUInt16(InfoText);
    /// <summary>gQueueStatusLineText (func_80078B34) ids of this frame, by line.</summary>
    public int[] StatusLine { get; } = new int[2];
    /// <summary>Whether the profile panel or its card prompt is the active menu.</summary>
    public bool Active => _frontEnd.ActiveMenu is PrecinctAssaultMenus.ProfileLoad
        or PrecinctAssaultMenus.ProfileSave or PrecinctAssaultMenus.MemoryCardPrompt;
    /// <summary>D_8009F496: whether a profile card operation is currently armed.</summary>
    public bool CardArmed => _cardArmed;
    /// <summary>D_8009F464 gStillRunningState: 2 while boot profile transfer is active, 3 once complete.</summary>
    public int BootTransferState { get; private set; }
    /// <summary>func_8007F8CC gIsBootProfileTransferDone: D_8009F464 != 2.</summary>
    public bool IsBootProfileTransferDone => BootTransferState != 2;
    /// <summary>The label grid of the selected slot is open.</summary>
    public bool EditingLabel => _frontEnd.ActiveMenu == PrecinctAssaultMenus.ProfileSave && _frontEnd.MenuDepth[0] != 0;

    private int Selection
    {
        get => _frontEnd.ActiveMenu == 0 ? 0 : (sbyte)_frontEnd.GetMenuByte(_frontEnd.ActiveMenu);
        set { if (_frontEnd.ActiveMenu != 0) _frontEnd.SetMenuByte(_frontEnd.ActiveMenu, (byte)value); }
    }

    private int ItemCount => _frontEnd.ActiveMenu == PrecinctAssaultMenus.MemoryCardPrompt ? 2 : SlotCount;
    private Span<byte> Record(int slot) => _context.AsSpan(RecordsOffset + slot * RecordBytes, RecordBytes);
    private int ReadUInt16(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(_context.AsSpan(offset));
    private void WriteUInt16(int offset, int value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(_context.AsSpan(offset), (ushort)value);
    private int ReadInt32(int offset) => BinaryPrimitives.ReadInt32LittleEndian(_context.AsSpan(offset));
    private void WriteInt32(int offset, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(_context.AsSpan(offset), value);

    private void SetUi(byte hold, byte interaction)
    {
        _frontEnd.UiHold = hold;
        _frontEnd.UiInteractionEnabled = interaction;
    }

    /// <summary>gBiosStrcpy: the bytes up to the NUL, then the NUL.</summary>
    private static void CopyString(Span<byte> destination, ReadOnlySpan<byte> source)
    {
        int length = source.IndexOf((byte)0);
        if (length >= 0) source = source[..length];
        source.CopyTo(destination);
        destination[source.Length] = 0;
    }

    /// <summary>
    /// func_80082358 gUploadSaveProfileIcon (gUploadSaveProfileIcon.c:55-111): the card file header
    /// from the "Cmic" resource of the front-end archive - title, one PL16 palette, three PIX4 frames.
    /// </summary>
    public void LoadIcon(ReadOnlySpan<byte> resource)
    {
        _context[0] = 0x43;
        _context[2] = 0x13;
        _context[3] = 1;
        _files.EncodeProfileTitle(_context, BootTitle);
        bool palette = false;
        int frames = 0;
        while (resource.Length >= 8)
        {
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(resource);
            int size = BinaryPrimitives.ReadInt32LittleEndian(resource[4..]);
            if (size < 8 || size > resource.Length)
                throw new InvalidDataException("Invalid chunk size in the card icon resource.");
            ReadOnlySpan<byte> data = resource[8..size];
            if (type == 0x50495834 && frames != 3 && data.Length == 0x80)       // PIX4
                data.CopyTo(_context.AsSpan(0x80 + 0x80 * frames++));
            else if (type == 0x504C3136 && !palette && data.Length == 0x20)     // PL16
            {
                data.CopyTo(_context.AsSpan(0x60));
                palette = true;
            }
            resource = resource[size..];
        }
        if (palette && frames == 3) _context[0x920] = 1;
    }

    // func_8007F8FC gInitProfileDetailMenuState, the enter callback of D_800A36E8.
    private void InitProfileDetailMenu()
    {
        ArmProfileTransfer();
        ResetProfileTransferFlags();
        SetUi(0, 0);
        WriteUInt16(InfoText, 0);
        _context[ShowPassword] = 0;
        _frontEnd.SetupCrimeWarMissionList();
        Selection = 0; // the dispatcher's focus pass follows the enter callback
    }

    // func_8007F8E0 gResetProfileTransferFlags.
    private void ResetProfileTransferFlags()
    {
        _context[Page] = 0;
        _frontEnd.UiHold = 0;
        _frontEnd.UiInteractionEnabled = 0;
    }

    // func_8007F93C gInitProfileNameEntryMenu, the enter callback of D_800A36B8. gActivateMenuPanel
    // selects the first item right after it.
    private void InitProfileNameEntryMenu()
    {
        _context[0x93D] = 0;
        _context[0x93F] = 0;
        _context[0x940] = 1;
        ArmProfileTransfer();
        _context[Page] = 1;
        SetUi(0, 0);
        WriteUInt16(InfoText, 0);
        _context[ShowPassword] = 0;
        _frontEnd.PackCurrentProgressPassword();
        _frontEnd.SetMenuByte(PrecinctAssaultMenus.ProfileSave + 5, (byte)(_frontEnd.Session.Players == 2 ? 0 : 1));
        Selection = 0;
    }

    // func_8007FA88 gArmProfileTransfer.
    private void ArmProfileTransfer()
    {
        _card.Reset();
        _context[State] = 6;
        WriteInt32(LastResult, -0x2B);
        _context[PreviousState] = 6;
        _cardArmed = true;
    }

    // func_8007FACC gReleaseProfileCardOperation, the exit callback of D_800A36B8.
    private void ReleaseProfileCardOperation()
    {
        if (!_cardArmed) return;
        SetUi(1, 1);
        _card.ReleaseServices();
        _cardArmed = false;
    }

    /// <summary>
    /// gGameMain.c:223-225: starts the boot profile transfer (gBeginBootProfileTransfer func_8007F8BC,
    /// gArmProfileTransfer func_8007FA88, gResetProfileTransferFlags func_8007F8E0).
    /// </summary>
    public void BeginBootProfileTransfer()
    {
        BootTransferState = 2;
        ArmProfileTransfer();
        ResetProfileTransferFlags();
    }

    /// <summary>
    /// func_80080B08 gStepBootProfileTransfer (gStepBootProfileTransfer.c:25-44): pumps one
    /// transfer step and sets D_8009F464 = 3 once the card is no longer checking (+0x200 in {1, 6})
    /// or reading (+0x200 == 2 and +0x201 == 1).
    /// </summary>
    public void StepBootProfileTransfer()
    {
        StepProfileTransfer();
        switch (_context[State])
        {
            case 1:
            case 6:
                break;
            case 2:
                if (_context[Operation] != 1) BootTransferState = 3;
                break;
            default:
                BootTransferState = 3;
                break;
        }
    }

    /// <summary>gGameMain.c:233: releases the card operation after boot transfer completes (func_8007FACC).</summary>
    public void ReleaseBootProfileTransfer() => ReleaseProfileCardOperation();

    /// <summary>
    /// func_80080AD4 gApplySavedOptionsIfValid (gApplySavedOptionsIfValid.c:32-39): applies the
    /// global saved option block at +0x40C when its checksum gate +0x923 is nonzero.
    /// </summary>
    public void ApplySavedOptionsIfValid()
    {
        if (_context[ImageValid] != 0) ApplySavedAudioSettings(_context.AsSpan(OptionsOffset));
    }

    // func_800821EC gUpdateMemoryCardPromptOnExit, the exit callback of D_800A3718.
    private void UpdateMemoryCardPromptOnExit()
    {
        if (_context[State] == 3)
        {
            _context[State] = 4;
            SetUi(0, (byte)(_context[Formatting] != 0 ? 0 : 1));
        }
        else if (_context[State] == 5)
        {
            _context[State] = 2;
            if (_context[Operation] is not (2 or 3)) WriteUInt16(InfoText, 0x385E);
        }
    }

    // gActivateMenuPanel(D_800A3718, 1) followed by selecting item 1, "No".
    private void OpenPrompt()
    {
        _frontEnd.Panels.Activate(PrecinctAssaultMenus.MemoryCardPrompt, true);
        Selection = 1;
    }

    /// <summary>
    /// The item dispatch of gUpdateAndDrawFrontEndMenu.c:233-307 for the two panels: 3 accept, 4 up,
    /// 5 down, 2 left, 1 right. Ignored while a transfer owns the screen (D_8009F8BE).
    /// </summary>
    public void HandleInput(int action)
    {
        if (_frontEnd.UiInteractionEnabled == 0) return;
        uint menu = _frontEnd.ActiveMenu;
        if (action == 3) _frontEnd.Sounds.Add(0x48);
        else if (action is 4 or 5 && _frontEnd.MenuDepth[0] == 0)
        {
            Selection = (Selection + (action == 4 ? ItemCount - 1 : 1)) % ItemCount;
            _frontEnd.Sounds.Add(0x46);
        }
        if (menu is PrecinctAssaultMenus.ProfileLoad or PrecinctAssaultMenus.ProfileSave)
            HandleProfileSlot(action, Selection);
        else if (action == 3)
        {
            // D_8009B9E4: item 0 has the handler func_80082154, item 1 only the link -1 (pop).
            if (Selection == 0) ConfirmPrompt();
            else _frontEnd.Panels.Pop();
        }
    }

    /// <summary>gUpdateAndDrawFrontEndMenu.c:253-275: closes the label grid without saving, or the panel.</summary>
    public void Back()
    {
        if (_frontEnd.UiInteractionEnabled == 0) return;
        if (_frontEnd.MenuDepth[0] != 0)
        {
            if (--_frontEnd.MenuDepth[0] == 1) _frontEnd.UiHold = 1;
            _frontEnd.Sounds.Add(0x49);
            if (_frontEnd.ActiveMenu == PrecinctAssaultMenus.ProfileSave) WriteUInt16(InfoText, 0x385E); // func_8008227C
        }
        else if (_frontEnd.Panels.Pop()) _frontEnd.Sounds.Add(0x49);
    }

    // func_80082154 gHandleMemoryCardPromptItem, action 3 on item 0: format, or overwrite the slot.
    private void ConfirmPrompt()
    {
        if (_context[State] == 3 && _context[Operation] == 0) QueueMemoryCardFormat();
        else if (_context[State] == 5)
        {
            _frontEnd.Panels.Pop();
            _frontEnd.MenuDepth[0] = 1;
            WriteUInt16(InfoText, 0);
        }
    }

    // func_8008125C gHandleProfileSlotWidget, actions 1-5 of the naming page (+0x921 == 1).
    private void HandleProfileSlot(int action, int slot)
    {
        if (_frontEnd.UiHold == 0) return;
        Span<byte> cells = _frontEnd.NameEntryCells.AsSpan(0, NameEntryGlyphs.CellCount);
        ref int cursor = ref _frontEnd.NameEntryCursor[0];
        bool editing = _frontEnd.MenuDepth[0] != 0 && slot == _context[SelectedSlot];
        switch (action)
        {
            case 3:
                _context[SelectedSlot] = (byte)slot;
                WriteUInt16(InfoText, 0);
                if (_context[Page] != 1)
                {
                    if (Record(slot)[RecordLabel] != 0) ApplySelectedProfile(slot);
                    break;
                }
                Span<byte> label = _context.AsSpan(Label, 0x1D);
                if (_frontEnd.MenuDepth[0] != 0)
                {
                    _frontEnd.MenuDepth[0] = 0;
                    NameEntryGlyphs.Decode(label, cells, NameEntryGlyphs.CellCount, NameEntryGlyphs.Alphabet);
                    SaveSelectedProfileToCard();
                    break;
                }
                bool occupied = Record(slot)[RecordLabel] != 0;
                if (occupied) CopyString(label, Record(slot)[RecordLabel..]);
                else CopyString(label, Encoding.ASCII.GetBytes(DefaultLabel()));
                cursor = 0;
                NameEntryGlyphs.Encode(label, cells, NameEntryGlyphs.Alphabet);
                if (occupied)
                {
                    _context[State] = 5;
                    _context[Operation] = 0;
                    _context[PreviousOperation] = 0;
                    OpenPrompt();
                }
                else _frontEnd.MenuDepth[0] = 1;
                break;
            case 4:
            case 5:
                WriteUInt16(InfoText, 0);
                if (!editing) break;
                _frontEnd.Sounds.Add(0x46);
                int glyphs = NameEntryGlyphs.Alphabet.Length;
                cells[cursor] = (byte)((cells[cursor] + (action == 4 ? glyphs - 1 : 1)) % glyphs);
                break;
            case 1:
            case 2:
                if (!editing) break;
                cursor = (cursor + (action == 1 ? 1 : cells.Length - 1)) % cells.Length;
                _frontEnd.Sounds.Add(0x47);
                break;
        }
    }

    // func_80080984 gApplySavedAudioSettings. The host adapter owns the mixer and pad words;
    // a source without setters leaves them unchanged.
    public void ApplySavedAudioSettings(ReadOnlySpan<byte> block)
    {
        if (_options is not IProfileOptionTarget target) return;
        target.SetStereoSoundMode(block[7]);
        target.SetSfxVolume(block[4]);
        target.SetVagmVolume(block[5]);
        target.SetVoiceVolume(block[6]);
        target.SetPadRumbleEnabled(0, block[0xA]);
        target.SetPadRumbleEnabled(1, block[0xB]);
        target.ApplyControllerPreset(0, (sbyte)block[8]);
        target.ApplyControllerPreset(1, (sbyte)block[9]);
        // gApplySavedAudioSettings.c:51-59: the clamped word decides the stream state last.
        if (target.VagmVolume == 0)
        {
            if (target.VagmStreamActive) target.ShutdownVagmAudioStream(0);
        }
        else if (!target.VagmStreamActive) target.StartVagmAudioStream(1);
    }

    /// <summary>
    /// func_8008125C gHandleProfileSlotWidget.c:267-332, the load-page confirm branch.
    /// Occupied records restore their options, names, session and progress, then route to the
    /// session's hub. Zero unlock bytes deliberately leave the corresponding live words unchanged.
    /// </summary>
    private void ApplySelectedProfile(int slot)
    {
        ReadOnlySpan<byte> record = Record(slot);
        ApplySavedAudioSettings(record[RecordOptions..]);
        CopyString(_frontEnd.PlayerNameTable.AsSpan(0, 9), record[RecordName1..]);
        CopyString(_frontEnd.PlayerNameTable.AsSpan(9, 9), record[RecordName2..]);
        var session = _frontEnd.Session;
        if (record[0x35] != 0) session.LoadoutColumnUnlocked[0] = record[0x35];
        if (record[0x36] != 0) session.LoadoutColumnUnlocked[1] = record[0x36];
        if (record[0x37] != 0) session.LoadoutColumnUnlocked[2] = record[0x37];
        for (int column = 0; column < 3; column++)
        {
            session.Loadout[column] = record[0x38 + column * 2];
            session.Loadout[3 + column] = record[0x39 + column * 2];
        }
        session.PlayerOption = record[0x3E];
        session.PlayerOption2 = record[0x3F];
        session.Players = record[0x4C];
        session.Split = record[0x44];
        _frontEnd.BriefingShown = record[0x46];
        _frontEnd.CrimeWarRulesShown = record[0x47];
        if (record[0x45] != 0) _frontEnd.FrontEndListFlag = record[0x45];
        if (record[0x48] != 0) _frontEnd.PlayerWrapLimit = record[0x48];
        if (record[0x49] != 0) _frontEnd.PausedMenuFlag = record[0x49];
        if (record[0x4B] != 0) _frontEnd.LockedMenuFlag = record[0x4B];
        var maps = PrecinctAssaultData.PrecinctAssaultMissionList;
        for (int i = 0; i < 4; i++)
            _frontEnd.RecordState[maps[i]] = _frontEnd.RecordState2[maps[i]] = record[0x40 + i];
        _frontEnd.RecordState[maps[4]] = _frontEnd.RecordState2[maps[4]] = record[0x4A];
        _frontEnd.UpdatePrecinctUnlockFlag();
        if (session.Split == 1)
        {
            _frontEnd.PrecinctProgress = 0;
            _frontEnd.SetupPrecinctAssaultMissionList();
        }
        else
        {
            _frontEnd.SetupCrimeWarMissionList();
            int progress = (sbyte)record[RecordProgress];
            _frontEnd.CrimeWarProgress = _frontEnd.SavedCrimeWarProgress = record[RecordProgress];
            int selected = progress < 0 ? 0 : progress >= 8 ? 7 : progress;
            _frontEnd.ListMax = _frontEnd.SelectedMission = (sbyte)selected;
            _frontEnd.ListMin = 0;
        }
        _frontEnd.RowClear = 0;
        ReleaseProfileCardOperation();
        _frontEnd.Panels.RouteMode();
    }

    /// <summary>
    /// The label proposed for an empty slot (gHandleProfileSlotWidget.c:219-248): "SKY" and the summed
    /// levels of the five Precinct Assault maps, or "Zone" and the reached Crime War zone, then the
    /// number of unlocked loadout columns or a space.
    /// </summary>
    private string DefaultLabel()
    {
        int unlocked = _frontEnd.Session.LoadoutColumnUnlocked.Count(value => value != 0);
        string suffix = unlocked != 0 ? unlocked.ToString() : " ";
        if (_frontEnd.Session.Split == 1)
        {
            int levels = PrecinctAssaultData.PrecinctAssaultMissionList
                .Sum(record => Math.Min(_frontEnd.RecordState[record] + 1, 10));
            byte[]? sky = _lookupText(0x52D0);
            string prefix = sky is { Length: < 5 } ? Encoding.ASCII.GetString(sky) : "SKY";   // D_800120BC / D_800120C8
            return $"{prefix} {levels:00}{suffix}";
        }
        byte[]? zone = _lookupText(0x3868);
        return $"{(zone is { Length: < 7 } ? Encoding.ASCII.GetString(zone) : "Zone")}{_frontEnd.ListMax + 1}{suffix}"; // D_8009F498 / D_800120D4
    }

    /// <summary>
    /// func_80080B70 gSaveSelectedProfileToCard (gSaveSelectedProfileToCard.c:103-176): builds the file
    /// image from the live state and queues the card write. The C file leaves the direction open; the
    /// queue modes 3 and 6 end in BIOS _card_write and the screen shows "Saving Game".
    /// </summary>
    private void SaveSelectedProfileToCard()
    {
        if (_lookupText(0x36C4) is { } title) _files.EncodeProfileTitle(_context, title);
        _context.AsSpan(0, 0x200).CopyTo(_context.AsSpan(ImageOffset));
        WriteInt32(OptionsOffset, 1);
        PackAudioAndPadSettings(_context.AsSpan(OptionsOffset));

        var pa = _frontEnd;
        var session = pa.Session;
        Span<byte> record = Record(_context[SelectedSlot]);
        PackAudioAndPadSettings(record[RecordOptions..]);
        CopyString(record[RecordName1..], pa.PlayerNameTable.AsSpan(0, 9));
        CopyString(record[RecordName2..], pa.PlayerNameTable.AsSpan(9, 9));
        record[0x35] = (byte)session.LoadoutColumnUnlocked[0];
        record[0x36] = (byte)session.LoadoutColumnUnlocked[1];
        record[0x37] = (byte)session.LoadoutColumnUnlocked[2];
        for (int column = 0; column < 3; column++)
        {
            record[0x38 + column * 2] = (byte)session.Loadout[column];
            record[0x39 + column * 2] = (byte)session.Loadout[3 + column];
        }
        record[0x3E] = (byte)session.PlayerOption;
        record[0x3F] = (byte)session.PlayerOption2;
        record[0x4C] = (byte)session.Players;
        record[0x44] = (byte)session.Split;
        record[0x45] = pa.FrontEndListFlag;
        record[0x46] = pa.BriefingShown;
        record[0x47] = pa.CrimeWarRulesShown;
        record[0x48] = pa.PlayerWrapLimit;
        record[0x49] = pa.PausedMenuFlag;
        record[0x4B] = pa.LockedMenuFlag;
        var maps = PrecinctAssaultData.PrecinctAssaultMissionList;       // D_8009B72C
        for (int i = 0; i < 4; i++) record[0x40 + i] = pa.RecordState[maps[i]];
        record[0x4A] = pa.RecordState[maps[4]];
        record[RecordProgress] = pa.CrimeWarProgress;
        pa.SavedCrimeWarProgress = pa.CrimeWarProgress;
        CopyString(record[RecordLabel..], _context.AsSpan(Label, 0x1D));
        UpdateProfileChecksums();

        _context[Attempts] = 3;
        _context[Operation] = 2;
        _context[Outcome] = 1;
        pa.ArmedFlag = 1;
        SetUi(0, 0);
        foreach (sbyte map in maps) pa.RecordState2[map] = pa.RecordState[map];

        while (_files.QueueCardFileWrite(FileName, _context, ImageOffset, ImageBytes) == 0)
        {
            if (_context[Attempts] != 0)
            {
                _context[Attempts]--;
                continue;
            }
            _context[State] = 2;
            _context[Operation] = 0;
            _context[PreviousOperation] = 2;
            _context[Outcome] = 3;
            SetUi(1, 1);
            break;
        }
    }

    // func_80080A5C gPackAudioAndPadSettings.
    private void PackAudioAndPadSettings(Span<byte> block)
    {
        block[4] = (byte)_options.SfxVolume;
        block[5] = (byte)_options.VagmVolume;
        block[6] = (byte)_options.VoiceVolume;
        block[7] = (byte)_options.StereoSoundMode;
        block[0xA] = (byte)_options.PadRumbleEnabled(0);
        block[0xB] = (byte)_options.PadRumbleEnabled(1);
        block[8] = (byte)_options.ControllerPresetIndex(0);
        block[9] = (byte)_options.ControllerPresetIndex(1);
    }

    /// <summary>func_8007F688 gComputeDualChecksum (gComputeDualChecksum.c:26-37).</summary>
    public static (uint Sum, uint Other) ComputeDualChecksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0, other = 0;
        for (int i = 0; i < data.Length; i++)
        {
            sum = unchecked(sum + data[i] + (uint)i);
            other = unchecked(((data[i] ^ other) << 1) + (uint)i);
        }
        return (sum, other);
    }

    /// <summary>The checked blocks: 0x10 bytes of options, then 0x68 bytes of each record; the two
    /// checksum words follow the data.</summary>
    private static IEnumerable<(int Offset, int Length)> CheckedBlocks()
    {
        yield return (OptionsOffset, 0x10);
        for (int slot = 0; slot < SlotCount; slot++) yield return (RecordsOffset + slot * RecordBytes, 0x68);
    }

    // func_8007F6E0 gUpdateProfileChecksums.
    private void UpdateProfileChecksums()
    {
        foreach (var (offset, length) in CheckedBlocks())
        {
            var (sum, other) = ComputeDualChecksum(_context.AsSpan(offset, length));
            WriteInt32(offset + length, (int)sum);
            WriteInt32(offset + length + 4, (int)other);
        }
    }

    // func_8007F750 gVerifySaveImageChecksums with func_8007F824 gVerifyDualChecksum: every block is
    // checked, a damaged record is cleared, and +0x923 keeps the result of the options block.
    private bool VerifySaveImageChecksums()
    {
        bool valid = true;
        foreach (var (offset, length) in CheckedBlocks())
        {
            var (sum, other) = ComputeDualChecksum(_context.AsSpan(offset, length));
            bool match = ReadInt32(offset + length) == (int)sum && ReadInt32(offset + length + 4) == (int)other;
            if (offset == OptionsOffset) _context[ImageValid] = (byte)(match ? 1 : 0);
            else if (!match) _context.AsSpan(offset, length).Clear();
            valid &= match;
        }
        return valid;
    }

    // func_80081204 gShowSaveMenuReading.
    private void ReadProfilesFromCard()
    {
        _context[Attempts] = 3;
        _context[Operation] = 1;
        _context[Outcome] = 1;
        SetUi(0, 0);
        _files.QueueCardFileRead(FileName, _context, ImageOffset, ImageBytes);
    }

    // func_8008204C gQueueMemoryCardFormat: retries a busy manager for up to five vblanks.
    private void QueueMemoryCardFormat()
    {
        bool queued = _card.PrepareFormat();
        for (int i = 0; !queued && i < 5; i++)
        {
            _card.VBlank();                                   // gVSyncWait(0)
            if (_card.OperationResult != -1) break;
            queued = _card.PrepareFormat();
        }
        if (!queued)
        {
            _context[Operation] = 4;
            return;
        }
        _context[Attempts] = 3;
        _context[Operation] = 3;
        _context[Outcome] = 1;
        _context[Formatting] = 1;
        SetUi(0, 0);
    }

    // func_8007FB04 gStepProfileTransfer (gStepProfileTransfer.c:64-220): reacts to a changed card result.
    private void StepProfileTransfer()
    {
        int result = _card.OperationResult;
        if (result == ReadInt32(LastResult)) return;
        if (_frontEnd.ActiveMenu != 0 &&
            _frontEnd.ActiveMenu is not (PrecinctAssaultMenus.ProfileLoad or PrecinctAssaultMenus.ProfileSave))
            _frontEnd.Panels.Pop();
        byte previousState = _context[PreviousState] = _context[State];
        byte previousOperation = _context[PreviousOperation] = _context[Operation];
        if (result >= 0)
        {
            _context[State] = 2;
            _context[Operation] = 0;
            _context[Outcome] = 0;
            SetUi(1, 1);
            if (previousState == 2 && previousOperation is 1 or 2 or 3)
                FinishOperation(previousOperation);
            if (_context[Outcome] == 0) ProbeCard();
        }
        else
        {
            _context[FileStatus] = 0;
            _context[CardFull] = 0;
            bool formatting = _context[Formatting] != 0;
            _context[Formatting] = 0;
            WriteUInt16(InfoText, 0);
            // The prompt of -1 is pushed before gReselectEnabledItem; every item is enabled, so the
            // reselection keeps the current row in each of these cases.
            switch (result)
            {
                case -1:                                      // unformatted
                    SetTransfer(3, 0);
                    _context[Outcome] = 0;
                    OpenPrompt();
                    SetUi(1, 1);
                    break;
                case -2:                                      // checking
                    SetTransfer(1, 0);
                    _context[Outcome] = 0;
                    SetUi(0, 0);
                    break;
                case -4:                                      // reading
                    SetTransfer(2, 1);
                    SetUi(0, 0);
                    break;
                case -5:                                      // writing the file or the format
                    SetTransfer(2, (byte)(formatting ? 3 : 2));
                    SetUi(0, 0);
                    break;
                case -6:
                    SetTransfer(3, 3);
                    _context[Outcome] = 0;
                    _context[Formatting] = 1;
                    SetUi(0, 0);
                    break;
                default:                                      // no card, or the operation failed
                    SetTransfer(0, 0);
                    SetUi(0, 1);
                    break;
            }
            _frontEnd.MenuDepth[0] = 0;
        }
        WriteInt32(LastResult, result);
    }

    private void SetTransfer(byte state, byte operation)
    {
        _context[State] = state;
        _context[Operation] = operation;
    }

    // gStepProfileTransfer.c:90-127: the card is idle again after 1 a read, 2 a save or 3 a format.
    private void FinishOperation(byte operation)
    {
        if (_card.PendingFlag != 0)
        {
            if (_context[Attempts] == 0)
            {
                _context[Outcome] = 3;
                return;
            }
            _context[Attempts]--;
            if (operation == 2) SaveSelectedProfileToCard();
            else if (operation == 3) QueueMemoryCardFormat();
            else ReadProfilesFromCard();
            return;
        }
        if (operation == 3) return;
        _context[Outcome] = 2;
        _context[FileStatus] = 1;
        if (operation == 2)
        {
            WriteUInt16(InfoText, 0x37A0);
            return;
        }
        if (!VerifySaveImageChecksums())
        {
            _context[FileStatus] = 2;
            _frontEnd.UiHold = 0;
            return;
        }
        Selection = 0;                                        // func_80080010
        if (ReadInt32(OptionsOffset) != 1)
        {
            _context[FileStatus] = 3;
            WriteUInt16(InfoText, 0x37D2);
        }
        if (BootTransferState == 2)                           // gStepProfileTransfer.c:115-118
        {
            ApplySavedOptionsIfValid();
            BootTransferState = 3;
        }
    }

    // gStepProfileTransfer.c:129-142: read an existing file, or check that a new one would fit.
    private void ProbeCard()
    {
        if (_files.FindCardFileSlot(FileName) != 0) ReadProfilesFromCard();
        else if (_files.FindFreeCardBlockRun(ImageBytes) == 0)
        {
            _frontEnd.UiHold = 0;
            _context[CardFull] = 1;
        }
        else
        {
            _context.AsSpan(ImageOffset, ImageBytes).Clear();
            Selection = 0;                                    // func_80080010
            if (_context[Page] == 0) _frontEnd.UiHold = 0;    // gStepProfileTransfer.c:138-140
        }
    }

    /// <summary>
    /// The state half of func_80080038 gDrawProfileDetailScreen (gDrawProfileDetailScreen.c:113-260),
    /// the update callback of both panels: steps the transfer, then picks the message and prompts.
    /// </summary>
    /// <param name="gameClock">D_8009FA60, which alternates the prompts.</param>
    public void UpdateDetailScreen(int gameClock)
    {
        StepProfileTransfer();
        StatusLine[0] = StatusLine[1] = 0;
        if (_frontEnd.ActiveMenu == PrecinctAssaultMenus.MemoryCardPrompt) SetStatusLine(0x44C, 0x10CC);
        else if (_frontEnd.UiHold != 0 && Selection < SlotCount)
        {
            if (_context[Page] == 0)
            {
                int first = Record(Selection)[RecordLabel] != 0 && ((gameClock >> 9) & 1) != 0 ? 0x3912 : 0x44C;
                SetStatusLine(first, 0x3908);
            }
            else if (_frontEnd.MenuDepth[0] == 0) SetStatusLine(0x391C, 0x3908);
            else if (((gameClock >> 9) & 1) == 0) SetStatusLine(0x3926, 0x10CC);
            else SetStatusLine(((gameClock >> 10) & 1) != 0 ? 0x6E5 : 0x6D6, 0x6E0);
        }
        Message = SelectMessage();
        if (Info == 0x385E) _context[ShowPassword] = 1;
    }

    private void SetStatusLine(int first, int second)
    {
        StatusLine[0] = first;
        StatusLine[1] = second;
    }

    // gDrawProfileDetailScreen.c:156-250 for page 0 (Load) and page 1 (Save). Most failures also offer "Cancel/Done".
    private int SelectMessage()
    {
        switch (_context[State])
        {
            case 0:
                StatusLine[1] = 0x3908;
                if (_context[PreviousState] == 3 && _context[PreviousOperation] is 3 or 4) return 0x3732;
                return _context[PreviousOperation] switch { 2 => 0x373C, 1 => 0x3746, _ => 0x3750 };
            case 1:
            case 6:
                return 0x3728;
            case 2:
                if (_context[Page] == 0)
                {
                    if (_context[Operation] == 1) return 0x375A;
                    switch (_context[FileStatus])
                    {
                        case 1:
                        case 3:
                            return 0;
                        case 2:
                            StatusLine[1] = 0x3908;
                            return 0x376E;
                        default:
                            StatusLine[1] = 0x3908;
                            return 0x3782;
                    }
                }
                if (_context[Operation] == 1) return 0x375A;
                if (_context[Operation] == 2) return 0x3796;
                if (_context[PreviousOperation] == 2)
                {
                    if (_context[Outcome] == 2) return 0;
                    StatusLine[1] = 0x3908;
                    return 0x373C;
                }
                if (_context[CardFull] != 0)
                {
                    StatusLine[1] = 0x3908;
                    return 0x37B4;
                }
                switch (_context[FileStatus])
                {
                    case 1:
                    case 3:
                        return 0;
                    case 2:
                        StatusLine[1] = 0x3908;
                        return 0x37C8;
                    default:
                        WriteUInt16(InfoText, 0x37DC);
                        return 0;
                }
            case 3:
                return _context[Operation] switch { 3 => 0x37E6, 4 => 0x3732, 0 => 0x37FA, _ => 0 };
            case 4:
                StatusLine[1] = 0x3908;
                return 0x380E;
            case 5:
                return 0x3804;
            default:
                return 0;
        }
    }

    /// <summary>
    /// The text of both panels at the retail positions: the slot rows or prompt answers
    /// (gUpdateAndDrawFrontEndMenu.c:308-366 with action 0 of the slot widget), the message, and the
    /// names, skill and progress of the selected record (gDrawProfileDetailScreen.c:252-379).
    /// </summary>
    /// <param name="draw">func_800788F0 gDrawAlignedMultilineText.</param>
    /// <param name="advance">Advance width of a character in font bank 0 (func_800492A0).</param>
    public void Draw(CodeDisplayDecoder.AlignedMultilineTextDraw draw, Func<byte, int> advance,
        FlatQuadRectDraw? drawQuad = null, int fontHeight = 0)
    {
        bool prompt = _frontEnd.ActiveMenu == PrecinctAssaultMenus.MemoryCardPrompt;
        int selected = Selection;
        if (_frontEnd.UiHold != 0)
        {
            if (prompt)
            {
                draw(default, 0x57, 0x70, selected == 0 ? 0x11 : 15, 0x3840, 4, 8, 2);
                draw(default, 0x57, 0x7A, selected == 1 ? 0x11 : 15, 0x384A, 4, 8, 2);
            }
            else
            {
                for (int slot = 0; slot < SlotCount; slot++)
                    DrawSlot(slot, 0x35 + slot * 10, slot == selected ? 0x11 : 15, draw, advance, drawQuad, fontHeight);
            }
        }
        if (Message == 0x380E) draw(default, 0x57, 0x6C, 0x10, 0x3818, 4, 8, _context[MessageFont]);
        if (Message != 0) draw(default, 0x57, 0x5A, 0x10, Message, 4, 8, _context[MessageFont]);
        if (Info != 0) draw(default, 0x57, 0xA3, 0x10, Info, 4, 8, _context[MessageFont]);
        else if (!prompt && _frontEnd.UiHold != 0 && Record(selected)[RecordLabel] != 0)
        {
            ReadOnlySpan<byte> record = Record(selected);
            bool twoPlayers = record[0x4C] == 2;
            int y = twoPlayers ? 0x9C : 0xA1;
            draw(record[RecordName1..], 0x57, y, 0x10, 0, 4, 8, 0);
            if (twoPlayers) draw(record[RecordName2..], 0x57, y += 10, 0x10, 0, 4, 8, 0);
            if (record[0x3E] < SkillText.Length) draw(default, 0x57, y + 10, 0x10, SkillText[record[0x3E]], 4, 8, 0);
        }
        if (!prompt && _frontEnd.UiHold != 0 && Record(selected)[RecordLabel] != 0) DrawRecordProgress(Record(selected), draw);
        if (_context[ShowPassword] != 0)
        {
            draw(default, 0xA0, 0x1B, 0x10, 0x3AB6, 4, 8, 2);
            CodeDisplayDecoder.DrawCodeDisplay(_frontEnd.PackedPasswordBytes, 0xA0, 0x25, 0xF, 2, 4, 8,
                CodeDisplayDecoder.HexDigitTable, CodeDisplayDecoder.OctalDigitTable, draw);
        }
    }

    // gDrawProfileDetailScreen.c:296-373 without the map icons: the level of each Precinct Assault map
    // at its map position, or the name of the reached Crime War zone.
    private static void DrawRecordProgress(ReadOnlySpan<byte> record, CodeDisplayDecoder.AlignedMultilineTextDraw draw)
    {
        if (record[0x44] == 1)
        {
            var maps = PrecinctAssaultData.PrecinctAssaultMissionList;
            int count = BinaryPrimitives.ReadUInt32LittleEndian(record[0x40..]) == 0x0A0A0A0A ? 5 : 4;
            for (int i = 0; i < count; i++)
            {
                byte[] mission = PrecinctAssaultData.MissionRecords[maps[i]].Raw;
                int level = Math.Min(record[i == 4 ? 0x4A : 0x40 + i] + 1, 10);
                draw(Encoding.ASCII.GetBytes(level.ToString()),
                    BinaryPrimitives.ReadUInt16LittleEndian(mission.AsSpan(0x1C)), mission[0x1E], 0x10, 0, 4, 0x20, 0);
            }
        }
        else if (record[0x44] == 0 && record[RecordProgress] < 8)
        {
            byte[] zone = PrecinctAssaultData.MissionRecords[
                PrecinctAssaultData.CrimeWarMissionList[record[RecordProgress]]].Raw;
            draw(default, 0x97, 0xB1, 0x10, BinaryPrimitives.ReadUInt16LittleEndian(zone.AsSpan(0x10)), 1, 8, 2);
        }
    }

    // func_8008125C gHandleProfileSlotWidget, action 0.
    private void DrawSlot(int slot, int y, int colour, CodeDisplayDecoder.AlignedMultilineTextDraw draw,
        Func<byte, int> advance, FlatQuadRectDraw? drawQuad, int fontHeight)
    {
        if (!EditingLabel || slot != _context[SelectedSlot])
        {
            draw(SlotLabel(slot), 0x57, y, colour, 0, 4, 8, 0);
            return;
        }
        int cell = advance((byte)'M') + 1;
        int x = 0x57 - (cell + 1) * 4;
        Span<byte> glyph = stackalloc byte[1];
        for (int i = 0; i < NameEntryGlyphs.CellCount; i++, x += cell + 1)
        {
            glyph[0] = NameEntryGlyphs.Alphabet[_frontEnd.NameEntryCells[i]];
            if (i == _frontEnd.NameEntryCursor[0])
            {
                // gHandleProfileSlotWidget.c:405-419: a one-pixel bar, half the height of the name grid's.
                int shade = MenuHighlight.Shade(_frontEnd.GameClock);
                drawQuad?.Invoke(x, y + fontHeight + 2, cell, 1, 10, shade, shade, shade);
            }
            draw(glyph, x + (cell - advance(glyph[0])) / 2, y, i == _frontEnd.NameEntryCursor[0] ? 8 : 15, 0, 1, 8, 0);
        }
    }

    /// <summary>The stored label of a slot, or the "Empty" text (gHandleProfileSlotWidget.c:431-438).</summary>
    public byte[] SlotLabel(int slot)
    {
        ReadOnlySpan<byte> label = Record(slot)[RecordLabel..RecordName1];
        if (label[0] == 0) return _lookupText(0x3714) is { Length: < 9 } text ? text : Encoding.ASCII.GetBytes("Empty");
        int length = label.IndexOf((byte)0);
        return (length < 0 ? label : label[..length]).ToArray();
    }
}
