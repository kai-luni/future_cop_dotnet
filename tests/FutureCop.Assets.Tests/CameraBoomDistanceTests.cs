using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// <see cref="ChaseCameraState.ComputeBoomDistance"/> against the C leaf
/// <c>gComputeBoomDistance</c> (func_800564A8, src/game/gpu-2d-hud/gComputeBoomDistance.c:38-59).
/// The five vectors come from tests/host/leaf_more_harness.c:86-93, marker @leaf 800564A8, run by
/// tests/host/leaf_more_test.sh.
/// </summary>
/// <remarks>
/// <para>
/// The leaf is <c>value = 0x10000 - (((arg0 - 0x14A) &lt;&lt; 16) / 600)</c>, then
/// <c>value = 0x10000 - fmul(value, value)</c>, then <c>r = fmul(0x20000, value) + 0xD800</c>, and a
/// final <c>if (r &lt;= 0x8FFF) r = 0x9000</c>. Each <c>mult</c> is the retail 16.16 product
/// <c>(hi &lt;&lt; 16) | (lo &gt;&gt; 16)</c> of the 64-bit result, which is what
/// <c>MechMath.Fmul</c> computes.
/// </para>
/// <para>
/// The values outside the harness vectors below were computed from that listing alone, not from
/// the port: the second case pins the vertex and the two floor edges, the third the pitches
/// <c>D_8009AD08[0..8]</c> hands to this leaf. The test reads no disc asset, so it needs no
/// <c>FC_RETAIL_DISC</c>.
/// </para>
/// </remarks>
public class CameraBoomDistanceTests
{
    /// <summary>Harness vectors: baseline, the two symmetric half-steps, vertex and floor.</summary>
    [Fact]
    public void HarnessVectorsPinTheQuadratic()
    {
        // @leaf 800564A8: the quadratic term is 0x10000 at pitch 0x14A, so only the bias survives.
        Assert.Equal(0xD800, ChaseCameraState.ComputeBoomDistance(330));
        // Half a step to the left of the vertex (0x14A + 300).
        Assert.Equal(0x25800, ChaseCameraState.ComputeBoomDistance(630));
        // Vertex: pitch 0x14A + 600 cancels the first division, value reaches 0x10000.
        Assert.Equal(0x2D800, ChaseCameraState.ComputeBoomDistance(930));
        // Half a step to the right of the vertex, symmetric with 630.
        Assert.Equal(0x25800, ChaseCameraState.ComputeBoomDistance(1230));
        // Far outside the parabola: the raw word is negative, so the 0x9000 lift wins.
        Assert.Equal(0x9000, ChaseCameraState.ComputeBoomDistance(2130));
    }

    /// <summary>Vertex ceiling and both floor edges of the same curve.</summary>
    [Fact]
    public void VertexCeilingAndFloorEdges()
    {
        // value is 0x10000 minus a non-negative square, so fmul(0x20000, value) <= 0x20000 and the
        // whole curve cannot exceed 0x20000 + 0xD800. Sweeping the unclamped span must not beat it.
        int peak = int.MinValue;
        for (int pitch = 300; pitch <= 1500; pitch++)
        {
            int value = ChaseCameraState.ComputeBoomDistance(pitch);
            Assert.True(value <= 0x2D800, $"pitch {pitch} exceeded the vertex");
            if (value > peak) peak = value;
        }
        Assert.Equal(0x2D800, peak);

        // Floor edges: 0x9000 holds below pitch 290 and from pitch 1571 on, and the first word just
        // above the floor is 0x9176 on both sides of the parabola.
        Assert.Equal(0x9000, ChaseCameraState.ComputeBoomDistance(289));
        Assert.Equal(0x9176, ChaseCameraState.ComputeBoomDistance(290));
        Assert.Equal(0x9176, ChaseCameraState.ComputeBoomDistance(1570));
        Assert.Equal(0x9000, ChaseCameraState.ComputeBoomDistance(1571));
    }

    /// <summary>
    /// The pitches <c>D_8009AD08[0..8]</c> passes to this leaf
    /// (src/game/gameplay-ai/gResetActorAndPlaceView.c:198-206 fills the distance of the first nine
    /// entries from the pitch two bytes before it). <see cref="ChaseCameraState.ViewPresetTable"/>
    /// is private and has no accessor, so the preset distances are pinned through this leaf.
    /// </summary>
    [Fact]
    public void PresetTablePitchesResolveToTheirRetailDistances()
    {
        // Entries 0..8 carry pitches 0x14A (six times), 0x212, 0x3A2 and 0x1AE.
        Assert.Equal(0xD800, ChaseCameraState.ComputeBoomDistance(0x14A));
        Assert.Equal(0x1F472, ChaseCameraState.ComputeBoomDistance(0x212));
        Assert.Equal(0x2D800, ChaseCameraState.ComputeBoomDistance(0x3A2));
        Assert.Equal(0x17470, ChaseCameraState.ComputeBoomDistance(0x1AE));
    }
}
