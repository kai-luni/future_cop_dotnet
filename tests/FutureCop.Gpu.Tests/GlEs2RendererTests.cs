using Xunit;

namespace FutureCop.Gpu.Tests;

public class GlEs2RendererTests
{
    private static readonly TextureKey KeyA = new(0x0000, 0x0000);
    private static readonly TextureKey KeyB = new(0x0040, 0x0010);

    private const int Stride = GlEs2Renderer.FloatsPerVertex;
    /// <summary>Six backdrop vertices, always in front of the scene.</summary>
    private const int BackdropFloats = 6 * Stride;

    private static (GlEs2Renderer Renderer, FakeGpuApi Gl) Create()
    {
        var gl = new FakeGpuApi();
        return (new GlEs2Renderer(gl), gl);
    }

    /// <summary>Triangle with distinct position/uv/colour values so the vertex layout is checkable.</summary>
    private static Ps1Primitive Tri(TextureKey key, bool semi = false, float dx = 0, int sortKey = 0)
    {
        var a = new Ps1Vertex(dx, 0, 10, 20, 128, 64, 32);
        var b = new Ps1Vertex(dx + 4, 0, 18, 20, 128, 64, 32);
        var c = new Ps1Vertex(dx, 4, 10, 28, 128, 64, 32);
        return new Ps1Primitive(key, semi, in a, in b, in c, sortKey);
    }

    private static void Upload(GlEs2Renderer renderer, TextureKey key, byte value = 255)
    {
        byte[] pixels = new byte[VramTextureCache.BytesPerTexture];
        Array.Fill(pixels, value);
        renderer.UploadTexture(key, pixels);
    }

    private static (float X, float Y) Position(float[] vertices, int vertex) =>
        (vertices[vertex * Stride], vertices[vertex * Stride + 1]);

    private static (float U, float V) TexCoord(float[] vertices, int vertex) =>
        (vertices[vertex * Stride + 2], vertices[vertex * Stride + 3]);

    private static float Mode(float[] vertices, int vertex) => vertices[vertex * Stride + 7];

    private static void AssertPremultipliedBlend(DrawRecord draw)
    {
        Assert.True(draw.BlendEnabled);
        Assert.Equal(GlEnums.FuncAdd, draw.BlendEquation);
        Assert.Equal(GlEnums.One, draw.BlendSource);
        Assert.Equal(GlEnums.OneMinusSrcAlpha, draw.BlendDestination);
    }

    private static void AssertSubtractBlend(DrawRecord draw)
    {
        Assert.True(draw.BlendEnabled);
        Assert.Equal(GlEnums.FuncReverseSubtract, draw.BlendEquation);
        Assert.Equal(GlEnums.One, draw.BlendSource);
        Assert.Equal(GlEnums.One, draw.BlendDestination);
    }

    // ------------------------------------------------------------------ backdrop

    [Fact]
    public void BackdropQuadCoversTheWholeScreenAndIsDrawnFirst()
    {
        // GLView clears its own framebuffer, so the renderer has to fill the frame with geometry
        // instead of relying on glClearColor (whose float parameters arrive as 0.0 on the device).
        var (renderer, gl) = Create();
        using (renderer)
        {
            renderer.Render(new[] { Tri(KeyA) });

            DrawRecord first = gl.Draws[0];
            Assert.Equal(GlEnums.Triangles, first.Mode);
            Assert.Equal(0, first.First);
            Assert.All(first.Modes[..6], m => Assert.Equal((float)Ps1AlphaMode.Backdrop, m));
            // The backdrop leaves with alpha 1, so the premultiplied state replaces the pixel.
            AssertPremultipliedBlend(first);

            float[] v = gl.Vertices;
            Assert.Equal((0f, 0f), Position(v, 0));
            Assert.Equal((GlEs2Renderer.ScreenWidth, 0f), Position(v, 1));
            Assert.Equal((0f, GlEs2Renderer.ScreenHeight), Position(v, 2));
            Assert.Equal((GlEs2Renderer.ScreenWidth, 0f), Position(v, 3));
            Assert.Equal((GlEs2Renderer.ScreenWidth, GlEs2Renderer.ScreenHeight), Position(v, 4));
            Assert.Equal((0f, GlEs2Renderer.ScreenHeight), Position(v, 5));

            // Geometry, not glClear: the interface's Clear takes only a bit mask, and it is not used.
            Assert.Equal(0, gl.CountCalls("Clear("));
        }
    }

    [Fact]
    public void BackdropColorReachesTheShaderAsAFloat4Uniform()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            renderer.SetBackdropColor(0.10f, 0.25f, 0.45f);
            Assert.Equal((0.10f, 0.25f, 0.45f), renderer.BackdropColor);

