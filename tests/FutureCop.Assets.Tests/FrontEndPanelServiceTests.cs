using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Transfers the round-8 QEMU menu-panel cases of tests/host/leaf_queue_r8_harness.c (future-cop-lapd-ps1)
/// onto the managed production path: every case drives <see cref="FrontEndPanelService"/> and
/// <see cref="FrontEndFonts"/> - the same objects MenuFlow routes through - with the harness's original
/// inputs, and the expectations are the harness's own assertions (cited per test), not port output.
/// The harness's recording stand-ins for callees outside the band (hold reset, item select, panel
/// callbacks, unlocks, font upload) map onto the service's explicit adapter delegates; the synthetic
/// panel blocks map onto descriptor addresses keyed in PrecinctAssaultFrontEnd.MenuBytes/MenuParent.
/// </summary>
public class FrontEndPanelServiceTests
{
    // Synthetic descriptor addresses modelling the harness's panel_a/panel_b stack blocks; the port
    // keys descriptor state by retail address, so any two distinct addresses play the same role.
    private const uint PanelA = 0x800A9000, PanelB = 0x800A9030;

    private readonly record struct Call(string Id, long A, long B, long C, long D);

    /// <summary>leaf_queue_r8_harness.c init_menu (:632-645): panel_a active, both panel +3 bytes 0xFF,
    /// backdrop 0x71, upload flag 0x72, depths 3/4, setup flag set, sync cache 0, three font banks.</summary>
    private static (PrecinctAssaultFrontEnd Fe, List<Call> Log) InitMenu()
    {
        var fe = new PrecinctAssaultFrontEnd();
        var log = new List<Call>();
        fe.ActiveMenu = PanelA;
        fe.SetMenuByte(PanelA + 3, 0xFF);
        fe.SetMenuByte(PanelB + 3, 0xFF);
        fe.Panels.BackdropIndex = 0x71;
        fe.Panels.ScreenUploadFlag = 0x72;
        fe.MenuDepth[0] = 3; fe.MenuDepth[1] = 4;
        fe.Panels.MenuSetupCalled = true;
        fe.Panels.PanelSyncValue = 0;
        fe.Panels.Fonts.Count = 3;
        fe.Panels.ResetHoldTicks = panel => log.Add(new Call("hold", panel, 0, 0, 0));
        fe.Panels.SelectItem = (a, b, c) => log.Add(new Call("select", a, b, c, 0));
        return (fe, log);
    }

    // leaf_queue_r8_harness.c:647 test_80048E28 (@leaf 80048E28): the last bank selects with the 0x11C
    // entry stride, the index equal to the count is rejected without any write, and the default reload
    // (func_80048DEC) fires only for bank 0 of exactly one bank.
    [Fact]
    public void SelectFontBankRejectsOutOfRangeWithoutWrites()
    {
        var (fe, log) = InitMenu();
        var fonts = fe.Panels.Fonts;
        fonts.ReloadAsset = slot => log.Add(new Call("font", slot, 0, 0, 0));

        Assert.True(fonts.Select(2));                       // "last bank"
        Assert.Equal(2, fonts.CurrentIndex);                // "index stored"
        Assert.Equal(0x238, fonts.CurrentEntryOffset);      // "entry stride 0x11C" (2 * 0x11C)
        Assert.False(fonts.Select(3));                      // "index equal to the count"
        Assert.Equal(2, fonts.CurrentIndex);                // "rejected index not stored"
        Assert.Equal(0x238, fonts.CurrentEntryOffset);     // "rejected bank not bound"
        Assert.Empty(log);                                  // "no reload for a non-default bank"

        fonts.Count = 1;
        Assert.True(fonts.Select(0));                       // "the only bank"
        Assert.Equal(new[] { new Call("font", 0, 0, 0, 0) }, log); // "default bank reloaded"
        Assert.Equal(0, fonts.CurrentEntryOffset);          // "first entry"
    }

