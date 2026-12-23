using System.Buffers.Binary;
using FutureCop.Assets;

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
    /// <param name="placementAnchor">
    /// The anchor node <c>gCreateModelNode</c> built for the call, when it carries no holder at
    /// <c>+0x34</c>: its basis and position (<see cref="PeriodicPlacementAnchor"/>). Set, the created
    /// kind-<c>0x5E</c> emitter resolves its <c>+0x34</c> matrix through the no-holder path of
    /// <see cref="BuildNodePlacementBlock"/> (<c>gBuildNodePlacement.c:300-353</c>) instead of keeping
    /// the port's owner-synced approximation; null keeps the holder-path behavior, whose position
    /// resolves through <c>gResolveModelEffectPoint</c> and is not ported.
    /// </param>
    public SpawnAtOwnerOutcome SpawnTypeAtOwner(byte column, int row, (int X, int Y, int Z) position,
        IReadOnlyList<(int X, int Z)> viewAnchors, List<SpawnedTableObject> created,
        (int X, int Y, int Z)? owner = null, int[]? ownerBlock = null, short? anchorScale = null,
        PeriodicPlacementAnchor? placementAnchor = null)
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
                    ownerBlock, effectiveScale, placementAnchor)
                ? SpawnAtOwnerOutcome.Streamed : SpawnAtOwnerOutcome.Rejected;
        }
        return SpawnObjectFromTable(column, row, position, viewAnchors, null, 0, created,
                hasOwner: owner is not null, ownerBlock, effectiveScale, placementAnchor)
            ? SpawnAtOwnerOutcome.Created : SpawnAtOwnerOutcome.Rejected;
    }

    /// <summary>
    /// gUpdateSpawnNodeLifecycle.c:63-75 passes the existing anchor and current object directly to
    /// gSpawnObjectFromTable, bypassing gSpawnTypeAtOwner's owner deferral.
    /// </summary>
    internal bool SpawnLifecycleChild(Kind59GlowActor actor, byte column,
        IReadOnlyList<(int X, int Z)> viewAnchors, List<SpawnedTableObject> created)
    {
        if (actor.SpawnRecord is not { } record) return false;
        int row = (actor.Flags10 >> 1) & 1;
        var link = new SpawnedTableObject(actor.Column, row, record, 0, NodeWidth: unchecked((short)actor.Unk12), GlowActor: actor);
        var position = actor.HasOwner
            ? (actor.OwnerBlock[9], actor.OwnerBlock[10], actor.OwnerBlock[11])
            : actor.SpawnAnchorPosition;
        return SpawnObjectFromTable(column, row, position, viewAnchors, link, 0, created,
            actor.HasOwner, actor.HasOwner ? actor.OwnerBlock[..9] : actor.SpawnAnchorBasis,
            actor.SpawnAnchorScale, actor.SpawnPlacementAnchor);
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

    /// <summary>
    /// The identity basis <c>D_8009AA38</c> (<c>gIdentityMatrix</c>) the source-less anchor carries
    /// when its message block sets no basis flag (<c>gCreateModelNode.c:185-211</c>).
    /// </summary>
    private static readonly int[] IdentityBasis = { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 };

    /// <summary>
    /// Port of the no-holder path of <c>gBuildNodePlacement</c> (<c>func_8003DB70</c>): resolves the
    /// twelve-word placement block - the nine-word basis in <c>out[0..8]</c> and the position in
    /// <c>out[9..11]</c> - that the spawn copies over the object's <c>+0x34</c> matrix
    /// (<c>gSpawnObjectFromTable.c:296,:368-381</c>) and that message 1 rewrites before the periodic
    /// burst (<c>gHandlePeriodicEffect.c:84</c>). Applies when the anchor node carries no holder at
    /// <c>+0x34</c> (the <c>s1 == 0</c> arm of <c>gBuildNodePlacement.c:300-341</c> plus the
    /// <c>LDefault</c> basis arm at <c>:343-353</c>); the holder path resolves the position through
    /// <c>gResolveModelEffectPoint</c> (<c>gBuildNodePlacement.c:263-298</c>,
    /// <c>gResolveModelEffectPoint.c:65-95</c>) and is not ported.
    /// </summary>
    /// <param name="def">The spawn record (<c>o</c>).</param>
    /// <param name="anchorBasis">The anchor's nine-word 16.16 basis <c>p-&gt;w[1..9]</c> at
    /// <c>+0x04</c> (<see cref="IdentityBasis"/> when the message block sets no basis flag).</param>
    /// <param name="anchorPosition">The anchor's position <c>p-&gt;w[10..12]</c> at <c>+0x28..+0x30</c>.</param>
    /// <param name="random">The PRNG behind the negative-angle draws (<c>func_80019668</c>).</param>
    /// <param name="linkMatrix">The link object's twelve-word <c>+0x34</c> block (<c>x[13..24]</c>) for
    /// the <c>flags &amp; 8</c> template copy at <c>gBuildNodePlacement.c:176-191</c>; null on the
    /// message-1 call, which passes <c>x = 0</c>.</param>
    public static int[] BuildNodePlacementBlock(PeriodicEmitterDefinition def, int[] anchorBasis,
        (int X, int Y, int Z) anchorPosition, Func<uint> random, int[]? linkMatrix = null)
    {
        ArgumentNullException.ThrowIfNull(def);
        ArgumentNullException.ThrowIfNull(anchorBasis);
        ArgumentNullException.ThrowIfNull(random);
        if (anchorBasis.Length < 9) throw new ArgumentException("An anchor basis has nine words.", nameof(anchorBasis));

        // gBuildNodePlacement.c:176-191: with a link and flags & 8 the whole block comes from the link.
        if (linkMatrix is { Length: >= 12 } link && (def.Flags32 & 8) != 0)
        {
            var copied = new int[12];
            Array.Copy(link, copied, 12);
            return copied;
        }

        var block = new int[12];
        ushort flags = def.Flags32;

        // Position, the s1 == 0 arm (gBuildNodePlacement.c:300-325). flags & 1 jumps to L4D8 ahead of
        // the 0x100 arm (:301-302); parent-relative records keep the rot_a offset alone (:306-309).
        if ((flags & 1) != 0)
        {
            block[9] = anchorPosition.X;
            block[10] = anchorPosition.Y;
            block[11] = anchorPosition.Z;
        }
        else if ((flags & 0x100) != 0)
        {
            if (!BuildPlacementOffset(def, random, block, 9))
            {
                block[9] = 0;
                block[10] = 0;
                block[11] = 0;
            }
        }
        else if (BuildPlacementOffset(def, random, block, 9))
        {
            block[9] = unchecked(block[9] + anchorPosition.X);
            block[10] = unchecked(block[10] + anchorPosition.Y);
            block[11] = unchecked(block[11] + anchorPosition.Z);
        }
        else
        {
            block[9] = anchorPosition.X;
            block[10] = anchorPosition.Y;
            block[11] = anchorPosition.Z;
        }

        // Basis (:326-341 under flags & 0x104, else the LDefault arm :343-353).
        var rotation = new int[9];
        if ((flags & 0x104) != 0)
        {
            if (BuildPlacementRotation(def, random, rotation))
            {
                // :332-334: gGteLoadRotation(p->w + 1); gGteTransformWords(&m2, out, 3) - the record
                // rotation transformed by the anchor basis (func_80010820 + func_8001006C, ported as
                // ScriptRender.Compose; the translation words stay zero here).
                var composed = ScriptRender.Compose(new Gte.Mat(rotation, 0, 0, 0),
                    new Gte.Mat(anchorBasis, 0, 0, 0));
                Array.Copy(composed.W, block, 9);
            }
            else
            {
                // :335-340: rot_b answered 0, so the anchor basis is copied verbatim.
                Array.Copy(anchorBasis, block, 9);
            }
            return block;
        }
        if (BuildPlacementRotation(def, random, rotation))
        {
            Array.Copy(rotation, block, 9);
        }
        else
        {
            Array.Copy(IdentityBasis, block, 9);                                  // :345-353 D_8009AA38
        }
        return block;
    }

    /// <summary>
    /// Port of <c>rot_a</c> (<c>gBuildNodePlacement.c:90-122</c>, asm <c>8003DE70-8003DF54</c>): when
    /// the record's scale halfword at <c>+0x1C</c> is non-zero, builds
    /// <c>gBuildRotationMatrix(a, -b, 0)</c> from the angle halfwords at <c>+0x18</c>/<c>+0x1A</c> -
    /// a negative angle draws <c>func_80019668() % -angle</c> - and writes the scaled third row
    /// <c>((m[6..8] &gt;&gt; 4) * scale) &gt;&gt; 8</c> at <paramref name="offset"/> of
    /// <paramref name="destination"/>. Returns false when the scale is zero (no draw is made).
    /// </summary>
    private static bool BuildPlacementOffset(PeriodicEmitterDefinition def, Func<uint> random,
        int[] destination, int offset)
    {
        int scale = def.Unk1C;
        if (scale == 0) return false;
        int a = def.Unk18;
        int b = def.Unk1A;
        if (a < 0) a = (int)(random() % (uint)(-a));
        if (b < 0) b = (int)(random() % (uint)(-b));
        var m = new int[9];
        Mech.MechWalker.RotationMatrix(a, -b, 0, m);
        destination[offset] = unchecked(((m[6] >> 4) * scale) >> 8);
        destination[offset + 1] = unchecked(((m[7] >> 4) * scale) >> 8);
        destination[offset + 2] = unchecked(((m[8] >> 4) * scale) >> 8);
        return true;
    }

    /// <summary>
    /// Port of <c>rot_b</c> (<c>gBuildNodePlacement.c:124-153</c>, asm <c>8003E050-8003E064</c>): kind
    /// <c>0x5C</c> reads the angle halfwords at <c>+0x3C</c>/<c>+0x3E</c>, kind <c>0x5E</c> those at
    /// <c>+0x48</c>/<c>+0x4A</c>, any other kind returns false. A negative angle draws
    /// <c>func_80019668() % -angle</c>; <c>a == 0</c> with <c>b == 0x400</c> returns false; otherwise
    /// builds <c>gBuildRotationMatrix(a, 0x400 - b, 0)</c>.
    /// </summary>
    private static bool BuildPlacementRotation(PeriodicEmitterDefinition def, Func<uint> random, int[] matrix)
    {
        short a, b;
        switch (def.Kind)
        {
            case 0x5C:
                a = def.Unk3C;
                b = def.Unk3E;
                break;
            case PeriodicParticleEmitter.KindByte:
                a = unchecked((short)def.Unk48);
                b = unchecked((short)def.Unk4A);
                break;
            default:
                return false;
        }
        if (a < 0) a = (short)(random() % (uint)(-a));
        if (b < 0) b = (short)(random() % (uint)(-b));
        if (a == 0 && b == 0x400) return false;
        Mech.MechWalker.RotationMatrix(a, 0x400 - b, 0, matrix);
        return true;
    }

    private bool SpawnObjectFromTable(byte type, int row, (int X, int Y, int Z) position,
        IReadOnlyList<(int X, int Z)> viewAnchors, SpawnedTableObject? link, int depth,
        List<SpawnedTableObject> created, bool hasOwner, int[]? ownerBlock = null,
        short? anchorScale = null, PeriodicPlacementAnchor? placementAnchor = null)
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
            periodicEmitter = SpawnPeriodicEmitter(type, row, source, position, hasOwner, ownerBlock,
                placementAnchor, link?.PeriodicEmitter?.Matrix ?? link?.GlowActor?.Matrix);
            if (periodicEmitter is null) return false;
        }
        // gSpawnObjectFromTable.c:319-320,347-386: construct the kind-0x59 glow actor (including its
        // func_80019668 jitter draws at gCreateKind59Actor.c:173-183,193-197) and run message 0
        // BEFORE radial contacts (:411-413) and recursive child constructors (:500).
        Kind59GlowActor? glowActor = null;
        if (source.Kind == Kind59GlowActor.SpawnKind)
        {
            glowActor = SpawnKind59Actor(type, row, source, position, nodeWidth, hasOwner, ownerBlock,
                link?.PeriodicEmitter?.Matrix ?? link?.GlowActor?.Matrix);
            if (glowActor is null) return false;
            glowActor.SpawnFactory = this;
            glowActor.SpawnRecord = source;
            glowActor.SpawnAnchorPosition = position;
            glowActor.SpawnAnchorBasis = ownerBlock;
            glowActor.SpawnAnchorScale = anchorScale;
            glowActor.SpawnPlacementAnchor = placementAnchor;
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
        if (link is { } parent && parent.Record.Column == type
            && (parent.GlowActor?.Unk06 ?? parent.Record.ChildColumn) == 0) return true;
        if (I32(source.Payload, 0x24) != 0) return true;
        byte child = source.ChildColumn;
        if (child == 0) return true;
        if ((Flags32(source) & 0x800) != 0) return true;
        // No shipped bank carries a child cycle (all 15 CW/PA archives checked, chains end within
        // six levels); the bound only keeps a malformed table from recursing without end.
        if (depth >= MapObjectRegistry.SlotTableSize) return true;
        // :500: gSpawnObjectFromTable(parent, object, childType, 0, arg4). Every created object of
        // the request keeps the same parent (<c>object->parent1C = parent</c>, :353-356), so the
        // child chain shares the owner block and the anchor.
        SpawnObjectFromTable(child, row, position, viewAnchors, spawned, depth + 1, created, hasOwner,
            ownerBlock, anchorScale, placementAnchor);
        return true;
    }

    private PeriodicParticleEmitter? SpawnPeriodicEmitter(byte type, int row, SpawnTableRecord source,
        (int X, int Y, int Z) position, bool hasOwner, int[]? ownerBlock,
        PeriodicPlacementAnchor? placementAnchor, int[]? linkMatrix)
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
        if (placementAnchor is { } anchor)
        {
            // gSpawnObjectFromTable.c:368-381: the twelve-word block gBuildNodePlacement resolved into
            // work.matrix is copied over the object's +0x34 matrix before message 0 runs; message 0
            // then writes the object position +0x28..+0x30 from the anchor (gHandlePeriodicEffect.c:72-79).
            emitter.PlacementAnchor = anchor;
            int[] block = BuildNodePlacementBlock(def, anchor.Basis, (anchor.X, anchor.Y, anchor.Z),
                Random, linkMatrix);
            Array.Copy(block, emitter.Matrix, 12);
        }
        else
        {
            emitter.Matrix[9] = position.X;
            emitter.Matrix[10] = position.Y;
            emitter.Matrix[11] = position.Z;
        }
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
        (int X, int Y, int Z) position, short nodeWidth, bool hasOwner, int[]? ownerBlock, int[]? linkMatrix)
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

        // gBuildNodePlacement.c:176-191 and gSpawnObjectFromTable.c:368-386:
        // copy the linked template before message 0 resolves the actor's transform.
        if (linkMatrix is not null && (Flags32(source) & 8) != 0)
            Array.Copy(linkMatrix, actor.Matrix, 12);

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