            renderer.Render(ReadOnlySpan<Ps1Primitive>.Empty);

            float[] uniform = gl.Uniform("uBackdrop");
            Assert.Equal(4, uniform.Length);
            Assert.Equal(0.10f, uniform[0], 5);
            Assert.Equal(0.25f, uniform[1], 5);
            Assert.Equal(0.45f, uniform[2], 5);
            Assert.Equal(1f, uniform[3]);
            Assert.Equal(uniform, Assert.Single(gl.BackdropDraws).Backdrop);
            Assert.Contains(gl.Calls, c => c.StartsWith("Uniform4fv(", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void BackdropColorIsClampedAndDefaultsToOpaqueBlack()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            Assert.Equal((0f, 0f, 0f), renderer.BackdropColor);

            renderer.SetBackdropColor(2f, -1f, 0.5f);
            Assert.Equal((1f, 0f, 0.5f), renderer.BackdropColor);

            renderer.Render(ReadOnlySpan<Ps1Primitive>.Empty);
            Assert.Equal(new[] { 1f, 0f, 0.5f, 1f }, gl.Uniform("uBackdrop"));
        }
    }

    [Fact]
    public void BackdropJoinsTheFirstSceneRunAndStaysInFrontOfIt()
    {
        // The backdrop samples nothing, so it shares the first textured run (one draw call); its
        // six vertices still come first, so the fill never covers the scene.
        var (renderer, gl) = Create();
        using (renderer)
        {
            Upload(renderer, KeyA);
            renderer.Render(new[] { Tri(KeyA) });

            DrawRecord draw = Assert.Single(gl.Draws);
            Assert.Equal(0, draw.First);
            Assert.Equal(9, draw.Count);
            Assert.Equal(Enumerable.Repeat((float)Ps1AlphaMode.Backdrop, 6)
                .Concat(Enumerable.Repeat((float)Ps1AlphaMode.Single, 3)), draw.Modes);
            Assert.NotEqual(gl.FirstTextureId, draw.Texture); // the page atlas, not the white page
            Assert.Equal(1, renderer.LastDrawCalls);
            Assert.Equal(1, renderer.LastTriangleCount);
        }
    }

    // ---------------------------------------------------------------- batching

    [Fact]
    public void OpaquePrimitivesWithSameState_ProduceOneDrawCall()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            Ps1Primitive[] prims = { Tri(KeyA), Tri(KeyA, dx: 10), Tri(KeyA, dx: 20) };
            renderer.Render(prims);

