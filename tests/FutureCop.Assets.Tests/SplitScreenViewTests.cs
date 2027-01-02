using System.Security.Cryptography;
using FcMainMenu;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The two-player frame draws player 2's view next to player 1's. gRunSessionFrame.c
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

    // Recover A from the rendered right axis (cos A, 0, -sin A), not from the yaw helper.
    private static int ViewYaw(Gte.Mat view) =>
        (int)Math.Round(Math.Atan2(-view.W[6], view.W[0]) * 4096 / Math.Tau) & 0xFFF;

    [ConftFact]
    public void OrbitPresetSuppliesYawBeforeTheFirstCameraRecord()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        var camera = new LevelCamera(Yaw: 45, PresetState: 2);
        Assert.False(scene.ChaseCamera.HasCamera);
        scene.Render(camera);
        Assert.Equal(0x200, ViewYaw(scene.LastView!.Value)); // Turn(45 - 90)
    }

    [ConftFact]
    public void SoloAndSplitDrawTheListenerYawOfEachLiveRecord()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        var p2 = level.SecondPlayer!;
        // P2 spawns at heading 0x800, where A and -A coincide. Before the negative-heading start the phantom spawn wall
        // push (zero func_800518A8 corner history) snapped P2 to 0x808; now P2 is turned through the
        // host's own port-1 pad (MenuFlow.Advance, P2 Right held) and both cameras then settle.
        Assert.Equal(0x800, p2.Angle);
        for (int i = 0; i < 3; i++)
            flow.Advance(FrameSeconds, PadButtons.None, AnalogPad.Digital, PadButtons.Right);
        for (int i = 0; i < 30; i++) flow.Advance(FrameSeconds);
        Assert.NotEqual(0, p2.Angle & 0x7FF);
        var first = flow.Camera with { Yaw = 17, PresetState = 2 };
        var second = flow.SecondCamera with { Yaw = 133, PresetState = 3 };
        int a = level.ChaseCamera.CameraYaw & 0xFFF;
        int b = level.SecondChaseCamera.CameraYaw & 0xFFF;
        Assert.NotEqual(a, b);
        Assert.NotEqual(0, b & 0x7FF); // distinguishes A from -A
        Assert.NotEqual(a, (int)Math.Round(-first.ResolvePreset().Yaw * 4096 / 360) & 0xFFF);
        Assert.NotEqual(b, (int)Math.Round(-second.ResolvePreset().Yaw * 4096 / 360) & 0xFFF);

        level.Render(first);
        Assert.Equal(a, ViewYaw(level.LastView!.Value));
        Assert.Equal(a, level.ActiveSoundListener.Angle);
        level.RenderSplit(first, second);
        Assert.Equal(a, ViewYaw(level.LastSplitPasses[0]!.View));
        Assert.Equal(b, ViewYaw(level.LastSplitPasses[1]!.View));
        Assert.Equal(a, level.ActiveSoundListener.Angle);
        Assert.Equal(b, level.ActiveSecondSoundListener(p2).Angle);
        var both = Snapshot(level.Rgb);
        level.RenderSplit(first with { Yaw = 71 }, second with { Yaw = 51 });
        Assert.Equal(both, level.Rgb);
    }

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
        // The players stand apart and face differently; neither camera shakes, so replay each
        // record's yaw through the old solo orbit path as an independent geometry reference.
        Assert.NotEqual((level.MechWorld.X, level.MechWorld.Z), (p2.X, p2.Z));
        Assert.NotEqual(level.Walker!.Angle, p2.Angle);
        Assert.Equal(0, level.ChaseCamera.Shake);
        Assert.Equal(0, level.SecondChaseCamera.Shake);
        Assert.True(level.ChaseCamera.HasCamera && level.SecondChaseCamera.HasCamera);

        var cameras = new[] { flow.Camera, flow.SecondCamera };
        var origins = new[] { level.MechWorld, (p2.X, p2.Y, p2.Z) };
        var records = new[] { level.ChaseCamera, level.SecondChaseCamera };
        var views = new Gte.Mat[2];
        for (int v = 0; v < 2; v++)
        {
            Assert.Equal(0, cameras[v].PresetState);
            // PR #90 r1 Finding 1: rebuild the retail view independently from the pass's own
            // record words (gSetCameraRotation.c:49-53 -> gBuildRotationMatrix + gBuildViewMatrix,
            // gSetCameraPosition.c:54-59 -> -gMulMatrixVector(matrix, eye - origin)).
            var record = records[v];
            views[v] = RecordDrivenDrawnViewTests.RetailViewMatrix(
                record.CameraYaw, record.CameraPitch, record.Eye, origins[v]);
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
            var eye = records[v].Eye;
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
        var p1 = level.Walker!;
        var p2 = level.SecondPlayer!;
        // Record-driven camera: re-place both records at their spawn state first. PlaceAtSpawn is a pure
        // function of the pose, so the turn/restore arms below restore the record exactly; the
        // settled record carries sight-line-probe state (slot, eased pitch) that a spawn placement
        // cannot reproduce, and since the record-driven camera the drawn view reads the record's eased pitch and
        // boom, so that state is visible in the frame.
        level.ChaseCamera.PlaceAtSpawn(p1.X, p1.Y, p1.Z, p1.Angle);
        level.SecondChaseCamera.PlaceAtSpawn(p2.X, p2.Y, p2.Z, p2.Angle);
        int yaw1 = level.ChaseCamera.CameraYaw;
        int yaw2 = level.SecondChaseCamera.CameraYaw;

        level.RenderSplit(first, second);
        var both = Snapshot(level.Rgb);
        Assert.True(NonBlankPixels(both, 0, Half) > 1000, "left sub-screen is empty");
        Assert.True(NonBlankPixels(both, Half, W) > 1000, "right sub-screen is empty");

        level.SecondChaseCamera.PlaceAtSpawn(p2.X, p2.Y, p2.Z, yaw2 + 0x400);
        level.RenderSplit(first, second);
        var secondTurned = Snapshot(level.Rgb);
        Assert.True(SameColumns(both, 0, secondTurned, 0, Half), "player 2's pass changed the left sub-screen");
        Assert.False(SameColumns(both, Half, secondTurned, Half, Half), "player 2's camera does not reach the right sub-screen");

        level.SecondChaseCamera.PlaceAtSpawn(p2.X, p2.Y, p2.Z, yaw2);
        level.ChaseCamera.PlaceAtSpawn(p1.X, p1.Y, p1.Z, yaw1 + 0x400);
        level.RenderSplit(first, second);
        var firstTurned = Snapshot(level.Rgb);
        Assert.True(SameColumns(both, Half, firstTurned, Half, Half), "player 1's pass changed the right sub-screen");
        Assert.False(SameColumns(both, 0, firstTurned, 0, Half), "player 1's camera does not reach the left sub-screen");

        level.ChaseCamera.PlaceAtSpawn(p1.X, p1.Y, p1.Z, yaw1);
        level.RenderSplit(first, second);
        Assert.True(both.AsSpan().SequenceEqual(level.Rgb), "the restored records did not restore the frame");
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
        scene.SfxMixer = new SoundMixer(); // the host's mixer: the VAGB upload completes the load
        scene.AttachWalker(new MechBody { X = 0x200000, Y = 0, Z = 0x200000, Form = 0 });
        scene.EnableSecondPlayer();
        // tTOS entry 3 owns the mission's first CANM pair under the read callback's RVWS stop
        // (gCompleteModuleBufferRead, func_80028918); the earlier 0x2A attribution crossed streams.
        scene.PurchasePads!.VmState.EventRing.Append(0x03);
        scene.AdvanceSplitFrame(1, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        scene.AdvanceSplitFrame(1, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.True(scene.FrameSwitch);
        var beforeDisplay = new byte[W * H * 3];
        Array.Fill(beforeDisplay, Sentinel);
        Assert.True(scene.PaintPortraitPanel(beforeDisplay, 0));
        Assert.True(scene.PaintPortraitPanel(beforeDisplay, 1));
        Assert.All(beforeDisplay, b => Assert.Equal(Sentinel, b));
        scene.AdvanceSplitFrame(1, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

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
    /// T5: pin the solo frame with both live and legacy yaw. The digests were recorded on base 96656df (before the second-player view delivery)
    /// from the same menu session, frame and host call, and re-pinned for todo 246: the level now
    /// draws every func_80019668 value from one primary stream, so the Sky Captain's patrol draws
    /// follow the load and map-zone draws. A per-draw probe of these 30 frames puts every draw in its
    /// retail phase; one generator per consumer gives back A12B49C4.../06730FB5....
    ///
    /// Re-pinned for todo 245: the HUD text is now the mission's font bank (gDrawAlignedString
    /// func_80049100 -> gEmitFontGlyphSprite func_80048F98) instead of the port's 3x5 table with its
    /// 4-pixel advance, so the label and the score/counter rows change. The HUD's contribution is
    /// confined to those bands: painting the same 3D frame with and without the bank differs in 342
    /// pixels, all inside y 18..66 (score and counter rows), y 73..84 (objective label) and
    /// y 0xD6..0xE2 (slot counts); the tile/face/cell counters and the 3D hashes of
    /// LevelSceneRasterGoldenTests are unchanged.
    /// Re-pinned for the HUD partner line and objective label: spawn sets <c>+0xA4 = 0</c> and <c>+0xAE = 900</c>
    /// (<c>gResetActorAndPlaceView.c:243,247</c>), which <c>gUpdateChaseCamera.c:339-351</c> counts
    /// down each tick (at 30 frames / 0.99 s, <c>+0xAE = 603 &gt; 0</c>), so
    /// <c>gDrawInGameHud.c:204-208</c> paints <c>"Standard Camera"</c> at <c>(12, 74)</c>. Comparing
    /// this exact 30-frame CONFT render with the label gate on vs. forced off (<c>Cooldown = 0</c>)
    /// differs in 161 pixels for both yaws, all inside <c>x 13..83, y 76..82</c> (inside the
    /// <c>y 73..84</c> objective-label band, nowhere else); forcing the gate off restores all four
    /// previous digests byte-for-byte, and <c>TilePackets</c>/<c>MechFaces</c>/<c>VisibleCells</c>
    /// are unchanged.
    /// Re-pinned for the negative-heading start: the spawn reset stores the func_800518A8 wall-test corners
    /// (<c>gResetCompoundEntityAnimation.c:142</c>, <c>gUpdateMorphBounds.c:129-130</c>), so the first
    /// <c>gTestFootprintEdges</c> ray no longer starts at the world origin and the phantom +0x24000 X
    /// push of the walker is gone; the chase-yaw frame draws 262 instead of 259 tile packets. Zeroing
    /// only that history gives back all four previous digests and counts.
    /// Re-pinned for todo 312: the Captain's strategy level is now the session round word, 0 on this
    /// fresh 1P session (gGameMain.c:207, gInitStrategicDrone.c:134-139), instead of the former fixed
    /// level 4; round 0 skips the (rng &amp; 3) spawn draw (:216-217) and seeds no Captain stock
    /// (:228-233). Forcing level 4 through <c>LevelScene.CaptainStrategyLevelOverride</c> on the same
    /// menu session gives back all four previous digests (9CA4215F/E855DAA2/BC03252F/59FE3EA0); the
    /// tile/face/cell counts are unchanged.
    /// Re-pinned for PR #90 r1 Finding 1: the drawn view is now built directly from the record's
    /// retail rotation (<c>gBuildRotationMatrix</c> / <c>gBuildViewMatrix</c>) and retail eye
    /// (<see cref="ChaseCameraState.Eye"/>, <c>gComputeCameraEye.c</c> + <c>gSetCameraPosition.c</c>),
    /// so the live frame moves to FE268D25/1D65B9A6 with counts (307, 172, 7) and eye
    /// (581632, 59264, 676033). The test keeps four arms: live retail C eye, then
    /// <c>UseBoomApproximationForTests</c> restoring the intermediate 310 radial-boom approximation
    /// (4E073AFB/86CF60D0, counts (153, 158, 5)), then <c>UseOrbitElevationAndBoomForTests</c>
    /// restoring the pre-310 caller elevation/boom with record yaw (620B3788/29758818, counts
    /// (262, 187, 4)), then <c>UseOrbitYawForTests</c> restoring the pre-239 orbit view
    /// (1D961187/4217B2C2, counts (265, 162, 4)).
    /// Re-pinned for todo 316 (N2): <c>LevelScene.EnableMechMovement</c> now places the spawn eye
    /// and seeds <c>FollowHeight</c> (+0xD4) at the pre-lift <c>gGetGroundHeight</c> height
    /// (<c>gResetActorAndPlaceView.c:250,287</c>, 7424 on CONFT) instead of the post-<c>+0x200</c>
    /// <c>body.Y</c> (7936), and <c>gSpringFollowHeight</c>'s deadzone holds <c>FollowHeight</c> at
    /// 7424 across 30 idle frames so the live eye shifts to (581632, 59008, 675571) and the live
    /// frame moves to 571236C3/C336A3CC with counts (292, 171, 7). Setting
    /// <c>UseLiftedSpawnEyeForTests</c> reproduces the pre-316 frame (FE268D25/1D65B9A6, counts
    /// (307, 172, 7)) byte for byte in the same replay.
    /// </summary>
    [ConftFact]
    public void SoloFrameIsByteIdenticalToTheRecordedBase()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 2);
        for (int i = 0; i < 30; i++) flow.Advance(FrameSeconds);
        Assert.Null(flow.Level!.SecondPlayer);
        var bgrx = new byte[W * H * 4];
        flow.RenderScene(bgrx, 1);
        // Todo 316 N2, live retail C eye with pre-lift gGetGroundHeight spawn height (7424):
        Assert.Equal(flow.Level.ChaseCamera.Eye, flow.Level.Eye);
        Assert.Equal("571236C3A000F490A3A104C23C7E1B200DF8F79F43AB3469802226E3AA9A7A1D",
            Convert.ToHexString(SHA256.HashData(flow.Level.Rgb)));
        Assert.Equal("C336A3CC05AD93DE6C85841459E1E267D85E3D2A210C17DDA5381BB137AB59CD",
            Convert.ToHexString(SHA256.HashData(bgrx)));
        Assert.Equal((292, 171, 7), (flow.Level.TilePackets, flow.Level.MechFaces, flow.Level.VisibleCells));
        // Todo 316 N2 attribution: restoring the post-lift spawn eye (body.Y = 7936) reproduces
        // the pre-316 live retail C eye frame byte for byte in the same replay.
        var liftedFlow = new MenuFlow(Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "FE.MIS"),
            SceneKind.Level, TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        liftedFlow.LevelCreated += s => s.UseLiftedSpawnEyeForTests = true;
        liftedFlow.HandleKey(116); liftedFlow.HandleKey(116);
        for (int k = 0; k < 5; k++) liftedFlow.HandleKey(36);
        for (int i = 0; i < 30; i++) liftedFlow.Advance(FrameSeconds);
        liftedFlow.RenderScene(bgrx, 1);
        Assert.Equal(liftedFlow.Level!.ChaseCamera.Eye, liftedFlow.Level.Eye);
        Assert.Equal("FE268D252AD5CFFF99B509DE1F954E3799FD8658FA8D0AA9ACC9C8638E012799",
            Convert.ToHexString(SHA256.HashData(liftedFlow.Level.Rgb)));
        Assert.Equal("1D65B9A681BCC21EC4F90AA1D54CAB019ADCA5EFB96E3BFC9FC6782D012218B4",
            Convert.ToHexString(SHA256.HashData(bgrx)));
        Assert.Equal((307, 172, 7), (liftedFlow.Level.TilePackets, liftedFlow.Level.MechFaces, liftedFlow.Level.VisibleCells));
        // PR #90 r1 Finding 1 attribution: restoring the intermediate 310 radial-boom approximation
        // reproduces the pre-r1 frame byte for byte in the same replay.
        flow.Level.UseBoomApproximationForTests = true;
        flow.RenderScene(bgrx, 1);
        Assert.Equal("4E073AFB119E8C27B93EDB0700B2656A170FFFAB42CABF446BF79659064CF151",
            Convert.ToHexString(SHA256.HashData(flow.Level.Rgb)));
        Assert.Equal("86CF60D08AAF75E28838485F41019C64B88E48E71957FD230B719E6C6181AF72",
            Convert.ToHexString(SHA256.HashData(bgrx)));
        Assert.Equal((153, 158, 5), (flow.Level.TilePackets, flow.Level.MechFaces, flow.Level.VisibleCells));
        flow.Level.UseBoomApproximationForTests = false;
        // Record-driven camera attribution: restoring only the caller's elevation and boom (record yaw kept)
        // reproduces the pre-record-driven frame byte for byte in the same replay.
        flow.Level.UseOrbitElevationAndBoomForTests = true;
        flow.RenderScene(bgrx, 1);
        Assert.Equal("620B3788754F0EB0D8A0F9A8F413F316543142A50F4948DD72A41DC4FA140F02",
            Convert.ToHexString(SHA256.HashData(flow.Level.Rgb)));
        Assert.Equal("29758818FD6BABDEBF362E888DA7F2619B34E832D1A1231B2EBD60583AB762EC",
            Convert.ToHexString(SHA256.HashData(bgrx)));
        Assert.Equal((262, 187, 4), (flow.Level.TilePackets, flow.Level.MechFaces, flow.Level.VisibleCells));
        // Todo 239 attribution: the orbit control restores the caller yaw as well (30 degrees),
        // the pre-239 frame.
        flow.Level.UseOrbitYawForTests = true;
        flow.RenderScene(bgrx, 1);
        Assert.Equal("1D9611875A945A9A26D357D12CEA27C66B7FC661363AAAEBAB786A247E0F4D35",
            Convert.ToHexString(SHA256.HashData(flow.Level.Rgb)));
        Assert.Equal("4217B2C22EF7E1C1DF02A444621024C56FB34A6FBAAFAC7B3DDCD984DBF37B91",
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
    /// T6b: the frame the host hands to the window is the split frame of gRunSessionFrame.c:236-313:
    /// each sub-screen is drawn from its own player's camera and carries its own slot's
    /// gDrawInGameHud. Tilting player 1's camera record moves the left sub-screen only, tilting
    /// player 2's moves the right one only, so a solo frame or the same camera in both passes
    /// cannot pass; the armour gauge of each half reads that player's own entity +0x1C
    /// (80058210.c:101, gDrawInGameHud), so halving one player's health repaints only that
    /// player's half and slot 0's HUD in both halves cannot pass either. Record-driven camera: once a pass has
    /// its camera record the caller's orbit elevation and distance no longer reach the drawn view
    /// (the record's eased pitch and boom do), so mutating the caller cameras leaves the frame
    /// byte-identical and only a record tilt moves a half.
    /// </summary>
    [ConftFact]
    public void HostFrameDrawsEachPlayersOwnViewAndHud()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        var bgrx = new byte[W * H * 4];
        void Draw() => flow.RenderScene(bgrx, 1);
        // Record-driven camera: re-place both records at their spawn state first. PlaceAtSpawn is a pure
        // function of the pose, so the tilt/restore arms below are exact; the settled record
        // carries sight-line-probe state (slot, eased pitch) that a spawn placement cannot
        // reproduce and that the record-driven drawn view now shows in the frame.
        level.ChaseCamera.PlaceAtSpawn(level.Walker!.X, level.Walker.Y, level.Walker.Z, level.Walker.Angle);
        level.SecondChaseCamera.PlaceAtSpawn(level.SecondPlayer!.X, level.SecondPlayer.Y, level.SecondPlayer.Z, level.SecondPlayer.Angle);
        Draw();
        var both = Snapshot(level.Rgb);
        Assert.True(NonBlankPixels(both, 0, Half) > 1000, "left sub-screen is empty");
        Assert.True(NonBlankPixels(both, Half, W) > 1000, "right sub-screen is empty");

        var first = flow.Camera;
        var second = flow.SecondCamera;
        // The caller's orbit elevation and distance are inert once the pass has its record; a
        // fallback to them (the pre-record-driven behaviour) fails this arm.
        flow.Camera = first with { Elevation = first.Elevation + 15, Distance = first.Distance + 0x400 };
        flow.SecondCamera = second with { Elevation = second.Elevation + 15, Distance = second.Distance + 0x400 };
        Draw();
        Assert.True(both.AsSpan().SequenceEqual(level.Rgb),
            "the caller's orbit elevation/distance reached a pass that has a camera record");
        flow.Camera = first;
        flow.SecondCamera = second;

        // Tilting a player's own record through the production camera update moves only that
        // player's sub-screen, and restoring the record restores the frame byte for byte.
        TiltChaseRecord(level.ChaseCamera, level.Walker!, 4, 0x1AE);
        Draw();
        var firstTilted = Snapshot(level.Rgb);
        Assert.False(SameColumns(both, 0, firstTilted, 0, Half),
            "player 1's record pitch does not reach the left sub-screen");
        Assert.True(SameColumns(both, Half, firstTilted, Half, Half),
            "player 1's record pitch reached the right sub-screen");
        TiltChaseRecord(level.ChaseCamera, level.Walker!, 0, 0x14A);
        Draw();
        Assert.True(both.AsSpan().SequenceEqual(level.Rgb), "restoring player 1's record did not restore the frame");

        TiltChaseRecord(level.SecondChaseCamera, level.SecondPlayer!, 4, 0x1AE);
        Draw();
        var secondTilted = Snapshot(level.Rgb);
        Assert.False(SameColumns(both, Half, secondTilted, Half, Half),
            "player 2's record pitch does not reach the right sub-screen");
        Assert.True(SameColumns(both, 0, secondTilted, 0, Half),
            "player 2's record pitch reached the left sub-screen");
        TiltChaseRecord(level.SecondChaseCamera, level.SecondPlayer!, 0, 0x14A);
        Draw();
        Assert.True(both.AsSpan().SequenceEqual(level.Rgb), "restoring player 2's record did not restore the frame");

        short secondHealth = level.SecondPlayerUnit!.Health;
        Assert.True(secondHealth > 2, "player 2 has no health word to halve");
        level.SecondPlayerUnit.Health = (short)(secondHealth / 2);
        Draw();
        var secondHurt = Snapshot(level.Rgb);
        Assert.False(SameColumns(both, Half, secondHurt, Half, Half),
            "player 2's health does not reach the right half's HUD");
        Assert.True(SameColumns(both, 0, secondHurt, 0, Half),
            "player 2's health reached the left half's HUD");
        level.SecondPlayerUnit.Health = secondHealth;

        short firstHealth = level.PlayerUnit!.Health;
        Assert.True(firstHealth > 2, "player 1 has no health word to halve");
        level.PlayerUnit.Health = (short)(firstHealth / 2);
        Draw();
        var firstHurt = Snapshot(level.Rgb);
        Assert.False(SameColumns(both, 0, firstHurt, 0, Half),
            "player 1's health does not reach the left half's HUD");
        Assert.True(SameColumns(both, Half, firstHurt, Half, Half),
            "player 1's health reached the right half's HUD");
        level.PlayerUnit.Health = firstHealth;

        Draw();
        Assert.True(both.AsSpan().SequenceEqual(level.Rgb), "the restored frame differs from the first one");
    }

    /// <summary>
    /// T7: kind-0x5E periodic particle point tiles are drawn in both split passes (todo 213).
    /// The CONFT fire replay spawns live emitters through the production path; player 2 stands at a
    /// distinct ground position nearby so both passes see the emitters from their own pass origin.
    /// Pass 0 draws tiles in the left half [0, 0xA0) and pass 1 in the right half [0xA0, 0x140),
    /// each projected with pass OFX (0x50 &lt;&lt; 16), pass width (0xA0), and pass origin, offset
    /// once by pass.OffsetX and clipped to its own draw area. Solo render stays byte-identical.
    /// </summary>
    [ConftFact]
    public void PointTilesAreDrawnInBothSplitPasses()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        var p1 = level.Walker!;
        var p2 = level.SecondPlayer!;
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

        // Place player 2 at a distinct ground position near player 1's emitters so both split
        // passes see the live kind-0x5E emitters from different pass origins.
        p2.X = p1.X + 0x2000;
        p2.Z = p1.Z - 0x2000;
        p2.Y = LevelGround.Height(level.Map, p2.X, 0x100000, p2.Z, out _);
        p2.Angle = p1.Angle;
        level.SecondChaseCamera.PlaceAtSpawn(p2.X, p2.Y, p2.Z, p2.Angle);
        flow.Advance(1.0 / 60.0, PadButtons.None, AnalogPad.Digital);
        Assert.NotEqual(level.MechWorld, (p2.X, p2.Y, p2.Z));

        level.Render(flow.Camera);
        Assert.True(level.PeriodicParticleTiles > 0, "the solo projection queues no tile: the check would be vacuous");
        var soloBeforeSplit = Snapshot(level.Rgb);
        int soloTilesBefore = level.PeriodicParticleTiles;
        var soloListBefore = level.LastPointTiles.ToArray();

        level.PointTileRasterSuppressed = true;
        level.RenderSplit(flow.Camera, flow.SecondCamera);
        var withoutTiles = Snapshot(level.Rgb);

        level.PointTileRasterSuppressed = false;
        level.RenderSplit(flow.Camera, flow.SecondCamera);
        var withTiles = Snapshot(level.Rgb);

        var pass0 = level.LastSplitPasses[0]!;
        var pass1 = level.LastSplitPasses[1]!;
        Assert.True(pass0.PeriodicParticleTiles > 0, "pass 0 queued no point tiles");
        Assert.True(pass1.PeriodicParticleTiles > 0, "pass 1 queued no point tiles");

        // Pass 1 is the last pass executed, so LastPointTiles holds pass 1's pass-local tiles.
        Assert.Equal(pass1.PeriodicParticleTiles, level.LastPointTiles.Count);
        Assert.All(level.LastPointTiles, t =>
        {
            Assert.InRange(t.X, 0, Half - 1);
            Assert.InRange(t.Y, 0, LevelScene.Height - 1);
            Assert.True(t.Sz3 >= 0x41);
        });

        // Recompute pass 1's tiles independently from the live emitters with pass 1's Origin, OFX
        // and sub-screen width, and confirm it differs from using player 1's MechWorld origin.
        var expectedPass1 = RecomputePointTiles(level.PeriodicEmitters, pass1.Pass.Origin,
            pass1.View, pass1.Pass.Ofx, Half);
        var wrongOriginPass1 = RecomputePointTiles(level.PeriodicEmitters, level.MechWorld,
            pass1.View, pass1.Pass.Ofx, Half);
        Assert.Equal(expectedPass1, level.LastPointTiles.Select(t => (t.X, t.Y, t.Sz3)).ToList());
        Assert.False(wrongOriginPass1.SequenceEqual(expectedPass1),
            "pass 1 matches MechWorld origin: the origin check would be vacuous");

        // Attribute every changed pixel between suppressed and unsuppressed split frames:
        // pass 0 writes in [0, 0xA0) and pass 1 writes in [0xA0, 0x140) with one +0xA0 offset.
        var pass1LastTile = new Dictionary<(int X, int Y), uint>();
        foreach (var (t, _) in level.LastPointTiles.Select((t, i) => (t, i))
                     .OrderByDescending(p => p.t.Key).ThenBy(p => p.i))
        {
            Assert.False(t.Semi);
            for (int y = t.Y; y < t.Y + t.Size && y < H; y++)
                for (int x = t.X + Half; x < t.X + Half + t.Size && x < W; x++)
                    if (x >= Half) pass1LastTile[(x, y)] = t.Colour;
        }

        int changedLeft = 0, changedRight = 0;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int o = (y * W + x) * 3;
                if (withoutTiles[o] == withTiles[o] && withoutTiles[o + 1] == withTiles[o + 1] && withoutTiles[o + 2] == withTiles[o + 2])
                    continue;
                if (x < Half)
                {
                    changedLeft++;
                }
                else
                {
                    changedRight++;
                    Assert.True(pass1LastTile.TryGetValue((x, y), out uint colour),
                        $"right-half pixel ({x},{y}) changed outside pass 1's OffsetX-shifted tiles");
                    Assert.Equal(colour, (uint)((withTiles[o] << 16) | (withTiles[o + 1] << 8) | withTiles[o + 2]));
                }
            }
        Assert.True(changedLeft > 0, $"expected point-tile pixels in [0, 0xA0), got {changedLeft}");
        Assert.True(changedRight > 0, $"expected point-tile pixels in [0xA0, 0x140), got {changedRight}");

        // Solo render after split stays byte-identical.
        level.Render(flow.Camera);
        Assert.Equal(soloTilesBefore, level.PeriodicParticleTiles);
        Assert.Equal(soloListBefore, level.LastPointTiles);
        Assert.Equal(SHA256.HashData(soloBeforeSplit), SHA256.HashData(level.Rgb));
    }

    private static List<(int X, int Y, int Sz3)> RecomputePointTiles(
        IReadOnlyList<PeriodicParticleEmitter> emitters, (int X, int Y, int Z) origin,
        Gte.Mat view, int ofx, int width)
    {
        var identity = new[] { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 };
        var result = new List<(int X, int Y, int Sz3)>();
        foreach (var emitter in emitters)
        {
            if ((emitter.Flags0F & 8) != 0) continue;
            Gte.Loaded? blockMatrix = null;
            if ((emitter.Flags1A & 0x100) != 0)
            {
                int[] block = emitter.HasOwner ? emitter.OwnerBlock : emitter.Matrix;
                int bx = block[9], by = block[10], bz = block[11];
                if (MechMath.VectorLength3D(unchecked(bx - origin.X), unchecked(by - origin.Y), unchecked(bz - origin.Z)) > SpawnTableFactory.PlayerRange)
                    continue;
                blockMatrix = Gte.Load(ScriptRender.Compose(
                    new Gte.Mat(block[..9], unchecked(bx - origin.X), unchecked(by - origin.Y), unchecked(bz - origin.Z)), view));
            }
            for (var node = emitter.ActiveHead; node is not null; node = node.Next)
            {
                (int X, int Y, int Z)? tile = blockMatrix is { } placed
                    ? LevelScene.ProjectPointTile(placed, node.X4, node.Y6, node.Z8, ofx, width)
                    : LevelScene.ProjectPointTile(Gte.Load(ScriptRender.Compose(
                        new Gte.Mat(identity,
                            ((unchecked(emitter.PosX + (node.X4 << 4)) - origin.X) >> 4) << 4,
                            ((unchecked(emitter.PosY + (node.Y6 << 4)) - origin.Y) >> 4) << 4,
                            ((unchecked(emitter.PosZ + (node.Z8 << 4)) - origin.Z) >> 4) << 4), view)),
                        ofx: ofx, width: width);
                if (tile is { } t) result.Add(t);
            }
        }
        return result;
    }

    /// <summary>
    /// T7b: split-pass point tiles match the shifted pass when players coincide, reject only at the
    /// retail <c>sltiu 0x140</c> / <c>sltiu 0xF0</c> bounds of <c>func_80044260</c>
    /// (<c>gDrawObjectPointTiles.c:218,221</c>, no <c>gPlayerCount</c> branch), clip wide tiles to each
    /// sub-screen's draw area [0, 0xA0) / [0xA0, 0x140), and cull Flags1A &amp; 0x100 emitters against
    /// the pass origin.
    /// </summary>
    [ConftFact]
    public void SplitPassPointTilesMatchShiftedPassAndClipToDrawArea()
    {
        // 1. Coincident players with live CONFT emitters: right sub-screen is left shifted by 0xA0.
        var flow = SplitSession();
        var level = flow.Level!;
        var p1 = level.Walker!;
        var p2 = level.SecondPlayer!;
        for (int f = 0; f < 120; f++)
        {
            PadButtons b = PadButtons.Up;
            int cycle = f % 120;
            if (cycle is >= 30 and < 60) b |= PadButtons.Right;
            else if (cycle is >= 90 and < 120) b |= PadButtons.Left;
            if ((f % 40) < 12) b |= PadButtons.Square;
            flow.Advance(1.0 / 60.0, b, AnalogPad.Digital);
        }
        (p2.X, p2.Y, p2.Z, p2.Angle) = (p1.X, p1.Y, p1.Z, p1.Angle);
        level.ChaseCamera.PlaceAtSpawn(p1.X, p1.Y, p1.Z, p1.Angle);
        level.SecondChaseCamera.PlaceAtSpawn(p1.X, p1.Y, p1.Z, p1.Angle);
        flow.Advance(FrameSeconds);
        (p2.X, p2.Y, p2.Z, p2.Angle) = (p1.X, p1.Y, p1.Z, p1.Angle);
        // Re-place both camera records at the coincident pose after Advance (rival push during the
        // frame nudges their eyes slightly apart, which the retail C-eye drawn view now honours).
        level.ChaseCamera.PlaceAtSpawn(p1.X, p1.Y, p1.Z, p1.Angle);
        level.SecondChaseCamera.PlaceAtSpawn(p2.X, p2.Y, p2.Z, p2.Angle);

        level.PointTileRasterSuppressed = true;
        level.RenderSplit(flow.Camera, flow.Camera);
        var noTiles = Snapshot(level.Rgb);
        level.PointTileRasterSuppressed = false;
        level.RenderSplit(flow.Camera, flow.Camera);
        var withTiles = Snapshot(level.Rgb);

        Assert.True(level.LastSplitPasses[0]!.PeriodicParticleTiles > 0);
        Assert.Equal(level.LastSplitPasses[0]!.PeriodicParticleTiles, level.LastSplitPasses[1]!.PeriodicParticleTiles);
        Assert.True(SameColumns(withTiles, 0, withTiles, Half, Half),
            "coincident split frame with live point tiles differs between left and right sub-screens");
        int leftTilePixels = 0;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < Half; x++)
            {
                int l = (y * W + x) * 3, r = (y * W + x + Half) * 3;
                bool lChanged = noTiles[l] != withTiles[l] || noTiles[l + 1] != withTiles[l + 1] || noTiles[l + 2] != withTiles[l + 2];
                bool rChanged = noTiles[r] != withTiles[r] || noTiles[r + 1] != withTiles[r + 1] || noTiles[r + 2] != withTiles[r + 2];
                Assert.Equal(lChanged, rChanged);
                if (lChanged) leftTilePixels++;
            }
        Assert.True(leftTilePixels > 0);

        // 2. ProjectPointTile split OFX 0x50 vs solo OFX 0xA0, same reject bound 0x140 in both
        //    (gDrawObjectPointTiles.c:218 sltiu 0x140), so a split column in [0xA0, 0x140) is queued.
        var identity = new short[] { 0x1000, 0, 0, 0, 0x1000, 0, 0, 0, 0x1000 };
        var splitCenter = LevelScene.ProjectPointTile(new Gte.Loaded(identity, 0, 0, 0x200),
            ofx: LevelScene.SplitOfx, width: LevelScene.SubScreenWidth);
        Assert.Equal((0x50, 0x78, 0x200), splitCenter);
        Assert.Equal((0xA0, 0x78, 0x200), LevelScene.ProjectPointTile(new Gte.Loaded(identity, 0, 0, 0x200),
            ofx: 0xA0 << 16, width: LevelScene.Width));
        Assert.Equal((0xA0, 0x78, 0x200), LevelScene.ProjectPointTile(new Gte.Loaded(identity, 0x50, 0, 0x200),
            ofx: LevelScene.SplitOfx, width: LevelScene.SubScreenWidth));
        Assert.Equal((0x13F, 0x78, 0x200), LevelScene.ProjectPointTile(new Gte.Loaded(identity, 0xEF, 0, 0x200),
            ofx: LevelScene.SplitOfx, width: LevelScene.SubScreenWidth));
        Assert.Null(LevelScene.ProjectPointTile(new Gte.Loaded(identity, 0xF0, 0, 0x200),
            ofx: LevelScene.SplitOfx, width: LevelScene.SubScreenWidth));
        Assert.Null(LevelScene.ProjectPointTile(new Gte.Loaded(identity, 0xA0, 0, 0x200),
            ofx: 0xA0 << 16, width: LevelScene.Width));

        // 3. Draw-area clip at 0xA0 and 0x140 + Flags1A & 0x100 pass-origin culling/placement.
        var clipFlow = SplitSession();
        var scene = clipFlow.Level!;
        // Record-driven camera: this arm pins point-tile projection and clipping against a controlled caller
        // camera; once a record exists the drawn view takes elevation and boom from the record, so
        // the arm restores the caller elevation and boom through the attribution switch (the record
        // yaw still drives, as before the record-driven camera).
        scene.UseOrbitElevationAndBoomForTests = true;
        scene.DrawMech = false;
        scene.ScenePropsDisabled = true;
        scene.TerrainSignsDisabled = true;
        var sp2 = scene.SecondPlayer!;
        // Both clip probes use the same +Z basis and eye offset, not P2's opposing spawn yaw.
        scene.SecondChaseCamera.PlaceAtSpawn(sp2.X, sp2.Y, sp2.Z, 0);
        var cam = new LevelCamera(Yaw: 0.0, Elevation: 0.0, Distance: 0x200);
        scene.Render(cam);
        var eyeOffset = (X: scene.Eye.X - scene.MechWorld.X, Y: scene.Eye.Y - scene.MechWorld.Y, Z: scene.Eye.Z - scene.MechWorld.Z);
        Assert.True(MechMath.VectorLength3D(sp2.X - scene.MechWorld.X, sp2.Y - scene.MechWorld.Y, sp2.Z - scene.MechWorld.Z) > SpawnTableFactory.PlayerRange);

        PeriodicParticleEmitter MakeBoundaryEmitter(int px, int py, int pz, byte r, byte g, byte b)
        {
            var e = new PeriodicParticleEmitter
            {
                Flags1A = 0x100,
                Flags8D = 0,
                PosX = px,
                PosY = py,
                PosZ = pz,
                ActiveHead = new PeriodicParticleNode { X4 = 0x27, Y6 = -40, Z8 = 0x100, R = r, G = g, B = b, W18 = 4 << 13 },
            };
            e.Matrix[0] = 0x10000; e.Matrix[4] = 0x10000; e.Matrix[8] = 0x10000;
            e.Matrix[9] = px; e.Matrix[10] = py; e.Matrix[11] = pz;
            return e;
        }
        // Emitter at P1's eye and emitter at P2's eye, separated by > PlayerRange so each pass sees only its own.
        scene.RegisterPeriodicEmitter(MakeBoundaryEmitter(scene.Eye.X, scene.Eye.Y, scene.Eye.Z, 0x10, 0xE0, 0x20));
        scene.RegisterPeriodicEmitter(MakeBoundaryEmitter(sp2.X + eyeOffset.X, sp2.Y + eyeOffset.Y, sp2.Z + eyeOffset.Z, 0x20, 0x40, 0xF0));

        scene.PointTileRasterSuppressed = true;
        scene.RenderSplit(cam, cam);
        var boundaryBase = Snapshot(scene.Rgb);
        scene.PointTileRasterSuppressed = false;
        scene.RenderSplit(cam, cam);
        var boundaryDrawn = Snapshot(scene.Rgb);

        Assert.Equal(1, scene.LastSplitPasses[0]!.PeriodicParticleTiles);
        Assert.Equal(1, scene.LastSplitPasses[1]!.PeriodicParticleTiles);
        var changed = new List<(int X, int Y, byte R, byte G, byte B)>();
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int o = (y * W + x) * 3;
                if (boundaryBase[o] != boundaryDrawn[o] || boundaryBase[o + 1] != boundaryDrawn[o + 1] || boundaryBase[o + 2] != boundaryDrawn[o + 2])
                    changed.Add((x, y, boundaryDrawn[o], boundaryDrawn[o + 1], boundaryDrawn[o + 2]));
            }
        // Pass 0 tile at sx=0x9D size 4 clips to {0x9D, 0x9E, 0x9F} (no bleed into 0xA0);
        // Pass 1 tile at sx=0x9D + OffsetX 0xA0 = 0x13D size 4 clips to {0x13D, 0x13E, 0x13F}.
        Assert.Equal(24, changed.Count);
        Assert.Equal(12, changed.Count(p => p.X is 0x9D or 0x9E or 0x9F && p.Y is >= 199 and <= 202 && (p.R, p.G, p.B) == (0x10, 0xE0, 0x20)));
        Assert.Equal(12, changed.Count(p => p.X is 0x13D or 0x13E or 0x13F && p.Y is >= 199 and <= 202 && (p.R, p.G, p.B) == (0x20, 0x40, 0xF0)));
    }

    /// <summary>
    /// T7c: a split pass queues the point tiles of its own sub-screen <em>and</em> the ones past it, and
    /// the draw area drops the pixels. The reject test of <c>func_80044260</c> is <c>sltiu 0x140</c> /
    /// <c>sltiu 0xF0</c> (<c>gDrawObjectPointTiles.c:218,221</c>) with no <c>gPlayerCount</c> branch, so
    /// a tile whose projection lands at <c>sx</c> in [0xA0, 0x140) stays in the queue and in the
    /// counters; the <c>0xA0</c>-wide GPU draw area of the pass (<c>gSubmitRenderFrame.c:251-264</c>,
    /// [0, 0xA0) for pass 0 and [0xA0, 0x140) for pass 1) is what keeps its pixels off the screen.
    /// Player 2 is placed where player 1 stands, so both passes project the same two emitters and differ
    /// only in the draw offset +0xA0 and the draw area.
    /// </summary>
    [ConftFact]
    public void SplitPointTilePastTheSubScreenColumnIsQueuedAndLeftToTheDrawArea()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        // Record-driven camera: the test pins point-tile queueing and clipping against the controlled caller
        // camera below; with a live record the drawn view takes elevation and boom from the record,
        // so the attribution switch restores the caller elevation and boom (record yaw kept).
        level.UseOrbitElevationAndBoomForTests = true;
        var p1 = level.Walker!;
        var p2 = level.SecondPlayer!;
        (p2.X, p2.Y, p2.Z, p2.Angle) = (p1.X, p1.Y, p1.Z, p1.Angle);
        level.ChaseCamera.PlaceAtSpawn(p1.X, p1.Y, p1.Z, p1.Angle);
        level.SecondChaseCamera.PlaceAtSpawn(p1.X, p1.Y, p1.Z, p1.Angle);
        level.DrawMech = false;
        level.ScenePropsDisabled = true;
        level.TerrainSignsDisabled = true;
        var cam = new LevelCamera(Yaw: 0.0, Elevation: 0.0, Distance: 0x200);
        level.Render(cam);

        // flags1A & 0x100 emitters on a unit block at the pass eye: the node at +0x04 is the GTE vertex,
        // so X4 0x27 projects to sx 0x9D (inside pass 0's [0, 0xA0) and, after the +0xA0 draw offset,
        // inside pass 1's [0xA0, 0x140)) and X4 0x58 to sx 0xFF (past both draw areas).
        PeriodicParticleEmitter MakeEmitter(int x4, byte r, byte g, byte b)
        {
            var e = new PeriodicParticleEmitter
            {
                Flags1A = 0x100,
                Flags8D = 0,
                PosX = level.Eye.X,
                PosY = level.Eye.Y,
                PosZ = level.Eye.Z,
                ActiveHead = new PeriodicParticleNode { X4 = (short)x4, Y6 = -40, Z8 = 0x100, R = r, G = g, B = b, W18 = 4 << 13 },
            };
            e.Matrix[0] = 0x10000; e.Matrix[4] = 0x10000; e.Matrix[8] = 0x10000;
            e.Matrix[9] = level.Eye.X; e.Matrix[10] = level.Eye.Y; e.Matrix[11] = level.Eye.Z;
            return e;
        }

        level.RegisterPeriodicEmitter(MakeEmitter(0x27, 0x10, 0xE0, 0x20));
        level.PointTileRasterSuppressed = true;
        level.RenderSplit(cam, cam);
        var insideOnly = Snapshot(level.Rgb);
        Assert.Equal(1, level.LastSplitPasses[0]!.PeriodicParticleTiles);
        Assert.Equal(1, level.LastSplitPasses[1]!.PeriodicParticleTiles);

        // The emitter at sx 0xFF raises both pass counters (retail keeps 0xFF < 0x140) but writes no
        // pixel: its columns 0xFF..0x102 are outside pass 0's [0, 0xA0) and its pass 1 columns
        // 0xFF + 0xA0 = 0x19F..0x1A2 outside [0xA0, 0x140).
        level.RegisterPeriodicEmitter(MakeEmitter(0x58, 0xE0, 0x30, 0x10));
        level.RenderSplit(cam, cam);
        var bothQueued = Snapshot(level.Rgb);
        Assert.Equal(2, level.LastSplitPasses[0]!.PeriodicParticleTiles);
        Assert.Equal(2, level.LastSplitPasses[1]!.PeriodicParticleTiles);
        Assert.Equal(new[] { 0x9D, 0xFF }, level.LastPointTiles.Select(t => t.X).ToArray());
        Assert.Equal(insideOnly, bothQueued);

        level.PointTileRasterSuppressed = false;
        level.RenderSplit(cam, cam);
        var drawn = Snapshot(level.Rgb);

        var changed = new List<(int X, int Y, byte R, byte G, byte B)>();
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int o = (y * W + x) * 3;
                if (bothQueued[o] != drawn[o] || bothQueued[o + 1] != drawn[o + 1] || bothQueued[o + 2] != drawn[o + 2])
                    changed.Add((x, y, drawn[o], drawn[o + 1], drawn[o + 2]));
            }
        // Pass 0's tile clips to {0x9D, 0x9E, 0x9F}, pass 1's to {0x13D, 0x13E, 0x13F}: nothing of the
        // sx 0xFF tile and nothing outside [0, 0xA0) / [0xA0, 0x140) reaches the frame.
        Assert.Equal(24, changed.Count);
        Assert.Equal(12, changed.Count(p => p.X is 0x9D or 0x9E or 0x9F && p.Y is >= 199 and <= 202 && (p.R, p.G, p.B) == (0x10, 0xE0, 0x20)));
        Assert.Equal(12, changed.Count(p => p.X is 0x13D or 0x13E or 0x13F && p.Y is >= 199 and <= 202 && (p.R, p.G, p.B) == (0x10, 0xE0, 0x20)));
        Assert.DoesNotContain(changed, p => (p.R, p.G, p.B) == (0xE0, 0x30, 0x10));
        Assert.DoesNotContain(changed, p => p.X >= 2 * Half);
    }

    /// <summary>
    /// T8: a scene node is placed relative to the viewing player of its pass. In the settled CONFT
    /// session player 1 stands at cell (x 4, z 5) and player 2 at (x 10, z 7); their 5x5 windows start
    /// at (x 2, z 3) and (x 8, z 5). Node 350 (model 62) sits at cell (x 10, z 6), inside player 2's
    /// window and four cells past player 1's, so only pass 1 may consider and draw it. Player 2's
    /// live chase camera looks almost along -Z, so the node lies in front of that view. Hiding it with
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

        var second = flow.SecondCamera;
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

    /// <summary>Pixels that differ between two frames, counted per sub-screen.</summary>
    private static (int Left, int Right) ChangedPixels(byte[] a, byte[] b)
    {
        int left = 0, right = 0;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int o = (y * W + x) * 3;
                if (a[o] == b[o] && a[o + 1] == b[o + 1] && a[o + 2] == b[o + 2]) continue;
                if (x < Half) left++;
                else right++;
            }
        return (left, right);
    }

    /// <summary>
    /// Record-driven camera: drives one chase record through the production camera update
    /// (<see cref="ChaseCameraState.StepTransform"/>, gUpdateChaseCamera) until its eased pitch
    /// reaches <paramref name="targetPitch"/> at preset state <paramref name="state"/>, without
    /// stepping the world. The map is null so the sight-line probe arm of gUpdateChaseCamera is
    /// skipped and the arm isolates the pitch/boom source of the drawn view.
    /// </summary>
    private static void TiltChaseRecord(ChaseCameraState record, MechBody body, int state, int targetPitch)
    {
        record.State = state;
        for (int i = 0; i < 256 && record.CameraPitch != targetPitch; i++)
            record.StepTransform(body.X, body.Y, body.Z, (body.X, body.Y, body.Z), body.Angle, 4, null);
        Assert.Equal(targetPitch, record.CameraPitch);
    }

    /// <summary>
    /// Puts player 2 one quarter cell in front of player 1, facing it, with each view looking along
    /// the other player's side (yaw 0 looks along world +Z, yaw 180 along -Z, ViewTransform.Turn), so
    /// both mechs fall inside both sub-screens at the retail chase-camera elevation and distance.
    /// </summary>
    private static (LevelCamera First, LevelCamera Second) StandPlayersInSight(LevelScene level)
    {
        var p1 = level.Walker!;
        var p1Pos = level.MechWorld;
        var p2 = level.SecondPlayer!;
        p2.X = p1Pos.X;
        p2.Z = p1Pos.Z + 0x8000;
        p2.Y = LevelGround.Height(level.Map, p2.X, 0x100000, p2.Z, out _);
        p2.Angle = 0x800;
        // Re-place both chase camera records at the pass origins so the retail C-eye view
        // follows each player instead of staying at its pre-teleport spawn coordinates.
        level.ChaseCamera.PlaceAtSpawn(p1Pos.X, p1Pos.Y, p1Pos.Z, p1.Angle);
        level.SecondChaseCamera.PlaceAtSpawn(p2.X, p2.Y, p2.Z, p2.Angle);
        return (new LevelCamera(Yaw: 0.0, Elevation: 35.0, Distance: 0x1C00),
            new LevelCamera(Yaw: 180.0, Elevation: 35.0, Distance: 0x1C00));
    }

    /// <summary>
    /// Todo 214: both players are entities of each region pass of a split frame, so each pass queues
    /// the mech it does not view as well - player 2 in player 1's pass at P2 - P1 and in its own pass
    /// at the pass origin, oriented by its own heading +0xB0 and assembled from its own tracks and
    /// group masks (gRunSessionFrame.c:236-251, 274-289 runs one region pass per view over the same
    /// entity list). The expected instances are rebuilt here from player 2's body state with the
    /// public assembly and composed with the pass view, so the check does not read the port's own
    /// matrix back.
    /// </summary>
    [ConftFact]
    public void BothMechsAreQueuedInBothSplitPassesAtTheirOwnPose()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        var p2 = level.SecondPlayer!;
        var (first, second) = StandPlayersInSight(level);
        Assert.NotEqual(0, p2.Angle);

        level.RenderSplit(first, second);
        var passes = level.LastSplitPasses;

        var models = new MisFile(RetailMissions.Find(level.MissionPath)!).Models;
        var (mask, companionMask) = PlayerForm.Masks(p2.Progress);
        var parts = PlayerAssembly.Build(level.SecondActor!, models, p2.Track.Frame,
            p2.CompanionTrack.Clips is null ? -1 : p2.CompanionTrack.Frame, mask, companionMask);
        Assert.Equal(PlayerForm.ModelOf(level.SecondActor!, models, 0).Id, parts[0].Model.Id);

        var placed = new List<string[]>();
        for (int v = 0; v < 2; v++)
        {
            var pass = passes[v]!;
            var origin = pass.Pass.Origin;
            // The entity's own frame: heading +0xB0 about its own position, (world - origin) >> 4 in
            // model units like every other placed model of the pass.
            var (sin, cos) = MechMath.SinCos(p2.Angle);
            int sx = (p2.X - origin.X) >> 4, sy = (p2.Y - origin.Y) >> 4, sz = (p2.Z - origin.Z) >> 4;
            var body = ScriptRender.Compose(
                new Gte.Mat(new[] { cos, 0, -sin, 0, 0x10000, 0, sin, 0, cos }, sx << 4, sy << 4, sz << 4),
                pass.View);
            var expected = parts.Select(p => MatKey(ScriptRender.Compose(p.Matrix, body))).ToArray();
            Assert.Equal(expected, pass.OtherMechParts.Select(p => MatKey(p.Matrix)));
            Assert.Equal(parts.Select(p => (p.Model.Id, p.Frame, p.Mask)),
                pass.OtherMechParts.Select(p => (p.Model.Id, p.Frame, p.Mask)));
            Assert.True(pass.OtherMechFaces > 0, $"pass {v} queues no face of player 2's mech");
            Assert.True(pass.MechFaces > 0, $"pass {v} queues no face of its own player's mech");
            placed.Add(expected);
        }
        // The two passes place player 2 differently: P2 - P1 in player 1's pass, the origin in its own.
        Assert.False(placed[0].SequenceEqual(placed[1]), "both passes queue player 2's mech at the same matrices");
        Assert.Equal((0, 0, 0), ((p2.X - passes[1]!.Pass.Origin.X) >> 4, (p2.Y - passes[1]!.Pass.Origin.Y) >> 4,
            (p2.Z - passes[1]!.Pass.Origin.Z) >> 4));
        Assert.NotEqual((0, 0, 0), ((p2.X - passes[0]!.Pass.Origin.X) >> 4, (p2.Y - passes[0]!.Pass.Origin.Y) >> 4,
            (p2.Z - passes[0]!.Pass.Origin.Z) >> 4));
    }

    /// <summary>
    /// Todo 214: both sub-screens show both mechs. Hiding one player's entity (+0x24 bit 0x20,
    /// gRunSessionFrame.c:239-243, 278-282) removes only that mech from the sub-screen that does not
    /// view it, the host's own DrawMech flag removes player 1 from both, and turning player 2 moves
    /// its mech in both - so each sub-screen carries pixels of both mechs.
    /// </summary>
    [ConftFact]
    public void BothMechsReachBothSubScreens()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        var p2 = level.SecondPlayer!;
        var (first, second) = StandPlayersInSight(level);

        level.RenderSplit(first, second);
        var both = Snapshot(level.Rgb);
        Assert.True(level.LastSplitPasses[0]!.OtherMechFaces > 0, "player 2's mech is not queued in player 1's pass");
        Assert.True(level.LastSplitPasses[1]!.OtherMechFaces > 0, "player 2's mech is not queued in its own pass");

        // Player 2's info +0x324 positive: player 1's pass hides it, its own pass keeps drawing it.
        level.SecondPlayerUnit!.DamageTimer324 = 1;
        level.RenderSplit(first, second);
        var withoutP2 = Snapshot(level.Rgb);
        level.SecondPlayerUnit!.DamageTimer324 = 0;
        var (p2Left, p2Right) = ChangedPixels(both, withoutP2);
        Assert.True(p2Left > 0, "player 2's mech draws no pixel in player 1's sub-screen");
        Assert.Equal(0, p2Right);

        // Player 1's info +0x324 positive: player 2's pass hides it, player 1's own pass keeps it.
        level.PlayerUnit!.DamageTimer324 = 1;
        level.RenderSplit(first, second);
        var withoutP1 = Snapshot(level.Rgb);
        level.PlayerUnit!.DamageTimer324 = 0;
        var (p1Left, p1Right) = ChangedPixels(both, withoutP1);
        Assert.True(p1Right > 0, "player 1's mech draws no pixel in player 2's sub-screen");
        Assert.Equal(0, p1Left);

        // Player 1's mech is drawn in its own sub-screen: the host flag removes it there.
        level.DrawMech = false;
        level.RenderSplit(first, second);
        var withoutHostMech = Snapshot(level.Rgb);
        level.DrawMech = true;
        var (hostLeft, _) = ChangedPixels(both, withoutHostMech);
        Assert.True(hostLeft > 0, "player 1's mech draws no pixel in its own sub-screen");
        // Player 2's mech is drawn in its own sub-screen: turning it moves its pixels there.
        p2.Angle = 0xC00;
        level.RenderSplit(first, second);
        var turned = Snapshot(level.Rgb);
        p2.Angle = 0x800;
        var (turnLeft, turnRight) = ChangedPixels(both, turned);
        Assert.True(turnLeft > 0, "turning player 2 changed no pixel of player 1's sub-screen");
        Assert.True(turnRight > 0, "turning player 2 changed no pixel of player 2's own sub-screen");

        level.RenderSplit(first, second);
        Assert.True(both.AsSpan().SequenceEqual(level.Rgb), "the frame differs after the flags were restored");
    }

    /// <summary>
    /// Todo 214: the 0x20 hide flag of the other player. While player 1's region pass runs, retail
    /// sets +0x24 bit 0x20 on player 2 and on its +0xDC instance when player 2's info +0x324 &gt; 0
    /// (gRunSessionFrame.c:239-243, cleared again at :261-264), and player 2's pass does the same to
    /// player 1 (:278-282, cleared at :309-312); gEntityBaseHandler.c:83-87 skips the draw of an
    /// entity carrying that bit. The viewed mech of a pass and the solo frame are never hidden.
    /// </summary>
    [ConftFact]
    public void TheMechAPassDoesNotViewIsHiddenWhileItsInfo324IsPositive()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        var (first, second) = StandPlayersInSight(level);
        level.RenderSplit(first, second);
        var passes = level.LastSplitPasses;
        // MechFaces is the mech of the pass's own player, OtherMechParts the second player's mech.
        int firstInFirstPass = passes[0]!.MechFaces, firstInSecondPass = passes[1]!.MechFaces;
        int secondInFirstPassFaces = passes[0]!.OtherMechFaces, secondInOwnPassFaces = passes[1]!.OtherMechFaces;
        Assert.True(firstInFirstPass > 0, "player 1's mech is not queued in its own pass");
        Assert.True(firstInSecondPass > 0, "player 1's mech is not queued in player 2's pass");
        Assert.True(secondInFirstPassFaces > 0, "player 2's mech is not queued in player 1's pass");
        Assert.True(secondInOwnPassFaces > 0, "player 2's mech is not queued in its own pass");
        var secondInFirstPass = passes[0]!.OtherMechParts.Select(p => MatKey(p.Matrix)).ToArray();
        var secondInOwnPass = passes[1]!.OtherMechParts.Select(p => MatKey(p.Matrix)).ToArray();

        // gApplyPlayerResupply.c:179 writes 0x34BC into +0x324; any positive value sets the bit.
        level.SecondPlayerUnit!.DamageTimer324 = WeaponPickups.TimerAValue;
        level.RenderSplit(first, second);
        passes = level.LastSplitPasses;
        Assert.Empty(passes[0]!.OtherMechParts);
        Assert.Equal(0, passes[0]!.OtherMechFaces);
        // Player 1's own pass is untouched, and player 2's own pass still draws player 2.
        Assert.Equal(firstInFirstPass, passes[0]!.MechFaces);
        Assert.Equal(firstInSecondPass, passes[1]!.MechFaces);
        Assert.Equal(secondInOwnPass, passes[1]!.OtherMechParts.Select(p => MatKey(p.Matrix)));

        level.SecondPlayerUnit!.DamageTimer324 = 0;
        level.RenderSplit(first, second);
        Assert.Equal(secondInFirstPass,
            level.LastSplitPasses[0]!.OtherMechParts.Select(p => MatKey(p.Matrix)));

        level.PlayerUnit!.DamageTimer324 = WeaponPickups.TimerAValue;
        level.RenderSplit(first, second);
        passes = level.LastSplitPasses;
        Assert.Equal(0, passes[1]!.MechFaces);
        // Player 1's own pass still draws it, and player 2's pass still draws player 2.
        Assert.Equal(firstInFirstPass, passes[0]!.MechFaces);
        Assert.Equal(secondInFirstPass,
            passes[0]!.OtherMechParts.Select(p => MatKey(p.Matrix)));
        Assert.Equal(secondInOwnPassFaces, passes[1]!.OtherMechFaces);
        Assert.Equal(secondInOwnPass,
            passes[1]!.OtherMechParts.Select(p => MatKey(p.Matrix)));

        // The solo pass queues player 1's mech whatever +0x324 holds.
        level.Render(flow.Camera);
        Assert.True(level.MechFaces > 0, "the solo pass dropped player 1's mech");

        level.PlayerUnit!.DamageTimer324 = 0;
        level.RenderSplit(first, second);
        passes = level.LastSplitPasses;
        Assert.Equal(firstInFirstPass, passes[0]!.MechFaces);
        Assert.Equal(firstInSecondPass, passes[1]!.MechFaces);
        Assert.Equal(secondInFirstPass,
            passes[0]!.OtherMechParts.Select(p => MatKey(p.Matrix)));
        Assert.Equal(secondInOwnPass,
            passes[1]!.OtherMechParts.Select(p => MatKey(p.Matrix)));
    }

    /// <summary>
    /// Todo 242: the resupply write of gApplyPlayerResupply.c:179 (func_8002FC90) must land in the
    /// supplied player's info +0x324, the word the split hide gate reads - not in an unread
    /// PlayerResupplyState field. Walking player 1 over CONFT's shipped timer pickup (section 291,
    /// payload 0x03040000, bit 0x40000) through the live split frame sets
    /// <see cref="PlayerUnit.DamageTimer324"/> to 0x34BC without the test touching the field; player
    /// 2's region pass then hides player 1's mech (gRunSessionFrame.c:278-282) while player 1's own
    /// pass keeps it, the partner's word stays its own (func_8002FC90:173 self-only), and the
    /// message-6 tick steps the word down by the frame delta (gUpdatePlayerEntity.c:294-296).
    /// </summary>
    [ConftFact]
    public void ResupplyTimerPickupHidesTheCollectingMechFromTheOtherPass()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        var p1 = level.PlayerUnit!;
        var p2 = level.SecondPlayerUnit!;
        Assert.Equal(0, p1.DamageTimer324);
        Assert.Equal(0, p2.DamageTimer324);

        // Section 291 carries 0x03040000 (WeaponPickupTests.RetailPickupsMatchTheArchiveBytes).
        var item = Assert.Single(level.Pickups!.Items, i => i.SectionId == 291);
        var walker = level.Walker!;
        var spawn = (walker.X, walker.Y, walker.Z);
        Assert.False(WeaponPickups.Overlaps(item, walker.X, walker.Y, walker.Z));
        // Place the body on the pickup and let the split frame's own proximity scan apply the
        // payload (func_8002FF6C -> func_8002FC90); the test never writes DamageTimer324 itself.
        (walker.X, walker.Y, walker.Z) = (item.X, item.Y, item.Z);
        flow.Advance(1.0 / 60);
        Assert.True(item.Collected);
        Assert.Equal(WeaponPickups.TimerAValue, p1.DamageTimer324);   // func_8002FC90:179
        Assert.Equal(0, p2.DamageTimer324);                           // func_8002FC90:173 self-only

        // The scene's own split draw path hides player 1 in player 2's pass while +0x324 > 0.
        // Restore the proven-visible spawn setup; the timer lives on the unit, not the position.
        (walker.X, walker.Y, walker.Z) = spawn;
        var (first, second) = StandPlayersInSight(level);
        level.RenderSplit(first, second);
        var passes = level.LastSplitPasses;
        Assert.True(passes[0]!.MechFaces > 0, "player 1's own pass dropped its mech");
        Assert.Equal(0, passes[1]!.MechFaces);                        // gRunSessionFrame.c:278-282
        Assert.True(passes[1]!.OtherMechFaces > 0, "player 2's pass dropped player 2's own mech");

        // The message-6 tick steps the word by the frame delta (gUpdatePlayerEntity.c:294-296).
        int before = p1.DamageTimer324;
        int delta = 0;
        for (int i = 0; i < 8; i++)
        {
            flow.Advance(1.0 / 60);
            delta += level.LastSoloFrame.Steps * RetailClock.LocomotionTicks;
        }
        Assert.True(delta > 0, "no locomotion substep stepped the timer");
        Assert.Equal(before - delta, p1.DamageTimer324);
        Assert.Equal(0, p2.DamageTimer324);
    }

    /// <summary>
    /// Todo 242: the second gPlayerEntities slot is bound the same way (the AttachSecondPlayerResupply
    /// ForWalker binding). Walking player 2 over CONFT's other shipped timer pickup (section 298,
    /// payload 0x03040000) through the live split frame sets its own
    /// <see cref="PlayerUnit.DamageTimer324"/> to 0x34BC; player 1's region pass then hides player 2's
    /// mech (gRunSessionFrame.c:239-243) while player 2's own pass keeps it, and player 1's word stays
    /// its own (func_8002FC90:173). The test never writes DamageTimer324 itself.
    /// </summary>
    [ConftFact]
    public void SecondPlayerResupplyTimerPickupHidesItsMechFromPlayerOnesPass()
    {
        var flow = SplitSession();
        var level = flow.Level!;
        var p1 = level.PlayerUnit!;
        var p2 = level.SecondPlayerUnit!;
        Assert.Equal(0, p1.DamageTimer324);
        Assert.Equal(0, p2.DamageTimer324);

        var item = Assert.Single(level.Pickups!.Items, i => i.SectionId == 298);
        var partner = level.SecondPlayer!;
        Assert.False(WeaponPickups.Overlaps(item, partner.X, partner.Y, partner.Z));
        (partner.X, partner.Y, partner.Z) = (item.X, item.Y, item.Z);
        flow.Advance(1.0 / 60);
        Assert.True(item.Collected);
        Assert.Equal(WeaponPickups.TimerAValue, p2.DamageTimer324);   // second-slot binding, :179
        Assert.Equal(0, p1.DamageTimer324);                           // func_8002FC90:173 self-only

        // Player 1's pass hides player 2 (gRunSessionFrame.c:239-243); player 2's own pass keeps it.
        // StandPlayersInSight repositions player 2 in front of player 1 (still at spawn) into the
        // proven-visible setup; the timer lives on the unit, not the position.
        var (first, second) = StandPlayersInSight(level);
        level.RenderSplit(first, second);
        var passes = level.LastSplitPasses;
        Assert.Empty(passes[0]!.OtherMechParts);
        Assert.Equal(0, passes[0]!.OtherMechFaces);                   // player 2 hidden in pass 0
        Assert.True(passes[0]!.MechFaces > 0, "player 1's own pass dropped its mech");
        Assert.True(passes[1]!.OtherMechFaces > 0, "player 2's own pass dropped player 2");
    }

    [ConftFact]
    public void SplitRenderingNeedsTheSecondPlayerAndAcceptsASink()
    {
        var solo = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 2);
        Assert.Throws<InvalidOperationException>(() => solo.Level!.RenderSplit(solo.Camera, solo.Camera));
        // A sink no longer blocks the split frame (todo 236): both region passes emit into it, each
        // opened by its own draw area (gSubmitRenderFrame.c:251-264), see SplitSinkTests.
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        flow.Level!.Sink = new NullSink();
        flow.Level.RenderSplit(flow.Camera, flow.SecondCamera);
        Assert.NotNull(flow.Level.LastSplitPasses[1]);
        Assert.True(flow.Level.LastSplitPasses[0]!.QueuedPrimitives > 0);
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
