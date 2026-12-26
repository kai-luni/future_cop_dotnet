using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// One entry of D_800A8F90 as the region gather reads it: the entity and its instance coord
/// (obj+0x28: the +0x5C/+0x60/+0x64 centre, the +0x68 radius and the +0x6C/+0x6E bounds).
/// </summary>
public readonly record struct CollisionListEntry(LiveEntity Entity, CollisionCoord Coord);

/// <summary>
/// The per-view inputs func_80066C9C (gUpdateCameraAnchor) leaves for the region gather: the ground
/// anchor pair D_800A3190[view], the window origin bytes D_8009F834[view * 2] and the 25 cell words
/// of the view's coverage block (D_800AB3B8, D_800AB548 for view 1; row = x, column = z).
/// </summary>
public readonly record struct CollisionView(CameraGroundAnchorPair Anchor, IReadOnlyList<int> CellMasks)
{
    /// <summary>
    /// The coverage test of one view (gBuildSingleViewObjectGrid.c:100-134, view 0 and view 1 of
    /// gBuildDualViewObjectListsAndGrid.c:131-256): the point of the entity's disc nearest the anchor
    /// selects a cell of the 5x5 block and that cell's sub-cell bit.
    /// </summary>
    /// <param name="cellWord">The cell word, 0 outside the block; view 1 appends on it alone (:229-252).</param>
    internal bool Covers(in CollisionCoord coord, out int cellWord)
    {
        unchecked
        {
            int radius = coord.Radius;
            int px = Nearest(coord.Z, Anchor.First, radius);   // o->x = obj+0x64 against pair word 0
            int pz = Nearest(coord.X, Anchor.Second, radius);  // o->z = obj+0x5C against pair word 1
            cellWord = 0;
            int row = (pz >> 17) - Anchor.OriginByteX;         // D_8009F835 / D_8009F837
            if ((uint)row >= 5) return false;
            int column = (px >> 17) - Anchor.OriginByteZ;      // D_8009F834 / D_8009F836
            if ((uint)column >= 5) return false;
            cellWord = CellMasks[row * 5 + column];
            int bit = ((pz >> 13) & 12) + ((px >> 15) & 3);
            return (cellWord & (1 << (15 - bit))) != 0;
        }
    }

    private static int Nearest(int value, int anchor, int radius)
    {
        unchecked
        {
            int d = value - anchor;
            int sign = d >> 31;
            if (((sign + d) ^ sign) <= radius) return anchor;
            return d > 0 ? value - radius : value + radius;
        }
    }
}

/// <summary>
/// The clip rectangle inputs of func_80062FB4: the session word gGameSession+0x5C, gPlayerCount
/// (D_8009FA0C), the cell limits func_80063DC8 stores in D_800A2970[4]/[5] and the border word +0x18 of
/// the GRDB header.
/// </summary>
public readonly record struct CollisionGridSession(int Mode, int PlayerCount, int CellLimitX, int CellLimitZ, int Border);

/// <summary>
/// D_800A8DC0: the two per-player buckets of nearby actors that func_8005220C consumes, with their
/// per-frame producer func_80062FB4 (gUpdateViewCollisionGrid).
/// </summary>
/// <remarks>
/// <para>
/// The producer clears both count bytes, gathers D_800A8F90 into the cell grid
/// (func_80062C3C / func_80062874) and sweeps it (func_80062614 -> func_800623FC / func_80062504 ->
/// func_800620D8), dispatching each admitted pair to the whole of func_800620D8 as the C
/// sequences it: the :76-90 candidate append (<see cref="RecordPair"/>) first, then the :91-105
/// narrow phase with the message-11 exchange or the closest-partner update
/// (<see cref="CollisionGridPairs.TestEntityPairCollision(EntityWorld, LiveEntity, LiveEntity, in CollisionCoord, in CollisionCoord, uint, Action{LiveEntity, LiveEntity, uint}?)"/>).
/// Both halves read the coordinate the gather resolved, the players' included. The projectile
/// contacts never enter the port's D_800A8F90 build, so the scene's shot walks never deliver the
/// same pair twice. The message-10 vetoes run where the C runs them; the handlers answer an
/// entity payload without side effects.
/// </para>
/// <para>
/// List order: a cell list is the reverse of the entity table. A player's own table position cannot
/// change its bucket: inside one cell the partners newer and older than the player are visited in
/// the cell order with the player skipped, and against a neighbour cell the whole partner list is
/// walked in its own order. Only the relative order of the partners matters.
/// </para>
/// </remarks>
public sealed class PlayerCollisionCandidates
{
    /// <summary>Entries per bucket (struct Bucket, gTestEntityPairCollision.c:8).</summary>
    public const int Capacity = 8;