    // leaf_queue_r8_harness.c:666 test_800788B4 (@leaf 800788B4): the signed panel byte +8 rebinds the
    // font bank only when it differs from the cached D_8009F8BC; a refused index is still cached.
    [Fact]
    public void SyncMenuFontBankCachesSignedByteAndSkipsUnchanged()
    {
        var (fe, _) = InitMenu();
        var panels = fe.Panels;

        fe.SetMenuByte(PanelA + 8, 2);
        panels.SyncFont();
        Assert.Equal(2, (int)panels.PanelSyncValue);        // "cache updated"
        Assert.Equal(2, panels.Fonts.CurrentIndex);         // "bank selected"

        panels.Fonts.CurrentIndex = 1;                       // harness seeds D_8009F76C directly
        panels.SyncFont();
        Assert.Equal(1, panels.Fonts.CurrentIndex);         // "equal value does not reselect"

        fe.SetMenuByte(PanelA + 8, 7);
        panels.SyncFont();
        Assert.Equal(7, (int)panels.PanelSyncValue);        // "refused bank is cached"
        Assert.Equal(1, panels.Fonts.CurrentIndex);         // "refused bank is not selected"

        // C-derived boundary beyond the harness vector: the +8 read is signed (gSyncMenuFontBank.c:38)
        // and the selector guard has no lower bound (gSelectFontBank.c:42), so 0xFF reads as -1 and
        // selects, storing the negative index and the negative 0x11C-stride offset.
        fe.SetMenuByte(PanelA + 8, 0xFF);
        panels.SyncFont();
        Assert.Equal(-1, (int)panels.PanelSyncValue);
        Assert.Equal(-1, panels.Fonts.CurrentIndex);
        Assert.Equal(-0x11C, panels.Fonts.CurrentEntryOffset);
    }

    // leaf_queue_r8_harness.c:685 test_80078650 (@leaf 80078650): a push links the parent, syncs the
    // font and runs hold reset, enter callback and the layout-driven focus passes in order; a replace
    // does neither parent link nor font sync and keeps the backdrop when +3 is -1; the hub callback
    // (unk10 == D_8007B3F4) runs again after the focus pass.
    [Fact]
    public void ActivateMenuPanelPushReplaceAndHubOrder()
    {
        // Push onto a two-column panel (layout 2).
        var (fe, log) = InitMenu();
        fe.SetMenuByte(PanelB + 3, 4);
        fe.SetMenuByte(PanelB + 4, 9);
        fe.SetMenuByte(PanelB + 5, 2);
        fe.SetMenuByte(PanelB + 8, 1);
        fe.MenuEnterCallbacks[PanelB] = () => log.Add(new Call("cb", PanelB, 0, 0, 0));
        fe.Panels.Activate(PanelB, push: true);
        Assert.Equal(PanelB, fe.ActiveMenu);                       // "panel active"
        Assert.Equal(PanelA, fe.MenuParent[PanelB]);               // "parent linked"
        Assert.Equal(1, (int)fe.Panels.PanelSyncValue);            // "font synced on push"
        Assert.Equal(1, fe.Panels.Fonts.CurrentIndex);             // real linked gSelectFontBank(1)
        Assert.Equal(0, fe.MenuDepth[0] | fe.MenuDepth[1]);        // "input state cleared"
        Assert.False(fe.Panels.MenuSetupCalled);
        Assert.Equal(4, (int)fe.Panels.BackdropIndex);             // "backdrop"
        Assert.Equal(9, (int)fe.Panels.ScreenUploadFlag);         // "upload flag"
        Assert.Equal(new[]
        {
            new Call("hold", PanelB, 0, 0, 0),                     // gActivateMenuPanel.c:69
            new Call("cb", PanelB, 0, 0, 0),                       // :71-73 enter callback
            new Call("select", 0, 1, 0, 0),                        // :74 group-0 focus pass
            new Call("select", 0, 1, 1, 0),                        // :75-77 layout 2 group-1 pass
        }, log);

        // Replace: no parent link, no font sync, backdrop -1 keeps the old one.
        (fe, log) = InitMenu();
        fe.SetMenuByte(PanelB + 5, 4);
        fe.SetMenuByte(PanelB + 8, 1);
        fe.Panels.Activate(PanelB, push: false);
        Assert.False(fe.MenuParent.ContainsKey(PanelB));           // "no parent on replace"
        Assert.Equal(0, (int)fe.Panels.PanelSyncValue);            // "no font sync on replace"
        Assert.Equal(0x71, (int)fe.Panels.BackdropIndex);          // "backdrop kept"
        Assert.Equal(0x72, (int)fe.Panels.ScreenUploadFlag);      // "upload flag kept"
        Assert.Equal(2, log.Count);                                // "layout 4 has one focus pass"

        (fe, log) = InitMenu();
        fe.SetMenuByte(PanelB + 5, 1);
        fe.Panels.Activate(PanelB, push: false);
        Assert.Equal(2, log.Count);                                // "layout 1 has one focus pass"

        (fe, log) = InitMenu();
        fe.SetMenuByte(PanelB + 5, 3);
        fe.Panels.Activate(PanelB, push: false);
        Assert.Equal(3, log.Count);                                // "layout 3 has two focus passes"

        // The game hub callback runs again after the focus pass (gActivateMenuPanel.c:78-80).
        (fe, log) = InitMenu();
        fe.MenuEnterCallbacks[PanelB] = () => log.Add(new Call("cb", PanelB, 1, 0, 0));
        fe.HubEnterDescriptors.Add(PanelB);
        fe.Panels.Activate(PanelB, push: false);
        Assert.Equal(new[]
        {
            new Call("hold", PanelB, 0, 0, 0),
            new Call("cb", PanelB, 1, 0, 0),                       // :71-73 first run
            new Call("select", 0, 1, 0, 0),                        // :74 focus pass
            new Call("cb", PanelB, 1, 0, 0),                       // :78-80 hub re-run
        }, log);                                                   // "hub callback twice"
    }

