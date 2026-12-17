namespace FutureCop.Gpu;

/// <summary>
/// Per-vertex shading mode of a triangle. It travels as the fourth vertex attribute (aMode), so
/// triangles of different modes still share one draw call; the fragment shader maps it back to
/// the PS1 discard and blend rules.
/// </summary>
/// <remarks>
/// <para>
/// Every mode except the two subtractive ones is drawn under one premultiplied blend state,
/// <c>result = src.rgb + dst * (1 - src.a)</c>. An opaque texel leaves with alpha 1 and replaces the
/// pixel exactly; a semi-transparent (STP) texel leaves pre-scaled with the alpha its ABR needs:
/// ABR 0 <c>fg/2</c> with alpha 0.5 (<c>(bg + fg) / 2</c>), ABR 1 <c>fg</c> with alpha 0
/// (<c>bg + fg</c>), ABR 3 <c>fg/4</c> with alpha 0 (<c>bg + fg/4</c>). That is the arithmetic of
/// the former per-ABR blend states, without a state change between primitives.
/// </para>
/// <para>
/// ABR 2 (<c>bg - fg</c>) needs GL_FUNC_REVERSE_SUBTRACT, so a semi-transparent ABR 2 primitive
/// keeps two passes: <see cref="SemiSubtract"/> for the STP texels under the subtract state, then
/// <see cref="OpaqueTexels"/> for its other texels under the premultiplied state.
/// </para>
/// </remarks>
public enum Ps1AlphaMode
{
    /// <summary>Textured primitive without the semi-transparency flag: texel 0x0000 is dropped, the rest replaces.</summary>
    Single = 0,

    /// <summary>Semi-transparent textured primitive, ABR 0: STP texels average with the background.</summary>
    SemiAverage = 1,

    /// <summary>Semi-transparent textured primitive, ABR 1: STP texels add to the background.</summary>
    SemiAdd = 2,

    /// <summary>Semi-transparent textured primitive, ABR 2, first pass: only STP texels, subtracted.</summary>
    SemiSubtract = 3,

    /// <summary>Semi-transparent textured primitive, ABR 3: a quarter of each STP texel is added.</summary>
    SemiQuarter = 4,

    /// <summary>Second pass of an ABR 2 primitive: only its non-STP texels, replacing the pixel.</summary>
    OpaqueTexels = 5,

    /// <summary>Untextured model polygon (<c>LevelScene.FlatFace</c>): the vertex colour, opaque.</summary>
    Flat = 6,

    /// <summary>Semi-transparent untextured polygon (a 0x62 TILE, <c>LevelScene.DrawPointTile</c>), ABR 0.</summary>
    SemiFlatAverage = 7,

    /// <summary>Semi-transparent untextured polygon, ABR 1.</summary>
    SemiFlatAdd = 8,

    /// <summary>Semi-transparent untextured polygon, ABR 2 (drawn under the subtract state).</summary>
    SemiFlatSubtract = 9,

    /// <summary>Semi-transparent untextured polygon, ABR 3.</summary>
    SemiFlatQuarter = 10,

    /// <summary>
    /// Background quad: the shader writes the frame backdrop colour (uniform <c>uBackdrop</c>)
    /// instead of a texel, so the whole viewport is covered by geometry.
    /// </summary>
    Backdrop = 11,

    /// <summary>Copies the PS1-resolution offscreen frame onto the window, nearest-neighbour.</summary>
    Present = 12,

    /// <summary>
    /// The 320x240 overlay layer (<see cref="GlEs2Renderer.SetOverlay"/>): a premultiplied RGBA
    /// texel written as is, so the blend state gives <c>overlay.rgb + scene * (1 - overlay.a)</c>.
    /// </summary>
    Overlay = 13,
}
