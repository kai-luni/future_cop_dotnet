using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 104: <see cref="BeamGeometry.TessellateStrip"/>, the port of the func_80070E48
/// (gBuildRibbonBeamStrip.c) ribbon-strip tessellation - per-ring Prng offset, length
/// normalisation (func_8001A314) and end-point resolution (func_80070730, copy_target for the
/// 0x0B position nodes) - pinned against the rings emitted by the unchanged C units compiled
/// by tests/host/ribbon-beam/run.sh into tests/golden/ribbon-beam.vectors
/// (gBuildRibbonBeamStrip.c, gComputeEffectEndPoint.c, gNormalizeGetLength.c, the transcribed
/// func_80095900 asm of gSqrt12.c, gAdvancePrimaryPrng.c, gSeedPrng.c, gNextLcgRand.c; the s1
/// words come from the PA/CONFT.MIS row-1 column-0x32 kind-0x58 record, seed 0x457 is the boot
/// seed of func_80019828). The scenarios cover the shipped 0x0B s1 record, the fixed default set
/// of gBeamPartUpdate.c:398-401 and a short segment that runs gNormalizeGetLength's m &lt; 0x200
/// fold branch with the side buffer disabled.
/// </summary>
public sealed class BeamRibbonTessellationTests
{
    private static List<string[]> VectorLines(string scenario) =>
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "golden", "ribbon-beam.vectors"))
            .Where(line => line.StartsWith(scenario + " ", StringComparison.Ordinal))
            .Select(line => line.Split(' '))
            .ToList();

    private static int Hex(string s) => unchecked((int)Convert.ToUInt32(s, 16));

    private static (int X, int Y, int Z)[] Scenario(string name, out int count, out int width,
        out short side, out (int X, int Y, int Z) start, out (int X, int Y, int Z) end)
    {
        var lines = VectorLines(name);
        // header: <name> seed <hex> count <n> width <hex> side <hex> start <x> <y> <z> end <x> <y> <z>
        var header = Assert.Single(lines.Where(l => l[1] == "seed"));
        int seed = Hex(header[2]);
        count = int.Parse(header[4]);
        width = Hex(header[6]);
        side = (short)Hex(header[8]);
        start = (Hex(header[10]), Hex(header[11]), Hex(header[12]));
        end = (Hex(header[14]), Hex(header[15]), Hex(header[16]));
        var ringLines = lines.Where(l => l[1] == "ring").ToList();
        Assert.Equal(count + 1, ringLines.Count);
        var rings = new (int X, int Y, int Z)[count + 1];
        for (int i = 0; i <= count; i++)
        {
            Assert.Equal(i, int.Parse(ringLines[i][2]));
            rings[i] = (Hex(ringLines[i][3]), Hex(ringLines[i][4]), Hex(ringLines[i][5]));
        }
        return rings;
    }

    /// <summary>
    /// The ring positions for a fixed seed match the unchanged func_80070E48 unit: verts[0] and
    /// verts[count] are the two position nodes' positions (func_80070730 copy_target), the
    /// interior rings carry the Prng wobble of gBuildRibbonBeamStrip.c:354-376.
    /// </summary>
    [Fact]
    public void TessellatedRingsMatchTheCStripVectors()
    {
        foreach (var name in new[] { "shipped-0x0B", "default-set", "short-segment" })
        {
            var expected = Scenario(name, out int count, out int width, out short side,
                out var start, out var end);
            int seed = Hex(VectorLines(name).Single(l => l[1] == "seed")[2]);
            var rings = BeamGeometry.TessellateStrip(count, width, side, start, end,
                new RetailRandom(seed));
            Assert.Equal(count + 1, rings.Length);
            for (int i = 0; i <= count; i++)
                Assert.Equal(expected[i], rings[i]);
        }
    }

    /// <summary>The Prng wobble bends the strip: some interior ring leaves the Start-to-End line.</summary>
    [Fact]
    public void TheTessellatedRingsAreNotCollinear()
    {
        (int X, int Y, int Z) start = (0x10000, 0x2000, 0x30000);
        (int X, int Y, int Z) end = (0x18000, 0x2000, 0x50000);
        var rings = BeamGeometry.TessellateStrip(0xF, 0x7FD6, -0x1000, start, end,
            new RetailRandom(0x457));
        long dx = end.X - start.X, dy = end.Y - start.Y, dz = end.Z - start.Z;
        bool offLine = false;
        for (int i = 1; i < rings.Length - 1; i++)
        {
            long px = rings[i].X - start.X, py = rings[i].Y - start.Y, pz = rings[i].Z - start.Z;
            long cx = py * dz - pz * dy, cy = pz * dx - px * dz, cz = px * dy - py * dx;
            if (cx != 0 || cy != 0 || cz != 0) offLine = true;
        }
        Assert.True(offLine, "every interior ring lies on the straight Start-to-End line");
    }

    /// <summary>The same seed reproduces the same geometry twice; a different seed changes the offsets.</summary>
    [Fact]
    public void TheSameSeedReproducesTheRingsAndADifferentSeedChangesThem()
    {
        (int X, int Y, int Z) start = (0x10000, 0x2000, 0x30000);
        (int X, int Y, int Z) end = (0x18000, 0x2000, 0x50000);
        var first = BeamGeometry.TessellateStrip(0xF, 0x7FD6, -0x1000, start, end,
            new RetailRandom(0x457));
        var again = BeamGeometry.TessellateStrip(0xF, 0x7FD6, -0x1000, start, end,
            new RetailRandom(0x457));
        Assert.Equal(first, again); // determinism
        var other = BeamGeometry.TessellateStrip(0xF, 0x7FD6, -0x1000, start, end,
            new RetailRandom(0x1234));
        Assert.NotEqual(first, other); // seed sensitivity
    }

    /// <summary>
    /// Replacing the tessellator with the straight Start-to-End quads must fail: the pinned
    /// vectors above only match when the wobble is applied, and this test asserts the interior
    /// rings differ from the straight interpolation the old queue emitted.
    /// </summary>
    [Fact]
    public void TheTessellatedRingsDifferFromTheStraightStartToEndQuads()
    {
        (int X, int Y, int Z) start = (0x10000, 0x2000, 0x30000);
        (int X, int Y, int Z) end = (0x18000, 0x2000, 0x50000);
        const int n = 0xF;
        var rings = BeamGeometry.TessellateStrip(n, 0x7FD6, -0x1000, start, end,
            new RetailRandom(0x457));
        var straight = new (int X, int Y, int Z)[n + 1];
        for (int i = 0; i <= n; i++)
            straight[i] = (
                (int)(start.X + (long)(end.X - start.X) * i / n),
                (int)(start.Y + (long)(end.Y - start.Y) * i / n),
                (int)(start.Z + (long)(end.Z - start.Z) * i / n));
        Assert.Equal((start.X, start.Y, start.Z), rings[0]);
        Assert.Equal((end.X, end.Y, end.Z), rings[n]);
        Assert.NotEqual(straight, rings);
    }
}