    // leaf_queue_r8_harness.c:738 test_80078740 (@leaf 80078740): a root panel returns 0 untouched;
    // otherwise the current panel's +0x14 exit callback runs, the parent is restored with its font and
    // backdrop, and a parent whose +3 is -1 keeps the old backdrop.
    [Fact]
    public void PopMenuPanelRestoresParentFontAndBackdrop()
    {
        var (fe, log) = InitMenu();
        fe.MenuExitCallbacks[PanelA] = () => log.Add(new Call("cb", PanelA, 0, 0, 0));
        Assert.False(fe.Panels.Pop());                              // "root panel"
        Assert.Empty(log);                                          // "root: exit callback not run"
        Assert.Equal(3, (int)fe.MenuDepth[0]);                      // "root: input state kept"

        fe.MenuParent[PanelA] = PanelB;
        fe.SetMenuByte(PanelB + 3, 0x80);
        fe.SetMenuByte(PanelB + 4, 6);
        fe.SetMenuByte(PanelB + 8, 2);
        Assert.True(fe.Panels.Pop());                               // "parent restored"
        Assert.Equal(new[]
        {
            new Call("cb", PanelA, 0, 0, 0),                        // gPopMenuPanel.c:44-46 exit callback
            new Call("hold", PanelB, 0, 0, 0),                      // :50 hold reset on the restored panel
        }, log);
        Assert.Equal(PanelB, fe.ActiveMenu);                        // "parent active"
        Assert.Equal(0, fe.MenuDepth[0] | fe.MenuDepth[1]);         // "input state cleared"
        Assert.False(fe.Panels.MenuSetupCalled);
        Assert.Equal(2, fe.Panels.Fonts.CurrentIndex);             // "parent font bank" (+8 = 2)
        Assert.Equal(0x80, (int)fe.Panels.BackdropIndex);          // "parent backdrop, only 0xFF means none"
        Assert.Equal(6, (int)fe.Panels.ScreenUploadFlag);          // "parent upload flag"

        (fe, log) = InitMenu();
        fe.MenuParent[PanelA] = PanelB;
        Assert.True(fe.Panels.Pop());                               // "no exit callback is fine"
        Assert.Equal(0x71, (int)fe.Panels.BackdropIndex);          // "backdrop -1 keeps the old one"
        Assert.Equal(0x72, (int)fe.Panels.ScreenUploadFlag);       // "upload flag kept with it"
    }

