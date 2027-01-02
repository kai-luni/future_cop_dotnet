using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// One entry of the 256-slot spawn-descriptor table D_800A0C70 (gSlotSpawnDescs), laid out as the
/// 0x1C-byte block func_8003BC7C (gSetSlotSpawnDescriptor) allocates from a Csfx chunk.
/// </summary>
/// <summary>One of the five 4-byte slot groups of a D_800A0C70 descriptor (block + 4..+0x14).</summary>
public readonly record struct SlotSpawnItem(byte Unk0, byte Unk1, byte Unk2, byte Unk3);

/// <summary>
/// One D_800A0C70 slot descriptor as func_8003BC7C (gSetSlotSpawnDescriptor) builds it from a Csfx
/// chunk: <see cref="ColumnKind"/> (block +0x00) is the active-column byte func_8003B838 reads,
/// <see cref="SpawnColumn"/> (block +0x01) the destruction column of func_8003B7D8,
/// <see cref="SlotFlags"/> (block +0x18) gates the random override of func_8003B4E0,
/// <see cref="OverrideColumn"/> (block +0x1A) is the column that override selects, and
/// <see cref="Items"/> (block +4..+0x14) holds the five slot groups func_8003B4E0 / func_8003B5AC read.
/// </summary>
public readonly record struct SlotSpawnDescriptor(
    byte ColumnKind, byte SpawnColumn, ushort SlotFlags = 0, byte OverrideColumn = 0,
    IReadOnlyList<SlotSpawnItem>? Items = null);

/// <summary>
/// One deferred spawn request parked by func_800402DC via func_8003FD74 when a map cell's flag
/// word satisfies <c>(flags &amp; 5) == 4</c> and the owner's +0x08 word is non-zero.
/// </summary>
public readonly record struct DeferredSpawnRequest(byte Column, int Row, MapOccupancySubject? Owner, int Arg3);

/// <summary>
/// Metadata of one installed <c>D_800A7040</c> (<c>gSpawnRecordMap</c>) spawn record
/// (installed by <c>func_8003C404</c>, <c>8003C404.c:55-69</c>, and traversed by
/// <c>func_8003C590</c> / <c>func_8003C500</c> during <c>gFinishLevelLoad</c>,
/// <c>8003FAD4.c:81-82</c>).
/// </summary>
public sealed class SpawnRecordCell
{
    /// <summary>Record type byte (+0x04): 0x57..0x5A, 0x5C..0x5E (8003C590.c:9,110-125).</summary>
    public byte Type { get; init; }

    /// <summary>Definition world X (+0x08, <c>gStreamDeferredSpawns.c:59</c>).</summary>
    public int X { get; init; }

    /// <summary>Definition world Y (+0x0C, <c>gStreamDeferredSpawns.c:60</c>).</summary>
    public int Y { get; init; }

    /// <summary>Definition world Z (+0x10, <c>gStreamDeferredSpawns.c:61</c>).</summary>
    public int Z { get; init; }

    /// <summary>Column id (+0x14, 8003C404.c:57, 8003C500.c:55).</summary>
    public byte Id { get; init; }

    /// <summary>Next column link in the same bank (+0x15, 8003C590.c:12,139-151).</summary>
    public byte Next { get; init; }

    /// <summary>Creation sound id (+0x16 -> <c>soundId11</c>, <c>gInitSpawnMotionState.c:94</c>).</summary>
    public byte SoundId { get; init; }

    /// <summary>Word at +0x20 checked by func_8003C590 (8003C590.c:14,131).</summary>
    public int Unk20 { get; init; }

    /// <summary>Word at +0x24 suppressing child chains when non-zero (<c>gSpawnObjectFromTable.c:490</c>).</summary>
    public int Unk24 { get; init; }

    /// <summary>Normalized s16 at +0x28 (8003C404.c:61-67, 8003C590.c:16,106).</summary>
    public short Unk28 { get; set; }

    /// <summary>Normalized s16 at +0x2A (8003C404.c:61-67, 8003C590.c:17,106).</summary>
    public short Unk2A { get; set; }

    /// <summary>s16 at +0x48 checked for type 0x5C (8003C590.c:19,112).</summary>
    public short Unk48 { get; init; }

    /// <summary>Flags halfword at +0x32 checked by func_8003C2A4 (8003C2A4.c:68,81).</summary>
    public ushort RecordFlags { get; init; }

    /// <summary>
    /// Strength halfword at +0x2E: the radial blast strength of gSpawnObjectFromTable.c:411-413 and
    /// the event id of gHandleObjectEventMessages.c:105. Mutable because gWriteCellEventValue
    /// (func_8005C048) writes it into the installed record (gWriteCellEventValue.c:58-61).
    /// </summary>
    public ushort Unk2E { get; set; }

    /// <summary>Blast radius at +0x30 (gSpawnObjectFromTable.c:412-413); 0 selects the message-9 branch of :415.</summary>
    public short Unk30 { get; init; }
}

/// <summary>
/// Entity fields consulted by the retail map-occupancy and spawn-gate functions
/// (func_8003B838, func_8003B7D8, func_8003BC0C, func_8003BF50, func_800402DC).
/// </summary>
public sealed class MapOccupancySubject
{
    /// <summary>Flag bit at entity +0x24 that masks D_800A0C70 lookup (func_8003B838.c:59, func_8003B7D8.c:47).</summary>
    public const uint SelfPositionedFlag = 0x40000;

    /// <summary>Entity id (+0x14).</summary>
    public int Id { get; set; }

    /// <summary>Entity kind / dispatch type byte (+0x16), read by func_8003BF50.</summary>
    public byte EntityType { get; set; }

    /// <summary>Index into D_800A0C70 (+0x20); 0 means unassigned.</summary>
    public byte TableIndex { get; set; }

    /// <summary>Entity flag word (+0x24).</summary>
    public uint Flags { get; set; }

    /// <summary>Owner word at +0x08; non-zero selects the deferred request path in func_800402DC:88.</summary>
    public int DeferSpawnWord { get; set; }

    /// <summary>Owner world X (+0x50) used by <c>gStreamDeferredSpawns</c> (<c>gStreamDeferredSpawns.c:166</c>).</summary>
    public int X { get; set; }

    /// <summary>Owner world Y (+0x54) used by <c>gStreamDeferredSpawns</c> (<c>gStreamDeferredSpawns.c:167</c>).</summary>
    public int Y { get; set; }

    /// <summary>Owner world Z (+0x58) used by <c>gStreamDeferredSpawns</c> (<c>gStreamDeferredSpawns.c:168</c>).</summary>
    public int Z { get; set; }

    /// <summary>Backing live entity when created from <see cref="LiveEntity"/>, supplying live id and position.</summary>
    internal LiveEntity? LiveEntity { get; init; }

    internal int CurrentDeferSpawnWord => LiveEntity?.RuntimeId ?? DeferSpawnWord;

    internal (int X, int Y, int Z) CurrentPosition => LiveEntity is { } entity
        ? MapObjectRegistry.LiveEntityPosition(entity)
        : (X, Y, Z);

    /// <summary>Linked entity at +0xC0, followed by func_8003BF50 for kind 7.</summary>
    public MapOccupancySubject? LinkC0 { get; set; }

    /// <summary>Linked entity at +0xC8, followed by func_8003BF50 for kinds 2 and 0x0F.</summary>
    public MapOccupancySubject? LinkC8 { get; set; }
}

/// <summary>
/// Live object registered in the shared runtime registry and eligible for per-frame message-6
/// broadcast (func_8004CD6C).
/// </summary>
public interface IRegisteredMapObject
{
    /// <summary>Entity id (+0x08 in D_800A8F90 entries); entries with Id &lt;= 0 are skipped by broadcast.</summary>
    int Id { get; }

    /// <summary>Retail dispatch type byte (+0x16).</summary>
    int EntityType { get; }

    /// <summary>Dispatches a retail entity message (message 6 = per-frame tick, arg2 = dt, arg3 = 0).</summary>
    int OnMessage(int message, int arg2, int arg3);
}

/// <summary>
/// Retail entity handler identity returned by func_8002AE54 (gGetEntityHandlerForType).
/// </summary>
public enum EntityHandlerKind
{
    None = 0,
    Player,
    Type5Vehicle,
    LinkedProp,
    TumblingFlyer,
    Elevator,
    Type11,
    PlacedProp,
    Type13,
    TriggerAttachment,
    RotatingProp,
    MountedTurretCarrier,
    Mover,
    Type26,
    Type27,
    Type28MultiTurret,
    Type29,
    ForceField,
    Resupply,
    PortraitScreen,
    /// <summary>
    /// Type-35 radar marker entity (<c>func_800426A8</c>): modelled by <see cref="Type35MarkerEntity"/>.
    /// Not placed by <see cref="CreateMissionObject"/> - like every actor it joins D_8009FA40, so the
    /// live level spawns it into <see cref="EntityWorld"/> from its Cact record.
    /// </summary>
    Type35,
    StrategicDrone,
    CameraOverride,
}

/// <summary>
/// Port of func_8002AE54 (gGetEntityHandlerForType): maps an entity dispatch type byte to its
/// retail handler identity.
/// </summary>
public static class EntityTypeDispatch
{
    /// <summary>Resolves the retail handler for <paramref name="entityType"/> (8002AE54.c:53-105).</summary>
    public static EntityHandlerKind ResolveHandler(int entityType) => entityType switch
    {
        1 => EntityHandlerKind.Player,
        5 => EntityHandlerKind.Type5Vehicle,
        6 or 8 or 30 or 33 or 36 => EntityHandlerKind.LinkedProp,
        9 => EntityHandlerKind.TumblingFlyer,
        10 => EntityHandlerKind.Elevator,
        // gHandleType11EntityMessages (8002DEA8.c:60-100): message 2 runs gInitType11Entity, which
        // calls the base spawn gEntityBaseHandler(2,...) - neither installs the obj +0xA0 attack
        // slot from the record's +0x24 descriptor (the func_80060668 sites are the per-type arms
        // only), so a type-11 prop's attack key is dead data and the prop can never fire.
        11 => EntityHandlerKind.Type11,
        12 => EntityHandlerKind.PlacedProp,
        13 => EntityHandlerKind.Type13,
        14 or 38 => EntityHandlerKind.TriggerAttachment,
        16 => EntityHandlerKind.RotatingProp,
        20 => EntityHandlerKind.MountedTurretCarrier,
        25 => EntityHandlerKind.Mover,
        26 => EntityHandlerKind.Type26,
        27 => EntityHandlerKind.Type27,
        28 => EntityHandlerKind.Type28MultiTurret,
        29 => EntityHandlerKind.Type29,
        31 => EntityHandlerKind.ForceField,
        32 => EntityHandlerKind.Resupply,
        34 => EntityHandlerKind.PortraitScreen,
        35 => EntityHandlerKind.Type35,
        37 => EntityHandlerKind.StrategicDrone,
        80 => EntityHandlerKind.CameraOverride,
        _ => EntityHandlerKind.None,
    };
}

/// <summary>
/// Fixed-capacity 0x80-slot live-object registry modeled on D_8009F800 (0x204 bytes: count word
/// at +0x00 followed by 0x80 entry pointers; allocated by func_80060E28 and freed by func_80060E50),
/// paired with the per-frame message-6 broadcast semantics of func_8004CD6C (D_800A8F90).
/// </summary>
public sealed class LiveObjectRegistry
{
    /// <summary>Fixed slot capacity of D_8009F800 (80060E28.c:6).</summary>
    public const int Capacity = 0x80;

    /// <summary>Retail per-frame update message id (8004CD6C.c:26, 800271A4.c:180).</summary>
    public const int MessageFrameTick = 6;

    private IRegisteredMapObject?[]? _entries;
    private int _count;
    // Append ordinal of each slot (todo 256): gAllocAndLinkEntity (func_8004D3FC) appends every new
    // entity to the D_8009FA40 chain (gAppendEntityToList.c), so the message-6 walk visits entities in
    // spawn order. The ordinal lets an entity the port ticks outside this table take its chain place.
    private long[]? _ordinals;
    private long _nextOrdinal;

    /// <summary>
    /// The append ordinal the next <see cref="Register"/> assigns. An entity the port ticks outside
    /// this table records it at its spawn and passes it to
    /// <see cref="BroadcastMessage(int, int, int, long, Action)"/> as its chain position.
    /// </summary>
    public long NextOrdinal => _nextOrdinal;

    /// <summary>
    /// Test observation of the message walk: invoked with each entry right before its
    /// <see cref="IRegisteredMapObject.OnMessage"/>. Not part of the retail walk.
    /// </summary>
    internal Action<IRegisteredMapObject>? DeliveryTrace { get; set; }

    /// <summary>Whether the registry backing table is currently allocated (func_80060E28 vs func_80060E50).</summary>
    public bool IsAllocated => _entries is not null;

    /// <summary>Live count word (+0x00 of D_8009F800).</summary>
    public int Count => _count;

    /// <summary>Snapshot of currently registered entries in slot order [0..Count-1].</summary>
    public IReadOnlyList<IRegisteredMapObject> Entries
    {
        get
        {
            if (_entries is null || _count == 0) return Array.Empty<IRegisteredMapObject>();
            var result = new IRegisteredMapObject[_count];
            for (int i = 0; i < _count; i++) result[i] = _entries[i]!;
            return result;
        }
    }

    /// <summary>
    /// Allocates (or resets) the 0x80-slot table and clears the count word (func_80060E28).
    /// </summary>
    public void Allocate()
    {
        _entries = new IRegisteredMapObject?[Capacity];
        _ordinals = new long[Capacity];
        _count = 0;
    }

    /// <summary>
    /// Releases the table during between-mission teardown (func_80060E50).
    /// </summary>
    public void Free()
    {
        _entries = null;
        _count = 0;
    }

    /// <summary>
    /// Appends <paramref name="entry"/> at <c>entries[Count++]</c> if the table is allocated and
    /// below <see cref="Capacity"/>. Returns false when unallocated or full.
    /// </summary>
    public bool Register(IRegisteredMapObject entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (_entries is null || _count >= Capacity) return false;
        _ordinals![_count] = _nextOrdinal++;
        _entries[_count++] = entry;
        return true;
    }

    /// <summary>
    /// Removes the first registered entry matching <paramref name="id"/> and compacts the tail
    /// so [0..Count-1] stays dense.
    /// </summary>
    /// <remarks>
    /// Likely: retail D_8009F800 has no confirmed general unlink helper in the audited C units
    /// (func_8006158C only looks up by id and dispatches to func_800614BC); compacting the array
    /// keeps the count-bounded iteration invariant of func_800616A0 / func_8004CD6C intact.
    /// </remarks>
    public bool Unregister(int id)
    {
        if (_entries is null) return false;
        for (int i = 0; i < _count; i++)
        {
            if (_entries[i]!.Id == id)
            {
                RemoveAt(i);
                return true;
            }
        }
        return false;
    }

    /// <summary>Removes a specific registered instance, compacting [0..Count-1].</summary>
    public bool Unregister(IRegisteredMapObject entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (_entries is null) return false;
        for (int i = 0; i < _count; i++)
        {
            if (ReferenceEquals(_entries[i], entry))
            {
                RemoveAt(i);
                return true;
            }
        }
        return false;
    }

    /// <summary>Returns the entry at slot <paramref name="index"/> in [0..Count-1].</summary>
    public IRegisteredMapObject GetAt(int index)
    {
        if (_entries is null || (uint)index >= (uint)_count)
            throw new ArgumentOutOfRangeException(nameof(index));
        return _entries[index]!;
    }

    /// <summary>
    /// Broadcasts <paramref name="message"/> to every registered object whose <see cref="IRegisteredMapObject.Id"/>
    /// is strictly greater than 0 (func_8004CD6C.c:48-53). Returns the number of objects invoked.
    /// </summary>
    public int BroadcastMessage(int message, int arg2, int arg3) =>
        Broadcast(message, arg2, arg3, long.MaxValue, null);

