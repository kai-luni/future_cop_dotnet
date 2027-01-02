using FutureCop.Gpu.SceneBridge;
using Xunit;

namespace FutureCop.Gpu.Tests;

/// <summary>
/// Todo 236: the renderer clips a region pass to its own draw area. gSubmitRenderFrame.c:251-264
/// writes the 0xE3/0xE4 draw-area pair of the pass before its display list - sub-screen 0 is
/// x = 0, width 0xA0, sub-screen 1 x = 0xA0, width 0xA0, both 0xF0 high - which on GL is
/// glScissorTest plus glScissor. The solo frame has no draw area command and keeps the whole screen.
/// </summary>
public class GlEs2RendererDrawAreaTests
{
    private static readonly TextureKey Key = new(0x0040, 0x0010);

    /// <summary>The two sub-screens of a two-player frame (gSubmitRenderFrame.c:251-264).</summary>
    private static readonly Ps1DrawArea Left = new(0, 0, 0xA0, 0xF0);
    private static readonly Ps1DrawArea Right = new(0xA0, 0, 0x140, 0xF0);

    private static (GlEs2Renderer Renderer, FakeGpuApi Gl) Create()
    {
        var gl = new FakeGpuApi();
        return (new GlEs2Renderer(gl), gl);
    }

    /// <summary>One opaque textured triangle at x = <paramref name="x"/>; the same state per pass.</summary>
    private static void AddTriangle(SceneCommandEmitter emitter, int x)
    {
        emitter.TexturedTriangle(
            x, 0, 0, 0, 128, 128, 128,
            x + 8, 0, 8, 0, 128, 128, 128,
            x, 8, 0, 8, 128, 128, 128,
            Key.Tpage, Key.Clut, false);
    }

    [Fact]
    public void EachDrawAreaScissorsItsOwnDrawRun()
    {
        var emitter = new SceneCommandEmitter();
        emitter.SetDrawArea(Left.X0, Left.Y0, Left.X1, Left.Y1);
        AddTriangle(emitter, 8);
        AddTriangle(emitter, 16);
        emitter.SetDrawArea(Right.X0, Right.Y0, Right.X1, Right.Y1);
        AddTriangle(emitter, 0xA8);
        AddTriangle(emitter, 0xB0);

        var (renderer, gl) = Create();
        using (renderer)
        {
            // The constructor disables the scissor test once; a frame must never drop it again while
            // a draw area is active.
            int disablesAtSetup = gl.CountCalls("Disable(" + GlEnums.ScissorTest + ")");
            renderer.Render(emitter.Stream);

            // Two passes, two scissor rectangles: GL's origin is the bottom left, so y = 240 - 0xF0.
            Assert.Equal(new[] { (0, 0, 0xA0, 0xF0), (0xA0, 0, 0xA0, 0xF0) }, gl.Scissors.ToArray());
            Assert.Equal(2, gl.CountCalls("Enable(" + GlEnums.ScissorTest + ")"));
            Assert.Equal(disablesAtSetup, gl.CountCalls("Disable(" + GlEnums.ScissorTest + ")"));

            // The backdrop plus one run per pass: a pass boundary never merges into the previous run,
            // because one glDrawArrays would then draw both sub-screens under one scissor.
            Assert.Equal(3, renderer.LastDrawCalls);
            Assert.Equal(2, gl.SceneDraws.Count);
            Assert.Equal(6, gl.SceneDraws[0].Count);
            Assert.Equal(6, gl.SceneDraws[1].Count);

            DrawRecord backdrop = gl.BackdropDraws.Single();
            DrawRecord left = gl.SceneDraws[0];
            DrawRecord right = gl.SceneDraws[1];
            Assert.False(backdrop.ScissorEnabled);
            Assert.True(left.ScissorEnabled);
            Assert.Equal((0, 0, 0xA0, 0xF0), left.Scissor);
            Assert.True(right.ScissorEnabled);
            Assert.Equal((0xA0, 0, 0xA0, 0xF0), right.Scissor);
        }
    }

    [Fact]
    public void ADrawAreaIsFlippedVerticallyForTheGlOrigin()
    {
        // gBuildDrawAreaPacket takes any rectangle (x, y, w, h), so the renderer's mapping from the
        // top-left screen space to GL's bottom-left framebuffer origin is pinned with a band that
        // does not start at y = 0: PS1 rows [0x50, 0xF0) are GL rows [0, 0xA0).
        var emitter = new SceneCommandEmitter();
        emitter.SetDrawArea(0, 0x50, 0xA0, 0xF0);
        AddTriangle(emitter, 8);

        var (renderer, gl) = Create();
        using (renderer)
        {
            renderer.Render(emitter.Stream);

            Assert.Equal(new[] { (0, 0, 0xA0, 0xA0) }, gl.Scissors.ToArray());
        }
    }

    [Fact]
    public void AFrameWithoutDrawAreasNeverTouchesTheScissorTest()
    {
        // The solo frame: the scene emits no draw area command, so the renderer keeps the scissor
        // test off and the stream stays exactly the primitive list it was before todo 236.
        var emitter = new SceneCommandEmitter();
        AddTriangle(emitter, 8);
        AddTriangle(emitter, 16);
        Assert.Empty(emitter.Stream.DrawAreas);

        var (renderer, gl) = Create();
        using (renderer)
        {
            renderer.Render(emitter.Stream);

            Assert.Empty(gl.Scissors);
            Assert.DoesNotContain(gl.Calls, call => call.Contains("ScissorTest", StringComparison.Ordinal));
            Assert.Single(gl.SceneDraws);
            Assert.False(gl.SceneDraws[0].ScissorEnabled);
            Assert.Equal(1, renderer.LastDrawCalls); // the backdrop shares the scene run
        }
    }

    [Fact]
    public void DrawAreaFollowsTheViewportSize()
    {
        // The scissor rectangle is in framebuffer pixels; the primitives stay in 320x240 space and
        // the vertex shader maps them onto the viewport, so the rectangle scales with it.
        var emitter = new SceneCommandEmitter();
        emitter.SetDrawArea(Left.X0, Left.Y0, Left.X1, Left.Y1);
        AddTriangle(emitter, 8);
        emitter.SetDrawArea(Right.X0, Right.Y0, Right.X1, Right.Y1);
        AddTriangle(emitter, 0xA8);

        var (renderer, gl) = Create();
        using (renderer)
        {
            renderer.SetViewport(640, 480);
            gl.Scissors.Clear();
            renderer.Render(emitter.Stream);

            Assert.Equal(new[] { (0, 0, 320, 480), (320, 0, 320, 480) }, gl.Scissors.ToArray());
        }
    }

    [Fact]
    public void ResizingAfterAFrameReappliesTheSameDrawAreaInTheNewPixels()
    {
        var emitter = new SceneCommandEmitter();
        emitter.SetDrawArea(Right.X0, Right.Y0, Right.X1, Right.Y1);
        AddTriangle(emitter, 0xA8);

        var (renderer, gl) = Create();
        using (renderer)
        {
            renderer.Render(emitter.Stream);
            Assert.Equal(new[] { (0xA0, 0, 0xA0, 0xF0) }, gl.Scissors.ToArray());

            // Same stream again after a resize: the cached rectangle is stale, so it is rebuilt.
            renderer.SetViewport(320, 120);
            renderer.Render(emitter.Stream);
            Assert.Equal(new[] { (0xA0, 0, 0xA0, 0xF0), (0xA0, 0, 0xA0, 120) }, gl.Scissors.ToArray());
        }
    }
}
