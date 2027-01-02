namespace FutureCop.View;

/// <summary>
/// Receives the triangles a scene produces, in the order the software rasterizer would draw them.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="LevelScene"/> funnels every textured triangle through <c>Tri()</c> and every flat
/// polygon through <c>FlatFace()</c>; both call the sink when one is attached and skip their own
/// rasterization. The software path (sink == null) is byte-for-byte unchanged, which keeps it the
/// reference implementation. A semi-transparent point tile goes through
/// <c>SemiTransparentFlatTriangle()</c> instead, so the sink blends it like the software raster.
/// </para>
/// <para>
/// Coordinates are PS1 screen pixels (0..319 / 0..239, origin top left), texture coordinates are
/// page-local texels (0..255), colours are the per-vertex modulation values (0..255) and
/// <paramref name="tpage"/>/<paramref name="clut"/> identify the texture page exactly as the retail
/// packet carries them. Nothing here is platform specific: the same stream feeds the GL renderer on
/// Linux and on Tizen.
/// </para>
/// </remarks>
public interface IPrimitiveSink
{
    /// <summary>
    /// Sets the draw area of the primitives that follow, in PS1 screen pixels and exclusive at
    /// <paramref name="x1"/> / <paramref name="y1"/>. A two-player frame starts every region pass
    /// with one (<c>gBuildDrawAreaPacket</c> of <c>gSubmitRenderFrame.c:251-264</c>): the 0xA0-wide
    /// column the sub-screen owns, so the GPU clips what the software raster clips. The solo frame
    /// sets none and keeps the whole 320x240 screen.
    /// </summary>
    /// <remarks>
    /// The default body ignores the command, which suits a recording sink that only counts
    /// primitives; the GPU emitter keeps it in the command stream so the renderer can scissor each
    /// pass (FutureCop.Gpu.SceneBridge.SceneCommandEmitter).
    /// </remarks>
    void SetDrawArea(int x0, int y0, int x1, int y1)
    {
    }

    /// <summary>One textured, colour-modulated triangle; <paramref name="semi"/> is packet bit 1.</summary>
    void TexturedTriangle(
        int x0, int y0, int u0, int v0, byte r0, byte g0, byte b0,
        int x1, int y1, int u1, int v1, byte r1, byte g1, byte b1,
        int x2, int y2, int u2, int v2, byte r2, byte g2, byte b2,
        ushort tpage, ushort clut, bool semi);

    /// <summary>One untextured polygon in a single colour (model faces without a texture record).</summary>
    void FlatTriangle(
        int x0, int y0, int x1, int y1, int x2, int y2,
        byte red, byte green, byte blue);

    /// <summary>
    /// One semi-transparent untextured polygon in a single colour (a 0x62 TILE,
    /// <c>LevelScene.DrawPointTile</c>). <paramref name="abr"/> is the GPU semi-transparency mode
    /// (0 = average, 1 = add, 2 = subtract, 3 = add a quarter) the packet is drawn under: the one
    /// of its own 0xE1 draw-mode word, or the one the preceding packet left active when the TILE
    /// carries none (<c>gDrawObjectPointTiles.c:159-178</c>). The sink must blend with exactly
    /// that mode, as the software raster does.
    /// </summary>
    void SemiTransparentFlatTriangle(
        int x0, int y0, int x1, int y1, int x2, int y2,
        byte red, byte green, byte blue, int abr);
}