    /// <summary>
    /// <see cref="BroadcastMessage(int, int, int)"/> with one entity the port ticks outside this
    /// table placed at its D_8009FA40 chain position (todo 256): <paramref name="atChainPosition"/>
    /// runs before the first snapshot entry registered at or after <paramref name="chainOrdinal"/>
    /// (a <see cref="NextOrdinal"/> value taken at that entity's spawn), or after the walk when there
    /// is none. gBroadcastEntityMessage (8004CD6C.c:47-53) visits the table in chain order, which
    /// gAppendEntityToList keeps in spawn order. The callback is not counted.
    /// </summary>
    public int BroadcastMessage(int message, int arg2, int arg3, long chainOrdinal, Action atChainPosition)
    {
        ArgumentNullException.ThrowIfNull(atChainPosition);
        return Broadcast(message, arg2, arg3, chainOrdinal, atChainPosition);
    }

    private int Broadcast(int message, int arg2, int arg3, long chainOrdinal, Action? atChainPosition)
    {
        // Walk a snapshot of the current count so callbacks that register or unregister entries
        // do not corrupt the loop cursor.
        int snapshotCount = _entries is null ? 0 : _count;
        var snapshot = new IRegisteredMapObject[snapshotCount];
        var ordinals = new long[snapshotCount];
        for (int i = 0; i < snapshotCount; i++)
        {
            snapshot[i] = _entries![i]!;
            ordinals[i] = _ordinals![i];
        }

        int delivered = 0;
        bool placed = atChainPosition is null;
        for (int i = 0; i < snapshotCount; i++)
        {
            if (!placed && ordinals[i] >= chainOrdinal)
            {
                placed = true;
                atChainPosition!();
            }
            var obj = snapshot[i];
            if (obj.Id > 0)
            {
                DeliveryTrace?.Invoke(obj);
                obj.OnMessage(message, arg2, arg3);
                delivered++;
            }
        }
        if (!placed) atChainPosition!();
        return delivered;
    }

    /// <summary>
    /// Message 6 over the live-object half of the entity storage (800271A4.c:180,
    /// 8004CD6C.c:41-54). gBroadcastEntityMessage walks D_800A8F90, which the port splits into this
    /// registry (map objects, Csac wrappers) and <see cref="EntityWorld"/>, so the frame broadcasts
    /// over both.
    /// </summary>
    public int BroadcastMessage6(int dt) => BroadcastMessage(MessageFrameTick, dt, 0);

    private void RemoveAt(int index)
    {
        int last = _count - 1;
        for (int i = index; i < last; i++)
        {
            _entries![i] = _entries[i + 1];
            _ordinals![i] = _ordinals[i + 1];
        }
        _entries![last] = null;
        _count = last;
    }
}

/// <summary>
/// A static world renderable consumed by the level renderer's scene-prop pass
/// (<c>LevelScene.cs</c>, the 5x5 cell-window loop that models
/// <c>gDrawCellWindowModels.c:91-146</c>): deferred scene nodes (<see cref="SceneProp"/>) and
/// registered type-12 placed props (<see cref="PlacedProp"/>). The renderer culls by
/// <see cref="Row"/> / <see cref="Column"/> against the cell window and builds the model matrix
/// from <see cref="Basis"/> plus the world position.
/// </summary>
public interface ISceneRenderProp
{
    /// <summary>First <c>aRSL</c> <c>Cobj</c> id the renderer resolves for the node.</summary>
    int ModelId { get; }
    /// <summary>World x (obj +0x50).</summary>
    int X { get; }
    /// <summary>World y after the ground snap (obj +0x54).</summary>
    int Y { get; }
    /// <summary>World z (obj +0x58).</summary>
    int Z { get; }
    /// <summary>Row of the render bucket (x &gt;&gt; 17).</summary>
    int Row { get; }
    /// <summary>Column of the render bucket (z &gt;&gt; 17).</summary>
    int Column { get; }
    /// <summary>Fills the 3x3 rotation basis (row-major, 1.0 = 0x10000).</summary>
    void Basis(int[] basis);
}

/// <summary>
/// One static scene node placed by the Cact type-0x60 branch:
/// <c>gLoadActorChunk.c:109-110</c> <c>case 0x60: gLoadDeferredSceneAsset(arg0)</c>
/// (<c>func_80084110</c>), which resolves the record's first <c>aRSL</c> resource
/// (<c>gLoadDeferredSceneAsset.c:53-57</c>) and hands the record itself to
/// <c>gSpawnSceneNode</c> (<c>func_80083A10</c>, <c>gLoadDeferredSceneAsset.c:58-59</c>).
/// </summary>
/// <remarks>
/// <para>
/// The record is the 0x30-byte spawn request <c>gSpawnSceneNode.c:35-55</c> reads, i.e. <c>tACT + 8</c>:
/// id u16 +0x00, position s32 +0x08/+0x0C/+0x10, three angles s16 +0x14/+0x16/+0x18, a lift s16 +0x1A,
/// the alignment code s8 +0x1C, flags u8 +0x1D, an animation rate u8 +0x1E, three Q6 scales
/// +0x1F..+0x21, the spin byte +0x22 and a degree value +0x23. Those are the same offsets
/// <see cref="EntityRecord"/> stores as <see cref="EntityRecord.Source"/>.
/// </para>
/// <para>
/// These are scene nodes, not live entities: retail never enters <c>func_8002AE54</c> /
/// <c>gSpawnQueuedEntityAndGetId</c> for this type, so nothing is registered in D_8009F800 and no
/// message reaches the prop. Placement is ground-snapped by
/// <c>gSpawnSceneNode.c:292-299</c> (only skipped when the alignment code is -99) and bucketed by
/// the model's 3DBB bound centre rotated into world (<c>gSpawnSceneNode.c:360-431</c>), see
/// <see cref="Row"/> and <see cref="Column"/>.
/// </para>
/// </remarks>
public sealed class SceneProp : ISceneRenderProp
{
    private readonly IReadOnlyList<short[]>? _frameBounds;

    internal SceneProp(EntityRecord record, int modelId, int x, int y, int z,
        IReadOnlyList<short[]>? frameBounds, Func<uint> draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        Record = record;
        ModelId = modelId;
        X = x;
        Y = y;
        Z = z;
        _frameBounds = frameBounds;
        // gSpawnSceneNode.c:301-323, in this order: the first angle, then the third, then the second,
        // which is skipped to 0 on the positional-sound form (flag 0x40) before its draw.
        Yaw = unchecked((short)record.U16(0x14));
        if (Yaw < 0) Yaw = (int)(draw() & 0xFFF);
        Pitch = unchecked((short)record.U16(0x18));
        if (Pitch < 0) Pitch = (int)(draw() & 0xFFF);
        Roll = 0;
        if ((record.U8(0x1D) & 0x40) == 0)
        {
            Roll = unchecked((short)record.U16(0x16));
            if (Roll < 0) Roll = (int)(draw() & 0xFFF);
        }
        (int row, int column) = Bucket();
        Row = row;
        Column = column;
    }

    /// <summary>The source <c>Cact</c> record (the tACT payload that doubles as the spawn request).</summary>
    public EntityRecord Record { get; }

    /// <summary>Entity id (<c>source +0x00</c>), also the node's <c>+0x54</c> word (<c>gSpawnSceneNode.c:247</c>).</summary>
    public int Id => Record.Id;

    /// <summary>First <c>aRSL</c> <c>Cobj</c> id, the model <c>func_80019BF0</c> resolves for the node.</summary>
    public int ModelId { get; }

    /// <summary>World x of the record (<c>source +0x08</c>).</summary>
    public int X { get; }

    /// <summary>
    /// World y after the ground snap of <c>gSpawnSceneNode.c:292-299</c>: the surface selected by
    /// <see cref="AlignmentCode"/> plus <c>(s16 source +0x1A) &lt;&lt; 4</c>, or the raw source y for -99.
    /// </summary>
    public int Y { get; }

    /// <summary>World z of the record (<c>source +0x10</c>).</summary>
    public int Z { get; }

    /// <summary>
    /// Surface selector <c>source +0x1C</c> (<c>gSpawnSceneNode.c:294-299</c>): -99 keeps the source y,
    /// 0 selects the highest surface, 1 the lowest, anything else <c>code - 2</c>.
    /// </summary>
    public int AlignmentCode => unchecked((sbyte)Record.U8(0x1C));

    /// <summary>
    /// Node flag byte <c>source +0x1D</c>, copied to node <c>+0x4C</c> (<c>gSpawnSceneNode.c:248</c>).
    /// Bit 0x01 sets the cell flag 8 and bit 0x02 the cell flag 4 (<c>:249-254</c>); bit 0x40 selects
    /// the positional-sound form of the rotation block (<c>:316-325</c>, <see cref="Voice"/>).
    /// </summary>
    public byte Flags => (byte)Record.U8(0x1D);

    /// <summary>
    /// First rotation angle (<c>source +0x14</c>), the Y-axis turn of <c>gBuildRotationMatrix</c>. A
    /// negative record value becomes <c>func_80019668() &amp; 0xFFF</c> at spawn
    /// (<c>gSpawnSceneNode.c:301-307</c>), drawn from the level's primary stream.
    /// </summary>
    public int Yaw { get; }

    /// <summary>
    /// Third rotation angle (<c>source +0x18</c>), the X-axis turn, randomised at spawn when the
    /// record value is negative (<c>gSpawnSceneNode.c:308-315</c>).
    /// </summary>
    public int Pitch { get; }

    /// <summary>
    /// Second rotation angle (<c>source +0x16</c>), the Z-axis turn, i.e. the third matrix argument
    /// of <c>gBuildRotationMatrix</c> (<c>gSpawnSceneNode.c:316-326</c>). Retail uses 0 and stores the
    /// raw byte as the positional sound id when <see cref="Flags"/> has bit 0x40; a negative value is
    /// otherwise randomised at spawn (<c>:320-323</c>).
    /// </summary>
    public int Roll { get; }

    /// <summary>
    /// Positional sound id <c>(u8 source +0x16)</c> as node <c>+0x57</c>
    /// (<c>gSpawnSceneNode.c:317-325</c>): the low byte of the third angle, taken only when
    /// <see cref="Flags"/> has bit 0x40, and 0 otherwise. <c>gDrawCellWindowModels.c:236-237</c>
    /// draws such a node from its attachment-point frame and then calls
    /// <c>gAssignSceneSoundVoice</c>, which hands <c>+0x57</c> to
    /// <c>gAllocPositionalSoundChannel</c> (<c>gAssignSceneSoundVoice.c:72</c>).
    /// </summary>
    public byte Voice => (Flags & 0x40) != 0 ? (byte)Record.U8(0x16) : (byte)0;

    /// <summary>Animation rate <c>source +0x1E</c> (<c>gSpawnSceneNode.c:255-265</c>); 0 = static.</summary>
    public byte AnimateRate => (byte)Record.U8(0x1E);

    /// <summary>
    /// Spin rate / upright flag <c>source +0x22</c> (<c>gSpawnSceneNode.c:246,351-357</c>): a non-zero
    /// value forces the upright matrix row and drives the per-frame yaw of
    /// <c>gDrawCellWindowModels.c:184-233</c>.
    /// </summary>
    public byte Spin => (byte)Record.U8(0x22);

    /// <summary>Q6 scale of matrix row 0 (<c>source +0x1F</c>, 0x40 = 1.0).</summary>
    public byte ScaleX => (byte)Record.U8(0x1F);

    /// <summary>Q6 scale of matrix row 1 (<c>source +0x20</c>).</summary>
    public byte ScaleY => (byte)Record.U8(0x20);

    /// <summary>Q6 scale of matrix row 2 (<c>source +0x21</c>).</summary>
    public byte ScaleZ => (byte)Record.U8(0x21);

    /// <summary>
    /// Scene bucket row <c>x &gt;&gt; 17</c> of the node origin shifted by the rotated 3DBB bound
    /// centre (<c>gSpawnSceneNode.c:360-431</c>).
    /// </summary>
    public int Row { get; }

    /// <summary>
    /// Scene bucket column <c>z &gt;&gt; 17</c> of the node origin shifted by the rotated 3DBB bound
    /// centre (<c>gSpawnSceneNode.c:360-431</c>).
    /// </summary>
    public int Column { get; }

    /// <summary>
    /// Bucket of <c>gSpawnSceneNode.c:360-431</c>. Retail transforms the bound centre of the first
    /// 3DBB record - the three s16 words at <c>model + 0x34 + 8</c>, i.e.
    /// <see cref="Model.FrameBounds"/>[0][0..2], <c>&lt;&lt; 4</c> to world units - with the node
    /// matrix, adds the node origin and buckets <c>&gt;&gt; 17</c>; the raw origin instead drifts by
    /// a cell near a bucket edge. A model without a 3DBB record falls back to the origin; retail
    /// dereferences the model there, and every placed node has one.
    /// </summary>
    /// <remarks>
    /// <c>gSpawnSceneNode.c:366-371</c> does not multiply the bound centre by the node matrix
    /// directly: <c>gGteLoadRotation</c> (func_80010820) stores <c>R = F * M^T</c>, so the engine
    /// matrix rows become GTE columns, and <c>gGteTransformWords</c> (func_8001006C) feeds the raw
    /// s16 centre words through <c>mvmva</c> and returns <c>(R * centre)</c>. The port therefore
    /// loads and transforms through <see cref="Gte.Load"/> / <see cref="Gte.Mvmva"/> instead of
    /// multiplying the rows by hand: the transposed column 0 and 2 (<c>R[0..2]</c> / <c>R[6..8]</c>,
    /// i.e. <c>basis[0]</c>, <c>basis[3]</c>, <c>basis[6]</c> and <c>basis[2]</c>, <c>basis[5]</c>,
    /// <c>basis[8]</c>) give the x and z offset. The load truncates the matrix to 1.3.12
    /// (<c>w &gt;&gt; 4</c>, s16), so the offset is <c>(R * centre &gt;&gt; 12) &lt;&lt; 4</c> world
    /// units; the centred bucket differs from the raw origin bucket for 14 of HK's 151 records,
    /// 4 of JOKE's and 4 of SLIM's 75, and none of CONFT's 89 (OVMP has no type-0x60 records).
    /// </remarks>
    private (int Row, int Column) Bucket()
    {
        if (_frameBounds is not { Count: > 0 } frames || frames[0].Length < 3)
            return (X >> 17, Z >> 17);
        var bounds = frames[0];
        var basis = new int[9];
        Basis(basis);
        // gGteLoadRotation + gGteTransformWords on the first 3DBB centre (model +0x34 + 8): mvmva
        // over V0, IR1..IR3 out, << 4 to world units (the store negates IR2, which only affects y).
        var rotation = Gte.Load(new Gte.Mat(basis, 0, 0, 0));
        var (offsetX, _, offsetZ, _) = Gte.Mvmva(rotation, bounds[0], bounds[1], bounds[2]);
        return ((X + (offsetX << 4)) >> 17, (Z + (offsetZ << 4)) >> 17);
    }

