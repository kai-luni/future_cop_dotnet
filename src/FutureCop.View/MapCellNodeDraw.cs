using FutureCop.Assets;

namespace FutureCop.View;

/// <summary>
/// The view state gDrawMapCellNode reads: the camera translation D_8009F9E4 +0x00/+0x04/+0x08 (the
/// same eye the terrain layer reads, gDrawRegionTiles.c:53-54), the rotation gDrawViewLayers.c:69
/// loads with gGteLoadRotation (func_80010820, zero translation), the GTE projection plane and
/// offsets, the screen-width mode D_8009FA0C and the D_8009FAA4 clock of the animated frames.
/// </summary>
public readonly record struct MapCellView(int CameraX, int CameraY, int CameraZ, Gte.Loaded Rotation,
    int H, int Ofx, int Ofy, int PlayerCount, int FrameTime);

/// <summary>
/// Layer 2 of the environment pass, gDrawViewLayers.c:69-70 (func_80066E98):
/// gDrawCellWindowObjects (func_8004A924, gDrawCellWindowObjects.c:59-98) walks the D_8009F780 map-light
/// grid over the 5x5 cell window and draws every visible node through gDrawMapCellNode
/// (func_8004A048, gDrawMapCellNode.c:160-354), which emits one 0x34-byte GPU packet per node.
/// </summary>
public static class MapCellNodeDraw
{
    /// <summary>The prim-pool slot size gDrawMapCellNode takes (gDrawMapCellNode.c:22,196,283).</summary>
    public const int PacketWords = 0x34 / 4;

    /// <summary>
    /// gDrawCellWindowObjects (func_8004A924, gDrawCellWindowObjects.c:59-98). <paramref name="arg0"/> is
    /// the window origin on the cell z axis, <paramref name="arg1"/> on the x axis (D_8009F834 bytes
    /// 0/1, gDrawViewLayers.c:66-67), <paramref name="masks"/> the 25 window mask words in entry order
    /// (row j = x, column i = z, stride 0x10 in D_800AB3B8). Returns the packets in emission order.
    /// </summary>
    /// <remarks>
    /// The reap trigger of :71-74 runs here, in the draw pass, as in retail. The bucket index of :84
    /// is unchecked: a column at or past the grid width wraps into the next row, and an index outside
    /// the allocation reads the word it addresses (<see cref="MapLightGrid.Head"/>).
    /// Every packet takes a slot of <paramref name="pool"/>; one that finds the pool full is written
    /// to the reused end slot, which is never linked, so it does not reach <paramref name="output"/>.
    /// </remarks>
    public static void DrawCellWindowObjects(MapLightGrid? grid, int arg0, int arg1, ReadOnlySpan<int> masks,
        in MapCellView view, SpriteDescriptorTable? sprites, PrimPoolCursor pool, List<uint[]> output)
    {
        ArgumentNullException.ThrowIfNull(pool);
        if (grid is null)
            return;
        // gDrawMapCellNode reads the same D_8009FAA4 clock for its animated frames.
        var nodeView = view with { FrameTime = grid.FrameTime };
        WalkCellWindow(grid, arg0, arg1, masks, (node, cellZ, cellX) =>
        {
            var packet = DrawMapCellNode(node, cellZ, cellX, nodeView, sprites);
            if (packet is null)
                return;
            pool.Take(out bool linked);                        // gDrawMapCellNode.c:196,283
            if (linked)
                output.Add(packet);
        });
    }

    /// <summary>
    /// The body of gDrawCellWindowObjects (gDrawCellWindowObjects.c:67-97) with the
    /// func_8004A048 call of :91 as <paramref name="draw"/>(node, arg0 + i, arg1 + j).
    /// </summary>
    internal static void WalkCellWindow(MapLightGrid? grid, int arg0, int arg1, ReadOnlySpan<int> masks,
        Action<MapLightNode, int, int> draw)
    {
        if (grid is null || !grid.Allocated)                   // :67-69
            return;
        if (unchecked(grid.LastCleanupTime + 0x4B0) < grid.FrameTime) // :71-74
        {
            grid.ReapExpired();
            grid.LastCleanupTime = grid.FrameTime;
        }
        int entry = 0;                                         // :76
        for (int j = 0; j < 5; j++)                            // :77
        {
            for (int i = 0; i < 5; i++)                        // :78
            {
                int mask = masks[entry++];                     // :79-80
                if (mask == 0)                                 // :81-83
                    continue;
                int index = (arg0 + i) + grid.Width * (arg1 + j); // :84, unchecked
                for (MapLightNode? node = grid.Head(index); node is not null; node = node.Next) // :85-95
                {
                    // :89-93: drawn while the key is negative or still ahead of the clock, and when
                    // the window mask shares a subcell with the node's s16 mask (+0x12).
                    if (node.Key < 0 || node.Key > grid.FrameTime)
                    {
                        if ((mask & unchecked((short)node.SubcellMask)) != 0)
                            draw(node, arg0 + i, arg1 + j);
                    }
                }
            }
        }
    }

