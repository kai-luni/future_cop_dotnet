namespace FutureCop.Assets;

/// <summary>
/// Retail front-end panel-stack/font service: the panel lifecycle (func_80078650 gActivateMenuPanel,
/// func_80078740 gPopMenuPanel), the font-bank sync (func_800788B4 gSyncMenuFontBank), the mode router
/// (func_80078210 gRouteFrontEndModeMenu) and the title-screen timeout (func_800778E4
/// gUpdateTitleScreenTimeout with func_80077944). State mirrors the retail globals named on each
/// member; descriptor bytes and parent links live on <see cref="PrecinctAssaultFrontEnd"/>.
/// External callees are explicit adapters: the launchers bind what they model themselves and leave
/// the rest null rather than claiming hardware parity from a stand-in.
/// </summary>
public sealed class FrontEndPanelService
{
    private readonly PrecinctAssaultFrontEnd _frontEnd;
    public FrontEndPanelService(PrecinctAssaultFrontEnd frontEnd) => _frontEnd = frontEnd;

    public FrontEndFonts Fonts { get; } = new();

    // External callees (adapters). Null means the host keeps its own model of that callee.
    public Action<uint>? ResetHoldTicks;      // func_800785F8 gResetMenuDirectionHoldTicks; arg = active descriptor
    public Action<int, int, int>? SelectItem; // func_800787D8 gSelectEnabledMenuItem
    public Action? RefreshUnlocks;            // func_8007A168 gUpdateMainMenuUnlocks

    public byte BackdropIndex { get; set; }          // D_8009F875 (gSetupFrontEndMenus.c:154 sets 0)
    public byte ScreenUploadFlag { get; set; } = 1;  // D_8009F876 (gSetupFrontEndMenus.c:155 sets 1)
    public sbyte PanelSyncValue { get; set; } = -1;  // D_8009F8BC (gSetupFrontEndMenus.c sets -1)
    public bool MenuSetupCalled { get; set; }        // D_8009F8CC
    public int IdleDeadline { get; set; }            // D_8009F870
    public int TitleDeadline { get; set; }           // D_8009F8E8
    /// <summary>D_8009F46C; the retail executable image initializes the byte to 1 (SLUS_007.39).</summary>
    public byte TitleConfirmEnabled { get; set; } = 1;
    /// <summary>D_800A38F8, the title screen descriptor whose draw callback is the timeout.</summary>
    public const uint TitlePanel = 0x800A38F8;

    /// <summary>func_80077990 prologue into gSetupTitleScreenPlayerNames (gSetupTitleScreenPlayerNames.c):
    /// arms D_8009F8E8 at tick + 0x5DC. The name resolution itself runs once at host boot.</summary>
    public void SetupTitleDeadline(int tick) => TitleDeadline = unchecked(tick + 0x5dc);

    // gUpdateTitleScreenTimeout.c:37-49; the phase gate is :39-41, the deadline compare :44 is signed and strict.
    public void UpdateTitleTimeout(int phase, int tick)
    {
        if (phase != 0) return;
        IdleDeadline = unchecked(tick + 0x2328);
        if (TitleDeadline < tick)
        {
            Activate(PrecinctAssaultMenus.MainMenu, false);
            TitleConfirmEnabled = 1;
            SyncFont();
        }
    }

    // func_80077944 (gUpdateTitleScreenTimeout.c:51-57): only phase 3 with the confirm flag set.
    public void ConfirmTitle(int phase, int tick)
    {
        if (phase != 3 || TitleConfirmEnabled == 0) return;
        TitleDeadline = unchecked(tick + 1);
        UpdateTitleTimeout(0, tick);
    }

    /// <summary>gUpdateAndDrawFrontEndMenu.c:159-161: once per front-end frame while D_8009F8CC is
    /// clear, the setup prologue runs (re-arming the title deadline) and the flag is set. Activation
    /// and pop clear the flag (gActivateMenuPanel.c:70, gPopMenuPanel.c:51), so the first frame after
    /// each panel change re-arms.</summary>
    public void PrepareMenuFrame(int tick)
    {
        if (MenuSetupCalled) return;
        SetupTitleDeadline(tick);
        MenuSetupCalled = true;
    }

