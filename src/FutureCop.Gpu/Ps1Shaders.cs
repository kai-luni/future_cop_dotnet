namespace FutureCop.Gpu;

/// <summary>
/// GLSL ES 1.00 sources used by <see cref="GlEs2Renderer"/>. They are compiled at runtime, so the
/// renderer needs no offline shader build step on the device.
/// </summary>
/// <remarks>
/// <para>
/// Affine texturing falls out of w = 1.0 for every vertex: no perspective divide happens, exactly
/// like the PS1 (and like the software reference in LevelScene.Tri, which interpolates UV linearly
/// in screen space). Colours and UVs are varyings, i.e. linearly interpolated per fragment.
/// </para>
/// <para>
/// The varyings are highp on purpose. Fragment highp is optional in GL ES 2.0, but where it is
/// missing the default is fp16, and fp16 at a texture coordinate of 255 has a step of 0.125 texel -
/// enough to flip a sample onto the neighbouring texel along every texture edge and to make the
/// mesh shimmer. GL_FRAGMENT_PRECISION_HIGH exists exactly for this decision.
/// </para>
/// </remarks>
public static class Ps1Shaders
{
    public const string Vertex = @"attribute vec2 aPosition;   // PS1 screen pixels, origin top-left
attribute vec2 aTexCoord;   // texel coordinates: page-local 0..255 plus the page's atlas offset
attribute vec3 aColor;      // modulation colour 0..255
attribute float aMode;      // Ps1AlphaMode, constant across a triangle

uniform vec4 uScreen;       // 320.0, 240.0, 0.0, 0.0

// The vertex stage is highp by default, so the varyings are declared highp here; the fragment
// shader mirrors the qualifier (see the note there).
varying highp vec2 vTexCoord;
varying highp vec3 vColor;
varying highp float vMode;

void main()
{
    // Screen vertex coordinates are integers that name pixel columns/rows, while GL samples a
    // fragment at (x + 0.5, y + 0.5). Adding half a pixel puts the sample point back on the
    // integer coordinate LevelScene.Tri evaluates, so coverage matches the software reference.
    // w stays 1.0: no perspective correction, texture coordinates are interpolated affinely.
    vec2 sample = aPosition + vec2(0.5, 0.5);
    vec2 ndc = vec2(sample.x / uScreen.x * 2.0 - 1.0,
                    1.0 - sample.y / uScreen.y * 2.0);
    gl_Position = vec4(ndc, 0.0, 1.0);
    vTexCoord = aTexCoord;
    vColor = aColor;
    vMode = aMode;
}
";

    public const string Fragment = @"// highp keeps the interpolated texel coordinate exact; without it some GL ES 2.0 parts give fp16,
// whose 0.125-texel step at u = 255 would sample the wrong texel along every texture edge.
#ifdef GL_FRAGMENT_PRECISION_HIGH
precision highp float;
#define FC_VARYING highp
#else
precision mediump float;
#define FC_VARYING mediump
#endif

uniform sampler2D uTexture;
uniform vec4 uTexScale;     // xy: 1 / texture size in texels (page atlas, single page or offscreen frame)
uniform vec4 uBackdrop;     // frame background, written by the backdrop quad

varying FC_VARYING vec2 vTexCoord;
varying FC_VARYING vec3 vColor;
varying FC_VARYING float vMode;

// Output for the blend state result = src.rgb + dst * (1 - src.a) (see Ps1AlphaMode): the
// semi-transparent colour is pre-scaled by its ABR. ABR 0 averages (fg/2, alpha 0.5), ABR 1 adds
// (fg, alpha 0), ABR 3 adds a quarter (fg/4, alpha 0). ABR 2 is drawn under the reverse-subtract
// state, which takes fg as is.
vec4 semiColor(vec3 fg, float abr)
{
    if (abr < 0.5) return vec4(fg * 0.5, 0.5);
    if (abr > 2.5) return vec4(fg * 0.25, 0.0);
    return vec4(fg, 0.0);
}

void main()
{
    float mode = floor(vMode + 0.5);

    if (mode > 12.5)
    {
        // Overlay layer: premultiplied colour and coverage, one texel per PS1 pixel, top row first.
        gl_FragColor = texture2D(uTexture, vTexCoord * uTexScale.xy);
        return;
    }

    if (mode > 11.5)
    {
        // Present: the offscreen PS1-resolution frame, one source pixel per block of window pixels.
        gl_FragColor = vec4(texture2D(uTexture, vTexCoord * uTexScale.xy).rgb, 1.0);
        return;
    }

    if (mode > 10.5)
    {
        // GLView owns its framebuffer and clears it itself, so a frame without geometry keeps
        // showing whatever was in the window. The backdrop quad therefore paints the whole screen
        // with a colour that arrives as a vec4 uniform - glClearColor cannot be used because float
        // parameters do not survive the softfp/hardfp boundary on the device.
        gl_FragColor = uBackdrop;
        return;
    }

    if (mode > 5.5)
    {
        // Untextured polygon: the CPU path (LevelScene.FlatFace / DrawPointTile) fills the triangle
        // with the vertex colour and samples nothing, so nothing is discarded either.
        vec3 flatColor = vColor * (1.0 / 255.0);
        if (mode < 6.5) gl_FragColor = vec4(flatColor, 1.0);
        else gl_FragColor = semiColor(flatColor, mode - 7.0);
        return;
    }

    // PS1 texel coordinates are integers that name texel centres, so shift by half a texel before
    // normalising: this makes the sampler pick round(u,v) like LevelScene.Tri does, not floor(u,v).
    vec4 texel = texture2D(uTexture, (vTexCoord + vec2(0.5, 0.5)) * uTexScale.xy);

    // alpha 0 = texel 0x0000 (transparent), 0.5 = STP bit set, 1.0 = opaque.
    if (texel.a < 0.25) discard;
    bool stp = texel.a < 0.75;

    // PS1 modulation: texel * (colour / 128). The colour range is 0..255, so the factor reaches 2.0
    // and must NOT be clamped - LevelScene.Tri computes min(255, texel * cm / 128), i.e. it
    // saturates the result. Clamping the factor here would cap every bright texel at its raw value.
    vec3 rgb = min(texel.rgb * (vColor * (1.0 / 128.0)), vec3(1.0));

    if (mode > 4.5)
    {
        if (stp) discard;                                // ABR 2 second pass: non-STP texels only
        gl_FragColor = vec4(rgb, 1.0);
        return;
    }
    if (mode > 2.5 && mode < 3.5)
    {
        if (!stp) discard;                               // ABR 2 first pass: STP texels only
        gl_FragColor = vec4(rgb, 0.0);
        return;
    }
    // A primitive without the semi flag draws every non-transparent texel opaque, STP or not.
    if (mode < 0.5 || !stp)
    {
        gl_FragColor = vec4(rgb, 1.0);
        return;
    }
    gl_FragColor = semiColor(rgb, mode - 1.0);
}
";
}
