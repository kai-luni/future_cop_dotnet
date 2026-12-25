using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// Shared live-entity base for a <c>Cact</c> linked prop (<see cref="CactLinkedPropEntity"/>) and
/// the second (type-6) child (<see cref="CactLinkedPropChildEntity"/>) that kind 33 spawns at
/// <c>obj +0x100</c> (<c>gInitObjectFromDef.c:303-325</c>). Both share <c>gHandleLinkedPropEntity</c>
/// (<c>func_8002D664</c>) and <c>gUpdatePropTick</c> (<c>func_8002CC30</c>), live in
/// <see cref="EntityWorld"/> (<c>D_8009FA40</c>) without a <see cref="CsacSpawnerSlot"/> or
/// <see cref="LiveEntity.SpawnedUnitFlag"/>, reuse <see cref="LinkedPropPlacement"/>, and answer
/// <c>+0x0C</c> tag/group/team sends through <see cref="PurchasePadSystem"/>.
/// </summary>
public abstract class CactLinkedPropBase : LiveEntity, IEntityCommandTarget, ICsacNodeId, IGroundSurface
{
    private EnemyWorld? _attackWorld;
    private EnemyEntity? _attackOwner;
    private Action<CactLinkedPropBase>? _onRemoveGround;

    internal CactLinkedPropBase(
        EntityRecord record,
        LinkedPropPlacement placement,
        UnitAnimation? animation,
        bool isSecondChild)
    {
        Record = record;
        Placement = placement;
        Animation = animation;
        Team = record.Team;
        Group = record.U8(0x1D);
        // gInitEntityBase (8002A5F4.c:118,120): the live team/group bytes at obj +0x18/+0x17,
        // seeded from the same record words as the read-only views above; the 0x42/0x43 command
        // arms write the live bytes (gDispatchQueuedEntityCommands.c:145-150) and the message-12
        // selectors 7/8 read them.
        Team18 = (byte)record.Team;
        Group17 = (byte)record.U8(0x1D);

        // gInitEntityBase (8002A5F4.c:108-138) + gInitObjectFromDef.c:275-335
        DamageScript = record.Scripts.ElementAtOrDefault(0);
        RetireScript = record.Scripts.ElementAtOrDefault(1);
        FrameScript = record.Scripts.ElementAtOrDefault(2); // gInitEntityBase.c:107-110
        Health = MaxHealth = unchecked((short)record.Health);
        Word1A = unchecked((short)record.U16(0x1A));
        Flags19 = (byte)Math.Max(15, record.U8(0x1F));
        SlotIndex = (byte)(isSecondChild && (record.U8(0x40) & 0x40) != 0 ? 0 : record.U8(0x20));
        Flags = record.Flags & 0xFFBFFFFFu;
        if ((Flags & IgnoreHitsFlag) != 0) Flags |= RetiredFlag;
        if (isSecondChild || record.Type is 8 or 33 or 36) Flags |= PairGateFlag; // gInitObjectFromDef.c:301,317
        if (!isSecondChild && record.Type == 36) Flags |= 1;                      // gInitObjectFromDef.c:335
        // gInitEntityBase seeds the model UV offset bytes from the spawn record
        // (8002A5F4.c:116-117); gHandleLinkedPropEntity delegates message 3 to the
        // base handler, which draws with them (gEntityBaseHandler.c:83-87). The second
        // child is spawned from the same record (gInitObjectFromDef.c:303-325,
        // def.state = st), so it takes the same bytes.
        Uv92 = (byte)record.U8(0x22);
        Uv93 = (byte)record.U8(0x23);

        Coord = placement.Model is { } model
            ? CollisionCoord.FromModel(X, Y, Z, model, animation?.Frame ?? 0, placement.Pose.W)
            : CollisionCoord.FromFrameBounds(X, Y, Z, Array.Empty<short[]>());
    }

    /// <summary>Original <c>Cact</c> mission record.</summary>
    public EntityRecord Record { get; }

    /// <summary>Shared kind-6 linked-prop state (<c>gInitObjectFromDef</c> / <c>gUpdatePropTick</c>).</summary>
    public LinkedPropPlacement Placement { get; }

    /// <summary>Primary Cobj model (<c>obj +0x28</c>), or null when absent.</summary>
    public Model? Model => Placement.Model;

    /// <summary>Optional animation track (<c>entity +0x120</c>) when the model carries clips.</summary>
    public UnitAnimation? Animation { get; }