    /// <summary>
    /// Node basis of <c>gSpawnSceneNode.c:316-349</c>: <c>gBuildRotationMatrix(yaw, pitch, roll)</c>
    /// with <see cref="Roll"/> (0 for the sound form), row scaling by the three Q6 bytes unless all
    /// are 0x40, then the upright correction a non-zero spin byte selects.
    /// </summary>
    /// <remarks>
    /// The three angles are the spawn values of <see cref="Yaw"/>, <see cref="Pitch"/> and
    /// <see cref="Roll"/>: retail draws a negative record angle from the primary Prng once, when
    /// <c>gSpawnSceneNode</c> builds the node (<c>gSpawnSceneNode.c:301-323</c>), and the per-frame
    /// draw of this basis reuses them. HK is the only shipped map that reaches that branch (44 of its
    /// 151 type-0x60 records carry <c>+0x14 &lt; 0</c>); none of the five carries a negative
    /// <c>+0x16</c> or <c>+0x18</c>. One random branch stays unmodelled: a negative Q6 scale row is
    /// jittered by <c>+64 + func_80019668() % (-2 * scale)</c> (<c>:328-337</c>), which no shipped
    /// record reaches, while the Q6 scales are not uniform on 50 of HK's 151 records
    /// (0x14-0x18, 0x33) and on 6 of JOKE's and 6 of SLIM's 75 (0x3C, 0x43, 0x70, 0x79). Both
    /// counts are pinned by the HK census test.
    /// </remarks>
    public void Basis(int[] matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        MechWalker.RotationMatrix(Yaw, Pitch, Roll, matrix);
        if (ScaleX != 0x40 || ScaleY != 0x40 || ScaleZ != 0x40)
        {
            int[] scale = { unchecked((sbyte)ScaleX), unchecked((sbyte)ScaleY), unchecked((sbyte)ScaleZ) };
            for (int row = 0; row < 3; row++)
                for (int column = 0; column < 3; column++)
                    matrix[row * 3 + column] = (matrix[row * 3 + column] * scale[row]) >> 6;
        }
        if (Spin != 0)
        {
            // gSpawnSceneNode.c:351-357: rows 0 and 1 lose their off-axis terms, row 1 becomes up.
            matrix[1] = 0;
            matrix[3] = 0;
            matrix[4] = 0x10000;
            matrix[5] = 0;
            matrix[7] = 0;
        }
    }

    /// <summary>
    /// World X/Z of the node's sound emitter (<c>node +0x34 / +0x3C</c>), matching
    /// <c>gSpawnSceneNode.c:442-451</c>: transforms the frame-0 3DBB centre through the node
    /// matrix (with the per-frame yaw update when <see cref="Spin"/> is nonzero). The scene draw
    /// instead supplies its selected frame and actual drawn basis to the overload below
    /// (<c>gDrawCellWindowModels.c:184-233</c>). Falls back to (<see cref="X"/>, <see cref="Z"/>)
    /// when no 3DBB record is present.
    /// </summary>
    public (int X, int Z) SoundPosition(int frameTime = 0)
    {
        if (_frameBounds is not { Count: > 0 } frames || frames[0].Length < 3)
            return (X, Z);

        var matrix = new int[9];
        Basis(matrix);

        int spin = unchecked((sbyte)Spin);
        if (spin != 0)
        {
            // gDrawCellWindowModels.c:184-223: static type-0x60 nodes carry flag 0x80
            // (gSpawnSceneNode.c:270) with sweep m = ((s32)req->unk23 << 12) / 360 and base yaw unk50.
            int t = frameTime & 0xFFF;
            int angle = spin >= 0
                ? (t * spin) & 0xFFF
                : (~(t * -spin)) & 0xFFF;

            int sweep = (Record.U8(0x23) << 12) / 360;
            if (sweep != 0)
            {
                int half = angle << 1;
                angle = (sweep * half) / 4096;
                if (sweep < angle)
                {
                    angle -= sweep;
                    if ((sweep >> 1) < angle) angle = sweep - angle;
                    angle <<= 1;
                }
                else
                {
                    if ((sweep >> 1) < angle) angle = sweep - angle;
                    angle = -(angle << 1);
                }
                angle += (ushort)Yaw;
            }

            if (angle != 0)
            {
                var (sin, cos) = RetailAngles.SinCos(angle);
                matrix[0] = cos;
                matrix[2] = -sin;
                matrix[6] = sin;
                matrix[8] = cos;
            }
            else
            {
                matrix[0] = 0x10000;
                matrix[2] = 0;
                matrix[6] = 0;
                matrix[8] = 0x10000;
            }
        }

        return SoundPosition(0, matrix);
    }

    /// <summary>
    /// Sound centre of the selected first-part frame through the actual drawn node matrix
    /// (<c>gDrawCellWindowModels.c:224-232</c>, <c>func_80084398</c>).
    /// </summary>
    public (int X, int Z) SoundPosition(int frame, int[] drawnBasis)
    {
        if (_frameBounds is not { Count: > 0 } frames || (uint)frame >= (uint)frames.Count
            || frames[frame].Length < 3)
            return (X, Z);
        var bounds = frames[frame];
        var (sx, _, sz) = Gte.TransformWorld(Gte.Load(new Gte.Mat(drawnBasis, X, Y, Z)),
            bounds[0], bounds[1], bounds[2]);
        return (sx, sz);
    }
}

/// <summary>
/// Port of the type-12 placed prop of <c>gHandlePlacedPropMsg</c> (<c>func_80041C6C</c>).
/// <c>gLoadActorChunk</c> does not recognize type 12 (<c>gLoadActorChunk.c:105-146</c>): the
/// default path spawns it as a runtime entity through <c>gSpawnQueuedEntityAndGetId</c>
/// (<c>gSpawnQueuedEntity.c:50-62</c>: pool block, fresh id, handler(2), append to the D_8009FA40
/// entity list), so - unlike the type-0x60 scene nodes, which return before entity creation -
/// it is a live object and joins the live registry like the type-10 elevator arm. Message 2
/// (<c>gHandlePlacedPropMsg.c:79-89</c>) is the spawn arm: <c>gEntityBaseHandler(2, ...)</c>,
/// rotation from <c>src-&gt;x24</c>/<c>src-&gt;x26</c> with roll 0, terrain snap plus
/// <c>src-&gt;x28 &lt;&lt; 4</c>, state byte <c>src-&gt;x2A</c> at +0xA0 and
/// <c>gRegisterGroundObject(obj, obj-&gt;vA0)</c> (:86), unconditional on that arm. Shipped
/// records open this path: M2C 13, OV 3, M1A1 2, M3B 2, LAX1 1, M3A 1 (22 props).
/// <para>
/// Draw path: the prop is an entity of D_800A8F90, so the per-view gather of
/// <c>gBuildSingleViewObjectGrid</c> (<c>:136-190</c>) / <c>gBuildDualViewObjectListsAndGrid</c>
/// (<c>:129-193</c>) decides whether the region pass draws it at all, and <c>gRunRegionObjectPass</c>
/// then sends message 3 (<c>80062EB8.c:66-74</c>) whose base-handler arm skips the model submit when
/// <c>obj+0x24</c> carries <c>0x20</c> (<c>8002AD58.c:83-87</c> -&gt; <c>func_8002ACB4</c>). The gather
/// clamps the point of the prop's disc (<see cref="ViewDisc"/>, <c>obj+0x5C/+0x64/+0x68</c>) nearest
/// the view anchor into the 5x5 block and requires that point's own sub-cell bit in the cell word;
/// <c>LevelScene.Render</c> runs that admission for this class (todo 253).
/// </para>
/// </summary>
public sealed class PlacedProp : IRegisteredMapObject, IGroundSurface, ISceneRenderProp
{
    /// <summary>Retail dispatch type byte of the placed prop (gGetEntityHandlerForType.c:64-69).</summary>
    public const int EntityType = 12;

    private readonly int[] _basis = new int[9];
    private readonly Vec3 _probeCenter;
    private readonly short _probeRadius;
    private readonly int _viewRadius;

    internal PlacedProp(EntityRecord record, int groundHeight, Model? model, int runtimeId)
    {
        Record = record;
        Id = runtimeId;
        Model = model;
        ModelId = record.Model();
        // gHandlePlacedPropMsg.c:80: gBuildRotationMatrix(src->x24, src->x26, 0, obj+0x2C) -
        // yaw and pitch from the descriptor, roll 0; no Q6 row scaling and no spin correction,
        // unlike the gSpawnSceneNode basis of a type-0x60 node.
        MechWalker.RotationMatrix(unchecked((short)record.U16(0x24)), unchecked((short)record.U16(0x26)), 0, _basis);
        // gHandlePlacedPropMsg.c:81-82: r = gGetGroundHeight(obj+0x50); obj->v54 = r + (src->x28 << 4).
        X = record.X;
        Z = record.Z;
        Y = groundHeight + (unchecked((short)record.U16(0x28)) << 4);
        // gHandlePlacedPropMsg.c:83: obj->vA0 = src->x2A, the state byte the ground registration is keyed with.
        GroundKind = (byte)record.U8(0x2A);
        // gInitEntityBase (8002A5F4.c:133-138): the record's +0x14 flags word less bit 0x400000;
        // bit 0x80 selects the 0x01000000 form.
        ObjectFlags = record.Flags & 0xFFBFFFFFu;
        if ((ObjectFlags & 0x80) != 0) ObjectFlags |= 0x01000000u;
        // gInitEntityBase also copies the words the base-damage arm reads and writes
        // (8002AA1C.c:79-134): unk19 = max(src+0x1F, 15) -> obj+0x19 (:122-126), src+0x20 ->
        // obj+0x20 (:127) and health u16 +0x18 -> obj+0x1C (:130); the request header's first
        // script word is obj+0x94 (:108), kept as the raw RPNS offset (MissionEntities). The
        // occupancy spawn can rewrite obj+0x20 afterwards (func_8003FA34 -> func_800402DC); the
        // port does not model that rewrite for placed props.
        Flags19 = (byte)Math.Max(record.U8(0x1F), 15);
        SlotIndex = (byte)record.U8(0x20);
        Health = unchecked((short)record.Health);
        DamageScript = record.Scripts.Count > 0 ? record.Scripts[0] : 0;
        (Row, Column) = (X >> 17, Z >> 17);
        // Message 2 transforms the frame-zero vertex into obj+0x5C. The ground query
        // reads obj+0x6E (instance +0x46, gInitModelInstance's unk06), not the radius at +0x68.
        if (model?.FrameBounds is { Count: > 0 } frames && frames[0] is { Length: >= 8 } bounds)
        {
            var (cx, cy, cz) = Gte.TransformWorld(Gte.Load(new Gte.Mat(_basis, X, Y, Z)),
                bounds[0], bounds[1], bounds[2]);
            _probeCenter = new Vec3(cx, cy, cz);
            _probeRadius = bounds[7];
            // obj+0x68: func_80013AF0 stores frame-table word 6 as the coarse radius, shifted left by
            // four (asm 0x80013B08-0x80013B44); word 7 is the +0x6E width above.
            _viewRadius = bounds[6] << 4;
        }
    }

    /// <summary>
    /// The object fields of the ground query. The frame index at +0x70 stays 0: message 2 binds the
    /// instance through <c>func_80013BD8</c> -> <c>func_80013AF0</c>
    /// (<c>gInitEntityBase.c:143</c> -> <c>gInitModelInstance.c:87</c>) and no placed-prop arm calls
    /// <c>func_800175F8</c>, so the box walk starts at frame 0.
    /// </summary>
    internal GroundObjectPose GroundPose() =>
        new(ObjectFlags, _basis, X, Y, Z, _probeCenter, _probeRadius, 0);

    /// <summary>The instance coord (obj+0x28) of the pair sweep: frame 0 of the bound model at the spawn pose.</summary>
    internal CollisionCoord InstanceCoord() => Model is null
        ? CollisionCoord.FromFrameBounds(X, Y, Z, Array.Empty<short[]>())
        : CollisionCoord.FromModel(X, Y, Z, Model, 0, _basis);

    /// <summary>
    /// The disc the per-view entity gather tests: centre <c>obj+0x5C/+0x64</c> (the transformed
    /// frame-zero centre message 2 wrote with <c>func_80010234</c>) and coarse radius
    /// <c>obj+0x68</c> (<c>frameBounds[0][6] &lt;&lt; 4</c>), which is not the <c>+0x6E</c> width the
    /// ground query reads. <c>gBuildDualViewObjectListsAndGrid.c:129-145</c> clamps this point one
    /// radius towards the anchor per axis before the coverage test. A prop without a bound instance
    /// keeps the record position and radius 0, the null-model branch of <c>func_80013AF0</c>.
    /// </summary>
    public (Vec3 Center, int Radius) ViewDisc =>
        Model is { FrameBounds.Count: > 0 } ? (_probeCenter, _viewRadius) : (new Vec3(X, Y, Z), 0);

    /// <summary>The original mission record (the tACT spawn request).</summary>
    public EntityRecord Record { get; }
    /// <summary>Entity id assigned by the loader (the record id, as PlaceMissionObjects passes it).</summary>
    public int Id { get; }
    int IRegisteredMapObject.EntityType => EntityType;
    /// <summary>First <c>aRSL</c> <c>Cobj</c> id (obj +0x28 model), the render model and 3DBB source.</summary>
    public int ModelId { get; }
    /// <summary>3DBB box table of the prop's Cobj.</summary>
    public Model? Model { get; }
    /// <summary>World x (record +0x08, obj +0x50).</summary>
    public int X { get; }
    /// <summary>World y after the terrain snap and the <c>src-&gt;x28 &lt;&lt; 4</c> lift (obj +0x54).</summary>
    public int Y { get; }
    /// <summary>World z (record +0x10, obj +0x58).</summary>
    public int Z { get; }
    /// <summary>Render bucket row from the entity position.</summary>
    public int Row { get; }
    /// <summary>Render bucket column from the entity position.</summary>
    public int Column { get; }
    /// <summary>obj +0xA0: src-&gt;x2A, the value the ground registration is keyed with.</summary>
    public byte GroundKind { get; }
    /// <summary>Object flags at +0x24; the cull sets / clears bit <c>0x20000000</c>.</summary>
    public uint ObjectFlags { get; set; }
    /// <summary>Registry hook invoked on message 5 to drop the ground entry and the live slot.</summary>
    internal Action<PlacedProp>? Remove { get; set; }
    /// <summary>obj+0x19: max(record +0x1F, 15) at spawn (8002A5F4.c:122-126). The damage arm packs
    /// the hit kind into bits 3.. on message 14 (8002AA1C.c:106-108) and clears them on message 11
    /// (:111).</summary>
    public byte Flags19 { get; set; }
    /// <summary>obj+0x1C (s16): health, the record's u16 +0x18 at spawn (8002A5F4.c:130); the damage
    /// arm subtracts the hit amount with 16-bit wrap (8002AA1C.c:102-103).</summary>
    public short Health { get; set; }
    /// <summary>obj+0x20: the record's +0x20 byte at spawn (8002A5F4.c:127), the table index the
    /// quartile-change guard reads (8002AA1C.c:123). The occupancy spawn can rewrite the byte
    /// (func_8003FA34 -> func_800402DC); the port does not model that rewrite for placed props.</summary>
    public byte SlotIndex { get; set; }
    /// <summary>obj+0x8C: who dealt the lethal hit (8002AA1C.c:114-121). gInitEntityBase leaves the
    /// word unwritten (8002A5F4.c); the port starts it at 0, like <see cref="LiveEntity.SourceUnitWord"/>.</summary>
    public uint SourceUnitWord { get; set; }
    /// <summary>obj+0x94: the damage script, the request header's first script word kept as the raw
    /// RPNS offset (8002A5F4.c:108); 0 runs no script (8002AA1C.c:128-129).</summary>
    public int DamageScript { get; }
    /// <summary>Hook for the gFlagQuartileChange call of the damage arm (func_8003BA50,
    /// 8002AA1C.c:123-124), with the old health. Null in production: every shipped type-12
    /// record carries the ignore-hits bit 0x80, so the pair sweep never gets past :87-89.</summary>
    internal Action<PlacedProp, int>? QuartileChange { get; set; }
    /// <summary>Hook for the gInterpretEntityScript call of the damage arm (func_80069D68,
    /// 8002AA1C.c:128-129): (prop, script, dead, source). Null in production for the same reason.</summary>
    internal Action<PlacedProp, int, int, int>? RunDamageScript { get; set; }

    /// <summary>
    /// Retail message dispatch (gHandlePlacedPropMsg.c:71-106): message 1 answers 0xA4 (:77-78);
    /// message 2 is the spawn arm the loader already ran through the constructor (:79-89);
    /// message 5 removes the ground key entry before the base handler (:91-94,
    /// gRemoveGroundKeyEntry, 80063194.c:47-61); message 6 returns 0 (:94-95); messages 11 and 14
    /// forward to gEntityBaseHandler (:96-105), which routes them to gApplyEntityBaseDamage
    /// (8002AD58.c:98-100 -> 8002AA1C.c:79-134, <see cref="ApplyBaseDamage"/>); the remaining
    /// messages forward to gEntityBaseHandler, which the port answers with 0 for these static
    /// props. Message 10 is not a damage message: the base handler answers 1 for it
    /// (8002AD58.c:103-105, asm 0x8002AE20), a return value this dispatch does not model.
    /// </summary>
    public int OnMessage(int message, int arg2, int arg3) => OnMessage(message, (object?)null);

