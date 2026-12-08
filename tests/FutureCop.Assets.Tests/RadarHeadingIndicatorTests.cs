using FcMainMenu;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 34: the white mark Kai read as a wrong radar arrow is the player's heading
/// indicator - the grey <c>LINE_F2</c> (code <c>0x40808080</c>) that func_8005A740
/// (<c>gEmitAngledLine</c>, gEmitAngledLine.c:41-58) emits from func_8005A9C4
/// (<c>gDrawRadarMarkers</c>, gDrawRadarMarkers.c:109-112), reached through
/// func_8004EDC8 (gDrawTargetMarkers.c:60) and func_80047F30 (gDrawInGameHud.c:201-202).
/// It is a HUD-relative compass tick: a 6 px segment at radius 24..30 px around the
/// radar origin (<c>0x280000</c> = 40 px on side 0, y bias <c>0x2C0000</c> = 44 px),
/// rotated by <c>-(heading) - 0x800</c> - it never sits on the mech model, and the
/// third arguments <c>0xF8F8F8</c>/<c>0xF800</c> of the call site are ignored because
/// func_8005A740 hard-codes the grey (gDrawRadarMarkers.c:112, gEmitAngledLine.c:53).
/// The CONFT spawn pose IS the reported frame 8386 (slot 0, heading 0, X/Z 581632 and
/// 739062); the retail captures show the line at x=10..16, y=44 there and at y=46 for
/// the heading-64 frame 8623 (todo 34, ## Open). This test pins both reported frames
/// plus a strongly non-cardinal heading through <see cref="MenuFlow.BuildHud"/> and the
/// real <see cref="InGameHud"/> painter, checking the radar origin, the packet
/// endpoints and the exact full-frame 0x808080 raster - in these solo frames the
/// heading line is the only source of that grey.
/// </summary>
public sealed class RadarHeadingIndicatorTests
{
    /// <summary>
    /// The 1 PLAYER CONFT entry of <see cref="HudLiveFeedTests"/>: Down, Down, Enter x5.
    /// </summary>
    private static MenuFlow StartMission()
    {
        string mission = Assert.IsType<string>(LevelSceneRetirementTests.FindMission());
        string disc = Path.GetDirectoryName(Path.GetDirectoryName(mission))!;
        var flow = new MenuFlow(Path.Combine(disc, "CW", "FE.MIS"), SceneKind.Level,
            TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        foreach (uint key in new uint[] { 116, 116, 36, 36, 36, 36, 36 })
            flow.HandleKey(key);
        Assert.Equal(MenuScreen.Scene, flow.Screen);
        return flow;
    }

    /// <summary>
    /// Pins the reported frames 8386 and 8623 and one strongly non-cardinal heading
    /// end to end: MenuFlow wiring (walker.Angle as the 12-bit heading, the walker port
    /// as the side), the func_8005A9C4 origin and func_8005A740 endpoints, and the
    /// pixels the production painter lights. Heading 0 is the reported cardinal frame
    /// and hides a sign error by itself; heading 64 moves the line to y=46 like the
    /// retail capture, and heading 341 turns the tick into a clear diagonal, so a
    /// flipped sign, a dropped <c>-0x800</c>, a wrong side origin or a one-pixel y
    /// offset each move the grey run off the asserted pixels.
    /// </summary>
    [ConftFact]
    public void ReportedFramesPinTheHeadingLineThroughMenuHudAndPainter()
    {
        var flow = StartMission();
        var level = Assert.IsType<LevelScene>(flow.Level);

        // The CONFT spawn pose is the reported frame 8386 (todo 34, ## Open).
        Assert.Equal((ushort)0, level.Walker!.Angle);
        Assert.Equal((sbyte)0, level.Walker.Port);
        Assert.Equal((581632, 739062), (level.MechWorld.X, level.MechWorld.Z));

        var globals = level.HudGlobals(flow.Globals);
        var session = new HudSession();

        // Expected LINE_F2 endpoints and rasters derived from gEmitAngledLine.c:54-57
        // with the retail sine table D_8009A234 (the same source as the LINE cases of
        // tests/golden/radar-markers.vectors; the heading-0 endpoints are that file's
        // heading_left_0x000 case (16,44,10,44) and heading 256's -2304 case confirms
        // the same rotation for diagonal angles). Rasters are the Bresenham runs of
        // InGameHud.DrawRadarLine, sorted by (Y, X).
        var frames = new (int Heading, short X0, short Y0, short X1, short Y1, (int X, int Y)[] Raster)[]
        {
            (0, 16, 44, 10, 44,
                new[] { (10, 44), (11, 44), (12, 44), (13, 44), (14, 44), (15, 44), (16, 44) }),
            (64, 16, 46, 10, 46,
                new[] { (10, 46), (11, 46), (12, 46), (13, 46), (14, 46), (15, 46), (16, 46) }),
            (341, 19, 55, 14, 58,
                new[] { (19, 55), (17, 56), (18, 56), (15, 57), (16, 57), (14, 58) }),
        };

        foreach (var frame in frames)
        {
            level.Walker.Angle = (ushort)frame.Heading;
            var hud = flow.BuildHud();

            // Wiring: MenuFlow.BuildHud feeds walker.Angle as the RadarReference heading
            // and the walker port as the side selector (object->unkAC->unkC1).
            Assert.Equal((short)frame.Heading, hud.Radar!.Value.Heading);
            Assert.Equal(0, hud.Player.ValueC1);

            // Stages 1 and 2 (radar origin, vector endpoints): the exact arguments
            // InGameHud.Markers passes to RadarMarkers.DrawRadarMarkers.
            var result = RadarMarkers.DrawRadarMarkers(hud.Radar.Value, hud.Player.ValueC1,
                globals.FrameTime, hud.Player.RadarMarkers, globals.PlayerCount, session.Mode, hud.Partner);
            Assert.Equal(RadarMarkers.LeftSideOriginX, result.OriginX);                 // gDrawRadarMarkers.c:109
            Assert.Equal(unchecked(-frame.Heading - 0x800), result.HeadingLineAngle);   // gDrawRadarMarkers.c:111
            var line = Assert.IsType<RadarLinePacket>(result.HeadingLine);
            Assert.Equal(0x40808080u, line.CodeWord);                                   // gEmitAngledLine.c:52-53
            Assert.Equal((frame.X0, frame.Y0, frame.X1, frame.Y1),
                (line.X0, line.Y0, line.X1, line.Y1));                                  // gEmitAngledLine.c:54-57
            Assert.Null(result.OtherPlayerBearingLine);                                 // 1P gate, gDrawRadarMarkers.c:114
            Assert.Empty(result.Triangles);                                             // no marker node at spawn

            // Stage 4 (final pixels): the production painter rasterises the packet, and
            // the heading line is the only exact 0x808080 source in these solo frames.
            var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
            InGameHud.Paint(rgb, hud, session, globals);
            Assert.Equal(frame.Raster, GreyLinePixels(rgb));
        }
    }

    /// <summary>
    /// Every pixel painted with the exact grey of the retail heading line
    /// (<c>0x808080</c>, gEmitAngledLine.c:53), sorted by (Y, X).
    /// </summary>
    private static List<(int X, int Y)> GreyLinePixels(byte[] rgb)
    {
        var grey = new List<(int X, int Y)>();
        for (int i = 0; i + 2 < rgb.Length; i += 3)
            if (rgb[i] == 0x80 && rgb[i + 1] == 0x80 && rgb[i + 2] == 0x80)
                grey.Add((i / 3 % LevelScene.Width, i / 3 / LevelScene.Width));
        grey.Sort((a, b) => (a.Y, a.X).CompareTo((b.Y, b.X)));
        return grey;
    }
}