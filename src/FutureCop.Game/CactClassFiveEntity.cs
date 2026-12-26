using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// A live class-5 actor spawned from a <c>Cact</c> mission record at load time: the default entity
/// spawn of <c>gLoadActorChunk</c> (<c>8004D6D4.c:163</c> -&gt; <c>gSpawnQueuedEntityAndGetId</c>,
/// <c>8004D4F8.c</c>) dispatches the record type through <c>gGetEntityHandlerForType</c>
/// (<c>gGetEntityHandlerForType.c:62-63</c>) to <c>gHandleType5Entity</c> (<c>func_800382B4</c>),
/// whose message-2 arm (<c>800382B4.c</c> <c>L80038318</c>) is <c>gInitRailMoverEntity</c>
/// (<c>gInitRailMoverEntity.c:96-127</c>, <c>func_800378BC</c>).
/// </summary>
/// <remarks>
/// <para>
/// Types 26 and 28 reach the same message-2 arm: <c>gSetupType26Entity</c> starts with
/// <c>gHandleType5Entity</c> (<c>gSetupType26Entity.c:68</c>) and <c>gInitType28Entity</c> with
/// <c>gHandleType5Entity(2)</c> (<c>gInitType28Entity.c:53</c>). This entity is the common class-5
/// setup of all three: the record fields of <c>gInitEntityBase</c> (<c>8002A5F4.c:108-138</c>), the
/// <c>+0xA0</c> attack slot init (<c>gInitRailMoverEntity.c:102</c>, <c>gInitAttackSchedulerSlot.c:83-94</c>,
/// including <c>+0xAA</c> for nonnegative keys), the rail segment (<c>:104</c> -&gt;
/// <c>gInitRailSegment</c> <c>80050E0C.c:314-316</c> writing <c>+0x10C/+0x10E</c>, ported as
/// <see cref="RailPathMover"/>), the basis orientation (<c>:105</c> -&gt; <c>gOrientEntityBasis</c>
/// <c>80037EB4.c</c>), the animation track start (<c>:106-114</c>) and the ground-object
/// registration of <c>obj +0x118 &amp; 0x4000</c> (<c>:124-126</c>, <c>asm/us/main.s:46711-46717</c>).
/// </para>
/// <para>
/// The tails retail runs after that shared setup are here too: for type 26,
/// <c>gSetupType26Entity.c:69-103</c> copies <see cref="StateByte15F"/>..<see cref="StateByte167"/>,
/// <see cref="StateWord158"/> (<c>+0x158 = +0x10C</c>), <see cref="LockRange15A"/> (<c>+0x15A = aa -
/// rng % (aa &gt;&gt; 1)</c>) and runs the <c>jtbl_80010FAC</c> (<c>asm/us/main.s:1227-1235</c>)
/// mode <c>0/3</c> speed clamp on <c>+0x10C/+0x10E</c>; on message 6 it ticks through
/// <c>gUpdateType26Actor.c:124-165</c>. For type 28, <c>gInitType28Entity.c:76-77</c> writes
/// <see cref="ChildSlotCount"/> and clears <c>+0xA0</c>; the up-to-four kind-0x15 mounted-part
/// children (<c>gInitType28Entity.c:60-75</c>) are spawned by <see cref="CactClassFiveLoader.SpawnRecord"/>
/// in slot order inside the parent's SpawnBeforeAppend callback, so parent id N is followed by
/// children N+1..N+k and the list holds the children before the parent (<c>gSpawnQueuedEntity.c:57-59</c>).
/// </para>
/// <para>
/// Message dispatch follows <c>jtbl_800113DC</c> (<c>asm/us/main.s:1579-1595</c>): message 4 is the
/// class-5 activation arm (<c>gHandleType5Entity.c:205-248</c>), message 5 removes the ground entry
/// (<c>:337</c>, <c>asm/us/main.s:47644</c>), message 12 answers <c>+0x11E</c>, message 16 answers
/// <c>+0x159</c> (or <c>+0x163</c> for type 26), and messages 7/8/10 fall through to the base handler.
/// Message 11 is <c>gResolveRailMoverContact</c> and message 13 <c>gUpdateChaseApproachSpeed</c>
/// (<see cref="RailMoverContact"/>); a type 26 then considers the partner as a target
/// (<see cref="Type26TargetContact"/>). Still open (recorded in the todo file):
/// <c>gStepIdleActorTurn</c>, the message-5 hit-point table, the target pass of the type-26 messages
/// 9/14 and the type-26 AI state machine beyond <c>gUpdateType26Actor.c:124-165</c>.
/// </para>
/// </remarks>
public sealed class CactClassFiveEntity : LiveEntity, ICsacNodeId, IGroundSurface, IEntityCommandTarget, IType26Actor
{
    /// <summary><c>gHandleType5Entity</c> directly (<c>gGetEntityHandlerForType.c:62-63</c>).</summary>
    public const int Type5EntityType = 5;

    /// <summary><c>gActorHandlerForType26</c>, message 2 = <c>gSetupType26Entity</c> (<c>gSetupType26Entity.c:68</c>).</summary>
    public const int Type26EntityType = 26;

    /// <summary><c>gActorHandlerForType28</c>, message 2 = <c>gInitType28Entity</c> (<c>gInitType28Entity.c:53</c>).</summary>
    public const int Type28EntityType = 28;

    /// <summary>
    /// Every dispatch type whose message-2 arm starts with the class-5 setup
    /// <c>gHandleType5Entity</c> -&gt; <c>gInitRailMoverEntity</c>.
    /// </summary>
    public static readonly int[] EntityTypes = { Type5EntityType, MountedTurretCarrier.EntityType, Type26EntityType, Type28EntityType };

    private Action<CactClassFiveEntity>? _onRemoveGround;
    private EnemyWorld? _attackWorld;
    private EnemyEntity? _attackOwner;
    private readonly Func<int>? _nextRandom;
    private readonly Func<int, int, int>? _groundHeight;
    private readonly Func<int, int, int, int>? _querySurfaceHeight;

