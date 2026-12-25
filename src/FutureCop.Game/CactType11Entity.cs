using System.Buffers.Binary;
using FutureCop.Assets;

namespace FutureCop.Game;

/// <summary>
/// A live animated type-11 actor spawned from a <c>Cact</c> mission record at load time
/// (<c>gLoadActorChunk</c> <c>8004D6D4.c:145-164</c> -&gt; <c>gSpawnQueuedEntityAndGetId</c> -&gt;
/// <c>gHandleType11EntityMessages</c> <c>8002DEA8.c</c>): placed by <c>gInitType11Entity</c>
/// (<c>8002DC94.c:146-187</c>), ticked by message 6 (<c>8002DEA8.c:91-96</c>), and drawn at the
/// tracked frame in the unit pass (<c>gEntityBaseHandler.c:83-87</c>).
/// </summary>
public sealed class CactType11Entity : LiveEntity, ICsacNodeId, IEntityCommandTarget
{
    /// <summary>Retail dispatch type byte routed to <c>gHandleType11EntityMessages</c> (<c>8002AE54.c:72-73</c>).</summary>
    public const int EntityType = 11;

    private CactType11Entity(
        EntityRecord record,
        Model model,
        UnitAnimation animation,
        int x,
        int y,
        int z,
        int[] basis)
    {
        Record = record;
        Model = model;
        Animation = animation;
        X = x;
        Y = y;
        Z = z;
        Basis = basis;
        // gInitEntityBase (8002A5F4.c:118,120): the live team/group bytes at obj +0x18/+0x17,
        // seeded from tACT +0x1C/+0x1D; the 0x42/0x43 command arms write them afterwards
        // (gDispatchQueuedEntityCommands.c:145-150).
        Team18 = (byte)record.Team;
        Group17 = (byte)record.U8(0x1D);

        // gInitEntityBase (8002A5F4.c:108-138)
        DamageScript = record.Scripts.ElementAtOrDefault(0);
        RetireScript = record.Scripts.ElementAtOrDefault(1);
        FrameScript = record.Scripts.ElementAtOrDefault(2); // gInitEntityBase.c:107-110
        Health = MaxHealth = unchecked((short)record.Health);
        Word1A = unchecked((short)record.U16(0x1A));
        Flags19 = (byte)Math.Max(15, record.U8(0x1F));
        SlotIndex = (byte)record.U8(0x20);
        Flags = record.Flags & 0xFFBFFFFFu;
        if ((Flags & IgnoreHitsFlag) != 0) Flags |= RetiredFlag;
        // gInitEntityBase seeds the model UV offset bytes from the spawn record
        // (8002A5F4.c:116-117); the type-11 handler draws with them through
        // gEntityBaseHandler (gEntityBaseHandler.c:83-87 -> gSubmitModelWithUvOffset.c:62-67).
        Uv92 = (byte)record.U8(0x22);
        Uv93 = (byte)record.U8(0x23);

        // gInitType11Entity.c:185-186: transform frame-0 3DBB bound centre into obj +0x5C.
        Coord = CollisionCoord.FromModel(X, Y, Z, model, animation.Frame, basis);
    }

    internal static CactType11Entity? Create(
        EntityRecord record,
        Func<int, Model?> resolveModel,
        Func<int, int, int, int> querySurfaceHeight,
        Func<int> nextRandom)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(resolveModel);
        ArgumentNullException.ThrowIfNull(querySurfaceHeight);
        ArgumentNullException.ThrowIfNull(nextRandom);

        if (record is not { Container: EntityContainer.Cact, Type: EntityType, Source.Length: >= 0x2C })
            return null;

        if ((record.U8(0x25) & 1) != 0)
            return null;

        if (resolveModel(record.Model()) is not { } model
            || model.AnimationClips.Count == 0
            || !model.Vertices.TryGetValue(1, out var vertices)
            || vertices.Count == 0)
        {
            return null;
        }