    /// <summary>
    /// The payload-carrying dispatch. Retail hands the hit record over as the handler's arg2 word
    /// (gBroadcastEntityMessage.c: entity->update(message, entity, arg2, arg3); the message-11 pair
    /// pass passes the colliding entity, 800620D8.c:99-100), which the int broadcast interface
    /// cannot carry, so this overload takes the port's shared payload vocabulary -
    /// <see cref="DirectHit"/> for message 14 and the colliding <see cref="LiveEntity"/> for
    /// message 11, the same payloads <see cref="EntityLifecycle.ApplyBaseDamage"/> reads
    /// (8002AA1C.c:91-96). The interface overload delivers the damage messages with a null
    /// payload, which the arm answers 0 without writes.
    /// </summary>
    public int OnMessage(int message, object? hit) => message switch
    {
        1 => 0xA4,
        5 => RemoveGround(),
        11 or 14 => ApplyBaseDamage(message, hit),
        _ => 0,
    };

    /// <summary>
    /// gApplyEntityBaseDamage (8002AA1C.c:79-134). Message 14 (0xE) reads the <see cref="DirectHit"/>
    /// record - source word +0x00, damage s16 +0x04, kind u8 +0x06, attacker +0x08 (:91-93);
    /// message 11 reads the colliding entity laid over the same hit layout - contact damage s16
    /// +0x1A, source u16 +0x14 (the record id), id word +0x08 (:95-96, 800620D8.c:99-100). The
    /// obj+0x24 0x80 bit ignores the hit before any write (:87-89): every shipped type-12 record
    /// carries it (22 records across CW - M2C 13, OV 3, M1A1 2, M3B 2, LAX1 1, M3A 1, pinned by
    /// PlacedPropEntityDrawTests.ShippedType12Records_CarryTheIgnoreHitsBit), so the shipped props
    /// keep that early return. The arm itself is witnessed on synthetic flag-clear records only
    /// (PlacedPropBaseDamageTests) - no shipped record reaches it.
    /// </summary>
    private int ApplyBaseDamage(int message, object? hit)
    {
        if ((ObjectFlags & 0x80u) != 0) return 0;                                  // :87-89
        int amount;
        uint source;
        var direct = hit as DirectHit;
        var other = hit as LiveEntity;
        if (message == 0xE)
        {
            if (direct is null) return 0;
            amount = direct.Damage;                                                 // :92
            source = direct.SourceWord;                                             // :93
        }
        else
        {
            if (other is null) return 0;
            amount = other.Word1A;                                                  // :95
            source = (uint)(other.RecordId & 0xFFFF);                               // :96
        }
        source &= 0x7FFFu;                                                          // :98
        if (amount <= 0) return 0;                                                  // :100
        ObjectFlags |= 0x02000000u;                                                 // :101
        int oldHealth = Health;                                                     // :102
        Health = unchecked((short)(Health - amount));                               // :103
        if (message == 0xE)
        {
            int kind = direct!.Kind;                                                // :106
            if (kind >= 2) Flags19 = (byte)(Flags19 | ((kind << 3) & 0x7F0));       // :107-108
        }
        else
        {
            Flags19 &= 0xF;                                                         // :111
        }
        if (Health < 0)                                                             // :114
        {
            if (message == 0xE)
            {
                if (direct!.Attacker is { } attacker)                               // :116
                    SourceUnitWord = (uint)attacker.RuntimeId | 0x40000000u;        // :117
            }
            else
            {
                SourceUnitWord = (uint)other!.RuntimeId;                            // :120
            }
        }
        else if (SlotIndex != 0 && (ObjectFlags & 0x40000u) == 0)                   // :123
        {
            QuartileChange?.Invoke(this, oldHealth);                                // :124
        }
        if (DamageScript != 0)                                                      // :128
            RunDamageScript?.Invoke(this, DamageScript, Health < 0 ? 1 : 0, (int)source); // :129
        return 0;
    }

    private int RemoveGround()
    {
        Remove?.Invoke(this);
        return 0;
    }

    /// <summary>
    /// Message 15 (<see cref="IGroundSurface.Yaw"/>, the ride heading query): the base handler
    /// answers <c>gAtan2(unk78, unk80) &amp; 0xFFF</c> of the stored heading vector
    /// (gEntityBaseHandler.c:106-107); a static prop's heading is the record's yaw angle.
    /// </summary>
    public int Yaw() => unchecked((short)Record.U16(0x24));

    /// <summary>
    /// Fill the render basis (obj +0x2C rotation, row-major 3x3, no translation) - the
    /// <see cref="ISceneRenderProp"/> surface the scene-prop render pass consumes.
    /// </summary>
    public void Basis(int[] basis) => _basis.CopyTo(basis, 0);

    /// <summary>obj +0x2C / +0x50: the spawn basis with the world position as translation.</summary>
    public void FillMatrix(int[] matrix)
    {
        _basis.CopyTo(matrix, 0);
        matrix[9] = X;
        matrix[10] = Y;
        matrix[11] = Z;
    }
}

/// <summary>
/// Shared map-object spawn and occupancy registry in <c>FutureCop.Game</c>:
/// combines the 256-slot descriptor table D_800A0C70, the 2x256 map-cell spawn gate D_800A7040,
/// the immediate-vs-deferred registration queue (D_8009F70C / D_8009F708 / D_8009FA00[0]) with
/// load-end replay (func_8003FAD4), and the 0x80-slot live-object registry D_8009F800 with
/// per-frame message-6 broadcast (func_8004CD6C).
/// </summary>
public sealed class MapObjectRegistry
{
    /// <summary>Slot count of D_800A0C70 and column count of D_800A7040 (8003F79C.c:49,55).</summary>
    public const int SlotTableSize = 0x100;

    /// <summary>Row (bank) count of D_800A7040 (8003F79C.c:53).</summary>
    public const int SpawnGridRows = 2;

    /// <summary>Capacity of the deferred-registration node pool D_8009F70C (8003F79C.c:63).</summary>
    public const int DeferredPoolCapacity = 0x100;

    /// <summary>Fallback spawn column when func_8003B7D8 returns 0 (used by func_8002C174).</summary>
    public const byte DefaultDestructionSpawnColumn = 0x5B;

    /// <summary>
    /// Screen state values (<c>D_8009FA00[0]</c>) tested by <c>gQueueOrApplyMapOccupancy</c>
    /// (<c>8003FA34.c:56</c>).
    /// </summary>
    /// <remarks>
    /// Proven retail gate: occupancy applies immediately when <c>gDeferredRegPool == 0</c>,
    /// <c>gScreenState[0] == 4</c>, or <c>gScreenState[0] == 0xD</c>; otherwise it defers onto
    /// <c>D_8009F708</c>. State <c>4</c> is the active in-game screen loop (player input
    /// <c>800588D4.c:257</c>, HUD <c>80047F30.c:188</c>, loop guard <c>80027EE4.c:54</c>); state
    /// <c>5</c> is written on load entry (<c>80078C88.c:92</c>, <c>8007E3EC.c:90</c>). The exact
    /// meaning of state <c>0xD</c> is unproven in the audited C and is modeled solely as the
    /// verified immediate-path branch of <c>8003FA34.c:56</c>.
    /// </remarks>
    public const int ScreenStateImmediatePlay = 4;
    /// <summary>Loading screen state written before mission chunks stream (<c>80078C88.c:92</c>, <c>8007E3EC.c:90</c>).</summary>
    public const int ScreenStateLoading = 5;
    /// <summary>Second immediate-apply screen state of <c>8003FA34.c:56</c>; exact gameplay role unproven.</summary>
    public const int ScreenStateImmediateAlt = 0xD;
    /// <summary>
    /// gScreenState 0xB stored by func_80027D9C on countdown expiry when session +0x5C != 1
    /// (gAdvanceGameplayScreenCountdown.c:89-90, asm 0x80027E08 -> the 0x80027E44 store); the frame
    /// loop leaves on it (gRunGameFrameLoop repeats only in states 4, 0xD and 8, asm 0x800287B4-0x800287D0).
    /// </summary>
    public const int ScreenStateCountdownExit = 0xB;

    /// <summary>Count of <c>D_800A1070</c> list-head words zeroed by <c>func_8003F79C</c> (<c>8003F79C.c:66-68</c>).</summary>
    public const int ListHeadCount = 7;

    private const uint TagShoc = 0x53484F43u;
    private const uint TagShdr = 0x53484452u;
    private const uint TagSdat = 0x53444154u;
    private const uint TagFill = 0x46494C4Cu;
    private const uint TagCact = 0x43616374u;
    private const uint TagCsfx = 0x43736678u;
    private const uint TagTact = 0x74414354u;
    private const int SectorStride = 0x6000;

    private readonly SlotSpawnDescriptor?[] _slotDescriptors = new SlotSpawnDescriptor?[SlotTableSize];
    private readonly int[,] _spawnRecordMap = new int[SpawnGridRows, SlotTableSize];
    private readonly SpawnRecordCell?[,] _spawnRecordCells = new SpawnRecordCell?[SpawnGridRows, SlotTableSize];
    private readonly ushort[,] _cellFlags = new ushort[SpawnGridRows, SlotTableSize];
    private readonly int[] _listHeads = new int[ListHeadCount];
    private readonly DeferredSpawnObjectNode?[] _bucketHeads = new DeferredSpawnObjectNode?[ListHeadCount];
    private readonly Stack<MapOccupancySubject> _deferredQueue = new();
    private readonly List<DeferredSpawnRequest> _deferredSpawnRequests = new();
    private readonly List<DeferredSpawnNode> _deferredSpawnNodes = new();
    private DeferredSpawnObjectNode? _pendingSpawnHead;

    private int _deferredPoolRemaining;

    /// <summary>D_8009F310 (<c>gSpawnTableRow</c>): active bank (0 or 1) selected by Csfx 0x56 (8003F79C.c:60, 8003BFD0.c:79).</summary>
    public int SpawnTableRow { get; set; }

    /// <summary>D_800A1070[0..6] node counts per bucket, cleared by <see cref="InitMissionSpawnState"/> (8003F79C.c:66-68).</summary>
    public IReadOnlyList<int> ListHeads => _listHeads;

    /// <summary>D_800A1070[0..6] active spawn-object bucket list heads (<c>gListHeads</c>).</summary>
    public IReadOnlyList<DeferredSpawnObjectNode?> SpawnListHeads => _bucketHeads;

    /// <summary>True when <c>D_8009F314</c> (<c>gPendingSpawnList</c>) holds objects waiting to enter <c>D_800A1070</c>.</summary>
    public bool HasPendingSpawns => _pendingSpawnHead is not null;

    /// <summary>Number of deferred registrations replayed by the most recent <see cref="FinishLevelLoad"/> call.</summary>
    public int LastLoadReplayedCount { get; private set; }

    /// <summary>D_8009F70C != 0: whether the deferred-registration node pool is active.</summary>
    public bool HasDeferralPool { get; private set; }

    /// <summary>Remaining nodes in D_8009F70C (starts at 0x100 on <see cref="InitMissionSpawnState"/>).</summary>
    public int DeferredPoolRemaining => _deferredPoolRemaining;

    /// <summary>Number of nodes currently stacked on D_8009F708.</summary>
    public int DeferredQueueCount => _deferredQueue.Count;

    /// <summary>D_8009FA00[0]: current screen/game state checked by func_8003FA34:56.</summary>
    public int ScreenState { get; set; }

    /// <summary>D_8009F31C (gBatchSpawnActive): forwarded to the object constructor by func_800402DC:93.</summary>
    public byte BatchSpawnActive { get; set; }

    /// <summary>Requests parked by func_800402DC via func_8003FD74 when (cellFlags &amp; 5) == 4.</summary>
    public IReadOnlyList<DeferredSpawnRequest> DeferredSpawnRequests => _deferredSpawnRequests;

    /// <summary>Live <c>D_8009F30C</c> request wrappers in newest-first order.</summary>
    public IReadOnlyList<DeferredSpawnNode> DeferredSpawnNodes => _deferredSpawnNodes;

    /// <summary>Optional hook invoked when <c>gSpawnDeferredNode</c> constructs a <see cref="DeferredSpawnObjectNode"/>.</summary>
    public Action<DeferredSpawnObjectNode>? OnDeferredObjectCreated { get; set; }

    /// <summary>Optional hook invoked when <c>gRetireDeferredNodes</c> unlinks and notifies a node.</summary>
    public Action<DeferredSpawnObjectNode>? OnDeferredObjectRetired { get; set; }

    /// <summary>D_8009F800 live-object registry (0x80 slots + count word + message-6 broadcast).</summary>
    public LiveObjectRegistry LiveObjects { get; } = new();

    private readonly List<Elevator> _groundElevators = new(24);
    private readonly List<GroundObjectEntry> _groundObjects = new(24);
    /// <summary>Registered non-elevator ground objects whose 0x20000000 bit the cull below owns.</summary>
    private readonly List<PlacedProp> _groundCulled = new(24);

    /// <summary>Placed type-10 elevators registered in the ground-object table (max 24, 8006314C.c:36-47).</summary>
    public IReadOnlyList<Elevator> Elevators => _groundElevators;

    private readonly List<SceneProp> _deferredSceneProps = new();
    private readonly List<PlacedProp> _placedProps = new();
    private readonly List<MoverObject> _movers = new();
    private readonly List<ISceneRenderProp> _sceneRenderProps = new();

    /// <summary>
    /// Registered type-12 placed props (<see cref="PlacedProp"/>), in loader order. Retail spawns
    /// them as runtime entities (gLoadActorChunk.c:105-146 default path), so they also hold a
    /// <see cref="LiveObjects"/> slot and a ground-object entry.
    /// </summary>
    public IReadOnlyList<PlacedProp> PlacedProps => _placedProps;

    /// <summary>
    /// Registered type-25 scripted movers (<see cref="MoverObject"/>), in loader order. Each holds a
    /// <see cref="LiveObjects"/> slot (message 6 runs gStepMoverObject), draws through the scene-prop
    /// pass and, with option bit 4, a ground-object entry (gInitMoverObject.c:195).
    /// </summary>
    public IReadOnlyList<MoverObject> Movers => _movers;

    /// <summary>
    /// gAllocPositionalSoundChannel (<c>func_80045678</c>) for the cull's loop-channel start:
    /// (sound id, entity id, x, z) -&gt; channel index, or -1 when no channel was allocated.
    /// </summary>
    public Func<int, int, int, int, int>? AllocPositionalSoundChannel { get; set; }

    /// <summary>gSetSoundChannelPosition (<c>func_8004572C</c>): (entity id, x, z, channel index).</summary>
    public Action<int, int, int, int>? SetSoundChannelPosition { get; set; }

    /// <summary>gStopSoundChannelByIndex (<c>func_800457B8</c>): (entity id, channel index).</summary>
    public Action<int, int>? StopSoundChannel { get; set; }

    /// <summary>gPlayPositionalSoundEffect (<c>func_80047284</c>): (sound id, x, z, channel -1).</summary>
    public Action<int, int, int, int>? PlayPositionalSound { get; set; }

    /// <summary>
    /// The static world renderables of the scene-prop pass: deferred scene nodes followed by
    /// movers. Rebuilt on every placement so the two paths cannot duplicate or drop entries
    /// regardless of call order. Type-12 placed props are not here: they are drawn by the entity
    /// gather of <c>LevelScene.Render</c> (<see cref="PlacedProp.ViewDisc"/>), not by the
    /// scene-node cell-window pass.
    /// </summary>
    public IReadOnlyList<ISceneRenderProp> SceneRenderProps => _sceneRenderProps;