    private CactClassFiveEntity(
        EntityRecord record,
        Model? model,
        int[] basis,
        Func<int>? nextRandom,
        Func<int, int, int>? groundHeight,
        Func<int, int, int, int>? querySurfaceHeight)
    {
        Record = record;
        Model = model;
        Basis = basis;
        _nextRandom = nextRandom;
        _groundHeight = groundHeight;
        _querySurfaceHeight = querySurfaceHeight;
        X = record.X;
        Y = record.Y;
        Z = record.Z;
        SeedTeamAndGroup(record);

        // gInitEntityBase (8002A5F4.c:108-138)
        DamageScript = record.Scripts.ElementAtOrDefault(0);
        RetireScript = record.Scripts.ElementAtOrDefault(1);
        FrameScript = record.Scripts.ElementAtOrDefault(2); // gInitEntityBase.c:107-110
        Health = MaxHealth = unchecked((short)record.Health);
        Word1A = unchecked((short)record.U16(0x1A));
        Flags19 = (byte)Math.Min(record.U8(0x1F), 15); // gInitEntityBase.c:122-126: the target priority
        SlotIndex = (byte)record.U8(0x20);
        Flags = record.Flags & 0xFFBFFFFFu;
        if ((Flags & IgnoreHitsFlag) != 0) Flags |= RetiredFlag;
        // gInitEntityBase seeds the model UV offset bytes from the spawn record (8002A5F4.c:116-117).
        Uv92 = (byte)record.U8(0x22);
        Uv93 = (byte)record.U8(0x23);

        Coord = model is null
            ? CollisionCoord.FromFrameBounds(X, Y, Z, Array.Empty<short[]>())
            : CollisionCoord.FromModel(X, Y, Z, model, 0, basis);
    }

    internal static CactClassFiveEntity? Create(
        EntityRecord record,
        Func<int, Model?> resolveModel,
        PathNetwork? network,
        AttackDefinitionTable? attackTable,
        Func<int, IReadOnlyList<AnimationClip>?>? animationClips,
        Func<int>? nextRandom,
        Func<Vec3, GroundProbe>? probeGround,
        Func<int, int, int>? groundHeight,
        Func<int, int, int, int>? querySurfaceHeight)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(resolveModel);

        if (record.Container != EntityContainer.Cact || !EntityTypes.Contains(record.Type)) return null;

        var model = resolveModel(record.Model());
        var entity = new CactClassFiveEntity(record, model, new int[9], nextRandom, groundHeight,
            querySurfaceHeight);

        // ---- message 2: gInitRailMoverEntity (func_800378BC, gInitRailMoverEntity.c:96-127) ----

        // :102: gInitAttackSchedulerSlot(part->animIn, self->unkA0) - the +0x24 descriptor of the
        // record (gInitAttackSchedulerSlot.c:83-94 writes +0xAA for any nonnegative key).
        entity.ArmyHandler = ArmyTypeHandler.Create(record, attackTable);

        // :104: gInitRailSegment(part->output, self->unkDC, other->info->value, self, self->unk50).
        // The port's RailPathMover.Initialize reads source + 0x34.. and writes the start cell into
        // obj +0x50 (gInitRailSegment.c, 80050E0C.c:198-328).
        if (network is not null && nextRandom is not null)
        {
            var rail = new RailPathMover();
            rail.Initialize(record, network, nextRandom);
            entity.RailMover = rail;
            if (rail.IsInitialized)
            {
                entity.X = rail.X;
                entity.Y = rail.Y;
                entity.Z = rail.Z;
                entity.DirX = rail.Dir[0];
                entity.DirZ = rail.Dir[2];
                entity.Flags |= RailMoverContact.RailEntityFlag;             // gInitRailSegment.c:220
            }
        }

        // :105: gOrientEntityBasis(self) (func_80037EB4, gOrientEntityBasis.c:74-104).
        entity.OrientBasis(probeGround);

        // :106: self->unk15A = 0.
        entity.SubState15A = 0;

        // :107-114: while the model instance carries a clip table (model +0x10), the class-5 arm
        // seeds +0x158/+0x159 from the descriptor bytes +0x4A/+0x49 and starts the track at the
        // descriptor's clip index +0x48; every other type starts it at clip 0.
        if (model is { AnimationClips.Count: > 0 } && nextRandom is not null && animationClips is not null)
        {
            var animation = new UnitAnimation(model.AnimationClips, nextRandom);
            int index = 0;
            if (record.Type == Type5EntityType)
            {
                entity.Clip158 = (byte)record.U8(0x4A);
                entity.Clip159 = (byte)(record.U8(0x49) | 1);
                index = record.U8(0x48);
            }
            if (index != 0 && index < model.AnimationClips.Count)
                MechAnimation.Play(animation.Track, index, 1, 0);
            entity.Animation = animation;
        }

        // :116-122: gGteLoadMatrix(self->matrix) and one gGteTransformVerticesWide of the frame
        // vertex into obj +0x5C after gInitRailSegment and gOrientEntityBasis settle pos and basis.
        entity.Coord = model is null
            ? CollisionCoord.FromFrameBounds(entity.X, entity.Y, entity.Z, Array.Empty<short[]>())
            : CollisionCoord.FromModel(entity.X, entity.Y, entity.Z, model, 0, entity.Basis);
        // :123-126 (the gRegisterGroundObject of the flag word) runs in
        // CactClassFiveLoader.SpawnRecord once the record has its runtime id and its list entry.

