using FcMainMenu;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The cooperative handoff driven through the live menu: the hub list selection has to start the
/// selected Crime War mission of D_8009B724 through the module loader of gStartModuleByName
/// (func_80024E3C) and the list body has to draw the fields of func_8007B460. Key-level checks of the
/// Linux front-end prototype; only the <see cref="PrecinctAssaultFrontEnd"/> calls behind the screen
/// machine are ported.
/// </summary>
public class CrimeWarEntryTests
{
    private const uint Up = 111, Down = 116, Right = 114, Enter = 36, Escape = 9, P2Ready = 43;

    private static string? FrontEndPath()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc == null ? null : Path.Combine(disc, "CW", "FE.MIS");
        if (path == null || !File.Exists(path))
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
            return null;
        }
        return path;
    }

    private static string Fallback(ushort id, string fallback) => fallback;

    /// <summary>
    /// Main menu -> "2 PLAYER COOPERATIVE" -> both players ready -> the non-split hub D_800A3868.
    /// gSelectCrimeWar2P (func_8007A450) runs on the main-menu accept, gHandlePlayerJoinSelection
    /// pushes D_800A3868 for a +0x5C == 0 session (gHandlePlayerJoinSelection.c:89-94).
    /// </summary>
    private static MenuFlow CooperativeHub(string frontEndPath, bool unlockAll = false, TextWriter? output = null)
    {
        var flow = new MenuFlow(frontEndPath, SceneKind.Level, output ?? TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        flow.HandleKey(Down);
        Assert.Equal(1, flow.Menu.SelectedIndex);
        // D_8009F3C0 is the unlock-all word the password and profile screens write before func_800776B8.
        if (unlockAll) flow.FrontEnd.FrontEndListFlag = 1;
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        flow.HandleKey(Enter);
        flow.HandleKey(P2Ready);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Equal(PrecinctAssaultMenus.SetupNoSplit, flow.FrontEnd.ActiveMenu);
        return flow;
    }

    /// <summary>
    /// gHandleProfileListItem.c:192-195 defers transition 1 for a non-split session instead of pushing a
    /// loadout descriptor, and the driver turns that transition into the loadout screen of the session's
    /// player count (gUpdateAndDrawFrontEndMenu.c:384-400). The module name of the record then decides the
    /// mission file: func_800833A8 returns the "CW\" prefix for every module outside D_8009C1CC
    /// (gResolveModulePrefix.c:49-63) and func_80024E3C concatenates it with the name gGameMain completed
    /// with ".mis" (gGameMain.c:150-152). Without the disc the load fails, but the path it tried is the
    /// one the C builds.
    /// </summary>
    // gUpdateAndDrawFrontEndMenu.c:384-400 pushes the deferred loadout. Its pop
    // returns to the non-split hub, not the split two-player hub.
    [Fact]
    public void DeferredCooperativeLoadoutPopsToNonSplitHub()
    {
        var flow = CooperativeHub("/nonexistent/CW/FE.MIS");
        flow.HandleKey(Enter); // open list
        flow.HandleKey(Enter); // deferred transition and push
        Assert.Equal(PrecinctAssaultMenus.Loadout2P, flow.FrontEnd.ActiveMenu);
        Assert.Equal(PrecinctAssaultMenus.SetupNoSplit, flow.FrontEnd.MenuParent[PrecinctAssaultMenus.Loadout2P]);
        flow.HandleKey(Escape);
        Assert.Equal(PrecinctAssaultMenus.SetupNoSplit, flow.FrontEnd.ActiveMenu);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
    }

    [Fact]
    public void CooperativeHubSelectionStartsTheCrimeWarMissionFile()
    {
        using var output = new StringWriter();
        var flow = CooperativeHub("/nonexistent/CW/FE.MIS", output: output);
        var pa = flow.FrontEnd;

        flow.HandleKey(Enter);                        // row 0 opens the list (func_8007B854)
        Assert.Equal(1, pa.MenuDepth[0]);
        flow.HandleKey(Enter);                        // func_8007B854 confirm of the selected row

        Assert.Equal("m2c", pa.ModuleName);
        Assert.Equal("brfm2c.wve", pa.PendingMovie);
        Assert.Equal(0, pa.DeferredTransition);       // gUpdateAndDrawFrontEndMenu.c:421 consumed it
        Assert.Equal(PrecinctAssaultMenus.Loadout2P, pa.ActiveMenu);
        Assert.Equal(2, pa.GetMenuByte(pa.ActiveMenu + 5));
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
        Assert.Contains("Movie not yet played: brfm2c.wve", output.ToString());

        // gFinalizeMissionLoadout.c:56-90: both Ready items, then gScreenState = 5 leaves the front end.
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
        flow.HandleKey(P2Ready);

        Assert.Equal(1, pa.ReturnMode);               // D_8009F45A = 1 for +0x5C == 0 (:70-75)
        Assert.Equal(0, pa.Session.Split);            // the Crime War mode word stays 0
        Assert.Equal(2, pa.Session.Players);
        Assert.Equal(Path.Combine("/nonexistent/CW", "M2C.MIS"), flow.LastLoadErrorPath);
        Assert.Null(flow.Level);
    }

    /// <summary>
    /// The same handoff with the retail disc: the selected Crime War row starts the level of the "CW"
    /// directory - not the "PA" map the Precinct Assault path starts (func_800833A8). The second
    /// selection proves the choice, not just row 0, drives the module.
    /// </summary>
    [RetailFact]
    public void CooperativeHubSelectionStartsTheSelectedCrimeWarLevel()
    {
        string frontEnd = FrontEndPath()!;

        var flow = CooperativeHub(frontEnd);
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);
        flow.HandleKey(P2Ready);

        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.NotNull(flow.Level);
        Assert.Equal("m2c", flow.FrontEnd.ModuleName);
        Assert.Equal("M2C.MIS", Path.GetFileName(flow.Level!.MissionPath));
        Assert.Equal("CW", Path.GetFileName(Path.GetDirectoryName(flow.Level.MissionPath)));
        Assert.Equal(0, flow.FrontEnd.Session.Split);
        Assert.Equal(2, flow.FrontEnd.Session.Players);
        Assert.Equal(1, flow.FrontEnd.ReturnMode);
        Assert.Null(flow.LastLoadErrorPath);

        // Row 2 of the table, m3b: the second selection has to name its own module, so this is not
        // row 0 by accident. (The m3a, ov, m1a1 and m4a1 levels of the same table do not build in the
        // port yet - LevelScene rejects their first walker actor - so the second case uses m3b.)
        var second = CooperativeHub(frontEnd, unlockAll: true);
        second.HandleKey(Enter);
        second.HandleKey(Right);
        second.HandleKey(Right);
        Assert.Equal(2, second.FrontEnd.SelectedMission);
        second.HandleKey(Enter);
        second.HandleKey(Enter);
        second.HandleKey(P2Ready);

        Assert.Equal(MenuScreen.Scene, second.Screen);
        Assert.Equal("m3b", second.FrontEnd.ModuleName);
        Assert.Equal("M3B.MIS", Path.GetFileName(second.Level!.MissionPath));
        Assert.Equal("CW", Path.GetFileName(Path.GetDirectoryName(second.Level.MissionPath)));
    }

    /// <summary>
    /// The split one-player list of D_8009B72C with a fresh progress counter: func_8007B460 draws the
    /// state marker 0x5226 on the cursor row (:161-166), the "%d" level badge from D_8009F484 for every
    /// row of a one-player split session (:196-209) and the +0x14 bar sprite of the row (:190-194).
    /// </summary>
    [Fact]
    public void SoloPrecinctAssaultListBodyDrawsTheMarkerAndLevelBadge()
    {
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);
        flow.HandleKey(Down); flow.HandleKey(Down);   // menu entry 3, gSelectPrecinctAssault1P
        Assert.Equal(3, flow.Menu.SelectedIndex);
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);                        // Ready -> hub D_800A38C8
        Assert.Equal(PrecinctAssaultMenus.Hub1P, flow.FrontEnd.ActiveMenu);
        flow.HandleKey(Enter);                        // row 0 opens the list
        Assert.Equal(1, flow.FrontEnd.MenuDepth[0]);

        Assert.Equal(new[]
        {
            "> conft id 0x5226 level 1 bar 0x36", "slim level 1 bar 0x3e", "hk level 1 bar 0x26",
            "ovmp level 1 bar 0x32",
        }, flow.Panel(Fallback)!.Entries);
    }

    /// <summary>
    /// The unlock-all override of func_80077708 sets the record state +0x1F of the five maps to 10
    /// (gSetupPrecinctAssaultMissionList.c:41-52), which switches the cursor row to the cleared marker
    /// 0xC8A (:169-181), the badge to the clamped clamp(10 + 1, 1, 10) = 10 (:196-209) and the bar to the
    /// row's +0x12 sprite (:210-212).
    /// </summary>
    [Fact]
    public void UnlockAllSoloPrecinctAssaultListBodyDrawsTheClearedMarkerAndTopBadge()
    {
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);
        flow.HandleKey(Down); flow.HandleKey(Down);
        flow.FrontEnd.FrontEndListFlag = 1;
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);

        Assert.Equal(new[]
        {
            "> conft id 0xc8a level 10 bar 0x35", "slim level 10 bar 0x3d", "hk level 10 bar 0x25",
            "ovmp level 10 bar 0x31", "joke level 10 bar 0x3b",
        }, flow.Panel(Fallback)!.Entries);
    }

    // gResumeFrontEndForReturnMode.c:65-82 invokes gRouteFrontEndModeMenu
    // after advancing the Crime War window, replacing loadout with the 2P hub.
    [RetailFact]
    public void ReturningFromCrimeWarRoutesToTheCooperativeHub()
    {
        var flow = CooperativeHub(FrontEndPath()!);
        flow.HandleKey(Enter); flow.HandleKey(Enter);
        flow.HandleKey(Enter); flow.HandleKey(P2Ready);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        flow.HandleKey(Escape);
        Assert.Equal(PrecinctAssaultMenus.SetupNoSplit, flow.FrontEnd.ActiveMenu);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Equal(new[] { 0, 0 }, flow.FrontEnd.Ready);
        Assert.Equal(0, flow.FrontEnd.GetMenuByte(0x800A386D));
        Assert.Equal(0, flow.FrontEnd.GetMenuByte(0x800A377D));
    }

    /// <summary>gResumeFrontEndForReturnMode.c:70-82 advances the Crime War progress window before routing to the hub.</summary>
    [RetailFact]
    public void LeavingTheCrimeWarMissionAdvancesTheProgressWindow()
    {
        var flow = CooperativeHub(FrontEndPath()!);
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);
        flow.HandleKey(P2Ready);
        Assert.Equal(MenuScreen.Scene, flow.Screen);

        flow.HandleKey(Escape);                       // back into the front end
        Assert.Equal(MenuScreen.Hub, flow.Screen);

        Assert.Equal(1, flow.FrontEnd.CrimeWarProgress);
        Assert.Equal(1, flow.FrontEnd.SelectedMission);
        Assert.Equal(1, flow.FrontEnd.ListMax);
        Assert.Equal(1, flow.FrontEnd.RowClear);

        // gEnterGameHubMenu.c:50-55 reruns after focus reset; the retail table
        // D_8009BD10 has enabled group-0 item 3 (Save) in the disc image.
        Assert.Equal(3, flow.HubRow);
        flow.HandleKey(Up); flow.HandleKey(Up); flow.HandleKey(Up);
        flow.HandleKey(Enter);                        // open the list in the routed hub
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Equal(new[] { "m2c bar 0x23", "> m3a bar 0x28" }, flow.Panel(Fallback)!.Entries);
    }

    /// <summary>
    /// The other side of the same guard: a Precinct Assault session leaves with D_8009F45A == 2
    /// (gFinalizeMissionLoadout.c:70-75), and func_800782EC's growth branch is the Crime War one
    /// (gResumeFrontEndForReturnMode.c:65-83), so the split list keeps its five-row window and its own
    /// counter. The mode 2 path (:84-103) is not ported, the host drives those panels itself.
    /// </summary>
    [RetailFact]
    public void LeavingAPrecinctAssaultMissionLeavesTheSplitListWindowAlone()
    {
        var flow = new MenuFlow(FrontEndPath()!, SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        flow.HandleKey(Down); flow.HandleKey(Down);
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);                        // Ready -> hub D_800A38C8
        flow.HandleKey(Enter);                        // row 0 opens the list
        flow.HandleKey(Enter);                        // confirm -> loadout D_800A3628
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
        Assert.Equal(3, flow.FrontEnd.ListMax);
        flow.HandleKey(Enter);                        // Ready -> gScreenState 5
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.Equal(2, flow.FrontEnd.ReturnMode);

        flow.HandleKey(Escape);

        Assert.Equal(0, flow.FrontEnd.PrecinctProgress);
        Assert.Equal(0, flow.FrontEnd.CrimeWarProgress);
        Assert.Equal(0, flow.FrontEnd.SelectedMission);
        Assert.Equal(3, flow.FrontEnd.ListMax);
        Assert.Equal(0, flow.FrontEnd.RowClear);
    }
}
