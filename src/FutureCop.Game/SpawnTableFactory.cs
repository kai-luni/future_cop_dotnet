using System.Buffers.Binary;

namespace FutureCop.Game;

/// <summary>Result of one <see cref="SpawnTableFactory.SpawnTypeAtOwner"/> call.</summary>
public enum SpawnAtOwnerOutcome
{
    /// <summary>D_800A7040[row][column] is empty (<c>gSpawnTypeAtOwner.c:81-83</c>).</summary>
    NoRecord,
    /// <summary>The cell's <c>(flags &amp; 5) == 4</c> deferral (<c>gSpawnTypeAtOwner.c:84-92</c>).</summary>
    Deferred,
    /// <summary>gSpawnObjectFromTable failed: player-distance gate or a kind without constructor.</summary>
    Rejected,
    /// <summary>The object (and possibly its child chain) was created.</summary>
    Created,
    /// <summary>
    /// A deferred request of an owner with an id, instantiated by the same frame's
    /// gStreamDeferredSpawns pass because the owner lies within range (see remarks of
    /// <see cref="SpawnTableFactory"/>). This is the object, not the value the C's caller sees:
    /// <c>gSpawnTypeAtOwner.c:84-91</c> returns 0 on the arm that parks the request, so a caller that
    /// reads the result - <c>gWriteCellEventValue.c:58-60</c> is the only one - must treat this like
    /// <see cref="Deferred"/>. Only <see cref="Created"/> is the returned object of :93-95.
    /// </summary>
    Streamed,
}

/// <summary>
/// One object gSpawnObjectFromTable created: its spawn type (table column), bank, definition and
/// recursion depth (0 for the requested type, 1.. for the child chain).
/// </summary>
public readonly record struct SpawnedTableObject(byte Type, int Row, SpawnTableRecord Record, int Depth,
    PeriodicParticleEmitter? PeriodicEmitter = null, short NodeWidth = 0, Kind59GlowActor? GlowActor = null)
{
    /// <summary>The object's <c>soundId11</c>, the definition's <c>+0x16</c> byte (gInitSpawnMotionState.c:94).</summary>
    public byte SoundId => SpawnCreationSound.SoundIdOf(Record.Payload);
}

/// <summary>
/// The creation decisions of gSpawnTypeAtOwner (<c>func_800402DC</c>) and gSpawnObjectFromTable
/// (<c>func_8003E984</c>) over the mission's D_800A7040 spawn table: which objects a request
/// creates, so their creation sounds (<see cref="SpawnCreationSound"/>) play exactly for those.
/// </summary>
/// <remarks>
/// <para>
/// Ported in retail order: the empty-cell return and the <c>(flags &amp; 5) == 4</c> deferral of
/// <c>gSpawnTypeAtOwner.c:81-92</c>; then <c>gSpawnObjectFromTable.c</c>'s empty-definition return
/// (<c>:287-289</c>), the player-distance gate for cells whose flag byte has neither bit 0 nor bit 2
/// (<c>:299-313</c>: some view ground anchor <c>(x, 0, z)</c> within gVectorLength3D 0x1FFFF of the
/// object), the constructor switch where kind 0x5B and unknown kinds create nothing
/// (<c>:315-345</c>), and the child chain (<c>:486-502</c>): unless the link test hits, the
/// definition's <c>+0x24</c> word is non-zero, its child type <c>+0x15</c> is zero or its
/// <c>+0x32</c> flags carry 0x800, the child type is spawned recursively with the new object as link.
/// </para>
/// <para>
/// Not modelled: the constructors' own pool failures, and the object's resolved world position of
/// gBuildNodePlacement / gResolveNodeTransform (<c>:296-297</c>), which adds the definition's
/// placement offset; the gate and the child use the request's position instead.
/// </para>
/// <para>
/// A deferred cell with an owner whose id is set is parked by gQueueDeferredSpawnRequest
/// (<c>gSpawnTypeAtOwner.c:88-90</c>) and the call answers 0. The fire paths that request it run in
/// the entity message 6 (<c>gRunSoloSessionFrame.c:180</c>), and the same frame's
/// gRunEntityWorldTick (<c>:183</c>) runs gStreamDeferredSpawns (<c>func_8003FF7C</c>), which
/// instantiates the request through gSpawnDeferredNode when the owner's <c>+0x50</c> position lies
/// within gVectorLength3D 0x1FFFF of a view anchor (<c>gStreamDeferredSpawns.c:179-207</c>);
/// gSpawnObjectFromTable then skips its own distance gate because the cell carries bit 2. The port
/// runs that first stream pass at the request (<see cref="SpawnAtOwnerOutcome.Streamed"/>); the later
/// despawn and respawn of a live node whose owner leaves and re-enters range are handled by the
/// registry's <see cref="DeferredSpawnStreaming"/> pass rather than this sound-only table. Without an
/// owner the request is dropped (<c>:85-87</c>).
/// </para>
/// </remarks>
public sealed class SpawnTableFactory
{
    /// <summary>The gate of <c>gSpawnObjectFromTable.c:306</c>: gVectorLength3D(diff) &lt;= 0x1FFFF.</summary>
    public const int PlayerRange = 0x1FFFF;