    /// <summary>
    /// gDrawMapCellNode (func_8004A048, gDrawMapCellNode.c:160-354): the camera-facing billboard
    /// (flag bit 2) or the five-point quad, culled, projected and emitted as one POLY_GT4 (flags
    /// &amp; 0x30 non-zero, the node colour) or POLY_FT4 (neutral 0x808080) packet. Returns null when
    /// a cull, clip or backface test drops the node. <paramref name="arg1"/> is the absolute cell on
    /// the z axis, <paramref name="arg2"/> on the x axis.
    /// </summary>
    /// <remarks>
    /// Nodes with a non-negative slot marker read the static D_8009F778 sprite region table, which is
    /// not ported (no ported producer stores such a marker: gSpawnDynamicLightEffect always stores the
    /// complemented descriptor index, todo 323); they throw. The packet always gets its own array;
    /// the pool slot of :196,283 is taken by <see cref="DrawCellWindowObjects"/>, right after the
    /// culls and before anything else can take one.
    /// </remarks>
    public static uint[]? DrawMapCellNode(MapLightNode node, int arg1, int arg2, in MapCellView view,
        SpriteDescriptorTable? sprites)
    {
        if (node.SlotMarker >= 0)
            throw new NotSupportedException(
                "gDrawMapCellNode: the D_8009F778 sprite region table (slot marker >= 0) is not ported");

        int flags = node.Flags;
        int fl = flags & 0x30;                                                     // :176
        short d2 = unchecked((short)(((arg1 << 17) - view.CameraZ) >> 4));          // :177
        short d0 = unchecked((short)(((arg2 << 17) - view.CameraX) >> 4));          // :178
        short d1 = unchecked((short)((-view.CameraY) >> 4));                        // :179
        var packet = new uint[PacketWords];
        SpriteDescriptorTable.Record? s3 = null;
        int s4 = 0;                                                                // byte offset from the s3 frame pointer
        int s6;

        if ((flags & 4) != 0)                                                      // :181-255 billboard
        {
            short ox = unchecked((short)(node.Points[0] + d0));                    // :183-185
            short oy = unchecked((short)(node.Points[1] + d1));
            short oz = unchecked((short)(node.Points[2] + d2));
            var (r0x, r0y, r0z, _) = Gte.Mvmva(view.Rotation, ox, oy, oz);         // :186 func_8001010C
            if ((GlowNodeGeometry.TestFrustumFixedNear(r0x, r0y, r0z, node.Depth, view.PlayerCount) & 0xFF) != 2)
                return null;                                                       // :187-189
            if (node.SlotMarker < 0)                                               // :190-193
                (s3, s4) = AnimatedFrame(node, view.FrameTime, sprites);
            short r1x = node.Points[4], r1y = node.Points[5];                      // :194 rot[1].xy = v[1].xy
            ProjectWorldPointAndExtent(ref r0x, ref r0y, r0z, ref r1x, ref r1y, view.PlayerCount); // :195
            s6 = r0z - 0x100;                                                      // :197
            if ((flags & 8) != 0)                                                  // :198-234
            {
                int s1 = r0x >> 1;
                int s2 = r0y >> 1;
                var (sn, cs) = RetailAngles.SinCos(node.Points[6]);                // :201 v[1].z
                sn >>= 4;
                cs >>= 4;
                int a, b, p, q, t0, t1, t2, t3;
                if (node.SlotMarker < 0)                                           // :204-211
                {
                    a = r1x;
                    p = ((s3!.FrameByte(s4 + 4) * a) >> s3.Shift) >> 1;
                    t0 = p * cs;
                    t1 = p * sn;
                    q = ((s3.FrameByte(s4 + 5) * a) >> s3.Shift) >> 1;
                    t2 = q * cs;
                    t3 = q * sn;
                }
                else                                                               // :212-219
                {
                    p = r1x;
                    t0 = p * cs;
                    t1 = p * sn;
                    q = r1y;
                    t2 = q * cs;
                    t3 = q * sn;
                }
                a = (t0 - t3) >> 13;                                               // :220-223
                b = (t0 + t3) >> 13;
                q = (t1 - t2) >> 13;
                p = (t1 + t2) >> 13;
                if (fl != 0)                                                       // :224-228
                {
                    SetH(packet, 0x08, s1 - a); SetH(packet, 0x0A, s2 - p);
                    SetH(packet, 0x14, s1 + b); SetH(packet, 0x16, s2 + q);
                    SetH(packet, 0x20, s1 - b); SetH(packet, 0x22, s2 - q);
                    SetH(packet, 0x2C, s1 + a); SetH(packet, 0x2E, s2 + p);
                }
                else                                                               // :229-233
                {
                    SetH(packet, 0x08, s1 - a); SetH(packet, 0x0A, s2 - p);
                    SetH(packet, 0x10, s1 + b); SetH(packet, 0x12, s2 + q);
                    SetH(packet, 0x18, s1 - b); SetH(packet, 0x1A, s2 - q);
                    SetH(packet, 0x20, s1 + a); SetH(packet, 0x22, s2 + p);
                }
            }
            else                                                                   // :235-255
            {
                int t0, t1, p, q;
                if (node.SlotMarker < 0)                                           // :236-240
                {
                    int half = r1x >> 1;
                    t0 = ((r0x - half) + ((s3!.FrameByte(s4 + 2) * r1x) >> s3.Shift)) >> 1;
                    t1 = ((r0x - half) + ((s3.FrameByte(s4 + 4) * r1x) >> s3.Shift)) >> 1;
                    q = ((r0y - half) + ((s3.FrameByte(s4 + 3) * r1x) >> s3.Shift)) >> 1;
                    p = (r0y - half) + ((s3.FrameByte(s4 + 5) * r1x) >> s3.Shift);
                }
                else                                                               // :241-246
                {
                    t0 = (r0x - r1x) >> 1;
                    p = r0y + r1y;
                    t1 = (r0x + r1x) >> 1;
                    q = (r0y - r1y) >> 1;
                }
                p >>= 1;                                                           // :247
                if (fl != 0)                                                       // :248-250
                {
                    SetH(packet, 0x08, t0); SetH(packet, 0x0A, q); SetH(packet, 0x14, t1); SetH(packet, 0x16, q);
                    SetH(packet, 0x20, t0); SetH(packet, 0x22, p); SetH(packet, 0x2C, t1); SetH(packet, 0x2E, p);
                }
                else                                                               // :251-254
                {
                    SetH(packet, 0x08, t0); SetH(packet, 0x0A, q); SetH(packet, 0x10, t1); SetH(packet, 0x12, q);
                    SetH(packet, 0x18, t0); SetH(packet, 0x1A, p); SetH(packet, 0x20, t1); SetH(packet, 0x22, p);
                }
            }
        }
        else                                                                       // :256-292 quad
        {
            Span<short> outX = stackalloc short[5], outY = stackalloc short[5], outZ = stackalloc short[5];
            for (int i = 0; i < 5; i++)                                            // :257-261
            {
                outX[i] = unchecked((short)(node.Points[i * 4] + d0));
                outY[i] = unchecked((short)(node.Points[i * 4 + 1] + d1));
                outZ[i] = unchecked((short)(node.Points[i * 4 + 2] + d2));
            }
            var (r0x, r0y, r0z, _) = Gte.Mvmva(view.Rotation, outX[0], outY[0], outZ[0]); // :262 (count 1)
            if ((TestFrustumMargin(r0x, r0y, r0z, node.Depth, view.PlayerCount) & 0xFF) != 2)
                return null;                                                       // :263-265
            // :266 func_8001047C over out[1..4] into rot[1..4] (SXY2 word, SZ3 word) and four clip
            // bytes. A vertex with clip byte 1 is not written; the OR test below rejects it anyway.
            Span<int> sxy = stackalloc int[4];
            Span<short> sz = stackalloc short[4];
            int m = 0;
            for (int k = 0; k < 4; k++)
            {
                var (xy, sz3, clip, _, _) = Gte.Rtps(view.Rotation, outX[k + 1], outY[k + 1], outZ[k + 1],
                    view.H, view.Ofx, view.Ofy, view.PlayerCount);
                sxy[k] = xy;
                sz[k] = unchecked((short)sz3);
                m |= clip;                                                         // :267
            }
            if ((m & 1) != 0)                                                      // :268-270
                return null;
            if (m != 0xC0)                                                         // :271-273
                return null;
            if ((flags & 1) == 0 && !IsTriangleFrontFacing(sxy[0], sxy[1], sxy[2])) // :274-278
                return null;
            if (node.SlotMarker < 0)                                               // :279-282
                (s3, s4) = AnimatedFrame(node, view.FrameTime, sprites);
            s6 = ((r0z + sz[0] + sz[1] + sz[2]) >> 2) - 0x100;                    // :284 rot[0].z + rot[1..3].z
            if (fl != 0)                                                           // :285-288
            {
                SetW(packet, 0x08, (uint)sxy[0]); SetW(packet, 0x14, (uint)sxy[1]);
                SetW(packet, 0x2C, (uint)sxy[2]); SetW(packet, 0x20, (uint)sxy[3]);
            }
            else                                                                   // :289-291
            {
                SetW(packet, 0x08, (uint)sxy[0]); SetW(packet, 0x10, (uint)sxy[1]);
                SetW(packet, 0x20, (uint)sxy[2]); SetW(packet, 0x18, (uint)sxy[3]);
            }
        }

        // :294-353: texture words, colour and packet header.
        int a1, a2, a3, t1w, t0h;
        byte frameClut;
        // :298-305 (the slot marker is negative here: the s4 frame record).
        a1 = s3!.FrameByte(s4 + 6);
        a3 = s3.FrameByte(s4 + 0);
        a2 = s3.FrameByte(s4 + 1);
        t1w = s3.FrameByte(s4 + 4) - 1;
        t0h = s3.FrameByte(s4 + 5) - 1;
        frameClut = s3.FrameByte(s4 + 7);
        int abr = (flags & 0x10) != 0 ? 1 : (flags >> 4) & 2;                     // :306-310
        int tpageWord, clutWord;
        if (a1 < 10)                                                               // :316-318
        {
            tpageWord = GetTPage(1, abr, ((a1 >> 1) << 7) + 0x180, (a1 & 1) << 8) << 16;
            clutWord = GetClut(((a1 << 6) & 0x100) + 0x180, (a1 & 3) + ((a1 << 5) | 0xFC)) << 16;
        }
        else                                                                       // :319-322
        {
            tpageWord = GetTPage(0, abr, 0x140, (a1 - 0x80) << 8) << 16;
            clutWord = GetClut(((frameClut >> 6) << 4) + 0x140, (frameClut & 0x3F) + 0x1E0) << 16;
        }
        int v1 = a2 << 8;                                                          // :323-330
        a2 = (a2 + t0h) << 8;
        int v0 = a3 | v1;
        int uv0Clut = v0 | clutWord;
        v0 = a3 + t1w;
        int uv1Tpage = (v0 | v1) | tpageWord;
        int uv3 = v0 | a2;
        int uv2 = a3 | a2;
        if (fl != 0)                                                               // :331-338
        {
            SetW(packet, 0x00, unchecked((uint)(s6 | 0x0C000000)));
            SetW(packet, 0x18, unchecked((uint)uv1Tpage));
            // node +0x08 as a word: flags | r << 8 | g << 16 | b << 24, shifted right by 8.
            uint word8 = (uint)node.Flags | (uint)node.Red << 8 | (uint)node.Green << 16 | (uint)node.Blue << 24;
            uint w = (word8 >> 8) | 0x3E000000;
            SetW(packet, 0x0C, unchecked((uint)uv0Clut));
            SetH(packet, 0x30, uv3);
            SetH(packet, 0x24, uv2);
            SetW(packet, 0x28, w); SetW(packet, 0x1C, w); SetW(packet, 0x10, w); SetW(packet, 0x04, w);
        }
        else                                                                       // :339-352
        {
            SetW(packet, 0x00, unchecked((uint)(s6 | 0x09000000)));
            uint w = (flags & 2) == 0 ? 0x2C800000u : 0x2E800000u;
            w |= 0x8080;
            SetW(packet, 0x04, w);
            SetW(packet, 0x0C, unchecked((uint)uv0Clut));
            SetW(packet, 0x14, unchecked((uint)uv1Tpage));
            SetH(packet, 0x24, uv3);
            SetH(packet, 0x1C, uv2);
        }
        return packet;
    }

