namespace FutureCop.Assets;

/// <summary>Projected vertex as stored by func_8001047C: packed SXY2 word, SZ3, clip byte.</summary>
public readonly record struct ScreenVertex(int Xy, int Z, byte Clip);

/// <summary>Work block of func_80015B68: four packed screen corners plus sort depth.</summary>
public readonly record struct Work(int Xy0, int Xy1, int Xy2, int Xy3, int Z);

/// <summary>One accepted face of the polygon walk, ready for wireframe edges.</summary>
public readonly record struct WireFace(int Type, int Group, Work Work);

/// <summary>One accepted face of the polygon walk with its 3DTL byte offset for textured drawing.</summary>
/// <param name="Type">Part type from the loaded flags word (3 triangle, 4 quad, 5/6 billboard).</param>
/// <param name="Group">Part group from the flags word bits 12..14 (draw mask bit).</param>
/// <param name="Work">Projected corners and sort depth.</param>
/// <param name="TextureOffset">Byte offset of the face's 3DTL texture record.</param>
/// <param name="Semi">
/// Loaded flags bit 1, i.e. on-disc byte0 bit 3 through func_800131A0:140-152. The
/// emitter turns it into the packet's semi-transparency bit (<c>tmp = (fl &amp; 2) &lt;&lt; 24</c>,
/// 80015F38.c:73), so the face blends with the ABR mode of its texture page.
/// </param>
/// <param name="UvOffset">
/// Packed 16-bit UV offset <c>gModelUvOffset</c> (<c>(+0x93 &lt;&lt; 8) | +0x92</c>,
/// <c>gSetModelUvOffset.c:39</c>, <c>gSubmitModelWithUvOffset.c:62-67</c>).
/// </param>
public readonly record struct TexturedFace(int Type, int Group, Work Work, ushort TextureOffset, bool Semi = false, ushort UvOffset = 0);

/// <summary>
/// Derived render path, ported from the decomp C:
/// flag rewrite func_800131A0:136-155, winding func_80015AF4, part prep func_80015B68
/// (types 3/4/5/6/7; 8 submits its own packet in retail and is skipped here),
/// polygon walk func_80016A64:124-137 and the single-list projection path of
/// func_80013F08:233-256. All integer math mirrors the C exactly.
/// </summary>
public static class ModelRender
{
    /// <summary>func_800131A0:136-155: on-disc byte0 -> loaded low flag byte.</summary>
    public static byte RewriteFlags(byte c)
    {
        int d = c & 7;
        int v = (c & 8) >> 3;
        int a2 = c >> 7;
        int a = 0, b = 0;
        switch ((c & 0x70) >> 4)
        {
            case 0: case 1: a = 0; b = a2; break;
            case 2: case 3: a = 1; b = a2; break;
            case 4: case 5: a = 1; b = 2; if (a2 != 0) b = 3; break;
            case 6: a = 0; b = 1; break;
        }
        if (d == 4) b += 4;
        int val = b << 4;
        if (v != 0) val |= 2;
        return (byte)(val | a);
    }

    /// <summary>Loaded 32-bit part flags word from the two on-disc flag bytes.</summary>
    public static int LoadedFlags(Polygon p) => (p.Flags1 << 8) | RewriteFlags(p.Flags0);

    private static bool IsWindingCulled(int origin, int first, int second) =>
        ((short)first - (short)origin) * ((second >> 16) - (origin >> 16)) -
        ((short)second - (short)origin) * ((first >> 16) - (origin >> 16)) < 0;

    /// <summary>func_80015AF4: returns true when culled (negative cross product).</summary>
    public static bool WindingCulled(int origin, int first, int second, int[] out3)
    {
        if (IsWindingCulled(origin, first, second))
            return true;
        out3[0] = origin; out3[1] = first; out3[2] = second;
        return false;
    }

    /// <summary>func_80015B68 for types 3/4/5/6/7; false = rejected or self-submitting type.</summary>
    public static bool PartPrep(int flags, byte i0, byte i1, byte i2, byte i3,
        ScreenVertex[] vtx, short[] widths, int bias, out Work work) =>
        PartPrep(flags, i0, i1, i2, i3, vtx.AsSpan(), widths, bias, out work);

