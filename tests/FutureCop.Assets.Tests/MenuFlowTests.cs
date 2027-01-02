using FcMainMenu;
using FutureCop.Assets;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Key-level checks of the Linux front-end prototype (tools/FcMainMenu): the same X11 keycodes the
/// window delivers drive the real FutureCop.Game menu state up to the mission start. Viewer and UI
/// checks, not parity: the screen machine is prototype code, only the PrecinctAssaultFrontEnd calls
/// behind it are ported.
/// </summary>
public class MenuFlowTests
{
    private const uint Up = 111, Down = 116, Left = 113, Right = 114, Enter = 36, Escape = 9, Q = 24,
        Backspace = 22, W = 25, E = 26, R = 27, T = 28, Y = 29, U = 30, I = 31, O = 32;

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

    /// <summary>Main menu -> Precinct Assault single player -> setup -> zone list -> loadout.</summary>
    private static void ToLoadout(MenuFlow flow, int zoneSteps = 0)
    {
        flow.HandleKey(Down); flow.HandleKey(Down);            // 0 -> 1 -> 3 (2 is disabled)
        Assert.Equal(3, flow.Menu.SelectedIndex);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        flow.HandleKey(Enter);                                 // activate the zone list
        for (int i = 0; i < zoneSteps; i++) flow.HandleKey(Right);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
    }

    private static MenuFlow NewFlow(string fe, SceneKind kind = SceneKind.Level) =>
        new MenuFlow(fe, kind, TextWriter.Null, TextWriter.Null, enableLevelMovement: true);

