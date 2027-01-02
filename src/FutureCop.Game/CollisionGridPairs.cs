namespace FutureCop.Game;

/// <summary>
/// One record of a collision cell list: <c>struct Node { Object *object; Node *next; }</c> of
/// gProcessCellCollisionPairs.c:5-6 (the same layout gBuildSingleViewObjectGrid.c:8-9 inserts).
/// The producers prepend each admitted entity (:153-160), so a cell list runs newest first.
/// </summary>
public sealed class CollisionGridNode
{
    public CollisionGridNode(LiveEntity obj, CollisionGridNode? next)
    {
        ArgumentNullException.ThrowIfNull(obj);
        Object = obj;
        Next = next;
    }

    /// <summary>The entity of the record (Node.object).</summary>
    public LiveEntity Object { get; }

    /// <summary>The next record of the cell list (Node.next), null at the tail.</summary>
    public CollisionGridNode? Next { get; }
}

/// <summary>
/// The func_800620D8 (gTestEntityPairCollision) adapter the traversals dispatch every admitted
/// pair to, with the combined flag word the traversal computed before the message-10 vetoes
/// (gProcessCellCollisionPairs.c:48-52, gProcessAdjacentCellCollisionPairs.c:53-57). The world
/// travels with the call, as every ported message dispatch takes it explicitly.
/// </summary>
public delegate void CollisionPairTest(EntityWorld world, LiveEntity a, LiveEntity b, uint combinedFlags);

/// <summary>
/// The collision grid of the region pass: the clip rectangle D_800A2970, the cell map D_8009F820
/// (one byte per cell, 0 = empty, else the 1-based index into the node array) and the node array
/// D_800A2990. The per-entry grid step of gBuildSingleViewObjectGrid (func_80062C3C,
/// gBuildSingleViewObjectGrid.c:99-160) and gBuildDualViewObjectListsAndGrid (func_80062874,
/// gBuildDualViewObjectListsAndGrid.c:128-290) fills it; <see cref="CollisionGridPairs"/> walks
/// the lists it builds.
/// </summary>
/// <remarks>
/// Axis naming: the producer C reads the ground words as z = obj+0x5C and x = obj+0x64 - the
/// opposite of the Coord record of 800620D8.c:4, which <see cref="CollisionCoord"/> follows
/// (X = obj+0x5C, Z = obj+0x64). The grid step below keeps the C lines with the word offsets
/// named, so the cell column comes from the +0x64 word and the row from the +0x5C word.
/// The view-anchor clamp and the 5x5 coverage-block test that compute an entity's coverage hit
/// (gBuildSingleViewObjectGrid.c:101-134, gBuildDualViewObjectListsAndGrid.c:131-256) stay with
/// the view gather that owns the anchors and coverage cells; this grid takes that result as the
/// coverage argument, exactly where the C grid step consumes it (:137-143, dual :258).
/// The draw-list appends of the same gathers (D_8009F818/D_8009F81C) feed the region draw pass
/// and are not part of this collision grid.
/// </remarks>
public sealed class CollisionCellGrid
{
    private readonly byte[] _cellMap;                                   // D_8009F820
    private readonly List<CollisionGridNode> _nodes = new() { null! }; // D_800A2990; index 0 is the empty sentinel (n starts at 1)