    /// <summary>func_80015B68 for types 3/4/5/6/7 over a bounded vertex span; false = rejected or self-submitting type.</summary>
    public static bool PartPrep(int flags, byte i0, byte i1, byte i2, byte i3,
        ReadOnlySpan<ScreenVertex> vtx, short[] widths, int bias, out Work work)
    {
        work = default;
        switch ((flags >> 8) & 0xF)
        {
            case 3:
            {
                byte or = (byte)(vtx[i0].Clip | vtx[i1].Clip | vtx[i2].Clip);
                if ((or & 1) != 0 || or != 0xC0) return false;
                int xy0 = vtx[i0].Xy, xy1 = vtx[i1].Xy, xy2 = vtx[i2].Xy;
                if (IsWindingCulled(xy0, xy1, xy2)) return false;
                int vz = vtx[i0].Z + vtx[i1].Z + vtx[i2].Z;
                vz += vtx[i0].Z + (vz << 2);
                work = new Work(xy0, xy1, xy2, 0, (vz >> 4) - bias);
                return true;
            }
            case 4:
            {
                byte or = (byte)(vtx[i0].Clip | vtx[i1].Clip | vtx[i2].Clip | vtx[i3].Clip);
                if ((or & 1) != 0 || or != 0xC0) return false;
                int xy0 = vtx[i0].Xy, xy1 = vtx[i1].Xy, xy3 = vtx[i3].Xy;
                if (IsWindingCulled(xy0, xy1, xy3)) return false;
                int z = ((vtx[i0].Z + vtx[i1].Z + vtx[i2].Z + vtx[i3].Z) >> 2) - bias;
                work = new Work(xy0, xy1, xy3, vtx[i2].Xy, z);
                return true;
            }
            case 5:
            case 6:
            {
                if ((vtx[i0].Clip & 1) != 0) return false;
                int vz = vtx[i0].Z;
                int vx = (short)vtx[i0].Xy;
                int vy = (short)(vtx[i0].Xy >> 16);
                int dx = (widths[i2] << 9) / vz;
                int dy = dx;
                if (((flags >> 8) & 0xF) == 6) dy = (widths[i3] << 9) / vz;
                work = new Work(
                    Pack(vx - dx, vy - dy), Pack(vx + dx, vy - dy),
                    Pack(vx - dx, vy + dy), Pack(vx + dx, vy + dy), vz - bias);
                return true;
            }
            case 7:
            {
                // gBuildLineQuad (func_80015830, src/game/renderer-scene/gBuildLineQuad.c:67)
                // reached from gPrepareModelPart case 7 (func_80015B68, line 193).
                if (((vtx[i0].Clip | vtx[i1].Clip) & 1) != 0) return false;
                int px = (short)vtx[i0].Xy, py = (short)(vtx[i0].Xy >> 16), pz = vtx[i0].Z;
                int qx = (short)vtx[i1].Xy, qy = (short)(vtx[i1].Xy >> 16), qz = vtx[i1].Z;
                int w1 = ((uint)i2 < (uint)widths.Length ? (widths[i2] << 9) : 0) / pz;
                int w2 = ((uint)i3 < (uint)widths.Length ? (widths[i3] << 9) : 0) / qz;
                int z = (pz + qz) / 2;
                int dy = qy - py;
                int dx = px - qx;
                int a = dy < 0 ? -dy : dy;
                int b = dx < 0 ? -dx : dx;
                if (a < b) (a, b) = (b, a);
                if ((a >> 1) < b)
                {
                    int t = a + b;
                    t = (t << 6) + (t << 3) + (t << 1) + a + (b << 5);
                    b = a - b;
                    a = t >> 7;
                }
                int dist = a + (b >> 2) - (b >> 6);
                int x1, y1, x2, y2;
                if (dist > 0)
                {
                    int scale1 = (w1 << 10) / dist;
                    int scale2 = (w2 << 10) / dist;
                    x1 = (dy * scale1) >> 10;
                    y1 = (dx * scale1) >> 10;
                    x2 = (dy * scale2) >> 10;
                    y2 = (dx * scale2) >> 10;
                }
                else
                {
                    x1 = y1 = x2 = y2 = 0;
                }
                work = new Work(
                    Pack(px + x1, py + y1),
                    Pack(px - x1, py - y1),
                    Pack(qx + x2, qy + y2),
                    Pack(qx - x2, qy - y2),
                    z);
                return true;
            }
            default:
                return false;
        }
    }

    private static int Pack(int x, int y) => ((y & 0xFFFF) << 16) | (x & 0xFFFF);

    /// <summary>func_80016A64:124-137: masked part walk over the loaded 3DQL list.</summary>
    public static List<WireFace> Walk(IReadOnlyList<Polygon> parts, ScreenVertex[] vtx,
        short[] widths, int mask, int bias) =>
        WalkTextured(parts, vtx, widths, mask, bias)
            .ConvertAll(f => new WireFace(f.Type, f.Group, f.Work));

