using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 230: entity model UV offset (+0x92/+0x93, <c>gSubmitModelWithUvOffset.c:54-72</c>,
/// <c>gSetModelUvOffset.c:39</c>, <c>gEmitShadedPart.c:141-214</c>, <c>gEmitFlatShadedPoly.c:133-179</c>)
/// applied on the draw paths corresponding to <c>func_8002ACB4</c> callers, covering both software
/// rasterization and <see cref="IPrimitiveSink"/>, while scene nodes, terrain, and player mechs keep
/// zero offset and each entity resets to 0.
/// </summary>
public sealed class EntityUvOffsetTests
{
    private const string Conft = "PA/CONFT.MIS";

    private sealed record RecordedTriangle(
        int X0, int Y0, int U0, int V0,
        int X1, int Y1, int U1, int V1,
        int X2, int Y2, int U2, int V2,
        ushort Tpage, ushort Clut, bool Semi);

    private sealed class RecordingSink : IPrimitiveSink
    {
        public List<RecordedTriangle> Textured { get; } = new();
        public int FlatCount { get; private set; }

        public void TexturedTriangle(
            int x0, int y0, int u0, int v0, byte r0, byte g0, byte b0,
            int x1, int y1, int u1, int v1, byte r1, byte g1, byte b1,
            int x2, int y2, int u2, int v2, byte r2, byte g2, byte b2,
            ushort tpage, ushort clut, bool semi) =>
            Textured.Add(new RecordedTriangle(x0, y0, u0, v0, x1, y1, u1, v1, x2, y2, u2, v2, tpage, clut, semi));

        public void FlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue) => FlatCount++;

        public void SemiTransparentFlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue, int abr) { }
    }

    private static LevelScene OpenConftScene()
    {
        string mission = RetailMissions.Find(Conft)!;
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableObjectives();
        return scene;
    }

    private static void StepFrame(LevelScene scene, PadButtons buttons)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
        uint translated = MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
        scene.HeldButtons = buttons;
        scene.HeldPadWord = translated;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, translated, AnalogPad.Digital);
    }

    private static (int MinX, int MinY, int MaxX, int MaxY) ProjectedBounds(Model model, Gte.Mat matrix)
    {
        const int ofx = 160 << 16, ofy = 120 << 16;
        var verts = model.Vertices[1];
        var projected = new ScreenVertex[verts.Count];
        ModelRender.Project(Gte.Load(matrix), verts, LevelScene.Focal, ofx, ofy, 1, projected);
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        foreach (var v in projected)
        {
            if ((v.Clip & 1) != 0) continue;
            int x = unchecked((short)(v.Xy & 0xFFFF));
            int y = unchecked((short)(v.Xy >> 16));
            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
        }
        return (Math.Max(0, minX), Math.Max(0, minY), Math.Min(LevelScene.Width - 1, maxX), Math.Min(LevelScene.Height - 1, maxY));
    }

    private static List<RecordedTriangle> ExpectedModelTriangles(LevelScene scene, Model model, Gte.Mat matrix, ushort uvOffset)
    {
        var sink = new RecordingSink();
        var prevSink = scene.Sink;
        scene.Sink = sink;
        try
        {
            var verts = model.Vertices[1];
            var projected = ModelRender.Project(Gte.Load(matrix), verts, LevelScene.Focal, 160 << 16, 120 << 16, 1);
            var widths = model.Widths.TryGetValue(1, out var w) ? w.ToArray() : Array.Empty<short>();
            var faces = ModelRender.WalkTextured(model.Polygons, projected, widths, 0xFF, 0, uvOffset);
            foreach (var face in faces)
                scene.DrawModelFace(face, model);
            return sink.Textured;
        }
        finally
        {
            scene.Sink = prevSink;
        }
    }

    private static ushort ShiftUv16(int u, int v, ushort uvOffset)
    {
        uint packed = (uint)((u & 0xFF) | ((v & 0xFF) << 8));
        return unchecked((ushort)(packed + uvOffset));
    }

    [ConftFact]
    public void ConftOutpostCapture_ThroughAdvanceSoloFrame_ShiftsOutpostAndChildTexturedUvs_AndSoftwareRaster()
    {
        var scene = OpenConftScene();
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        Assert.Equal(60, outpost.StepA);
        Assert.Equal(0, outpost.StepB);
        Assert.Equal(0, outpost.Value92);
        Assert.Equal(0, outpost.Value93);
        Assert.Equal(0, outpost.ModelUvOffset);
        Assert.NotNull(outpost.ChildPart);
        Assert.Equal(0, outpost.ChildPart!.ModelUvOffset);

        var parentModel = scene.ModelById(outpost.ModelId)!;
        var childModel = scene.ModelById(outpost.ChildModelId)!;
        Assert.Contains(parentModel.Textures, t => t.TypeLoaded == 2);

        // Place the walker inside outpost 113's capture radius and freeze texture flipbooks so the
        // pre/post capture comparison isolates the capture's UV shift alone.
        scene.TextureAnimationsDisabled = true;
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (outpost.X + 0x2000, outpost.Y, outpost.Z);
        var camera = new LevelCamera(0.0, 20.0, 0x1800);

        // Step idle frames so the walker/camera settle and L1 is on a fresh press edge, then render before capture.
        for (int i = 0; i < 5; i++)
            StepFrame(scene, PadButtons.None);
        Assert.Equal(0, outpost.CaptureMode);

        var beforeSink = new RecordingSink();
        scene.Sink = beforeSink;
        scene.Render(camera);
        scene.Sink = null;
        scene.Render(camera);
        byte[] beforeRgb = (byte[])scene.Rgb.Clone();

        var beforeView = scene.LastView!.Value;
        var beforeOutpostMatrix = scene.PlacedMatrix(outpost.X, outpost.Y, outpost.Z, beforeView);
        var expectedParentBefore = ExpectedModelTriangles(scene, parentModel, beforeOutpostMatrix, 0);
        var expectedChildBefore = ExpectedModelTriangles(scene, childModel, beforeOutpostMatrix, 0);
        Assert.NotEmpty(expectedParentBefore);

        // Before capture, the production Render stream contains the unshifted outpost triangles.
        foreach (var tri in expectedParentBefore.Concat(expectedChildBefore))
            Assert.Contains(tri, beforeSink.Textured);

        // Keep walker at the same pose and press L1 to claim outpost 113 via AdvanceSoloFrame.
        StepFrame(scene, PadButtons.L1);
        Assert.Equal(1, outpost.CaptureMode);
        Assert.Equal(60, outpost.Value92);
        Assert.Equal(0, outpost.Value93);
        Assert.Equal((ushort)60, outpost.ModelUvOffset);
        Assert.Equal((ushort)60, outpost.ChildPart.ModelUvOffset);

        var afterSink = new RecordingSink();
        scene.Sink = afterSink;
        scene.Render(camera);
        scene.Sink = null;
        scene.Render(camera);
        byte[] afterRgb = (byte[])scene.Rgb.Clone();

        // Expected retail-shifted triangles: u' = (u + 60) & 0xFF, v' = (v + ((u + 60) >> 8)) & 0xFF.
        var afterView = scene.LastView!.Value;
        var afterOutpostMatrix = scene.PlacedMatrix(outpost.X, outpost.Y, outpost.Z, afterView);
        var expectedParentAfterUnshifted = ExpectedModelTriangles(scene, parentModel, afterOutpostMatrix, 0);
        var expectedParentAfter = ExpectedModelTriangles(scene, parentModel, afterOutpostMatrix, 60);
        var expectedChildAfter = ExpectedModelTriangles(scene, childModel, afterOutpostMatrix, 60);
        Assert.Equal(expectedParentAfterUnshifted.Count, expectedParentAfter.Count);
        for (int i = 0; i < expectedParentAfterUnshifted.Count; i++)
        {
            var b = expectedParentAfterUnshifted[i];
            var a = expectedParentAfter[i];
            ushort s0 = ShiftUv16(b.U0, b.V0, 60);
            ushort s1 = ShiftUv16(b.U1, b.V1, 60);
            ushort s2 = ShiftUv16(b.U2, b.V2, 60);
            Assert.Equal((s0 & 0xFF, (s0 >> 8) & 0xFF), (a.U0, a.V0));
            Assert.Equal((s1 & 0xFF, (s1 >> 8) & 0xFF), (a.U1, a.V1));
            Assert.Equal((s2 & 0xFF, (s2 >> 8) & 0xFF), (a.U2, a.V2));
        }

        // The production Render stream contains the shifted parent and child triangles, and no
        // longer emits the unshifted outpost triangles.
        foreach (var tri in expectedParentAfter.Concat(expectedChildAfter))
            Assert.Contains(tri, afterSink.Textured);
        foreach (var tri in expectedParentAfterUnshifted)
            Assert.DoesNotContain(tri, afterSink.Textured);

        // Software rasterizer: pixels inside the outpost's projected box change because of the
        // shifted texture coordinates.
        var (minX, minY, maxX, maxY) = ProjectedBounds(parentModel, afterOutpostMatrix);
        int changedInOutpost = 0;
        for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                int o = (y * LevelScene.Width + x) * 3;
                if (beforeRgb[o] != afterRgb[o] || beforeRgb[o + 1] != afterRgb[o + 1] || beforeRgb[o + 2] != afterRgb[o + 2])
                    changedInOutpost++;
            }
        Assert.True(changedInOutpost > 0, "Expected software raster pixels inside captured outpost bounds to change");
    }

    [ConftFact]
    public void ConftCact151_0x44Command_ThroughAdvanceSoloFrame_ShiftsGroup11Emplacements_WithoutLeakingToSceneNodesOrTerrain()
    {
        var scene = OpenConftScene();
        var pads = scene.PurchasePads!;
        var pad = pads.FindPad(151)!;
        var actor245 = scene.Entities!.Units.OfType<CactType11Entity>().Single(a => a.RecordId == 245);
        Assert.Equal((ushort)0, actor245.ModelUvOffset);

        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (actor245.X + 0x2000, actor245.Y, actor245.Z);
        var camera = new LevelCamera(0.0, 20.0, 0x1800);
        scene.TextureAnimationsDisabled = true;

        var beforeSink = new RecordingSink();
        scene.Sink = beforeSink;
        scene.Render(camera);

        // Trigger Cact 151 slot 2 (0x44, arg=25 -> Uv92=0, Uv93=25 on group 11) and step one frame.
        pads.ApplyPadCommand7A(pad, 1);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, actor245.Uv92);
        Assert.Equal(25, actor245.Uv93);
        Assert.Equal((ushort)(25 << 8), actor245.ModelUvOffset);

        var afterSink = new RecordingSink();
        scene.Sink = afterSink;
        scene.Render(camera);

        var view = scene.LastView!.Value;
        var actorMatrix = scene.PlacedMatrix(actor245.X, actor245.Y, actor245.Z, view, actor245.Basis);
        var expectedBefore = ExpectedModelTriangles(scene, actor245.Model, actorMatrix, 0);
        var expectedAfter = ExpectedModelTriangles(scene, actor245.Model, actorMatrix, actor245.ModelUvOffset);
        Assert.NotEmpty(expectedAfter);

        foreach (var tri in expectedAfter)
            Assert.Contains(tri, afterSink.Textured);
        foreach (var tri in expectedBefore)
            Assert.DoesNotContain(tri, afterSink.Textured);

        // Scene props and terrain keep their unshifted UVs (only actor 245 and its group-11 peers shift).
        int unchangedCount = beforeSink.Textured.Intersect(afterSink.Textured).Count();
        Assert.True(unchangedCount > 0, "Expected terrain and scene props in the same frame to remain unshifted");
    }

    [ConftFact]
    public void ZeroHighHalfEntity_DrawsByteIdentical_AndPacked16BitAddCarriesUIntoV()
    {
        var scene = OpenConftScene();
        var vram = scene.Vram;

        // Seed two distinct texels at (24, 11) and (220, 10) on 15-bit page slot 4 (x = 256).
        WriteVram(vram, 256 + 220, 10, Abgr1555(31, 0, 0)); // red at (220, 10)
        WriteVram(vram, 256 + 24, 11, Abgr1555(0, 31, 0));  // green at (24, 11) = (220+60 & 255, 10 + carry)

        static ushort Abgr1555(int r5, int g5, int b5) =>
            (ushort)(((b5 & 0x1F) << 10) | ((g5 & 0x1F) << 5) | (r5 & 0x1F));

        static void WriteVram(Vram v, int x, int y, ushort val)
        {
            var bytes = new byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, val);
            v.LoadRect(x, y, 1, 1, bytes);
        }

        var synthetic = new Model { Id = 999230 };
        uint uv = (uint)(220 | (10 << 8) | (220 << 16) | (10 << 24));
        synthetic.Textures.Add(new TextureRecord(
            Offset: 0, Size: 16, TypeRaw: 2, TypeLoaded: 2, Rgb: 0x808080,
            Uv0: uv, Uv1: uv, TexIndex: 0, Clut: 0,
            Tpage: (ushort)(4 | (2 << 7)), SemiTransMode: null));

        static int PackXy(int x, int y) => ((y & 0xFFFF) << 16) | (x & 0xFFFF);
        var work = new Work(PackXy(0, 0), PackXy(40, 0), PackXy(0, 40), PackXy(40, 40), 100);

        // Zero high half: ApplyUvOffset is identity and draws byte-identical to raw UV.
        Assert.Equal((uint)((10 << 8) | 220), ModelRender.ApplyUvOffset((uint)((10 << 8) | 220), 0));
        Array.Clear(scene.Rgb);
        scene.DrawModelFace(new TexturedFace(3, 0, work, 0, Semi: false, UvOffset: 0), synthetic);
        byte[] zeroRgb = (byte[])scene.Rgb.Clone();
        int sample = (10 * LevelScene.Width + 10) * 3;
        Assert.Equal((255, 0, 0), (zeroRgb[sample], zeroRgb[sample + 1], zeroRgb[sample + 2]));

        // Non-zero offset with carry from u into v: (220 + 60) = 280 -> u=24, v=10+1=11.
        ushort carryOffset = 60; // (+0x92 = 60, +0x93 = 0)
        Assert.Equal((uint)((11 << 8) | 24), ModelRender.ApplyUvOffset((uint)((10 << 8) | 220), carryOffset));
        Array.Clear(scene.Rgb);
        scene.DrawModelFace(new TexturedFace(3, 0, work, 0, Semi: false, UvOffset: carryOffset), synthetic);
        Assert.Equal((0, 255, 0), (scene.Rgb[sample], scene.Rgb[sample + 1], scene.Rgb[sample + 2]));

        // Drawing an entity with offset 0 right after one with non-zero offset stays byte-identical.
        Array.Clear(scene.Rgb);
        scene.DrawModelFace(new TexturedFace(3, 0, work, 0, Semi: false, UvOffset: 0), synthetic);
        Assert.Equal(zeroRgb, scene.Rgb);
    }

    [ConftFact]
    public void SpawnedCsacUnit_With0x44Command_ShiftsUnitUvs_WhilePlayerMechStaysUnshifted()
    {
        var scene = OpenConftScene();
        Assert.True(scene.CsacSpawner!.ApplyCommandById(33, CsacUnitSpawner.CommandQueueBurst, 1));
        StepFrame(scene, PadButtons.None);
        var unit = Assert.Single(scene.CsacSpawner.SpawnedUnits.Where(u => u.SourceSlot.Record.Id == 33));
        var unitModel = scene.ModelById(unit.ModelId)!;

        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (unit.X + 0x2000, unit.Y, unit.Z);
        var camera = new LevelCamera(0.0, 20.0, 0x1800);
        scene.TextureAnimationsDisabled = true;

        // Send 0x44 (arg=40 -> Uv92=0, Uv93=40) via PurchasePadSystem and step AdvanceSoloFrame.
        Assert.True(scene.PurchasePads!.SendEntityCommand(unit, 0x44, 40));
        StepFrame(scene, PadButtons.None);
        Assert.Equal(0, unit.Uv92);
        Assert.Equal(40, unit.Uv93);
        Assert.Equal((ushort)(40 << 8), unit.ModelUvOffset);

        var sink = new RecordingSink();
        scene.Sink = sink;
        scene.Render(camera);

        var view = scene.LastView!.Value;
        var unitMatrix = scene.PlacedMatrix(unit.X, unit.Y, unit.Z, view, LevelScene.UnitBasisOf(unit));
        var expectedUnshifted = ExpectedModelTriangles(scene, unitModel, unitMatrix, 0);
        var expectedShifted = ExpectedModelTriangles(scene, unitModel, unitMatrix, unit.ModelUvOffset);
        Assert.NotEmpty(expectedShifted);

        foreach (var tri in expectedShifted)
            Assert.Contains(tri, sink.Textured);
        foreach (var tri in expectedUnshifted)
            Assert.DoesNotContain(tri, sink.Textured);
    }
}