    public CollisionCellGrid(int x, int z, int width, int height)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        X = x;
        Z = z;
        Width = width;
        Height = height;
        _cellMap = new byte[width * height];
    }

    /// <summary>D_800A2970.x (bx): the column origin subtracted from the +0x64 word.</summary>
    public int X { get; }

    /// <summary>D_800A2970.z (bz): the row origin subtracted from the +0x5C word.</summary>
    public int Z { get; }

    /// <summary>D_800A2970.w: the column bound of the grid step.</summary>
    public int Width { get; }

    /// <summary>D_800A2970.h: the row bound of the grid step.</summary>
    public int Height { get; }

    /// <summary>D_8009F814: the node counter (n starts at 1, so the count excludes the sentinel).</summary>
    public int NodeCount => _nodes.Count - 1;

    /// <summary>
    /// The per-entry path of gBuildSingleViewObjectGrid (func_80062C3C) in C order:
    /// the +0x08 id gate (:99), the flag-4 skip (:136), the hit-or-0x100 admission (:137-143),
    /// the clip-rect bounds (:144-146) and the head-prepend insert (:150-160).
    /// </summary>
    /// <param name="entity">The D_800A8F90 entry, with its +0x08 id, +0x24 flags and +0x5C/+0x64 words.</param>
    /// <param name="coverageHit">The coverage result the gather computed for this entry (:116-134).</param>
    /// <returns>True when the entity entered the grid.</returns>
    public bool InsertSingleView(LiveEntity entity, bool coverageHit) => Insert(entity, coverageHit);

    /// <summary>
    /// The per-entry path of gBuildDualViewObjectListsAndGrid (func_80062874): the same gates,
    /// with the admission taking either view's coverage hit (:258) and the insert of :270-290.
    /// </summary>
    /// <param name="coverageHit1">The view-0 coverage result (:131-199).</param>
    /// <param name="coverageHit2">The view-1 coverage result (:200-256).</param>
    /// <returns>True when the entity entered the grid.</returns>
    public bool InsertDualView(LiveEntity entity, bool coverageHit1, bool coverageHit2) =>
        Insert(entity, coverageHit1 || coverageHit2);

    private bool Insert(LiveEntity entity, bool coverageHit)
    {
        ArgumentNullException.ThrowIfNull(entity);
        // Port assumption: retail objects always carry the +0x5C/+0x64 words; the port's null
        // PairCoord marks an entity that takes no part in pair collisions, so it cannot be placed.
        return entity.PairCoord is { } coord && Insert(entity, coord, coverageHit);
    }

    /// <summary>
    /// The grid step for an entry whose obj+0x5C words the caller resolved: the player entities keep
    /// theirs on the walker body, not on <see cref="LiveEntity.PairCoord"/>.
    /// </summary>
    internal bool Insert(LiveEntity entity, in CollisionCoord coord, bool coverageHit)
    {
        if (entity.RuntimeId <= 0) return false;                        // :99 (dual :128)
        if ((entity.Flags & 4) != 0) return false;                     // :136 (dual :257)
        if (!coverageHit && (entity.Flags & 0x100) == 0) return false; // :137-143 (dual :258)
        int col = (coord.Z >> 15) - X;         // :138,140  C: col = (x >> 15) - bx, x = obj+0x64
        if (col < 0 || col >= Width) return false;                      // :144 (dual :263)
        int row = (coord.X >> 15) - Z;         // :145      C: row = (z >> 15) - bz, z = obj+0x5C
        if (row < 0 || row >= Height) return false;                     // :146 (dual :269)
        int index = col + row * Width;         // :150 (dual :270)
        int old = _cellMap[index];             // :152 (dual :272)
        _cellMap[index] = (byte)_nodes.Count;  // :153 (dual :273) *p = n
        // :154-160 (dual :276-290): node n takes the entity and the previous head.
        _nodes.Add(new CollisionGridNode(entity, old == 0 ? null : _nodes[old]));
        return true;
    }

    /// <summary>
    /// The list head of one cell: the D_8009F820 byte as an index into the node array, null when
    /// the cell is empty (the byte-0 skip of gSweepCollisionGridPairs.c:24-27).
    /// </summary>
    public CollisionGridNode? CellHead(int column, int row)
    {
        if ((uint)column >= (uint)Width) throw new ArgumentOutOfRangeException(nameof(column));
        if ((uint)row >= (uint)Height) throw new ArgumentOutOfRangeException(nameof(row));
        int head = _cellMap[column + row * Width];
        return head == 0 ? null : _nodes[head];
    }
}

/// <summary>
/// The collision-list traversals of the region pass - func_800623FC (gProcessCellCollisionPairs,
/// gProcessCellCollisionPairs.c:34-59) and func_80062504 (gProcessAdjacentCellCollisionPairs,
/// gProcessAdjacentCellCollisionPairs.c:38-64) - taking the cell node lists directly, plus the
/// production func_800620D8 adapter that reuses <see cref="EntityPairCollision"/> for the narrow
/// phase. List order, the combined-flag test, the message-10 veto order and the duplicate
/// suppression are exactly the C's; the producer admission gates (id, flag 4, hit-or-0x100) stay
/// in <see cref="CollisionCellGrid"/>, where retail keeps them.
/// </summary>
public static class CollisionGridPairs
{
    /// <summary>
    /// The combined-flag mask both traversals test before any callback
    /// (gProcessCellCollisionPairs.c:49, gProcessAdjacentCellCollisionPairs.c:54).
    /// </summary>
    public const uint PairFlagMask = 0x2200;