    private readonly Dictionary<(int Row, byte Column), SpawnTableRecord> _records = new();
    // D_800A7040 presence and the D_800A6578 flag grid, through the ported gInstallSpawnRecord
    // (func_8003C404) and gMarkSpawnRecordChains (func_8003C590) of the registry.
    private readonly MapObjectRegistry _table = new();
    private readonly List<PeriodicParticleEmitter> _pendingPeriodicEmitters = new();
    private readonly List<Kind59GlowActor> _pendingGlowActors = new();

    /// <summary>Shared global particle counter, frame counter, and packet-pool guard state.</summary>
    public PeriodicParticlePoolState ParticlePoolState { get; } = new();

    /// <summary>Allocator/detail-gate override for <see cref="PeriodicParticleEmitter.Allocate"/>.</summary>
    public IPeriodicEmitterMemory? EmitterMemory { get; set; }

    /// <summary>PRNG handed to newly constructed <see cref="PeriodicParticleEmitter"/> instances.</summary>
    public Func<uint> Random { get; set; } = () => 0u;

    /// <summary>Optional listener notified whenever a kind-<c>0x5E</c> emitter is created and initialized.</summary>
    public Action<PeriodicParticleEmitter>? OnPeriodicEmitterSpawned { get; set; }

    /// <summary>Optional listener notified whenever a kind-<c>0x59</c> glow actor is created and initialized.</summary>
    public Action<Kind59GlowActor>? OnGlowActorSpawned { get; set; }

    /// <summary>Emitters created by <see cref="SpawnTypeAtOwner"/> since the last <see cref="DrainPendingPeriodicEmitters"/> call.</summary>
    public IReadOnlyList<PeriodicParticleEmitter> PendingPeriodicEmitters => _pendingPeriodicEmitters;

    /// <summary>Kind-<c>0x59</c> glow actors created by <see cref="SpawnTypeAtOwner"/> since the last <see cref="DrainPendingGlowActors"/> call.</summary>
    public IReadOnlyList<Kind59GlowActor> PendingGlowActors => _pendingGlowActors;

    /// <summary>Drains all pending kind-<c>0x5E</c> emitters queued by <see cref="SpawnTypeAtOwner"/>.</summary>
    public PeriodicParticleEmitter[] DrainPendingPeriodicEmitters()
    {
        if (_pendingPeriodicEmitters.Count == 0) return Array.Empty<PeriodicParticleEmitter>();
        var result = _pendingPeriodicEmitters.ToArray();
        _pendingPeriodicEmitters.Clear();
        return result;
    }