    /// <summary>gSetupFrontEndMenus (func_80077AD4) descriptor registration: the +8 font-bank bytes,
    /// +3/+4 backdrop bytes and the +0x10 enter callbacks of the descriptors this host drives.
    /// Callback registrations model the retail unk10 stores; descriptors the host drives itself
    /// (level select, loadout init, options init) keep their host-side calls instead.</summary>
    public void SetupDescriptors()
    {
        foreach (uint panel in new[] { PrecinctAssaultMenus.MainMenu, PrecinctAssaultMenus.PlayerSetup,
            PrecinctAssaultMenus.PlayerSetup2P, PrecinctAssaultMenus.Hub1P, PrecinctAssaultMenus.Hub2PSplit,
            PrecinctAssaultMenus.SetupNoSplit, PrecinctAssaultMenus.LevelSelect, PrecinctAssaultMenus.Loadout1P,
            PrecinctAssaultMenus.ControllerSetup })
            _frontEnd.SetMenuByte(panel + 8, 1);
        _frontEnd.SetMenuByte(PrecinctAssaultMenus.PlayerSetup + 5, 1);  // gSetupFrontEndMenus.c:167
        _frontEnd.SetMenuByte(PrecinctAssaultMenus.Loadout2P + 8, 2);   // gSetupFrontEndMenus.c:228
        _frontEnd.SetMenuByte(PrecinctAssaultMenus.AudioOptions + 8, 2);// gSetupFrontEndMenus.c:216
        foreach (uint panel in new[] { PrecinctAssaultMenus.MainMenu, PrecinctAssaultMenus.PlayerSetup,
            PrecinctAssaultMenus.Hub1P, PrecinctAssaultMenus.Hub2PSplit, PrecinctAssaultMenus.SetupNoSplit,
            PrecinctAssaultMenus.AudioOptions, PrecinctAssaultMenus.ControllerSetup, PrecinctAssaultMenus.LevelSelect })
            _frontEnd.SetMenuByte(panel + 3, 1);
        _frontEnd.SetMenuByte(PrecinctAssaultMenus.PlayerSetup2P + 3, 3); // gSetupFrontEndMenus.c:173
        _frontEnd.SetMenuByte(PrecinctAssaultMenus.Loadout1P + 3, 2);      // gSetupFrontEndMenus.c:220
        _frontEnd.SetMenuByte(PrecinctAssaultMenus.Loadout2P + 3, 4);      // gSetupFrontEndMenus.c:227
        _frontEnd.SetMenuByte(TitlePanel + 3, 0);                          // gSetupFrontEndMenus.c:148
        _frontEnd.SetMenuByte(TitlePanel + 4, 1);                          // gSetupFrontEndMenus.c:150
        // unk10 enter callbacks (gSetupFrontEndMenus.c:169,178,185,193,200).
        _frontEnd.MenuEnterCallbacks[PrecinctAssaultMenus.PlayerSetup] = _frontEnd.InitMissionSelectState;
        _frontEnd.MenuEnterCallbacks[PrecinctAssaultMenus.PlayerSetup2P] = _frontEnd.InitMissionSelectState;
        foreach (uint hub in new[] { PrecinctAssaultMenus.Hub1P, PrecinctAssaultMenus.Hub2PSplit, PrecinctAssaultMenus.SetupNoSplit })
        {
            _frontEnd.MenuEnterCallbacks[hub] = _frontEnd.EnterGameHubMenu;
            _frontEnd.HubEnterDescriptors.Add(hub); // unk10 == D_8007B3F4, re-run by gActivateMenuPanel.c:78-80
        }
    }

    // gSyncMenuFontBank.c:30-46: the signed byte at active+8 against the cached D_8009F8BC; the cache
    // stores the byte even when gSelectFontBank refuses the index (:42-43).
    public void SyncFont()
    {
        sbyte index = unchecked((sbyte)_frontEnd.GetMenuByte(_frontEnd.ActiveMenu + 8));
        if (index == PanelSyncValue) return;
        PanelSyncValue = index;
        Fonts.Select(index);
    }