    /// <summary>Team byte (<c>obj +0x18</c>, from <c>tACT +0x1C</c>).</summary>
    public int Team { get; }

    /// <summary>Group byte (<c>obj +0x17</c>, from <c>tACT +0x1D</c>).</summary>
    public int Group { get; }

    /// <summary>World X (<c>obj +0x50</c>).</summary>
    public int X => Placement.Pose.Tx;

    /// <summary>World Y (<c>obj +0x54</c>).</summary>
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
    public override (int X, int Z) GroundPosition => (X, Z);

    /// <inheritdoc/>
    public override int Word54 => Y;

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

    /// <summary>Linked parent/child peer at <c>obj +0x100</c> (<c>gHandleLinkedPropEntity.c:146-178</c>).</summary>
    protected virtual LiveEntity? LinkedPartner => null;

    /// <summary>
    /// The live type-11 base at <c>obj +0x104</c> (<c>gInitObjectFromDef.c:297</c>,
    /// <see cref="LinkedPropBaseEntity"/>): the first child slot gHandleLinkedPropEntity keeps in
    /// step on messages 9/11/14 (<c>gHandleLinkedPropEntity.c:154-161</c>) and marks active on
    /// message 4 (<c>:172-174</c>). Null for kinds 6 and 30, whose init clears both slots
    /// (<c>gInitObjectFromDef.c:337-339</c>); the kind-33 second child carries the same base at its
    /// own <c>+0x104</c> (<c>:316</c>).
    /// </summary>
    public LinkedPropBaseEntity? LinkedBase { get; internal set; }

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

    /// <summary>
    /// The child-slot sync of <c>gHandleLinkedPropEntity.c:155-160</c> and <c>:163-168</c>: bit
    /// 0x2000000 of the prop's flag word and its unk1C (health) are copied onto the child slot.
    /// </summary>
    private void MirrorDamageState(LiveEntity child)
    {
        if ((Flags & DamagedFlag) != 0) child.Flags |= DamagedFlag;
        else child.Flags &= ~DamagedFlag;
        child.Health = Health;
    }

