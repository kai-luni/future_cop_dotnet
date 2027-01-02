using System.Collections;
using System.Reflection;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 347: masked type-8 model parts routed through the Gouraud disc emitter and the scene
/// packet queue (<c>gPrepareModelPart</c> case 8, <c>func_80015B68</c>,
/// <c>gPrepareModelPart.c:195-203</c> -> <c>gEmitGouraudDisc</c> <c>func_8001484C</c>,
/// <c>gEmitGouraudDisc.c:100-158</c>), with the ordinary face result kept false. Driven through
/// the production <see cref="LevelScene.QueueModel"/> on the shipped PA/CONFT.MIS Cobj 51
/// (record at 0x16EDC4): 3DQL part 4 (zero-based) is
/// <c>0B 08 08 00 22 80 80 80 00 20 20 20</c> - group 0, segment count 8 (the u16 at +2), vertex
/// 34 (byte 4), centre word 0x80808022 (+4), rim word 0x20202000 (+8), width index 0 (byte 8),
/// and width 0 of 3DRL 1 is 55. Vertex 34 exists in 4DVL 1 as (-3, 52, 0).
/// </summary>
public sealed class Type8ModelDiscSubmissionTests
{
    private const BindingFlags SceneMembers = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>LevelScene.Ofx/Ofy (LevelScene.cs:60), the solo pass projection offsets.</summary>
    private const int Ofx = 160 << 16, Ofy = 120 << 16;

    private static string Mission() => LevelSceneRetirementTests.FindMission()
        ?? throw new InvalidOperationException("Retail disc not found.");

    private static IList DrawQueue(LevelScene scene) =>
        (IList)typeof(LevelScene).GetField("_drawQueue", SceneMembers)!.GetValue(scene)!;

    private static object? Field(object item, string name) =>
        item.GetType().GetField(name)!.GetValue(item);

    private static List<uint[]> PacketsOf(IList queue)
    {
        var result = new List<uint[]>();
        foreach (var item in queue)
            if (Field(item!, "Packet") is uint[] p)
                result.Add(p);
        return result;
    }

    private static int FacesOf(IList queue)
    {
        int n = 0;
        foreach (var item in queue)
            if (Field(item!, "Packet") is null)
                n++;
        return n;
    }

    /// <summary>The disc view of Cobj 51: an identity matrix at Tz 0x4000 puts vertex 34 at depth
    /// 0x400, inside the clip near plane, with the segment estimate (24) above the part's count
    /// 8 so the count wins unclamped.</summary>
    private static Gte.Mat DiscMatrix() => Gte.Mat.Identity(0, 0, 0x4000);