    private void RunEnterCallback(uint panel)
    {
        if (_frontEnd.MenuEnterCallbacks.TryGetValue(panel, out var callback)) callback();
    }

    private void CopyBackdrop()
    {
        uint active = _frontEnd.ActiveMenu;
        byte value = _frontEnd.GetMenuByte(active + 3);
        if (unchecked((sbyte)value) == -1) return;
        BackdropIndex = value;
        ScreenUploadFlag = _frontEnd.GetMenuByte(active + 4);
    }

    // gActivateMenuPanel.c:56-86. A push links the old descriptor as parent (:60-62) and syncs the
    // font (:64-66); a replace does neither. Both clear the depth bytes (:67-68), reset the input
    // holds (:69), clear the setup flag (:70), run the +0x10 enter callback (:71-73), take the group-0
    // focus pass (:74) plus a group-1 pass for layouts 2/3 (:75-77), re-run the hub callback when +0x10
    // is D_8007B3F4 (:78-80) and copy the backdrop bytes last (:81-85).
    public void Activate(uint panel, bool push)
    {
        if (push) _frontEnd.MenuParent[panel] = _frontEnd.ActiveMenu;
        _frontEnd.ActiveMenu = panel;
        if (push) SyncFont();
        _frontEnd.MenuDepth[0] = _frontEnd.MenuDepth[1] = 0;
        ResetHoldTicks?.Invoke(panel);
        MenuSetupCalled = false;
        RunEnterCallback(panel);
        SelectItem?.Invoke(0, 1, 0);
        if (_frontEnd.GetMenuByte(panel + 5) is 2 or 3) SelectItem?.Invoke(0, 1, 1);
        if (_frontEnd.HubEnterDescriptors.Contains(panel)) RunEnterCallback(panel);
        CopyBackdrop();
    }

    // gPopMenuPanel.c:36-60: a root panel (no +0x24 parent) returns 0 untouched; otherwise the current
    // panel's +0x14 exit callback runs (:44-46), the parent is restored (:47), the depth bytes and
    // setup flag clear (:48-51), the font syncs (:52) and the restored backdrop bytes copy (:53-56).
    public bool Pop()
    {
        if (!_frontEnd.MenuParent.TryGetValue(_frontEnd.ActiveMenu, out uint parent) || parent == 0)
            return false;
        if (_frontEnd.MenuExitCallbacks.TryGetValue(_frontEnd.ActiveMenu, out var exit)) exit();
        _frontEnd.ActiveMenu = parent;
        _frontEnd.MenuDepth[0] = _frontEnd.MenuDepth[1] = 0;
        ResetHoldTicks?.Invoke(parent);
        MenuSetupCalled = false;
        SyncFont();
        CopyBackdrop();
        return true;
    }

    // gRouteFrontEndModeMenu.c:50-72: unlocks refresh first (:52), then the players x split route
    // picks one of the three hub descriptors through a replace activation; one player keeps the ready
    // flags and sets the audio mode, two players clear them.
    public void RouteMode()
    {
        RefreshUnlocks?.Invoke();
        if (_frontEnd.Session.Players == 1)
        {
            if (_frontEnd.Session.Split == 1) Activate(PrecinctAssaultMenus.Hub1P, false);
            else
            {
                Activate(PrecinctAssaultMenus.SetupNoSplit, false);
                _frontEnd.SetMenuByte(PrecinctAssaultMenus.SetupNoSplit + 5, 1); // visible = 1 (:58)
            }
            _frontEnd.SetMenuByte(0x800A377D, 1);                                   // D_800A377D gAudioOptionsMenuMode (:60)
        }
        else
        {
            _frontEnd.Ready[0] = _frontEnd.Ready[1] = 0;                         // :62-63
            _frontEnd.SetMenuByte(0x800A377D, 0);                                   // D_800A377D gAudioOptionsMenuMode (:64)
            if (_frontEnd.Session.Split == 1) Activate(PrecinctAssaultMenus.Hub2PSplit, false);
            else
            {
                Activate(PrecinctAssaultMenus.SetupNoSplit, false);
                _frontEnd.SetMenuByte(PrecinctAssaultMenus.SetupNoSplit + 5, 0); // visible = 0 (:69)
            }
        }
    }
}
