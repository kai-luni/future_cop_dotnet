using FcMainMenu;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The Crime War cooperative list body of func_8007B460 (gDrawProfileSlotList.c:112-218) driven
/// through the live menu: main menu Down -> "2 PLAYER COOPERATIVE" -> both players ready -> the
/// hub D_800A3868 -> row 0 opens the list. The state marker 0x5226 (:164-166), the cleared marker
/// 0xC8A (:157-160,169-181) and the "%d" level badge (:196-213) are the mode-dependent readers of
/// the session words +0x5C (game mode: 0 Crime War, 1 Precinct Assault) and +0x0C (player count);
/// the bar sprite of :190-194,215 is drawn for every row. Key-level checks of the Linux front-end
/// prototype; only the <see cref="PrecinctAssaultFrontEnd"/> calls behind the screen machine are
/// ported, and the text panel names the marker and badge ids instead of drawing sprites.
/// </summary>
public class CrimeWarCoopListMarkerTests
{
    private const uint Down = 116, Right = 114, Enter = 36, P2Ready = 43;

    private static string Fallback(ushort id, string fallback) => fallback;

    /// <summary>
    /// Main menu -> "2 PLAYER COOPERATIVE" -> both players ready -> the non-split hub D_800A3868
    /// (gHandlePlayerJoinSelection.c:89-94), then row 0 opens the list (func_8007B854). gSelectCrimeWar2P
    /// (func_8007A450) set the session words +0x5C = 0 and +0x0C = 2 on the accept.
    /// </summary>
    private static MenuFlow CooperativeListOpen(bool unlockAll = false)
    {
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);
        flow.HandleKey(Down);
        Assert.Equal(1, flow.Menu.SelectedIndex);
        // D_8009F3C0 is the unlock-all word the password and profile screens write before func_800776B8.
        if (unlockAll) flow.FrontEnd.FrontEndListFlag = 1;
        flow.HandleKey(Enter);                                 // gSelectCrimeWar2P(3)
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        flow.HandleKey(Enter);                                 // P1 ready
        flow.HandleKey(P2Ready);                               // P2 ready
        Assert.Equal(MenuScreen.Hub, flow.Screen);
        Assert.Equal(PrecinctAssaultMenus.SetupNoSplit, flow.FrontEnd.ActiveMenu);
        flow.HandleKey(Enter);                                 // row 0 opens the list
        Assert.Equal(1, flow.FrontEnd.MenuDepth[0]);
        return flow;
    }

    /// <summary>
    /// A fresh cooperative session draws the cursor row as name and bar only: the state marker
    /// 0x5226 needs +0x5C == 1 (:164-166) and the level badge needs +0x5C == 1 and +0x0C == 1
    /// (:196-209), and gSelectCrimeWar2P set both words to 0 and 2 (gSelectCrimeWar2P.c:54). The
    /// cleared marker 0xC8A stays away as well because row 0 is not below the progress counter
    /// (:157-160). The bar is the record's +0x14 sprite while the row is above the counter (:190-194).
    /// </summary>
    [Fact]
    public void CooperativeListBodyInModeZeroDrawsNameAndBarOnly()
    {
        var flow = CooperativeListOpen();
        var pa = flow.FrontEnd;
        Assert.Equal(0, pa.Session.Split);                     // +0x5C: Crime War mode word
        Assert.Equal(2, pa.Session.Players);                   // +0x0C: player count
        Assert.Equal(0, pa.ListProgress);                      // gCrimeWarProgress[gMissionListMode]
        Assert.Equal(0, pa.ListMax);                           // one open row (gSetupCrimeWarMissionList.c:41-52)

        Assert.Equal(new[] { "> m2c bar 0x24" }, flow.Panel(Fallback)!.Entries);
    }

    /// <summary>
    /// The same cooperative list state with the session words set the way the other selectors set
    /// them, read back through the same production draw: raising +0x5C alone (gSelectPrecinctAssault1P.c:57
    /// sets it to 1) brings the state marker 0x5226 onto cursor row 0 (:164-166 reads +0x5C only,
    /// record state 0 is not 0xA), while the level badge stays away because :196-209 also needs
    /// +0x0C == 1 and the cooperative session has two players. Raising +0x0C to 1 as well opens the
    /// badge with clamp(state + 1, 1, 0xA) = 1 (:196-209); the bar keeps the +0x14 sprite because
    /// the row is above the counter and the state is not 0xA (:190-194,210-212).
    /// </summary>
    [Fact]
    public void CooperativeListMarkerAndBadgeReadTheSessionModeWords()
    {
        var flow = CooperativeListOpen();
        var pa = flow.FrontEnd;
        Assert.Equal(new[] { "> m2c bar 0x24" }, flow.Panel(Fallback)!.Entries);

        pa.Session.Split = 1;                                  // +0x5C = 1, +0x0C stays 2
        Assert.Equal(new[] { "> m2c id 0x5226 bar 0x24" }, flow.Panel(Fallback)!.Entries);

        pa.Session.Players = 1;                                // +0x5C = 1 and +0x0C = 1
        Assert.Equal(new[] { "> m2c id 0x5226 level 1 bar 0x24" }, flow.Panel(Fallback)!.Entries);
    }

    /// <summary>
    /// The unlock-all override of func_800776B8 (gSetupCrimeWarMissionList.c:44-45) leaves the
    /// progress counter at 8 over the eight-row window, so every row is below it: the cleared
    /// marker 0xC8A follows the cursor (:157-160) even though the mode word is 0 - that check
    /// precedes every mode gate in the C - while the level badge stays gated off on all eight rows
    /// (:196-209) and every bar uses the record's +0x12 sprite (:190-194).
    /// </summary>
    [Fact]
    public void CooperativeListClearedMarkerBelowProgressIgnoresTheModeWord()
    {
        var flow = CooperativeListOpen(unlockAll: true);
        var pa = flow.FrontEnd;
        Assert.Equal(0, pa.Session.Split);
        Assert.Equal(2, pa.Session.Players);
        Assert.Equal(8, pa.ListProgress);
        Assert.Equal(7, pa.ListMax);

        var entries = flow.Panel(Fallback)!.Entries;
        Assert.Equal(new[]
        {
            "> m2c id 0xc8a bar 0x23", "m3a bar 0x27", "m3b bar 0x39", "ov bar 0x31",
            "m1a1 bar 0x2b", "un bar 0x37", "lax1 bar 0x33", "m4a1 bar 0x2f",
        }, entries);
        Assert.All(entries, row => Assert.DoesNotContain("level", row));

        flow.HandleKey(Right);                                 // cursor moves inside the window
        Assert.Equal(1, pa.SelectedMission);
        Assert.Equal(new[]
        {
            "m2c bar 0x23", "> m3a id 0xc8a bar 0x27", "m3b bar 0x39", "ov bar 0x31",
            "m1a1 bar 0x2b", "un bar 0x37", "lax1 bar 0x33", "m4a1 bar 0x2f",
        }, flow.Panel(Fallback)!.Entries);
    }
}