            DrawRecord draw = Assert.Single(gl.Draws);
            Assert.Equal(GlEnums.Triangles, draw.Mode);
            Assert.Equal(15, draw.Count);
            Assert.All(gl.SceneTriangles, t => Assert.Equal((float)Ps1AlphaMode.Single, t.Mode));
            Assert.Equal(1, renderer.LastDrawCalls);
            Assert.Equal(3, renderer.LastTriangleCount);
        }
    }

    [Fact]
    public void TexturePagesShareTheAtlasAndKeepTheirOwnSlotOffset()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            Upload(renderer, KeyA);
            Upload(renderer, KeyB);

            Ps1Primitive[] prims = { Tri(KeyA), Tri(KeyB, dx: 10), Tri(KeyA, dx: 20) };
            renderer.Render(prims);

            // One texture for every page: no split, no rebind.
            Assert.Single(gl.Draws);
            Assert.Equal(1, renderer.LastDrawCalls);
            Assert.Equal(1f / GlEs2Renderer.AtlasSize, gl.Draws[0].TexScale);

            // The page-local texel coordinates move by the page's atlas slot.
            var (bx, by) = GlEs2Renderer.SlotOrigin(1);
            float[] v = gl.Vertices;
            Assert.Equal((10f, 20f), TexCoord(v, 6));
            Assert.Equal((10f + bx, 20f + by), TexCoord(v, 9));
            Assert.Equal((18f + bx, 20f + by), TexCoord(v, 10));
            Assert.Equal((10f, 20f), TexCoord(v, 12));
            Assert.Equal(new[] { (gl.Draws[0].Texture, 0, 0, 256, 256), (gl.Draws[0].Texture, bx, by, 256, 256) },
                gl.SubImages.ToArray());
        }
    }

    [Fact]
    public void PagesBeyondTheAtlasGetTheirOwnTextureAndSplitTheBatch()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            for (int i = 0; i < GlEs2Renderer.AtlasSlots; i++) Upload(renderer, new TextureKey(0, (ushort)(i + 1)));
            var overflow = new TextureKey(0, 0x7FFF);
            Upload(renderer, overflow);
            Assert.Equal(GlEs2Renderer.AtlasSlots + 1, renderer.TextureCount);

            renderer.Render(new[] { Tri(new TextureKey(0, 1)), Tri(overflow, dx: 10), Tri(new TextureKey(0, 1), dx: 20) });

            Assert.Equal(3, gl.Draws.Count);
            Assert.Equal(gl.Draws[0].Texture, gl.Draws[2].Texture);
            Assert.NotEqual(gl.Draws[0].Texture, gl.Draws[1].Texture);
            Assert.Equal(1f / VramTextureCache.TextureSize, gl.Draws[1].TexScale);
            Assert.Equal(1f / GlEs2Renderer.AtlasSize, gl.Draws[2].TexScale);
            // The separate page keeps page-local texel coordinates.
            Assert.Equal((10f, 20f), TexCoord(gl.Vertices, 9));
        }
    }

    [Theory]
    // ABR 0, 1 and 3 share the premultiplied state: one triangle, its mode names the ABR.
    [InlineData(0, Ps1AlphaMode.SemiAverage)]
    [InlineData(1, Ps1AlphaMode.SemiAdd)]
    [InlineData(3, Ps1AlphaMode.SemiQuarter)]
    public void SemiTransparentPrimitive_IsOneTriangleUnderThePremultipliedState(int abr, Ps1AlphaMode mode)
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            TextureKey key = new((ushort)(abr << 5), 0);
            Assert.Equal(abr, key.Abr);
            renderer.Render(new[] { Tri(key, semi: true), Tri(KeyA, dx: 10) });

            Assert.Equal(new[] { (float)mode, (float)Ps1AlphaMode.Single }, gl.SceneTriangles.Select(t => t.Mode));
            DrawRecord draw = Assert.Single(gl.Draws);
            AssertPremultipliedBlend(draw);
            Assert.Equal(2, renderer.LastTriangleCount);
        }
    }

    [Fact]
    public void SubtractiveSemiPrimitive_DrawsStpTexelsSubtractedThenTheRestOpaque()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            TextureKey key = new((ushort)(2 << 5), 0); // ABR2
            renderer.Render(new[] { Tri(key, semi: true), Tri(KeyA, dx: 10) });

            var triangles = gl.SceneTriangles;
            Assert.Equal(new[] { (float)Ps1AlphaMode.SemiSubtract, (float)Ps1AlphaMode.OpaqueTexels,
                (float)Ps1AlphaMode.Single }, triangles.Select(t => t.Mode));
            AssertSubtractBlend(triangles[0].Draw);
            AssertPremultipliedBlend(triangles[1].Draw);
            // Both passes of the primitive sit in front of the following primitive.
            Assert.Equal(0f, Position(gl.Vertices, 6).X);
            Assert.Equal(0f, Position(gl.Vertices, 9).X);
            Assert.Equal(10f, Position(gl.Vertices, 12).X);
            // backdrop | subtract pass | opaque pass + next primitive
            Assert.Equal(3, renderer.LastDrawCalls);
            Assert.Equal(2, renderer.LastTriangleCount);
        }
    }

    [Theory]
    [InlineData(0, Ps1AlphaMode.SemiFlatAverage)]
    [InlineData(1, Ps1AlphaMode.SemiFlatAdd)]
    [InlineData(2, Ps1AlphaMode.SemiFlatSubtract)]
    [InlineData(3, Ps1AlphaMode.SemiFlatQuarter)]
    public void SemiTransparentFlatPrimitive_BlendsByTheAbrItsKeyCarries(int abr, Ps1AlphaMode mode)
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            var key = TextureKey.FlatSemi(abr);
            Assert.True(key.IsFlat);
            Assert.Equal(abr, key.Abr);
            Upload(renderer, KeyA);
            // An opaque model face, a 0x62 TILE drawn under this ABR (a point tile without a
            // texture page, LevelScene.DrawPointTile) and another opaque face, between textured
            // triangles: the flat ones sample nothing, so they never force a texture switch.
            Ps1Primitive[] prims =
            {
                Tri(KeyA), Tri(TextureKey.Flat, dx: 10), Tri(key, semi: true, dx: 20), Tri(TextureKey.Flat, dx: 30),
                Tri(KeyA, dx: 40),
            };
            renderer.Render(prims);

            var triangles = gl.SceneTriangles;
            Assert.Equal(new[] { (float)Ps1AlphaMode.Single, (float)Ps1AlphaMode.Flat, (float)mode,
                (float)Ps1AlphaMode.Flat, (float)Ps1AlphaMode.Single }, triangles.Select(t => t.Mode));
            if (abr == 2) AssertSubtractBlend(triangles[2].Draw);
            else AssertPremultipliedBlend(triangles[2].Draw);
            // Even a run of its own (the subtractive TILE) keeps the bound page: no rebind.
            Assert.All(triangles, t => Assert.Equal(triangles[0].Draw.Texture, t.Draw.Texture));
            Assert.Equal(abr == 2 ? 3 : 1, renderer.LastDrawCalls);
            Assert.Equal(5, renderer.LastTriangleCount);
        }
    }

    [Fact]
    public void StreamOrderWinsOverSortKey()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            Ps1Primitive[] prims = { Tri(KeyA, dx: 0, sortKey: 300), Tri(KeyA, dx: 10, sortKey: 200), Tri(KeyA, dx: 20, sortKey: 100) };
            renderer.Render(prims);

            float[] v = gl.Vertices;
            Assert.Equal(BackdropFloats + 9 * Stride, v.Length);
            Assert.Equal(0f, v[BackdropFloats + 0 * Stride]);
            Assert.Equal(10f, v[BackdropFloats + 3 * Stride]);
            Assert.Equal(20f, v[BackdropFloats + 6 * Stride]);
        }
    }

    [Fact]
    public void VertexLayoutIsPositionUvColourMode()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            renderer.Render(new[] { Tri(KeyA) });

            float[] v = gl.Vertices;
            float single = (float)Ps1AlphaMode.Single;
            Assert.Equal(BackdropFloats + 3 * Stride, v.Length);
            Assert.Equal(new[] { 0f, 0f, 10f, 20f, 128f, 64f, 32f, single }, v[BackdropFloats..(BackdropFloats + Stride)]);
            Assert.Equal(new[] { 4f, 0f, 18f, 20f, 128f, 64f, 32f, single },
                v[(BackdropFloats + Stride)..(BackdropFloats + 2 * Stride)]);
            Assert.Equal(new[] { 0f, 4f, 10f, 28f, 128f, 64f, 32f, single },
                v[(BackdropFloats + 2 * Stride)..(BackdropFloats + 3 * Stride)]);
        }
    }

    [Fact]
    public void EmptyFrame_StillPaintsOnlyTheBackdrop()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            renderer.Render(ReadOnlySpan<Ps1Primitive>.Empty);

            DrawRecord draw = Assert.Single(gl.Draws);
            Assert.Equal((float)Ps1AlphaMode.Backdrop, draw.AlphaMode);
            Assert.Equal(0, draw.First);
            Assert.Equal(6, draw.Count);
            // Nothing textured joined the run, so the white page is bound for the sampler.
            Assert.Equal(gl.FirstTextureId, draw.Texture);
            Assert.Equal(1, renderer.LastDrawCalls);
            Assert.Equal(0, renderer.LastTriangleCount);
        }
    }

    [Fact]
    public void UnknownTexture_FallsBackToTheWhiteTexture()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            renderer.Render(new[] { Tri(KeyA) });

            Assert.Equal(gl.FirstTextureId, Assert.Single(gl.SceneDraws).Texture);
            Assert.Equal(1f / VramTextureCache.TextureSize, gl.Draws[0].TexScale);
            Assert.False(renderer.HasTexture(KeyA));
        }
    }

    [Fact]
    public void UploadedTextureIsUsedAndReused()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            Upload(renderer, KeyA);
            Upload(renderer, KeyB);
            Assert.True(renderer.HasTexture(KeyA));
            Assert.Equal(2, renderer.TextureCount); // two uploads, the white fallback is not counted

            renderer.Render(new[] { Tri(KeyB) });
            int texture = Assert.Single(gl.SceneDraws).Texture;
            Assert.NotEqual(gl.FirstTextureId, texture);

            // Re-uploading rewrites the same atlas slot (used after a VRAM invalidation).
            Upload(renderer, KeyB, 0);
            renderer.Render(new[] { Tri(KeyB) });
            Assert.Equal(texture, gl.SceneDraws[1].Texture);
            Assert.Equal(2, renderer.TextureCount);
            Assert.Equal(gl.SubImages[1], gl.SubImages[2]);
            Assert.Equal(2, gl.GeneratedTextures); // white page + atlas
        }
    }

    [Fact]
    public void ClearTexturesKeepsTheAtlasAllocatedAndRefillsItFromTheFirstSlot()
    {
        // A VRAM revision clears every page; re-allocating 2048x2048 RGBA each time would cost
        // 16 MiB of driver work, so only the slot table is reset.
        var (renderer, gl) = Create();
        using (renderer)
        {
            Upload(renderer, KeyA);
            Upload(renderer, KeyB);
            renderer.ClearTextures();
            Assert.False(renderer.HasTexture(KeyA));
            Assert.Equal(0, renderer.TextureCount);
            Assert.Empty(gl.DeletedTextures);

            Upload(renderer, KeyB);
            Assert.Equal(1, gl.CountCalls("TexImage2D(3553,0,6408,2048,2048,"));
            Assert.Equal((0, 0), (gl.SubImages[^1].X, gl.SubImages[^1].Y));
            renderer.Render(new[] { Tri(KeyB) });
            Assert.Equal(gl.SubImages[^1].Texture, Assert.Single(gl.SceneDraws).Texture);
        }
    }

    [Fact]
    public void VertexBufferGrowsWithoutSplittingTheBatch()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            Ps1Primitive[] prims = new Ps1Primitive[600];
            for (int i = 0; i < prims.Length; i++) prims[i] = Tri(KeyA, dx: i);

            renderer.Render(prims);

            DrawRecord draw = Assert.Single(gl.Draws);
            Assert.Equal(0, draw.First);
            Assert.Equal(1806, draw.Count);
            Assert.Equal(1806 * Stride, gl.VertexFloatCount);
            Assert.True(renderer.VertexCapacity >= 1806);
        }
    }

    [Fact]
    public void FailedVertexBufferGrowthLeavesCapacityUnchangedAndSkipsUploadAndDraw()
    {
        var gl = new FakeGpuApi();
        using var renderer = new GlEs2Renderer(gl);
        int initialCapacity = renderer.VertexCapacity;
        var primitives = Enumerable.Repeat(Tri(KeyA), initialCapacity / 3).ToArray();
        gl.NextBufferAllocationError = 0x0505; // GL_OUT_OF_MEMORY

        var exception = Assert.Throws<InvalidOperationException>(() => renderer.Render(primitives));
        Assert.Contains("0x0505", exception.Message);
        Assert.Contains("glBufferData", exception.Message);
        Assert.Equal(initialCapacity, renderer.VertexCapacity);
        Assert.Equal(0, gl.BufferSubDataCalls);
        Assert.Empty(gl.Draws);

        renderer.Render(primitives);
        Assert.True(renderer.VertexCapacity > initialCapacity);
        Assert.Equal(1, gl.BufferSubDataCalls);
        Assert.Single(gl.SceneDraws);
    }

    [Fact]
    public void SetViewportForwardsToGl()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            renderer.SetViewport(640, 480);
            Assert.Equal((0, 0, 640, 480), gl.Viewports[^1]);
            renderer.Render(new[] { Tri(KeyA) });
            Assert.Equal((0, 0, 640, 480), gl.Viewports[^1]);
        }
    }

    // ----------------------------------------------------------- overlay layer

    private static byte[] OverlayLayer(byte value = 0x40)
    {
        var layer = new byte[GlEs2Renderer.OverlayBytes];
        Array.Fill(layer, value);
        return layer;
    }

    [Fact]
    public void OverlayIsDrawnOverTheWholeFrameAfterTheLastPrimitive()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            Upload(renderer, KeyA);
            renderer.SetOverlay(OverlayLayer());
            Assert.True(renderer.HasOverlay);
            renderer.Render(new[] { Tri(KeyA) });

            DrawRecord overlay = Assert.Single(gl.OverlayDraws);
            Assert.Same(gl.Draws[^1], overlay);
            Assert.Equal(6, overlay.Count);
            Assert.All(overlay.Modes, m => Assert.Equal((float)Ps1AlphaMode.Overlay, m));
            Assert.NotEqual(gl.SceneDraws[0].Texture, overlay.Texture);
            Assert.Equal(1f / GlEs2Renderer.ScreenWidth, overlay.TexScale);
            AssertPremultipliedBlend(overlay);
            Assert.Equal(OverlayLayer(), gl.TexturePixels[overlay.Texture]);

            // One texel per PS1 pixel, the layer's first row at the top of the screen.
            float[] v = gl.Vertices;
            Assert.Equal((-0.5f, -0.5f), Position(v, overlay.First));
            Assert.Equal((0f, 0f), TexCoord(v, overlay.First));
            Assert.Equal((319.5f, 239.5f), Position(v, overlay.First + 4));
            Assert.Equal((320f, 240f), TexCoord(v, overlay.First + 4));
            Assert.Equal(1, renderer.LastTriangleCount);
        }
    }

    [Fact]
    public void OverlayIgnoresTheDrawAreaOfTheLastPass()
    {
        var emitter = new FutureCop.Gpu.SceneBridge.SceneCommandEmitter();
        emitter.SetDrawArea(0, 0, 0xA0, 0xF0);
        emitter.TexturedTriangle(8, 0, 0, 0, 128, 128, 128, 16, 0, 8, 0, 128, 128, 128, 8, 8, 0, 8, 128, 128, 128,
            KeyA.Tpage, KeyA.Clut, false);
        var (renderer, gl) = Create();
        using (renderer)
        {
            renderer.SetOverlay(OverlayLayer());
            renderer.Render(emitter.Stream);
            Assert.True(gl.SceneDraws[^1].ScissorEnabled);
            Assert.False(Assert.Single(gl.OverlayDraws).ScissorEnabled);
        }
    }

    [Fact]
    public void OverlayIsReplacedInPlaceAndClearedOnRequest()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            renderer.SetOverlay(OverlayLayer(1));
            renderer.SetOverlay(OverlayLayer(2));
            Assert.Equal(1, gl.CountCalls("TexImage2D(3553,0,6408,320,240,"));
            Assert.Equal((0, 0, 320, 240), (gl.SubImages[^1].X, gl.SubImages[^1].Y, gl.SubImages[^1].Width,
                gl.SubImages[^1].Height));
            renderer.Render(new[] { Tri(KeyA) });
            Assert.Equal(OverlayLayer(2), gl.TexturePixels[Assert.Single(gl.OverlayDraws).Texture]);

            renderer.ClearOverlay();
            Assert.False(renderer.HasOverlay);
            gl.Draws.Clear();
            renderer.Render(new[] { Tri(KeyA) });
            Assert.Empty(gl.OverlayDraws);
            Assert.Throws<ArgumentException>(() => renderer.SetOverlay(new byte[320 * 240 * 3]));
        }
    }

    [Fact]
    public void OverlayIsPartOfTheOffscreenFrameBeforeTheCopy()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            gl.WindowFramebuffer = 7;
            renderer.SetPresentScale(1);
            renderer.SetOverlay(OverlayLayer());
            renderer.Render(new[] { Tri(KeyA) });

            DrawRecord overlay = Assert.Single(gl.OverlayDraws);
            Assert.NotEqual(7, overlay.Framebuffer);
            Assert.Same(gl.Draws[^2], overlay);
            Assert.Equal((float)Ps1AlphaMode.Present, gl.Draws[^1].AlphaMode);
            Assert.NotEqual(gl.Draws[^1].Texture, overlay.Texture);
        }
    }

    // ----------------------------------------------------------- offscreen frame

    [Fact]
    public void PresentScaleDrawsTheSceneAtPs1ResolutionAndCopiesItOntoTheWindow()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            gl.WindowFramebuffer = 7; // GLView's own framebuffer object
            renderer.SetViewport(1920, 1080);
            renderer.SetPresentScale(1);
            Upload(renderer, KeyA);
            renderer.Render(new[] { Tri(KeyA) });

            Assert.Null(renderer.OffscreenError);
            Assert.Equal(1, renderer.PresentScale);
            Assert.Equal(2, gl.Draws.Count);
            DrawRecord scene = gl.Draws[0];
            DrawRecord present = gl.Draws[1];
            Assert.NotEqual(7, scene.Framebuffer);
            Assert.Equal(9, scene.Count);
            Assert.Equal(7, present.Framebuffer);
            Assert.Equal((float)Ps1AlphaMode.Present, present.AlphaMode);
            Assert.Equal(6, present.Count);
            Assert.Equal(1f / GlEs2Renderer.ScreenWidth, present.TexScale);
            Assert.Equal(new[] { (0, 0, 320, 240), (0, 0, 1920, 1080) }, gl.Viewports.TakeLast(2));
            Assert.Contains(gl.Calls, c => c.StartsWith("TexImage2D(3553,0,6408,320,240,", StringComparison.Ordinal));
            Assert.Equal(2, renderer.LastDrawCalls);

            // The copy samples the offscreen texture that the scene was drawn into.
            string attach = Assert.Single(gl.Calls, c => c.StartsWith("FramebufferTexture2D(", StringComparison.Ordinal));
            Assert.EndsWith($",{present.Texture},0)", attach);
        }
    }

    [Fact]
    public void PresentQuadMapsTheOffscreenFrameUprightOntoTheWholeWindow()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            renderer.SetPresentScale(1);
            renderer.Render(ReadOnlySpan<Ps1Primitive>.Empty);

            float[] v = gl.Vertices;
            int first = gl.Draws[^1].First;
            // Top-left window corner (vertex shader adds half a pixel -> NDC -1, +1) samples the
            // top row of the offscreen frame, which GL stores last (v = 240).
            Assert.Equal((-0.5f, -0.5f), Position(v, first));
            Assert.Equal((0f, 240f), TexCoord(v, first));
            Assert.Equal((319.5f, 239.5f), Position(v, first + 4));
            Assert.Equal((320f, 0f), TexCoord(v, first + 4));
        }
    }

    [Fact]
    public void IncompleteOffscreenTargetFallsBackToDrawingIntoTheWindow()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            gl.FramebufferStatus = 0x8CDD; // GL_FRAMEBUFFER_UNSUPPORTED
            renderer.SetPresentScale(1);
            renderer.Render(new[] { Tri(KeyA) });

            Assert.Equal(0, renderer.PresentScale);
            Assert.Contains("0x8CDD", renderer.OffscreenError);
            Assert.Single(gl.DeletedFramebuffers);
            DrawRecord draw = Assert.Single(gl.Draws);
            Assert.Equal(0, draw.Framebuffer);
            Assert.DoesNotContain((float)Ps1AlphaMode.Present, draw.Modes);

            // It does not retry the broken target every frame.
            renderer.Render(new[] { Tri(KeyA) });
            Assert.Equal(1, gl.CountCalls("GenFramebuffer("));
        }
    }

    [Fact]
    public void DisposeReleasesTexturesBufferAndProgram()
    {
        var (renderer, gl) = Create();
        Upload(renderer, KeyA);
        renderer.SetPresentScale(1);
        renderer.Render(new[] { Tri(KeyA) });
        int textures = gl.GeneratedTextures;

        renderer.Dispose();
        renderer.Dispose();

        Assert.Equal(textures, gl.DeletedTextures.Count);
        Assert.Single(gl.DeletedFramebuffers);
        Assert.Single(gl.DeletedBuffers);
        Assert.Equal(1, gl.CountCalls("DeleteProgram"));
        Assert.Throws<ObjectDisposedException>(() => renderer.Render(ReadOnlySpan<Ps1Primitive>.Empty));
    }

    [Fact]
    public void ShaderProgramIsLinkedWithTheFixedAttributeLocations()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            Assert.Equal(1, gl.ProgramLinks);
            Assert.Contains("BindAttribLocation(0,aPosition)", gl.Calls);
            Assert.Contains("BindAttribLocation(1,aTexCoord)", gl.Calls);
            Assert.Contains("BindAttribLocation(2,aColor)", gl.Calls);
            Assert.Contains("BindAttribLocation(3,aMode)", gl.Calls);
            Assert.Contains(gl.Calls, c => c.StartsWith("VertexAttribPointer(0,2,", StringComparison.Ordinal));
            Assert.Contains(gl.Calls, c => c.StartsWith("VertexAttribPointer(1,2,", StringComparison.Ordinal));
            Assert.Contains(gl.Calls, c => c.StartsWith("VertexAttribPointer(2,3,", StringComparison.Ordinal));
            Assert.Contains(gl.Calls, c => c.StartsWith("VertexAttribPointer(3,1,", StringComparison.Ordinal));
            Assert.Equal(2, gl.ShaderSources.Count);
        }
    }

    [Fact]
    public void ShaderDeclaresTheBackdropUniform()
    {
        // A uniform the compiler drops would make the whole frame black with no error: the
        // constructor's RequireUniform guard only works if the name matches the GLSL source.
        var (renderer, gl) = Create();
        using (renderer)
        {
            string fragment = gl.ShaderSources.Values.Single(s => s.Contains("gl_FragColor", StringComparison.Ordinal));
            Assert.Contains("uniform vec4 uBackdrop;", fragment, StringComparison.Ordinal);
            Assert.Contains(gl.UniformNames.Values, name => name == "uBackdrop");
        }
    }

    [Fact]
    public void TexturePageIsSharedAcrossBlendModes()
    {
        // tpage bits 5..6 are ABR, not part of the texel data: four ABR variants of one page must
        // not cost four atlas slots.
        var (renderer, gl) = Create();
        using (renderer)
        {
            var opaque = new TextureKey(0x0100, 0x0000);
            Upload(renderer, opaque);
            Upload(renderer, new TextureKey(0x0120, 0x0000));
            Upload(renderer, new TextureKey(0x0140, 0x0000));
            Upload(renderer, new TextureKey(0x0160, 0x0000));

            Assert.Equal(1, renderer.TextureCount);
            Assert.All(gl.SubImages, s => Assert.Equal((0, 0), (s.X, s.Y)));
            // The depth code (bits 7..8) is part of the identity, not part of the ABR mask.
            Assert.False(renderer.HasTexture(new TextureKey(0x0180, 0x0000)));

            // The blend state still follows the primitive's own tpage.
            renderer.Render(new[] { Tri(new TextureKey(0x0140, 0x0000), semi: true) });
            Assert.Equal((float)Ps1AlphaMode.SemiSubtract, gl.SceneTriangles[0].Mode);
            AssertSubtractBlend(gl.SceneTriangles[0].Draw);
        }
    }

    [Fact]
    public void SetupDisablesDitherAndScissor()
    {
        // Both are on in some inherited contexts: dithering destroys the exact 8-bit modulation
        // result, a scissor rectangle clips the frame.
        var (renderer, gl) = Create();
        using (renderer)
        {
            Assert.Contains($"Disable({GlEnums.Dither})", gl.Calls);
            Assert.Contains($"Disable({GlEnums.ScissorTest})", gl.Calls);
            Assert.Contains($"Disable({GlEnums.DepthTest})", gl.Calls);
            Assert.Contains($"Disable({GlEnums.CullFace})", gl.Calls);
        }
    }

    [Fact]
    public void MissingUniform_FailsLoudlyInsteadOfDrawingBlack()
    {
        var gl = new FakeGpuApi { UniformLocationOverride = name => name == "uTexScale" ? -1 : 7 };
        var exception = Assert.Throws<InvalidOperationException>(() => new GlEs2Renderer(gl));
        Assert.Contains("uTexScale", exception.Message);
    }

    [Fact]
    public void MissingBackdropUniform_FailsLoudlyInsteadOfDrawingBlack()
    {
        var gl = new FakeGpuApi { UniformLocationOverride = name => name == "uBackdrop" ? -1 : 7 };
        var exception = Assert.Throws<InvalidOperationException>(() => new GlEs2Renderer(gl));
        Assert.Contains("uBackdrop", exception.Message);
    }

    [Fact]
    public void FailedTextureUpload_LeavesThePageUnpublishedAndCanRetry()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            Upload(renderer, KeyB);
            gl.NextTextureUploadError = 0x0502; // GL_INVALID_OPERATION
            var exception = Assert.Throws<InvalidOperationException>(() => Upload(renderer, KeyA));
            Assert.Contains("0x0502", exception.Message);
            Assert.False(renderer.HasTexture(KeyA));
            Assert.Equal(1, renderer.TextureCount);
            renderer.Render(new[] { Tri(KeyA) });
            Assert.Equal(gl.FirstTextureId, Assert.Single(gl.SceneDraws).Texture);

            // The retry reuses the slot the failed upload gave back.
            Upload(renderer, KeyA);
            Assert.True(renderer.HasTexture(KeyA));
            Assert.Equal(2, renderer.TextureCount);
            Assert.Equal(gl.SubImages[1], gl.SubImages[2]);
            Assert.Empty(gl.DeletedTextures);
        }
    }

    [Fact]
    public void FailedAtlasCreation_DeletesItAndCanRetry()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            gl.NextTextureUploadError = 0x0505; // GL_OUT_OF_MEMORY on the 2048x2048 allocation
            Assert.Throws<InvalidOperationException>(() => Upload(renderer, KeyA));
            Assert.False(renderer.HasTexture(KeyA));
            int failed = Assert.Single(gl.DeletedTextures);
            Assert.NotEqual(gl.FirstTextureId, failed);
            Assert.Empty(gl.SubImages);

            Upload(renderer, KeyA);
            Assert.True(renderer.HasTexture(KeyA));
            Assert.NotEqual(failed, gl.BoundTexture);
        }
    }

    [Fact]
    public void FailedTextureUpdate_InvalidatesThePageAndCanRetryThroughAnAlias()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            var alias = KeyA with { Tpage = 0x0060 };
            Upload(renderer, KeyA);
            Upload(renderer, alias, 128);
            Assert.Equal(gl.SubImages[0], gl.SubImages[1]);

            gl.NextTextureUploadError = 0x0505; // GL_OUT_OF_MEMORY
            Assert.Throws<InvalidOperationException>(() => Upload(renderer, alias, 64));
            Assert.False(renderer.HasTexture(KeyA));
            Assert.False(renderer.HasTexture(alias));

            Upload(renderer, alias, 64);
            Assert.True(renderer.HasTexture(KeyA));
            Assert.True(renderer.HasTexture(alias));
            Assert.Equal(1, renderer.TextureCount);
        }
    }

    [Fact]
    public void CommandStreamOverloadKeepsStreamOrder()
    {
        var (renderer, gl) = Create();
        using (renderer)
        {
            var stream = new Ps1CommandStream();
            stream.Add(Tri(KeyA, dx: 0));
            stream.Add(Tri(KeyA, dx: 10));
            stream.Clear();
            stream.Add(Tri(KeyA, dx: 20));

            renderer.Render(stream);

            Assert.Equal(20f, gl.Vertices[BackdropFloats]);
            Assert.Single(gl.SceneTriangles);
        }
    }
}
