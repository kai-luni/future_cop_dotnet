using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// A live linked prop spawned from a <c>Cact</c> mission record at load time
/// (<c>gLoadActorChunk</c> <c>8004D6D4.c:145-164</c> -&gt; <c>gSpawnQueuedEntityAndGetId</c> -&gt;
/// <c>gHandleLinkedPropEntity</c> message 2 <c>gInitObjectFromDef</c> / message 6 <c>gUpdatePropTick</c>)
/// for one of the kinds <c>gGetEntityHandlerForType.c:64-69</c> routes there: 6, 8, 30, 33 or 36.
/// Lives in <see cref="EntityWorld"/> (<c>D_8009FA40</c>) without a <see cref="CsacSpawnerSlot"/> or
/// <see cref="LiveEntity.SpawnedUnitFlag"/>, reuses <see cref="LinkedPropPlacement"/> for init,
/// variant-command dispatch, and steering, and answers <c>+0x0C</c> tag/group/team sends through
/// <see cref="PurchasePadSystem"/>.
/// </summary>
public sealed class CactLinkedPropEntity : LiveEntity, IEntityCommandTarget, ICsacNodeId, IGroundSurface
{
    /// <summary>Retail dispatch type byte of the kind-6 prop (no child entity).</summary>
    public const int EntityType = 6;
    /// <summary>
    /// Every dispatch type byte <c>gGetEntityHandlerForType.c:64-69</c> routes to
    /// <c>gHandleLinkedPropEntity</c>.
    /// </summary>
    public static readonly int[] EntityTypes = { 6, 8, 30, 33, 36 };

    private EnemyWorld? _attackWorld;
    private EnemyEntity? _attackOwner;
    private Action<CactLinkedPropEntity>? _onRemoveGround;

    private CactLinkedPropEntity(
        EntityRecord record,
        LinkedPropPlacement placement,
        UnitAnimation? animation)
    {
        Record = record;
        Placement = placement;
        Animation = animation;
        Team = record.Team;
        Group = record.U8(0x1D);

        // gInitEntityBase (8002A5F4.c:108-138)
        DamageScript = record.Scripts.ElementAtOrDefault(0);
        RetireScript = record.Scripts.ElementAtOrDefault(1);
        Health = MaxHealth = unchecked((short)record.Health);
        Word1A = unchecked((short)record.U16(0x1A));
        Flags19 = (byte)Math.Max(15, record.U8(0x1F));
        SlotIndex = (byte)record.U8(0x20);
        Flags = record.Flags & 0xFFBFFFFFu;
        if ((Flags & IgnoreHitsFlag) != 0) Flags |= RetiredFlag;
        if (record.Type == 36) Flags |= 1;                                       // gInitObjectFromDef.c:335

        Coord = placement.Model is { } model
            ? CollisionCoord.FromModel(X, Y, Z, model, animation?.Frame ?? 0, placement.Pose.W)
            : CollisionCoord.FromFrameBounds(X, Y, Z, Array.Empty<short[]>());
    }

    internal static CactLinkedPropEntity? Create(
        EntityRecord record,
        Func<int, Model?> resolveModel,
        Func<int, int, int, int> querySurfaceHeight,
        AttackDefinitionTable? attackTable,
        Func<int, IReadOnlyList<AnimationClip>?>? animationClips = null,
        Func<int>? nextRandom = null,
        Func<Vec3, GroundProbe>? probeGround = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(resolveModel);
        ArgumentNullException.ThrowIfNull(querySurfaceHeight);

        if (record.Container != EntityContainer.Cact || !EntityTypes.Contains(record.Type))
            return null;

        if (LinkedPropPlacement.Create(record, resolveModel, querySurfaceHeight, attackTable, probeGround) is not { } placement)
            return null;

        UnitAnimation? animation = null;
        int modelId = record.Model();
        if (modelId != 0 && animationClips?.Invoke(modelId) is { Count: > 0 } clips && nextRandom is not null)
            animation = new UnitAnimation(clips, nextRandom);

        return new CactLinkedPropEntity(record, placement, animation);
    }

    /// <summary>Original <c>Cact</c> mission record.</summary>
    public EntityRecord Record { get; }

    /// <summary>Shared kind-6 linked-prop state (<c>gInitObjectFromDef</c> / <c>gUpdatePropTick</c>).</summary>
    public LinkedPropPlacement Placement { get; }

    /// <summary>Primary Cobj model (<c>obj +0x28</c>), or null when absent.</summary>
    public Model? Model => Placement.Model;