    internal void SetGroundRemover(Action<CactLinkedPropBase> removeGround) => _onRemoveGround = removeGround;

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
            case 10:
                if (LinkedPartner is { } partner && ReferenceEquals(data, partner))
                    return 0;                                                 // gHandleLinkedPropEntity.c:145-149
                return BaseHandler(message, this, world, data);
            case 9:
            case 11:
            case 14:
                _ = BaseHandler(message, this, world, data);
                // gHandleLinkedPropEntity.c:150-169: bit 0x2000000 and unk1C (health) are mirrored
                // onto both child slots - +0x104 first (:154-161), then +0x100 (:162-169).
                if (LinkedBase is { } damageBase) MirrorDamageState(damageBase);
                if (LinkedPartner is { } damagePartner) MirrorDamageState(damagePartner);
                return 0;
            case 4:
                // gHandleLinkedPropEntity.c:171-177: bit 8 onto +0x104 then +0x100.
                if (LinkedBase is { } retireBase)
                    retireBase.Flags |= AlwaysActiveFlag;
                if (LinkedPartner is { } retirePartner)
                    retirePartner.Flags |= AlwaysActiveFlag;                  // gHandleLinkedPropEntity.c:175-177
                return BaseHandler(message, this, world, data);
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
/// The live type-11 base a kinds 8/33/36 linked prop spawns at <c>obj +0x104</c>
/// (<c>gInitObjectFromDef.c:280-301</c>): <c>gSpawnQueuedEntity</c> with the
/// <c>gHandleType11EntityMessages</c> handler (<c>8002DEA8.c</c>), placed by <c>gInitType11Entity</c>
/// (<c>gInitType11Entity.c:119-189</c>, the pose <see cref="LinkedTurretPlacement.LinkedBasePoses"/>
/// already builds), ticked on message 6 (<c>8002DEA8.c:91-96</c>), forwarding messages 11/14 to the
/// parent prop over its <c>+0xB4</c> back-link (<c>:84-90</c>), answering message 9 with 0 while that
/// link is set (<c>:79-83</c>) and message 10 with the identity test of <c>:70-78</c>.
/// It is a member of <see cref="EntityWorld"/> (<c>D_8009FA40</c>) in its own right: own runtime id,
/// own model instance (so its <c>+0x68</c> radius and pair collisions are its own, which is how a
/// shot reaches the base of a turret), the <c>0x200000 | 0x800000</c> flag pair of
/// <c>gInitObjectFromDef.c:299-300</c> and the <c>(flags | 0x11) &amp; 0xFFEFDEF7</c> write of
/// <c>gInitType11Entity.c:141</c>.
/// </summary>
public sealed class LinkedPropBaseEntity : LiveEntity, ICsacNodeId
{
    internal LinkedPropBaseEntity(EntityRecord record, Model model, Gte.Mat pose, UnitAnimation? animation)
    {
        Record = record;
        Model = model;
        Basis = pose.W;
        X = pose.Tx;
        Y = pose.Ty;
        Z = pose.Tz;
        Team = record.Team;
        Group = record.U8(0x1D);
        // gInitEntityBase (8002A5F4.c:118,120): the live team/group bytes at obj +0x18/+0x17,
        // seeded from the same record words as the read-only views above; the 0x42/0x43 command
        // arms write the live bytes (gDispatchQueuedEntityCommands.c:145-150) and the message-12
        // selectors 7/8 read them.
        Team18 = (byte)record.Team;
        Group17 = (byte)record.U8(0x1D);
        Animation = animation;

        // gInitEntityBase (8002A5F4.c:108-138) reads the type-11 spawn's source record - the same
        // st block as the parent prop (gInitObjectFromDef.c:285 def.state = st), except that the
        // parent's message-2 arms set st+0x20 to 0 when tACT +0x40 bit 0x40 is set (:289-292) and
        // clear st+0x21 (:294) around the spawn, so +0x20/+0x21 differ from the parent's.
        DamageScript = record.Scripts.ElementAtOrDefault(0);
        RetireScript = record.Scripts.ElementAtOrDefault(1);
        // gInitObjectFromDef.c:284 supplies a null script block to this child.
        Health = MaxHealth = unchecked((short)record.Health);
        Word1A = unchecked((short)record.U16(0x1A));
        Flags19 = (byte)Math.Max(15, record.U8(0x1F));
        SlotIndex = (byte)((record.U8(0x40) & 0x40) != 0 ? 0 : record.U8(0x20));   // :289-292
        Word21 = 0;                                                              // :294
        Uv92 = (byte)record.U8(0x22);                                            // 8002A5F4.c:116-117
        Uv93 = (byte)record.U8(0x23);
        Flags = record.Flags & 0xFFBFFFFFu;                                       // 8002A5F4.c:133-135
        if ((Flags & IgnoreHitsFlag) != 0) Flags |= RetiredFlag;
        Flags = (Flags | 0x11) & 0xFFEFDEF7u;                                     // gInitType11Entity.c:141
        Flags |= 0x200000u;                                                       // gInitObjectFromDef.c:299
        Flags |= PairGateFlag;                                                    // gInitObjectFromDef.c:300 (:301 on the parent)

        // gInitType11Entity.c:185-186: frame 0 of the base model under its own basis into obj +0x5C.
        Coord = CollisionCoord.FromModel(X, Y, Z, model, 0, pose.W);
    }

    /// <summary>Original <c>Cact</c> mission record (the parent's tACT block).</summary>
    public EntityRecord Record { get; }

    /// <summary>obj +0x28: the type-11 base model, <c>record.Model(1)</c>.</summary>
    public Model Model { get; }

    /// <summary>obj +0x2C matrix: the placement basis <c>gInitType11Entity</c> built.</summary>
    public int[] Basis { get; }

    /// <summary>World X (<c>obj +0x50</c>).</summary>
    public int X { get; }

    /// <summary>World Y (<c>obj +0x54</c>).</summary>
    public int Y { get; }

    /// <summary>World Z (<c>obj +0x58</c>).</summary>
    public int Z { get; }

    /// <summary>Team byte (<c>obj +0x18</c>, from <c>tACT +0x1C</c>).</summary>
    public int Team { get; }

    /// <summary>Group byte (<c>obj +0x17</c>, from <c>tACT +0x1D</c>).</summary>
    public int Group { get; }

    /// <summary>The parent prop this base was spawned from (<c>obj +0xB4</c>, gInitObjectFromDef.c:298).</summary>
    public CactLinkedPropEntity? Parent { get; internal set; }

    /// <summary>
    /// The base's animation track (<c>gInitType11Entity.c:181-183</c> <c>gSetAnimClipTable</c>,
    /// stored at entity +0x120), or null when its model carries no clip table. No shipped Cact
    /// kind-8/33/36 base model carries one (todo 251 census), so the step stays latent in shipped
    /// data.
    /// </summary>
    public UnitAnimation? Animation { get; }