        if (record.Type == Type26EntityType)
        {
            // gSetupType26Entity.c:69-103, the tail the type-26 setup runs after gHandleType5Entity
            // (:68): the class-26 descriptor bytes of the spawn record (s0->def = tACT +0x00) land in
            // the +0x15F..+0x167 state bytes.
            entity.StateByte15E = 0;                                     // :69
            entity.StateByte15F = (byte)record.U8(0x48);                 // :74 def->f48
            entity.StateByte160 = (byte)record.U8(0x4F);                 // :73 def->f4F
            entity.AttackState162 = 0;                                   // :75
            entity.StateByte163 = (byte)(record.U8(0x49) | 1);           // :76 def->f49 | 1
            entity.StateByte164 = (byte)record.U8(0x4A);                 // :77 def->f4A
            entity.StateByte165 = (byte)record.U8(0x4B);                 // :78 def->f4B
            entity.StateByte166 = (byte)record.U8(0x4C);                 // :79 def->f4C
            entity.StateByte167 = (byte)record.U8(0x4E);                 // :83 def->f4E
            // :70 gSelectAnimationClip(+0xC8, 0, 1, 0) selects clip 0 of the track the class-5 arm
            // already bound and selected for a non-type-5 record (UnitAnimation constructor).
            // :80-82: +0x158 = *(u16 *)(s1 + 0x10C), the rail mover's BaseSpeed written by
            // gInitRailSegment.c:314-316 when a path exists.
            entity.StateWord158 = entity.RailMover is { IsInitialized: true } initializedRail
                ? initializedRail.BaseSpeed
                : (short)0;
            // :85-89: +0x15A = aa - (PRNG % ((s16)aa >> 1)), reading +0xAA written by
            // gInitAttackSchedulerSlot.c:94 for a nonnegative key.
            ushort aa = unchecked((ushort)(entity.ArmyHandler?.Slot.Range0A ?? 0));
            int divisor = unchecked((short)aa) >> 1;
            if (divisor > 0 && nextRandom is not null)
            {
                uint r = unchecked((uint)nextRandom());
                entity.LockRange15A = unchecked((ushort)(aa - (r % (uint)divisor)));
            }
            // :90-103 via jtbl_80010FAC (asm/us/main.s:1227-1235): modes 0 and 3 halve +0x10C twice
            // (>> 2) if !(StateByte160 & 1) and clamp +0x10E <= +0x10C.
            if (entity.RailMover is { IsInitialized: true } railMover && (entity.StateByte15F == 0 || entity.StateByte15F == 3))
            {
                if ((entity.StateByte160 & 1) == 0)
                    railMover.BaseSpeed = unchecked((short)(railMover.BaseSpeed >> 2));
                if (railMover.TargetSpeed > railMover.BaseSpeed)
                    railMover.TargetSpeed = railMover.BaseSpeed;
            }
        }
        else if (record.Type == Type28EntityType)
        {
            // gInitType28Entity.c:56-75 spawns one kind-0x15 child per present slot of the record's
            // LSRa list (entries 3..6, gSpawnMountedPartChild, 80039418.c) - ported in
            // CactClassFiveLoader.SpawnRecord, which runs inside the parent's SpawnBeforeAppend
            // callback so the ids and the list order match gSpawnQueuedEntity.c:57-59. The tail
            // itself only counts the four slots (:76 arg1[0x73] = i after the loop) and clears the
            // +0xA0 slot it inherited from the class-5 arm (:88 *(u32 *)(arg1 + 0xA0) = 0), so the
            // carrier never fires itself.
            entity.ChildSlotCount = 4;
            entity.ArmyHandler = null;
        }