    /// <summary>Drains all pending kind-<c>0x59</c> glow actors queued by <see cref="SpawnTypeAtOwner"/>.</summary>
    public Kind59GlowActor[] DrainPendingGlowActors()
    {
        if (_pendingGlowActors.Count == 0) return Array.Empty<Kind59GlowActor>();
        var result = _pendingGlowActors.ToArray();
        _pendingGlowActors.Clear();
        return result;
    }

    /// <summary>
    /// Installs <paramref name="records"/> in order with gInstallSpawnRecord (a later record of the
    /// same cell replaces the earlier one unless both carry <c>+0x32</c> bit 0, 8003C2A4.c:68,80-83;
    /// the cell's low flag byte is cleared, 8003C404.c:57), then marks the chains of both banks
    /// with gMarkSpawnRecordChains as gFinishLevelLoad does (8003FAD4.c:81-82).
    /// </summary>
    public SpawnTableFactory(IEnumerable<SpawnTableRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        foreach (var record in records)
        {
            if ((uint)record.Row >= MapObjectRegistry.SpawnGridRows) continue;
            _table.SpawnTableRow = record.Row;
            if (_table.InstallSpawnRecord(record.Payload) is not null)
                _records[(record.Row, record.Column)] = record;
        }
        _table.SpawnTableRow = 0;
        for (int row = 0; row < MapObjectRegistry.SpawnGridRows; row++)
            _table.MarkSpawnRecordChains(row);
    }

    /// <summary>
    /// Both banks of the mission's standalone spawn-record stream (<see cref="EnemySpawnTable"/>),
    /// the complete runtime D_800A7040. (<see cref="MapObjectRegistry.LoadFromMission"/> installs only
    /// the Csfx/Cact-embedded records, so its flag grid lacks most of these cells.)
    /// </summary>
    public static SpawnTableFactory FromMission(ReadOnlySpan<byte> mission)
    {
        var records = new List<SpawnTableRecord>();
        for (int row = 0; row < MapObjectRegistry.SpawnGridRows; row++)
            records.AddRange(EnemySpawnTable.ScanBankRecords(mission, row));
        return new SpawnTableFactory(records);
    }

    /// <summary>
    /// The radial contact blast of <c>gSpawnObjectFromTable.c:411-413</c>: every object whose record
    /// carries a non-zero +0x2E strength and a positive +0x30 radius runs
    /// gApplyRadialContactDamage (func_800410BC) at the spawn point with D_8009F374 as the source
    /// record. The level wires this to <see cref="RadialContactDamage.Apply"/>.
    /// </summary>
    public Action<(int X, int Y, int Z), int, int>? OnRadialContact { get; set; }

    /// <summary>D_800A7040[<paramref name="row"/>][<paramref name="column"/>] as installed, or null.</summary>
    public SpawnRecordCell? GetCell(int row, byte column) => _table.GetSpawnRecordCell(row, column);

    /// <summary>
    /// The <c>result->def->value</c> store of gWriteCellEventValue (<c>gWriteCellEventValue.c:59-61</c>)
    /// on the shared bank record, so the spawn path of <see cref="SpawnTypeAtOwner"/> and the
    /// event readers see the written word.
    /// </summary>
    public bool SetCellEventValue(byte column, int row, ushort value) =>
        _table.SetSpawnCellEventValue(row, column, value);

    /// <summary>func_8003B3D8: the D_800A6578 flag word of a cell.</summary>
    public ushort GetCellFlags(int row, byte column) => _table.GetCellFlags(row, column);

    /// <summary>Writes the flag word of a cell (the runtime writers gAttachPartEffect / gAttachNearPlayerEffect).</summary>
    public void SetCellFlags(int row, byte column, ushort flags) => _table.SetCellFlags(row, column, flags);

    /// <summary>D_800A7040[<paramref name="row"/>][<paramref name="column"/>], or null.</summary>
    public SpawnTableRecord? Resolve(int row, byte column) =>
        _records.TryGetValue((row, column), out var record) ? record : null;