    private void RebuildSceneRenderProps()
    {
        _sceneRenderProps.Clear();
        _sceneRenderProps.AddRange(_deferredSceneProps);
        _sceneRenderProps.AddRange(_movers);
    }

    /// <summary>
    /// Static scene nodes placed by the Cact type-0x60 branch (<c>gLoadActorChunk.c:109-110</c>),
    /// in archive order, after <see cref="PlaceDeferredSceneAssets"/>.
    /// </summary>
    public IReadOnlyList<SceneProp> SceneProps => _deferredSceneProps;

    /// <summary>Static terrain query for type-10 initialization; pass the record's full XYZ probe.</summary>
    public Func<Vec3, int>? GroundHeight { get; set; }

    /// <summary>
    /// Ranked surface query for the type-96 ground snap (x, z, rank) -&gt; height, the ported
    /// <c>func_80067684</c> (<see cref="LevelGround.PlacementHeight"/>) that
    /// <c>gSpawnSceneNode.c:297</c> calls with the alignment code mapped by <c>:296</c>.
    /// </summary>
    public Func<int, int, int, int>? PlacementHeight { get; set; }

    /// <summary>
    /// func_80019668 (gAdvancePrimaryPrng): the level's one primary stream, which
    /// <c>gSpawnSceneNode.c:301-323</c> draws from for a negative type-0x60 angle. The level binds
    /// its generator here; an unbound registry answers 0, so a caller without a stream gets the mask
    /// of 0 rather than a record value.
    /// </summary>
    public Func<uint> Random { get; set; } = () => 0u;

    /// <summary>Resolves an object's primary Cobj model for its 3DBB collision records.</summary>
    public Func<int, Model?>? ResolveModel { get; set; }

    /// <summary>Resolves either of the two player slots for type-10 message 6.</summary>
    public Func<int, ElevatorRider?>? ReadElevatorRider { get; set; }

    /// <summary>Host bindings for type-20 dependencies, configured before message 2 if present.</summary>
    public Action<MountedTurretCarrier>? ConfigureCarrier { get; set; }

    /// <summary>
    /// Places the supported Cact actors in an allocated live registry (8004D6D4.c).
    /// Csac templates remain with the spawner until their spawn gate fires (80060E74.c, 8006125C.c).
    /// Type 0x60 is not an actor: <c>gLoadActorChunk.c:109-110</c> returns before entity creation, so
    /// its records are placed as static scene nodes by <see cref="PlaceDeferredSceneAssets"/>.
    /// </summary>
    public int PlaceMissionObjects(IReadOnlyList<EntityRecord> records)
    {
        int placed = 0;
        if (!LiveObjects.IsAllocated) return placed;
        foreach (var record in records)
        {
            if (LiveObjects.Count >= LiveObjectRegistry.Capacity) break;
            if (record.Container != EntityContainer.Cact) continue;
            if (CreateMissionObject(record, record.Id) is not { } actor) continue;
            LiveObjects.Register(actor);
            placed++;
        }
        RebuildSceneRenderProps();
        return placed;
    }

    /// <summary>
    /// Port of the Cact type-0x60 branch: <c>gLoadActorChunk.c:106-110</c>
    /// <c>case 0x60: gLoadDeferredSceneAsset(arg0)</c> (<c>func_80084110</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>gLoadDeferredSceneAsset.c:53-59</c> resolves the record's <c>LSRa</c> list and its first entry
    /// with <c>func_80019BF0(entry.group, entry.name)</c>, then calls
    /// <c>gSpawnSceneNode(tACT + 8, resource-&gt;model, -1, 0)</c>: a static (z2 &lt; 0) node with no
    /// caller matrix, so the transform comes from the record itself. Every shipped type-0x60 record
    /// carries exactly one <c>aRSL</c> entry and that entry is a <c>Cobj</c> (checked over CONFT 89,
    /// HK 151, JOKE 75, SLIM 75, OVMP 0), so <see cref="EntityRecord.Model()"/> reading the first
    /// <c>Cobj</c> is that first entry. The port reproduces the placement
    /// of <c>gSpawnSceneNode.c:292-431</c>: position from +0x08/+0x10, ground snap through
    /// <see cref="PlacementHeight"/> for every alignment code except -99, lift <c>(s16 +0x1A) &lt;&lt; 4</c>,
    /// the basis built from +0x14/+0x18/+0x16 with the Q6 row scales and the spin-byte upright
    /// correction, the negative-angle draws of +0x14/+0x18/+0x16 from the level's primary stream
    /// (<see cref="Random"/>, <c>:301-323</c>), and the cell bucket of the rotated 3DBB bound centre
    /// (<see cref="SceneProp.Row"/>). <see cref="ResolveModel"/> supplies that centre.
    /// </para>
    /// <para>
    /// Positional sound of a node whose flag byte +0x1D has bit 0x40: retail stores the id in
    /// node +0x57 (<c>gSpawnSceneNode.c:317-325</c>), and the viewer's cell-window pass routes
    /// <see cref="SceneProp.Voice"/> through <c>gAssignSceneSoundVoice</c>
    /// (<c>gDrawCellWindowModels.c:236-237</c>): 12 of CONFT's 89 records, 5 of HK's 151,
    /// 21 each of JOKE's and SLIM's 75.
    /// </para>
    /// <para>
    /// Not modelled: the 250-node pool retry of <c>gSpawnSceneNode.c:236-243</c> and the per-frame
    /// animation/spin clock of <c>gDrawCellWindowModels.c:149-238</c> (89 static props in CONFT.MIS,
    /// pool exhaustion unreachable). The 5x5 cell-window cull of that drawer is modelled by
    /// <see cref="SceneProp.Row"/> / <see cref="SceneProp.Column"/> in the viewer.
    /// </para>
    /// </remarks>
    public int PlaceDeferredSceneAssets(IReadOnlyList<EntityRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        _deferredSceneProps.Clear();
        foreach (var record in records)
        {
            if (record.Container != EntityContainer.Cact) continue;
            if (record.Type != DeferredSceneAssetType) continue;
            int modelId = record.Model();
            // func_80019BF0(0, 0) finds nothing and gSpawnSceneNode would dereference null; a record
            // without a Cobj reference is not a placeable asset in the shipped archives.
            if (modelId == 0) continue;
            int x = record.X, z = record.Z;
            int y = record.Y;
            int alignment = unchecked((sbyte)record.U8(0x1C));
            if (alignment != -99)
            {
                int rank = alignment switch { 0 => -1, 1 => -2, _ => alignment - 2 };
                // gSpawnSceneNode.c:296-298. A failed query answers 0 in retail, not the source y.
                y = (PlacementHeight?.Invoke(x, z, rank) ?? 0) + (unchecked((short)record.U16(0x1A)) << 4);
            }
            _deferredSceneProps.Add(new SceneProp(record, modelId, x, y, z,
                ResolveModel?.Invoke(modelId)?.FrameBounds, Random));
        }
        RebuildSceneRenderProps();
        return _deferredSceneProps.Count;
    }

    /// <summary>Cact type byte of the deferred-scene asset branch (<c>gLoadActorChunk.c:109</c>).</summary>
    public const int DeferredSceneAssetType = 0x60;

    /// <summary>
    /// Port of <c>gRegisterGroundObject</c> (<c>func_8006314C</c>, <c>8006314C.c:36-48</c>):
    /// appends an entry to the 24-slot ground-object table (<c>D_800A31A0</c>, count <c>D_8009F838</c>).
    /// </summary>
    public bool RegisterGroundObject(GroundObjectEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (_groundObjects.Count >= 24) return false;
        _groundObjects.Add(entry);
        return true;
    }