        // gInitType11Entity.c:146-180: default field set (+0x24 selector, +0x25 flag, +0x26 yaw, +0x28 lift).
        int mode = unchecked((sbyte)record.U8(0x24));
        int rank = mode == 0 ? -1 : mode == 1 ? -2 : mode - 2;                 // :153-161
        int lift = BinaryPrimitives.ReadInt32LittleEndian(record.Source.AsSpan(0x28));
        int y = unchecked(querySurfaceHeight(record.X, record.Z, rank) + lift); // :162
        var (sin, cos) = RetailAngles.SinCos(record.U16(0x26));                // :171-180
        var basis = new[] { cos, 0, -sin, 0, 0x10000, 0, sin, 0, cos };

        // gInitType11Entity.c:182-184: gSetAnimClipTable(model->anim, animTrack, 1, 0).
        var animation = new UnitAnimation(model.AnimationClips, nextRandom);
        return new CactType11Entity(record, model, animation, record.X, y, record.Z, basis);
    }

    /// <summary>Original <c>Cact</c> mission record.</summary>
    public EntityRecord Record { get; }

    /// <summary>Resolved Cobj model (<c>obj +0x28</c>).</summary>
    public Model Model { get; }

    /// <summary>Animation track at <c>obj +0xA0</c> and frame at <c>+0xAC</c>.</summary>
    public UnitAnimation Animation { get; }

    /// <summary>World X (<c>obj +0x50</c>).</summary>
    public int X { get; }

    /// <summary>Ground-placed world Y (<c>obj +0x54</c>).</summary>
    public int Y { get; }

    /// <summary>World Z (<c>obj +0x58</c>).</summary>
    public int Z { get; }

    /// <summary>Yaw rotation basis at <c>obj +0x2C</c> (<c>gInitType11Entity.c:171-180</c>).</summary>
    public int[] Basis { get; }

    /// <summary>
    /// Team byte (<c>obj +0x18</c>, from <c>tACT +0x1C</c>), live: the 0x43 command arm writes it
    /// (gDispatchQueuedEntityCommands.c:148-150) and the message-12 selector-8 query reads it.
    /// </summary>
    public int Team => Team18;

    /// <summary>
    /// Group byte (<c>obj +0x17</c>, from <c>tACT +0x1D</c>), live: the 0x42 command arm writes it
    /// (gDispatchQueuedEntityCommands.c:145-147) and the message-12 selector-7 query reads it.
    /// </summary>
    public int Group => Group17;

    /// <summary>Four <c>{ kind, value }</c> command slots at <c>obj +0x0C</c>.</summary>
    public EntityCommandQueue? CommandQueue { get; set; }

    int IEntityCommandTarget.CommandGroup => Group;

    /// <summary>Number of message-6 ticks delivered to this entity.</summary>
    public int Message6Count { get; private set; }

    /// <inheritdoc/>
    public override int RecordId => Record.Id;

    /// <inheritdoc/>
    public override int DispatchType => Record.Type;

    /// <inheritdoc/>
    public override (int X, int Z) GroundPosition => (X, Z);

    /// <inheritdoc/>
    public override int Word54 => Y;

    /// <inheritdoc/>
    public override CollisionCoord? PairCoord => Coord is null
        ? null
        : CollisionCoord.FromModel(X, Y, Z, Model, Animation.Frame, Basis);

    int ICsacNodeId.RecordId => RecordId;
    short ICsacNodeId.NodeId => unchecked((short)RecordId);
    int ICsacNodeId.DispatchType => DispatchType;
    int ICsacNodeId.X => X;
    int ICsacNodeId.Y => Y;
    int ICsacNodeId.Z => Z;
    int ICsacNodeId.Radius => 0;
    int ICsacNodeId.Field17 => Group;
    int ICsacNodeId.Field18 => Team;

    /// <inheritdoc/>
    public override int HandleMessage(int message, EntityWorld world, object? data)
    {
        ArgumentNullException.ThrowIfNull(world);
        switch (message)
        {
            case LiveObjectRegistry.MessageFrameTick:
                Message6Count++;
                // gHandleType11EntityMessages.c:91-96: while model->unk10 != 0,
                // gAdvanceAnimTrack(object, object->unkA0, data, 0) and gSetModelFrame(&object->model, object->unkAC).
                if (data is int dt && dt > 0 && Animation.IsAnimated)
                    Animation.Advance(dt);
                return 0;
            default:
                return BaseHandler(message, this, world, data);
        }
    }
}