    /// <summary>
    /// gSpawnTypeAtOwner (<c>gSpawnTypeAtOwner.c:79-95</c>) followed by gSpawnObjectFromTable:
    /// appends every created object (the requested one first, then its child chain) to
    /// <paramref name="created"/>.
    /// </summary>
    /// <param name="column">The spawn type.</param>
    /// <param name="row">The bank (gGetEntitySpawnBank of the owner).</param>
    /// <param name="position">The object position the gate measures (see remarks).</param>
    /// <param name="viewAnchors">gGetViewGroundAnchor(i) for i &lt; gPlayerCount: the (x, z) pairs.</param>
    /// <param name="created">Receives the created objects.</param>
    /// <param name="owner">The +0x50 position of the owner entity when the call has an owner with a
    /// non-zero id (the shot of an owner spawn, the player), else null.</param>
    /// <param name="ownerBlock">The 3x3 basis of the owner's transform block, in 16.16, when the
    /// call has an owner: the block <c>gGetObjectTransform</c> (<c>func_8003D9C4</c>) walks to
    /// through the anchor node the C builds here (<c>gCreateModelNode.c:175-181</c>), i.e. the arm
    /// instance of a muzzle spawn or the shot's flight basis. Recorded on the created
    /// <see cref="PeriodicParticleEmitter"/> so its point-tile draw can cull and rotate by it
    /// (<c>gDrawObjectPointTiles.c:57-106</c>).</param>
    /// <param name="anchorScale">
    /// The owner's <c>gCreateModelNode</c> scale halfword <c>p-&gt;unk3C</c> (<c>((s16 *)p)[0x1E]</c>,
    /// <c>gCreateModelNode.c:228-236</c>): <c>*(s32 *)(owner + 0x28 + 0x40) &gt;&gt; 4</c>, i.e. the
    /// owner's <c>ModelInstance.radius &gt;&gt; 4</c> (<c>FrameBounds[InstanceFrame][6]</c>) when
    /// <paramref name="owner"/> carries a model instance, or <c>0x100</c> without an owner.
    /// </param>
    public SpawnAtOwnerOutcome SpawnTypeAtOwner(byte column, int row, (int X, int Y, int Z) position,
        IReadOnlyList<(int X, int Z)> viewAnchors, List<SpawnedTableObject> created,
        (int X, int Y, int Z)? owner = null, int[]? ownerBlock = null, short? anchorScale = null)
    {
        ArgumentNullException.ThrowIfNull(viewAnchors);
        ArgumentNullException.ThrowIfNull(created);
        if (Resolve(row, column) is null) return SpawnAtOwnerOutcome.NoRecord; // :81-83
        short? effectiveScale = anchorScale ?? (owner is null ? (short)0x100 : null);
        if ((GetCellFlags(row, column) & 5) == 4)
        {
            // :84-92: no owner returns 0 (:85-87); an owner with an id parks the request (:88-90) and
            // the call returns 0 as well, so the result of this arm is null in the C. The frame's
            // stream pass instantiates the parked request at the owner when it is in range (see
            // remarks), which is what Streamed reports.
            if (owner is not { } at || !InRange(at, viewAnchors)) return SpawnAtOwnerOutcome.Deferred;
            return SpawnObjectFromTable(column, row, at, viewAnchors, null, 0, created, hasOwner: true,
                    ownerBlock, effectiveScale)
                ? SpawnAtOwnerOutcome.Streamed : SpawnAtOwnerOutcome.Rejected;
        }
        return SpawnObjectFromTable(column, row, position, viewAnchors, null, 0, created,
                hasOwner: owner is not null, ownerBlock, effectiveScale)
            ? SpawnAtOwnerOutcome.Created : SpawnAtOwnerOutcome.Rejected;
    }

