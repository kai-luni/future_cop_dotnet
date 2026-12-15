using FcMainMenu;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The two-player frame of a Crime War session through the live menu: <c>gSelectCrimeWar2P.c:53-54</c>
/// leaves <c>gGameSession-&gt;unk5C</c> (<c>D_8009FA94</c> + 0x5C) at 0, and the front end registers the
/// no-split two-player descriptor <c>D_800A3868</c> for it (<c>gSetupFrontEndMenus.c:180-188</c>), so
/// the started mission must present one shared view instead of the two sub-screens of
/// <c>gRunSessionFrame.c:236-313</c> that a +0x5C == 1 session draws (<c>gSubmitRenderFrame.c:251-289</c>).
/// The session frame still steps both game records: <c>:216-231</c> carries no +0x5C term, only the
/// pause/map gate <c>:207,211</c> and the pause sound <c>:327</c> read the session word.
/// </summary>
public class CrimeWarSingleViewFrameTests
{
    private const uint Down = 116, Enter = 36, P2Ready = 43;
    private const double FrameSeconds = 1.0 / 60.0;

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

    /// <summary>
    /// The live menu path of the cooperative entry down to the started mission: main menu Down
    /// ("2 PLAYER COOPERATIVE", <c>gSelectCrimeWar2P</c>) -&gt; both players ready -&gt; the non-split hub
    /// <c>D_800A3868</c> -&gt; row 0 of the Crime War list (<c>m2c</c>) -&gt; the loadout -&gt;
    /// <c>CW/M2C.MIS</c>. No state is written by hand: every step is a real front-end key.
    /// </summary>
    private static MenuFlow StartedCooperativeMission(string frontEndPath)
    {
        var flow = new MenuFlow(frontEndPath, SceneKind.Level, TextWriter.Null, TextWriter.Null,
            enableLevelMovement: true);
        flow.HandleKey(Down);
        Assert.Equal(1, flow.Menu.SelectedIndex);
        flow.HandleKey(Enter);
        Assert.Equal(MenuScreen.Setup, flow.Screen);
        flow.HandleKey(Enter);
        flow.HandleKey(P2Ready);
        Assert.Equal(PrecinctAssaultMenus.SetupNoSplit, flow.FrontEnd.ActiveMenu);
        flow.HandleKey(Enter);                        // row 0 opens the list (func_8007B854)
        flow.HandleKey(Enter);                        // confirm the row -> transition 1
        flow.HandleKey(Enter);                        // loadout, player 1 ready
        flow.HandleKey(P2Ready);                      // gScreenState = 5 leaves the front end
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        return flow;
    }

    /// <summary>
    /// Production path: a real two-player Crime War mission renders the one shared view of its
    /// +0x5C == 0 session. <see cref="LevelScene.RenderSplit"/> records one pass per sub-screen, so
    /// both records stay empty while the shared view still draws the level across the full frame.
    /// </summary>
    [RetailFact]
    public void StartedCooperativeMissionRendersOneSharedViewInsteadOfTheSplitSubScreens()
    {
        string frontEnd = FrontEndPath()!;
        var flow = StartedCooperativeMission(frontEnd);
        var level = Assert.IsType<LevelScene>(flow.Level);

        // gSelectCrimeWar2P.c:53-54: players = 2, split = 0, and the mission really joined P2.
        Assert.Equal(2, flow.FrontEnd.Session.Players);
        Assert.Equal(0, flow.FrontEnd.Session.Split);
        Assert.NotNull(level.SecondPlayer);

        for (int i = 0; i < 3; i++) flow.Advance(FrameSeconds);
        Assert.NotNull(level.SecondPlayer);           // the frame still steps both game records

        var bgrx = new byte[LevelScene.Width * LevelScene.Height * 4];
        flow.RenderScene(bgrx, 1);

        // No sub-screen pass ran: RenderSplit fills both records (gRunSessionFrame.c:236-313).
        Assert.Null(level.LastSplitPasses[0]);
        Assert.Null(level.LastSplitPasses[1]);
        // The single shared view did draw the level, over the full 0x140-wide frame (OFX 0xA0 pass).
        Assert.True(level.VisibleCells > 0);
        Assert.True(level.TilePackets > 0);
        Assert.Contains(bgrx, b => b != 0);

        // The second player stayed a live entity of the shared view.
        Assert.Equal(2, level.HudGlobals(flow.Globals).PlayerCount);
    }

    /// <summary>
    /// The counterpart on the same frame driver: with the session word at 1 (<c>+0x5C == 1</c>, the
    /// Precinct Assault value of <c>gSelectPrecinctAssault2P.c:52</c>) the identical two-player frame
    /// runs both sub-screen passes again. It pins that the layout follows the session word and not the
    /// joined player, the reading the old player-count gate got wrong.
    /// </summary>
    [RetailFact]
    public void SplitSessionWordKeepsTheTwoSubScreenPasses()
    {
        string frontEnd = FrontEndPath()!;
        var flow = StartedCooperativeMission(frontEnd);
        var level = Assert.IsType<LevelScene>(flow.Level);
        for (int i = 0; i < 3; i++) flow.Advance(FrameSeconds);

        flow.FrontEnd.Session.Split = 1;              // gSelectPrecinctAssault2P.c:52
        flow.RenderScene(new byte[LevelScene.Width * LevelScene.Height * 4], 1);

        Assert.NotNull(level.LastSplitPasses[0]);
        Assert.NotNull(level.LastSplitPasses[1]);
    }
}