    // leaf_queue_r8_harness.c:789 test_80078210 (@leaf 80078210): unlocks refresh first while the old
    // panel is active, then players x split picks one of the three hubs through a replace activation;
    // one player keeps the ready flags and sets the audio mode, two players clear them, and the Crime
    // War hub visibility follows the player count.
    [Fact]
    public void RouteFrontEndModeMenuCoversAllPlayerSplitRoutes()
    {
        PrecinctAssaultFrontEnd Route(int players, int split)
        {
            var (fe, log) = InitMenu();
            fe.Session.Players = players;
            fe.Session.Split = split;
            fe.SetMenuByte(PrecinctAssaultMenus.SetupNoSplit + 5, 0x55);   // gCrimeWarHub visible byte
            fe.Ready[0] = 7; fe.Ready[1] = 8;
            fe.SetMenuByte(0x800A377D, 9);                                 // gAudioOptionsMenuMode[0]
            fe.Panels.RefreshUnlocks = () => log.Add(new Call("unlocks", fe.ActiveMenu, 0, 0, 0));
            fe.Panels.RouteMode();
            // "unlocks refreshed first", "while the old panel is active" (leaf_queue_r8_harness.c route()).
            Assert.Equal(new Call("unlocks", PanelA, 0, 0, 0), log[0]);
            return fe;
        }

        var fe = Route(1, 1);
        Assert.Equal(PrecinctAssaultMenus.Hub1P, fe.ActiveMenu);           // "one player, Precinct Assault"
        Assert.Equal(1, (int)fe.GetMenuByte(0x800A377D));                  // "options mode 1"
        Assert.Equal(new[] { 7, 8 }, fe.Ready);                            // "ready flags kept"
        Assert.Equal(0x55, (int)fe.GetMenuByte(PrecinctAssaultMenus.SetupNoSplit + 5)); // "Crime War panel untouched"

        fe = Route(1, 0);
        Assert.Equal(PrecinctAssaultMenus.SetupNoSplit, fe.ActiveMenu);    // "one player, Crime War"
        Assert.Equal(1, (int)fe.GetMenuByte(PrecinctAssaultMenus.SetupNoSplit + 5)); // "visible for one player"
        Assert.Equal(1, (int)fe.GetMenuByte(0x800A377D));                  // "options mode 1"

        fe = Route(2, 1);
        Assert.Equal(PrecinctAssaultMenus.Hub2PSplit, fe.ActiveMenu);      // "two players, Precinct Assault"
        Assert.Equal(0, (int)fe.GetMenuByte(0x800A377D));                  // "options mode 0"
        Assert.Equal(new[] { 0, 0 }, fe.Ready);                            // "ready flags cleared"
        Assert.Equal(0x55, (int)fe.GetMenuByte(PrecinctAssaultMenus.SetupNoSplit + 5)); // "Crime War panel untouched"

        fe = Route(2, 0);
        Assert.Equal(PrecinctAssaultMenus.SetupNoSplit, fe.ActiveMenu);    // "two players, Crime War"
        Assert.Equal(0, (int)fe.GetMenuByte(PrecinctAssaultMenus.SetupNoSplit + 5)); // "hidden for two players"
    }

