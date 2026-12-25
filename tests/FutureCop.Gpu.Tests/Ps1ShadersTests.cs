using Xunit;

namespace FutureCop.Gpu.Tests;

/// <summary>
/// Guards the four GLSL rules that only a real GL implementation could expose. The checks are
/// string matches on purpose: the semantics are verified end to end by tools/FcGpuProbe, but a silent
/// revert of one of these expressions costs a whole afternoon of pixel archaeology.
/// </summary>
public class Ps1ShadersTests
{
    [Fact]
    public void VertexShader_SamplesTheIntegerPixelCorner()
    {
        // GL rasterises at (x + 0.5, y + 0.5); PS1 and LevelScene.Tri evaluate (x, y).
        Assert.Contains("aPosition + vec2(0.5, 0.5)", Ps1Shaders.Vertex);
        Assert.Contains("gl_Position = vec4(ndc, 0.0, 1.0);", Ps1Shaders.Vertex);
    }

    [Fact]
    public void FragmentShader_AddressesTexelCentres()
    {
        // GL samples a texel at (n + 0.5) / size; PS1 indices address the texel itself. The size is
        // the bound texture's (page atlas or a single page), handed over in uTexScale.
        Assert.Contains("texture2D(uTexture, (vTexCoord + vec2(0.5, 0.5)) * uTexScale.xy)", Ps1Shaders.Fragment);
    }

    [Fact]
    public void FragmentShader_DoesNotClampTheModulationFactor()
    {
        // min(255, texel * cm / 128): the factor reaches 2.0, only the result saturates.
        Assert.DoesNotContain("clamp(vColor", Ps1Shaders.Fragment);
        Assert.Contains("vec3 rgb = min(texel.rgb * (vColor * (1.0 / 128.0)), vec3(1.0));", Ps1Shaders.Fragment);
    }

    [Theory]
    // 0x0000 texels are dropped in every mode; the STP bit only matters for a semi-transparent
    // primitive, so an opaque primitive still draws 0x8000 texels - exactly like LevelScene.Tri.
    [InlineData("if (texel.a < 0.25) discard;")]
    [InlineData("bool stp = texel.a < 0.75;")]
    [InlineData("if (stp) discard;")]
    [InlineData("if (!stp) discard;")]
    [InlineData("if (mode < 0.5 || !stp)")]
    public void FragmentShader_ImplementsTheDiscardRules(string rule) =>
        Assert.Contains(rule, Ps1Shaders.Fragment);

    [Theory]
    // Blend state result = src.rgb + dst * (1 - src.a): ABR 0 (bg + fg) / 2, ABR 1 bg + fg,
    // ABR 3 bg + fg / 4. ABR 2 runs under GL_FUNC_REVERSE_SUBTRACT and takes fg as is.
    [InlineData("if (abr < 0.5) return vec4(fg * 0.5, 0.5);")]
    [InlineData("if (abr > 2.5) return vec4(fg * 0.25, 0.0);")]
    [InlineData("return vec4(fg, 0.0);")]
    public void FragmentShader_PreScalesSemiTransparencyForThePremultipliedBlend(string rule) =>
        Assert.Contains(rule, Ps1Shaders.Fragment);

    [Fact]
    public void FragmentShader_FlatPolygonsWriteTheVertexColourWithoutSampling()
    {
        // A model face or a 0x62 TILE has no texel: nothing is sampled or discarded, the vertex
        // colour leaves opaque or pre-scaled by the TILE's ABR.
        Assert.Contains("vec3 flatColor = vColor * (1.0 / 255.0);", Ps1Shaders.Fragment);
        Assert.Contains("if (mode < 6.5) gl_FragColor = vec4(flatColor, 1.0);", Ps1Shaders.Fragment);
        Assert.Contains("else gl_FragColor = semiColor(flatColor, mode - 7.0);", Ps1Shaders.Fragment);
    }

    [Theory]
    [InlineData(Ps1AlphaMode.Single, 0)]
    [InlineData(Ps1AlphaMode.SemiAverage, 1)]
    [InlineData(Ps1AlphaMode.SemiQuarter, 4)]
    [InlineData(Ps1AlphaMode.OpaqueTexels, 5)]
    [InlineData(Ps1AlphaMode.Flat, 6)]
    [InlineData(Ps1AlphaMode.SemiFlatAverage, 7)]
    [InlineData(Ps1AlphaMode.Backdrop, 11)]
    [InlineData(Ps1AlphaMode.Present, 12)]
    public void ModeNumbersMatchTheShaderThresholds(Ps1AlphaMode mode, int value)
    {
        // The fragment shader compares against these literal numbers (mode > 11.5, > 10.5, ...).
        Assert.Equal(value, (int)mode);
        Assert.Contains("attribute float aMode;", Ps1Shaders.Vertex);
    }
}