    /// <summary>Number of message-6 ticks delivered to this entity.</summary>
    public int Message6Count { get; private set; }

    /// <inheritdoc/>
    public override int RecordId => Record.Id;

    /// <summary>Dispatch type 11 (the byte <c>gGetEntityHandlerForType.c:72-73</c> routes here).</summary>
    public override int DispatchType => 11;

    /// <inheritdoc/>
    public override (int X, int Z) GroundPosition => (X, Z);

    /// <inheritdoc/>
    public override int Word54 => Y;

    /// <inheritdoc/>
    public override CollisionCoord? PairCoord => Coord;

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
                // 8002DEA8.c:91-96: while model->unk10 (the clip table) is set, gAdvanceAnimTrack
                // and gSetModelFrame run on the tick's delta. gInitType11Entity.c:181-183 gave the
                // base its own track, so this is the base's animation, not the prop's.
                Message6Count++;
                StepAnimation(data is int dt ? dt : 0);
                return 0;
            case 10:
                // 8002DEA8.c:70-78: child = obj +0xB4; the answer is child != data, cleared when the
                // child's own +0x100 - the parent's kind-33 second child - is the payload.
                int flag = ReferenceEquals(Parent, data) ? 0 : 1;
                if (Parent is { } parent && ReferenceEquals(parent.Child, data)) flag = 0;
                return flag;
            case 9:
                // 8002DEA8.c:79-83: a base with a parent swallows the countdown message.
                if (Parent is not null) return 0;
                return BaseHandler(message, this, world, data);
            case 11:
            case 14:
                // 8002DEA8.c:84-90: the damage goes to the parent's gHandleLinkedPropEntity, which
                // applies it to the prop and mirrors flag/health onto both child slots.
                if (Parent is { } damageParent)
                {
                    _ = damageParent.HandleMessage(message, world, data);
                    return 0;
                }
                return BaseHandler(message, this, world, data);
            default:
                return BaseHandler(message, this, world, data);
        }
    }

    /// <summary>
    /// 8002DEA8.c:91-96: <c>gAdvanceAnimTrack(self, self-&gt;unkA0, data, 0)</c> followed by
    /// <c>gSetModelFrame(&amp;self-&gt;model, self-&gt;unkAC)</c> - the same step
    /// <see cref="CsacLinkedBaseEntity.StepAnimation"/> runs for the type-8 unit's base. Latent in
    /// shipped data: no shipped Cact kind-8/33/36 base model animates.
    /// </summary>
    private void StepAnimation(int dt)
    {
        if (Animation is { IsAnimated: true } anim)
            anim.Advance(dt, 0);
    }
}

/// <summary>
/// A live linked prop spawned from a <c>Cact</c> mission record at load time
/// (<c>gLoadActorChunk</c> <c>8004D6D4.c:145-164</c> -&gt; <c>gSpawnQueuedEntityAndGetId</c> -&gt;
/// <c>gHandleLinkedPropEntity</c> message 2 <c>gInitObjectFromDef</c> / message 6 <c>gUpdatePropTick</c>)
/// for one of the kinds <c>gGetEntityHandlerForType.c:64-69</c> routes there: 6, 8, 30, 33 or 36.
/// </summary>
public sealed class CactLinkedPropEntity : CactLinkedPropBase
{
    /// <summary>Retail dispatch type byte of the kind-6 prop (no child entity).</summary>
    public const int EntityType = 6;
    /// <summary>
    /// Every dispatch type byte <c>gGetEntityHandlerForType.c:64-69</c> routes to
    /// <c>gHandleLinkedPropEntity</c>.
    /// </summary>
    public static readonly int[] EntityTypes = { 6, 8, 30, 33, 36 };