    /// <summary>The flag pair of :76: the player's 0x40000000 and the partner's 0x40.</summary>
    public const uint AppendFlags = 0x40000040;

    /// <summary>The 3D distance less both radii below which :76 records a pair.</summary>
    public const int AppendDistance = 0x1800;

    /// <summary>The draw-list bound of the gathers (gBuildSingleViewObjectGrid.c:128).</summary>
    private const int ViewListCapacity = 256;

    private readonly Bucket[] _buckets = { new(), new() };
    private IReadOnlyList<CollisionListEntry> _list = Array.Empty<CollisionListEntry>();

    /// <summary>Test observation of the sweep's message-11 callbacks: (receiver, partner, part mask).</summary>
    internal Action<LiveEntity, LiveEntity, uint>? HitTrace { get; set; }

    /// <summary>func_80026D1C -&gt; gDispatchEntityMsg0D over the list of the last <see cref="Update"/>.</summary>
    public void DispatchClosestMessages(EntityWorld world)
    {
        CollisionGridPairs.DispatchClosestMessages(world, _list);
        _list = Array.Empty<CollisionListEntry>();
    }

    /// <summary>struct Entry: the partner's +0x08 id at the append and the partner.</summary>
    public readonly record struct Entry(int Id, LiveEntity? Target);

    /// <summary>One 0x44-byte bucket: the u8 count, which keeps counting past eight, and eight entries.</summary>
    public sealed class Bucket
    {
        private readonly Entry[] _entries = new Entry[Capacity];

        /// <summary>The count byte. The consumer clamps it to eight.</summary>
        public byte Count { get; internal set; }

        public IReadOnlyList<Entry> Entries => _entries;

        internal void Append(int id, LiveEntity target)
        {
            int index = Count & 7;                       // :80-82
            Count = unchecked((byte)(Count + 1));        // :81, :86
            _entries[index] = new Entry(id, target);     // :87-89
        }
    }

    /// <summary>gPlayerCollisionCandidates[playerIndex].</summary>
    public Bucket this[int playerIndex] => _buckets[playerIndex];

    /// <summary>
    /// func_80062FB4 (gUpdateViewCollisionGrid.c:51-92): the clip rectangle, the gather of
    /// <paramref name="list"/> (D_800A8F90 in table order), the bucket clear and the sweep.
    /// Returns the filled grid.
    /// </summary>
    public CollisionCellGrid Update(EntityWorld world, IReadOnlyList<CollisionListEntry> list,
        in CollisionGridSession session, in CollisionView view0, in CollisionView view1)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(list);
        _list = list;
        var grid = ClipGrid(session, view0.Anchor, view1.Anchor);
        bool dual = session.PlayerCount != 1;            // :85-86
        int count0 = 0, count1 = 0;                      // :56-57
        var coords = new Dictionary<LiveEntity, CollisionCoord>(list.Count, ReferenceEqualityComparer.Instance);
        foreach (var entry in list)
        {
            var entity = entry.Entity;
            if (entity.RuntimeId <= 0) continue;
            var coord = entry.Coord;
            bool hit0 = view0.Covers(coord, out _);
            // A full draw list drops the entity from the collision grid as well (`continue`, :128;
            // dual :179 and :244).
            if (hit0)
            {
                if (count0 >= ViewListCapacity) continue;
                count0++;
            }
            bool hit1 = false;
            if (dual)
            {
                hit1 = view1.Covers(coord, out int word);
                if (word != 0)
                {
                    if (count1 >= ViewListCapacity) continue;
                    count1++;
                }
            }
            if (grid.Insert(entity, coord, hit0 || hit1)) coords[entity] = coord;
        }