    /// <summary>
    /// True for <see cref="SpawnAtOwnerOutcome.Created"/> and <see cref="SpawnAtOwnerOutcome.Streamed"/>,
    /// i.e. "an object of this request exists in the frame". A caller that consumes the value
    /// gSpawnTypeAtOwner returns compares against <see cref="SpawnAtOwnerOutcome.Created"/> instead.
    /// </summary>
    public static bool IsCreated(SpawnAtOwnerOutcome outcome) =>
        outcome is SpawnAtOwnerOutcome.Created or SpawnAtOwnerOutcome.Streamed;

    /// <summary>
    /// The player-distance gate of <c>gSpawnObjectFromTable.c:299-313</c>: skipped when the cell's
    /// flag byte has bit 0 or bit 2, otherwise some anchor <c>(x, 0, z)</c> must lie within
    /// gVectorLength3D <see cref="PlayerRange"/> of the object - the middle component of the
    /// anchor is 0 (gGetViewGroundAnchor), so the object's full y enters the length.
    /// </summary>
    public static bool DistanceGatePasses(ushort cellFlags, (int X, int Y, int Z) position,
        IReadOnlyList<(int X, int Z)> viewAnchors)
    {
        if (((byte)cellFlags & 5) != 0) return true;
        return InRange(position, viewAnchors);
    }

    /// <summary>
    /// Port of <c>gApplySpawnTypeFlags</c> (<c>func_8003B3F8</c>, <c>gApplySpawnTypeFlags.c:38-44</c>):
    /// returns the newly created object's <c>+0x10</c> flags byte with the selected spawn cell's
    /// first flag byte ORed in - only when <c>D_800A7040[row][column]</c> holds a record, so a decoy
    /// record in the other row leaves the byte alone.
    /// </summary>
    /// <param name="flags10">The object's <c>+0x10</c> flags byte before the call.</param>
    /// <param name="cellFlags">The cell's D_800A6578 flag word as the port keeps it.</param>
    /// <param name="recordPresent"><c>gSpawnRecordMap[row][column] != 0</c>.</param>
    /// <remarks>
    /// The C cell is a four-byte word (<c>u8 gSpawnTypeFlags[][0x100][4]</c>) and the OR reads only
    /// byte [0]; the port keeps the cell as a sixteen-bit flag word
    /// (<see cref="MapObjectRegistry.GetCellFlags"/>), whose low byte is that same byte [0]. The C
    /// masks its <c>u32 column</c> with <c>0xFF</c> before the lookup, which the port's byte column
    /// already guarantees.
    /// </remarks>
    public static byte ApplySpawnTypeFlags(byte flags10, ushort cellFlags, bool recordPresent) =>
        recordPresent ? (byte)(flags10 | (byte)(cellFlags & 0xFF)) : flags10;

    /// <summary>True when ground anchor <c>(ax, 0, az)</c> lies within gVectorLength3D <see cref="PlayerRange"/> of <paramref name="position"/>.</summary>
    public static bool IsWithinGroundRange((int X, int Y, int Z) position, (int X, int Z) anchor) =>
        Mech.MechMath.VectorLength3D(unchecked(position.X - anchor.X), position.Y, unchecked(position.Z - anchor.Z)) <= PlayerRange;

    /// <summary>Some anchor <c>(x, 0, z)</c> within gVectorLength3D <see cref="PlayerRange"/> of the position.</summary>
    public static bool IsInPlayerRange((int X, int Y, int Z) position, IReadOnlyList<(int X, int Z)> viewAnchors)
    {
        ArgumentNullException.ThrowIfNull(viewAnchors);
        bool found = false;
        foreach (var anchor in viewAnchors)
        {
            if (IsWithinGroundRange(position, anchor))
                found = true;
        }
        return found;
    }

    private static bool InRange((int X, int Y, int Z) position, IReadOnlyList<(int X, int Z)> viewAnchors) =>
        IsInPlayerRange(position, viewAnchors);