        return entity;
    }

    /// <summary>The type-20 mounted part at obj +0x158, when present.</summary>
    public MountedCarrierChildEntity? MountedChild => Children[0] as MountedCarrierChildEntity;

    internal void ClearCarrierAttack() => ArmyHandler = null;

    /// <summary>Original <c>Cact</c> mission record.</summary>
    public EntityRecord Record { get; }

    /// <summary>Primary Cobj model (<c>obj +0x28</c>), or null when the record carries none.</summary>
    public Model? Model { get; }

    /// <summary>Animation track (<c>obj +0xC8</c>) started by the message-2 arm, or null.</summary>
    public UnitAnimation? Animation { get; private set; }

    /// <summary>Rail segment and path step of the class-5 body (<c>obj +0xDC</c>).</summary>
    public RailPathMover? RailMover { get; private set; }

    /// <inheritdoc/>
    internal override RailPathMover? ContactRail => RailMover is { IsInitialized: true } rail ? rail : null;

    byte IType26Actor.State15F { get => StateByte15F; set => StateByte15F = value; }
    byte IType26Actor.Flags160 => StateByte160;
    short IType26Actor.SpeedLimit158 => StateWord158;
    AttackSlot? IType26Actor.TargetSlot => ArmyHandler?.Slot;
    EnemyWorld? IType26Actor.TargetWorld => _attackWorld;

    /// <summary>
    /// The <c>obj +0xA0</c> attack scheduler slot of the message-2 arm (<c>gInitRailMoverEntity.c:102</c>),
    /// or null when the dispatch type has no army handler.
    /// </summary>
    public ArmyTypeHandler? ArmyHandler { get; private set; }

    /// <summary>Rotation basis at <c>obj +0x2C</c> (<c>gOrientEntityBasis.c:74-104</c>).</summary>
    public int[] Basis { get; }

    /// <summary>World X (<c>obj +0x50</c>), the rail segment start after message 2.</summary>
    public int X { get; private set; }

    /// <summary>World Y (<c>obj +0x54</c>), the rail start height with the head offset.</summary>
    public int Y { get; private set; }

    /// <summary>World Z (<c>obj +0x58</c>).</summary>
    public int Z { get; private set; }

    /// <summary>Heading vector X (<c>obj +0x140</c>) of the pair direction.</summary>
    public int DirX { get; private set; }

    /// <summary>Heading vector Z (<c>obj +0x140</c>) of the pair direction.</summary>
    public int DirZ { get; private set; }

    /// <summary>Team byte (<c>obj +0x18</c>, from <c>tACT +0x1C</c>).</summary>
    public int Team => Team18;

    /// <summary>Group byte (<c>obj +0x17</c>, from <c>tACT +0x1D</c>).</summary>
    public int Group => Group17;

    /// <summary>Clip index byte <c>obj +0x158</c> of a type-5 record (<c>tACT +0x4A</c>).</summary>
    public byte Clip158 { get; private set; }

    /// <summary>Clip byte <c>obj +0x159</c> of a type-5 record (<c>tACT +0x49 | 1</c>).</summary>
    public byte Clip159 { get; private set; }

    /// <summary>Activation sub-state at <c>obj +0x15A</c> for type 5 (0 after message 2, 1 while activated, 2 after end event).</summary>
    public byte SubState15A { get; private set; }

    /// <summary><c>obj +0x158</c> (s16) of a type-26 record: speed limit copied from <c>+0x10C</c> (<c>gSetupType26Entity.c:80-82</c>).</summary>
    public short StateWord158 { get; private set; }

    /// <summary><c>obj +0x15A</c> (u16) of a type-26 record: randomized lock range from <c>+0xAA</c> (<c>gSetupType26Entity.c:85-89</c>).</summary>
    public ushort LockRange15A { get; private set; }

    /// <summary><c>obj +0x15E</c> of a type-26 record: active animation clip id (<c>gSetupType26Entity.c:69</c>, <c>gUpdateType26Actor.c:125</c>).</summary>
    public byte StateByte15E { get; private set; }

    /// <summary>
    /// <c>obj +0x15F</c> of a type-26 record: the mode byte the setup copies from <c>tACT +0x48</c>
    /// (<c>gSetupType26Entity.c:74</c>), the <c>def-&gt;f48</c> value the <c>jtbl_80010FAC</c> mode
    /// switch of <c>:93</c> dispatches on.
    /// </summary>
    public byte StateByte15F { get; private set; }

    /// <summary>
    /// <c>obj +0x160</c> of a type-26 record: <c>tACT +0x4F</c> (<c>gSetupType26Entity.c:73</c>), the
    /// byte whose bit 0 gates the <c>+0x10C</c> halving of the mode arm (<c>:97-99</c>).
    /// </summary>
    public byte StateByte160 { get; private set; }

    /// <summary><c>obj +0x162</c> of a type-26 record: attack animation sub-state (<c>gSetupType26Entity.c:75</c>, <c>gUpdateType26Actor.c:124-157</c>).</summary>
    public byte AttackState162 { get; private set; }

    /// <summary>
    /// <c>obj +0x163</c> of a type-26 record: <c>tACT +0x49 | 1</c> (<c>gSetupType26Entity.c:76</c>).
    /// The type-26 draw arm submits it as the frame value of <c>gSubmitModelWithUvOffset</c>
    /// (<c>gHandleType26Entity.c:132</c>).
    /// </summary>
    public byte StateByte163 { get; private set; }

    /// <summary><c>obj +0x164</c> of a type-26 record: <c>tACT +0x4A</c> (<c>gSetupType26Entity.c:77</c>).</summary>
    public byte StateByte164 { get; private set; }

    /// <summary><c>obj +0x165</c> of a type-26 record: <c>tACT +0x4B</c> (<c>gSetupType26Entity.c:78</c>).</summary>
    public byte StateByte165 { get; private set; }

    /// <summary><c>obj +0x166</c> of a type-26 record: <c>tACT +0x4C</c> (<c>gSetupType26Entity.c:79</c>).</summary>
    public byte StateByte166 { get; private set; }

    /// <summary><c>obj +0x167</c> of a type-26 record: <c>tACT +0x4E</c> (<c>gSetupType26Entity.c:83</c>).</summary>
    public byte StateByte167 { get; private set; }

    /// <summary>
    /// <c>obj +0x73</c> of a type-28 record: the slot counter the mounted-part loop leaves behind,
    /// i.e. the four slots it walked (<c>gInitType28Entity.c:60,76</c>). 0 for a type that never runs
    /// that loop, whose block word no writer of the C sets.
    /// </summary>
    public byte ChildSlotCount { get; private set; }

    /// <summary>Four <c>{ kind, value }</c> command slots at <c>obj +0x0C</c>.</summary>
    public EntityCommandQueue? CommandQueue { get; set; }

    int IEntityCommandTarget.CommandGroup => Group;

    /// <summary>Number of frame ticks delivered to this entity.</summary>
    public int Message6Count { get; private set; }

    /// <inheritdoc/>
    public override int RecordId => Record.Id;

    /// <inheritdoc/>
    public override int DispatchType => Record.Type;

    /// <inheritdoc/>
    public override (int X, int Z) GroundPosition => (X, Z);

    /// <inheritdoc/>
    public override int Word54 => Y;

    /// <summary>obj+0x84: the rail mover's current speed (gStepPathMover.c:183), 0 without a route.</summary>
    public override int Word84 => RailMover?.CurrentSpeed ?? 0;

    /// <summary>
    /// obj+0x5C: the frame centre under the live basis, which gUpdateFallMotion.c:121-122 stores on
    /// every rail step; <see cref="LiveEntity.Coord"/> only follows the origin.
    /// </summary>
    public override CollisionCoord QueryCoord => Model is { } model
        ? CollisionCoord.FromModel(X, Y, Z, model, Animation?.Frame ?? 0, Basis)
        : base.QueryCoord;

    /// <inheritdoc/>
    public override CollisionCoord? PairCoord => Coord;

    /// <summary>
    /// <see cref="IGroundSurface.Yaw"/>: the answer of message 15, the signed word at
    /// <c>obj +0x12A</c> (<c>800382B4.c</c> <c>L8003870C</c>). That halfword sits at
    /// <c>obj +0xDC + 0x4E</c>, the path mover's old yaw (<see cref="RailPathMover.OldYaw"/>).
    /// </summary>
    int IGroundSurface.Yaw() => RailMover?.OldYaw ?? 0;

    int ICsacNodeId.RecordId => RecordId;
    short ICsacNodeId.NodeId => unchecked((short)RecordId);
    int ICsacNodeId.DispatchType => DispatchType;
    int ICsacNodeId.X => X;
    int ICsacNodeId.Y => Y;
    int ICsacNodeId.Z => Z;
    int ICsacNodeId.Radius => 0;
    int ICsacNodeId.Field17 => Group;
    int ICsacNodeId.Field18 => Team;

    internal void SetGroundRemover(Action<CactClassFiveEntity> removeGround) => _onRemoveGround = removeGround;

    /// <summary>
    /// The live fields <c>func_8006320C</c> reads through the entry's <c>obj</c> pointer: the flag
    /// word at +0x24, the matrix at +0x2C, the frame centre at +0x5C with the probe radius halfword
    /// at +0x6E and the frame index at +0x70 (the same shape a spawned Csac rail mover answers).
    /// </summary>
    internal GroundObjectPose GroundObjectPose()
    {
        short frame = Animation?.Frame ?? 0;
        var coord = Coord ?? CollisionCoord.FromFrameBounds(X, Y, Z, Array.Empty<short[]>());
        return new GroundObjectPose(Flags, Basis, X, Y, Z,
            new Vec3(coord.X, coord.Y, coord.Z), (short)coord.Width, frame);
    }

    /// <summary>Binds the attack world so the frame tick can step the <c>+0xA0</c> slot.</summary>
    internal void ArmAttack(EnemyWorld attackWorld)
    {
        ArgumentNullException.ThrowIfNull(attackWorld);
        if (ArmyHandler is not { HasAttack: true }) return;
        _attackWorld = attackWorld;
        _attackOwner = attackWorld.NewOwner();
        _attackOwner.Source = this;
        _attackOwner.Id = RuntimeId;
        _attackOwner.Mode16 = (byte)DispatchType;
        _attackOwner.Type18 = (byte)Team;
        _attackOwner.Word14 = (ushort)RecordId;
        _attackOwner.LineOfSightProbe = attackWorld.DefaultLineOfSightProbe;
        SyncAttackOwner();
    }

    private void SyncAttackOwner()
    {
        if (_attackOwner is null) return;
        ArmyHandler?.Slot.Target18?.FollowSource();
        if (CommandQueue is { } commands) _attackOwner.BindCommandQueue(commands);
        _attackOwner.PositionX = X;
        _attackOwner.PositionY = Y;
        _attackOwner.PositionZ = Z;
        _attackOwner.Vec5CX = Coord?.X ?? X;
        _attackOwner.Vec5CY = Coord?.Y ?? Y;
        _attackOwner.Vec5CZ = Coord?.Z ?? Z;
        _attackOwner.FacingX = DirX;
        _attackOwner.FacingY = 0;
        _attackOwner.FacingZ = DirZ;
        _attackOwner.HeadingX = DirX;
        _attackOwner.HeadingY = 0;
        _attackOwner.HeadingZ = DirZ;
        _attackOwner.Radius68 = Coord?.Radius ?? 0;
        _attackOwner.Team14 = unchecked((ushort)Team);
        _attackOwner.FlagWord24 = Flags;
        _attackOwner.State1C = (Flags & RetiredFlag) != 0 ? unchecked((short)-1) : (short)0;
    }

    /// <summary>
    /// Port of <c>gOrientEntityBasis</c> (<c>func_80037EB4</c>, <c>gOrientEntityBasis.c:74-104</c>)
    /// for the three branches the port models. The gate is the entity's <c>+0x118</c> flag word, the
    /// rail mover's flags:
    /// <list type="bullet">
    /// <item><c>0x300</c> (both): <c>pos.y = gGetGroundHeight(&amp;pos, 0, 0, 0)</c> then the fixed
    /// yaw basis from the pair direction at <c>+0x140</c>.</item>
    /// <item><c>0x200</c> only: the surface normal of <c>func_80066F78</c> is blended 1:3 into the
    /// up row and <c>gBuildBasisFromPair</c> (<c>func_800192AC</c>, <c>gBuildBasisFromPair.c:49-55</c>)
    /// rebuilds the basis from it and the pair direction.</item>
    /// <item><c>0x100</c> only: the fixed yaw basis.</item>
    /// <item>neither: <c>gBuildRotationMatrix</c> (<c>func_800188D0</c>,
    /// <see cref="MechWalker.RotationMatrix"/>) from <c>+0x12A</c> and the angle words at
    /// <c>+0x130</c>/<c>+0x136</c>, which no ported writer touches, so they read 0.</item>
    /// </list>
    /// </summary>
    private void OrientBasis(Func<Vec3, GroundProbe>? probeGround)
    {
        uint flags = RailMover?.Flags ?? 0;

        if ((flags & 0x200) != 0)
        {
            var probe = probeGround?.Invoke(new Vec3(X, Y, Z));
            if (probe is { } surface) Y = surface.Height;
            if ((flags & 0x100) != 0)
            {
                FixedYawBasis();
                return;
            }
            if (probe is { Normal: { } normal })
            {
                // tmp = (normal + basis[1] * 3) >> 2, basis[1] = rows 3..5 of the +0x2C matrix; the
                // fresh entity block holds a zero basis.
                int[] up = { (normal.X + Basis[3] * 3) >> 2, (normal.Y + Basis[4] * 3) >> 2,
                    (normal.Z + Basis[5] * 3) >> 2 };
                var row0 = new int[3];
                MechMath.GteCross(up, new[] { DirX, 0, DirZ }, row0);
                MechMath.Normalize(row0);
                var row2 = new int[3];
                MechMath.GteCross(row0, up, row2);
                Array.Copy(new[] { row0[0], row0[1], row0[2], up[0], up[1], up[2], row2[0], row2[1], row2[2] },
                    Basis, 9);
                return;
            }
            MechWalker.RotationMatrix(RailMover?.OldYaw ?? 0, 0, 0, Basis);
            return;
        }

        if ((flags & 0x100) != 0)
        {
            FixedYawBasis();
            return;
        }

        MechWalker.RotationMatrix(RailMover?.OldYaw ?? 0, 0, 0, Basis);
    }

    /// <summary>
    /// The <c>fixed</c> label of <c>gOrientEntityBasis.c:84-93</c>: rows 1/2 and 0 from
    /// <c>a = +0x140.z</c> and <c>b = +0x140.x</c>, i.e. the pair direction:
    /// <c>{a, 0, -b}, {0, 0x10000, 0}, {b, 0, a}</c>.
    /// </summary>
    private void FixedYawBasis()
    {
        Basis[0] = DirZ; Basis[1] = 0; Basis[2] = -DirX;
        Basis[3] = 0; Basis[4] = 0x10000; Basis[5] = 0;
        Basis[6] = DirX; Basis[7] = 0; Basis[8] = DirZ;
    }

    /// <inheritdoc/>
    public override int HandleMessage(int message, EntityWorld world, object? data)
    {
        ArgumentNullException.ThrowIfNull(world);
        bool activatedClassFive = Record.Type == Type5EntityType && SubState15A == 1;
        switch (message)
        {
            case 1:
                // jtbl_800113DC[0] = 0x80038310 (0x15C); jtbl_8001104C[0] = 0x8002C438 (0x168).
                return Record.Type == Type26EntityType ? 0x168 : 0x15C;
            case 2:
                // The message-2 arm runs once, at load time (Create); the port never re-sends it.
                return 0;
            case 3:
                // jtbl_800113DC[2] = 0x80038614 (gSubmitModelWithUvOffset in LevelScene.Render);
                // jtbl_8001104C[2] = 0x8002C524 (gSubmitModelWithUvOffset(s0, +0x163) in LevelScene.Render).
                return 0;
            case 4:
                // jtbl_800113DC[3] = 0x800383E0 (asm/us/main.s:1583,47452-47498; gHandleType5Entity.c:205-248):
                // class-5 activation arm (requires +0x16 == 5, model+0x10 != 0, +0x158 != 0xFF).
                if (Record.Type == Type5EntityType && Model is { AnimationClips.Count: > 0 } model && Clip158 != 0xFF)
                {
                    if (SubState15A == 0)
                    {
                        Health = 1;
                        SubState15A = 1;
                        if (RailMover is { } rail) rail.Flags |= 0x40u;          // +0x118 |= 0x40
                        Flags |= 1u;                                              // +0x24 |= 1
                        if (Animation is { } anim && Clip158 < model.AnimationClips.Count)
                            MechAnimation.Play(anim.Track, Clip158, 1, 1);        // :239
                        world.OnActivateSlotTypes?.Invoke(this, (Flags19 >> 3) & 0x1E); // :240 gSpawnEntitySlotTypes
                        return 0;
                    }
                    if (SubState15A == 1)
                    {
                        Health = 1;                                               // :246
                        return 0;
                    }
                }
                // jtbl_8001104C[3] = 0x8002C4EC (gHandleType26Destruction, unported) falls through to base.
                return BaseHandler(message, this, world, data);
            case 5:
                if (Record.Type == Type28EntityType)
                {
                    // gHandleType28Entity.c:100-112: retire every present child with a nonzero id
                    // (gRetireEntity) and clear its +0x158 slot before the class-5 msg-5 tail.
                    for (int i = 0; i < Children.Length; i++)
                    {
                        if (Children[i] is not MountedCarrierChildEntity child) continue;
                        if (child.RuntimeId != 0) LiveEntity.Retire(child, world);
                        Children[i] = null;
                    }
                }
                else if (MountedChild is { } retiringChild) retiringChild.Health = -1;
                // jtbl_800113DC[4] = 0x80038650 (asm/us/main.s:1584,47618-47652; gHandleType5Entity.c:313-340):
                // hit-point nibble decrement (unported) and +0x118 & 0x4000 gRemoveGroundKeyEntry (:337,
                // asm/us/main.s:47644), then base handler.
                if (((RailMover?.Flags ?? 0) & 0x4000) != 0) _onRemoveGround?.Invoke(this);
                return BaseHandler(message, this, world, data);
            case 6:
                Message6Count++;
                if (data is int dt && dt > 0)
                {
                    StepFrame(dt, world);
                    StepChildren(dt, world);
                }
                // The shared tail of :196-202 needs gStepIdleActorTurn (func_800381D4), unported.
                return 0;
            case 7:
            case 8:
                // jtbl_800113DC[6..7] = 0x80038718 (asm/us/main.s:1586-1587): both fall through to base.
                return BaseHandler(message, this, world, data);
            case 9:
                // jtbl_800113DC[8] = 0x80038334 (asm/us/main.s:1588,47406-47420): activated class-5 guard,
                // then gEntityBaseHandler (in this port, AreaHit radial contact damage).
                if (activatedClassFive) return 0;
                int result9 = BaseHandler(message, this, world, data);
                SyncChildrenDamage(world);
                return Record.Type is MountedTurretCarrier.EntityType or Type28EntityType ? 0 : result9;
            case 10:
                // jtbl_800113DC[9] = 0x80038718 (asm/us/main.s:1589) -> gEntityBaseHandler (returns 1).
                return BaseHandler(message, this, world, data);
            case 11:
                // jtbl_800113DC[10] = 0x8003836C (asm/us/main.s:1590,47421-47433): activated class-5 guard,
                // then gResolveRailMoverContact (func_800379D4); jtbl_8001104C[10] = 0x8002C468 for type 26.
                if (activatedClassFive) return 0;
                if (ContactRail is not { } contactRail) BaseHandler(message, this, world, data);
                else if (Record.Type == Type26EntityType)
                    Type26TargetContact.Handle(message, this, this, contactRail, world, data);
                else RailMoverContact.Resolve(message, this, contactRail, world, data);
                SyncChildrenDamage(world);
                return 0;
            case 12:
                // jtbl_800113DC[11] = 0x800385FC (asm/us/main.s:1591,47597-47601) and jtbl_8001104C[11] =
                // 0x8002C538: returns +0x11E (the mover's TargetArg) when selector == 6, else base.
                return data is int selector && selector == 6 ? (RailMover?.TargetArg ?? 0)
                    : BaseHandler(message, this, world, data);
            case 13:
                // jtbl_800113DC[12] = 0x80038498 (asm/us/main.s:1592,47499-47503) and jtbl_8001104C[12] =
                // 0x8002C454: gUpdateChaseApproachSpeed (func_80037B28), returns 0.
                if (ContactRail is { } chaseRail) RailMoverContact.UpdateApproachSpeed(this, chaseRail);
                return 0;
            case 14:
                // jtbl_800113DC[13] = 0x80038334 (asm/us/main.s:1593): activated class-5 guard, then base.
                if (activatedClassFive) return 0;
                int result14 = BaseHandler(message, this, world, data);
                SyncChildrenDamage(world);
                return Record.Type is MountedTurretCarrier.EntityType or Type28EntityType ? 0 : result14;
            case 15:
                // jtbl_800113DC[14] = 0x8003870C (asm/us/main.s:1594,47666): +0x12A (OldYaw);
                // jtbl_8001104C[14] = 0x8002C55C -> gEntityBaseHandler.
                return Record.Type == Type26EntityType
                    ? BaseHandler(message, this, world, data)
                    : (RailMover?.OldYaw ?? 0);
            case 16:
                // jtbl_8001104C[15] = 0x8002C550 (gHandleType26Entity.c:141): +0x163.
                if (Record.Type == Type26EntityType) return StateByte163;
                // jtbl_800113DC[15] = 0x800386D8 (asm/us/main.s:1595,47653-47664; gHandleType5Entity.c:342-349):
                // 1 while +0x16 != 5 or (+0x28)->+0x10 == 0, else +0x159.
                if (Record.Type != Type5EntityType || Model is null) return 1;
                return Clip159;
            default:
                return BaseHandler(message, this, world, data);
        }
    }

    /// <summary>
    /// The per-frame child arm of the carrier handlers: type 20 copies its health word onto the
    /// child before gUpdateMountedTurret (gHandleMountedTurretCarrierMessages.c:96-99); type 28
    /// ticks every present child and then runs the flag/health sync tail
    /// (gHandleType28Entity.c:86-96,114-141).
    /// </summary>
    private void StepChildren(int dt, EntityWorld world)
    {
        if (Record.Type == Type28EntityType)
        {
            foreach (var child in Children.OfType<MountedCarrierChildEntity>())
                child.StepFromParent(dt, copyHealthBeforeTick: false);
            SyncChildrenDamage(world);
            return;
        }
        MountedChild?.StepFromParent(dt);
    }

    /// <summary>
    /// The damage sync tail of msgs 9/11/14 (and the type-28 msg-6 tail): every present child
    /// receives the parent's flag bit 0x02000000 and health word; the type-28 arm skips children
    /// whose per-slot flag byte carries bit 0x1 (gHandleType28Entity.c:127-141).
    /// </summary>
    private void SyncChildrenDamage(EntityWorld world)
    {
        bool gate = Record.Type == Type28EntityType;
        foreach (var child in Children.OfType<MountedCarrierChildEntity>())
            child.SyncDamage(world, gate);
    }

    /// <summary>
    /// Per-frame body on message 6: type 26 runs <c>gUpdateType26Actor</c>
    /// (<c>gUpdateType26Actor.c:124-165</c>), while types 5/28 run the class-5 animation, attack
    /// scheduler and fall-motion body (<c>gHandleType5Entity.c:255-296</c>).
    /// </summary>
    private void StepFrame(int dt, EntityWorld world)
    {
        if (Record.Type == Type26EntityType)
        {
            StepType26Frame(dt, world);
            return;
        }

        if (_nextRandom is null) return;
        if (Animation is { } animation && Model is { AnimationClips.Count: > 0 })
        {
            // :282-283: gAdvanceAnimTrack(self, self->unkC8, scale, 0) then
            // gSetModelFrame(&self->model, self->unkD4). The scale is the frame delta; the
            // (+0xCC)->+0x01 flag and the +0x84 multiplier of :258-264 are not modelled.
            uint events = animation.Advance(dt);
            if (RailMover is { } moving) moving.ModelFrame = animation.Frame;
            // :284-289: a halved event word of 3 ends an activated type-5 piece.
            if (Record.Type == Type5EntityType && (events >> 1) == 3 && SubState15A == 1)
            {
                Health = -1;
                SubState15A = 2;
                return;
            }
        }

        if (ArmyHandler is { } handler && _attackOwner is not null && _attackWorld is not null)
        {
            // :292-293: step the +0xA0 slot with the entity block as both actor and context.
            SyncAttackOwner();
            handler.Step(dt, _attackOwner, _attackWorld);
        }

        StepRailMotion(dt);
    }

    /// <summary>
    /// Type-26 frame step (<c>gHandleType26Entity.c:127-129</c> -> <c>gUpdateType26Actor.c:124-165</c>):
    /// drives the track with <c>+0x162/+0x15E/+0x167/+0x84</c> speed selection, dispatches packed
    /// animation events 1/2/3 (<c>fireFlag: 0</c> vs <c>gFireEntityWeapon</c> vs retire), gates
    /// the idle scheduler step (<c>fireFlag: 1</c>) on <c>!+0x162 &amp;&amp; +0x15F not in {7, 8}</c>,
    /// and skips rail motion in state 7.
    /// </summary>
    private void StepType26Frame(int dt, EntityWorld world)
    {
        // gUpdateType26Actor.c:123: process the shared entity queue before animation and scheduler.
        byte state = StateByte15F, flags = StateByte160;
        Type26StateCommands.Process(CommandQueue, ref state, ref flags, StateWord158, RailMover);
        StateByte15F = state;
        StateByte160 = flags;
        if (AttackState162 != 0 && StateByte15E != StateByte164 && StateByte15E != unchecked((byte)(StateByte164 + 1)))
            AttackState162 = 0;                                           // :124-129

        int speed;
        if (StateByte15E == StateByte167)
            speed = unchecked(dt * 21);                                   // :130-131
        else if (AttackState162 != 0 || StateByte15F is 7 or 8)
            speed = dt;                                                   // :132-133
        else
            speed = unchecked((RailMover?.CurrentSpeed ?? 0) * dt);       // :134-135

        if (Animation is { } animation && Model is { AnimationClips.Count: > 0 } model)
        {
            uint ev = animation.Advance(speed) >> 1;                      // :137
            while (ev != 0)                                               // :138-155
            {
                switch (ev)
                {
                    case 1:
                        if (ArmyHandler is { } h1 && _attackOwner is not null && _attackWorld is not null)
                        {
                            SyncAttackOwner();
                            if (h1.Step(dt, _attackOwner, _attackWorld, fireFlag: 0) != 0) // :141
                            {
                                AttackState162 = 2;                       // :142
                                int clip = StateByte164 + 1;
                                if ((uint)clip < (uint)model.AnimationClips.Count)
                                    MechAnimation.Play(animation.Track, clip, 1, 1); // :143
                            }
                        }
                        break;
                    case 2:
                        AttackState162 = 1;                               // :147
                        if (ArmyHandler is { } h2 && _attackOwner is not null && _attackWorld is not null)
                        {
                            SyncAttackOwner();
                            EnemyWeaponFire.FireUnchecked(h2.Slot, _attackOwner, _attackOwner, 1, _attackWorld); // :148
                        }
                        break;
                    case 3:
                        LiveEntity.RetireBase(this, world, retire: true, footprint: true); // :151
                        return;
                }
                ev >>= 6;                                                 // :154
            }
            if (RailMover is { } moving) moving.ModelFrame = animation.Frame; // :156
        }

        if (AttackState162 == 0 && StateByte15F is not (7 or 8)
            && ArmyHandler is { } idleHandler && _attackOwner is not null && _attackWorld is not null)
        {
            SyncAttackOwner();
            idleHandler.Step(dt, _attackOwner, _attackWorld, fireFlag: 1); // :157-159
        }

        if (StateByte15F == 7) return;                                    // :160-163
        StepRailMotion(dt);                                               // :165
    }

    private void StepRailMotion(int dt)
    {
        if (_nextRandom is null || RailMover is not { IsInitialized: true } rail) return;

        // :295: gUpdateFallMotion(self, dt) (func_8003802C) writes obj +0x50/+0x54/+0x58 and the
        // pair direction at +0x140.
        if (Record.Type == Type26EntityType && CommandQueue is { } commands) rail.BindCommandQueue(commands);
        rail.Step(dt, _nextRandom, _groundHeight, _querySurfaceHeight);
        X = rail.X;
        Y = rail.Y;
        Z = rail.Z;
        DirX = rail.Dir[0];
        DirZ = rail.Dir[2];
        if (Coord is { } coord) Coord = coord with { X = X, Y = Y, Z = Z };
        SyncAttackOwner();
    }
}

