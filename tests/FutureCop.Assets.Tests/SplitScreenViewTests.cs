using System.Security.Cryptography;
using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 156: the two-player frame draws player 2's view next to player 1's. gRunSessionFrame.c
/// selects each player's view record and runs its region pass and HUD per sub-screen (:236-313);
/// with gPlayerCount 2 the projection is re-centred to OFX 0x50 (gRunScreenModule.c:80) and every
/// clip helper uses the 0xA0 width, and sub-screen 1 is drawn with the draw offset +0xA0 into the
/// draw area [0xA0, 0x140) (gSubmitRenderFrame.c:251-289). The sessions come from the real menu
/// (CONFT, 2 PLAYER COMPETITIVE) and every frame is drawn through the production host path.
/// </summary>
public sealed class SplitScreenViewTests
{
    private const double FrameSeconds = 0.033;
    private const byte Sentinel = 0x5A;
    private const int W = LevelScene.Width, H = LevelScene.Height, Half = 0xA0;

    /// <summary>The 2 PLAYER COMPETITIVE session of CONFT, settled for 30 frames.</summary>
    private static MenuFlow SplitSession()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        for (int i = 0; i < 30; i++) flow.Advance(FrameSeconds);
        Assert.NotNull(flow.Level!.SecondPlayer);
        return flow;
    }

    private static byte[] Snapshot(byte[] rgb) => (byte[])rgb.Clone();

    /// <summary>Value of a view matrix (Gte.Mat compares its rotation array by reference).</summary>
    private static string MatKey(Gte.Mat m) => $"{string.Join(",", m.W)};{m.Tx},{m.Ty},{m.Tz}";

    private static bool SameColumns(byte[] a, int ax, byte[] b, int bx, int width)
    {
        for (int y = 0; y < H; y++)
            if (!a.AsSpan((y * W + ax) * 3, width * 3).SequenceEqual(b.AsSpan((y * W + bx) * 3, width * 3)))
                return false;
        return true;
    }

    private static int NonBlankPixels(byte[] rgb, int x0, int x1)
    {
        int n = 0;
        for (int y = 0; y < H; y++)
            for (int x = x0; x < x1; x++)
            {
                int o = (y * W + x) * 3;
                if ((rgb[o] | rgb[o + 1] | rgb[o + 2]) != 0) n++;
            }
        return n;
    }

    /// <summary>
    /// The geometry of one func_800648E8 terrain packet: the code byte, the 24-bit depth key and
    /// the packed screen points (same word layout as LevelScene.DrawPacket). Colour and texture
    /// words come from the tile-pattern ramp, which the projection does not change.
    /// </summary>
    private static IEnumerable<long> Geometry(uint[] p)
    {
        uint code = (p[1] >> 24) & ~2u;
        yield return code;
        yield return p[0] & 0xFFFFFF;
        int[] points = code switch
        {
            0x24 => new[] { 2, 4, 6 },
            0x2C => new[] { 2, 4, 6, 8 },
            0x34 => new[] { 2, 5, 8 },
            0x3C => new[] { 2, 5, 8, 11 },
            _ => Array.Empty<int>(),
        };
        foreach (int i in points) yield return p[i];
    }

    /// <summary>
    /// Independent recomputation of one view's terrain stage (gSampleCellWindow func_80064460,
    /// func_800646BC and func_80065134 per visible cell, the order of LevelScene's region loop)
    /// with the given gPlayerCount and OFX; returns the window and the packet geometry.
    /// </summary>
    private static (CellWindowEntry[] Window, List<long> Geometry) Recompute(LevelMap map, Gte.Mat view,
        (int X, int Y, int Z) eye, (int CellZ, int CellX) cell, int players, int ofx)
    {
        var rotation = Gte.Load(view with { Tx = 0, Ty = 0, Tz = 0 });
        var gte = new TerrainRender.GteSetup(rotation, LevelScene.Focal, ofx, 0x78 << 16, players);
        var window = CellWindow.Sample(map, eye.X, eye.Y, eye.Z, cell.CellZ, cell.CellX, players, rotation);
        var buffer = new byte[TerrainRender.VertexBufferBytes];
        var ctx = new TerrainRender.EmitContext(TerrainRender.DefaultTexpages(), new byte[256], 0);
        var geometry = new List<long>();
        var packets = new List<uint[]>();
        for (int j = 0; j < 5; j++)
            for (int i = 0; i < 5; i++)
            {
                var entry = window[j * 5 + i];
                if (entry.Mask == 0 || map.Section(entry.SectionId) is not { } section) continue;
                TerrainRender.ProjectGrid(section, buffer, entry.X, entry.Y, entry.Z, (uint)entry.Mask << 16, gte);
                int a = (eye.Z >> 9) - (cell.CellZ << 8) - 0x100 * i;
                int b = (eye.X >> 9) - (cell.CellX << 8) - 0x100 * j;
                packets.Clear();
                uint mask = (uint)entry.Mask;
                for (int ra = 0xC0; ra >= 0; ra -= 0x40)
                    for (int rb = 0xC; rb >= 0; rb -= 4)
                    {
                        if ((mask & 1) != 0) TerrainRender.EmitCell(section, buffer, a, b, (uint)(ra + rb), ctx, packets);
                        mask >>= 1;
                    }
                foreach (var packet in packets) geometry.AddRange(Geometry(packet));
            }
        return (window, geometry);
    }

    /// <summary>
    /// T1: each pass of the host's split frame is player <c>i</c>'s own view - its position, its
    /// chase camera's ground anchor, its camera - projected with gPlayerCount 2 and OFX 0x50. The
    /// expected window and terrain packets are recomputed from the render layer with those
    /// constants; the same recomputation with the solo constants (1, OFX 0xA0) must differ, so the
    /// check is not satisfied by a solo projection.
    /// </summary>
    [ConftFact]
    public void SplitPassesProjectEachPlayersOwnViewWithTheTwoPlayerGte()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        var p2 = level.SecondPlayer!;
        // The players stand apart and face differently; neither camera shakes, so a solo render
        // of a camera yields exactly the view and eye offset its pass must use.
        Assert.NotEqual((level.MechWorld.X, level.MechWorld.Z), (p2.X, p2.Z));
        Assert.NotEqual(level.Walker!.Angle, p2.Angle);
        Assert.Equal(0, level.ChaseCamera.Shake);
        Assert.Equal(0, level.SecondChaseCamera.Shake);
        Assert.True(level.ChaseCamera.HasCamera && level.SecondChaseCamera.HasCamera);

        var cameras = new[] { flow.Camera, flow.SecondCamera };
        var origins = new[] { level.MechWorld, (p2.X, p2.Y, p2.Z) };
        var views = new Gte.Mat[2];
        var eyeOffsets = new (int X, int Y, int Z)[2];
        for (int v = 0; v < 2; v++)
        {
            level.Render(cameras[v]);
            views[v] = level.LastView!.Value;
            eyeOffsets[v] = (level.Eye.X - level.MechWorld.X, level.Eye.Y - level.MechWorld.Y, level.Eye.Z - level.MechWorld.Z);
        }

        flow.RenderScene(new byte[W * H * 4], 1);
        var passes = level.LastSplitPasses;
        var geometries = new List<long>[2];
        for (int v = 0; v < 2; v++)
        {
            var pass = passes[v];
            Assert.NotNull(pass);
            Assert.Equal(v, pass!.Pass.Player);
            Assert.Equal((2, LevelScene.SplitOfx), (pass.Pass.PlayerCount, pass.Pass.Ofx));
            Assert.Equal(origins[v], pass.Pass.Origin);
            Assert.Equal(MatKey(views[v]), MatKey(pass.View));
            var eye = (origins[v].X + eyeOffsets[v].X, origins[v].Y + eyeOffsets[v].Y, origins[v].Z + eyeOffsets[v].Z);
            Assert.Equal(eye, pass.Eye);
            var anchor = level.ViewGroundAnchorTable[v];
            Assert.Equal((anchor.CellZ, anchor.CellX), pass.CellOrigin);

            var (window, geometry) = Recompute(level.Map, views[v], eye, pass.CellOrigin, players: 2, ofx: 0x50 << 16);
            Assert.Equal(window, pass.Window);
            var produced = pass.TerrainPackets.SelectMany(Geometry).ToList();
            Assert.NotEmpty(produced);
            Assert.Equal(geometry, produced);
            geometries[v] = produced;

            var (soloWindow, soloGeometry) = Recompute(level.Map, views[v], eye, pass.CellOrigin, players: 1, ofx: 0xA0 << 16);
            Assert.False(soloWindow.SequenceEqual(window) && soloGeometry.SequenceEqual(geometry),
                $"view {v}: the solo projection gives the same terrain, the check would be vacuous");
        }
        // The two views are different pictures, not one view drawn twice.
        Assert.NotEqual(passes[0]!.CellOrigin, passes[1]!.CellOrigin);
        Assert.False(geometries[0].SequenceEqual(geometries[1]));

        // gRunSessionFrame.c:315 re-selects player 1's view: eye and view are player 1's again.
        Assert.Equal(passes[0]!.Eye, level.Eye);
        Assert.Equal(MatKey(passes[0]!.View), MatKey(level.LastView!.Value));
        Assert.Equal(passes[0]!.TilePackets, level.TilePackets);
    }

    /// <summary>
    /// T2a: each sub-screen only shows its own pass. Turning player 2's camera changes the right
    /// half and leaves every left-half pixel alone; turning player 1's changes only the left half.
    /// </summary>
    [ConftFact]
    public void EachPassStaysInsideItsOwnSubScreen()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        var first = flow.Camera;
        var second = flow.SecondCamera;
        var turned = (LevelCamera c) => c with { Yaw = (c.Yaw + 90.0) % 360.0 };

        level.RenderSplit(first, second);
        var both = Snapshot(level.Rgb);
        Assert.True(NonBlankPixels(both, 0, Half) > 1000, "left sub-screen is empty");
        Assert.True(NonBlankPixels(both, Half, W) > 1000, "right sub-screen is empty");

        level.RenderSplit(first, turned(second));
        var secondTurned = Snapshot(level.Rgb);
        Assert.True(SameColumns(both, 0, secondTurned, 0, Half), "player 2's pass changed the left sub-screen");
        Assert.False(SameColumns(both, Half, secondTurned, Half, Half), "player 2's camera does not reach the right sub-screen");

        level.RenderSplit(turned(first), second);
        var firstTurned = Snapshot(level.Rgb);
        Assert.True(SameColumns(both, Half, firstTurned, Half, Half), "player 1's pass changed the right sub-screen");
        Assert.False(SameColumns(both, 0, firstTurned, 0, Half), "player 1's camera does not reach the left sub-screen");
    }

    /// <summary>
    /// T2b: the right sub-screen is player 2's pass moved by the draw offset +0xA0. With player 2
    /// standing exactly where player 1 stands (same position, heading, chase-camera start and
    /// therefore the same anchor cell) both passes have the same inputs, so the right half must be
    /// the left half shifted by 0xA0 pixel for pixel.
    /// </summary>
    [ConftFact]
    public void RightSubScreenIsTheSecondPassShiftedByTheDrawOffset()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        var p1 = level.Walker!;
        var p2 = level.SecondPlayer!;
        void Join()
        {
            (p2.X, p2.Y, p2.Z, p2.Angle) = (p1.X, p1.Y, p1.Z, p1.Angle);
        }
        Join();
        level.ChaseCamera.PlaceAtSpawn(p1.X, p1.Y, p1.Z, p1.Angle);
        level.SecondChaseCamera.PlaceAtSpawn(p1.X, p1.Y, p1.Z, p1.Angle);
        flow.Advance(FrameSeconds);
        Join();

        level.RenderSplit(flow.Camera, flow.Camera);
        level.RenderSplit(flow.Camera, flow.Camera);
        var passes = level.LastSplitPasses;
        Assert.Equal(passes[0]!.Eye, passes[1]!.Eye);
        Assert.Equal(MatKey(passes[0]!.View), MatKey(passes[1]!.View));
        Assert.Equal(passes[0]!.CellOrigin, passes[1]!.CellOrigin);

        var rgb = level.Rgb;
        Assert.True(NonBlankPixels(rgb, 0, Half) > 1000, "left sub-screen is empty");
        for (int y = 0; y < H; y++)
            for (int x = 0; x < Half; x++)
            {
                int l = (y * W + x) * 3, r = (y * W + x + Half) * 3;
                Assert.True(rgb[l] == rgb[r] && rgb[l + 1] == rgb[r + 1] && rgb[l + 2] == rgb[r + 2],
                    $"({x + Half},{y}) is not ({x},{y}) of the same view moved by 0xA0");
            }
    }

    /// <summary>
    /// T3: player 2's HUD (slot 1, gDrawInGameHud of the second view) is painted in its local
    /// sub-screen coordinates and lands in [0xA0, 0x140): every pixel is the local picture moved
    /// by 0xA0, and nothing reaches the left half. Slot 1's HUD is not slot 0's.
    /// </summary>
    [ConftFact]
    public void SecondPlayersHudIsTranslatedIntoTheRightSubScreen()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        var session = level.ScoreSession(flow.Session);
        var globals = level.HudGlobals(flow.Globals);
        byte[] Paint(int side, HudViewport viewport)
        {
            var rgb = new byte[W * H * 3];
            Array.Fill(rgb, Sentinel);
            InGameHud.Paint(rgb, flow.BuildHud(side), session, globals, level.Vram, viewport);
            return rgb;
        }

        var local0 = Paint(0, HudViewport.For(0));
        var local1 = Paint(1, HudViewport.For(0));
        Assert.False(local0.AsSpan().SequenceEqual(local1), "slot 1's HUD paints the same picture as slot 0's");
        Assert.Contains(local1, b => b != Sentinel);

        var right = Paint(1, HudViewport.For(1));
        for (int y = 0; y < H; y++)
            for (int x = 0; x < Half; x++)
            {
                int o = (y * W + x) * 3, r = (y * W + x + Half) * 3;
                Assert.True(right[o] == Sentinel && right[o + 1] == Sentinel && right[o + 2] == Sentinel,
                    $"player 2's HUD reached the left sub-screen at ({x},{y})");
                Assert.True(right[r] == local1[o] && right[r + 1] == local1[o + 1] && right[r + 2] == local1[o + 2],
                    $"({x + Half},{y}) is not player 2's local HUD pixel ({x},{y})");
            }
    }

    /// <summary>
    /// T4: the two portrait halves of a split frame form one panel. Sub-screen 0 draws u 0..0x1F at
    /// local x 0x80 and sub-screen 1 u 0x20..0x3F at local x 0 (gEmitHudPanelSprite.c:76-79,
    /// 107-116), which the +0xA0 draw offset puts at 0xA0: the frame shows u 0..0x3F contiguously
    /// over x 0x80..0xBF.
    /// </summary>
    [MissionFact("CW/M2C.MIS")]
    public void PortraitHalvesOfBothSubScreensAreContiguous()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M2C.MIS")!);
        scene.EnableObjectives();
        scene.AttachWalker(new MechBody { X = 0x200000, Y = 0, Z = 0x200000, Form = 0 });
        scene.EnableSecondPlayer();
        scene.PurchasePads!.VmState.EventRing.Append(0x2A);
        scene.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);
        scene.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);
        Assert.True(scene.FrameSwitch);

        var rgb = new byte[W * H * 3];
        Array.Fill(rgb, Sentinel);
        Assert.True(scene.PaintPortraitPanel(rgb, 0));
        Assert.True(scene.PaintPortraitPanel(rgb, 1));
        var colours = new HashSet<int>();
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int o = (y * W + x) * 3;
                bool inside = x >= 0x80 && x < 0xC0 && y >= 0xB2 && y < 0xB2 + 0x30;
                if (!inside)
                {
                    Assert.True(rgb[o] == Sentinel, $"({x},{y}) outside the panel changed");
                    continue;
                }
                var (r, g, b, _) = scene.Vram.SampleRgb(InGameHud.PanelTpage, 0, x - 0x80, 0xCC + y - 0xB2);
                Assert.Equal((r, g, b), (rgb[o], rgb[o + 1], rgb[o + 2]));
                colours.Add((r << 16) | (g << 8) | b);
            }
        Assert.True(colours.Count > 100, $"only {colours.Count} colours: not a picture");
    }

    /// <summary>
    /// T5: the solo frame is unchanged. The digests were recorded on base 96656df (before todo 156)
    /// from the same menu session, frame and host call.
    /// </summary>
    [ConftFact]
    public void SoloFrameIsByteIdenticalToTheRecordedBase()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 2);
        for (int i = 0; i < 30; i++) flow.Advance(FrameSeconds);
        Assert.Null(flow.Level!.SecondPlayer);
        var bgrx = new byte[W * H * 4];
        flow.RenderScene(bgrx, 1);
        Assert.Equal("A12B49C483DCF23C589BB7231987D6CAB0D9A109E990EB6A8C427E5D98F1C5FD",
            Convert.ToHexString(SHA256.HashData(flow.Level.Rgb)));
        Assert.Equal("06730FB5FE361D5CFC3AFF859F8AAF3E845D93814F4A099BEEA8B1C38A892C8C",
            Convert.ToHexString(SHA256.HashData(bgrx)));
        Assert.Equal((265, 162, 4), (flow.Level.TilePackets, flow.Level.MechFaces, flow.Level.VisibleCells));
        Assert.All(flow.Level.LastSplitPasses, Assert.Null);
    }

    /// <summary>
    /// T6: drawing the split frame simulates nothing. Both players, both chase cameras, the
    /// locomotion step count and the frame clock are the same before and after, and a second draw
    /// of the same frame is the same picture.
    /// </summary>
    [ConftFact]
    public void RenderingTheSplitFrameStepsNothing()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        var p1 = level.Walker!;
        var p2 = level.SecondPlayer!;
        object State() => (p1.X, p1.Y, p1.Z, p1.Angle, p2.X, p2.Y, p2.Z, p2.Angle, level.WalkerSteps,
            flow.Globals.FrameTime, level.ChaseCamera.State, level.SecondChaseCamera.State,
            level.ChaseCamera.Eye, level.SecondChaseCamera.Eye, level.PlayerUnit!.Health, level.SecondPlayerUnit!.Health);

        var before = State();
        var bgrx = new byte[W * H * 4];
        flow.RenderScene(bgrx, 1);
        var first = Snapshot(level.Rgb);
        Assert.NotNull(level.LastSplitPasses[1]);
        flow.RenderScene(bgrx, 1);
        Assert.Equal(before, State());
        Assert.True(first.AsSpan().SequenceEqual(level.Rgb), "a second draw of the same frame differs");
    }

    /// <summary>
    /// T7: the kind-0x5E point tiles are left out of both split passes (todo 213). The CONFT fire
    /// replay creates live emitters whose tiles the solo projection does queue, so the zero is not
    /// the zero of an empty emitter list.
    /// </summary>
    [ConftFact]
    public void PointTilesAreLeftOutOfBothSplitPasses()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        for (int f = 0; f < 120; f++)
        {
            PadButtons b = PadButtons.Up;
            int cycle = f % 120;
            if (cycle is >= 30 and < 60) b |= PadButtons.Right;
            else if (cycle is >= 90 and < 120) b |= PadButtons.Left;
            if ((f % 40) < 12) b |= PadButtons.Square;
            flow.Advance(1.0 / 60.0, b, AnalogPad.Digital);
        }
        Assert.NotEmpty(level.PeriodicEmitters);
        level.Render(flow.Camera);
        Assert.True(level.PeriodicParticleTiles > 0, "the solo projection queues no tile: the check would be vacuous");

        level.RenderSplit(flow.Camera, flow.SecondCamera);
        Assert.Equal(0, level.LastSplitPasses[0]!.PeriodicParticleTiles);
        Assert.Equal(0, level.LastSplitPasses[1]!.PeriodicParticleTiles);
        Assert.Empty(level.LastPointTiles);
    }

    /// <summary>
    /// T8: a scene node is placed relative to the viewing player of its pass. In the settled CONFT
    /// session player 1 stands at cell (x 4, z 5) and player 2 at (x 10, z 7); their 5x5 windows start
    /// at (x 2, z 3) and (x 8, z 5). Node 350 (model 62) sits at cell (x 10, z 6), inside player 2's
    /// window and four cells past player 1's, so only pass 1 may consider and draw it. Player 2's
    /// camera is turned to orbit yaw 180 (as T2a turns it) so the node lies in front of that view; the
    /// turn changes neither cell window, which comes from the chase camera's ground anchor. Hiding it with
    /// the retail op 62 command (<c>0x1B</c>, index 0) through the production VM leaves exactly its
    /// pixels: they must all lie in player 2's sub-screen [0xA0, 0x140) and none in [0, 0xA0).
    /// Placing the node relative to player 1 (<see cref="LevelScene.MechWorld"/>) inside pass 1 moves
    /// it out of player 2's picture, so its pixels vanish.
    /// </summary>
    [ConftFact]
    public void SceneNodeOfPlayerTwosWindowIsDrawnOnlyInTheRightSubScreen()
    {
        const int Node = 350;
        var flow = SplitSession();
        var level = flow.Level!;
        var p2 = level.SecondPlayer!;
        var node = level.ObjectRegistry.SceneProps.Single(p => p.Id == Node);
        Assert.Equal((4, 5), (level.MechWorld.X >> 17, level.MechWorld.Z >> 17));
        Assert.Equal((10, 7), (p2.X >> 17, p2.Z >> 17));
        Assert.Equal((10, 6), (node.Row, node.Column));

        var second = flow.SecondCamera with { Yaw = 180.0 };
        level.RenderSplit(flow.Camera, second);
        var passes = level.LastSplitPasses;
        var (firstZ, firstX) = passes[0]!.CellOrigin;
        var (secondZ, secondX) = passes[1]!.CellOrigin;
        Assert.Equal((3, 2), (firstZ, firstX));
        Assert.Equal((5, 8), (secondZ, secondX));
        Assert.True((uint)(node.Row - secondX) < 5 && (uint)(node.Column - secondZ) < 5, "node is outside player 2's window");
        Assert.True(node.Row - firstX >= 5 + 1, "node is not at least one cell outside player 1's window");

        Assert.DoesNotContain(passes[0]!.SceneNodes, n => n.Id == Node);
        Assert.Contains(passes[1]!.SceneNodes, n => n.Id == Node && n.Drawn);
        // gRunSessionFrame.c:315 re-selects player 1's view: the node diagnostics are pass 0's again.
        Assert.Equal(passes[0]!.SceneNodes, level.SceneNodePasses);
        Assert.Equal(passes[0]!.DrawnSceneProps, level.DrawnSceneProps);
        var shown = Snapshot(level.Rgb);

        var hide = new byte[] { 0x03, Node >> 8, Node & 0xFF, 0x80 | 0x1B, 0x80, 0x3E, 0 };
        RpnsScriptVm.Execute(hide, level.PurchasePads!.VmState);
        Assert.True(level.SceneNodeStateOf(Node)!.Hidden);
        level.RenderSplit(flow.Camera, second);
        Assert.DoesNotContain(level.LastSplitPasses[1]!.SceneNodes, n => n.Id == Node);
        var hidden = Snapshot(level.Rgb);

        int left = 0, right = 0;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int o = (y * W + x) * 3;
                if (shown[o] == hidden[o] && shown[o + 1] == hidden[o + 1] && shown[o + 2] == hidden[o + 2]) continue;
                if (x < Half) left++;
                else right++;
            }
        Assert.True(left == 0, $"node {Node} changed {left} pixels of player 1's sub-screen [0, 0xA0)");
        Assert.True(right > 0, $"node {Node} draws no pixel in player 2's sub-screen [0xA0, 0x140)");
    }

    [ConftFact]
    public void SplitRenderingNeedsTheSecondPlayerAndTheSoftwarePath()
    {
        var solo = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 2);
        Assert.Throws<InvalidOperationException>(() => solo.Level!.RenderSplit(solo.Camera, solo.Camera));
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        flow.Level!.Sink = new NullSink();
        Assert.Throws<InvalidOperationException>(() => flow.Level.RenderSplit(flow.Camera, flow.SecondCamera));
    }

    private sealed class NullSink : IPrimitiveSink
    {
        public void TexturedTriangle(int x0, int y0, int u0, int v0, byte r0, byte g0, byte b0,
            int x1, int y1, int u1, int v1, byte r1, byte g1, byte b1,
            int x2, int y2, int u2, int v2, byte r2, byte g2, byte b2,
            ushort tpage, ushort clut, bool semi) { }
        public void FlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2, byte r, byte g, byte b) { }
        public void SemiTransparentFlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte r, byte g, byte b, int abr) { }
    }
}