/// <summary>
/// Port of the <c>Cact</c> actor path of <c>gLoadActorChunk</c> (<c>func_8004D6D4</c>,
/// <c>8004D6D4.c:145-164</c>) for animated type-11 entities (<c>gGetEntityHandlerForType.c:72-73</c>):
/// spawns every qualifying <c>Cact</c> type-11 record whose model carries an AnmD clip table into
/// <see cref="EntityWorld"/> at scene load. Clip-less static signs stay on <c>LevelSceneTerrainSigns</c>.
/// </summary>
public static class CactType11Loader
{
    /// <summary>
    /// Spawns every qualifying animated <c>Cact</c> type-11 record from <paramref name="records"/> into
    /// <paramref name="world"/> in archive order and queues/applies map occupancy in <paramref name="registry"/>.
    /// </summary>
    public static IReadOnlyList<CactType11Entity> LoadFromRecords(
        IReadOnlyList<EntityRecord> records,
        EntityWorld world,
        MapObjectRegistry? registry,
        Func<int, Model?> resolveModel,
        Func<int, int, int, int> querySurfaceHeight,
        Func<int> nextRandom,
        Func<EntityRecord, bool>? shouldLoad = null)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(resolveModel);
        ArgumentNullException.ThrowIfNull(querySurfaceHeight);
        ArgumentNullException.ThrowIfNull(nextRandom);

        var loaded = new List<CactType11Entity>();
        foreach (var record in records)
        {
            var entity = SpawnRecord(record, world, registry, resolveModel, querySurfaceHeight,
                nextRandom, shouldLoad);
            if (entity is not null) loaded.Add(entity);
        }
        return loaded;
    }

    /// <summary>
    /// Spawns one animated <c>Cact</c> type-11 record into <paramref name="world"/> as the
    /// archive-order walk of <c>gLoadActorChunk</c> (<c>func_8004D6D4</c>, <c>8004D6D4.c:145-164</c>)
    /// reaches it: the inline-load-script filter, the per-record create, the sequential runtime id +
    /// D_8009FA40 append and the map-occupancy queueing. Returns null when the record is not a
    /// type-11 <c>Cact</c> record, the filter suppresses it, or the create fails (clip-less static
    /// signs stay on <c>LevelSceneTerrainSigns</c>).
    /// </summary>
    public static CactType11Entity? SpawnRecord(
        EntityRecord record,
        EntityWorld world,
        MapObjectRegistry? registry,
        Func<int, Model?> resolveModel,
        Func<int, int, int, int> querySurfaceHeight,
        Func<int> nextRandom,
        Func<EntityRecord, bool>? shouldLoad = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(resolveModel);
        ArgumentNullException.ThrowIfNull(querySurfaceHeight);
        ArgumentNullException.ThrowIfNull(nextRandom);

        if (record.Container != EntityContainer.Cact || record.Type != CactType11Entity.EntityType)
            return null;
        if (shouldLoad is not null && !shouldLoad(record))
            return null;

        var entity = CactType11Entity.Create(record, resolveModel, querySurfaceHeight, nextRandom);
        if (entity is null) return null;

        // gLoadActorChunk (8004D6D4.c:163) -> gSpawnQueuedEntityAndGetId (8004D4D4.c):
        // sequential runtime id + D_8009FA40 append, without SpawnedUnitFlag (0x10000000).
        world.Spawn(entity, targetable: false);
        registry?.QueueOrApplyEntityOccupancy(entity);
        return entity;
    }
}