    /// <summary>
    /// Raw halfword <c>*o16</c> selected by <c>gBuildNodePlacement.c:196-214</c> / <c>:232-250</c>
    /// before the zero/negative scale replacement of <c>:254-262</c>.
    /// </summary>
    public static short RawNodeWidth(SpawnTableRecord source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Kind switch
        {
            SpawnTableEntry.KindDomeMeshEffect => S16(source.Payload, 0x4C),       // :197-199, :233-235
            0x5D => S16(source.Payload, 0x36),                                     // :200-202, :236-238
            PeriodicParticleEmitter.KindByte => S16(source.Payload, 0x50),         // :203-205, :239-241
            SpawnTableEntry.KindEmitter or 0x58 or 0x59 => S16(source.Payload, 0x34), // :206-210, :242-246
            _ => 0,                                                                // :211-213, :247-249
        };
    }

    /// <summary>
    /// Port of <c>gBuildNodePlacement.c:254-262</c>: replaces a zero width with
    /// <c>((s16 *)p)[0x1E]</c> (<paramref name="anchorScale"/>) and a negative width with
    /// <c>(anchorScale * -rawWidth) &gt;&gt; 12</c> (or <c>0x100</c> when <paramref name="anchorScale"/>
    /// is null, <c>:259-261</c>).
    /// </summary>
    public static short BuildNodeWidth(short rawWidth, short? anchorScale)
    {
        if (rawWidth == 0)
            return anchorScale ?? 0;                                               // :254-255
        if (rawWidth < 0)
            return anchorScale is { } scale
                ? unchecked((short)((scale * -rawWidth) >> 12))                    // :257-258
                : (short)0x100;                                                    // :259-261
        return rawWidth;
    }

    /// <summary>
    /// Full <c>gBuildNodePlacement</c> width (<c>*o16</c> written to <c>object-&gt;unk12</c> at
    /// <c>gSpawnObjectFromTable.c:380</c>), including template inheritance from <paramref name="linkWidth"/>
    /// when <c>flags32 &amp; 8</c> is set (<c>gBuildNodePlacement.c:176-190</c>).
    /// </summary>
    public static short BuildNodeWidth(SpawnTableRecord source, short? anchorScale, short? linkWidth = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (linkWidth is { } width && (Flags32(source) & 8) != 0)
            return width;                                                          // :176-191
        return BuildNodeWidth(RawNodeWidth(source), anchorScale);
    }