    // The production binding of the unlocks adapter: gRouteFrontEndModeMenu.c:52 calls
    // func_8007A168 gUpdateMainMenuUnlocks (gUpdateMainMenuUnlocks.c:46-62), which latches and enables
    // the two conditional main-menu entries; the front-end constructor binds that real callee.
    [Fact]
    public void RouteModeRefreshesUnlocksThroughTheProductionAdapter()
    {
        var fe = new PrecinctAssaultFrontEnd();
        fe.FrontEndListFlag = 1;                                           // D_8009F3C0 unlock-all word
        fe.Session.Players = 1; fe.Session.Split = 1;
        fe.Panels.RouteMode();
        Assert.True(fe.MainMenu.Entries[2].Enabled);                       // gMainMenuItems[0x46] = 1
        Assert.True(fe.MainMenu.Entries[5].Enabled);                       // gMainMenuItems[0x9A] = 1
        Assert.Equal(1, (int)fe.PausedMenuFlag);                           // D_8009F3C3 latched
        Assert.Equal(1, (int)fe.LockedMenuFlag);                           // D_8009F3C4 latched
        Assert.Equal(PrecinctAssaultMenus.Hub1P, fe.ActiveMenu);
    }

    // leaf_queue_r8_harness.c:817 test_800778E4 (@leaf 800778E4, plus func_80077944 from the same
    // file): phase 0 only, the idle deadline always moves by 0x2328, the menu opens strictly after
    // the title deadline through a replace activation with the font sync, and the confirm handler
    // moves the deadline to the next tick only in phase 3 with the confirm flag set.
    [Fact]
    public void UpdateTitleScreenTimeoutPhaseAndStrictDeadline()
    {
        var (fe, _) = InitMenu();
        var panels = fe.Panels;
        fe.SetMenuByte(PrecinctAssaultMenus.MainMenu + 8, 1);   // gTitleTarget (D_800A3808) +8 = 1
        panels.TitleDeadline = 1000;
        panels.IdleDeadline = 5;
        panels.TitleConfirmEnabled = 0;
        const int tick = 1000;                                   // gFrameTickCounter

        panels.UpdateTitleTimeout(1, tick);
        Assert.Equal(5, panels.IdleDeadline);                    // "other phases do nothing"

        panels.UpdateTitleTimeout(0, tick);
        Assert.Equal(tick + 0x2328, panels.IdleDeadline);         // "idle deadline extended"
        Assert.Equal(PanelA, fe.ActiveMenu);                     // "deadline tick itself: still the title"
        Assert.Equal(0, (int)panels.TitleConfirmEnabled);        // "confirm still off"

        panels.TitleDeadline = 999;
        panels.UpdateTitleTimeout(0, tick);
        Assert.Equal(PrecinctAssaultMenus.MainMenu, fe.ActiveMenu); // "menu opened"
        Assert.False(fe.MenuParent.ContainsKey(PrecinctAssaultMenus.MainMenu)); // "replaces, does not push"
        Assert.Equal(1, (int)panels.TitleConfirmEnabled);         // "confirm enabled"
        Assert.Equal(1, panels.Fonts.CurrentIndex);               // "font follows the new panel"

        // func_80077944 (gUpdateTitleScreenTimeout.c:51-57).
        fe.ActiveMenu = PanelA;
        panels.TitleDeadline = 9000;
        panels.ConfirmTitle(2, tick);
        Assert.Equal(9000, panels.TitleDeadline);                // "only phase 3 confirms"
        panels.TitleConfirmEnabled = 0;
        panels.ConfirmTitle(3, tick);
        Assert.Equal(9000, panels.TitleDeadline);                // "confirm needs the flag"
        panels.TitleConfirmEnabled = 1;
        panels.IdleDeadline = 5;
        panels.ConfirmTitle(3, tick);
        Assert.Equal(tick + 1, panels.TitleDeadline);            // "deadline is the next tick"
        Assert.Equal(tick + 0x2328, panels.IdleDeadline);         // "the timeout update runs at once"
        Assert.Equal(PanelA, fe.ActiveMenu);                     // "but does not switch in the same tick"
    }
}