    private CactLinkedPropEntity(
        EntityRecord record,
        LinkedPropPlacement placement,
        UnitAnimation? animation,
        CactLinkedPropChildEntity? child,
        LinkedPropBaseEntity? baseEntity)
        : base(record, placement, animation, isSecondChild: false)
    {
        Child = child;
        BaseEntity = baseEntity;
        if (child is not null)
            child.Parent = this;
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

        UnitAnimation? CreateAnimation(int modelId) =>
            modelId != 0 && animationClips?.Invoke(modelId) is { Count: > 0 } clips && nextRandom is not null
                ? new UnitAnimation(clips, nextRandom)
                : null;

        // gInitObjectFromDef.c:297-301: the type-11 base is a second entity, spawned before the
        // kind-33 child (:312) and linked back to this prop through its +0xB4 (:298). The kind-33
        // child carries the same base at its own +0x104 (:316). Each of the three spawns starts its
        // own track from its model's clip table in the order the C runs them: the base inside its
        // gInitType11Entity spawn init (gInitType11Entity.c:181-183), then the child and the prop
        // itself in gInitObjectFromDef.c:396-398.
        LinkedPropBaseEntity? baseEntity = null;
        if (placement is { BaseModel: { } baseModel, BasePose: { } basePose })
            baseEntity = new LinkedPropBaseEntity(record, baseModel, basePose, CreateAnimation(baseModel.Id));

        CactLinkedPropChildEntity? child = null;
        if (placement.Child is { } childPlacement)
            child = new CactLinkedPropChildEntity(record, childPlacement, CreateAnimation(record.Model(2)));

        var animation = CreateAnimation(record.Model());
        var entity = new CactLinkedPropEntity(record, placement, animation, child, baseEntity);
        if (baseEntity is not null)
        {
            baseEntity.Parent = entity;                                       // :298 *(unk104 + 0xB4) = obj
            entity.LinkedBase = baseEntity;
            if (child is not null) child.LinkedBase = baseEntity;             // :316 child->unk104 = obj->unk104
        }
        return entity;
    }

    /// <summary>
    /// The type-11 base spawned at <c>obj +0x104</c> for kinds 8/33/36 (<c>gInitObjectFromDef.c:280-299</c>),
    /// as a live entity of its own (<see cref="LinkedPropBaseEntity"/>); null for kinds 6 and 30, whose
    /// init clears the slot (<c>:337-339</c>).
    /// </summary>
    public Model? BaseModel => Placement.BaseModel;

    /// <summary>Instance matrix of <see cref="BaseModel"/> (<c>gInitType11Entity.c:160-180</c>).</summary>
    public Gte.Mat? BasePose => Placement.BasePose;

    /// <summary>
    /// The type-11 base at <c>obj +0x104</c> as the live entity of its own
    /// (<see cref="LinkedPropBaseEntity"/>) for kinds 8/33/36; null for kinds 6 and 30.
    /// </summary>
    public LinkedPropBaseEntity? BaseEntity { get; }

    /// <summary>
    /// The second (type-6) child spawned at <c>obj +0x100</c> for kind 33 (<c>gInitObjectFromDef.c:303-325</c>),
    /// or null for every other kind.
    /// </summary>
    public CactLinkedPropChildEntity? Child { get; }

    /// <inheritdoc/>
    public override int DispatchType => Record.Type;

    /// <inheritdoc/>
    protected override LiveEntity? LinkedPartner => Child;
}

/// <summary>
/// The second (type-6) child entity spawned at <c>obj +0x100</c> by a kind-33 (<c>0x21</c>)
/// linked prop (<c>gInitObjectFromDef.c:303-325</c>): uses the request's <c>+0x24</c> resource pair
/// (<c>record.Model(2)</c>), heading <c>tACT +0x42</c>, and the type-11 base's part-1 vertex as
/// its origin (<c>gTransformPartVertex(base + 0x28, 1, child + 0x50)</c>), and ticks through
/// <c>gHandleLinkedPropEntity</c> / <c>gUpdatePropTick</c>.
/// </summary>
public sealed class CactLinkedPropChildEntity : CactLinkedPropBase
{
    internal CactLinkedPropChildEntity(
        EntityRecord record,
        LinkedPropPlacement placement,
        UnitAnimation? animation)
        : base(record, placement, animation, isSecondChild: true)
    {
    }

    /// <summary>The kind-33 parent linked prop (<c>child-&gt;unk100 = obj</c>, <c>gInitObjectFromDef.c:315</c>).</summary>
    public CactLinkedPropEntity? Parent { get; internal set; }

    /// <inheritdoc/>
    public override int DispatchType => CactLinkedPropEntity.EntityType;

