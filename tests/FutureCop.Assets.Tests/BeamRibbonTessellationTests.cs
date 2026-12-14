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

    /// <summary>
    /// A func_80019668 stream at <paramref name="seed"/>, as the tests that pin the tessellator
    /// against the host-built C vectors need it: gBuildRibbonBeamStrip.c:354-356 reads the one
    /// primary Prng the level hands the weapons stage.
    /// </summary>
    private static Func<uint> Stream(int seed)
    {
        var random = new RetailRandom(seed);
        return () => unchecked((uint)random.Next());
    }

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
                Stream(seed));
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
            Stream(0x457));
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
            Stream(0x457));
        var again = BeamGeometry.TessellateStrip(0xF, 0x7FD6, -0x1000, start, end,
            Stream(0x457));
        Assert.Equal(first, again); // determinism
        var other = BeamGeometry.TessellateStrip(0xF, 0x7FD6, -0x1000, start, end,
            Stream(0x1234));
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
            Stream(0x457));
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

    /// <summary>
    /// The submission stage, through live fire: CONFT weapon id 0x03 (type 0x0B, s1 column 0x32)
    /// is fired with LevelWeapons.TryFireSlot, stepped with AdvanceBeams and rendered with
    /// LevelScene.Render into an IPrimitiveSink. The flat triangles of the beam quads
    /// (LevelScene.QueueRibbon, AddBeamQuad) are isolated by rendering the same view without the
    /// beam primitives. Each quad's two end midpoints (the centre line between the widened
    /// corners) must form one chain whose 16 nodes are the projected func_80070E48 rings the
    /// weapons stage produced, and the interior nodes must leave the straight line between the
    /// projected muzzle and far end. A submission that emits the straight Start-to-End quads
    /// fails both: its nodes lie on that line (within the pixel rounding) and are not the rings.
    /// </summary>
    [ConftFact]
    public void LiveFire0x0BSubmitsTheTessellatedRingsNotTheStraightQuads()
    {
        string mis = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(mis);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var parts = PlayerAssembly.Build(scene.Actor, new MisFile(mis).Models, mainFrame: 0);
        var weapons = scene.Weapons!;
        weapons.Equip(new byte[] { 0x03, 0x03, 0x03 });
        weapons.Slots.Ammo[0] = 3;
        var body = scene.Walker!;
        // Horizontal shot: the muzzle-to-end segment stays clear of the floor, so the whole
        // strip (not a clipped remainder) is submitted.
        body.AxisX = 0x10000;
        body.AxisY = 0;
        body.AxisZ = 0;
        weapons.Slots.Timers[0] = 0;
        Assert.Equal(1, weapons.TryFireSlot(body, parts, 0));
        weapons.AdvanceBeams();
        Assert.False(Assert.Single(weapons.Beams).ClippedToGround);
        var ribbon = Assert.IsType<RibbonBeam>(Assert.Single(weapons.BeamPrimitives));
        int segments = ribbon.Params.Segments;
        Assert.Equal(0xF, segments);

        var sink = new FlatTriangleSink();
        scene.Sink = sink;
        List<(int X, int Y)>? bestChain = null;
        int bestYaw = -1;
        double bestDeviation = 0;
        for (int yaw = 0; yaw < 360; yaw += 15)
        {
            var chain = SubmittedCentreLine(scene, weapons, sink, yaw, segments);
            if (chain is null) continue;
            double deviation = MaxOffLine(chain);
            if (bestChain is null || deviation > bestDeviation)
            {
                bestChain = chain;
                bestYaw = yaw;
                bestDeviation = deviation;
            }
        }
        Assert.NotNull(bestChain);
        Assert.True(bestDeviation > 1.5,
            $"every submitted quad end lies on the straight muzzle-to-end line (max {bestDeviation:0.00} px " +
            $"over {segments} segments at yaw {bestYaw}): the straight Start-to-End quads, not the rings");

        // The chain nodes are the projected ring positions, in strip order (the view of the
        // chosen yaw is rendered again so LastView is the one the chain was submitted for).
        scene.Render(new LevelCamera(bestYaw, 20.0, 0x1200));
        for (int i = 0; i <= segments; i++)
        {
            var expected = ProjectRing(scene, ribbon.Rings[i]);
            Assert.True(expected is { } e && e == bestChain![i],
                $"chain node {i} {bestChain![i]} is not the projected ring {expected} (yaw {bestYaw})");
        }
    }

    /// <summary>
    /// Renders yaw <paramref name="yaw"/> with the live beam primitives, then the same view with
    /// them cleared, and returns the centre line of the beam quads: the ordered nodes from the
    /// first quad's start end to the last quad's far end. Null when the view clipped a segment.
    /// </summary>
    private static List<(int X, int Y)>? SubmittedCentreLine(LevelScene scene, LevelWeapons weapons,
        FlatTriangleSink sink, int yaw, int segments)
    {
        var primitives = weapons.BeamPrimitives.ToList();
        sink.Triangles.Clear();
        scene.Render(new LevelCamera(yaw, 20.0, 0x1200));
        if (scene.BeamQuadPrimitives != segments) return null;
        var withBeam = sink.Triangles.ToList();

        weapons.BeamPrimitives.Clear();
        sink.Triangles.Clear();
        scene.Render(new LevelCamera(yaw, 20.0, 0x1200));
        Assert.Equal(0, scene.BeamQuadPrimitives);
        var withoutBeam = sink.Triangles.ToList();
        weapons.BeamPrimitives.AddRange(primitives);

        // FlatFace emits (v0, v1, v3) then (v1, v3, v2) per quad (AddBeamQuad's Work order), so
        // the beam's flat triangles are the ones the beam-free render does not contain.
        var beam = new List<((int X, int Y) A, (int X, int Y) B, (int X, int Y) C)>();
        int other = 0;
        foreach (var tri in withBeam)
        {
            if (other < withoutBeam.Count && tri == withoutBeam[other]) other++;
            else beam.Add(tri);
        }
        Assert.Equal(withoutBeam.Count, other);
        Assert.Equal(2 * segments, beam.Count);

        // Quad i: triangle (a, b, c) and (b, d, c) with a/b the widened corners of ring i and
        // c/d those of ring i + 1; the midpoint of each pair is the ring's screen position.
        var quads = new List<((int X, int Y) From, (int X, int Y) To)>();
        for (int i = 0; i < beam.Count; i += 2)
        {
            var (a, b, c) = beam[i];
            var d = beam[i + 1].B;
            Assert.Equal((beam[i + 1].A, beam[i + 1].C), (b, c));
            quads.Add((Midpoint(a, b), Midpoint(c, d)));
        }

        // Order the quads into the strip chain from the node no quad ends at.
        var start = Assert.Single(quads, q => !quads.Any(o => o.To == q.From));
        var chain = new List<(int X, int Y)> { start.From, start.To };
        while (chain.Count < segments + 1)
        {
            var next = quads.Single(q => q.From == chain[^1]);
            chain.Add(next.To);
        }
        return chain;
    }

    private static (int X, int Y) Midpoint((int X, int Y) p, (int X, int Y) q) => ((p.X + q.X) / 2, (p.Y + q.Y) / 2);

    /// <summary>Largest perpendicular distance of the interior chain nodes from the node 0 to node n line, in pixels.</summary>
    private static double MaxOffLine(List<(int X, int Y)> chain)
    {
        var (ax, ay) = chain[0];
        var (bx, by) = chain[^1];
        double dx = bx - ax, dy = by - ay;
        double len = Math.Sqrt(dx * dx + dy * dy);
        Assert.True(len > 0, "the beam's ends project to the same pixel");
        double best = 0;
        for (int i = 1; i < chain.Count - 1; i++)
            best = Math.Max(best, Math.Abs((chain[i].X - ax) * dy - (chain[i].Y - ay) * dx) / len);
        return best;
    }

    /// <summary>
    /// LevelScene.ProjectWorldVertex for one world position, with the view of the last render:
    /// the mech-local model units composed with the view, projected through the GTE at the
    /// screen centre (160, 120) with the scene's focal length.
    /// </summary>
    private static (int X, int Y)? ProjectRing(LevelScene scene, (int X, int Y, int Z) ring)
    {
        int[] identity = { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 };
        int lx = (ring.X - scene.MechWorld.X) >> 4, ly = (ring.Y - scene.MechWorld.Y) >> 4,
            lz = (ring.Z - scene.MechWorld.Z) >> 4;
        var local = new Gte.Mat(identity, lx << 4, ly << 4, lz << 4);
        var point = ModelRender.Project(Gte.Load(ScriptRender.Compose(local, scene.LastView!.Value)),
            new[] { new Vertex(0, 0, 0) }, LevelScene.Focal, 160 << 16, 120 << 16, 1);
        if (point.Length == 0 || (point[0].Clip & 1) != 0) return null;
        return ((short)(point[0].Xy & 0xFFFF), (short)(point[0].Xy >> 16));
    }

    private sealed class FlatTriangleSink : IPrimitiveSink
    {
        public List<((int X, int Y) A, (int X, int Y) B, (int X, int Y) C)> Triangles { get; } = new();

        public void TexturedTriangle(
            int x0, int y0, int u0, int v0, byte r0, byte g0, byte b0,
            int x1, int y1, int u1, int v1, byte r1, byte g1, byte b1,
            int x2, int y2, int u2, int v2, byte r2, byte g2, byte b2,
            ushort tpage, ushort clut, bool semi)
        {
        }

        public void FlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue) => Triangles.Add(((x0, y0), (x1, y1), (x2, y2)));

        public void SemiTransparentFlatTriangle(int x0, int y0, int x1, int y1, int x2, int y2,
            byte red, byte green, byte blue, int abr)
        {
        }
    }
}
