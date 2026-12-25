using FutureCop.Game;
using FutureCop.Game.Mech;

namespace FutureCop.View;

/// <summary>
/// One D_8009F784 map-light node (0x44 bytes), allocated from the FixedPool gInitMapLighting
/// creates (gInitMapLighting.c:44, 0x180 nodes) and linked into the D_8009F780 cell grid by
/// gUpdateDynamicLightNode (func_80049980). Field offsets follow the C structs of
/// gUpdateDynamicLightNode.c, gSpawnDynamicLightNode.c and gDrawMapCellNode.c:
/// +0x00 s16 descriptor slot marker, +0x02 s16 cell (-1 unlinked), +0x04 s32 expiry/insertion
/// key, +0x08 u8 flags (the request kind byte; bit 2 flat record, bit 3 angle stored),
/// +0x09..+0x0B rgb, +0x0C s32 spawn frame stamp, +0x10 u16 scale word, +0x12 u16 subcell mask,
/// +0x14 s32 depth key, +0x18 five 8-byte s16 (x, y, z, pad) points, +0x40 next.
/// </summary>
public sealed class MapLightNode
{
    /// <summary>+0x00: the complemented descriptor index (~index) gSpawnDynamicLightEffect stores
    /// in the request slot byte (gSpawnDynamicLightEffect.c:56) and gSpawnDynamicLightNode copies
    /// to node-&gt;unk00 (gSpawnDynamicLightNode.c:116-117,142); negative on this path, so the draw
    /// takes its animated-descriptor branch (gDrawMapCellNode.c).</summary>
    public short SlotMarker { get; internal set; }
    /// <summary>+0x02: the grid cell the node is linked into, -1 while unlinked
    /// (gSpawnDynamicLightNode.c:169, gUpdateDynamicLightNode.c:105).</summary>
    public short Cell { get; internal set; } = -1;
    /// <summary>+0x04: the expiry/insertion key. gSpawnDynamicLightNode.c:151-154 stores the
    /// effect length here (frame-stamp offset when non-negative); the grid insertion of
    /// gUpdateDynamicLightNode.c:120-133 head-inserts non-negative keys and tail-appends
    /// negative ones, and gReapExpiredLightNodes.c:51-52 reaps keys &lt;= the frame stamp.</summary>
    public int Key { get; internal set; }
    /// <summary>+0x08: the request kind byte (gSpawnDynamicLightNode.c:150); bit 2 selects the
    /// flat record path of gUpdateDynamicLightNode.c:138, bit 3 records a stored angle.</summary>
    public byte Flags { get; internal set; }
    /// <summary>+0x09..+0x0B: the light colour bytes (gSpawnDynamicLightNode.c:147-149).</summary>
    public byte Red { get; internal set; }
    public byte Green { get; internal set; }
    public byte Blue { get; internal set; }
    /// <summary>+0x0C: the frame stamp at spawn, stored when the slot marker is negative
    /// (gSpawnDynamicLightNode.c:143-145); the draw's animated-frame base (gDrawMapCellNode.c).</summary>
    public int SpawnStamp { get; internal set; }
    /// <summary>+0x10: the request scale word, stored when the slot marker is negative
    /// (gSpawnDynamicLightNode.c:145).</summary>
    public int ScaleWord { get; internal set; }
    /// <summary>+0x12: the 4x4 subcell coverage mask (gUpdateDynamicLightNode.c:175).</summary>
    public ushort SubcellMask { get; internal set; }
    /// <summary>+0x14: the depth key (gUpdateDynamicLightNode.c:135-136).</summary>
    public int Depth { get; internal set; }
    /// <summary>+0x18..+0x3F: the five (x, y, z, pad) s16 points; the pad word is never written
    /// by gUpdateDynamicLightNode and stays 0 here (retail leaves it uninitialised pool data).</summary>
    public short[] Points { get; } = new short[20];
    /// <summary>+0x40: the next node in the cell bucket.</summary>
    public MapLightNode? Next { get; internal set; }