    /// <summary>
    /// The type-11 base spawned at <c>obj +0x104</c> for kinds 8/33/36 (<c>gInitObjectFromDef.c:280-299</c>),
    /// carried as a pose like the Csac type-8 twin; null for kinds 6 and 30.
    /// </summary>
    public Model? BaseModel => Placement.BaseModel;

    /// <summary>Instance matrix of <see cref="BaseModel"/> (<c>gInitType11Entity.c:160-180</c>).</summary>
    public Gte.Mat? BasePose => Placement.BasePose;

    /// <summary>Optional animation track (<c>entity +0x120</c>) when the model carries clips.</summary>
    public UnitAnimation? Animation { get; }

    /// <summary>Team byte (<c>obj +0x18</c>, from <c>tACT +0x1C</c>).</summary>
    public int Team { get; }

    /// <summary>Group byte (<c>obj +0x17</c>, from <c>tACT +0x1D</c>).</summary>
    public int Group { get; }

    /// <summary>World X (<c>obj +0x50</c>).</summary>
    public int X => Placement.Pose.Tx;

    /// <summary>Ground-placed world Y (<c>obj +0x54</c>).</summary>
    public int Y => Placement.Pose.Ty;

    /// <summary>World Z (<c>obj +0x58</c>).</summary>
    public int Z => Placement.Pose.Tz;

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
    public override CollisionCoord? PairCoord => Coord is null
        ? null
        : Placement.Model is { } model
            ? CollisionCoord.FromModel(X, Y, Z, model, Animation?.Frame ?? 0, Placement.Pose.W)
            : Coord;

    int ICsacNodeId.RecordId => RecordId;
    short ICsacNodeId.NodeId => unchecked((short)RecordId);
    int ICsacNodeId.DispatchType => DispatchType;
    int ICsacNodeId.X => X;
    int ICsacNodeId.Y => Y;
    int ICsacNodeId.Z => Z;
    int ICsacNodeId.Radius => 0;
    int ICsacNodeId.Field17 => Group;
    int ICsacNodeId.Field18 => Team;

    int IGroundSurface.Yaw() => Placement.Yaw & 0xFFF;

    /// <summary>
    /// The live object fields <c>func_8006320C</c> reads for this prop (see
    /// <see cref="FutureCop.Game.GroundObjectPose"/>): the probe radius is the +0x6E halfword
    /// (<see cref="CollisionCoord.Width"/>, asm 0x80063284), not the +0x68 culling radius, and the
    /// box walk starts at the live frame index +0x70 (asm 0x800632B4), which the message-6 animation
    /// step advances (<c>gUpdatePropTick.c:293-296</c>: <c>func_80044B34</c> then
    /// <c>func_800175F8(instance, obj + 0xD4)</c>).
    /// </summary>
    internal GroundObjectPose GroundObjectPose()
    {
        // obj +0xD4, committed to the instance frame at +0x70 by func_800175F8.
        short frame = Animation?.Frame ?? 0;
        var coord = PairCoord ?? CollisionCoord.FromFrameBounds(X, Y, Z, Array.Empty<short[]>());
        return new GroundObjectPose(Flags, Placement.Pose.W, X, Y, Z,
            new Vec3(coord.X, coord.Y, coord.Z), (short)coord.Width, frame);   // 0x80063284, 0x800632B4
    }

    internal void ArmAttack(EnemyWorld attackWorld)
    {
        ArgumentNullException.ThrowIfNull(attackWorld);
        if (Placement.Slot.Definition is null) return;
        _attackWorld = attackWorld;
        _attackOwner = LinkedPropPlacement.CreateAttackOwner(attackWorld, DispatchType, Team, RecordId);
        SyncAttackOwner();
    }

    internal void SetGroundRemover(Action<CactLinkedPropEntity> removeGround) => _onRemoveGround = removeGround;

    private void SyncAttackOwner()
    {
        if (_attackOwner is null) return;
        Placement.SyncAttackOwner(_attackOwner, X, Y, Z, Team, Flags);
    }

    /// <inheritdoc/>
    public override int HandleMessage(int message, EntityWorld world, object? data)
    {
        ArgumentNullException.ThrowIfNull(world);
        switch (message)
        {
            case LiveObjectRegistry.MessageFrameTick:
                Message6Count++;
                if (data is int dt && dt > 0)
                {
                    Placement.StepMessage6(dt, CommandQueue, _attackOwner, _attackWorld, Animation, SyncAttackOwner);
                    SyncAttackOwner();
                }
                return 0;
            case 5:
                if ((Placement.PropFlags & 0x20) != 0)
                    _onRemoveGround?.Invoke(this);
                if (_attackOwner is { } owner)
                    owner.Id = 0;
                return BaseHandler(message, this, world, data);
            default:
                return BaseHandler(message, this, world, data);
        }
    }
}

