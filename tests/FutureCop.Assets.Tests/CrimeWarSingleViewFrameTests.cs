using FcMainMenu;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The two-player frame of a Crime War session through the live menu. <c>gSelectCrimeWar2P.c:53-54</c>
/// leaves <c>gGameSession-&gt;unk5C</c> (<c>D_8009FA94</c> + 0x5C) at 0, but that word is the game-mode
/// word, not a view-layout flag: 0 is Crime War and 1 is Precinct Assault, which is the value
/// <c>gDrawInGameHud.c:213</c> tests for the score block. The view layout follows the player count -
/// <c>gRunGameFrameLoop.c:130-134</c> dispatches <c>gRunSessionFrame</c> on <c>gPlayerCount</c> 2, that
/// frame runs both sub-screens (<c>:236-313</c>), each opens a 0xA0-wide draw area on the two-player
/// geometry of <c>gSetGeomOffsetAndH(0x50, 0x78, 0x200)</c> (<c>gRunScreenModule.c:80</c>,
/// <c>gSubmitRenderFrame.c:251-290</c>) and <c>gDrawInGameHud.c:210-211</c> draws the centre divider -
/// so a started cooperative mission must render both sub-screens exactly like Precinct Assault.
/// </summary>
public class CrimeWarSplitFrameTests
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

    private static byte[] RenderFrame(MenuFlow flow)
    {
        var bgrx = new byte[LevelScene.Width * LevelScene.Height * 4];
        flow.RenderScene(bgrx, 1);
        return bgrx;
    }

    /// <summary>Lit pixels of the BGRX frame in the column range [<paramref name="x0"/>, <paramref name="x1"/>).</summary>
    private static int NonBlankPixels(byte[] bgrx, int x0, int x1)
    {
        int n = 0;
        for (int y = 0; y < LevelScene.Height; y++)
            for (int x = x0; x < x1; x++)
            {
                int o = (y * LevelScene.Width + x) * 4;
                if ((bgrx[o] | bgrx[o + 1] | bgrx[o + 2]) != 0) n++;
            }
        return n;
    }

    /// <summary>
    /// Production path: a served two-player Crime War mission draws both sub-screens of
    /// <c>gRunSessionFrame.c:236-313</c>, like the two-player Precinct Assault frame, and its
    /// <c>+0x5C == 0</c> mode word only removes the Precinct Assault score block
    /// (<c>gDrawInGameHud.c:213</c>) - it must not change the view layout.
    /// </summary>
    [RetailFact]
    public void StartedCooperativeMissionRendersBothSplitSubScreens()
    {
        string frontEnd = FrontEndPath()!;
        var flow = StartedCooperativeMission(frontEnd);
        var level = Assert.IsType<LevelScene>(flow.Level);

        // gSelectCrimeWar2P.c:53-54: players = 2, mode word 0, and the mission really joined P2.
        Assert.Equal(2, flow.FrontEnd.Session.Players);
        Assert.Equal(0, flow.FrontEnd.Session.Split);
        Assert.NotNull(level.SecondPlayer);

        for (int i = 0; i < 3; i++) flow.Advance(FrameSeconds);
        var bgrx = RenderFrame(flow);

        // gRunGameFrameLoop.c:130-134 -> gRunSessionFrame.c:236-313: both sub-screens run.
        var first = level.LastSplitPasses[0];
        var second = level.LastSplitPasses[1];
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(0, first!.Pass.Player);
        Assert.Equal(1, second!.Pass.Player);
        foreach (var pass in new[] { first, second })
        {
            // gSetGeomOffsetAndH(0x50, 0x78, 0x200) and the 0xA0-wide sub-screen column range.
            Assert.Equal(2, pass.Pass.PlayerCount);
            Assert.Equal(LevelScene.SplitOfx, pass.Pass.Ofx);
            Assert.True(pass.VisibleCells > 0, $"sub-screen {pass.Pass.Player} culled every cell");
            Assert.True(pass.TilePackets > 0, $"sub-screen {pass.Pass.Player} emitted no tile packet");
        }
        // gSubmitRenderFrame.c:251-290: sub-screen 1 is drawn with the +0xA0 offset into [0xA0, 0x140).
        Assert.Equal(0, first.Pass.OffsetX);
        Assert.Equal(0, first.Pass.ClipX0);
        Assert.Equal(0xA0, first.Pass.ClipX1);
        Assert.Equal(0xA0, second.Pass.OffsetX);
        Assert.Equal(0xA0, second.Pass.ClipX0);
        Assert.Equal(0x140, second.Pass.ClipX1);

        // Both halves of the presented frame carry the level, not just the left one.
        Assert.True(NonBlankPixels(bgrx, 0, 0xA0) > 1000, "left sub-screen is empty");
        Assert.True(NonBlankPixels(bgrx, 0xA0, 0x140) > 1000, "right sub-screen is empty");

        // The mode word 0 keeps the C's HUD behaviour: no Precinct Assault score block
        // (gDrawInGameHud.c:213 returns before the score plates), and the same block with mode 1
        // does draw it. Nothing about it is a layout switch.
        var live = level.ScoreSession(flow.Session);
        Assert.Equal(0, live.Mode);
        var cw = HudCalls(flow, level, live);
        Assert.DoesNotContain(cw, c => IsScoreBox(c));
        var pa = HudCalls(flow, level, live with { Mode = 1 });
        Assert.Contains(pa, c => IsScoreBox(c) && c.Kind == "TEXT");
        Assert.Contains(pa, c => IsScoreBox(c) && c.Kind == "RECT");
    }

    /// <summary>
    /// The counterpart on the same started mission: flipping the session word to 1
    /// (<c>gSelectPrecinctAssault2P.c:52</c>, the Precinct Assault value) leaves the same two
    /// sub-screen passes with the same geometry, so the layout reads the player count and not the
    /// word. gRunSessionFrame.c:216-231 has no +0x5C term; only the pause/map gate <c>:207,211</c>
    /// and the pause sound <c>:327</c> read it.
    /// </summary>
    [RetailFact]
    public void ModeWordDoesNotChangeTheSubScreenPasses()
    {
        string frontEnd = FrontEndPath()!;
        var flow = StartedCooperativeMission(frontEnd);
        var level = Assert.IsType<LevelScene>(flow.Level);
        for (int i = 0; i < 3; i++) flow.Advance(FrameSeconds);

        RenderFrame(flow);
        var crimeWarPass = level.LastSplitPasses[0];
        Assert.NotNull(crimeWarPass);

        flow.FrontEnd.Session.Split = 1;              // gSelectPrecinctAssault2P.c:52
        RenderFrame(flow);

        Assert.NotNull(level.LastSplitPasses[0]);
        Assert.NotNull(level.LastSplitPasses[1]);
        Assert.Equal(crimeWarPass!.Pass, level.LastSplitPasses[0]!.Pass);
    }

    private readonly record struct Call(string Kind, int X, int Y, int Width, int Height, string Text);

    private static List<Call> HudCalls(MenuFlow flow, LevelScene level, HudSession session)
    {
        var device = new HudCallLog();
        HudDraw.Draw(device, flow.BuildHud(0), session, level.HudGlobals(flow.Globals));
        return device.Calls;
    }

    /// <summary>
    /// The score plate and its number of <c>gDrawInGameHud.c:216-243</c>: the first player's plates
    /// sit at doubled y 0x28 and y 0x40, so the score box is the one at screen row 20.
    /// </summary>
    private static bool IsScoreBox(Call call) => call.Y == 20;

    /// <summary>
    /// An <see cref="IHudDevice"/> that keeps each call's screen position. Only the presence of the
    /// gated score calls matters here, so the glyph metrics are a fixed advance.
    /// </summary>
    private sealed class HudCallLog : IHudDevice
    {
        public List<Call> Calls { get; } = new();

        public void Marker() { }
        public void SlotsBar(HudPlayerBlock player, HudGlobals globals) { }
        public void Bar(int x, int y, int intensity, int p3, int p4, int p5, int flag) { }
        public void TargetPass() { }
        public void Markers() { }

        public void Rect(uint colour, int x, int y, int w, int h, int blend) =>
            Calls.Add(new Call("RECT", x >> 1, y >> 1, w >> 1, h >> 1, string.Empty));

        public void Text(string text, int x, int y, int colour) =>
            Calls.Add(new Call("TEXT", x, y, 0, 0, text));

        public int TextWidth(string text) => text.Length * 8;
    }
}