    /// <summary>Point <paramref name="i"/> as an (x, y, z) triple (the pad word is excluded).</summary>
    public (short X, short Y, short Z) Point(int i) =>
        (Points[i * 4], Points[i * 4 + 1], Points[i * 4 + 2]);
}

/// <summary>
/// The dynamic map-light grid: D_8009F780 (bucket heads), D_8009F78C/D_8009F790 (dimensions),
/// the D_8009F784 node pool and the D_8009FAA4 frame stamp, ported from gAllocLightGrid.c,
/// gInitMapLighting.c, gSpawnDynamicLightEffect.c, gSpawnDynamicLightNode.c,
/// gUpdateDynamicLightNode.c, gFreeLightGridNode.c, gReapExpiredLightNodes.c and
/// gBuildSubcellMask.c. Shared by construction so the emitter particle lights
/// (gSpawnParticleLight) and static/actor lights (gTrySpawnDynamicLight) can reuse it; those
/// callers stay out of this todo's scope.
/// </summary>
public sealed class MapLightGrid
{
    /// <summary>gInitMapLighting.c:44: the D_8009F784 FixedPool capacity (0x180 nodes of 0x44 bytes).</summary>
    public const int PoolCapacity = 0x180;

    /// <summary>
    /// D_8009F7D8, the texture descriptor table gFindTexDescriptorIndex scans
    /// (gFindTexDescriptorIndex.c:36-42): (id, rate) per entry, count 10 in D_8009F7DC. The table
    /// is built at load time by gLoadTextureChunksToVram (gLoadTextureChunksToVram.c:107-121) from
    /// the shared Cpyr atlas blob every shipped mission carries byte-identically (SHOC header at
    /// MIS offset 0x50a40, 0x107C4-byte payload; HeaderA414 count at +8, entries from +0xC with
    /// id = s16 at +0 and rate = byte +2, the same byte that sizes the entry payload, p[2] * 8).
    /// </summary>
    private static readonly (short Id, byte Rate)[] DescriptorTable =
    {
        (8, 1), (5, 1), (2, 20), (4, 20), (3, 1),
        (6, 1), (7, 1), (11, 1), (1, 1), (10, 1),
    };

    private MapLightNode?[] _cells = Array.Empty<MapLightNode?>();
    // The words the C addresses past either end of D_8009F780, see Bucket.
    private Dictionary<int, MapLightNode?>? _outside;
    private readonly Stack<MapLightNode> _pool = new();
    private int _liveNodes;

    /// <summary>D_8009F78C: the grid column count (bucket stride).</summary>
    public int Width { get; private set; }
    /// <summary>D_8009F790: the grid row count.</summary>
    public int Height { get; private set; }
    /// <summary>D_8009F780 != 0: whether gAllocLightGrid has run (gSpawnDynamicLightNode.c:113 gates on it).</summary>
    public bool Allocated => _cells.Length > 0;
    /// <summary>D_8009FAA4: the frame stamp the expiry comparisons read, advanced once per frame by
    /// <see cref="StepFrameTime"/>.</summary>
    public int FrameTime { get; set; }
    /// <summary>D_8009F794: the last reap stamp (gDrawCellWindowObjects.c:71-74).</summary>
    public int LastCleanupTime { get; set; }

    /// <summary>
    /// The per-frame advance of D_8009FAA4. gStepGameplayFrameTime (gStepGameplayFrameTime.c:67-110)
    /// runs once per frame at the top of the round (gRunGameFrameLoop.c:129), before either session
    /// frame, so every spawn and draw of the frame reads the same new value whatever the player
    /// count. The poll and delta smoothing stay with the caller, which passes gFrameDelta.
    /// </summary>
    public void StepFrameTime(int frameDelta) => FrameTime = unchecked(FrameTime + frameDelta);

    /// <summary>The bucket head of cell <paramref name="index"/> (D_8009F780[index]).</summary>
    public MapLightNode? Head(int index) => Bucket(index);