    // gHandlePlayerJoinSelection.c:69-99,105-121; ready items are 1 and 4 in
    // the retail two-player setup table (asm/us/main.s D_8009BB34).
    [RetailFact]
    public void CompetitiveSetupRequiresDistinctReadyInputs()
    {
        foreach (var (first, second, down, up, player) in new[]
        {
            (36u, 43u, 116u, 111u, 0), (43u, 36u, 39u, 25u, 1)
        })
        {
            var flow = NewFlow(FrontEndPath()!);
            flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Down);
            Assert.Equal(4, flow.Menu.SelectedIndex);
            flow.HandleKey(Enter);
            Assert.Equal(MenuScreen.Setup, flow.Screen);
            Assert.Equal(0x800A37D8u, flow.FrontEnd.ActiveMenu);
            Assert.Contains("P2: WASD/H", flow.Panel((_, fallback) => fallback)!.Hint);
            int pushes = flow.FrontEnd.PushedMenus.Count;
            flow.HandleKey(first); flow.HandleKey(first);
            Assert.Equal(MenuScreen.Setup, flow.Screen);
            Assert.Equal(1, flow.FrontEnd.Ready[player]);
            Assert.Equal(0, flow.FrontEnd.Ready[1 - player]);
            Assert.Equal(110, player == 0 ? flow.FrontEnd.ScaleP1 : flow.FrontEnd.ScaleP2);
            flow.HandleKey(down);
            Assert.Equal(0, flow.FrontEnd.Ready[player]);
            Assert.Equal(100, player == 0 ? flow.FrontEnd.ScaleP1 : flow.FrontEnd.ScaleP2);
            flow.HandleKey(up); flow.HandleKey(first); flow.HandleKey(second);
            Assert.Equal(MenuScreen.Hub, flow.Screen);
            Assert.Equal(PrecinctAssaultMenus.Hub2PSplit, flow.FrontEnd.ActiveMenu);
            Assert.Equal(pushes + 1, flow.FrontEnd.PushedMenus.Count);
            Assert.Equal(new[] { 0, 0 }, flow.FrontEnd.Ready);
            Assert.Equal(100, flow.FrontEnd.ScaleP1);
            Assert.Equal(100, flow.FrontEnd.ScaleP2);
        }
    }

    [RetailFact]
    public void SoloSetupStillReachesSoloHubOnOneConfirmation()
    {
        var flow = NewFlow(FrontEndPath()!);
        flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Enter); flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Equal(PrecinctAssaultMenus.Hub1P, flow.FrontEnd.ActiveMenu);
    }

    // gInitMissionSelectState.c:79-90 runs as the setup enter callback before
    // gActivateMenuPanel.c:81-85 copies its backdrop. The draw path consumes it.
    [RetailFact]
    public void SoloSetupDrawUsesTheBackdropChangedByItsEnterCallback()
    {
        var flow = NewFlow(FrontEndPath()!);
        flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        Assert.Equal(9, flow.FrontEnd.Panels.BackdropIndex);
        var panel = flow.Panel((_, fallback) => fallback)!;
        int requested = -1;
        PanelBackdropPresentation.Draw(flow, panel, null, d => { requested = d; return null; },
            (_, _, _, _) => { });
        Assert.Equal(9, requested);
    }

    // gUpdateAndDrawFrontEndMenu.c:401-404 pushes setup; gActivateMenuPanel.c:60-65
    // links the live main-menu parent and syncs setup's font before its callback.
    [RetailFact]
    public void MainMenuPushesSetupWithParentAndFont()
    {
        var flow = NewFlow(FrontEndPath()!);
        flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        Assert.Equal(PrecinctAssaultMenus.MainMenu, flow.FrontEnd.MenuParent[PrecinctAssaultMenus.PlayerSetup]);
        Assert.Equal(1, flow.FrontEnd.Panels.Fonts.CurrentIndex);
        flow.HandleKey(Escape);
        Assert.Equal(MenuScreen.Main, flow.Screen);
        Assert.Equal(PrecinctAssaultMenus.MainMenu, flow.FrontEnd.ActiveMenu);
    }

    // gHandleProfileListItem.c:184-188 pushes the loadout; gActivateMenuPanel.c:60-63
    // records the old panel as its parent and gPopMenuPanel.c:41-52 restores it.
    [RetailFact]
    public void SoloLoadoutPushAndBackRestoreTheActualHubParent()
    {
        var flow = NewFlow(FrontEndPath()!);
        ToLoadout(flow);
        Assert.Equal(PrecinctAssaultMenus.Loadout1P, flow.FrontEnd.ActiveMenu);
        Assert.True(flow.FrontEnd.MenuParent.TryGetValue(PrecinctAssaultMenus.Loadout1P, out uint parent));
        Assert.Equal(PrecinctAssaultMenus.Hub1P, parent);
        flow.HandleKey(Escape);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Equal(parent, flow.FrontEnd.ActiveMenu);
        Assert.Equal(new sbyte[] { 0, 0 }, flow.FrontEnd.MenuDepth);
    }

    // FE.MIS registers its streamed Cfnt records in archive order through
    // gLoadQueuedAssets.c:169-173. The 2P loadout selects panel font 2 on push
    // (gSetupFrontEndMenus.c:225-231, gSyncMenuFontBank.c:36-43).
    [RetailFact]
    public void CompetitiveLoadoutBindsItsRegisteredFrontEndFont()
    {
        var flow = NewFlow(FrontEndPath()!);
        flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Enter);
        flow.HandleKey(Enter); flow.HandleKey(43); // both ready
        flow.HandleKey(Enter); flow.HandleKey(Enter); // list, loadout
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
        Assert.Equal(3, flow.FrontEnd.Panels.Fonts.Count);
        Assert.Equal(2, flow.FrontEnd.Panels.Fonts.CurrentIndex);
        Assert.Same(flow.FrontEnd.Panels.Fonts.Banks[2], flow.FrontEnd.Panels.Fonts.CurrentFont);
    }

    // gActivateMenuPanel.c:81-85 and gPopMenuPanel.c:53-55 carry the
    // descriptor backdrop through real loadout navigation.
    [RetailFact]
    public void LoadoutBackdropRestoresHubBackdropOnPop()
    {
        var flow = NewFlow(FrontEndPath()!);
        ToLoadout(flow);
        Assert.Equal(2, flow.FrontEnd.Panels.BackdropIndex);
        flow.HandleKey(Escape);
        Assert.Equal(1, flow.FrontEnd.Panels.BackdropIndex);
    }

    // gSetupFrontEndMenus.c:210-217 and gActivateMenuPanel.c:60-65: the
    // options descriptor is pushed over the hub, then popped on back.
    [RetailFact]
    public void OptionsPushAndBackFollowActualParent()
    {
        var flow = NewFlow(FrontEndPath()!);
        flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Enter); flow.HandleKey(Enter);
        flow.HandleKey(Down); flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Audio, flow.Screen);
        Assert.Equal(0x800A3778u, flow.FrontEnd.ActiveMenu);
        Assert.Equal(PrecinctAssaultMenus.Hub1P, flow.FrontEnd.MenuParent[0x800A3778]);
        flow.HandleKey(Escape);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Equal(PrecinctAssaultMenus.Hub1P, flow.FrontEnd.ActiveMenu);
    }

    // gEnterGameHubMenu.c:46-50 overwrites the pushed parent with the main panel.
    [RetailFact]
    public void SoloHubReparentsToMainOnEntry()
    {
        var flow = NewFlow(FrontEndPath()!);
        flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Enter); flow.HandleKey(Enter);
        Assert.Equal(PrecinctAssaultMenus.MainMenu, flow.FrontEnd.MenuParent[PrecinctAssaultMenus.Hub1P]);
        flow.HandleKey(Escape);
        Assert.Equal(PrecinctAssaultMenus.MainMenu, flow.FrontEnd.ActiveMenu);
        Assert.Equal(MenuScreen.Main, flow.Screen);
    }

    // gActivateMenuPanel.c:67-70 clears the list's edit depth on a push.
    [RetailFact]
    public void LoadoutPushClearsListDepth()
    {
        var flow = NewFlow(FrontEndPath()!);
        flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Enter); flow.HandleKey(Enter);
        flow.HandleKey(Enter);
        Assert.Equal(1, flow.FrontEnd.MenuDepth[0]);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
        Assert.Equal(new sbyte[] { 0, 0 }, flow.FrontEnd.MenuDepth);
    }

    // gSelectCrimeWar2P.c:44-65, tests/host/leaf_hw_free_a_harness.c:965-1008 (@leaf 8007A450).
    [Fact]
    public void NonConfirmSelectorLeavesCrimeWarStateUnchanged()
    {
        var fe = new PrecinctAssaultFrontEnd
        {
            SavedCrimeWarProgress = 9, CrimeWarProgress = 8, DeferredTransition = 99, PendingMovie = "keep.wve",
        };
        fe.Session.Players = 1;
        fe.Session.Split = 1;
        fe.SetMenuByte(0x800A377D, 7);   // gAudioOptionsMenuMode
        fe.SetMenuByte(0x800A386D, 6);   // gCrimeWarHubMenuInputMode

        foreach (int selector in new[] { 0, 1, 2, 4 }) fe.SelectCrimeWar2P(selector);

        Assert.Equal(1, fe.Session.Players);
        Assert.Equal(1, fe.Session.Split);
        Assert.Equal(99, fe.DeferredTransition);
        Assert.Equal("keep.wve", fe.PendingMovie);
        Assert.Equal(9, fe.SavedCrimeWarProgress);
        Assert.Equal(8, fe.CrimeWarProgress);
        Assert.Equal(0, fe.CrimeWarRulesShown);
        Assert.Equal(7, fe.GetMenuByte(0x800A377D));
        Assert.Equal(6, fe.GetMenuByte(0x800A386D));
        Assert.Equal(0u, fe.ListTable);   // func_800776B8 did not run
    }

    // gSelectCrimeWar2P.c:57-65: players/split and the mode bytes are set, progress is cleared
    // before func_800776B8 runs, then transition 4 and the one-shot rules movie follow.
    [Fact]
    public void ConfirmSelectorDispatchesTransitionFourAndRequestsTheRulesMovieOnce()
    {
        var fe = new PrecinctAssaultFrontEnd { SavedCrimeWarProgress = 9, CrimeWarProgress = 8 };

        fe.SelectCrimeWar2P(3);

        Assert.Equal(2, fe.Session.Players);
        Assert.Equal(0, fe.Session.Split);
        Assert.Equal(0, fe.GetMenuByte(0x800A377D));
        Assert.Equal(0, fe.GetMenuByte(0x800A386D));
        Assert.Equal(0, fe.SavedCrimeWarProgress);
        Assert.Equal(0, fe.CrimeWarProgress);
        Assert.Equal(PrecinctAssaultData.CrimeWarMissionListAddress, fe.ListTable);
        Assert.Equal(8, fe.ListCount);
        Assert.Equal(0, fe.ListMode);
        Assert.Equal(0, fe.SelectedMission);
        Assert.Equal(0, fe.ListMin);
        Assert.Equal(0, fe.ListMax);
        Assert.Equal(4, fe.DeferredTransition);
        Assert.Equal(1, fe.CrimeWarRulesShown);
        Assert.Equal("cwrules.wve", fe.PendingMovie);

        // Re-entry: the latch is already set, so the pending movie is cleared, not requested again.
        fe.DeferredTransition = 11;
        fe.SelectCrimeWar2P(3);
        Assert.Equal(4, fe.DeferredTransition);
        Assert.Equal(1, fe.CrimeWarRulesShown);
        Assert.Null(fe.PendingMovie);
    }

    // D_8009F3E7 (gLayoutPointerFlagB) is a latch of its own, not D_8009F3E6 (gLayoutPointerFlagA).
    [Fact]
    public void CrimeWarRulesLatchIsSeparateFromThePrecinctAssaultBriefingLatch()
    {
        var fe = new PrecinctAssaultFrontEnd();
        fe.SelectPrecinctAssault2P(3);
        Assert.Equal(PrecinctAssaultData.MultiBrfMovieName, fe.PendingMovie);
        Assert.Equal(1, fe.BriefingShown);
        Assert.Equal(0, fe.CrimeWarRulesShown);

        fe.SelectCrimeWar2P(3);
        Assert.Equal("cwrules.wve", fe.PendingMovie);
        Assert.Equal(1, fe.CrimeWarRulesShown);
        Assert.Equal(1, fe.BriefingShown);
    }

    // gSetupCrimeWarMissionList.c:44-52 keeps the unlock-all override of the progress fields.
    [Fact]
    public void UnlockAllFlagOutranksTheCrimeWarProgressReset()
    {
        var fe = new PrecinctAssaultFrontEnd { FrontEndListFlag = 1, SavedCrimeWarProgress = 9, CrimeWarProgress = 8 };
        fe.SelectCrimeWar2P(3);
        Assert.Equal(7, fe.ListMax);
        Assert.Equal(8, fe.CrimeWarProgress);
        Assert.Equal(8, fe.SavedCrimeWarProgress);
        Assert.Equal(8, fe.ListCount);
        Assert.Equal(PrecinctAssaultData.CrimeWarMissionListAddress, fe.ListTable);
        Assert.Equal("cwrules.wve", fe.PendingMovie);
    }

    /// <summary>
    /// The enabled "2 PLAYER COOPERATIVE" row reaches the retail cooperative handoff: down once and
    /// accept in the live menu runs gSelectCrimeWar2P and gUpdateAndDrawFrontEndMenu.c:401-404.
    /// </summary>
    [RetailFact]
    public void CooperativeEntryReachesTwoPlayerCrimeWarSetupFromTheLiveMenu()
    {
        using var output = new StringWriter();
        var flow = new MenuFlow(FrontEndPath()!, SceneKind.Level, output, TextWriter.Null, enableLevelMovement: true);
        Assert.Equal("2 PLAYER COOPERATIVE", flow.Menu.Entries[1].Text);

        flow.HandleKey(Down);
        Assert.Equal(1, flow.Menu.SelectedIndex);
        flow.HandleKey(Enter);

        Assert.Equal(MenuScreen.Setup, flow.Screen);
        Assert.Equal(2, flow.FrontEnd.Session.Players);
        Assert.Equal(0, flow.FrontEnd.Session.Split);
        Assert.Equal(0, flow.FrontEnd.GetMenuByte(0x800A377D));
        Assert.Equal(0, flow.FrontEnd.GetMenuByte(0x800A386D));
        Assert.Equal(0, flow.FrontEnd.SavedCrimeWarProgress);
        Assert.Equal(0, flow.FrontEnd.CrimeWarProgress);
        Assert.Equal(PrecinctAssaultData.CrimeWarMissionListAddress, flow.FrontEnd.ListTable);
        Assert.Equal(8, flow.FrontEnd.ListCount);
        Assert.Equal(0, flow.FrontEnd.ListMode);
        Assert.Equal(0, flow.FrontEnd.ListMax);
        Assert.Equal(PrecinctAssaultMenus.PlayerSetup2P, flow.FrontEnd.ActiveMenu);
        Assert.Equal(2, flow.FrontEnd.GetMenuByte(PrecinctAssaultMenus.PlayerSetup2P + 5));
        Assert.Equal(0, flow.FrontEnd.DeferredTransition);
        Assert.Contains("cwrules.wve", output.ToString());
    }

    private static MenuFlow StartTwoPlayerMission(bool crimeWar, int row, string expectedModule, StringWriter err)
    {
        var flow = new MenuFlow(FrontEndPath()!, SceneKind.Level, TextWriter.Null, err, enableLevelMovement: true);
        if (crimeWar)
        {
            flow.HandleKey(Down);
            flow.FrontEnd.FrontEndListFlag = 1;
        }
        else
        {
            flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Down);
        }
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);
        flow.HandleKey(43);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        flow.HandleKey(Enter);
        for (int i = 0; i < row; i++) flow.HandleKey(Right);
        Assert.Equal(row, flow.FrontEnd.SelectedMission);
        flow.HandleKey(Enter);
        Assert.Equal(expectedModule, flow.FrontEnd.ModuleName);
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
        flow.HandleKey(Enter); flow.HandleKey(43);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        return flow;
    }

    // Shipped Crime War rows with nonnegative spawn headings exercised through the real menu,
    // preserving WALK form (state +0xAD/+0x2FD = 0), clip 0, headings and one split frame.
    [RetailFact]
    public void CooperativeShippedMissionsWithSupportedSpawnsReachBothPlayers()
    {
        (int Row, string Name, int P1Id, short P1Heading, int P2Id, short P2Heading)[] cases =
        {
            (0, "m2c", 11, 3072, 432, 3072),
            (2, "m3b", 18, 2048, 211, 2048),
            (5, "un", 2, 1536, 53, 1536),
            (6, "lax1", 28, 0, 154, 0),
        };
        foreach (var (row, name, p1Id, p1Heading, p2Id, p2Heading) in cases)
        {
            using var err = new StringWriter();
            var flow = StartTwoPlayerMission(crimeWar: true, row, name, err);
            var level = flow.Level!;
            Assert.NotNull(level.Walker);
            Assert.NotNull(level.SecondPlayer);
            Assert.Equal(name + ".MIS", Path.GetFileName(level.MissionPath), ignoreCase: true);
            Assert.Equal("CW", Path.GetFileName(Path.GetDirectoryName(level.MissionPath)));
            Assert.Equal(2, flow.FrontEnd.Session.Players);
            Assert.Equal(0, flow.FrontEnd.Session.Split);
            Assert.Null(flow.LastLoadErrorPath);
            Assert.Equal("", err.ToString());

            var mis = new MisFile(level.MissionPath);
            AssertPlayerSlotInitialState(level, mis, 0, level.Actor, level.Walker!, p1Id, p1Heading, hover: false);
            AssertPlayerSlotInitialState(level, mis, 1, level.SecondActor!, level.SecondPlayer!, p2Id, p2Heading, hover: false);
            Assert.Equal(level.Walker!.Track.Frame, level.Parts[0].Frame);
            Assert.Equal(0x03, level.Parts[0].Mask);
            Assert.Equal(level.Walker.CompanionTrack.Frame, level.Parts[1].Frame);
            Assert.Equal(0x05, level.Parts[1].Mask);

            flow.Advance(0.033);
            Assert.False(level.FormChanged);
            Assert.False(level.SecondFormChanged);
            Assert.Equal(0, level.Walker.Form);
            Assert.Equal(0, level.Walker.Request);
            Assert.Equal(0, level.Walker.Progress);
            Assert.Equal(0, level.SecondPlayer.Form);
            Assert.Equal(0, level.SecondPlayer.Request);
            Assert.Equal(0, level.SecondPlayer.Progress);
        }
    }

    // Negative-heading start: shipped Crime War negative-heading rows (M3A, OV, M1A1, M4A1) and Precinct Assault
    // 2P HK.MIS start both players through the production menu path with retail hover initialization
    // (gResetActorAndPlaceView.c:209-219, gResetCompoundEntityAnimation.c:127-142, gInitPlayerUnit.c).
    [RetailFact]
    public void NegativeHeadingShippedMissionsStartBothPlayersInRetailHoverState()
    {
        (bool CrimeWar, int Row, string Name, int P1Id, short P1Heading, int P2Id, short P2Heading)[] cases =
        {
            (true, 1, "m3a", 18, -4096, 346, -4096),
            (true, 3, "ov", 19, -1024, 52, -1024),
            (true, 4, "m1a1", 1, -3072, 303, -3072),
            // gInitPlayerUnit.c:176-189 uses the signed preference before the first free slot:
            // M4A1 record 288 requests slot 1, and record 1 requests slot 0.
            (true, 7, "m4a1", 1, -2048, 288, -2048),
            (false, 2, "hk", 12, -3072, 16, -1024),
        };
        var frame = new byte[640 * 480 * 4];
        foreach (var (crimeWar, row, name, p1Id, p1Heading, p2Id, p2Heading) in cases)
        {
            using var err = new StringWriter();
            var flow = StartTwoPlayerMission(crimeWar, row, name, err);
            var level = flow.Level!;
            Assert.NotNull(level.Walker);
            Assert.NotNull(level.SecondPlayer);
            Assert.NotNull(level.PlayerUnit);
            Assert.NotNull(level.SecondPlayerUnit);
            Assert.Equal(name + ".MIS", Path.GetFileName(level.MissionPath), ignoreCase: true);
            Assert.Equal(crimeWar ? "CW" : "PA", Path.GetFileName(Path.GetDirectoryName(level.MissionPath)));
            Assert.Equal(2, flow.FrontEnd.Session.Players);
            Assert.Equal(crimeWar ? 0 : 1, flow.FrontEnd.Session.Split);
            Assert.Null(flow.LastLoadErrorPath);
            Assert.Equal("", err.ToString());

            var mis = new MisFile(level.MissionPath);
            var p1 = level.Walker!;
            var p2 = level.SecondPlayer!;
            AssertPlayerSlotInitialState(level, mis, 0, level.Actor, p1, p1Id, p1Heading, hover: true);
            AssertPlayerSlotInitialState(level, mis, 1, level.SecondActor!, p2, p2Id, p2Heading, hover: true);
            Assert.Equal(p1.Track.Frame, level.Parts[0].Frame);
            Assert.Equal(0x05, level.Parts[0].Mask);
            Assert.Equal(p1.CompanionTrack.Frame, level.Parts[1].Frame);
            Assert.Equal(0x0B, level.Parts[1].Mask);

            flow.Advance(0.033);
            Assert.False(level.FormChanged);
            Assert.False(level.SecondFormChanged);
            foreach (var body in new[] { p1, p2 })
            {
                Assert.Equal(1, body.Form);
                Assert.Equal(1, body.Request);
                Assert.Equal(PlayerForm.FullProgress, body.Progress);
                Assert.Equal(0x1000, body.LiftHeight);
                Assert.Equal(0xD, body.Track.ClipIndex);
                Assert.Equal(1, body.CompanionTrack.ClipIndex);
                int ground = LevelGround.Height(level.Map, body.X, body.Y + 0xCCC, body.Z, out _);
                Assert.Equal(ground + 0x1000, body.Y);
            }
            flow.RenderScene(frame, 2);
            Assert.True(level.MechFaces > 0);
        }

        // gRespawnPlayerEntity.c:146-176 + gResetCompoundEntityAnimation.c:127-142: respawning a
        // negative-heading slot restores hover form, negated heading, clips 0xD/1 and 0x10000.
        using (var err = new StringWriter())
        {
            var flow = StartTwoPlayerMission(crimeWar: false, row: 2, expectedModule: "hk", err);
            var level = flow.Level!;
            foreach (var (body, unit, expectedAngle) in new[]
            {
                (level.Walker!, level.PlayerUnit!, (ushort)3072),
                (level.SecondPlayer!, level.SecondPlayerUnit!, (ushort)1024),
            })
            {
                body.Form = 0;
                body.Request = 0;
                body.Progress = 0;
                body.LiftHeight = 0;
                body.Angle = 123;
                MechAnimation.Play(body.Track, 0, 1, 0);
                MechAnimation.Play(body.CompanionTrack, 0, 1, 0);
                // A death position away from the checkpoint: gRespawnPlayerEntity.c:138 copies the
                // checkpoint into the matrix translation before the reset of :177.
                var checkpoint = (unit.WorldX, unit.WorldY, unit.WorldZ);
                body.X += 0x4000;
                body.Z -= 0x4000;
                unit.Respawn();
                Assert.Equal(checkpoint, (body.X, body.Y, body.Z));
                Assert.Equal(IdentityWallTestCorners(body, checkpoint.WorldX, checkpoint.WorldY, checkpoint.WorldZ),
                    body.FootprintWorld);
                Assert.Equal(expectedAngle, body.Angle);
                Assert.Equal(1, body.Form);
                Assert.Equal(1, body.Request);
                Assert.Equal(PlayerForm.FullProgress, body.Progress);
                Assert.Equal(0x1000, body.LiftHeight);
                Assert.Equal(0xD, body.Track.ClipIndex);
                Assert.Equal(1, body.CompanionTrack.ClipIndex);
                Assert.Equal((short)20, body.Footprint[1]);
            }
        }
    }

    private static void AssertPlayerSlotInitialState(
        LevelScene level, MisFile mis, int slotIndex, PlayerActor actor, MechBody body,
        int expectedActorId, short expectedSignedHeading, bool hover)
    {
        var discActor = mis.PlayerActors[slotIndex];
        Assert.Equal(expectedActorId, discActor.Id);
        Assert.Equal(expectedActorId, actor.Id);
        var spawn = discActor.Spawn!.Value;
        Assert.Equal(expectedSignedHeading, spawn.Heading);

        ushort expectedAngle = (ushort)((hover ? -expectedSignedHeading : expectedSignedHeading) & 0xFFF);
        Assert.Equal(expectedAngle, body.Angle);
        Assert.Equal(MechMath.SinCos(expectedAngle), (body.AxisX, body.AxisZ));
        Assert.Equal((sbyte)(hover ? 1 : 0), body.Form);
        Assert.Equal((byte)(hover ? 1 : 0), body.Request);
        Assert.Equal(0, body.Lock);
        Assert.Equal(hover ? PlayerForm.FullProgress : 0, body.Progress);
        Assert.Equal((short)(hover ? 0x1000 : 0), body.LiftHeight);

        int expectedMainClip = hover ? 0xD : 0;
        int expectedCompClip = hover ? 1 : 0;
        Assert.Equal(expectedMainClip, body.Track.ClipIndex);
        Assert.Equal(expectedMainClip, body.Track.Index);
        Assert.Equal(body.Track.Clips![expectedMainClip].Start, body.Track.Frame);
        Assert.Equal(body.Track.Frame, body.InstanceFrame);
        Assert.Equal(expectedCompClip, body.CompanionTrack.ClipIndex);
        Assert.Equal(expectedCompClip, body.CompanionTrack.Index);
        Assert.Equal(body.CompanionTrack.Clips![expectedCompClip].Start, body.CompanionTrack.Frame);

        int rank = spawn.GroundSelector switch { 0 => -1, 1 => -2, _ => spawn.GroundSelector - 2 };
        int placementGround = LevelGround.PlacementHeight(level.Map, spawn.X, spawn.Z, rank)!.Value;
        Assert.Equal((spawn.X, placementGround + 0x200, spawn.Z), (body.X, body.Y, body.Z));
        Assert.Equal((short)(hover ? 20 : 174), body.Footprint[1]);
        Assert.Equal((short)(hover ? 115 : 319), body.BoundsHigh);
        Assert.Equal((short)(hover ? 115 : 269), body.BoundsLow);
        // gInitEntityBase.c:143 binds the instance with gIdentityMatrix (gBindModelInstanceWithMatrix.c
        // :55-64) and nothing rotates entity + 0x2C before the reset (gInitPlayerUnit.c:172-250), so
        // func_800518A8:129-130 stores the wall-test corners unrotated at the spawn position whatever
        // the heading is.
        Assert.Equal(new[] { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 }, body.Basis);
        Assert.Equal(IdentityWallTestCorners(body, body.X, body.Y, body.Z), body.FootprintWorld);
    }

    /// <summary>
    /// func_80010750 + func_80010234 for the identity rotation: the GTE rows are the 0x10000 diagonal
    /// &gt;&gt; 4 with the y row negated, TR = position &gt;&gt; 4 with y negated, and each 32-bit result
    /// is shifted left by 4 with y negated again (gGteLoadMatrix.c, gGteTransformVerticesWide.c).
    /// </summary>
    private static int[] IdentityWallTestCorners(MechBody body, int x, int y, int z)
    {
        var corners = new int[12];
        for (int i = 0; i < 4; i++)
        {
            int vx = body.Footprint[i * 3], vy = body.Footprint[i * 3 + 1], vz = body.Footprint[i * 3 + 2];
            corners[i * 3] = ((x >> 4) + vx) << 4;
            corners[i * 3 + 1] = -((((-y) >> 4) - vy) << 4);
            corners[i * 3 + 2] = ((z >> 4) + vz) << 4;
        }
        return corners;
    }

    // The normal movie-report write occurs after the selector and before the transition switch in
    // MenuFlow.HandleKey. Observe the production handoff at that boundary, not after consumption.
    private sealed class HandoffWriter : StringWriter
    {
        public Action? OnMovie;
        public override void WriteLine(string? value)
        {
            if (value == "Movie not yet played: cwrules.wve") OnMovie?.Invoke();
            base.WriteLine(value);
        }
    }

    // gSelectCrimeWar2P.c:44-66 resets both descriptor bytes and progress before list setup;
    // gSetupCrimeWarMissionList.c:39-53 overwrites both progress bytes if unlock-all is set.
    // gUpdateAndDrawFrontEndMenu.c:374-383,401-404 plays the movie before dispatching transition 4.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CooperativeLiveHandoffObservesTransitionResetsAndListOrdering(bool unlockAll)
    {
        using var output = new HandoffWriter();
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, output, TextWriter.Null);
        var fe = flow.FrontEnd;
        flow.HandleKey(Down);
        Assert.Equal(1, flow.Menu.SelectedIndex);
        fe.SetMenuByte(0x800A377D, 7);
        fe.SetMenuByte(0x800A386D, 6);
        fe.CrimeWarProgress = 9;
        fe.SavedCrimeWarProgress = 9;
        fe.FrontEndListFlag = unlockAll ? (byte)1 : (byte)0;
        int observations = 0;
        output.OnMovie = () =>
        {
            observations++;
            Assert.Equal(MenuScreen.Main, flow.Screen);
            Assert.Equal(4, fe.DeferredTransition);
            Assert.Equal(0, fe.GetMenuByte(0x800A377D));
            Assert.Equal(0, fe.GetMenuByte(0x800A386D));
            Assert.Equal(PrecinctAssaultData.CrimeWarMissionListAddress, fe.ListTable);
            Assert.Equal(8, fe.ListCount);
            // When enabled, list setup's 8 must survive the selector's earlier zero stores.
            Assert.Equal(unlockAll ? 8 : 0, fe.CrimeWarProgress);
            Assert.Equal(unlockAll ? 8 : 0, fe.SavedCrimeWarProgress);
            Assert.Equal(unlockAll ? 7 : 0, fe.ListMax);
        };
        flow.HandleKey(Enter);
        Assert.Equal(1, observations);
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        Assert.Equal(PrecinctAssaultMenus.PlayerSetup2P, fe.ActiveMenu);
        Assert.Equal(0, fe.DeferredTransition);
    }

    [RetailFact]
    public void CooperativeReEntryDoesNotRequestTheRulesMovieAgain()
    {
        using var output = new StringWriter();
        var flow = new MenuFlow(FrontEndPath()!, SceneKind.Level, output, TextWriter.Null, enableLevelMovement: true);
        flow.HandleKey(Down); flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        flow.HandleKey(Escape);
        Assert.Equal(MenuScreen.Main, flow.Screen);

        flow.HandleKey(Enter);

        Assert.Equal(MenuScreen.Setup, flow.Screen);
        Assert.Equal(1, flow.FrontEnd.CrimeWarRulesShown);
        Assert.Null(flow.FrontEnd.PendingMovie);
        Assert.Equal(2, flow.FrontEnd.Session.Players);
        Assert.Equal(PrecinctAssaultData.CrimeWarMissionListAddress, flow.FrontEnd.ListTable);
        Assert.Equal(1, output.ToString().Split("cwrules.wve").Length - 1);
    }

    /// <summary>
    /// Main menu -> 2 PLAYER COOPERATIVE -> both players ready -> the Crime War hub D_800A3868
    /// (gHandlePlayerJoinSelection.c:89-94): a non-split session pushes D_800A3868 itself, not the
    /// Precinct Assault two-player hub D_800A3898. Needs no archive, so the panel checks below run in
    /// an asset-free checkout as well.
    /// </summary>
    private static MenuFlow CooperativeHub(bool unlockAll = false)
    {
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);
        flow.HandleKey(Down);
        Assert.Equal(1, flow.Menu.SelectedIndex);
        // D_8009F3C0 is the unlock-all word the password and profile paths write before they call
        // func_800776B8; the host raises it here because those two screens are not ported.
        if (unlockAll) flow.FrontEnd.FrontEndListFlag = 1;
        flow.HandleKey(Enter);                                 // gSelectCrimeWar2P(3)
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        flow.HandleKey(Enter);                                 // P1 ready, item 1 of D_800A37D8
        flow.HandleKey(43);                                    // P2 ready, item 4 of D_800A37D8
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Equal(PrecinctAssaultMenus.SetupNoSplit, flow.FrontEnd.ActiveMenu);
        return flow;
    }

    /// <summary>
    /// The list body beside the hub board is the active list table over the retail window, not the
    /// Precinct Assault table: func_8007B460 walks i = D_8009F881 .. (D_8009F882 - D_8009F881 + 1) - 1
    /// over D_8009F884 and reads D_8009B4E4[D_8009F884[i]] (gDrawProfileSlotList.c:131-138,217), which
    /// gSelectCrimeWar2P bound to the eight-entry Crime War table D_8009B724 through func_800776B8
    /// (gSetupCrimeWarMissionList.c:41-52). A fresh session has one open entry (D_8009F882 = 0), so the
    /// window is row 0 of that table - record 9, "m2c" - and not the five Precinct Assault names.
    /// </summary>
    [Fact]
    public void CooperativeHubBodyIsTheCrimeWarListOverItsProgressWindow()
    {
        var flow = CooperativeHub();
        Assert.Equal(PrecinctAssaultData.CrimeWarMissionListAddress, flow.FrontEnd.ListTable);
        Assert.Equal(0, flow.FrontEnd.ListMin);
        Assert.Equal(0, flow.FrontEnd.ListMax);
        flow.HandleKey(Enter);                                 // row 0 opens the list (func_8007B854)
        Assert.Equal(1, flow.FrontEnd.MenuDepth[0]);

        var hub = flow.Panel(Fallback)!;
        // Row 0 is the cursor row, and a Crime War session draws no state marker and no badge
        // (gDrawProfileSlotList.c:164,169,196 need D_8009FA94 +0x5C == 1); its bar uses the record's
        // +0x14 sprite while the row is above the progress counter (:190-194).
        Assert.Equal(new[] { "> m2c bar 0x24" }, hub.Entries);
        Assert.Equal(0, hub.Selected);
    }

    /// <summary>
    /// The same window with the unlock-all override of func_800776B8 (gSetupCrimeWarMissionList.c:44-45):
    /// D_8009F882 = 7 opens all eight rows of D_8009B724 in table order, and the cursor of
    /// func_8007B854 (gHandleProfileListItem.c:234-235) moves the highlight inside that window.
    /// </summary>
    [Fact]
    public void UnlockAllOverrideListsEveryCrimeWarEntryInTableOrder()
    {
        var flow = CooperativeHub(unlockAll: true);
        Assert.Equal(7, flow.FrontEnd.ListMax);
        flow.HandleKey(Enter);

        var hub = flow.Panel(Fallback)!;
        Assert.Equal(new[] { "> m2c id 0xc8a bar 0x23", "m3a bar 0x27", "m3b bar 0x39", "ov bar 0x31",
            "m1a1 bar 0x2b", "un bar 0x37", "lax1 bar 0x33", "m4a1 bar 0x2f" }, hub.Entries);

        flow.HandleKey(Right);
        Assert.Equal(1, flow.FrontEnd.SelectedMission);
        hub = flow.Panel(Fallback)!;
        Assert.Equal(new[] { "m2c bar 0x23", "> m3a id 0xc8a bar 0x27", "m3b bar 0x39", "ov bar 0x31",
            "m1a1 bar 0x2b", "un bar 0x37", "lax1 bar 0x33", "m4a1 bar 0x2f" }, hub.Entries);
        Assert.Equal(1, hub.Selected);
    }

    /// <summary>
    /// The Crime War hub keeps the six command rows of its own table D_8009BD10
    /// (gSetupFrontEndMenus.c:180), whose text ids are the six of the one-player table D_8009BE28; the
    /// four-row table D_8009BDB8 belongs to the split hub D_800A3898 alone (gSetupFrontEndMenus.c:188).
    /// Row 1 still carries the audio descriptor D_800A3778 at +0x08 (D_8009BD34).
    /// </summary>
    [Fact]
    public void CooperativeHubKeepsTheSixCrimeWarCommandRows()
    {
        var flow = CooperativeHub();

        var hub = flow.Panel(Fallback)!;
        Assert.Equal("Select Zone", hub.Heading);
        Assert.Equal(new[] { "> Select Zone", "Options", "How To", "Save", "Password", "End" }, hub.Entries);
        Assert.Equal(0, hub.Selected);
        Assert.Equal("ENTER: ACTIVATE MAP   ESC: BACK", hub.Hint);

        flow.HandleKey(Down);
        Assert.Equal(1, flow.HubRow);
        Assert.Equal("Options", flow.Panel(Fallback)!.Heading);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Audio, flow.Screen);
    }

    /// <summary>
    /// The other side of the same keying: the split two-player Precinct Assault hub D_800A3898 is the
    /// only descriptor registered with four rows (gSetupFrontEndMenus.c:188, table D_8009BDB8), so it
    /// keeps dropping the save and password rows.
    /// </summary>
    [Fact]
    public void SplitPrecinctAssaultHubKeepsTheFourCommandRows()
    {
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);
        flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Down);
        Assert.Equal(4, flow.Menu.SelectedIndex);
        flow.HandleKey(Enter);                                 // gSelectPrecinctAssault2P(3)
        flow.HandleKey(Enter);                                 // P1 ready
        flow.HandleKey(43);                                    // P2 ready
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Equal(2, flow.FrontEnd.Session.Players);
        Assert.Equal(1, flow.FrontEnd.Session.Split);
        Assert.Equal(PrecinctAssaultMenus.Hub2PSplit, flow.FrontEnd.ActiveMenu);

        Assert.Equal(new[] { "> Select Zone", "Options", "How To", "End" }, flow.Panel(Fallback)!.Entries);
    }

    // gFinalizeMissionLoadout.c:60-90,92-110; gHandleProfileListItem.c:184-188.
    [ConftFact]
    public void CompetitiveLoadoutWaitsForBothPlayersAndCommitsOnce()
    {
        foreach (var (first, second, down, up, player) in new[]
        {
            (36u, 43u, 116u, 111u, 0), (43u, 36u, 39u, 25u, 1)
        })
        {
            var flow = NewFlow(FrontEndPath()!);
            flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Enter);
            flow.HandleKey(Enter); flow.HandleKey(43);
            Assert.Equal(MenuScreen.Hub, flow.Screen);
            Assert.Equal(PrecinctAssaultMenus.Hub2PSplit, flow.FrontEnd.ActiveMenu);
            flow.HandleKey(Enter); flow.HandleKey(Enter);
            Assert.Equal(MenuScreen.Loadout, flow.Screen);
            Assert.Equal("conft", flow.FrontEnd.ModuleName);
            Assert.Equal(PrecinctAssaultMenus.Loadout2P, flow.FrontEnd.ActiveMenu);
            int starts = 0;
            flow.SceneEntered += () => starts++;
            // Distinct selections are made through each player's real menu controls.
            for (int p = 0; p < 2; p++)
            {
                for (int col = 0; col < 3; col++)
                {
                    uint downKey = p == 0 ? 116u : 39u;
                    uint rightKey = p == 0 ? 114u : 40u;
                    int shifts = p == 0 ? 1 : 3;
                    flow.HandleKey(downKey);
                    for (int n = 0; n < shifts; n++) flow.HandleKey(rightKey);
                }
                uint upKey = p == 0 ? 111u : 25u;
                flow.HandleKey(upKey); flow.HandleKey(upKey); flow.HandleKey(upKey);
            }
            var before = flow.FrontEnd.Session.Loadout.ToArray();
            var expected = new int[6];
            for (int p = 0; p < 2; p++)
                for (int col = 0; col < 3; col++)
                {
                    var table = flow.FrontEnd.LoadoutTable[col];
                    int selection = flow.FrontEnd.LoadoutSelection[col, p];
                    int clamped = (byte)selection > table.Max ? table.Min : selection;
                    expected[p * 3 + col] = PrecinctAssaultData.LoadoutRowValue(table.Items, clamped);
                }
            Assert.NotEqual(before, expected);
            Assert.Contains("P2: WASD/H", flow.Panel((_, fallback) => fallback)!.Hint);
            flow.HandleKey(first);
            Assert.Equal(MenuScreen.Loadout, flow.Screen);
            flow.HandleKey(first);
            Assert.Equal(MenuScreen.Loadout, flow.Screen);
            Assert.Null(flow.Level);
            Assert.Equal(before, flow.FrontEnd.Session.Loadout);
            Assert.Equal(0, flow.FrontEnd.ReturnMode);
            Assert.Equal(1, flow.FrontEnd.Ready[player]);
            Assert.Equal(110, player == 0 ? flow.FrontEnd.LoadoutScaleP1 : flow.FrontEnd.LoadoutScaleP2);
            // An unready opponent moving away must not cancel the first player's approval.
            flow.HandleKey(player == 0 ? 39u : 116u);
            Assert.Equal(1, flow.FrontEnd.Ready[player]);
            Assert.Equal(0, flow.FrontEnd.Ready[1 - player]);
            Assert.Equal(110, player == 0 ? flow.FrontEnd.LoadoutScaleP1 : flow.FrontEnd.LoadoutScaleP2);
            flow.HandleKey(player == 0 ? 25u : 111u);
            flow.HandleKey(down);
            Assert.Equal(0, flow.FrontEnd.Ready[player]);
            Assert.Equal(0, flow.FrontEnd.Ready[1 - player]);
            Assert.Equal(100, player == 0 ? flow.FrontEnd.LoadoutScaleP1 : flow.FrontEnd.LoadoutScaleP2);
            flow.HandleKey(up); flow.HandleKey(first); flow.HandleKey(second);
            Assert.Equal(MenuScreen.Scene, flow.Screen);
            Assert.NotNull(flow.Level);
            Assert.Equal(1, starts);
            Assert.Equal(2, flow.FrontEnd.ReturnMode);
            Assert.Equal(expected, flow.FrontEnd.Session.Loadout);
        }
    }

    /// <summary>
    /// docs/todo/12-menue-standardpfad.md: <c>Program.cs:8-9</c> handed the working-directory-relative
    /// default <c>build/disc/files/CW/FE.MIS</c> to <c>MenuFlow</c> and <c>MenuAudio</c>, while the
    /// labels already walked up from the program directory. The launcher now asks MenuArchive for the
    /// path (Program.cs:11). Start from a directory without an archive and pass the program directory
    /// below it on the same layout as the retail disc: the resolved path must be the disc archive.
    /// Open gap: with no archive anywhere the launcher still only writes "Menu text unavailable" to
    /// stderr (MenuLabels.Load) and starts; there is no warning screen yet, that is
    /// docs/todo/15-fehlende-dateien-melden.md.
    /// </summary>
    [RetailFact]
    public void SceneAndAudioResolveTheArchiveFromTheProgramDirectoryNotTheWorkingDirectory()
    {
        string sourceArchive = FrontEndPath()!;
        string root = Path.Combine(Path.GetTempPath(), "fc-menu-default-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Layout only. The disc is created whether this is green or red, so that a failure comes
            // from the resolution and not from a missing file.
            string project = Path.Combine(root, "project");
            string program = Path.Combine(project, "tools", "FcMainMenu", "bin", "Debug", "net10.0");
            string launch = Path.Combine(root, "elsewhere");
            string disc = Path.Combine(project, "build", "disc", "files");
            Directory.CreateDirectory(program);
            Directory.CreateDirectory(launch);
            Directory.CreateDirectory(Path.Combine(disc, "CW"));
            string archive = Path.Combine(disc, "CW", "FE.MIS");
            File.Copy(sourceArchive, archive);

            // The working directory the launcher may start in. It resolves to
            // <launch>/build/disc/files/CW/FE.MIS when the archive path stays relative to it, which
            // without the program-directory search is exactly what scene and audio used to read.
            string oldDefault = Path.GetFullPath(MenuArchive.DefaultPath, launch);
            Assert.False(File.Exists(oldDefault));
            Assert.NotEqual(archive, oldDefault);

            string resolved = MenuArchive.Resolve(null, program, workingDirectory: launch)!;

            Assert.Equal(archive, resolved);

            // The level itself is not copied: this covers the archive handover, not the mission load.
            // Same path MenuLabels returns, so scene, labels and audio read one archive.
            var labels = MenuLabels.Load(null, program, TextWriter.Null, workingDirectory: launch);
            Assert.Equal(archive, labels.ArchivePath);
            Assert.Equal(labels.ArchivePath, resolved);
            // Available for the scene's consumers: the menu sounds and music both decode from it.
            Assert.Contains((byte)0x48, SoundBank.FromMisFile(resolved).HighTable.Keys);
            Assert.NotEmpty(MenuMusic.Decode(File.ReadAllBytes(resolved)));
            // And MenuFlow's mission directory comes from that archive's PA sibling, not the cwd.
            // (The mission itself is not copied, so the load fails; the path is what this asserts.)
            var flow = NewFlow(resolved);
            ToLoadout(flow);
            flow.HandleKey(Enter);
            Assert.Equal(Path.Combine(disc, "PA", "CONFT.MIS"), flow.LastLoadErrorPath ?? flow.Level?.MissionPath);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Note on coverage limits: this case would also pass without passing <c>workingDirectory</c>,
    /// because <c>MenuArchive.FindInstalled</c> walks up from <c>programDirectory</c> and resolves
    /// the same archive via that fallback. The launcher wiring itself (<c>Program.cs:8-13</c>) needs
    /// a display and is not covered by tests; <see cref="SceneAndAudioResolveTheArchiveFromTheProgramDirectoryNotTheWorkingDirectory"/>
    /// covers the resolution it calls.
    /// </summary>
    [RetailFact]
    public void DefaultArchiveFromForeignDirectoryDrivesLabelsAudioAndScene()
    {
        string sourceArchive = FrontEndPath()!;
        string root = Path.Combine(Path.GetTempPath(), "fc-menu-launch-" + Guid.NewGuid().ToString("N"));
        try
        {
            string program = Path.Combine(root, "tools", "FcMainMenu", "bin");
            string launch = Path.Combine(root, "elsewhere");
            string disc = Path.Combine(root, "build", "disc", "files");
            Directory.CreateDirectory(program);
            Directory.CreateDirectory(launch);
            Directory.CreateDirectory(Path.Combine(disc, "CW"));
            Directory.CreateDirectory(Path.Combine(disc, "PA"));
            string archive = Path.Combine(disc, "CW", "FE.MIS");
            string mission = Path.Combine(disc, "PA", "CONFT.MIS");
            string sourceMission = Path.Combine(LevelTerrainTests.FindDisc()!, "PA", "CONFT.MIS");
            File.Copy(sourceArchive, archive);
            File.Copy(sourceMission, mission);

            using var errors = new StringWriter();
            var labels = MenuLabels.Load(null, program, errors, workingDirectory: launch);

            Assert.Equal(archive, labels.ArchivePath);
            Assert.Null(labels.UnavailablePath);
            Assert.Equal("", errors.ToString());
            // Retail looks up the selected loadout text by id (8007D7CC.c:211-212) and
            // plays 0x48 on menu confirmation (80078DD0.c:235-238). Use the retail data.
            Assert.NotEqual("fallback", labels.Lookup(0x2710, "fallback"));
            Assert.Contains((byte)0x48, SoundBank.FromMisFile(labels.ArchivePath).HighTable.Keys);
            Assert.NotEmpty(MenuMusic.Decode(File.ReadAllBytes(labels.ArchivePath)));

            var flow = NewFlow(labels.ArchivePath);
            ToLoadout(flow);
            flow.HandleKey(Enter);
            Assert.Equal(MenuScreen.Scene, flow.Screen);
            Assert.Equal(mission, flow.Level?.MissionPath);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Finding 5 regression: passing an explicit mission path such as <c>PA/CONFT.MIS</c> must not
    /// make scene/audio select <c>PA/CONFT.MIS</c> on mere file existence while labels validate and
    /// fall through to <c>CW/FE.MIS</c>. Tests both <see cref="MenuArchive.Resolve"/> and the actual
    /// launcher handoff (<see cref="MenuArchive.PrepareLaunch"/>) used by <c>tools/FcMainMenu/Program.cs</c>.
    /// </summary>
    [RetailFact]
    public void LauncherHandoffWithExplicitMissionPathSharesValidatedFrontEndArchive()
    {
        string sourceArchive = FrontEndPath()!;
        string sourceMission = Path.Combine(LevelTerrainTests.FindDisc()!, "PA", "CONFT.MIS");
        string root = Path.Combine(Path.GetTempPath(), "fc-menu-explicit-mission-" + Guid.NewGuid().ToString("N"));
        try
        {
            string program = Path.Combine(root, "tools", "FcMainMenu", "bin", "Debug", "net10.0");
            string launchDir = Path.Combine(root, "elsewhere");
            string disc = Path.Combine(root, "build", "disc", "files");
            Directory.CreateDirectory(program);
            Directory.CreateDirectory(launchDir);
            Directory.CreateDirectory(Path.Combine(disc, "CW"));
            Directory.CreateDirectory(Path.Combine(disc, "PA"));
            string archive = Path.Combine(disc, "CW", "FE.MIS");
            string mission = Path.Combine(disc, "PA", "CONFT.MIS");
            File.Copy(sourceArchive, archive);
            File.Copy(sourceMission, mission);

            // Explicit PA/CONFT.MIS exists on disk, so existence-only Resolve used to pick it.
            Assert.Equal(archive, MenuArchive.Resolve(mission, program, workingDirectory: launchDir));

            using var output = new StringWriter();
            using var errors = new StringWriter();
            var launch = MenuArchive.PrepareLaunch(mission, sceneKindEnv: null, program, output, errors, workingDirectory: launchDir);

            Assert.Equal(archive, launch.Labels.ArchivePath);
            Assert.Equal(archive, launch.AudioArchivePath);
            Assert.Null(launch.Labels.UnavailablePath);
            Assert.Equal("", errors.ToString());
            Assert.NotEqual("fallback", launch.Labels.Lookup(0x2710, "fallback"));
            Assert.Contains((byte)0x48, SoundBank.FromMisFile(launch.AudioArchivePath!).HighTable.Keys);
            Assert.NotEmpty(MenuMusic.Decode(File.ReadAllBytes(launch.AudioArchivePath!)));

            ToLoadout(launch.Flow);
            launch.Flow.HandleKey(Enter);
            Assert.Equal(MenuScreen.Scene, launch.Flow.Screen);
            Assert.Equal(mission, launch.Flow.Level?.MissionPath);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Finding 5 regression: launcher handoff skips an explicit mission in a foreign directory or a
    /// corrupt local <c>FE.MIS</c> in favour of the validated installed <c>CW/FE.MIS</c> for labels,
    /// scene, and audio alike; when no valid archive exists anywhere, warnings and the unavailable
    /// notice are preserved and audio is disabled.
    /// </summary>
    [RetailFact]
    public void LauncherHandoffSkipsCorruptAndForeignArchivesAndPreservesMissingWarnings()
    {
        string sourceArchive = FrontEndPath()!;
        string sourceMission = Path.Combine(LevelTerrainTests.FindDisc()!, "PA", "CONFT.MIS");
        string root = Path.Combine(Path.GetTempPath(), "fc-menu-handoff-fallbacks-" + Guid.NewGuid().ToString("N"));
        try
        {
            string program = Path.Combine(root, "project", "tools", "FcMainMenu", "bin");
            string launchDir = Path.Combine(root, "elsewhere");
            string disc = Path.Combine(root, "project", "build", "disc", "files");
            Directory.CreateDirectory(program);
            Directory.CreateDirectory(launchDir);
            Directory.CreateDirectory(Path.Combine(disc, "CW"));
            Directory.CreateDirectory(Path.Combine(disc, "PA"));
            string installedArchive = Path.Combine(disc, "CW", "FE.MIS");
            string installedMission = Path.Combine(disc, "PA", "CONFT.MIS");
            File.Copy(sourceArchive, installedArchive);
            File.Copy(sourceMission, installedMission);

            // 1) Explicit CONFT.MIS in a foreign directory with no sibling CW/FE.MIS -> falls through to installed FE.MIS.
            string foreignMission = Path.Combine(launchDir, "CONFT.MIS");
            File.Copy(sourceMission, foreignMission);
            using (var errors = new StringWriter())
            {
                var launch = MenuArchive.PrepareLaunch(foreignMission, null, program, TextWriter.Null, errors, workingDirectory: launchDir);
                Assert.Equal(installedArchive, launch.Labels.ArchivePath);
                Assert.Equal(installedArchive, launch.AudioArchivePath);
                Assert.Null(launch.Labels.UnavailablePath);
                Assert.Equal("", errors.ToString());
                ToLoadout(launch.Flow);
                launch.Flow.HandleKey(Enter);
                Assert.Equal(MenuScreen.Scene, launch.Flow.Screen);
                Assert.Equal(installedMission, launch.Flow.Level?.MissionPath);
            }

            // 2) Corrupt local FE.MIS at cwd default -> skipped in favour of installed FE.MIS.
            string corruptLocal = Path.Combine(launchDir, "build", "disc", "files", "CW", "FE.MIS");
            Directory.CreateDirectory(Path.GetDirectoryName(corruptLocal)!);
            File.WriteAllText(corruptLocal, "corrupt archive");
            Assert.Equal(installedArchive, MenuArchive.Resolve(null, program, workingDirectory: launchDir));
            using (var errors = new StringWriter())
            {
                var launch = MenuArchive.PrepareLaunch(null, null, program, TextWriter.Null, errors, workingDirectory: launchDir);
                Assert.Equal(installedArchive, launch.Labels.ArchivePath);
                Assert.Equal(installedArchive, launch.AudioArchivePath);
                Assert.Null(launch.Labels.UnavailablePath);
                Assert.Equal("", errors.ToString());
            }

            // 3) No valid archive anywhere -> preserves stderr warning and UnavailablePath notice, disables audio.
            string emptyProgram = Directory.CreateDirectory(Path.Combine(root, "isolated", "bin")).FullName;
            string emptyLaunch = Directory.CreateDirectory(Path.Combine(root, "isolated", "cwd")).FullName;
            Assert.Null(MenuArchive.Resolve(null, emptyProgram, workingDirectory: emptyLaunch));
            using (var errors = new StringWriter())
            {
                var launch = MenuArchive.PrepareLaunch(null, null, emptyProgram, TextWriter.Null, errors, workingDirectory: emptyLaunch);
                Assert.StartsWith("Menu text unavailable: ", errors.ToString());
                Assert.NotNull(launch.Labels.UnavailablePath);
                Assert.Null(launch.AudioArchivePath);
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [RetailFact]
    public void SceneStartConfirmIsIssuedAfterLevelLoading()
    {
        // Accept triggers sound 0x48 (80078DD0.c:235-238); keep it after synchronous loading.
        var flow = NewFlow(FrontEndPath()!);
        ToLoadout(flow);
        var events = new List<string>();
        flow.SceneEntered += () => events.Add("scene");
        flow.SceneStartSoundTriggered += id => events.Add($"sound:{id:X2}");
        flow.HandleKey(Enter);
        Assert.Equal(new[] { "scene", "sound:48" }, events);
    }

    [RetailFact]
    public void MenuConfirmRetainsItsSampleWhenSceneChanges()
    {
        // Accept plays 0x48 before the front end changes screens (80078DD0.c:235-238).
        var flow = NewFlow(FrontEndPath()!);
        ToLoadout(flow);
        var menu = new SoundMixer(SoundBank.FromMisFile(FrontEndPath()!), MenuMusic.SampleRate);
        SoundMixer? level = null;
        flow.SceneEntered += () => level = new SoundMixer(SoundBank.FromMisFile(flow.Level!.MissionPath));
        flow.SceneStartSoundTriggered += id => Assert.True(level!.PlayTransferredHigh(id, menu));
        flow.HandleKey(Enter);
        Assert.NotNull(level);
        short[] audio = new short[2048];
        level!.MixInto(audio);
        Assert.Contains(audio, value => value != 0);
    }

    [Fact]
    public void AcceptingTheLoadoutOpensTheFirstZoneAsLevelScene()
    {
        string? fe = FrontEndPath();
        if (fe == null) return;
        var flow = NewFlow(fe);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.Equal(5, flow.FrontEnd.ScreenState);
        Assert.NotNull(flow.Level);
        Assert.Null(flow.Preview);
        Assert.Equal("CONFT.MIS", Path.GetFileName(flow.Level!.MissionPath));
        Assert.Equal("PA", Path.GetFileName(Path.GetDirectoryName(flow.Level.MissionPath)));
    }

    [Fact]
    public void TheZoneChosenInTheListIsTheLevelThatStarts()
    {
        string? fe = FrontEndPath();
        if (fe == null) return;
        var flow = NewFlow(fe);
        ToLoadout(flow, zoneSteps: 1);
        Assert.Equal(1, flow.FrontEnd.SelectedMission);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        string expected = PrecinctAssaultData.MissionRecords[PrecinctAssaultData.PrecinctAssaultMissionList[1]].Name;
        Assert.Equal(expected.ToUpperInvariant() + ".MIS", Path.GetFileName(flow.Level!.MissionPath));
        Assert.Equal(flow.FrontEnd.ModuleName.ToUpperInvariant() + ".MIS", Path.GetFileName(flow.Level.MissionPath));
    }

    [RetailFact]
    public void SpaceMakesTheWalkerJumpAndReleaseLetsItLand()
    {
        var flow = NewFlow(FrontEndPath()!);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        var level = flow.Level!;
        for (int i = 0; i < 30; i++) flow.Advance(0.033);
        int ground = level.MechWorld.Y;
        int peak = ground;

        const uint space = 65;
        flow.HandleKey(space);
        for (int i = 0; i < 8; i++)
        {
            flow.Advance(0.033);
            peak = Math.Max(peak, level.MechWorld.Y);
        }
        flow.HandleKeyRelease(space);
        for (int i = 0; i < 90; i++)
        {
            flow.Advance(0.033);
            peak = Math.Max(peak, level.MechWorld.Y);
        }

        Assert.True(peak > ground + 0x1000, $"jump peak {peak}, ground {ground}");
        var (x, y, z) = level.MechWorld;
        Assert.Equal(LevelGround.Height(level.Map, x, y + 0x0CCC, z, out _), y);
    }

    [Fact]
    public void TheStartedLevelRendersTerrainAndTheWalker()
    {
        string? fe = FrontEndPath();
        if (fe == null) return;
        var flow = NewFlow(fe);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        var frame = new byte[640 * 480 * 4];
        flow.RenderScene(frame, 2);
        Assert.True(flow.Level!.TilePackets > 100, $"{flow.Level.TilePackets} terrain packets");
        Assert.True(flow.Level.MechFaces > 0, "walker not drawn");
        int lit = 0;
        for (int i = 0; i < frame.Length; i += 4) if (frame[i] != 0 || frame[i + 1] != 0 || frame[i + 2] != 0) lit++;
        Assert.True(lit > 640 * 480 * 9 / 10, $"only {lit} lit pixels in the window frame");
    }

    [RetailFact]
    public void RemoteOkMustBeReleasedAfterStartingBeforeItCanJump()
    {
        var flow = NewFlow(FrontEndPath()!);
        ToLoadout(flow);
        long now = 0;
        var tv = new TvLevelControl(flow, () => now, frequency: 1000);
        void Tick() { now += 33; Assert.True(tv.Tick()); }

        Assert.Equal(TvKeyAction.Present, tv.Key(TvKeyState.Down, "Return", 0));
        var level = flow.Level!;
        for (int i = 0; i < 30; i++)
        {
            Assert.Equal(TvKeyAction.None, tv.Key(TvKeyState.Down, "Return", 0));
            Tick();
            var (x, y, z) = level.MechWorld;
            Assert.True(y <= LevelGround.Height(level.Map, x, y + 0x0CCC, z, out _) + 0x200);
        }

        tv.Key(TvKeyState.Up, "Return", 0);
        int ground = level.MechWorld.Y;
        int peak = ground;
        // The NUI aliases for OK must behave alike on a fresh press and its release.
        tv.Key(TvKeyState.Down, "XF86Select", 0);
        for (int i = 0; i < 8; i++)
        {
            Tick();
            peak = Math.Max(peak, level.MechWorld.Y);
        }
        tv.Key(TvKeyState.Up, "XF86Select", 0);
        for (int i = 0; i < 90; i++)
        {
            Tick();
            peak = Math.Max(peak, level.MechWorld.Y);
        }
        Assert.True(peak > ground + 0x1000, $"jump peak {peak}, ground {ground}");
    }

    [RetailFact]
    public void LinuxConfirmKeyMustBeReleasedAfterStartingBeforeItCanJump()
    {
        foreach (uint confirmKey in new[] { Enter, 65u })
        {
            var flow = NewFlow(FrontEndPath()!);
            ToLoadout(flow);
            flow.HandleKey(confirmKey);
            var level = flow.Level!;
            for (int i = 0; i < 30; i++)
            {
                flow.HandleKey(confirmKey);
                flow.Advance(0.033);
                var (x, y, z) = level.MechWorld;
                Assert.True(y <= LevelGround.Height(level.Map, x, y + 0x0CCC, z, out _) + 0x200);
            }

            flow.HandleKeyRelease(confirmKey);
            int ground = level.MechWorld.Y;
            int peak = ground;
            flow.HandleKey(confirmKey);
            for (int i = 0; i < 8; i++)
            {
                flow.Advance(0.033);
                peak = Math.Max(peak, level.MechWorld.Y);
            }
            flow.HandleKeyRelease(confirmKey);
            for (int i = 0; i < 90; i++)
            {
                flow.Advance(0.033);
                peak = Math.Max(peak, level.MechWorld.Y);
            }

            Assert.True(peak > ground + 0x1000, $"jump peak {peak}, ground {ground}");
            var (fx, fy, fz) = level.MechWorld;
            Assert.Equal(LevelGround.Height(level.Map, fx, fy + 0x0CCC, fz, out _), fy);
        }
    }

    [RetailFact]
    public void RunningWithSpaceTriggersRunningJumpAndMovesForward()
    {
        var flow = NewFlow(FrontEndPath()!);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        var level = flow.Level!;
        for (int i = 0; i < 5; i++) flow.Advance(0.033);

        flow.HandleKey(Up);
        for (int i = 0; i < 30; i++) flow.Advance(0.033);
        var (beforeX, _, beforeZ) = level.MechWorld;
        int ground = level.MechWorld.Y;
        int peak = ground;

        const uint space = 65;
        flow.HandleKey(space);
        for (int i = 0; i < 8; i++)
        {
            flow.Advance(0.033);
            peak = Math.Max(peak, level.MechWorld.Y);
        }
        flow.HandleKeyRelease(space);
        for (int i = 0; i < 15; i++)
        {
            flow.Advance(0.033);
            peak = Math.Max(peak, level.MechWorld.Y);
        }
        flow.HandleKeyRelease(Up);
        for (int i = 0; i < 75; i++)
        {
            flow.Advance(0.033);
            peak = Math.Max(peak, level.MechWorld.Y);
        }

        Assert.True(peak > ground + 0x1000, $"running jump peak {peak}, ground {ground}");
        var (x, y, z) = level.MechWorld;
        Assert.True(Math.Abs(x - beforeX) + Math.Abs(z - beforeZ) > 0x1000, "running jump must advance horizontally");
        Assert.Equal(LevelGround.Height(level.Map, x, y + 0x0CCC, z, out _), y);
    }

    [Fact]
    public void HoldingForwardMovesStartedLevelAndCameraOverTerrain()
    {
        string? fe = FrontEndPath();
        if (fe == null) return;
        var flow = NewFlow(fe);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        var level = flow.Level!;
        flow.RenderScene(new byte[640 * 480 * 4], 2);
        var before = level.MechWorld;
        var eye = level.Eye;
        flow.HandleKey(Up);
        for (int i = 0; i < 120; i++) flow.Advance(1.0 / 60);
        flow.RenderScene(new byte[640 * 480 * 4], 2);
        Assert.NotEqual((before.X, before.Z), (level.MechWorld.X, level.MechWorld.Z));
        Assert.NotEqual(eye, level.Eye);
        Assert.True(level.MechFaces > 0 && level.TilePackets > 0);
        var (x, y, z) = level.MechWorld;
        Assert.Equal(LevelGround.Height(level.Map, x, y + 0x0CCC, z, out _), y);
    }

    [Fact]
    public void ReleasingForwardLetsTheWalkerComeToRest()
    {
        string? fe = FrontEndPath();
        if (fe == null) return;
        var flow = NewFlow(fe);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        var level = flow.Level!;
        var start = level.MechWorld;
        flow.HandleKey(Up);
        for (int i = 0; i < 60; i++) flow.Advance(1.0 / 60);
        Assert.NotEqual((start.X, start.Z), (level.MechWorld.X, level.MechWorld.Z));
        flow.HandleKeyRelease(Up);
        for (int i = 0; i < 120; i++) flow.Advance(1.0 / 60);
        var stopped = level.MechWorld;
        for (int i = 0; i < 60; i++) flow.Advance(1.0 / 60);
        Assert.Equal(stopped, level.MechWorld);
    }

    /// <summary>
    /// D_8009FAA4 (gFrameTime) is a monotonically growing s32 clock in retail (8002703C.c:15,71),
    /// and the radar marker blink gates on bits 0x180 of it (8005A9C4.c:125). Advancing the scene
    /// must therefore carry <see cref="MenuFlow.Globals"/>.FrameTime past the byte range so the
    /// 0x100 blink phase is reachable; an 8-bit counter would wrap at 0xFF and never see it.
    /// </summary>
    [RetailFact]
    public void SceneAdvancingGrowsTheFrameClockIntoBothRadarBlinkPhases()
    {
        var flow = NewFlow(FrontEndPath()!);
        ToLoadout(flow);
        flow.HandleKey(Enter);

        // Advance adds min(seconds * RetailClock.TicksPerSecond, 0x3C) ticks per call - nine at
        // 0.033 s - so the clock crosses 0xFF within a few dozen calls.
        int mask = 0;
        for (int i = 0; i < 60; i++)
        {
            flow.Advance(0.033);
            if (flow.Globals.FrameTime >= 0x100)
                mask |= flow.Globals.FrameTime & 0x180;
        }
        Assert.True(flow.Globals.FrameTime >= 0x100,
            $"frame clock stopped at {flow.Globals.FrameTime}, never passed 0xFF");
        Assert.True(mask is 0x100 or 0x180,
            $"radar blink mask after the clock passed the byte range: {mask:X3}");
    }

    [ConftFact]
    public void RadarMapStaysOpenWithoutFreezingASplitSession()
    {
        VerifyRadarMapPause(split: 1, pauses: false);
    }

    [ConftFact]
    public void RadarMapFreezesAnUnsplitSessionUntilTheNextButtonEdge()
    {
        VerifyRadarMapPause(split: 0, pauses: true);
    }

    private static void VerifyRadarMapPause(int split, bool pauses)
    {
        var flow = NewFlow(FrontEndPath()!);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        flow.FrontEnd.Session.Split = split;
        int clock = flow.Globals.FrameTime;

        flow.Advance(1.0 / 60, PadButtons.Start, AnalogPad.Digital);
        Assert.True(flow.BuildHud().RadarFrame!.ShowMap);
        if (pauses) Assert.Equal(clock, flow.Globals.FrameTime);
        else Assert.True(flow.Globals.FrameTime > clock);

        flow.Advance(1.0 / 60, PadButtons.Start, AnalogPad.Digital);
        Assert.True(flow.BuildHud().RadarFrame!.ShowMap);
        flow.Advance(1.0 / 60);
        Assert.True(flow.BuildHud().RadarFrame!.ShowMap);
        clock = flow.Globals.FrameTime;
        flow.Advance(1.0 / 60, PadButtons.Start, AnalogPad.Digital);
        Assert.False(flow.BuildHud().RadarFrame!.ShowMap);
        Assert.True(flow.Globals.FrameTime > clock);
    }

    [Fact]
    public void WalkerStartsAtTheFirstRetailPlayerActor()
    {
        string? fe = FrontEndPath();
        if (fe == null) return;
        var flow = NewFlow(fe);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        var level = flow.Level!;
        Assert.Equal(12, level.Actor.Id);
        Assert.Equal((0x8E000, 0xB46F6), (level.MechWorld.X, level.MechWorld.Z));
    }

    [Fact]
    public void RetailBoundsStartAfterThe3DbbPayloadHeader()
    {
        string? fe = FrontEndPath();
        if (fe == null) return;
        var mis = new MisFile(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(fe))!, "PA", "CONFT.MIS"));
        var model = PlayerForm.ModelOf(mis.PlayerActors.First(), mis.Models, 0);
        Assert.Equal(new short[] { 0, 189, 16, 132, 189, 164, 283, 211 }, model.FrameBounds[0]);
    }

    [Fact]
    public void SpawnBuildsTheWalkFootprintFromTheRestFrame()
    {
        string? fe = FrontEndPath();
        if (fe == null) return;
        var flow = NewFlow(fe);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        var level = flow.Level!;
        var mis = new MisFile(level.MissionPath);
        var model = PlayerForm.ModelOf(level.Actor, mis.Models, 0);
        var body = MechSpawn.CreateWalker(level.Actor, model, level.Map);
        Assert.Equal(model.AnimationClips[0].Start, body.Track.Frame);
        Assert.Equal(new short[] { -132, 174, 180, 132, 174, 180, 132, 174, -148, -132, 174, -148 },
            body.Footprint);
        Assert.Equal(LevelGround.PlacementHeight(level.Map, body.X, body.Z, -1) + 0x200, body.Y);
    }

    [Fact]
    public void EscapeLeavesTheLevelBackToTheHub()
    {
        string? fe = FrontEndPath();
        if (fe == null) return;
        var flow = NewFlow(fe);
        int left = 0, entered = 0;
        flow.SceneEntered += () => entered++;
        flow.SceneLeft += () => left++;
        ToLoadout(flow);
        flow.HandleKey(Enter);
        Assert.Equal(1, entered);
        flow.HandleKey(Escape);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Equal(0, flow.FrontEnd.ScreenState);
        Assert.Null(flow.Level);
        Assert.Equal(1, left);
    }

    [Fact]
    public void ArrowAndAcceptKeysInTheLevelDoNotTouchTheMenu()
    {
        string? fe = FrontEndPath();
        if (fe == null) return;
        var flow = NewFlow(fe);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        var level = flow.Level;
        foreach (uint key in new[] { Up, Down, Left, Right, Enter }) flow.HandleKey(key);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.Same(level, flow.Level);
    }

    [Fact]
    public void WireframeOptionKeepsTheOldMechPreview()
    {
        string? fe = FrontEndPath();
        if (fe == null) return;
        var flow = NewFlow(fe, SceneKind.Wireframe);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.NotNull(flow.Preview);
        Assert.Null(flow.Level);
        var frame = new byte[640 * 480 * 4];
        flow.RenderScene(frame, 2);
        Assert.Contains(frame, b => b != 0);
    }

    [Fact]
    public void MissingMissionFileKeepsTheLoadoutAndReportsTheError()
    {
        // No retail data needed: the front-end text falls back, the PA directory does not exist.
        string root = Path.Combine(Path.GetTempPath(), "fc-menuflow-" + Guid.NewGuid().ToString("N"));
        var err = new StringWriter();
        var flow = new MenuFlow(Path.Combine(root, "CW", "FE.MIS"), SceneKind.Level, TextWriter.Null, err);
        int entered = 0;
        flow.SceneEntered += () => entered++;
        ToLoadout(flow);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
        Assert.Equal(0, flow.FrontEnd.ScreenState);
        Assert.Null(flow.Level);
        Assert.Equal(0, entered);
        Assert.Contains($"Cannot load mission {Path.Combine(root, "PA", "CONFT.MIS")}", err.ToString());
    }

    [Fact]
    public void QuitAndBackFromTheMainMenuEndTheProgram()
    {
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);
        flow.HandleKey(Q);
        Assert.Equal(MenuScreen.Quit, flow.Screen);
        flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);
        flow.HandleKey(Escape);
        Assert.Equal(MenuScreen.Quit, flow.Screen);
    }

    [Fact]
    public void QTypesIntoTheNameInsteadOfQuitting()
    {
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);
        flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Enter);
        flow.HandleKey(Down);                                  // name row
        flow.HandleKey(Enter);                                 // open the retail edit session
        flow.HandleKey(Q);                                     // types into the session, not quit
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        Assert.Equal(1, flow.FrontEnd.MenuDepth[0]);
        flow.HandleKey(Enter);                                 // commit the session
        Assert.Equal("Play 1Q", flow.PlayerName);
    }

    // gHandleNameEntryGrid.c:94-105 (8007ABBC) encodes into and decodes from eight glyph cells
    // (gEncodeNameToGlyphs.c:34-52, gDecodeGlyphsToName.c:34-46) with the 64-entry table of
    // gInitNameEntryAlphabet.c:34-35, so a ninth name character has no cell.
    [Fact]
    public void SetupNameRowHoldsEightRetailGlyphs()
    {
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);
        flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        flow.HandleKey(Down);                                  // name row
        flow.HandleKey(Enter);                                 // open the edit session
        for (int i = 0; i < NameEntryGlyphs.CellCount; i++) flow.HandleKey(Backspace);
        flow.HandleKey(Enter);                                 // commit the cleared cells
        Assert.Equal(" ", flow.PlayerName);   // gDecodeGlyphsToName.c:43-45: a blank name is one space

        flow.HandleKey(Enter);                                 // reopen: encodes the blank name
        foreach (uint key in new[] { Q, W, E, R, T, Y, U, I, O }) flow.HandleKey(key);
        flow.HandleKey(Enter);                                 // commit
        Assert.Equal("QWERTYUI", flow.PlayerName);
        Assert.Contains("Name: QWERTYUI", flow.Panel((_, fallback) => fallback)!.Entries);

        flow.HandleKey(Enter);                                 // reopen
        flow.HandleKey(Backspace);
        flow.HandleKey(O);
        flow.HandleKey(Enter);                                 // commit
        Assert.Equal("QWERTYUO", flow.PlayerName);

        flow.HandleKey(Up);                                    // Ready row, then the name row again
        flow.HandleKey(Down);
        Assert.Equal("QWERTYUO", flow.PlayerName);
        Assert.Contains("Name: QWERTYUO", flow.Panel((_, fallback) => fallback)!.Entries);

        flow.HandleKey(Up); flow.HandleKey(Enter);             // zone list
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        flow.HandleKey(Escape);                                // hub reparents to main
        Assert.Equal(MenuScreen.Main, flow.Screen);
        flow.HandleKey(Enter);                                 // enter setup again
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        flow.HandleKey(Down);
        Assert.Equal("QWERTYUO", flow.PlayerName);
    }

    [Fact]
    public void LevelFrameIsScaledIntoTheWindowAsBgrx()
    {
        // 2 x 2 RGB source: red, green / blue, white.
        byte[] rgb = { 255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 255 };
        var dst = new byte[4 * 4 * 4];
        FrameBlit.RgbToBgrx(rgb, 2, 2, dst, 2);
        byte[] Px(int x, int y) => dst.Skip((y * 4 + x) * 4).Take(4).ToArray();
        Assert.Equal(new byte[] { 0, 0, 255, 0 }, Px(0, 0));
        Assert.Equal(new byte[] { 0, 0, 255, 0 }, Px(1, 1));
        Assert.Equal(new byte[] { 0, 255, 0, 0 }, Px(2, 0));
        Assert.Equal(new byte[] { 0, 255, 0, 0 }, Px(3, 1));
        Assert.Equal(new byte[] { 255, 0, 0, 0 }, Px(0, 2));
        Assert.Equal(new byte[] { 255, 255, 255, 0 }, Px(3, 3));
        Assert.Throws<ArgumentException>(() => FrameBlit.RgbToBgrx(rgb, 2, 2, new byte[63], 2));
    }

    [Fact]
    public void ExplicitMissionDirectoryIsWhereTheLevelIsLoaded()
    {
        // TV layout: FE.MIS and the maps share one flat assets directory tree (assets/FE.MIS, assets/PA).
        string? fe = FrontEndPath();
        if (fe == null) return;
        string pa = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(fe))!, "PA");
        var flow = new MenuFlow("/nonexistent/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null, pa);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.Equal(Path.Combine(pa, "CONFT.MIS"), flow.Level!.MissionPath);
    }

    [Theory]
    [InlineData("Up", 111, 111u)]
    [InlineData("Down", 116, 116u)]
    [InlineData("Left", 113, 113u)]
    [InlineData("Right", 114, 114u)]
    [InlineData("Return", 36, 36u)]
    [InlineData("Up", 0, 111u)]
    [InlineData("Down", 0, 116u)]
    [InlineData("Left", 0, 113u)]
    [InlineData("Right", 0, 114u)]
    [InlineData("Return", 0, 36u)]
    [InlineData("Escape", 0, 9u)]
    [InlineData("XF86Select", 0, 36u)]
    [InlineData("XF86Back", 166, 9u)]
    [InlineData("Escape", 9, 9u)]
    [InlineData("", 166, 9u)]
    [InlineData("a", 38, 38u)]
    public void TvRemoteKeysMapToTheMenuKeycodes(string name, int code, uint expected) =>
        Assert.Equal(expected, MenuFlow.KeyFromTizen(name, code));

    [Fact]
    public void TvBackKeyLeavesTheLevel()
    {
        string? fe = FrontEndPath();
        if (fe == null) return;
        var flow = NewFlow(fe);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        flow.HandleKey(MenuFlow.KeyFromTizen("XF86Back", 166));
        Assert.Equal(MenuScreen.Hub, flow.Screen);
    }

    private static string Fallback(ushort id, string fallback) => fallback;

    [Fact]
    public void PanelsDescribeSetupZoneListAndLoadout()
    {
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);
        Assert.Null(flow.Panel(Fallback));                     // main menu has its own presentation
        flow.HandleKey(Down); flow.HandleKey(Down); flow.HandleKey(Enter);
        var setup = flow.Panel(Fallback)!;
        Assert.Equal("Precinct Assault", setup.Heading);
        // No archive at this path, so boot kept the executable default D_8009F474 "Play 1"
        // (gSetupTitleScreenPlayerNames.c:57; asm/us/main.s:167457-167465).
        Assert.Equal(new[] { "Ready", "Name: Play 1", "Skill: Normal" }, setup.Entries);
        Assert.Equal(0, setup.Selected);
        flow.HandleKey(Enter);
        var hub = flow.Panel(Fallback)!;
        Assert.Equal("Select Zone", hub.Heading);
        // The hub's command rows (D_8009BE28); Enter on row 0 activates the zone list below.
        Assert.Equal(new[] { "> Select Zone", "Options", "How To", "Save", "Password", "End" }, hub.Entries);
        Assert.Equal("ENTER: ACTIVATE MAP   ESC: BACK", hub.Hint);
        flow.HandleKey(Enter);
        hub = flow.Panel(Fallback)!;
        Assert.Equal(flow.FrontEnd.ListCount, hub.Entries.Count);
        Assert.Equal("ARROWS: CHANGE ZONE   ENTER: ACCEPT   ESC: BACK", hub.Hint);
        flow.HandleKey(Right);
        hub = flow.Panel(Fallback)!;
        Assert.StartsWith("> ", hub.Entries[1]);
        Assert.Equal(1, hub.Selected);
        flow.HandleKey(Enter);
        var loadout = flow.Panel(Fallback)!;
        Assert.Equal("Weapons", loadout.Heading);
        Assert.Equal(5, loadout.Entries.Count);
        Assert.Equal("Play 1", loadout.Entries[0]);   // gDrawLoadoutScreen.c:108 draws the name table
        Assert.Equal("Ready", loadout.Entries[1]);
        Assert.All(loadout.Entries.Skip(2), e => Assert.StartsWith("Weapon: ", e));
        Assert.Equal("ARROWS: SELECT / CHANGE   ENTER: START   ESC: BACK", loadout.Hint);
    }

    [Fact]
    public void LoadoutPanelUsesTheRetailWeaponNames()
    {
        string? fe = FrontEndPath();
        if (fe == null) return;
        var text = FrontEndText.FromMisFile(fe);
        var flow = NewFlow(fe);
        ToLoadout(flow);
        var loadout = flow.Panel((id, fb) => (text.Lookup(id) ?? fb).Replace('\n', ' '))!;
        // Boot resolved text id 0xC8 to "Player 1" (gSetupTitleScreenPlayerNames.c:53-55), which
        // gDrawLoadoutScreen.c:108 draws above the rows.
        Assert.Equal(new[] { "Player 1", "Ready", "Gun: Powered Mini-Gun", "Heavy: Hellfire2000 Missile", "Special: Mortar Launcher" }, loadout.Entries);
    }

    /// <summary>
    /// The loadout row record of func_8007D7CC carries the entry's name in the half-word at +4, and
    /// the weapon definition id the slot fires in the half-word at +2 (func_8007DD08:42-43 walks the
    /// table with a 6-byte stride). Reading the name from +2 produced no label at all, so the panel
    /// fell back to "Unknown" - the bug this pins.
    /// </summary>
    [Fact]
    public void LoadoutRowsResolveEverySlotNameFromTheTextTable()
    {
        string? fe = FrontEndPath();
        if (fe == null) return;
        var text = FrontEndText.FromMisFile(fe);

        // Text ids the retail table points at, straight out of the 6-byte rows (PrecinctAssaultData).
        var expected = new (ushort Caption, ushort NameId, string Name)[]
        {
            (0x271a, 0x2774, "Powered Mini-Gun"),
            (0x2724, 0x277E, "Hellfire2000 Missile"),
            (0x272e, 0x279c, "Mortar Launcher"),
        };
        foreach (var (_, nameId, name) in expected)
            Assert.Equal(name, text.Lookup(nameId)?.Replace('\n', ' '));

        var flow = NewFlow(fe);
        ToLoadout(flow);
        var loadout = flow.Panel((id, fb) => (text.Lookup(id) ?? fb).Replace('\n', ' '))!;
        Assert.DoesNotContain(loadout.Entries, e => e.Contains("Unknown", StringComparison.Ordinal));
        foreach (var (caption, _, name) in expected)
            Assert.Contains(loadout.Entries, e => e.StartsWith(caption switch
            {
                0x271a => "Gun: ",
                0x2724 => "Heavy: ",
                _ => "Special: ",
            }, StringComparison.Ordinal) && e.EndsWith(name, StringComparison.Ordinal));
    }

    [Fact]
    public void SceneKindComesFromTheEnvironmentValue()
    {
        Assert.Equal(SceneKind.Level, MenuFlow.SceneKindFrom(null));
        Assert.Equal(SceneKind.Level, MenuFlow.SceneKindFrom("level"));
        Assert.Equal(SceneKind.Wireframe, MenuFlow.SceneKindFrom("wireframe"));
        Assert.Equal(SceneKind.Wireframe, MenuFlow.SceneKindFrom("WIREFRAME"));
    }

    [Fact]
    public void SelectingMissingSecondLevelSlimKeepsLoadoutAndReportsError()
    {
        string root = Path.Combine(Path.GetTempPath(), "fc-menuflow-slim-" + Guid.NewGuid().ToString("N"));
        var err = new StringWriter();
        var flow = new MenuFlow(Path.Combine(root, "CW", "FE.MIS"), SceneKind.Level, TextWriter.Null, err);
        int entered = 0;
        flow.SceneEntered += () => entered++;
        ToLoadout(flow, zoneSteps: 1);
        Assert.Equal("slim", flow.FrontEnd.ModuleName);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Loadout, flow.Screen);
        Assert.Equal(0, flow.FrontEnd.ScreenState);
        Assert.Null(flow.Level);
        Assert.Equal(0, entered);
        Assert.Equal("Cannot load SLIM.MIS.", flow.LastLoadError);
        string missingMission = Path.Combine(root, "PA", "SLIM.MIS");
        Assert.Equal(missingMission, flow.LastLoadErrorPath);
        Assert.Contains($"Cannot load mission {missingMission}", err.ToString());

        flow.HandleKey(Escape);
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Null(flow.LastLoadError);
    }

    private static bool RequireRetailFile(string path)
    {
        if (File.Exists(path)) return true;
        Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
        return false;
    }

    [Fact]
    public void MissingSecondLevelAfterFirstLevelKeepsLoadoutAndAllowsReturningToFirstLevel()
    {
        string? fe = FrontEndPath();
        if (fe == null) return;
        string disc = Path.GetDirectoryName(Path.GetDirectoryName(fe)!)!;
        string conft = Path.Combine(disc, "PA", "CONFT.MIS");
        if (!RequireRetailFile(conft)) return;

        string root = Path.Combine(Path.GetTempPath(), "fc-menuflow-noslim-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "CW"));
        Directory.CreateDirectory(Path.Combine(root, "PA"));
        try
        {
            File.Copy(fe, Path.Combine(root, "CW", "FE.MIS"));
            File.Copy(conft, Path.Combine(root, "PA", "CONFT.MIS"));

            var err = new StringWriter();
            var flow = new MenuFlow(Path.Combine(root, "CW", "FE.MIS"), SceneKind.Level, TextWriter.Null, err, enableLevelMovement: true);
            ToLoadout(flow);
            flow.HandleKey(Enter);
            Assert.Equal(MenuScreen.Scene, flow.Screen);
            Assert.Equal("CONFT.MIS", Path.GetFileName(flow.Level!.MissionPath));

            flow.HandleKey(Escape); // hub via mode router
            flow.HandleKey(Enter);  // arm list after activation clears depth
            flow.HandleKey(Right);  // SLIM
            flow.HandleKey(Enter);  // Loadout
            Assert.Equal("slim", flow.FrontEnd.ModuleName);
            flow.HandleKey(Enter);  // Attempt SLIM.MIS (missing)

            Assert.Equal(MenuScreen.Loadout, flow.Screen);
            Assert.Equal(0, flow.FrontEnd.ScreenState);
            Assert.Null(flow.Level);
            Assert.Equal("Cannot load SLIM.MIS.", flow.LastLoadError);
            Assert.Contains("SLIM.MIS", err.ToString());

            flow.HandleKey(Escape); // Hub
            flow.HandleKey(Enter);  // reopen the list after the pop
            flow.HandleKey(Left);   // CONFT
            flow.HandleKey(Enter);  // Loadout
            flow.HandleKey(Enter);  // Re-enter CONFT.MIS
            Assert.Equal(MenuScreen.Scene, flow.Screen);
            Assert.Null(flow.LastLoadError);
            Assert.Equal("CONFT.MIS", Path.GetFileName(flow.Level!.MissionPath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void SecondLevelSlimStartsAndRendersAfterLeavingFirstLevel()
    {
        string? fe = FrontEndPath();
        if (fe == null) return;
        string slim = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(fe)!)!, "PA", "SLIM.MIS");
        if (!RequireRetailFile(slim)) return;

        var flow = NewFlow(fe);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        Assert.Equal("CONFT.MIS", Path.GetFileName(flow.Level!.MissionPath));

        flow.HandleKey(Escape); // return directly to hub via mode router
        flow.HandleKey(Enter); // open the list after activation clears depth
        flow.HandleKey(Right);
        flow.HandleKey(Enter);
        flow.HandleKey(Enter);

        Assert.Equal(MenuScreen.Scene, flow.Screen);
        Assert.Null(flow.LastLoadError);
        Assert.Equal("SLIM.MIS", Path.GetFileName(flow.Level!.MissionPath));
        var frame = new byte[640 * 480 * 4];
        flow.RenderScene(frame, 2);
        Assert.True(flow.Level.TilePackets > 100, $"{flow.Level.TilePackets} terrain packets");
        Assert.True(flow.Level.MechFaces > 0, "walker not drawn");
        int lit = 0;
        for (int i = 0; i < frame.Length; i += 4) if (frame[i] != 0 || frame[i + 1] != 0 || frame[i + 2] != 0) lit++;
        Assert.True(lit > 640 * 480 * 9 / 10, $"only {lit} lit pixels in the SLIM window frame");
    }

    private static RadarLinePacket ReadGoldenRadarLine(string directive, string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "golden", "radar-markers.vectors");
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < 4 || words[0] != directive || words[1] != name) continue;
            int arrow = Array.IndexOf(words, "->");
            Assert.True(arrow >= 2, $"Malformed vector row: {line}");

            int offset = directive switch
            {
                "LINE" => arrow + 1,
                "DRAW" => arrow + 3, // skip packet count and leading "L" kind token
                _ => throw new ArgumentOutOfRangeException(nameof(directive), directive, null),
            };
            if (directive == "DRAW") Assert.Equal("L", words[arrow + 2]);

            return new RadarLinePacket(
                Tag: uint.Parse(words[offset], System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture),
                CodeWord: uint.Parse(words[offset + 1], System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture),
                X0: short.Parse(words[offset + 2], System.Globalization.CultureInfo.InvariantCulture),
                Y0: short.Parse(words[offset + 3], System.Globalization.CultureInfo.InvariantCulture),
                X1: short.Parse(words[offset + 4], System.Globalization.CultureInfo.InvariantCulture),
                Y1: short.Parse(words[offset + 5], System.Globalization.CultureInfo.InvariantCulture));
        }
        throw new InvalidOperationException($"Vector '{directive} {name}' not found in radar-markers.vectors");
    }

    private static (byte R, byte G, byte B) HudPixel(byte[] rgb, int x, int y)
    {
        int o = (y * LevelScene.Width + x) * 3;
        return (rgb[o], rgb[o + 1], rgb[o + 2]);
    }

    [RetailFact]
    public void BuildHud_LiveGaugeFollowsHealthAcrossLimit()
    {
        var flow = NewFlow(FrontEndPath()!);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        var scene = flow.Level!;
        var player = scene.PlayerUnit!;
        int limit = (int)player.MaxHealth / 3;
        int Flag()
        {
            var recorder = new HudDrawVectorTests.Recorder();
            HudDraw.Draw(recorder, flow.BuildHud(), new HudSession { Mode = 0 }, new HudGlobals());
            return int.Parse(recorder.Calls.Single(c => c.StartsWith("BAR ")).Split(' ')[^1]);
        }
        // A hit through gApplyPlayerHealthDamage; func_800588D4:209-210 republishes the gauge on the tick.
        void Hit(int health)
        {
            player.Invulnerability326 = 0;
            player.ApplyHit(player.Health - health, 0);
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, default);
            Assert.Equal(health, (int)player.Health);
        }
        // A written health word (no ported pickup heals the player), published by the same tick.
        void Update(int health)
        {
            player.Health = (short)health;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, default);
        }
        // gInitPlayerUnit:247-249 starts health == maxHealth, so the live gauge opens in state 2.
        Assert.Equal((int)player.MaxHealth, (int)player.Health);
        Assert.Equal(0, Flag());
        // gInitHudGauge uses > at the limit, whereas gSetEntityGaugeValue uses >=. No retail caller
        // hands the player gauge health != maxHealth (gInitPlayerUnit.c:247-249, the refill cheat
        // gApplyPlayerCheatCode.c:102-105), so the init equality has no live route: check the init
        // path itself, and the update boundary through the scene.
        Assert.Equal(1, LevelScene.InitialPlayerGaugeState(limit, (int)player.MaxHealth));
        Assert.Equal(2, LevelScene.InitialPlayerGaugeState(limit + 1, (int)player.MaxHealth));
        // The hit stops exactly at the limit: still state 2, the bar flag has not flipped.
        Hit(limit);
        Assert.Equal(0, Flag());
        // The next hit crosses the limit: state 1, the below-threshold colour.
        Hit(limit - 1);
        Assert.Equal(1, Flag());
        // Recovery to the limit itself is state 2 again on the update path.
        Update(limit);
        Assert.Equal(0, Flag());
        Update(limit - 1);
        Assert.Equal(1, Flag());
        // The full refill of gRespawnPlayerEntity:166-167 returns the flag as well.
        player.Respawn();
        Assert.Equal((int)player.MaxHealth, (int)player.Health);
        Assert.Equal(0, Flag());
    }

    /// <summary>
    /// Binds <see cref="MechBody.Angle"/> (+0xB0) and <see cref="MechBody.Port"/> (+0xC1) through
    /// <see cref="MenuFlow.BuildHud"/>, <see cref="RadarMarkers.DrawRadarMarkers"/>, and
    /// <see cref="InGameHud.Paint"/> against C-harness-generated golden vectors from the unchanged
    /// <c>8005A740.c</c> and <c>8005A9C4.c</c> units for four cardinal headings and both sides.
    /// </summary>
    [RetailFact]
    public void BuildHud_BindsWalkerAngleAndSideToCHarnessHeadingLineCoordinates()
    {
        var flow = NewFlow(FrontEndPath()!);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        var walker = flow.Level!.Walker!;

        var cases = new (sbyte Side, ushort Angle, string LineVector, string DrawVector)[]
        {
            (0, 0x000, "heading_left_0x000", "walker_side0_h000"),
            (0, 0x400, "heading_left_0x400", "walker_side0_h400"),
            (0, 0x800, "heading_left_0x800", "walker_side0_h800"),
            (0, 0xC00, "heading_left_0xC00", "walker_side0_hC00"),
            (1, 0x000, "heading_right_0x000", "walker_side1_h000"),
            (1, 0x400, "heading_right_0x400", "walker_side1_h400"),
            (1, 0x800, "heading_right_0x800", "walker_side1_h800"),
            (1, 0xC00, "heading_right_0xC00", "walker_side1_hC00"),
        };

        var seenCoords = new HashSet<(short X0, short Y0, short X1, short Y1)>();
        foreach (var (side, angle, lineVector, drawVector) in cases)
        {
            var expectedLine = ReadGoldenRadarLine("LINE", lineVector);
            var expectedDraw = ReadGoldenRadarLine("DRAW", drawVector);
            Assert.Equal(expectedLine, expectedDraw);

            walker.Port = side;
            walker.Angle = angle;

            var hud = flow.BuildHud();
            Assert.NotNull(hud.Radar);
            Assert.Equal(unchecked((short)angle), hud.Radar!.Value.Heading);
            Assert.Equal(side, hud.Player.ValueC1);

            var result = RadarMarkers.DrawRadarMarkers(hud.Radar.Value, hud.Player.ValueC1, frameTime: 0, node: null);
            Assert.Equal(side == 1 ? RadarMarkers.RightSideOriginX : RadarMarkers.LeftSideOriginX, result.OriginX);
            Assert.Equal(expectedLine, result.HeadingLine);
            seenCoords.Add((result.HeadingLine.X0, result.HeadingLine.Y0, result.HeadingLine.X1, result.HeadingLine.Y1));

            var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
            InGameHud.Paint(rgb, hud, new HudSession { Mode = 0 }, new HudGlobals { FrameTime = 0 });
            Assert.Equal((0x80, 0x80, 0x80), HudPixel(rgb, expectedLine.X0, expectedLine.Y0));
            Assert.Equal((0x80, 0x80, 0x80), HudPixel(rgb, expectedLine.X1, expectedLine.Y1));
        }

        Assert.Equal(8, seenCoords.Count);
    }

    /// <summary>
    /// Verifies that player 2 (<see cref="MechBody.Port"/> == 1, retail <c>unkAC-&gt;unkC1 == 1</c> at
    /// <c>8005A9C4.c:109</c>) places the radar heading line on the right-side origin (<c>0x780000</c> = 120 px,
    /// +80 px from player 1), and that any other <c>Port</c> value falls back to the left origin (<c>0x280000</c>).
    /// </summary>
    [RetailFact]
    public void BuildHud_PlayerTwoPortSelectsRightRadarOriginAndNonOnePortFallsBackLeft()
    {
        var flow = NewFlow(FrontEndPath()!);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        var walker = flow.Level!.Walker!;
        walker.Angle = 0x400;

        var expectedP1 = ReadGoldenRadarLine("DRAW", "walker_side0_h400");
        var expectedP2 = ReadGoldenRadarLine("DRAW", "walker_side1_h400");
        var expectedFallback = ReadGoldenRadarLine("DRAW", "side2_fallback_h400");

        walker.Port = 0;
        var p1Hud = flow.BuildHud();
        var p1Result = RadarMarkers.DrawRadarMarkers(p1Hud.Radar!.Value, p1Hud.Player.ValueC1, frameTime: 0, node: null);
        Assert.Equal(0, p1Hud.Player.ValueC1);
        Assert.Equal(RadarMarkers.LeftSideOriginX, p1Result.OriginX);
        Assert.Equal(expectedP1, p1Result.HeadingLine);

        walker.Port = 1;
        var p2Hud = flow.BuildHud();
        var p2Result = RadarMarkers.DrawRadarMarkers(p2Hud.Radar!.Value, p2Hud.Player.ValueC1, frameTime: 0, node: null);
        Assert.Equal(1, p2Hud.Player.ValueC1);
        Assert.Equal(RadarMarkers.RightSideOriginX, p2Result.OriginX);
        Assert.Equal(expectedP2, p2Result.HeadingLine);
        Assert.Equal(80, p2Result.HeadingLine.X0 - p1Result.HeadingLine.X0);
        Assert.Equal(80, p2Result.HeadingLine.X1 - p1Result.HeadingLine.X1);

        var p2Rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
        InGameHud.Paint(p2Rgb, p2Hud, new HudSession { Mode = 0 }, new HudGlobals { FrameTime = 0 });
        Assert.Equal((0x80, 0x80, 0x80), HudPixel(p2Rgb, expectedP2.X0, expectedP2.Y0));
        Assert.Equal((0x80, 0x80, 0x80), HudPixel(p2Rgb, expectedP2.X1, expectedP2.Y1));
        Assert.Equal((0x00, 0x00, 0x00), HudPixel(p2Rgb, expectedP1.X0, expectedP1.Y0));
        Assert.Equal((0x00, 0x00, 0x00), HudPixel(p2Rgb, expectedP1.X1, expectedP1.Y1));

        walker.Port = 2;
        var fallbackHud = flow.BuildHud();
        var fallbackResult = RadarMarkers.DrawRadarMarkers(fallbackHud.Radar!.Value, fallbackHud.Player.ValueC1, frameTime: 0, node: null);
        Assert.Equal(2, fallbackHud.Player.ValueC1);
        Assert.Equal(RadarMarkers.LeftSideOriginX, fallbackResult.OriginX);
        Assert.Equal(expectedFallback, fallbackResult.HeadingLine);
    }

    /// <summary>
    /// Turning the mech through live locomotion input rotates the heading line produced by
    /// <see cref="MenuFlow.BuildHud"/>; replacing the handed-over angle with a constant turns this red.
    /// </summary>
    [RetailFact]
    public void TurningTheWalkerRotatesTheHudHeadingLine()
    {
        var flow = NewFlow(FrontEndPath()!);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        var walker = flow.Level!.Walker!;

        for (int i = 0; i < 10; i++) flow.Advance(0.033);
        ushort beforeAngle = walker.Angle;
        var beforeHud = flow.BuildHud();
        var beforeLine = RadarMarkers.DrawRadarMarkers(beforeHud.Radar!.Value, beforeHud.Player.ValueC1, frameTime: 0, node: null).HeadingLine;

        flow.HandleKey(Right);
        for (int i = 0; i < 30; i++) flow.Advance(0.033);
        flow.HandleKeyRelease(Right);

        ushort afterAngle = walker.Angle;
        var afterHud = flow.BuildHud();
        var afterLine = RadarMarkers.DrawRadarMarkers(afterHud.Radar!.Value, afterHud.Player.ValueC1, frameTime: 0, node: null).HeadingLine;

        Assert.NotEqual(beforeAngle, afterAngle);
        Assert.Equal(unchecked((short)afterAngle), afterHud.Radar!.Value.Heading);
        Assert.NotEqual(
            (beforeLine.X0, beforeLine.Y0, beforeLine.X1, beforeLine.Y1),
            (afterLine.X0, afterLine.Y0, afterLine.X1, afterLine.Y1));
        Assert.Equal(
            RadarMarkers.EmitAngledLine(RadarMarkers.OriginXForSide(afterHud.Player.ValueC1), RadarMarkers.HeadingLineAngle(unchecked((short)afterAngle))),
            afterLine);
    }

    /// <summary>
    /// Todo 138: the host used to truncate <c>seconds * 300</c> to whole ticks every frame, so the
    /// gameplay clock ran slow at high refresh rates and stopped completely above 300 Hz
    /// (<c>gStepGameplayFrameTime.c:67-72</c> waits for a five-tick difference, but it never drops
    /// the fractional part of a normal frame). Ten seconds of simulated time must therefore advance
    /// <c>Globals.FrameTime</c> by 3000 ticks at 144 Hz, where truncation yields about 2880, and a
    /// 300 Hz run must still advance at all instead of freezing at zero.
    /// </summary>
    [RetailFact]
    public void HighRefreshRatesCarryTheFractionalTickRemainder()
    {
        static int AdvanceTenSeconds(MenuFlow flow, double hz)
        {
            int start = flow.Globals.FrameTime;
            int frames = (int)Math.Round(10 * hz);
            for (int i = 0; i < frames; i++) flow.Advance(1.0 / hz);
            return flow.Globals.FrameTime - start;
        }

        var flow = NewFlow(FrontEndPath()!);
        ToLoadout(flow);
        flow.HandleKey(Enter);
        int at144 = AdvanceTenSeconds(flow, 144);
        Assert.InRange(at144, 2999, 3001);

        // Fresh scene for the second rate so the two measurements do not share the remainder.
        var fast = NewFlow(FrontEndPath()!);
        ToLoadout(fast);
        fast.HandleKey(Enter);
        int at300 = AdvanceTenSeconds(fast, 300);
        Assert.InRange(at300, 2999, 3001);

        // Above 300 Hz a single frame is worth less than one tick; the carry must still hand out
        // whole ticks so the clock does not stand still.
        var ultra = NewFlow(FrontEndPath()!);
        ToLoadout(ultra);
        ultra.HandleKey(Enter);
        int start = ultra.Globals.FrameTime;
        for (int i = 0; i < 600; i++) ultra.Advance(1.0 / 600); // one simulated second
        Assert.InRange(ultra.Globals.FrameTime - start, 299, 301);
    }
}