        _buckets[0].Count = 0;                           // :87-90
        _buckets[1].Count = 0;

        // func_800620D8 entire, in the C's order, on the coordinates of the gather.
        void PairTest(EntityWorld w, LiveEntity a, LiveEntity b, uint flags)
        {
            var (ca, cb) = (coords[a], coords[b]);
            RecordPair(a, b, ca, cb, flags);                                              // :76-90
            CollisionGridPairs.TestEntityPairCollision(w, a, b, ca, cb, flags, HitTrace); // :91-105
        }

        CollisionGridPairs.SweepCollisionGridPairs(grid, world, PairTest); // :91
        return grid;
    }

    /// <summary>The rectangle D_800A2970 of :58-81 (x is the z-axis column origin, y the x-axis row origin).</summary>
    private static CollisionCellGrid ClipGrid(in CollisionGridSession session,
        in CameraGroundAnchorPair first, in CameraGroundAnchorPair second)
    {
        if (session.Mode == 1)
        {
            int origin = (session.Border - 1) * 4;
            return new CollisionCellGrid(origin, origin,
                session.CellLimitX - session.Border * 8 + 8, session.CellLimitZ - 16);
        }
        int x = first.OriginByteZ * 4, y = first.OriginByteX * 4;
        if (session.PlayerCount == 1) return new CollisionCellGrid(x, y, 20, 20);
        int x2 = second.OriginByteZ * 4, y2 = second.OriginByteX * 4;
        if (x2 < x) (x, x2) = (x2, x);
        if (y2 < y) (y, y2) = (y2, y);
        return new CollisionCellGrid(x, y, x2 - x + 20, y2 - y + 20);
    }

    /// <summary>
    /// The append of func_800620D8 (gTestEntityPairCollision.c:45-90). The owner is the type-1 side,
    /// a first. A pair without a player that still carries both bits indexes the bucket table through
    /// the +0xAC word of another class in retail; that has no port counterpart and appends nothing.
    /// </summary>
    internal void RecordPair(LiveEntity a, LiveEntity b, in CollisionCoord ca, in CollisionCoord cb, uint flags)
    {
        if ((flags & 0x200) == 0 || (flags & AppendFlags) != AppendFlags) return;   // :75-76
        unchecked
        {
            int dist = CaptureObjective.OctagonalDistance(ca.Z - cb.Z, ca.X - cb.X); // :45-57
            int radius = ca.Radius + cb.Radius;                                      // :58
            if (dist - radius >= 0x4000) return;                                     // :59
            int d = CaptureObjective.OctagonalDistance(dist, ca.Y - cb.Y) - radius;  // :60-72
            if (d >= AppendDistance) return;                                         // :73, :76
        }
        var (owner, other) = a.DispatchType == 1 ? (a, b) : (b, a);                  // :77-78
        if (owner is not PlayerUnit { SlotC1: < 2 } player) return;
        _buckets[player.SlotC1].Append(other.RuntimeId, other);
    }
}

/// <summary>
/// The D_800A8F90 entry of an object the port keeps outside <see cref="EntityWorld"/>: the placed
/// elevators, props and movers of the map-object registry and the Sky Captain's drone. It carries the
/// header words the pair sweep and func_80052098 read, which the owner refreshes, and hands the
/// messages of the sweep to that object's own handler.
/// </summary>
public sealed class CollisionListProxy : LiveEntity
{
    private readonly int _recordId, _dispatchType;