    /// <summary>
    /// The word D_8009F780[<paramref name="index"/>]. Neither the relink of
    /// gUpdateDynamicLightNode.c:104-132 nor the window walk of gDrawCellWindowObjects.c:84 checks the
    /// index, so a light beyond the map edge links into the word it addresses and is drawn from there.
    /// </summary>
    /// <remarks>
    /// Words outside the allocation keep what a light stored there and read null before that. In the
    /// original they belong to the neighbouring heap blocks (gCellMap below, the scene-node buckets of
    /// gAllocCellBucketGrid above, gInitMapFromGrdb.c:165-174), whose contents are not light nodes and
    /// are not modelled. No shipped map lets the 5x5 window get there: the player bounds keep it
    /// inside the grid.
    /// </remarks>
    private MapLightNode? Bucket(int index) =>
        (uint)index < (uint)_cells.Length ? _cells[index]
            : _outside is { } outside && outside.TryGetValue(index, out var node) ? node : null;

    private void SetBucket(int index, MapLightNode? node)
    {
        if ((uint)index < (uint)_cells.Length)
            _cells[index] = node;
        else
            (_outside ??= new Dictionary<int, MapLightNode?>())[index] = node;
    }

    /// <summary>
    /// gAllocLightGrid (func_800496D0, gAllocLightGrid.c:46-59): stores the dimensions, allocates
    /// width * height buckets and zeroes every slot. The only caller is the GRDB map loader
    /// func_80063DC8, which passes the header words +0x04/+0x08 each minus one
    /// (asm/us/main.s 0x80063FB8-0x80063FC8), so the scene allocates with
    /// MapHeader.Width - 1 / MapHeader.Height - 1.
    /// </summary>
    public void Allocate(int width, int height)
    {
        Width = width;
        Height = height;
        _cells = new MapLightNode?[width * height];
        for (int i = _cells.Length - 1; i >= 0; i--)
            _cells[i] = null;
        _outside = null;
    }

    /// <summary>
    /// gFindTexDescriptorIndex (func_8005A654, gFindTexDescriptorIndex.c:36-42): linear id lookup
    /// over <see cref="DescriptorTable"/>, first match wins, -1 when absent.
    /// </summary>
    public static int FindTexDescriptorIndex(int id)
    {
        for (int i = 0; i < DescriptorTable.Length; i++)
            if (DescriptorTable[i].Id == id)
                return i;
        return -1;
    }

    private MapLightNode? RentNode()
    {
        if (_pool.Count > 0)
        {
            _liveNodes++;
            return _pool.Pop();
        }
        if (_liveNodes >= PoolCapacity)
            return null;
        _liveNodes++;
        return new MapLightNode();
    }

    private void ReturnNode(MapLightNode node)
    {
        // func_800195D0 returns the block unchanged; the spawn path rewrites every field it
        // reads (gSpawnDynamicLightNode.c:142-169) before the node is linked again.
        _pool.Push(node);
        _liveNodes--;
    }