    /// <summary>
    /// gDrawMapCellNode.c:191-192 / :280-281: s3 = D_8009F77C + (-idx * 12 - 8), i.e. record
    /// (-idx - 1), and s4 = its frame (((D_8009FAA4 - node +0x0C) / node +0x10 (s16)) % count) * 8,
    /// with C truncating division and remainder. A negative frame (negative period, several frames)
    /// yields a negative offset, which <see cref="SpriteDescriptorTable.Record.FrameByte"/> resolves. A
    /// zero period or frame count traps in both (<c>break 7</c> at 0x8004A150; an exception here).
    /// </summary>
    private static (SpriteDescriptorTable.Record Record, int FrameOffset) AnimatedFrame(MapLightNode node,
        int frameTime, SpriteDescriptorTable? sprites)
    {
        if (sprites is null)
            throw new InvalidOperationException("gDrawMapCellNode: D_8009F77C (the Cpyr atlas) is not loaded");
        var record = sprites[-node.SlotMarker - 1];
        int period = unchecked((short)node.ScaleWord);
        int frame = (unchecked(frameTime - node.SpawnStamp) / period) % record.Count;
        return (record, frame * 8);
    }

    /// <summary>
    /// gTestFrustumMargin (func_80019E70, gTestFrustumMargin.c:46-77): 1 when the point is too near
    /// (z * 16 + margin &lt; 0x406), 0 outside the horizontal or vertical bound, 2 inside.
    /// </summary>
    public static int TestFrustumMargin(short px, short py, short pz, int margin, int playerCount)
    {
        int depth = pz << 4;
        if (depth + margin < 0x406)
            return 1;
        int limit, extentX;
        if (playerCount == 1)
        {
            limit = depth + ((pz << 6) + (margin << 4) + ((margin + margin * 2) >> 2));
            extentX = px << 8;
        }
        else
        {
            limit = depth + ((pz << 6) + (margin << 5) + ((margin + margin * 2) >> 3));
            extentX = px << 9;
        }
        if (extentX < 0)
            extentX = -extentX;
        if (limit < extentX)
            return 0;
        int extentY = py << 10;
        if (extentY < 0)
            extentY = -extentY;
        depth = (depth << 4) - depth + (margin << 6) + (((margin * 8 - margin) * 16 - margin) >> 6);
        return (depth >= extentY ? 1 : 0) << 1;
    }