    [ConftFact]
    public void MaskedType8PartSubmitsTheDiscInPartOrderWithoutAFace()
    {
        var scene = new LevelScene(Mission());
        var model = scene.ModelById(51)!;
        Assert.False(model.IsScripted);
        var part = model.Polygons[4];
        // The packed part words the C case 8 reads (gPrepareModelPart.c:199-201).
        Assert.Equal(0x0B, part.Flags0);
        Assert.Equal(0x08, part.Flags1);
        Assert.Equal(8, (int)part.TextureOffset); // the u16 at +2: segment count
        Assert.Equal(0x22, part.V0);             // byte 4: vertex 34
        Assert.Equal((0x80, 0x80, 0x80), (part.V1, part.V2, part.V3));
        Assert.Equal(0x00, part.N0);             // byte 8: width index 0
        Assert.Equal((0x20, 0x20, 0x20), (part.N1, part.N2, part.N3));
        Assert.Equal(0, (ModelRender.LoadedFlags(part) >> 12) & 7);  // group 0
        Assert.Equal(8, (ModelRender.LoadedFlags(part) >> 8) & 0xF); // type 8
        Assert.Equal(55, model.Widths[1][0]);                        // 3DRL 1 width 0
        Assert.Equal(-3, model.Vertices[1][34].X);
        Assert.Equal(52, model.Vertices[1][34].Y);
        Assert.Equal(0, model.Vertices[1][34].Z);

        var matrix = DiscMatrix();
        var verts = model.Vertices[1];
        var projected = ModelRender.Project(Gte.Load(matrix), verts, LevelScene.Focal, Ofx, Ofy, 1);
        // Hand-derived from func_8001047C: mac = (tr << 12 + R * v) >> 12, q = H*65536/SZ3
        // rounded, SXY = (OF + IR * q) >> 16 -> (158, 94) at SZ3 0x400, clip 0xC0.
        Assert.Equal(0x400, projected[34].Z);
        Assert.Equal(0xC0, projected[34].Clip);
        Assert.Equal((94 << 16) | 158, projected[34].Xy);

        // The face oracle is the untouched production walk: part 4 contributes no face, and the
        // faces before/after it pin the part order of the queue.
        var widths = model.Widths[1].ToArray();
        int before = ModelRender.WalkTextured(model.Polygons.Take(4).ToList(), projected, widths, 1, 0).Count;
        int after = ModelRender.WalkTextured(model.Polygons.Skip(5).ToList(), projected, widths, 1, 0).Count;

        int order = 0;
        int faces = scene.QueueModel(model, verts, 0, matrix, 1, ref order);
        Assert.Equal(before + after, faces); // the type-8 part returned no face

        var queue = DrawQueue(scene);
        Assert.Equal(before + 9 + after, queue.Count);
        var packets = PacketsOf(queue);
        Assert.Equal(9, packets.Count);      // one draw-mode packet + count 8 unclamped
        Assert.Equal(before + after, FacesOf(queue));

        // Part order: the faces of parts 0-3 precede the disc, those of parts 5-17 follow it.
        for (int i = 0; i < before; i++)
            Assert.Null(Field(queue[i]!, "Packet"));
        for (int i = before; i < before + 9; i++)
            Assert.NotNull(Field(queue[i]!, "Packet"));
        for (int i = before + 9; i < queue.Count; i++)
            Assert.Null(Field(queue[i]!, "Packet"));

        // Centre/rim colours from the packed words, count 8, scale 55, angle zero, depth - bias.
        const int depth = 0x400;
        int scaled = (55 << 9) / depth;      // 27
        Assert.Equal(27, scaled);
        Assert.Equal(new uint[] { 0x01000000u | depth, GlowNodeGeometry.AdditiveDrawModeWord }, packets[0]);
        uint centre = (uint)projected[34].Xy;
        for (int i = 1; i < packets.Count; i++)
        {
            Assert.Equal(0x06000000u | depth, packets[i][0]);           // tag: key = depth - bias
            Assert.Equal(0x32808080u, packets[i][1]);                   // 0x32 | centre word >> 8
            Assert.Equal(centre, packets[i][2]);                        // every fan repeats the centre
            Assert.Equal(0x00202020u, packets[i][3]);                   // rim word >> 8
            Assert.Equal(0x00202020u, packets[i][5]);
            Assert.Equal(depth, (int)Field(queue[before + i]!, "Key")!);
        }
        // Angle zero puts the first rim point due +X of the centre by the width-table scale.
        Assert.Equal((uint)((94 << 16) | (158 + scaled)), packets[1][4]);

        // The real draw consumer (LevelScene.DrawPacket, LevelScene.cs:6081-6098): the additive
        // mode packet sets ABR 1 and the fan reaches the sink as eight centre-anchored triangles.
        var sink = new RecordingSink();
        scene.Sink = sink;
        var drawPacket = typeof(LevelScene).GetMethod("DrawPacket", SceneMembers)!;
        foreach (var p in packets)
            drawPacket.Invoke(scene, new object[] { p });
        Assert.Equal(1, (int)typeof(LevelScene).GetField("_gpuAbr", SceneMembers)!.GetValue(scene)!);
        Assert.Equal(8, sink.Triangles.Count);
        foreach (var t in sink.Triangles)
        {
            Assert.Equal(158, t.X0);                                  // centred disc
            Assert.Equal(94, t.Y0);
            Assert.Equal(64, t.R);                                    // (0x80 + 0x20 + 0x20) / 3
            Assert.Equal(64, t.G);
            Assert.Equal(64, t.B);
        }

        // Reproducible view for a visual check of the centred disc and its fading rim: without a
        // sink the same packets rasterize into Rgb under the additive ABR, so the mean luma of
        // the core (within 4 px of the centre) exceeds the rim ring (20-26 px out, inside the
        // 27 px radius). A fresh scene keeps the buffer at zero before the fan.
        var pixelScene = new LevelScene(Mission());
        int pixelOrder = 0;
        pixelScene.QueueModel(model, verts, 0, matrix, 1, ref pixelOrder);
        foreach (var p in PacketsOf(DrawQueue(pixelScene)))
            drawPacket.Invoke(pixelScene, new object[] { p });
        double core = MeanLuma(pixelScene.Rgb, 158, 94, 0, 4);
        double rim = MeanLuma(pixelScene.Rgb, 158, 94, 20, 26);
        Assert.True(core > rim, $"core luma {core:0.0} must exceed rim luma {rim:0.0}");
        Assert.True(rim > 0, $"rim luma {rim:0.0} must be lit by the fan");
    }

    private static double MeanLuma(byte[] rgb, int cx, int cy, int minR, int maxR)
    {
        double sum = 0;
        int n = 0;
        for (int y = cy - maxR; y <= cy + maxR; y++)
            for (int x = cx - maxR; x <= cx + maxR; x++)
            {
                int d = Math.Max(Math.Abs(x - cx), Math.Abs(y - cy));
                if (d < minR || d > maxR || x < 0 || y < 0 || x >= LevelScene.Width || y >= LevelScene.Height)
                    continue;
                sum += rgb[(y * LevelScene.Width + x) * 3];
                n++;
            }
        return n == 0 ? 0 : sum / n;
    }