    /// <summary>
    /// The kind-0x5D spawn chain fed by the retained <see cref="LightRequest"/>:
    /// gSpawnLightForEffect (func_80040734) -> gSpawnDynamicLightEffect (func_8005A6A4,
    /// gSpawnDynamicLightEffect.c:48-64) -> gSpawnDynamicLightNode (func_80049C38,
    /// gSpawnDynamicLightNode.c:108-186). Returns the new grid node, or null when a gate rejects
    /// the request (both extents below 0x40, no grid, unknown descriptor id, pool exhausted after
    /// one reap retry).
    /// </summary>
    /// <remarks>
    /// The negative-angle func_80019668 draws of gSpawnDynamicLightNode.c:170-181 stay excluded
    /// (todo 323): the raw request angle words are kept, so the shared mission PRNG stream is
    /// untouched. The surface query collapses without a port of gQuerySurfaceHeight: the request
    /// surface mode is always -1 (gSpawnLightForEffect.c, request.unk22 = -1), which maps to call
    /// argument -3 (gSpawnDynamicLightNode.c:156-167) and gQuerySurfaceHeight rejects mode -3
    /// outright, returning 0 (gQuerySurfaceHeight.c:118-120,232-233).
    /// </remarks>
    public MapLightNode? SpawnFromRequest(LightRequest request, (int X, int Y, int Z) position)
    {
        // gSpawnDynamicLightEffect.c:54-56: resolve the descriptor id, complement the slot.
        int index = FindTexDescriptorIndex(request.PoolId);
        if (index < 0)
            return null;
        int slot = ~index;
        // gSpawnDynamicLightEffect.c:57: length = rate * scale (the request scale word, s16).
        int length = DescriptorTable[index].Rate * unchecked((short)request.Scale);

        // gSpawnDynamicLightNode.c:108-112: both size words must reach 0x40 (s16 reads).
        short width16 = unchecked((short)request.Width);
        short depth16 = unchecked((short)request.Depth);
        if (width16 < 0x40 && depth16 < 0x40)
            return null;
        // :113-115: the grid must be allocated.
        if (!Allocated)
            return null;
        // :134-141: pool allocation with one reap-and-retry on exhaustion.
        MapLightNode? node = RentNode();
        if (node is null)
        {
            ReapExpired();
            node = RentNode();
            if (node is null)
                return null;
        }
        // :116-117,142: key = the slot byte (s8); negative here, so the D_8009F778 id-list scan
        // of :118-133 never runs and the marker stays the complemented index.
        node.SlotMarker = unchecked((short)slot);
        if (slot < 0)
        {
            node.SpawnStamp = FrameTime;                 // :143-144
            node.ScaleWord = unchecked((ushort)request.Scale); // :145 (u16 read of the s16 scale)
        }
        node.Red = request.Red;                          // :147-149
        node.Green = request.Green;
        node.Blue = request.Blue;
        node.Flags = (byte)request.Kind;                 // :150
        // :151-154: a non-negative length is offset by the frame stamp.
        node.Key = length >= 0 ? length + FrameTime : length;
        // :155-168: the surface mode selects a gQuerySurfaceHeight rank. Mode -3 is rejected
        // outright and any rank outside -2..2 falls through to the failure return, both 0
        // (gQuerySurfaceHeight.c:118-120,223-233); the kind-0x5D request always carries surface
        // -1 (gSpawnLightForEffect.c, request.unk22 = -1), which maps to call argument -3.
        int surface = request.Surface;
        int surfaceHeight;
        if (surface == -3)
        {
            surfaceHeight = 0;                           // :157 guard skips the query
        }
        else
        {
            int callArg = surface == 0 ? -1 : surface == 1 ? -2 : surface - 2; // :158-166
            if (callArg is < -2 or > 2)
                surfaceHeight = 0;                       // mode -3 reject / default fail -> 0
            else
                throw new NotSupportedException(
                    $"gQuerySurfaceHeight rank {callArg} needs the unported tile sampler");
        }
        node.Cell = -1;                                  // :169
        // :170-181: negative angle words would draw func_80019668; excluded, raw words kept.
        short angle = unchecked((short)request.Angle);
        short unk1E = unchecked((short)request.Unk1E);
        short unk20 = 0;                                 // gSpawnLightForEffect sets request.unk20 = 0
        // :182-185: x/z are the deliberate swapped order; y = surface + (height << 4).
        UpdateNode(node, position.X, position.Z,
            surfaceHeight + (unchecked((short)request.Height) << 4),
            width16 << 4, depth16 << 4, angle, unk1E, unk20);
        return node;
    }