    private bool SpawnObjectFromTable(byte type, int row, (int X, int Y, int Z) position,
        IReadOnlyList<(int X, int Z)> viewAnchors, SpawnedTableObject? link, int depth,
        List<SpawnedTableObject> created, bool hasOwner, int[]? ownerBlock = null,
        short? anchorScale = null)
    {
        if (Resolve(row, type) is not { } source) return false; // :287-289
        if (!DistanceGatePasses(GetCellFlags(row, type), position, viewAnchors)) return false; // :299-313
        // :315-345: kinds 0x57..0x5A and 0x5C..0x5E have constructors; 0x5B and anything else fail.
        if (source.Kind is not (0x57 or 0x58 or 0x59 or 0x5A or 0x5C or 0x5D or 0x5E)) return false;
        // :296 / :380: gBuildNodePlacement resolves work.half before construction and stores it in object->unk12.
        short nodeWidth = BuildNodeWidth(source, anchorScale, link?.NodeWidth);
        PeriodicParticleEmitter? periodicEmitter = null;
        if (source.Kind == PeriodicParticleEmitter.KindByte)
        {
            periodicEmitter = SpawnPeriodicEmitter(type, row, source, position, hasOwner, ownerBlock);
            if (periodicEmitter is null) return false;
        }
        // gSpawnObjectFromTable.c:319-320,347-386: construct the kind-0x59 glow actor (including its
        // func_80019668 jitter draws at gCreateKind59Actor.c:173-183,193-197) and run message 0
        // BEFORE radial contacts (:411-413) and recursive child constructors (:500).
        Kind59GlowActor? glowActor = null;
        if (source.Kind == Kind59GlowActor.SpawnKind)
        {
            glowActor = SpawnKind59Actor(type, row, source, position, nodeWidth, hasOwner, ownerBlock);
            if (glowActor is null) return false;
        }
        var spawned = new SpawnedTableObject(type, row, source, depth, periodicEmitter, nodeWidth, glowActor);
        // :411-417: the record's +0x2E is the strength of the radial contact blast the new object
        // runs at its own position and +0x30 its radius (gApplyRadialContactDamage, func_800410BC,
        // with D_8009F374 as the source record). A non-positive radius sends the object message 9
        // instead, which the kind handlers forward to gHandleObjectEventMessages: that needs the
        // table objects' func24 chain, which the port does not keep, so the message-9 branch has
        // no consumer here.
        if (_table.GetSpawnRecordCell(row, type) is { Unk2E: not 0 } cell && cell.Unk30 > 0)
            OnRadialContact?.Invoke(position, cell.Unk2E, cell.Unk30);
        // :419-421 links the object, :424-478 plays its sound - before the child chain below.
        created.Add(spawned);
        if (periodicEmitter is not null)
        {
            _pendingPeriodicEmitters.Add(periodicEmitter);
            OnPeriodicEmitterSpawned?.Invoke(periodicEmitter);
        }
        if (glowActor is not null)
        {
            _pendingGlowActors.Add(glowActor);
            OnGlowActorSpawned?.Invoke(glowActor);
        }

        // :486-499. The link test compares the link's own type and its unk06, which
        // gInitSpawnMotionState.c:93 copies from the definition's child byte +0x15.
        if (link is { } parent && parent.Record.Column == type && parent.Record.ChildColumn == 0) return true;
        if (I32(source.Payload, 0x24) != 0) return true;
        byte child = source.ChildColumn;
        if (child == 0) return true;
        if ((Flags32(source) & 0x800) != 0) return true;
        // No shipped bank carries a child cycle (all 15 CW/PA archives checked, chains end within
        // six levels); the bound only keeps a malformed table from recursing without end.
        if (depth >= MapObjectRegistry.SlotTableSize) return true;
        // :500: gSpawnObjectFromTable(parent, object, childType, 0, arg4). Every created object of
        // the request keeps the same parent (<c>object->parent1C = parent</c>, :353-356), so the
        // child chain shares the owner block.
        SpawnObjectFromTable(child, row, position, viewAnchors, spawned, depth + 1, created, hasOwner,
            ownerBlock, anchorScale);
        return true;
    }

    private PeriodicParticleEmitter? SpawnPeriodicEmitter(byte type, int row, SpawnTableRecord source,
        (int X, int Y, int Z) position, bool hasOwner, int[]? ownerBlock)
    {
        var def = PeriodicEmitterDefinition.FromPayload(source.Payload);
        if (def is null) return null;
        if (_table.GetSpawnRecordCell(row, type) is { } cell)
        {
            def.Unk28 = unchecked((sbyte)cell.Unk28);
            def.Unk2A = unchecked((ushort)cell.Unk2A);
        }
        var emitter = PeriodicParticleEmitter.Allocate(def, EmitterMemory, ParticlePoolState);
        if (emitter is null) return null;

        emitter.Row = row;
        emitter.Column = type;
        // :348-350: gApplySpawnTypeFlags(object, type, arg4) merges the selected cell's first flag
        // byte into the new object's +0x10, then row 1 sets bit 1. Both run right after the
        // constructor and before the init callback.
        emitter.Flags10 = ApplySpawnTypeFlags(emitter.Flags10, GetCellFlags(row, type),
            Resolve(row, type) is not null);
        if (row == 1) emitter.Flags10 |= 2;
        emitter.WorldPosition = position;
        emitter.Matrix[9] = position.X;
        emitter.Matrix[10] = position.Y;
        emitter.Matrix[11] = position.Z;
        emitter.Random = Random;
        emitter.HasOwner = hasOwner;
        if (hasOwner && ownerBlock is { Length: >= 9 } basis)
        {
            emitter.UpdateOwnerBlock(basis, position.X, position.Y, position.Z);
        }
        else if (hasOwner)
        {
            // gGetObjectTransform returns the owner's block, never an identity at the world origin.
            // A caller that supplies no basis still carries the owner position - the position the
            // spawn placed the object at - with the identity rotation, so the point-tile cull of
            // gDrawObjectPointTiles.c:62-83 measures the owner position, the same point the
            // object position +0x28..0x30 gave before the owner block existed.
            emitter.OwnerBlock[9] = position.X;
            emitter.OwnerBlock[10] = position.Y;
            emitter.OwnerBlock[11] = position.Z;
        }

        if (emitter.OnMessage(0, ParticlePoolState) == 0)
        {
            emitter.OnMessage(10, ParticlePoolState);
            return null;
        }
        return emitter;
    }