/// <summary>
/// Port of the <c>Cact</c> actor path of <c>gLoadActorChunk</c> (<c>func_8004D6D4</c>,
/// <c>8004D6D4.c:145-164</c>) for the linked-prop kinds (<c>gGetEntityHandlerForType.c:64-69</c>:
/// 6, 8, 30, 33, 36): spawns the shipped <c>Cact</c> records of those kinds into
/// <see cref="EntityWorld"/> at scene load without creating synthetic <c>Csac</c> spawner slots.
/// </summary>
public static class CactLinkedPropLoader
{
    private static readonly uint TagShoc = ChunkReader.TagValue("SHOC");
    private static readonly uint TagShdr = ChunkReader.TagValue("SHDR");
    private static readonly uint TagCact = ChunkReader.TagValue("Cact");

    /// <summary>
    /// Evaluates the first inline load script of a <c>Cact</c> header (<c>gCreateModuleAssetFromHeader.c:74-78</c>),
    /// returning false when the script suppresses entity creation.
    /// </summary>
    public static bool PassesInlineLoadScript(ReadOnlySpan<byte> missionBytes, EntityRecord record, RpnsVmState? vmState)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (vmState is null) return true;
        int off = record.HeaderOffset;
        if (off < 0 || off + 0x38 > missionBytes.Length) return true;
        if (BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[off..]) != TagShoc ||
            BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 0x10)..]) != TagShdr ||
            BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 0x18)..]) != TagCact)
        {
            return true;
        }
        int headerLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 4)..]);
        if (headerLen <= 0x38 || off + headerLen > missionBytes.Length) return true;
        var loadRegion = missionBytes.Slice(off + 0x38, headerLen - 0x38);
        return (RpnsScriptVm.Execute(loadRegion, vmState, arg1: 0, arg2: -1) & 0xFF) != 0;
    }

    /// <summary>
    /// Spawns every qualifying <c>Cact</c> linked-prop record (kinds 6, 8, 30, 33, 36) from
    /// <paramref name="records"/> into
    /// <paramref name="world"/> in archive order, queues/applies map occupancy in
    /// <paramref name="registry"/>, and arms its attack owner in <paramref name="attackWorld"/>.
    /// <paramref name="probeGround"/> is the func_80066F78 surface-normal query of the loaded map
    /// (gInitType11Entity.c:164, a3 = 0); the scene passes <c>p =&gt; MechGround.Probe(Map, p)</c> so
    /// a kinds 8/33/36 base with tACT +0x44 bit 0 takes the slope basis (todo 231). Null keeps
    /// the yaw-only base.
    /// </summary>
    public static IReadOnlyList<CactLinkedPropEntity> LoadFromRecords(
        IReadOnlyList<EntityRecord> records,
        EntityWorld world,
        MapObjectRegistry? registry,
        Func<int, Model?> resolveModel,
        Func<int, int, int, int> querySurfaceHeight,
        AttackDefinitionTable? attackTable = null,
        EnemyWorld? attackWorld = null,
        Func<int, IReadOnlyList<AnimationClip>?>? animationClips = null,
        Func<int>? nextRandom = null,
        Func<EntityRecord, bool>? shouldLoad = null,
        Func<Vec3, GroundProbe>? probeGround = null)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(resolveModel);
        ArgumentNullException.ThrowIfNull(querySurfaceHeight);

        var loaded = new List<CactLinkedPropEntity>();
        foreach (var record in records)
        {
            if (record.Container != EntityContainer.Cact || !CactLinkedPropEntity.EntityTypes.Contains(record.Type))
                continue;
            if (shouldLoad is not null && !shouldLoad(record))
                continue;

            var entity = CactLinkedPropEntity.Create(
                record, resolveModel, querySurfaceHeight, attackTable ?? attackWorld?.Table,
                animationClips, nextRandom, probeGround);
            if (entity is null) continue;

            // gLoadActorChunk (8004D6D4.c:163) -> gSpawnQueuedEntityAndGetId (8004D4D4.c):
            // sequential runtime id + D_8009FA40 append, without SpawnedUnitFlag (0x10000000).
            world.Spawn(entity, targetable: false);
            registry?.QueueOrApplyEntityOccupancy(entity);

            if ((record.U8(0x40) & 0x10) != 0 && registry is not null)
            {
                registry.RegisterGroundObject(GroundObjectEntry.ForEntity(
                    entity, entity.Placement.Model, 0, entity.GroundObjectPose));
                entity.SetGroundRemover(e => registry.RemoveGroundObject(e));
            }

            if (attackWorld is not null)
                entity.ArmAttack(attackWorld);

            loaded.Add(entity);
        }
        return loaded;
    }
}