    public CollisionListProxy(object source, int recordId, int dispatchType, short contactDamage)
    {
        ArgumentNullException.ThrowIfNull(source);
        Source = source;
        _recordId = recordId;
        _dispatchType = dispatchType;
        Word1A = contactDamage;                          // gInitEntityBase.c:131
        if (source is not IRegisteredMapObject item || Describe(item) is not { Record: { } record }) return;
        // The rest of the base header a registry object has no field for (gInitEntityBase.c:107-134).
        SeedTeamAndGroup(record);
        DamageScript = record.Scripts.ElementAtOrDefault(0);
        RetireScript = record.Scripts.ElementAtOrDefault(1);
        Flags19 = (byte)Math.Min(record.U8(0x1F), 15);
        SlotIndex = (byte)record.U8(0x20);
        MaxHealth = unchecked((short)record.Health);
        if (source is not MoverObject) Health = MaxHealth;
    }

    /// <summary>The object the entry stands for.</summary>
    public object Source { get; }

    public override int RecordId => _recordId;
    public override int DispatchType => _dispatchType;
    public override (int X, int Z) GroundPosition => Coord is { } c ? (c.X, c.Z) : (0, 0);

    /// <summary>obj+0x1C; a mover keeps the word itself.</summary>
    public override short Health
    {
        get => Source is MoverObject mover ? mover.Health : base.Health;
        set
        {
            if (Source is MoverObject mover) mover.Health = value;
            else base.Health = value;
        }
    }

    /// <summary>True once message 4 retired the object: its id stays 0 until the sweep removes it.</summary>
    public bool IsRetired { get; private set; }

    /// <summary>Copies the live +0x08 id, +0x24 flags and instance coord.</summary>
    public void Refresh(int id, uint flags, CollisionCoord? coord)
    {
        RuntimeId = IsRetired ? 0 : id;
        Flags = flags;
        Coord = coord;
    }

    /// <summary>
    /// The coord and flag words of a registry object, or null for one that is not a pair partner of
    /// this port (the mounted carriers are entities of <see cref="EntityWorld"/>).
    /// </summary>
    public static (EntityRecord Record, uint Flags, CollisionCoord Coord)? Describe(IRegisteredMapObject entry) =>
        entry switch
        {
            Elevator lift => (lift.Record, lift.ObjectFlags, lift.InstanceCoord()),
            PlacedProp prop => (prop.Record, prop.ObjectFlags, prop.InstanceCoord()),
            MoverObject mover => (mover.Record, mover.ObjectFlags, mover.InstanceCoord()),
            _ => null,
        };

    /// <summary>
    /// Message 10 is gEntityBaseHandler's 1 for every handler behind this entry (:103-105) and message 13
    /// its 0 (:95). Message 11 goes to the object: the drone's own block, the prop's damage arm, or the
    /// lift counter (gHandleElevatorEntityMessages.c:51-56) and the base damage a lift and a mover share.
    /// Message 4 is the base retirement of a mover or lift whose health went below 0.
    /// </summary>
    public override int HandleMessage(int message, EntityWorld world, object? data)
    {
        switch (message)
        {
            case 10:
                return 1;
            case 11 when Source is LiveEntity drone:
                return drone.HandleMessage(11, world, data);
            case 11 when Source is PlacedProp prop:
                int result = prop.OnMessage(11, data);
                Flags = prop.ObjectFlags;
                return result;
            case 11 when Source is Elevator or MoverObject:
                if (Source is Elevator lift) lift.OnMessage(11, 0, 0);
                BaseHandler(11, this, world, data);
                StoreFlags();
                return 0;
            case 4 when Source is Elevator or MoverObject:
                BaseHandler(4, this, world, data);
                IsRetired = RuntimeId == 0;
                StoreFlags();
                return 0;
            default:
                return 0;
        }
    }

    /// <summary>Writes obj+0x24 back to the object, whose own handlers and cull read it.</summary>
    public void StoreFlags()
    {
        if (Source is Elevator lift) lift.ObjectFlags = Flags;
        else if (Source is MoverObject mover) mover.ObjectFlags = Flags;
    }
}