    private Kind59GlowActor? SpawnKind59Actor(byte type, int row, SpawnTableRecord source,
        (int X, int Y, int Z) position, short nodeWidth, bool hasOwner, int[]? ownerBlock)
    {
        var actor = new Kind59GlowActor(source, Random);
        actor.Row = row;
        actor.Column = type;
        // gSpawnObjectFromTable.c:348-350: merge cell flags + row-1 bit before message 0.
        actor.Flags10 = ApplySpawnTypeFlags(actor.Flags10, GetCellFlags(row, type),
            Resolve(row, type) is not null);
        if (row == 1) actor.Flags10 |= 2;
        // gSpawnObjectFromTable.c:380: object->unk12 = work.half (gBuildNodePlacement).
        actor.Unk12 = nodeWidth;
        actor.HasOwner = hasOwner;
        if (hasOwner && ownerBlock is { Length: >= 9 } basis)
        {
            actor.UpdateOwnerBlock(basis, position.X, position.Y, position.Z);
            // gBuildNodePlacement.c:285-298,326-341: when parent-relative bit 0x100 is clear and
            // rotate-by-parent bit 4 is set, the placement basis copies the owner's 3x3 basis.
            if ((actor.Flags1A & 0x100) == 0 && (actor.Flags1A & 4) != 0)
                Array.Copy(basis, actor.Matrix, 9);
        }
        else if (hasOwner)
        {
            actor.UpdateOwnerPosition(position.X, position.Y, position.Z);
        }

        // gBuildNodePlacement.c:295-325 / gResolveNodeTransform.c:57-71: parent-relative nodes
        // keep local offset in Matrix[9..11] (added to OwnerBlock[9..11] at draw time); world-space
        // nodes store their spawn position in Matrix[9..11].
        if (hasOwner && (actor.Flags1A & 0x100) != 0)
        {
            actor.Matrix[9] = 0;
            actor.Matrix[10] = 0;
            actor.Matrix[11] = 0;
        }
        else
        {
            actor.Matrix[9] = position.X;
            actor.Matrix[10] = position.Y;
            actor.Matrix[11] = position.Z;
        }

        // gSpawnObjectFromTable.c:383-386: message 0 (gHandleActor59Msg); teardown on failure.
        if (actor.OnMessage(0, ParticlePoolState) == 0)
        {
            actor.OnMessage(10, ParticlePoolState);
            return null;
        }
        return actor;
    }

    private static short S16(byte[] payload, int offset) => payload.Length >= offset + 2
        ? BinaryPrimitives.ReadInt16LittleEndian(payload.AsSpan(offset)) : (short)0;

    private static ushort Flags32(SpawnTableRecord record) => record.Payload.Length >= 0x34
        ? BinaryPrimitives.ReadUInt16LittleEndian(record.Payload.AsSpan(0x32)) : (ushort)0;

    private static int I32(byte[] payload, int offset) => payload.Length >= offset + 4
        ? BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(offset)) : 0;
}