    /// <summary>
    /// Applies the packed 16-bit <c>gModelUvOffset</c> (<c>gEmitShadedPart.c:141-214</c>,
    /// <c>gEmitFlatShadedPoly.c:133-179</c>) to a 16-bit <c>(v &lt;&lt; 8) | u</c> halfword,
    /// including carry from u into v.
    /// </summary>
    public static uint ApplyUvOffset(uint uv16, ushort uvOffset) =>
        uvOffset == 0 ? uv16 & 0xFFFFu : unchecked((ushort)(uv16 + uvOffset));

    /// <summary>Masked part walk returning each accepted face together with its 3DTL texture offset.</summary>
    public static List<TexturedFace> WalkTextured(IReadOnlyList<Polygon> parts, ScreenVertex[] vtx,
        short[] widths, int mask, int bias, ushort uvOffset = 0)
    {
        var faces = new List<TexturedFace>();
        WalkTextured(parts, vtx, widths, mask, bias, faces, uvOffset);
        return faces;
    }

    /// <summary>Masked part walk appending accepted faces to <paramref name="destination"/>.</summary>
    public static void WalkTextured(IReadOnlyList<Polygon> parts, ScreenVertex[] vtx,
        short[] widths, int mask, int bias, List<TexturedFace> destination, ushort uvOffset = 0) =>
        WalkTextured(parts, vtx.AsSpan(), widths, mask, bias, destination, uvOffset);

    /// <summary>Masked part walk over a bounded vertex span appending accepted faces to <paramref name="destination"/>.</summary>
    public static void WalkTextured(IReadOnlyList<Polygon> parts, ReadOnlySpan<ScreenVertex> vtx,
        short[] widths, int mask, int bias, List<TexturedFace> destination, ushort uvOffset = 0)
    {
        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            int flags = LoadedFlags(p);
            int bit = 1 << ((flags >> 12) & 7);
            if ((mask & bit) == 0) continue;
            if (PartPrep(flags, p.V0, p.V1, p.V2, p.V3, vtx, widths, bias, out var work))
                destination.Add(new TexturedFace((flags >> 8) & 0xF, (flags >> 12) & 7, work,
                    p.TextureOffset, (flags & 2) != 0, uvOffset));
        }
    }

    /// <summary>func_80013F08 single-list path: rtps + clip byte per source vertex.</summary>
    public static ScreenVertex[] Project(Gte.Loaded r, IReadOnlyList<Vertex> verts,
        int h, int ofx, int ofy, int widthMode)
    {
        var sv = new ScreenVertex[verts.Count];
        Project(r, verts, h, ofx, ofy, widthMode, sv);
        return sv;
    }

    /// <summary>func_80013F08 single-list path writing into a caller-supplied scratch span.</summary>
    public static void Project(Gte.Loaded r, IReadOnlyList<Vertex> verts,
        int h, int ofx, int ofy, int widthMode, Span<ScreenVertex> destination)
    {
        for (int i = 0; i < verts.Count; i++)
        {
            var v = verts[i];
            var (sxy, sz3, clip, _, written) = Gte.Rtps(r, v.X, v.Y, v.Z, h, ofx, ofy, widthMode);
            // Retail leaves stale data when the clip byte is 1; a fresh buffer is zero.
            destination[i] = written ? new ScreenVertex(sxy, sz3, clip) : new ScreenVertex(0, 0, clip);
        }
    }

    /// <summary>Wireframe edges in screen coordinates, outline order b4-b5-b6-b7 for quads.</summary>
    public static List<(int X0, int Y0, int X1, int Y1)> Edges(WireFace f)
    {
        var xy = new[] { f.Work.Xy0, f.Work.Xy1, f.Work.Xy2, f.Work.Xy3 };
        var edges = new List<(int, int, int, int)>();
        int n = f.Type == 3 ? 3 : 4;
        if (f.Type == 4)
        {
            // work stores v0, v1, v3, v2 (GPU order); outline follows model index order.
            xy = new[] { f.Work.Xy0, f.Work.Xy1, f.Work.Xy3, f.Work.Xy2 };
        }
        for (int i = 0; i < n; i++)
        {
            int a = xy[i], b = xy[(i + 1) % n];
            edges.Add(((short)a, (short)(a >> 16), (short)b, (short)(b >> 16)));
        }
        return edges;
    }
}