    /// <summary>
    /// func_800623FC (gProcessCellCollisionPairs.c:34-59): each unordered pair of the nonempty
    /// cell list once, in list order. The combined word is computed before the vetoes (:48); an
    /// obj+0x24 0x800000 owner must approve through its message 10, the left object first (:50),
    /// and the right object's flags are re-read after the left callback (:51).
    /// </summary>
    public static void ProcessCellCollisionPairs(CollisionGridNode list, EntityWorld world, CollisionPairTest pairTest)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(pairTest);
        CollisionGridNode? node = list;
        do
        {
            var a = node.Object;                 // :40
            node = node.Next;                    // :41
            uint flags = a.Flags;                // :42
            CollisionGridNode? other = node;     // :43-44
            while (other is not null)
            {
                var b = other.Object;            // :46
                other = other.Next;              // :47
                uint combined = flags | b.Flags; // :48
                if ((combined & PairFlagMask) != 0)                                       // :49
                {
                    if ((flags & LiveEntity.PairGateFlag) == 0 || a.HandleMessage(10, world, b) != 0) // :50
                    {
                        if ((b.Flags & LiveEntity.PairGateFlag) == 0 || b.HandleMessage(10, world, a) != 0) // :51
                        {
                            pairTest(world, a, b, combined);                              // :52
                        }
                    }
                }
            }
        } while (node is not null);              // :58
    }

    /// <summary>
    /// func_80062504 (gProcessAdjacentCellCollisionPairs.c:38-64): the full first x second
    /// product in list order, resetting the second-list cursor for each first-list object (:62),
    /// with the same mask (:54) and approval rules (:55-56) as the same-cell traversal.
    /// </summary>
    public static void ProcessAdjacentCellCollisionPairs(CollisionGridNode first, CollisionGridNode second,
        EntityWorld world, CollisionPairTest pairTest)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(pairTest);
        CollisionGridNode? outer = first;
        do
        {
            var a = outer.Object;                // :47
            outer = outer.Next;                  // :48
            uint aflags = a.Flags;               // :49
            CollisionGridNode? cur = second;     // :45, :62
            do
            {
                var b = cur.Object;              // :51
                cur = cur.Next;                  // :52
                uint combined = aflags | b.Flags; // :53
                if ((combined & PairFlagMask) != 0)                                       // :54
                {
                    if ((aflags & LiveEntity.PairGateFlag) == 0 || a.HandleMessage(10, world, b) != 0) // :55
                    {
                        if ((b.Flags & LiveEntity.PairGateFlag) == 0 || b.HandleMessage(10, world, a) != 0) // :56
                        {
                            pairTest(world, a, b, combined);                              // :57
                        }
                    }
                }
            } while (cur is not null);           // :61
        } while (outer is not null);             // :63
    }

    /// <summary>
    /// func_80062614 (gSweepCollisionGridPairs.c:47-122): every nonempty cell in row order pairs its
    /// own list, then the right, below and below-right neighbours and last the below-left one. The
    /// first column has no below-left, the last column neither right nor below-right, and the last row
    /// only the right neighbour.
    /// </summary>
    public static void SweepCollisionGridPairs(CollisionCellGrid grid, EntityWorld world, CollisionPairTest pairTest)
    {
        ArgumentNullException.ThrowIfNull(grid);
        for (int row = 0; row < grid.Height; row++)
        {
            bool below = row + 1 < grid.Height;
            for (int column = 0; column < grid.Width; column++)
            {
                if (grid.CellHead(column, row) is not { } node) continue;
                bool right = column + 1 < grid.Width;
                ProcessCellCollisionPairs(node, world, pairTest);
                if (right) Adjacent(node, column + 1, row);              // :76, :89, :116
                if (!below) continue;
                Adjacent(node, column, row + 1);                         // :77, :90, :102
                if (right) Adjacent(node, column + 1, row + 1);          // :78, :91
                if (column > 0) Adjacent(node, column - 1, row + 1);     // :92, :103
            }
        }

        void Adjacent(CollisionGridNode node, int column, int row)
        {
            if (grid.CellHead(column, row) is { } other)
                ProcessAdjacentCellCollisionPairs(node, other, world, pairTest);
        }
    }

    /// <summary>
    /// func_800620D8 (gTestEntityPairCollision.c:35-108) after its :76-90 candidate append, which
    /// <see cref="PlayerCollisionCandidates"/> runs right before this call: the narrow phase and the
    /// message-11 exchange (:91-100), or else the closest-partner words (:101-105).
    /// </summary>
    /// <remarks>
    /// The callbacks take the partner as the hit record, which is what retail passes. Their fourth
    /// argument, the part mask (with its halves swapped for <paramref name="b"/>), is not forwarded: no
    /// message-11 handler of gGetEntityHandlerForType reads it. It reaches <paramref name="trace"/> only.
    /// </remarks>
    /// <param name="ca">obj+0x28 of <paramref name="a"/> as the gather resolved it.</param>
    /// <param name="cb">obj+0x28 of <paramref name="b"/> as the gather resolved it.</param>
    /// <param name="trace">Test observation, invoked with (receiver, partner, mask) right before each callback.</param>
    public static void TestEntityPairCollision(EntityWorld world, LiveEntity a, LiveEntity b,
        in CollisionCoord ca, in CollisionCoord cb, uint combinedFlags,
        Action<LiveEntity, LiveEntity, uint>? trace = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (EntityPairCollision.Separation(ca, cb) is not { } distance) return;   // :45-73
        if ((combinedFlags & 0x200) != 0 && distance < 0)                         // :75, :91
        {
            distance = 0;                                                         // :93
            uint hit = EntityPairCollision.ReachesPartTest(ca, cb) ? EntityPairCollision.PartHitMask(ca, cb) : 0; // :94-95
            if (hit != 0)
            {
                trace?.Invoke(a, b, hit);
                a.HandleMessage(11, world, b);                                    // :99
                trace?.Invoke(b, a, (hit << 16) | (hit >> 16));
                b.HandleMessage(11, world, a);                                    // :100
                return;
            }
        }
        short near = unchecked((short)(distance >> 8));                           // :102
        if (near < a.Distance90 && (b.Flags & ClosestFlag) != 0) (a.Distance90, a.Closest88) = (near, b); // :103
        if (near < b.Distance90 && (a.Flags & ClosestFlag) != 0) (b.Distance90, b.Closest88) = (near, a); // :104
    }

    /// <summary>obj+0x24 bit of an entity its neighbours keep as their closest partner (:103-104).</summary>
    public const uint ClosestFlag = 0x2000;

    /// <summary>
    /// The pair test over the entities' own <see cref="LiveEntity.PairCoord"/>, for a caller without a
    /// gather. The frame sweep passes the gathered coordinates instead.
    /// </summary>
    public static void TestEntityPairCollision(EntityWorld world, LiveEntity a, LiveEntity b, uint combinedFlags)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.PairCoord is not { } ca || b.PairCoord is not { } cb) return;
        TestEntityPairCollision(world, a, b, ca, cb, combinedFlags);
    }

    /// <summary>
    /// gDispatchEntityMsg0D (func_8004EC74): message 13 to every list entry that has a closest partner,
    /// then the reset of obj+0x88 and obj+0x90. It runs at the end of the frame, after the pair sweep.
    /// </summary>
    public static void DispatchClosestMessages(EntityWorld world, IReadOnlyList<CollisionListEntry> list)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(list);
        foreach (var (entity, _) in list)
        {
            if (entity.RuntimeId <= 0 || entity.Closest88 is null) continue;      // :48
            entity.HandleMessage(13, world, null);                                // :49
            entity.Closest88 = null;                                              // :50
            entity.Distance90 = LiveEntity.NoClosestDistance;                     // :51
        }
    }
}