    /// <summary>
    /// gIsTriangleFrontFacing (func_80049EF8, gIsTriangleFrontFacing.c:27-31): the 2D cross product of
    /// three packed screen points (low halves sign-extended, high halves arithmetic) is &gt;= 0.
    /// </summary>
    public static bool IsTriangleFrontFacing(int origin, int first, int second) =>
        unchecked(((short)first - (short)origin) * ((second >> 16) - (origin >> 16)) -
                  ((short)second - (short)origin) * ((first >> 16) - (origin >> 16))) >= 0;

    /// <summary>
    /// gProjectWorldPointAndExtent (func_80049F4C, gProjectWorldPointAndExtent.c:32-84): the software
    /// perspective divide of the billboard anchor rot[0] and its extent rot[1].xy. The return value is
    /// ignored by gDrawMapCellNode; a depth below 65 leaves every word unchanged.
    /// </summary>
    public static void ProjectWorldPointAndExtent(ref short x, ref short y, short z, ref short extentX,
        ref short extentY, int playerCount)
    {
        if (z < 65)
            return;
        int scale = unchecked((int)(0x10000000u / (uint)(int)z));
        int px = FMul(x << 13, scale);
        int py = FMul(y << 13, scale);
        int offset = playerCount == 1 ? 0xA00000 : 0x500000;
        x = unchecked((short)((px + offset) >> 15));
        y = unchecked((short)((0x780000 - py) >> 15));
        extentX = unchecked((short)(FMul(extentX << 13, scale) >> 15));
        extentY = unchecked((short)(FMul(extentY << 13, scale) >> 15));
    }

    /// <summary>FMUL of gProjectWorldPointAndExtent.c: (hi &lt;&lt; 16) | (lo &gt;&gt; 16) of the signed product.</summary>
    private static int FMul(int a, int b) => unchecked((int)(((long)a * b) >> 16));

    /// <summary>getTPage of gDrawMapCellNode.c:36-37.</summary>
    private static int GetTPage(int tp, int abr, int x, int y) =>
        ((tp & 0x3) << 7) | ((abr & 0x3) << 5) | ((y & 0x100) >> 4) | ((x & 0x3FF) >> 6) | ((y & 0x200) << 2);

    /// <summary>getClut of gDrawMapCellNode.c:38.</summary>
    private static int GetClut(int x, int y) => (y << 6) | ((x >> 4) & 0x3F);

    private static void SetW(uint[] packet, int offset, uint value) => packet[offset >> 2] = value;

    private static void SetH(uint[] packet, int offset, int value)
    {
        int word = offset >> 2;
        uint half = (uint)(ushort)value;
        packet[word] = (offset & 2) == 0
            ? (packet[word] & 0xFFFF0000u) | half
            : (packet[word] & 0x0000FFFFu) | (half << 16);
    }
}