/// <summary>
/// Port of the default entity spawn of <c>gLoadActorChunk</c> (<c>func_8004D6D4</c>,
/// <c>8004D6D4.c:163</c>) for the class-5 <c>Cact</c> records (<see cref="CactClassFiveEntity.EntityTypes"/>):
/// spawns the shipped records into <see cref="EntityWorld"/> at scene load, in archive order, with
/// the message-2 arm of <c>gHandleType5Entity</c> and the <c>flags &amp; 0x4000</c> ground-object
/// registration of <c>gInitRailMoverEntity.c:124-126</c>.
/// </summary>
public static class CactClassFiveLoader
{
    /// <summary>
    /// The <c>Cnet</c> network a class-5 record names in its <c>aRSL</c> list, resolved against the
    /// mission's loaded <c>Cnet</c> tables (<see cref="CsacUnitSpawner.PathNetworks"/>,
    /// <c>800511E4.c</c>), or null when the record names none.
    /// </summary>
    public static PathNetwork? ResolvePathNetwork(EntityRecord record,
        IDictionary<int, PathNetwork>? networks)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (networks is null) return null;
        foreach (var resource in record.Resources)
        {
            if (resource.Type == "Cnet" && networks.TryGetValue(resource.Id, out var network))
                return network;
        }
        return null;
    }

    /// <summary>
    /// Spawns every qualifying class-5 <c>Cact</c> record from <paramref name="records"/> into
    /// <paramref name="world"/> in archive order and queues/applies its map occupancy in
    /// <paramref name="registry"/>.
    /// </summary>
    public static IReadOnlyList<CactClassFiveEntity> LoadFromRecords(
        IReadOnlyList<EntityRecord> records,
        EntityWorld world,
        MapObjectRegistry? registry,
        Func<int, Model?> resolveModel,
        Func<EntityRecord, PathNetwork?>? resolvePathNetwork = null,
        AttackDefinitionTable? attackTable = null,
        EnemyWorld? attackWorld = null,
        Func<int, IReadOnlyList<AnimationClip>?>? animationClips = null,
        Func<int>? nextRandom = null,
        Func<EntityRecord, bool>? shouldLoad = null,
        Func<Vec3, GroundProbe>? probeGround = null,
        Func<int, int, int>? groundHeight = null,
        Func<int, int, int, int>? querySurfaceHeight = null)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(resolveModel);

        var loaded = new List<CactClassFiveEntity>();
        foreach (var record in records)
        {
            var entity = SpawnRecord(record, world, registry, resolveModel, resolvePathNetwork,
                attackTable, attackWorld, animationClips, nextRandom, shouldLoad, probeGround,
                groundHeight, querySurfaceHeight);
            if (entity is not null) loaded.Add(entity);
        }
        return loaded;
    }

    /// <summary>
    /// The gInitType28Entity.c:62 presence test for type-28 slot <paramref name="slot"/>: the
    /// resolved aRSL entry 3+slot word must be nonzero. Retail resolves each nonzero pair through
    /// func_80019BF0 (gFindRegisteredResource, gLoadActorChunk.c:146-156) against the live registry
    /// D_8009F5B8 at spawn time; the port approximates registry membership with the mission model
    /// table (the entry must be a Cobj with a nonzero id that resolves to a loaded model). On every
    /// shipped type-28 record the raw nonzero word and the resolved model agree.
    /// </summary>
    private static bool Type28SlotPresent(EntityRecord record, int slot, Func<int, Model?> resolveModel)
    {
        var resources = record.Resources;
        if (resources.Count <= 3 + slot) return false;
        var entry = resources[3 + slot];
        return entry.Type == "Cobj" && entry.Id != 0 && resolveModel(entry.Id) is not null;
    }

    /// <summary>
    /// Spawns one class-5 <c>Cact</c> record into <paramref name="world"/> as the archive-order walk
    /// of <c>gLoadActorChunk</c> reaches it: the inline-load-script filter, the message-2 arm, the
    /// sequential runtime id + D_8009FA40 append and the map-occupancy queueing. Returns null when
    /// the record is not a class-5 <c>Cact</c> record or the filter suppresses it.
    /// </summary>
    public static CactClassFiveEntity? SpawnRecord(
        EntityRecord record,
        EntityWorld world,
        MapObjectRegistry? registry,
        Func<int, Model?> resolveModel,
        Func<EntityRecord, PathNetwork?>? resolvePathNetwork = null,
        AttackDefinitionTable? attackTable = null,
        EnemyWorld? attackWorld = null,
        Func<int, IReadOnlyList<AnimationClip>?>? animationClips = null,
        Func<int>? nextRandom = null,
        Func<EntityRecord, bool>? shouldLoad = null,
        Func<Vec3, GroundProbe>? probeGround = null,
        Func<int, int, int>? groundHeight = null,
        Func<int, int, int, int>? querySurfaceHeight = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(resolveModel);

        if (record.Container != EntityContainer.Cact || !CactClassFiveEntity.EntityTypes.Contains(record.Type))
            return null;
        if (shouldLoad is not null && !shouldLoad(record)) return null;

        var entity = CactClassFiveEntity.Create(record, resolveModel,
            resolvePathNetwork?.Invoke(record), attackTable, animationClips, nextRandom, probeGround,
            groundHeight, querySurfaceHeight);
        if (entity is null) return null;

        // gSpawnQueuedEntity assigns the parent id before message 2 and appends it after children.
        world.SpawnBeforeAppend(entity, () =>
        {
            // gInitEntityBase.c:167 runs before the rail setup's ground-registration tail.
            registry?.QueueOrApplyEntityOccupancy(entity);
            if (((entity.RailMover?.Flags ?? 0) & 0x4000) != 0 && registry is not null &&
                registry.RegisterGroundObject(GroundObjectEntry.ForEntity(entity, entity.Model, 0,
                    entity.GroundObjectPose)))
                entity.SetGroundRemover(e => registry.RemoveGroundObject(e));

            if (record.Type == MountedTurretCarrier.EntityType || record.Type == CactClassFiveEntity.Type28EntityType)
            {
                // gSetupMountedTurretCarrier.c:76-79 (type 20, one child) and gInitType28Entity.c:60-75
                // (type 28, one child per present LSRa slot 3+i, in slot order): spawn child, clear
                // +0xA0, set child +0x24 bit 0x10, then queue occupancy a second time. The child's
                // +0xA0 slot is the copy gInitActorFromSpawn.c makes of the carrier's slot unless the
                // per-slot flag byte (tACT +0x4C+i) carries bit 0x4; the port initializes the same
                // slot directly from the descriptor the copy would carry (tACT +0x24 for slot 0, the
                // per-slot config at +0x44+0x10i for type-28 slots i>0).
                int slots = record.Type == CactClassFiveEntity.Type28EntityType ? 4 : 1;
                for (int slot = 0; slot < slots; slot++)
                {
                    if (slots > 1 && !Type28SlotPresent(record, slot, resolveModel))
                    {
                        entity.Children[slot] = null; // gInitType28Entity.c:73 writes 0 for absent slots.
                        continue;
                    }
                    var attack = (record.U8(0x4C + slot) & 4) == 0
                        ? ArmyTypeHandler.CreateMountedPartSlot(record, attackTable,
                            slot == 0 ? 0x24 : 0x44 + 0x10 * slot)
                        : null;
                    var child = new MountedCarrierChildEntity(entity, resolveModel, slot, attack);
                    world.SpawnBeforeAppend(child, () =>
                    {
                        registry?.QueueOrApplyEntityOccupancy(child); // gInitEntityBase.c:167
                        child.FinishSpawn();                        // gInitActorFromSpawn.c:232-240
                    });
                    entity.Children[slot] = child;
                    child.Flags |= 0x10;
                    registry?.QueueOrApplyEntityOccupancy(child);
                    child.ArmChildAttack(attackWorld, nextRandom);
                }
                if (record.Type == MountedTurretCarrier.EntityType)
                    entity.ClearCarrierAttack();                    // gSetupMountedTurretCarrier.c:77
            }
        });
        if (attackWorld is not null) entity.ArmAttack(attackWorld);
        return entity;
    }
}