    /// <summary>
    /// Port of <c>gRemoveGroundKeyEntry</c> (<c>func_80063194</c>, <c>80063194.c:47-61</c>):
    /// removes the matching surface from <c>D_800A31A0</c> by swap-delete.
    /// </summary>
    public bool RemoveGroundObject(IGroundSurface surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        for (int i = 0; i < _groundObjects.Count; i++)
        {
            if (!ReferenceEquals(_groundObjects[i].Surface, surface)) continue;
            int last = _groundObjects.Count - 1;
            if (i < last) _groundObjects[i] = _groundObjects[last];
            _groundObjects.RemoveAt(last);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Port of <c>gFindGroundObjectAtPosition</c> (<c>func_8006320C</c>, <c>8006320C.c:39-90</c>),
    /// for <see cref="MechWorld.GroundObjects"/>.
    /// </summary>
    public GroundObjectHit? ProbeGroundObjects(Vec3 position)
    {
        Vec3 unused = default;
        return ProbeGroundObjects(position, ref unused);
    }

    /// <summary>
    /// Port of <c>gFindGroundObjectAtPosition</c> (<c>func_8006320C</c>, <c>8006320C.c:39-90</c>)
    /// with the optional normal output (<c>out</c> = matrix words 3..5) left untouched on a miss.
    /// </summary>
    public GroundObjectHit? ProbeGroundObjects(Vec3 position, ref Vec3 normal)
    {
        foreach (var entry in _groundObjects)
        {
            var hit = entry.Probe(position);
            if (hit is not { } found) continue;
            normal = found.Normal;
            return found;
        }
        return null;
    }

    /// <summary>
    /// Applies the active-cull bit (<c>0x20000000</c>) of <c>gCullActiveEntitiesSolo</c>
    /// (<c>8004DF28.c:142-143,182-188</c>) to placed elevators and props so
    /// <see cref="ProbeGroundObjects"/> (<c>8006320C.c:55</c>) sees active ground objects.
    /// <paramref name="splitPlayer"/> applies the two-player rule of <c>gCullActiveEntitiesSplit</c>
    /// (<c>func_8004E248</c>) the way <see cref="EntityWorld.CullActive"/> does.
    /// </summary>
    public void CullActiveElevators(int x, int z, (int X, int Z)? splitPlayer = null)
    {
        foreach (var lift in _groundElevators)
        {
            lift.ObjectFlags = CullGroundFlags(lift.X, lift.Z, lift.ObjectFlags);
        }
        foreach (var owner in _groundCulled)
        {
            owner.ObjectFlags = CullGroundFlags(owner.X, owner.Z, owner.ObjectFlags);
        }
        foreach (var mover in _movers.ToArray())
            CullMover(mover, CullDistance(mover.X, mover.Z));

        uint CullGroundFlags(int objX, int objZ, uint flags)
        {
            int dist = CullDistance(objX, objZ);
            return (flags & LiveEntity.AlwaysActiveFlag) != 0 || dist < EntityWorld.ActiveRange
                ? (flags | 0x20000000u) & 0xFDFFFFFFu
                : flags & 0xDFFFFFFFu;
        }

        int CullDistance(int objX, int objZ)
        {
            int adx = Math.Abs(objX - x), adz = Math.Abs(objZ - z);
            int dist = adx + adz - Math.Min(adx, adz) / 2;
            if (splitPlayer is { } second && dist > 0x21FFF)
            {
                int adx2 = Math.Abs(objX - second.X), adz2 = Math.Abs(objZ - second.Z);
                dist = Math.Min(dist, adx2 + adz2 - Math.Min(adx2, adz2) / 2);
            }
            return dist;
        }
    }

    /// <summary>
    /// One mover of the active-set cull with its loop channel (<c>gCullActiveEntitiesSolo.c:141-188</c>,
    /// <c>gCullActiveEntitiesSplit.c:139-176</c>): inside the active range the 0x20000000 bit is set;
    /// within 0x21FFF a non-zero +0x21 id gets a positional channel the first time (flag 0x400000 on
    /// success) and a position update afterwards; beyond 0x21FFF, or when the object drops out of the
    /// active range, a running channel is stopped and the flag cleared.
    /// </summary>
    private void CullMover(MoverObject mover, int dist)
    {
        const uint loop = MoverObject.LoopChannelFlag;
        uint flags = mover.ObjectFlags;
        if ((flags & LiveEntity.AlwaysActiveFlag) == 0 && dist >= EntityWorld.ActiveRange)
        {
            mover.ObjectFlags = flags & 0xDFFFFFFFu;
            if ((mover.ObjectFlags & loop) != 0)
            {
                StopSoundChannel?.Invoke(mover.Id, mover.SoundChannel);
                mover.ObjectFlags &= ~loop;
            }
            return;
        }
        mover.ObjectFlags = (flags | 0x20000000u) & 0xFDFFFFFFu;
        if (dist <= 0x21FFF)
        {
            if (mover.SoundState == 0) return;
            if ((mover.ObjectFlags & loop) == 0)
                mover.StartLoopChannel(AllocPositionalSoundChannel?.Invoke(mover.SoundState, mover.Id, mover.X, mover.Z) ?? -1);
            else
                SetSoundChannelPosition?.Invoke(mover.Id, mover.X, mover.Z, mover.SoundChannel);
        }
        else if ((mover.ObjectFlags & loop) != 0)
        {
            StopSoundChannel?.Invoke(mover.Id, mover.SoundChannel);
            mover.ObjectFlags &= ~loop;
        }
    }

    /// <summary>
    /// Builds the live actor for a supported Cact record. Type 0x60 never reaches this switch:
    /// <c>gLoadActorChunk.c:109-110</c> dispatches it to the deferred-scene path before entity
    /// creation (<see cref="PlaceDeferredSceneAssets"/>).
    /// </summary>
    internal IRegisteredMapObject? CreateMissionObject(EntityRecord record, int runtimeId)
    {
        switch (record.Type)
        {
            case Elevator.EntityType:
                var position = new Vec3(record.X, record.Y, record.Z);
                var lift = new Elevator(record, GroundHeight?.Invoke(position) ?? 0,
                    ResolveModel?.Invoke(record.Model()), runtimeId)
                {
                    ReadRider = slot => ReadElevatorRider?.Invoke(slot),
                    Remove = RemoveElevator,
                };
                // 80041488.c:120, 8006314C.c:36–47.
                if (_groundObjects.Count < 24)
                {
                    _groundElevators.Add(lift);
                    _groundObjects.Add(GroundObjectEntry.ForElevator(lift));
                }
                return lift;
            case PlacedProp.EntityType:
                var propPosition = new Vec3(record.X, record.Y, record.Z);
                var prop = new PlacedProp(record, GroundHeight?.Invoke(propPosition) ?? 0,
                    ResolveModel?.Invoke(record.Model()), runtimeId)
                {
                    Remove = RemovePlacedProp,
                };
                // gHandlePlacedPropMsg.c:86: gRegisterGroundObject(obj, obj->vA0), unconditional on
                // message 2. The entry reads the owner's flags live (func_8006320C:56), so the
                // active-set cull is seen without a stale copy. A full 24-slot table
                // (func_8006314C:36-47) leaves the prop live but unprobeable, as in retail.
                if (RegisterGroundObject(GroundObjectEntry.ForEntity(prop, prop.Model, prop.GroundKind, prop.GroundPose)))
                    _groundCulled.Add(prop);
                _placedProps.Add(prop);
                return prop;
            case MoverObject.EntityType:
                // gHandleMoverEntityMsg.c:42-43: message 2 is gInitMoverObject.
                var mover = new MoverObject(record, runtimeId, PlacementHeight, ResolveModel?.Invoke(record.Model()))
                {
                    Remove = RemoveMover,
                    StopSoundChannel = (id, channel) => StopSoundChannel?.Invoke(id, channel),
                    PlaySound = (id, sx, sz, channel) => PlayPositionalSound?.Invoke(id, sx, sz, channel),
                };
                // gInitMoverObject.c:195: option bit 4 registers the mover as ground object 0; the
                // entry reads the live pose (matrix, position, +0x5C centre and flags).
                if ((mover.Options & 4) != 0)
                    RegisterGroundObject(GroundObjectEntry.ForEntity(mover, mover.Model, 0, mover.GroundPose));
                _movers.Add(mover);
                return mover;
            case MountedTurretCarrier.EntityType:
                var carrier = new MountedTurretCarrier(record, runtimeId);
                ConfigureCarrier?.Invoke(carrier);
                carrier.OnMessage(2, 0, 0);
                return carrier;
            default:
                return null;
        }
    }

    private void RemoveElevator(Elevator lift)
    {
        int index = _groundElevators.IndexOf(lift);
        if (index >= 0)
        {
            // 80063194.c:51–59 replaces the removed entry with the tail.
            _groundElevators[index] = _groundElevators[^1];
            _groundElevators.RemoveAt(_groundElevators.Count - 1);
        }
        RemoveGroundObject(lift);
        if (!LiveObjects.Unregister(lift)) LiveObjects.Unregister(lift.Id);
    }


    private void RemoveMover(MoverObject mover)
    {
        // gHandleMoverEntityMsg.c:47-50: only option bit 4 owns a ground entry (80063194.c:51-59).
        if ((mover.Options & 4) != 0) RemoveGroundObject(mover);
        _movers.Remove(mover);
        RebuildSceneRenderProps();
        if (!LiveObjects.Unregister(mover)) LiveObjects.Unregister(mover.Id);
    }

    private void RemovePlacedProp(PlacedProp prop)
    {
        int index = _placedProps.IndexOf(prop);
        if (index >= 0)
        {
            // 80063194.c:51–59 replaces the removed entry with the tail.
            _placedProps[index] = _placedProps[^1];
            _placedProps.RemoveAt(_placedProps.Count - 1);
        }
        _groundCulled.Remove(prop);
        RemoveGroundObject(prop);
        RebuildSceneRenderProps();
        if (!LiveObjects.Unregister(prop)) LiveObjects.Unregister(prop.Id);
    }

    /// <summary>
    /// Optional factory callback invoked by <see cref="TrySpawnAtOwner"/> (func_800402DC:93) when
    /// the spawn gate passes. Parameters: (owner, column, row, arg2, arg4, batchSpawnActive) -&gt;
    /// retail spawn result (non-zero on success). Defaults to returning 1 when null. arg2 is the
    /// retire-footprint <see cref="RetireOwnerRecord"/> the C forwards to gCreateModelNode (parent)
    /// and gSpawnObjectFromTable (arg3); null for every non-retire spawn (8002A810.c:113).
    /// </summary>
    public Func<MapOccupancySubject?, byte, int, RetireOwnerRecord?, int, byte, int>? SpawnFactory { get; set; }

    /// <summary>
    /// Port of func_8003F79C (gInitMissionSpawnState, 8003F79C.c:44-69): clears all 256 slots of
    /// D_800A0C70, both 256-entry rows of D_800A7040 (and cell flags), D_8009F310, D_800A1070[0..6],
    /// clears D_8009F708, and allocates the 256-node deferral pool D_8009F70C.
    /// </summary>
    public void InitMissionSpawnState()
    {
        Array.Clear(_slotDescriptors);
        Array.Clear(_spawnRecordMap);
        Array.Clear(_spawnRecordCells);
        Array.Clear(_cellFlags);
        Array.Clear(_listHeads);
        Array.Clear(_bucketHeads);
        _pendingSpawnHead = null;
        SpawnTableRow = 0;
        LastLoadReplayedCount = 0;
        _deferredQueue.Clear();
        foreach (var node in _deferredSpawnNodes) node.IsLinked = false;
        _deferredSpawnNodes.Clear();
        _deferredSpawnRequests.Clear();
        _groundElevators.Clear();
        _groundObjects.Clear();
        _groundCulled.Clear();
        _placedProps.Clear();
        _sceneRenderProps.Clear();
        // The scene-node pool (D_8009F934) is refilled on level load, so no type-96 node survives a reload.
        _deferredSceneProps.Clear();
        HasDeferralPool = true;
        _deferredPoolRemaining = DeferredPoolCapacity;
    }

    /// <summary>
    /// Sets D_800A0C70[<paramref name="slot"/>].
    /// Retail writers verified across <c>src/game/*.c</c>: <c>func_8003BC7C</c>
    /// (<c>gSetSlotSpawnDescriptor</c>, <c>8003BC7C.c:46</c>) is the sole non-zero writer of
    /// <c>D_800A0C70</c>, with exactly two callers: <c>func_8003BDA0</c> (<c>Cact</c> type
    /// <c>0x5B</c>, <c>8003BDA0.c:41</c>) and <c>func_8003BFD0</c> (<c>Csfx</c> chunk type
    /// <c>0x5B</c>, <c>8003BFD0.c:94</c>).
    /// </summary>
    public void SetSlotDescriptor(byte slot, SlotSpawnDescriptor? descriptor) =>
        _slotDescriptors[slot] = descriptor;

    /// <summary>Reads D_800A0C70[<paramref name="slot"/>].</summary>
    public SlotSpawnDescriptor? GetSlotDescriptor(byte slot) => _slotDescriptors[slot];

    /// <summary>
    /// Port of <c>gSetSlotSpawnDescriptor</c> (<c>func_8003BC7C</c>, <c>8003BC7C.c:37-61</c>):
    /// parses a 0x30-byte <c>tACT</c> type-0x5B payload (starting at chunk + 8) and populates
    /// <c>D_800A0C70[data[0x14]]</c>.
    /// </summary>
    public bool SetSlotDescriptorFromChunk(ReadOnlySpan<byte> data)
    {
        if (data.Length < 0x30) return false;
        byte slot = data[0x14];
        byte overrideColumn = data[0x15];
        ushort slotFlags = BinaryPrimitives.ReadUInt16LittleEndian(data[0x16..]);
        byte columnKind = data[0x18];
        byte spawnColumn = data[0x19];
        var items = new SlotSpawnItem[5];
        for (int i = 0; i < 5; i++)
        {
            int o = 0x1C + i * 4;
            items[i] = new SlotSpawnItem(data[o], data[o + 1], data[o + 2], data[o + 3]);
        }
        _slotDescriptors[slot] = new SlotSpawnDescriptor(columnKind, spawnColumn, slotFlags, overrideColumn, items);
        return true;
    }

    /// <summary>
    /// Port of <c>gInstallSpawnRecord</c> (<c>func_8003C404</c>, <c>8003C404.c:55-69</c>):
    /// clears the low byte of <c>D_800A6578[SpawnTableRow][id]</c>, normalizes <c>+0x28/+0x2A</c>,
    /// and installs the record at <c>D_800A7040[SpawnTableRow][id]</c>.
    /// </summary>
    public SpawnRecordCell? InstallSpawnRecord(ReadOnlySpan<byte> data)
    {
        if (data.Length < 0x2C || (uint)SpawnTableRow >= SpawnGridRows) return null;
        byte type = data[0x04];
        int x = BinaryPrimitives.ReadInt32LittleEndian(data[0x08..]);
        int y = BinaryPrimitives.ReadInt32LittleEndian(data[0x0C..]);
        int z = BinaryPrimitives.ReadInt32LittleEndian(data[0x10..]);
        byte id = data[0x14];
        byte next = data[0x15];
        byte soundId = data[0x16];
        int unk20 = BinaryPrimitives.ReadInt32LittleEndian(data[0x20..]);
        int unk24 = BinaryPrimitives.ReadInt32LittleEndian(data[0x24..]);
        short unk28 = BinaryPrimitives.ReadInt16LittleEndian(data[0x28..]);
        short unk2A = BinaryPrimitives.ReadInt16LittleEndian(data[0x2A..]);
        ushort unk2E = data.Length >= 0x30 ? BinaryPrimitives.ReadUInt16LittleEndian(data[0x2E..]) : (ushort)0;
        short unk30 = data.Length >= 0x32 ? BinaryPrimitives.ReadInt16LittleEndian(data[0x30..]) : (short)0;
        ushort recordFlags = data.Length >= 0x34 ? BinaryPrimitives.ReadUInt16LittleEndian(data[0x32..]) : (ushort)0;
        short unk48 = data.Length >= 0x4A ? BinaryPrimitives.ReadInt16LittleEndian(data[0x48..]) : (short)0;

        // 8003C2A4.c:68,80-83: when flags bit 0 is set and the slot already has a bit-0 entry,
        // the registrars return early without overwriting D_800A7040.
        if ((recordFlags & 1) != 0
            && _spawnRecordCells[SpawnTableRow, id] is { } existing
            && (existing.RecordFlags & 1) != 0)
        {
            return null;
        }

        // 8003C404.c:57: clear low byte of D_800A6578[row][id].
        _cellFlags[SpawnTableRow, id] = (ushort)(_cellFlags[SpawnTableRow, id] & 0xFF00);
        // 8003C404.c:61-67: normalize unk28/unk2A.
        if (unk28 == 1) unk2A = 0;
        if (unk2A <= 0)
        {
            unk2A = 0;
            unk28 = -1;
        }

        var cell = new SpawnRecordCell
        {
            Type = type,
            X = x,
            Y = y,
            Z = z,
            Id = id,
            Next = next,
            SoundId = soundId,
            Unk20 = unk20,
            Unk24 = unk24,
            Unk28 = unk28,
            Unk2A = unk2A,
            Unk48 = unk48,
            RecordFlags = recordFlags,
            Unk2E = unk2E,
            Unk30 = unk30,
        };
        _spawnRecordCells[SpawnTableRow, id] = cell;
        _spawnRecordMap[SpawnTableRow, id] = 1;
        return cell;
    }

    /// <summary>Returns the <see cref="SpawnRecordCell"/> installed at D_800A7040[row][column], or null.</summary>
    public SpawnRecordCell? GetSpawnRecordCell(int row, byte column)
    {
        ValidateRow(row);
        return _spawnRecordCells[row, column];
    }

    /// <summary>
    /// Port of the <c>result->def->value = event->value</c> store of gWriteCellEventValue
    /// (<c>gWriteCellEventValue.c:59-61</c>) on the installed D_800A7040 record, i.e. the word
    /// gSpawnObjectFromTable.c:411-413 and gHandleObjectEventMessages.c:105 read back. The C only
    /// writes it when the spawned definition's kind byte (+0x04) is 0x5C.
    /// </summary>
    /// <returns>True when a kind-0x5C record of that cell received the value.</returns>
    public bool SetSpawnCellEventValue(int row, byte column, ushort value)
    {
        ValidateRow(row);
        var cell = _spawnRecordCells[row, column];
        if (cell is null || cell.Type != SpawnTableEntry.KindDomeMeshEffect) return false;
        cell.Unk2E = value;
        return true;
    }

    /// <summary>
    /// Port of <c>gParseCsfxChunks</c> (<c>func_8003BFD0</c>, <c>8003BFD0.c:44-117</c>): walks a
    /// <c>Csfx</c> SDAT chunk stream and dispatches types <c>0x56..0x5E</c> to update
    /// <see cref="SpawnTableRow"/>, <c>D_800A0C70</c> (<c>0x5B</c>), and <c>D_800A7040</c>.
    /// </summary>
    public bool ParseCsfxChunks(ReadOnlySpan<byte> payload)
    {
        int oldRow = SpawnTableRow;
        SpawnTableRow = 0;
        int offset = 0;
        while (offset + 13 <= payload.Length)
        {
            int size = (int)BinaryPrimitives.ReadUInt32LittleEndian(payload[(offset + 4)..]);
            if (size < 13 || offset + size > payload.Length) return false;
            var data = payload.Slice(offset + 8, size - 8);
            byte type = data[4];
            if (type < 0x56 || type > 0x5E) return false;
            switch (type)
            {
                case 0x56:
                    if (data.Length >= 0x18)
                        SpawnTableRow = BinaryPrimitives.ReadInt32LittleEndian(data[0x14..]);
                    break;
                case 0x5B:
                    SetSlotDescriptorFromChunk(data);
                    break;
                default:
                    InstallSpawnRecord(data);
                    break;
            }
            offset += size;
        }
        SpawnTableRow = oldRow;
        return true;
    }

    /// <summary>
    /// Loads <c>D_800A0C70</c> slot descriptors and <c>D_800A7040</c> spawn records from a mission
    /// archive's <c>Csfx</c> streams (<c>8003C110.c</c> -&gt; <c>8003BFD0.c</c>) and <c>Cact</c>
    /// definition chunks (<c>0x57..0x5E</c>, including <c>8003BDA0.c</c> for <c>0x5B</c>) in file
    /// order. Returns the number of descriptors and spawn records installed.
    /// </summary>
    public int LoadFromMission(ReadOnlySpan<byte> missionBytes)
    {
        int loaded = 0;
        for (int off = 0; off + 0x30 <= missionBytes.Length; off += 4)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[off..]) != TagShoc ||
                BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 0x10)..]) != TagShdr)
            {
                continue;
            }

            uint tag = BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 0x18)..]);
            if (tag != TagCsfx && tag != TagCact) continue;

            int headerLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 4)..]);
            if (headerLen < 0x30 || off + headerLen > missionBytes.Length) continue;
            uint reqId = BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 0x1C)..]);

            int pkt = off + headerLen;
            if (pkt + 4 <= missionBytes.Length &&
                BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[pkt..]) == TagFill)
            {
                pkt = (pkt / SectorStride + 1) * SectorStride;
            }
            if (pkt + 20 > missionBytes.Length ||
                BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[pkt..]) != TagShoc ||
                BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(pkt + 0x10)..]) != TagSdat)
            {
                continue;
            }
            int pktEnd = Math.Min(missionBytes.Length,
                pkt + (int)BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(pkt + 4)..]));
            if (pktEnd <= pkt + 20) continue;

            if (tag == TagCsfx)
            {
                // Retail streams Csfx across multiple 0x1000 SHOC/SDAT packets (with FILL block skips)
                // whose boundary can split individual tACT chunks; reassemble when a continuation follows.
                ReadOnlySpan<byte> csfxPayload = IsStreamedSdatContinuation(missionBytes, pktEnd)
                    ? AssembleStreamedSdatPayload(missionBytes, pkt)
                    : missionBytes.Slice(pkt + 20, pktEnd - (pkt + 20));
                if (ParseCsfxChunks(csfxPayload))
                    loaded++;
                continue;
            }

            // Cact: walk top-level SDAT section headers via func_80019C38 (gFindSectionPayload.c:40-60)
            // for the matching tACT chunk and handle definition types 0x57..0x5E (8004D6D4.c:103-145,
            // including func_8003BDA0 at gLoadActorDef5B.c:39-44 for 0x5B).
            var data = FindSectionPayloadMinus4(
                missionBytes.Slice(pkt + 20, pktEnd - (pkt + 20)), TagTact, reqId);
            if (data.Length >= 0x10)
            {
                byte type = data[4];
                if (type == 0x5B)
                {
                    if (SetSlotDescriptorFromChunk(data)) loaded++;
                }
                else if (type is >= 0x57 and <= 0x5E)
                {
                    if (InstallSpawnRecord(data) is not null) loaded++;
                }
            }
        }
        return loaded;
    }

    private static bool IsStreamedSdatContinuation(ReadOnlySpan<byte> missionBytes, int nextOffset)
    {
        if (nextOffset + 4 <= missionBytes.Length &&
            BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[nextOffset..]) == TagFill)
        {
            nextOffset = (nextOffset / SectorStride + 1) * SectorStride;
        }
        return nextOffset + 20 <= missionBytes.Length
            && BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[nextOffset..]) == TagShoc
            && BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(nextOffset + 0x10)..]) == TagSdat;
    }

    private static byte[] AssembleStreamedSdatPayload(ReadOnlySpan<byte> missionBytes, int firstPacket)
    {
        var buffer = new List<byte>();
        int p = firstPacket;
        while (p + 4 <= missionBytes.Length)
        {
            uint tag = BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[p..]);
            if (tag == TagFill)
            {
                p = (p / SectorStride + 1) * SectorStride;
                continue;
            }
            if (p + 20 > missionBytes.Length ||
                tag != TagShoc ||
                BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(p + 0x10)..]) != TagSdat)
            {
                break;
            }
            int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(p + 4)..]);
            int end = Math.Min(missionBytes.Length, p + len);
            if (end <= p + 20) break;
            buffer.AddRange(missionBytes.Slice(p + 20, end - (p + 20)));
            p = end;
        }
        return buffer.ToArray();
    }

    /// <summary>
    /// Port of <c>gFindSectionPayload</c> (<c>func_80019C38</c>, <c>gFindSectionPayload.c:40-60</c>):
    /// walks top-level section headers by advancing each section's +4 length word and returns the
    /// matching record slice starting at header + 8 (payload - 4, as passed by <c>func_8003BDA0</c>,
    /// <c>gLoadActorDef5B.c:41-42</c>, and <c>func_8004D6D4</c>, <c>gLoadActorChunk.c:103</c>).
    /// Managed deviation: on a miss or invalid section length, returns empty instead of C's
    /// out-of-range <c>end + 0xC</c> pointer so callers install nothing.
    /// </summary>
    private static ReadOnlySpan<byte> FindSectionPayloadMinus4(
        ReadOnlySpan<byte> sdatPayload, uint tag, uint sectionId)
    {
        // gFindSectionPayload.c:47-49: zero section ID immediately returns null.
        if (sectionId == 0) return ReadOnlySpan<byte>.Empty;

        int p = 0;
        while (p + 12 <= sdatPayload.Length)
        {
            uint entryTag = BinaryPrimitives.ReadUInt32LittleEndian(sdatPayload[p..]);
            int entryLen = BinaryPrimitives.ReadInt32LittleEndian(sdatPayload[(p + 4)..]);
            uint entryId = BinaryPrimitives.ReadUInt32LittleEndian(sdatPayload[(p + 8)..]);
            if (entryId == sectionId && entryTag == tag)
            {
                if (entryLen < 12 || entryLen > sdatPayload.Length - p)
                    return ReadOnlySpan<byte>.Empty;
                return sdatPayload.Slice(p + 8, entryLen - 8);
            }

            if (entryLen < 12 || entryLen > sdatPayload.Length - p)
                break;
            p += entryLen;
        }
        return ReadOnlySpan<byte>.Empty;
    }

    /// <summary>
    /// Optional random source for the slot-0 override of <see cref="SelectEntitySlotType"/>: retail
    /// calls func_80019668 and takes bit 0. Null (the default) keeps the override off, which is the
    /// behaviour of an RNG whose low bit is clear.
    /// </summary>
    public Func<int>? RandomSource { get; set; }

    /// <summary>
    /// Port of func_8003B4E0 (gSelectEntitySlotType): the <see cref="SlotSpawnItem.Unk0"/> byte of
    /// descriptor[<paramref name="slot"/>], with the random override to
    /// <see cref="SlotSpawnDescriptor.OverrideColumn"/> when the descriptor's flag bit 0 is clear,
    /// the slot is 0, the mode is non-zero and the RNG bit 0 is set.
    /// </summary>
    public byte SelectEntitySlotType(byte index, byte slot, bool mode)
    {
        var entry = _slotDescriptors[index];
        if (!entry.HasValue) return 0;
        if ((entry.Value.SlotFlags & 1) == 0 && slot == 0 && mode &&
            (RandomSource?.Invoke() & 1) == 1)
        {
            return entry.Value.OverrideColumn;
        }
        var items = entry.Value.Items;
        if (items is null || slot >= items.Count) return 0;
        return items[slot].Unk0;
    }

    /// <summary>
    /// Port of func_8003B5AC (gGetSlotSpawnByte): <see cref="SlotSpawnItem.Unk3"/> for mode 0,
    /// <see cref="SlotSpawnItem.Unk2"/> for mode 1 and every other mode, <see cref="SlotSpawnItem.Unk1"/>
    /// for mode 2, and 0 for mode 3 or a null descriptor.
    /// </summary>
    public byte GetSlotSpawnByte(byte index, byte slot, int mode)
    {
        var entry = _slotDescriptors[index];
        if (!entry.HasValue) return 0;
        var items = entry.Value.Items;
        if (items is null || slot >= items.Count) return 0;
        return mode switch
        {
            0 => items[slot].Unk3,
            2 => items[slot].Unk1,
            3 => 0,
            _ => items[slot].Unk2,
        };
    }

    /// <summary>
    /// Port of func_8003B898 (gSpawnEntitySlotTypes): registers an entity's map occupancy in one or
    /// more grid columns. Flag 0x40000 writes the entity's own column directly; otherwise a non-null
    /// descriptor is required: mode 0 spawns its column kind, other modes spawn one column per set
    /// mask bit through <see cref="SelectEntitySlotType"/> with the special variant (mode 2), falling
    /// back to slot 0 when no mask bit hit.
    /// </summary>
    /// <param name="index">Entity's D_800A0C70 index (+0x20, passed as first C argument).</param>
    /// <param name="entity">The entity taking occupancy; supplies id, type and links for the spawn bank.</param>
    /// <param name="arg2">The retire-footprint <see cref="RetireOwnerRecord"/> (C arg2), forwarded to
    /// <see cref="TrySpawnAtOwner"/>; null for the refresh and hover-impact spawns (8002A810.c:113).</param>
    /// <param name="flags">Five-bit column mask, <c>(+0x19 &gt;&gt; 3) &amp; 0x1E</c> at both call sites.</param>
    /// <param name="mode">0 for the single-entry column, 2 for the retire-footprint special.</param>
    public int SpawnEntitySlotTypes(byte index, MapOccupancySubject entity, RetireOwnerRecord? arg2, int flags, int mode)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if ((entity.Flags & MapOccupancySubject.SelfPositionedFlag) != 0)
        {
            return TrySpawnAtOwner(entity, (byte)entity.TableIndex, arg2,
                GetEntitySpawnBank(entity), 0);
        }
        var entry = _slotDescriptors[index];
        if (!entry.HasValue) return 0;
        if (mode == 0)
        {
            // struct Entry of 8003B898/8003B4E0: flags at +0x18, this column at +0x1A.
            if (entry.Value.OverrideColumn == 0) return 0;
            return TrySpawnAtOwner(entity, entry.Value.OverrideColumn, arg2, GetEntitySpawnBank(entity), 0);
        }
        bool special = mode == 2;
        bool found = false;
        int delivered = 0;
        for (byte i = 0; i < 5; i++)
        {
            if ((flags & 1) != 0)
            {
                byte column = SelectEntitySlotType(index, i, special);
                if (column != 0)
                {
                    delivered += TrySpawnAtOwner(entity, column, arg2, GetEntitySpawnBank(entity), 0);
                    found = true;
                }
            }
            flags >>= 1;
        }
        if (!found)
        {
            byte column = SelectEntitySlotType(index, 0, special);
            if (column != 0)
                delivered += TrySpawnAtOwner(entity, column, arg2, GetEntitySpawnBank(entity), 0);
        }
        return delivered;
    }

    /// <summary>
    /// Port of func_8003BAE4 (gRefreshEntitySlotSpawns): resolves the health quartile of the
    /// entity's s16 words at +0x1C/+0x1E and spawns one column per set mask bit through
    /// <see cref="GetSlotSpawnByte"/>, with the slot-0 fallback when no bit hit. A full-health
    /// entity (quartile 3) registers nothing, exactly like the C.
    /// </summary>
    /// <remarks>
    /// gRetireOwnedSpawnSlots (func_8003B6A4) walks the D_800A1070 spawn-slot lists, which the port
    /// does not model; there is nothing registered for it to retire, so that first call is dropped.
    /// </remarks>
    /// <param name="entity">The entity refreshing its occupancy; +0x20 selects the descriptor, the type byte the bank.</param>
    /// <param name="flags">Five-bit column mask, <c>(+0x19 &gt;&gt; 3) &amp; 0x1E</c> (8004CE04.c:61-63).</param>
    /// <param name="healthMaxWord">The two s16 words the C reads at entity +0x1C and +0x1E.</param>
    public int RefreshEntitySlotSpawns(MapOccupancySubject entity, int flags,
        (short Health, short Max) healthMaxWord)
    {
        ArgumentNullException.ThrowIfNull(entity);
        int type = LiveEntity.QuarterIndex(healthMaxWord.Health, healthMaxWord.Max);
        if (type == 3) return 0;

        int delivered = 0;
        bool found = false;
        BatchSpawnActive = 1;                                   // D_8009F31C raised for the placement
        for (byte i = 0; i < 5; i++)
        {
            if ((flags & 1) != 0)
            {
                byte column = GetSlotSpawnByte((byte)entity.TableIndex, i, type);
                if (column != 0)
                {
                    delivered += TrySpawnAtOwner(entity, column, null, GetEntitySpawnBank(entity), 0);
                    found = true;
                }
            }
            flags >>= 1;
        }
        if (!found)
        {
            byte column = GetSlotSpawnByte((byte)entity.TableIndex, 0, type);
            if (column != 0)
                delivered += TrySpawnAtOwner(entity, column, null, GetEntitySpawnBank(entity), 0);
        }
        BatchSpawnActive = 0;
        return delivered;
    }

    /// <summary>
    /// The occupancy view of a live entity the hooks hand over: +0x14 id, type byte, +0x20 slot and
    /// the +0x24 flag word. +0x08 is the runtime id in the entity layout, so it becomes the
    /// deferred-request owner word of func_800402DC:88. The +0xC0/+0xC8 links of
    /// func_8003BF50 have no live-entity counterpart, so the spawn bank stays 0 unless the type
    /// is 1 or 0x12.
    /// </summary>
    internal static (int X, int Y, int Z) LiveEntityPosition(LiveEntity entity) => entity switch
    {
        PlayerUnit p => (p.WorldX, p.WorldY, p.WorldZ),
        SpawnedCsacUnit u => (u.X, u.Y, u.Z),
        CactLinkedPropEntity c => (c.X, c.Y, c.Z),
        CactClassFiveEntity c5 => (c5.X, c5.Y, c5.Z),
        CaptureObjective o => (o.X, o.Y, o.Z),
        ObjectiveChildPart { Parent: { } p } => (p.X, p.Y, p.Z),
        _ => (entity.GroundPosition.X, entity.Coord?.Y ?? 0, entity.GroundPosition.Z),
    };

    private static MapOccupancySubject SubjectOf(LiveEntity entity)
    {
        var (x, y, z) = LiveEntityPosition(entity);
        return new MapOccupancySubject
        {
            Id = entity.RecordId,
            EntityType = unchecked((byte)entity.DispatchType),
            TableIndex = entity.SlotIndex,
            Flags = entity.Flags,
            DeferSpawnWord = entity.RuntimeId,
            X = x,
            Y = y,
            Z = z,
            LiveEntity = entity,
        };
    }

    /// <summary>
    /// <see cref="SpawnEntitySlotTypes(byte, MapOccupancySubject, RetireOwnerRecord?, int, int)"/> for the
    /// retire footprint hook <c>OnRetireFootprint(entity, record, mask)</c> (func_8003B898 mode 2): the
    /// <paramref name="record"/> the type-2 owner lends (8002A810.c:117-125) is forwarded as the C arg2,
    /// reaching gSpawnTypeAtOwner's placement/init consumers; null for a non-type-2/missing owner.
    /// </summary>
    public int SpawnEntitySlotTypes(LiveEntity entity, RetireOwnerRecord? record, int flags, int mode = 2) =>
        SpawnEntitySlotTypes(entity.SlotIndex, SubjectOf(entity), record, flags, mode);

    /// <summary>
    /// <see cref="RefreshEntitySlotSpawns(MapOccupancySubject, int, (short, short))"/> for the
    /// quartile hook <c>OnRefreshSlotSpawns(entity, mask)</c> (func_8003BAE4): the health words
    /// come from the live entity.
    /// </summary>
    public int RefreshEntitySlotSpawns(LiveEntity entity, int flags) =>
        RefreshEntitySlotSpawns(SubjectOf(entity), flags, (entity.Health, entity.MaxHealth));

    /// <summary>Sets D_800A7040[<paramref name="row"/>][<paramref name="column"/>] and clears its low flag byte (8003C404.c:57).</summary>
    public void SetSpawnCell(int row, byte column, int value)
    {
        ValidateRow(row);
        _spawnRecordMap[row, column] = value;
        _spawnRecordCells[row, column] = null;
        _cellFlags[row, column] = (ushort)(_cellFlags[row, column] & 0xFF00);
    }

    /// <summary>Reads D_800A7040[<paramref name="row"/>][<paramref name="column"/>].</summary>
    public int GetSpawnCell(int row, byte column)
    {
        ValidateRow(row);
        return _spawnRecordMap[row, column];
    }

    /// <summary>Sets the cell flag word read by func_8003B3D8 (D_800A6578) for (row, column).</summary>
    public void SetCellFlags(int row, byte column, ushort flags)
    {
        ValidateRow(row);
        _cellFlags[row, column] = flags;
    }

    /// <summary>Reads the cell flag word for (row, column).</summary>
    public ushort GetCellFlags(int row, byte column)
    {
        ValidateRow(row);
        return _cellFlags[row, column];
    }

    /// <summary>
    /// Port of func_8003B838 (gGetSpawnDescColumn): returns entry[0] of D_800A0C70[tableIndex],
    /// or 0 when tableIndex == 0, flags has bit 0x40000 set, or the slot is null.
    /// </summary>
    public byte GetSpawnDescColumn(MapOccupancySubject subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        if (subject.TableIndex == 0) return 0;
        if ((subject.Flags & MapOccupancySubject.SelfPositionedFlag) != 0) return 0;
        var entry = _slotDescriptors[subject.TableIndex];
        return entry.HasValue ? entry.Value.ColumnKind : (byte)0;
    }

    /// <summary>
    /// Port of func_8003B7D8 (gGetDestructionSpawnColumn): returns entry[1] of D_800A0C70[tableIndex],
    /// or 0 when tableIndex == 0, flags has bit 0x40000 set, or the slot is null.
    /// </summary>
    public byte GetDestructionSpawnColumn(MapOccupancySubject subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        if (subject.TableIndex == 0) return 0;
        if ((subject.Flags & MapOccupancySubject.SelfPositionedFlag) != 0) return 0;
        var entry = _slotDescriptors[subject.TableIndex];
        return entry.HasValue ? entry.Value.SpawnColumn : (byte)0;
    }

    /// <summary>
    /// Caller convenience matching func_8002C174: resolves <see cref="GetDestructionSpawnColumn"/>
    /// and substitutes <see cref="DefaultDestructionSpawnColumn"/> (0x5B) when the result is 0.
    /// </summary>
    public byte ResolveDestructionSpawnColumn(MapOccupancySubject subject)
    {
        byte column = GetDestructionSpawnColumn(subject);
        return column != 0 ? column : DefaultDestructionSpawnColumn;
    }

    /// <summary>
    /// Port of func_8003BF50 (gGetEntitySpawnBank): returns bank 1 for kind 1 or 0x12 directly,
    /// or when kind 7 links via +0xC0 to kind 0x12, or when kind 2/0x0F links via +0xC8 to kind
    /// 0x12; returns 0 otherwise.
    /// </summary>
    public static int GetEntitySpawnBank(MapOccupancySubject? subject)
    {
        if (subject is null) return 0;
        return subject.EntityType switch
        {
            1 or 0x12 => 1,
            7 => subject.LinkC0?.EntityType == 0x12 ? 1 : 0,
            2 or 0x0F => subject.LinkC8?.EntityType == 0x12 ? 1 : 0,
            _ => 0,
        };
    }

    /// <summary>
    /// Port of func_8003FA34 (gQueueOrApplyMapOccupancy): applies occupancy immediately when the
    /// deferral pool D_8009F70C is absent or D_8009FA00[0] is 4 or 0xD; otherwise checks
    /// func_8003B838 and prepends a node to the LIFO queue D_8009F708 if a pool node is available.
    /// Returns true when the registration was applied immediately, false when deferred or skipped.
    /// </summary>
    public bool QueueOrApplyMapOccupancy(MapOccupancySubject subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        if (!HasDeferralPool || ScreenState == ScreenStateImmediatePlay || ScreenState == ScreenStateImmediateAlt)
        {
            ApplyPrimaryOccupancy(subject);
            return true;
        }

        if (GetSpawnDescColumn(subject) != 0 && _deferredPoolRemaining > 0)
        {
            _deferredPoolRemaining--;
            _deferredQueue.Push(subject);
        }
        return false;
    }

    /// <summary>
    /// Port of func_8003BC0C (gSpawnEntityPrimaryType): refreshes an entity's map occupancy via
    /// its resolved column kind (func_8003B838) and spawn bank (func_8003BF50) through
    /// func_800402DC.
    /// </summary>
    public int ApplyPrimaryOccupancy(MapOccupancySubject subject)
    {
        ArgumentNullException.ThrowIfNull(subject);
        if (subject.TableIndex == 0) return 0;
        byte kind = GetSpawnDescColumn(subject);
        if (kind == 0) return 0;
        return TrySpawnAtOwner(subject, kind, null, GetEntitySpawnBank(subject), 0);
    }

    /// <summary>
    /// Port of func_800402DC (gSpawnTypeAtOwner): map-cell spawn gate.
    /// Rejects (returns 0) when D_800A7040[row][column] is 0. When (cellFlags &amp; 5) == 4, parks
    /// a deferred request if <paramref name="owner"/> and <c>owner.DeferSpawnWord</c> (+0x08) are
    /// non-zero and returns 0. Otherwise constructs/spawns via <see cref="SpawnFactory"/>.
    /// </summary>
    public int TrySpawnAtOwner(MapOccupancySubject? owner, byte column, RetireOwnerRecord? arg2, int row, int arg4)
    {
        ValidateRow(row);
        if (_spawnRecordMap[row, column] == 0) return 0;

        if ((_cellFlags[row, column] & 5) == 4)
        {
            if (owner is null) return 0;
            if (owner.DeferSpawnWord != 0)
                QueueDeferredSpawnRequest(column, row, owner);
            return 0;
        }

        return SpawnFactory is not null
            ? SpawnFactory(owner, column, row, arg2, arg4, BatchSpawnActive)
            : 1;
    }

    /// <summary>
    /// Port of <c>gQueueDeferredSpawnRequest</c> (<c>func_8003FD74</c>, <c>gQueueDeferredSpawnRequest.c:50-71</c>):
    /// allocates a request node, caches <c>owner.DeferSpawnWord</c> when <paramref name="owner"/> is non-null,
    /// and prepends it to <c>D_8009F30C</c> (<see cref="DeferredSpawnNodes"/> / <see cref="DeferredSpawnRequests"/>).
    /// </summary>
    public DeferredSpawnNode QueueDeferredSpawnRequest(
        byte column,
        int row,
        MapOccupancySubject? owner,
        DeferredSpawnPlacement? placement = null)
    {
        ValidateRow(row);
        int cachedId = owner?.CurrentDeferSpawnWord ?? 0;
        var node = new DeferredSpawnNode(column, row, owner, cachedId, placement)
        {
            IsLinked = true,
        };
        _deferredSpawnNodes.Insert(0, node);
        _deferredSpawnRequests.Insert(0, new DeferredSpawnRequest(column, row, owner, placement?.Arg3 ?? 0));
        return node;
    }

    /// <summary>
    /// Snapshot of the active objects currently linked in <c>D_800A1070[<paramref name="bucket"/>]</c>
    /// in head-to-tail traversal order.
    /// </summary>
    public IReadOnlyList<DeferredSpawnObjectNode> GetSpawnBucketNodes(int bucket)
    {
        if ((uint)bucket >= ListHeadCount)
            throw new ArgumentOutOfRangeException(nameof(bucket), $"Bucket must be 0..{ListHeadCount - 1}, got {bucket}.");
        var list = new List<DeferredSpawnObjectNode>();
        for (var node = _bucketHeads[bucket]; node is not null; node = node.Next)
            list.Add(node);
        return list;
    }

    /// <summary>
    /// Port of <c>gStreamDeferredSpawns</c> (<c>func_8003FF7C</c>, <c>gStreamDeferredSpawns.c:132-216</c>):
    /// walks <c>D_8009F30C</c> against the view ground anchors <c>(x, 0, z)</c>, unlinks/frees stale
    /// wrappers whose owner id changed, retires live nodes that left range via <see cref="RetireDeferredNodes"/>,
    /// and instantiates dormant nodes that entered range via <see cref="SpawnDeferredNode"/>.
    /// </summary>
    public void StreamDeferredSpawns(
        IReadOnlyList<(int X, int Z)> viewAnchors,
        Action<DeferredSpawnObjectNode>? onCreated = null,
        Action<DeferredSpawnObjectNode>? onRetired = null)
    {
        ArgumentNullException.ThrowIfNull(viewAnchors);

        int i = 0;
        while (i < _deferredSpawnNodes.Count)
        {
            var node = _deferredSpawnNodes[i];
            if ((uint)node.Row >= SpawnGridRows || _spawnRecordMap[node.Row, node.Column] == 0)
            {
                i++;
                continue;
            }

            (int X, int Y, int Z) pos;
            if (node.Owner is { } owner)
            {
                if (owner.CurrentDeferSpawnWord != node.CachedOwnerId)
                {
                    UnlinkDeferredNodeAt(i);
                    continue;
                }
                pos = owner.CurrentPosition;
            }
            else if (node.Placement is { } placement && (placement.Flags & 4) != 0)
            {
                pos = (placement.X, placement.Y, placement.Z);
            }
            else
            {
                var cell = _spawnRecordCells[node.Row, node.Column];
                pos = cell is not null ? (cell.X, cell.Y, cell.Z) : (0, 0, 0);
            }

            bool inRange = DeferredSpawnStreaming.IsInRange(pos, viewAnchors);
            if ((node.Flags & DeferredSpawnNode.LiveFlag) != 0)
            {
                if (!inRange)
                    RetireDeferredNodes(node, onRetired);
            }
            else
            {
                if (inRange)
                    SpawnDeferredNode(node, pos, viewAnchors, onCreated);
            }

            i++;
        }
    }

    /// <summary>
    /// Port of <c>gRunEntityWorldTick</c> (<c>func_8003F570</c>, <c>gRunEntityWorldTick.c:106-113</c>):
    /// runs <see cref="StreamDeferredSpawns"/> when <c>D_8009F30C</c> is non-empty, then drains
    /// <c>D_8009F314</c> into <c>D_800A1070[0..6]</c> via <c>gPrependSpawnNodeByKind</c>.
    /// </summary>
    public void StepDeferredSpawns(
        IReadOnlyList<(int X, int Z)> viewAnchors,
        Action<DeferredSpawnObjectNode>? onCreated = null,
        Action<DeferredSpawnObjectNode>? onRetired = null)
    {
        ArgumentNullException.ThrowIfNull(viewAnchors);
        if (_deferredSpawnNodes.Count > 0)
            StreamDeferredSpawns(viewAnchors, onCreated, onRetired);
        DrainPendingSpawns();
    }

    /// <summary>
    /// Port of <c>gRunEntityWorldTick.c:109-113</c>: drains <c>D_8009F314</c> (<c>gPendingSpawnList</c>)
    /// into <c>D_800A1070[0..6]</c> via <see cref="DeferredSpawnStreaming.PrependSpawnNodeByKind"/>.
    /// </summary>
    public void DrainPendingSpawns()
    {
        while (_pendingSpawnHead is not null)
        {
            var next = _pendingSpawnHead.Next;
            _pendingSpawnHead.Next = null;
            DeferredSpawnStreaming.PrependSpawnNodeByKind(_pendingSpawnHead, _bucketHeads);
            _pendingSpawnHead = next;
        }
        SyncListHeadCounts();
    }

    /// <summary>
    /// Port of <c>gRetireDeferredNodes</c> (<c>func_8003FE90</c>, <c>gRetireDeferredNodes.c:35-69</c>):
    /// unlinks every object in <c>D_800A1070[0..6]</c> owned by <paramref name="target"/>, sends callback
    /// message 10, and clears bit 0 of <paramref name="target"/>'s flags.
    /// </summary>
    public void RetireDeferredNodes(DeferredSpawnNode target, Action<DeferredSpawnObjectNode>? onRetired = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        DeferredSpawnStreaming.RetireDeferredNodes(target, _bucketHeads, node =>
        {
            OnDeferredObjectRetired?.Invoke(node);
            onRetired?.Invoke(node);
        });
        SyncListHeadCounts();
    }

    /// <summary>
    /// Port of <c>gSpawnDeferredNode</c> (<c>func_8003FE0C</c>, <c>gSpawnDeferredNode.c:55-68</c>):
    /// creates the <c>0x4C</c>-byte model anchor with <c>owner = node</c>, invokes
    /// <c>gSpawnObjectFromTable</c>, and sets bit 0 of <paramref name="node"/>'s flags on success.
    /// </summary>
    internal bool SpawnDeferredNode(
        DeferredSpawnNode node,
        (int X, int Y, int Z) position,
        IReadOnlyList<(int X, int Z)> viewAnchors,
        Action<DeferredSpawnObjectNode>? onCreated = null)
    {
        if ((uint)node.Row >= SpawnGridRows) return false;
        var cell = _spawnRecordCells[node.Row, node.Column];
        byte overrideFlag = cell is not null ? (byte)4 : (byte)0;
        var anchor = new DeferredSpawnModelAnchor(node, node.Column, node.Row, overrideFlag);
        if (!SpawnDeferredObjectFromTable(anchor, link: null, node.Column, node.Row, position, viewAnchors, depth: 0, onCreated))
            return false;

        node.Flags |= DeferredSpawnNode.LiveFlag;
        return true;
    }

    private bool SpawnDeferredObjectFromTable(
        DeferredSpawnModelAnchor anchor,
        DeferredSpawnObjectNode? link,
        byte column,
        int row,
        (int X, int Y, int Z) position,
        IReadOnlyList<(int X, int Z)> viewAnchors,
        int depth,
        Action<DeferredSpawnObjectNode>? onCreated)
    {
        if (_spawnRecordMap[row, column] == 0) return false;
        var cell = _spawnRecordCells[row, column];
        if (cell is null) return false;

        if ((_cellFlags[row, column] & 5) == 0 && !DeferredSpawnStreaming.IsInRange(position, viewAnchors))
            return false;

        if (!DeferredSpawnStreaming.IsSupportedKind(cell.Type))
            return false;

        byte flags10 = (byte)(_cellFlags[row, column] & 0xFF);
        if (row == 1) flags10 |= 2;

        var spawned = new DeferredSpawnObjectNode
        {
            Column = column,
            Row = row,
            Kind = cell.Type,
            SoundId = cell.SoundId,
            Flags10 = flags10,
            Owner = anchor,
            Depth = depth,
            Position = position,
            Next = _pendingSpawnHead,
        };
        _pendingSpawnHead = spawned;
        OnDeferredObjectCreated?.Invoke(spawned);
        onCreated?.Invoke(spawned);

        if (link is not null && link.Column == column && (_spawnRecordCells[row, link.Column]?.Next ?? 0) == 0)
            return true;
        if (cell.Unk24 != 0) return true;
        if (cell.Next == 0) return true;
        if ((cell.RecordFlags & 0x800) != 0) return true;
        if (depth >= SlotTableSize) return true;

        SpawnDeferredObjectFromTable(anchor, spawned, cell.Next, row, position, viewAnchors, depth + 1, onCreated);
        return true;
    }

    private void UnlinkDeferredNodeAt(int index)
    {
        var node = _deferredSpawnNodes[index];
        node.IsLinked = false;
        _deferredSpawnNodes.RemoveAt(index);
        _deferredSpawnRequests.RemoveAt(index);
    }

    private void SyncListHeadCounts()
    {
        for (int i = 0; i < ListHeadCount; i++)
        {
            int count = 0;
            for (var node = _bucketHeads[i]; node is not null; node = node.Next)
                count++;
            _listHeads[i] = count;
        }
    }

    /// <summary>
    /// Final step of <c>gInitEntityBase</c> (<c>8002A5F4.c:167</c>): queues or immediately applies
    /// map occupancy for a freshly initialized <see cref="LiveEntity"/> via
    /// <see cref="QueueOrApplyMapOccupancy"/>.
    /// </summary>
    public bool QueueOrApplyEntityOccupancy(LiveEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return QueueOrApplyMapOccupancy(SubjectOf(entity));
    }

    /// <summary>
    /// Port of <c>gMarkSpawnRecordChains</c> (<c>func_8003C590</c>, <c>8003C590.c:49-162</c>) and
    /// <c>gMarkSpawnCycleFlags</c> (<c>func_8003C500</c>, <c>8003C500.c:37-56</c>): walks installed
    /// <c>D_800A7040[row][1..255]</c> chains and ORs bit 2 (<c>0x4</c>) into <c>D_800A6578</c>
    /// (<c>func_8003C4C4</c>) for qualifying nodes and closed cycles.
    /// </summary>
    public void MarkSpawnRecordChains(int row)
    {
        ValidateRow(row);
        Span<short> table = stackalloc short[SlotTableSize];
        table.Clear();

        for (int i = 1; i < SlotTableSize; i++)
        {
            if (_spawnRecordCells[row, i] is null) continue;
            if (table[i] != 0) continue;
            if ((_cellFlags[row, i] & 4) != 0) continue;

            byte current = (byte)i;
            while (current != 0)
            {
                var cell = _spawnRecordCells[row, current];
                if (cell is null) break;
                if (table[current] == 0) table[current] = (short)i;

                bool mark = cell.Unk28 == 0 && cell.Unk2A > 0;
                if (!mark)
                {
                    bool typeOk = cell.Type switch
                    {
                        0x5C => cell.Unk48 == 0,
                        0x57 or 0x58 or 0x59 => true,
                        _ => false,
                    };
                    mark = typeOk && cell.Unk20 == 0;
                }
                if (mark) _cellFlags[row, current] |= 4;

                if (cell.Next != 0)
                {
                    if (_spawnRecordCells[row, cell.Next] is null) break;
                    if (table[cell.Next] == i)
                    {
                        table[current] = 0;
                        MarkSpawnCycleFlags((byte)i, current, row);
                        break;
                    }
                }
                current = cell.Next;
            }
        }
    }

    private void MarkSpawnCycleFlags(byte startColumn, byte stopId, int row)
    {
        // 8003C500.c:50-55: follow cell->next from startColumn, setting flag 4 on each successor
        // until cell->id == stopId. Guard against malformed cycles lacking stopId.
        byte col = startColumn;
        for (int guard = 0; guard <= SlotTableSize; guard++)
        {
            var cell = _spawnRecordCells[row, col];
            if (cell is null) break;
            col = cell.Next;
            _cellFlags[row, col] |= 4;
            if (cell.Id == stopId) break;
        }
    }

    /// <summary>
    /// Port of func_8003FAD4 (gFinishLevelLoad, 8003FAD4.c:76-104) chain marking, replay, and pool
    /// teardown: runs <see cref="MarkSpawnRecordChains"/> on banks 0 and 1 (:81-82), walks the LIFO
    /// queue D_8009F708 newest-first calling func_8003BC0C per node (:84-87), then releases the
    /// deferral pool D_8009F70C and clears both pool and list (:89, :97-98).
    /// Returns the number of queued nodes replayed.
    /// </summary>
    public int FinishLevelLoad()
    {
        MarkSpawnRecordChains(0);
        MarkSpawnRecordChains(1);

        int replayed = 0;
        while (_deferredQueue.Count > 0)
        {
            var subject = _deferredQueue.Pop();
            ApplyPrimaryOccupancy(subject);
            replayed++;
        }

        LastLoadReplayedCount = replayed;
        HasDeferralPool = false;
        _deferredPoolRemaining = 0;
        return replayed;
    }

    /// <summary>Broadcasts a message over the registered live actors.</summary>
    public int BroadcastMessage(int message, int arg2, int arg3) => LiveObjects.BroadcastMessage(message, arg2, arg3);

    /// <summary>Per-frame message-6 broadcast over <see cref="LiveObjects"/> (func_8004CD6C).</summary>
    public int BroadcastMessage6(int dt) => LiveObjects.BroadcastMessage6(dt);

    private static void ValidateRow(int row)
    {
        if ((uint)row >= SpawnGridRows)
            throw new ArgumentOutOfRangeException(nameof(row), $"Spawn grid row must be 0 or 1, got {row}.");
    }
}