    /// <summary>
    /// gUpdateDynamicLightNode (func_80049980, gUpdateDynamicLightNode.c:93-176): re-buckets the
    /// node into cell (z &gt;&gt; 17) + Width * (x &gt;&gt; 17) (:104-133), stores the depth key
    /// (:135-136), writes the five corner points (:138-172, flat record when flag bit 2 is set,
    /// else the rotated diamond through gBuildRotationMatrix + func_8001AF84) and the 4x4 subcell
    /// mask (:175).
    /// </summary>
    public void UpdateNode(MapLightNode node, int x, int z, int y, int width, int depth,
        int angle, int arg7, int arg8)
    {
        int index = (z >> 17) + Width * (x >> 17);       // :104
        if (index != node.Cell)                          // :105
        {
            if (node.Cell >= 0)                          // :106-118: unlink from the old bucket
            {
                MapLightNode? curr = Bucket(node.Cell);
                if (curr == node)
                {
                    SetBucket(node.Cell, node.Next);
                }
                else
                {
                    while (curr is not null)
                    {
                        if (curr.Next == node)
                        {
                            curr.Next = node.Next;
                            break;
                        }
                        curr = curr.Next;
                    }
                }
            }

            node.Cell = unchecked((short)index);         // :119
            if (node.Key >= 0 || Bucket(index) is null)  // :120-123: head insert
            {
                node.Next = Bucket(index);
                SetBucket(index, node);
            }
            else                                         // :124-132: tail append
            {
                MapLightNode curr = Bucket(index)!;
                while (curr.Next is not null)
                    curr = curr.Next;
                curr.Next = node;
                node.Next = null;
            }
        }

        int diff = depth - width;                        // :135-136
        node.Depth = depth - ((diff >> 31) & diff);

        if ((node.Flags & 4) != 0)                       // :138-152: flat record
        {
            node.Points[0] = unchecked((short)((x & 0x1FFFF) >> 4));
            node.Points[2] = unchecked((short)((z & 0x1FFFF) >> 4));
            node.Points[1] = unchecked((short)(y >> 4));
            node.Points[4] = unchecked((short)(width >> 4));
            node.Points[5] = unchecked((short)(depth >> 4));
            if (angle != 0)
            {
                node.Points[6] = unchecked((short)angle);
                node.Flags |= 8;
            }
            else
            {
                node.Flags &= unchecked((byte)~8);
            }
        }
        else                                             // :153-172: rotated diamond
        {
            var matrix = new int[12];
            matrix[10] = y;                              // :153-155 (values[9..11] pre-set)
            matrix[9] = x & 0x1FFFF;
            matrix[11] = z & 0x1FFFF;
            MechWalker.RotationMatrix(angle, arg7, arg8, matrix); // :154 gBuildRotationMatrix
            int w32 = (width / 2) >> 4;                  // :156-163
            int d32 = (depth / 2) >> 4;
            var points = new short[20];
            points[2 + 4] = unchecked((short)w32);       // points[1].z
            points[2 + 8] = unchecked((short)w32);       // points[2].z
            points[2 + 16] = unchecked((short)-w32);     // points[4].z
            points[2 + 12] = unchecked((short)-w32);     // points[3].z
            points[0 + 8] = unchecked((short)d32);       // points[2].x
            points[0 + 12] = unchecked((short)d32);      // points[3].x
            points[0 + 16] = unchecked((short)-d32);     // points[4].x
            points[0 + 4] = unchecked((short)-d32);      // points[1].x
            // points[0] and every y stay 0 (:164-171).
            TransformS16Points(matrix, points, node.Points, 5); // :172 func_8001AF84
        }

        node.SubcellMask = BuildSubcellMask(z, x, z - width / 2, z + width / 2,
            x - depth / 2, x + depth / 2);               // :175
    }

    /// <summary>
    /// func_8001AF84, gTransformS16PointArray (gTransformS16PointArray.c:48-95): shifts all twelve
    /// matrix words right by 4, then per point stores
    /// ((x * m0 + y * m3 + z * m6) &gt;&gt; 12) + tx and its y/z siblings as s16.
    /// </summary>
    private static void TransformS16Points(int[] matrix, short[] source, short[] destination, int count)
    {
        if (count <= 0)
            return;
        int m0 = matrix[0] >> 4, m1 = matrix[1] >> 4, m2 = matrix[2] >> 4;
        int m3 = matrix[3] >> 4, m4 = matrix[4] >> 4, m5 = matrix[5] >> 4;
        int m6 = matrix[6] >> 4, m7 = matrix[7] >> 4, m8 = matrix[8] >> 4;
        int tx = matrix[9] >> 4, ty = matrix[10] >> 4, tz = matrix[11] >> 4;
        for (int i = 0; i < count; i++)
        {
            int x = source[i * 4], y = source[i * 4 + 1], z = source[i * 4 + 2];
            destination[i * 4] = unchecked((short)(((x * m0 + y * m3 + z * m6) >> 12) + tx));
            destination[i * 4 + 1] = unchecked((short)(((x * m1 + y * m4 + z * m7) >> 12) + ty));
            destination[i * 4 + 2] = unchecked((short)(((x * m2 + y * m5 + z * m8) >> 12) + tz));
        }
    }