    [ConftFact]
    public void Type8DiscRespectsMaskClipDepthKeyAndBothBiasStates()
    {
        var scene = new LevelScene(Mission());
        var model = scene.ModelById(51)!;
        var verts = model.Vertices[1];

        // Masked group: no group-0 bit, no submission at all.
        int order = 0;
        Assert.Equal(0, scene.QueueModel(model, verts, 0, DiscMatrix(), 0xFE, ref order));
        Assert.Equal(0, DrawQueue(scene).Count);

        // Clip bit 0: vertex 34 nearer than 0x400 carries clip bit 0, so the part is rejected
        // before the emitter (gPrepareModelPart.c:196-198).
        order = 0;
        scene.QueueModel(model, verts, 0, Gte.Mat.Identity(0, 0, 0x2000), 1, ref order);
        Assert.Empty(PacketsOf(DrawQueue(scene)));

        // Nonpositive depth key: SZ3 0x8000 reads as a negative s16 depth, so depth - bias <= 0
        // and gEmitGouraudDisc.c:103-105 returns before any packet.
        order = 0;
        scene.QueueModel(model, verts, 0, Gte.Mat.Identity(0, 0, 0x80000), 1, ref order);
        Assert.Empty(PacketsOf(DrawQueue(scene)));

        // Both bias states of the instance flag-8 rule (!(flags & 8) << 8, gDrawModelInstanceParts.c:88).
        foreach (var (flags, key) in new[] { (8, 0x400), (0, 0x300) })
        {
            var fresh = new LevelScene(Mission());
            order = 0;
            fresh.QueueModel(model, verts, 0, DiscMatrix(), 1, ref order, instanceFlags: flags);
            var packets = PacketsOf(DrawQueue(fresh));
            Assert.Equal(9, packets.Count);
            Assert.Equal(new uint[] { 0x01000000u | (uint)key, GlowNodeGeometry.AdditiveDrawModeWord }, packets[0]);
            for (int i = 1; i < packets.Count; i++)
                Assert.Equal(0x06000000u | (uint)key, packets[i][0]);
        }
    }

    /// <summary>
    /// The host count controls of <c>test_gouraud_disc</c> (tests/host/leaf_runtime_harness.c:1591-1657)
    /// transferred to the ported emitter: depth 0x100, scale 4, bias 0x10 gives key 0xF0 and
    /// eight triangles for count 8, four for count 4. These exercise
    /// <see cref="GlowNodeGeometry.EmitGouraudDisc"/> directly, so they keep passing when only the
    /// model submission is disabled. Rim coordinates derive from the retail ROM table
    /// (<see cref="RetailAngles"/>), not from the harness's planned trig samples.
    /// </summary>
    [Fact]
    public void HostCountControlsTransferToThePortedEmitter()
    {
        var eight = GlowNodeGeometry.EmitGouraudDisc(0x100, 0x200, 0x100, 0x00112233u, 0x00445566u, 8, 4, 0x10, 0);
        Assert.Equal(9, eight.Count);
        Assert.Equal(new uint[] { 0x010000F0u, GlowNodeGeometry.AdditiveDrawModeWord }, eight[0]);
        for (int i = 1; i < eight.Count; i++)
        {
            Assert.Equal(0x060000F0u, eight[i][0]);
            Assert.Equal(0x32001122u, eight[i][1]);
            Assert.Equal(0x00004455u, eight[i][3]);
        }
        // scale 4 at depth 0x100 -> (4 << 9) / 0x100 = 8; angle 0 starts the fan at +X.
        Assert.Equal((uint)((0x200 << 16) | (0x100 + 8)), eight[1][4]);

        var four = GlowNodeGeometry.EmitGouraudDisc(0x100, 0x200, 0x100, 0x00112233u, 0x00445566u, 4, 4, 0x10, 0);
        Assert.Equal(5, four.Count); // four triangles plus the draw-mode packet
        Assert.Equal(0x060000F0u, four[1][0]);

        // The retail ROM sine table, not the harness's planned samples, places the rim.
        var (sin, cos) = RetailAngles.SinCos(0);
        Assert.Equal(0, sin);
        Assert.Equal(0x10000, cos);
    }

    private sealed class RecordingSink : IPrimitiveSink
    {
        public List<(int X0, int Y0, int X1, int Y1, int X2, int Y2, byte R, byte G, byte B)> Triangles { get; } = new();

        public void TexturedTriangle(
            int x0, int y0, int u0, int v0, byte r0, byte g0, byte b0,
            int x1, int y1, int u1, int v1, byte r1, byte g1, byte b1,
            int x2, int y2, int u2, int v2, byte r2, byte g2, byte b2,
            ushort tpage, ushort clut, bool semi)
        {
        }

        public void FlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue) =>
            Triangles.Add((x0, y0, x1, y1, x2, y2, red, green, blue));

        public void SemiTransparentFlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue, int abr)
        {
        }
    }
}