    /// <inheritdoc/>
    protected override LiveEntity? LinkedPartner => Parent;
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
            var entity = SpawnRecord(record, world, registry, resolveModel, querySurfaceHeight,
                attackTable, attackWorld, animationClips, nextRandom, shouldLoad, probeGround);
            if (entity is not null) loaded.Add(entity);
        }
        return loaded;
    }

    /// <summary>
    /// Spawns one <c>Cact</c> linked-prop record (kinds 6, 8, 30, 33, 36) into <paramref name="world"/>
    /// as the archive-order walk of <c>gLoadActorChunk</c> (<c>func_8004D6D4</c>,
    /// <c>8004D6D4.c:145-164</c>) reaches it: the inline-load-script filter, the per-record create,
    /// the sequential runtime id + D_8009FA40 append, the map-occupancy queueing and the kind-33
    /// second child (<c>gInitObjectFromDef.c:303-325</c>). Returns null when the record is not a
    /// linked-prop <c>Cact</c> record, the filter suppresses it, or the create fails.
    /// </summary>
    public static CactLinkedPropEntity? SpawnRecord(
        EntityRecord record,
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
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(resolveModel);
        ArgumentNullException.ThrowIfNull(querySurfaceHeight);

        if (record.Container != EntityContainer.Cact || !CactLinkedPropEntity.EntityTypes.Contains(record.Type))
            return null;
        if (shouldLoad is not null && !shouldLoad(record))
            return null;

        var entity = CactLinkedPropEntity.Create(
            record, resolveModel, querySurfaceHeight, attackTable ?? attackWorld?.Table,
            animationClips, nextRandom, probeGround);
        if (entity is null) return null;

        // gLoadActorChunk (8004D6D4.c:163) -> gSpawnQueuedEntityAndGetId (8004D4D4.c) ->
        // gSpawnQueuedEntity (8004D444.c:54-60): the parent takes its id first (:57), its message-2
        // init gInitObjectFromDef spawns the type-11 base at obj +0x104 (:297) and the kind-33
        // second child at obj +0x100 (:312) - each through its own gSpawnQueuedEntity, so each takes
        // the next id and is linked in before the parent - and the parent is appended last (:59).
        // D_8009FA40 therefore holds base, child, parent while the ids run parent N, base N+1,
        // child N+2. No entity of the family carries SpawnedUnitFlag (0x10000000).
        world.SpawnBeforeAppend(entity, () =>
        {
            // gInitEntityBase (8002A5F4.c:167 -> func_8003FA34) runs inside :279, before the children.
            registry?.QueueOrApplyEntityOccupancy(entity);
            if (entity.BaseEntity is { } baseEntity)
            {
                world.Spawn(baseEntity, targetable: false);
                registry?.QueueOrApplyEntityOccupancy(baseEntity);            // gInitType11Entity.c:140 -> 8002A5F4.c:167
            }
            if (entity.Child is { } child)
                RegisterLinkedEntity(child, record, world, registry, attackWorld);
            // :393-402, after both children: the parent's attack slot and ground-object registration.
            RegisterGroundAndAttack(entity, record, registry, attackWorld);
        });

        return entity;
    }

    /// <summary>
    /// The tail of the parent's message-2 init that runs after both children: the unconditional
    /// attack-slot init of <c>gInitObjectFromDef.c:393</c> and the ground-object registration of
    /// <c>:399-402</c> (tACT +0x40 bit 0x10).
    /// </summary>
    private static void RegisterGroundAndAttack(
        CactLinkedPropBase entity,
        EntityRecord record,
        MapObjectRegistry? registry,
        EnemyWorld? attackWorld)
    {
        if ((record.U8(0x40) & 0x10) != 0 && registry is not null)
        {
            registry.RegisterGroundObject(GroundObjectEntry.ForEntity(
                entity, entity.Placement.Model, 0, entity.GroundObjectPose));
            entity.SetGroundRemover(e => registry.RemoveGroundObject(e));
        }

        if (attackWorld is not null)
            entity.ArmAttack(attackWorld);
    }

    /// <summary>
    /// The kind-33 second child's own spawn (<c>gInitObjectFromDef.c:312</c> gSpawnQueuedEntity with
    /// <c>st-&gt;unk04 = 6</c>): its id and append through <see cref="EntityWorld.Spawn"/>, its
    /// gInitEntityBase occupancy and the same tail helpers. Only a kind-33 record carries a child.
    /// </summary>
    private static void RegisterLinkedEntity(
        CactLinkedPropBase entity,
        EntityRecord record,
        EntityWorld world,
        MapObjectRegistry? registry,
        EnemyWorld? attackWorld)
    {
        world.Spawn(entity, targetable: false);
        registry?.QueueOrApplyEntityOccupancy(entity);
        RegisterGroundAndAttack(entity, record, registry, attackWorld);
    }
}