    /// <summary>
    /// gBuildSubcellMask (func_80083764, gBuildSubcellMask.c:40-69): quantises each edge to a
    /// subcell of the cell containing (x, y) — (edge &gt;&gt; 15) &amp; 3 inside the cell, clamped to
    /// 0/3 outside — and sets bit 0x8000 &gt;&gt; (row * 4 + col) for every covered subcell.
    /// </summary>
    public static ushort BuildSubcellMask(int x, int y, int left, int right, int top, int bottom)
    {
        if ((left >> 17) != (x >> 17))                   // :45-48
            left = 0;
        else
            left = (left >> 15) & 3;
        if ((right >> 17) != (x >> 17))                  // :49-52
            right = 3;
        else
            right = (right >> 15) & 3;
        if ((top >> 17) != (y >> 17))                    // :53-56
            top = 0;
        else
            top = (top >> 15) & 3;
        if ((bottom >> 17) != (y >> 17))                 // :57-60
            bottom = 3;
        else
            bottom = (bottom >> 15) & 3;
        int i = left + top * 4;                          // :61
        int mask = 0;
        do                                               // :63-68
        {
            if ((i & 3) >= left && (i & 3) <= right &&
                (i >> 2) >= top && (i >> 2) <= bottom)
                mask |= 0x8000 >> i;
            i++;
        } while (i < 16);
        return unchecked((ushort)mask);
    }

    /// <summary>
    /// gFreeLightGridNode (func_800498F0, gFreeLightGridNode.c:38-59): unlinks the node from its
    /// cell bucket (head replacement or predecessor search) when the cell is non-negative, then
    /// always returns it to the D_8009F784 pool. This is the message-10 release of
    /// gHandleLightObjectMsg.c:77-83.
    /// </summary>
    public void FreeNode(MapLightNode node)
    {
        if (node.Cell >= 0)
        {
            MapLightNode? curr = Bucket(node.Cell);
            if (curr == node)
            {
                SetBucket(node.Cell, node.Next);
            }
            else
            {
                while (curr is not null)
                {
                    if (curr.Next == node)
                    {
                        curr.Next = node.Next;
                        break;
                    }
                    curr = curr.Next;
                }
            }
        }
        ReturnNode(node);
    }

    /// <summary>
    /// gReapExpiredLightNodes (func_800497A8, gReapExpiredLightNodes.c:40-79): walks the buckets
    /// from last to first, and along each bucket while the key is non-negative and flag 0x40 is
    /// clear, unlinks every node whose key is at or below the frame stamp and returns it to the
    /// pool. Only the allocated buckets are walked. Retail calls it from the gSpawnDynamicLightNode pool retry
    /// (gSpawnDynamicLightNode.c:136), from gDrawCellWindowObjects (gDrawCellWindowObjects.c:71-74,
    /// <see cref="MapCellNodeDraw.DrawCellWindowObjects"/>) and from a periodic sweep.
    /// </summary>
    public void ReapExpired()
    {
        if (!Allocated)
            return;
        for (int i = Width * Height - 1; i >= 0; i--)     // :49
        {
            MapLightNode? node = _cells[i];
            while (node is not null && node.Key >= 0 && (node.Flags & 0x40) == 0) // :51
            {
                if (node.Key <= FrameTime)                // :52
                {
                    MapLightNode head = _cells[i]!;
                    MapLightNode prev = head;
                    if (node == head)                     // :53-59: head unlink
                    {
                        node = node.Next;
                        _cells[i] = node;
                        ReturnNode(head);
                        continue;
                    }
                    if (prev.Next != node)                // :60-64: predecessor search
                    {
                        do
                        {
                            prev = prev.Next!;
                        } while (prev.Next != node);
                    }
                    head = node;                          // :65-69: predecessor unlink
                    node = prev;
                    prev.Next = head.Next;
                    ReturnNode(head);
                }
                node = node.Next;                         // :70
            }
        }
    }
}
