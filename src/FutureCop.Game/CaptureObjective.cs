using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// An entity that may take an outpost, as gTryCaptureObjective (func_8002D1A0) reads it.
/// </summary>
/// <param name="Id">obj+0x14, the entity id.</param>
/// <param name="Type">obj+0x16: 1 player, 0x12 player companion/carrier (dereferenced via <paramref name="Carried"/>), 5 ground unit, 0x25 strategic drone are accepted (8002D1A0.c:140-152).</param>
/// <param name="Team">obj+0x18.</param>
/// <param name="X">Capture point x (obj+0x5C).</param>
/// <param name="Y">Capture point y (obj+0x60).</param>
/// <param name="Z">Capture point z (obj+0x64).</param>
/// <param name="Radius">obj+0x68, the model instance radius (func_80013AF0:83 stores it shifted left by four).</param>
/// <param name="Busy">For a player: <c>e-&gt;unkAC-&gt;unk40 != 0</c>, which 8002D1A0.c:147 rejects. In retail, control block +0x40 is <c>control-&gt;special.phase</c> (80055E10.c:13,65; 800573A4.c:261-262; 8005780C.c:43-56), so 0 is the L1 press edge (<see cref="WeaponInput.PhasePressed"/>).</param>
/// <param name="Carried">obj+0xB4: for a type-0x12 carrier/companion entity (80057914.c:71,94; 80059ABC.c:64), the linked entity that 8002D1A0.c:141-144 dereferences to; null aborts the capture.</param>
public sealed record CaptureCandidate(int Id, int Type, int Team, int X, int Y, int Z, int Radius,
    bool Busy = false, CaptureCandidate? Carried = null)
{
    /// <summary>Entity type of a player companion/carrier whose +0xB4 points to the player (8002D1A0.c:140-144, 80057914.c:94).</summary>
    public const int CarrierType = 0x12;

    /// <summary>
    /// Retail <c>e-&gt;unkAC-&gt;unk40 != 0</c> predicate (8002D1A0.c:147): returns true (rejected) when
    /// <see cref="WeaponInput.SpecialPhase"/> is not on the press edge (<see cref="WeaponInput.PhasePressed"/> == 0).
    /// </summary>
    public static bool IsSpecialActionBlocked(int specialPhase) => specialPhase != WeaponInput.PhasePressed;
}

/// <summary>
/// The linked child entity (<c>obj-&gt;unk104</c>) spawned from the second aRSL model of a type-0x24
/// outpost (8002C584.c:297-300). Retail type-0x24 outposts leave <c>obj-&gt;unk100</c> null
/// (8002C584.c:303,323).
/// </summary>
public sealed class ObjectiveChildPart : LiveEntity
{
    /// <summary>Flags ORed onto unk104 at spawn (8002C584.c:299-300).</summary>
    public const uint InitialFlags = 0x00A00000;

    /// <summary>aRSL Cobj 1 model id.</summary>
    public int ModelId { get; }

    /// <summary>unk104-&gt;unk18: owning team, mirrored on capture (8002D1A0.c:201).</summary>
    public int Team { get => Team18; internal set => Team18 = unchecked((byte)value); }

    // Health (unk104->unk1C, mirrored by messages 9/11/14, 8002D664.c:160) and Flags (+0x24: bit
    // 0x2000000 mirrored by 8002D664.c:155-159, bit 8 set by message 4, 8002D664.c:173) are the
    // inherited LiveEntity words.

    /// <summary>unk104-&gt;unk92: mirrored on capture (8002D1A0.c:209).</summary>
    public int Value92 { get => Uv92; internal set => Uv92 = (byte)value; }

    /// <summary>unk104-&gt;unk93: mirrored on capture (8002D1A0.c:211).</summary>
    public int Value93 { get => Uv93; internal set => Uv93 = (byte)value; }

    /// <summary>unk104-&gt;unkB4: the outpost that spawned this part (8002C584.c:298).</summary>
    public CaptureObjective? Parent { get; internal set; }

    /// <summary>True once the retirement sweep unlinked the part (8004D598.c:66).</summary>
    public bool Freed { get; private set; }

    public ObjectiveChildPart(int modelId, int team = 0, int value92 = 0, int value93 = 0, uint flags = InitialFlags)
    {
        ModelId = modelId;
        Team = team;
        Value92 = value92;
        Value93 = value93;
        Flags = flags;
    }

    /// <summary>The source record's id, copied by gInitEntityBase (8002A5F4.c:119) from the outpost's state block.</summary>
    public override int RecordId => Parent?.Id ?? 0;

    /// <summary>
    /// 0x24: gInitObjectFromDef spawns the part from the outpost's own state block, whose kind byte
    /// +0x04 gInitEntityBase copies to +0x16 (8002C584.c:285-297, 8002A5F4.c:121); only its handler
    /// differs (gHandleType11EntityMessages, 8002C584.c:282).
    /// </summary>
    public override int DispatchType => CaptureObjective.EntityType;

    /// <inheritdoc/>
    public override (int X, int Z) GroundPosition => Parent is { } p ? (p.X, p.Z) : (0, 0);

    /// <summary>obj+0x54: the ground-placed y of gInitType11Entity, which <see cref="CaptureObjective.Y"/> holds.</summary>
    public override int Word54 => Parent?.Y ?? 0;

    /// <summary>
    /// obj+0x5C: frame 0's centre under the part's own yaw (gInitType11Entity.c:185-186);
    /// <see cref="LiveEntity.Coord"/> is bound with the identity basis.
    /// </summary>
    public override CollisionCoord QueryCoord => Parent is { } p && Coord?.PartPose is { } pose
        ? CollisionCoord.FromModel(p.X, p.Y, p.Z, pose.Model, 0, ScriptRender.Rotation(p.ChildAngle, 0, 0).W)
        : base.QueryCoord;

    /// <summary>
    /// gHandleType11EntityMessages (8002DEA8.c:60-100) for the chain's messages: message 10 is the
    /// identity answer (:70-78), message 9 is blocked while linked (:79-83), messages 11/14 go to the
    /// outpost (:84-90), message 6 only steps the animation (:91-96, not ported) and everything else -
    /// message 4 and 5 included - is the base handler (:97-98).
    /// </summary>
    public override int HandleMessage(int message, EntityWorld world, object? data)
    {
        switch (message)
        {
            case 10:
            {
                // unk100 of a type-0x24 outpost is null (8002C584.c:323).
                int flag = !ReferenceEquals(Parent, data) ? 1 : 0;               // :71-74
                if (Parent is not null && data is null) flag = 0;                 // :75-77
                return flag;
            }
            case 9:
                if (Parent is not null) return 0;                                 // :80-82
                return BaseHandler(message, this, world, data);
            case 11:
            case 14:
                if (Parent is not null)                                           // :86
                {
                    Parent.HandleMessage(message, world, data);                   // :87
                    return 0;
                }
                return BaseHandler(message, this, world, data);
            case 6:
                return 0;
            default:
                return BaseHandler(message, this, world, data);
        }
    }

    /// <inheritdoc/>
    protected internal override void OnFreed() => Freed = true;
}

/// <summary>
/// A capturable outpost: entity type 0x24, handled by gHandleLinkedPropEntity (func_8002D664), whose
/// message 10 runs gTryCaptureObjective (func_8002D1A0) against the touching entity.
/// </summary>
/// <remarks>
/// The capture parameters come from the tACT source block: gInitObjectFromDef copies st+0x48..+0x4D to
/// obj+0xF6..+0xFB, the u16 st+0x4E to obj+0xFC, clears obj+0xFE and sets bit 0 of obj+0x24
/// (8002C584.c:326-336; st is u16 at +0x4E, 8002C584.c:65).
/// </remarks>
public sealed class CaptureObjective : LiveEntity, IEntityCommandTarget
{
    /// <summary>Entity type of an outpost (func_8002D664:132).</summary>
    public const int EntityType = 0x24;

    /// <summary>Constant part of the capture radius (func_8002D1A0:157).</summary>
    public const int BaseReach = 0x4000;

    /// <summary>Flag of obj+0x24 that lets a capture run the obj+0x9C script (8002D1A0.c:238).</summary>
    public const uint ScriptFlag = 0x100000;

    /// <summary>Flag of obj+0x24 mirrored onto child parts by messages 9/11/14 (8002D664.c:155-167).</summary>
    public const uint DamageSyncFlag = 0x2000000;

    /// <summary>Flag bit ORed onto child parts by message 4 retire (8002D664.c:171-177).</summary>
    public const uint ChildRetireFlag = 8;

    public int Id { get; }
    public int X { get; }
    public int Y { get; }
    public int Z { get; }

    /// <summary>obj+0xF6 / +0xF7: the two teams that may capture; the first one is mode 1.</summary>
    public int TeamA { get; }
    public int TeamB { get; }

    /// <summary>obj+0xF8 / +0xF9: the value obj+0x23 takes for a mode-1 / mode-2 capture.</summary>
    public int MarkA { get; }
    public int MarkB { get; }

    /// <summary>obj+0xFA / +0xFB: added, times the mode, to obj+0x92 / +0x93.</summary>
    public int StepA { get; }
    public int StepB { get; }

    /// <summary>obj+0xFC: the record's reach word; the radius adds it shifted left by four.</summary>
    public int ReachWord { get; }

    /// <summary>obj+0xFE: 0 while open, 1 or 2 after the capture (by <see cref="TeamA"/> / <see cref="TeamB"/>).</summary>
    public int CaptureMode { get; private set; }

    /// <summary>obj+0x18: the owning team.</summary>
    public int Team { get => Team18; private set => Team18 = unchecked((byte)value); }

    /// <summary>obj+0x23, set to <see cref="MarkA"/> or <see cref="MarkB"/> by a capture.</summary>
    public int Mark { get; private set; }

    /// <summary>obj+0xA8 (copied to +0xDC): the team the captured outpost now opposes.</summary>
    public int OpposingTeam { get; private set; }

    /// <summary>obj+0xA6: set to 4 on capture (8002D1A0.c:202).</summary>
    public byte StateA6 { get; private set; }

    /// <summary>obj+0xDE: set to 4 on capture (8002D1A0.c:203).</summary>
    public byte StateDE { get; private set; }

    /// <summary>obj+0x17: group byte copied from tACT +0x1D (8002A5F4.c:120).</summary>
    public int Group => Group17;

    /// <summary>Four { kind, value } command slots at obj+0x0C (gSendEntityCommand, 8004DA84.c:57-63).</summary>
    public EntityCommandQueue? CommandQueue { get; set; }

    int IEntityCommandTarget.CommandGroup => Group;

    /// <summary>obj+0xDF: prop flags derived from tACT +0x40 (8002C584.c:357-405).</summary>
    public int PropFlags { get; private set; }

    /// <summary>obj+0xE8: angular turn/spin speed (8002C584.c:372, 381).</summary>
    public int Speed { get; private set; }

    /// <summary>obj+0xEA: range word from tACT +0x3E (8002C584.c:373).</summary>
    public int Range { get; private set; }

    /// <summary>obj+0xDE: prop steering search mode (8002C584.c:377, 8002D1A0.c:203).</summary>
    public int Mode { get; private set; }

    /// <summary>obj+0xDC: prop steering search class value (8002C584.c:378, 8002D1A0.c:206).</summary>
    public int Kind { get; private set; }

    /// <summary>obj+0xF0: 1500-tick search timer or spin x-angle (8002C584.c:375, 382).</summary>
    public int Timer { get; private set; }

    /// <summary>obj+0xE0: entity found by the prop's own search (8002CC30.c:195).</summary>
    public EnemyEntity? Found { get; private set; }

    /// <summary>obj+0xE4: cached entity id of <see cref="Found"/> (8002CC30.c:197).</summary>
    public int FoundId { get; private set; }

    /// <summary>obj+0xF2: live yaw stepped toward the desired aim each tick (8002C584.c:369, 8002CC30.c:271).</summary>
    public int Yaw { get; private set; }

    /// <summary>obj+0xF4: live pitch stepped toward the desired aim each tick (8002C584.c:367, 8002CC30.c:284).</summary>
    public int Pitch { get; private set; }

    /// <summary>obj+0xA0: the 0x28-byte attack scheduler slot initialized from tACT +0x24 (8002C584.c:393 -> 80060668.c:77-107).</summary>
    public AttackSlot Slot { get; } = new();

    /// <summary>obj+0x28: the outpost's own Cobj model, or null when not bound.</summary>
    public Model? Model { get; private set; }

    /// <summary>entity+0x120 / obj+0xC8: optional animation track when the model carries clips (8002C584.c:394-396).</summary>
    public UnitAnimation? Animation { get; private set; }

    /// <summary>obj+0x2C matrix and +0x50 position: the outpost's live world pose (8002C584.c:364, 385-386).</summary>
    public Gte.Mat Pose { get; private set; }

    /// <summary>obj+0x5C: transformed current frame vertex under <see cref="Pose"/> (8002C584.c:397-398, 8002CC30.c:288).</summary>
    public (int X, int Y, int Z) ReferenceVertex { get; private set; }

    /// <summary>Number of message-6 ticks delivered to this outpost.</summary>
    public int Message6Count { get; private set; }

    /// <summary>True once <see cref="ArmAttack"/> has bound the attack world and slot.</summary>
    public bool IsAttackArmed => _attackWorld is not null;

    internal EnemyEntity? AttackOwner => _attackOwner;

    private readonly AttackDescriptorConfig? _attackDescriptor;
    private EnemyWorld? _attackWorld;
    private EnemyEntity? _attackOwner;

    /// <summary>obj+0x92 / +0x93.</summary>
    public int Value92 { get => Uv92; private set => Uv92 = (byte)value; }
    public int Value93 { get => Uv93; private set => Uv93 = (byte)value; }

    /// <summary>The two models of the record: the outpost itself (aRSL Cobj 0) and its child (aRSL Cobj 1).</summary>
    public int ModelId { get; }
    public int ChildModelId { get; }

    /// <summary>
    /// The linked child entity (<c>obj-&gt;unk104</c>) spawned from <see cref="ChildModelId"/>
    /// (8002C584.c:297-300), or null when <see cref="ChildModelId"/> is 0. Retail leaves
    /// <c>obj-&gt;unk100</c> null for type 0x24 (8002C584.c:303,323).
    /// </summary>
    public ObjectiveChildPart? ChildPart { get; }

    /// <summary>
    /// Script word 2 of the request (obj+0x9C), an RPNS offset; the same slot
    /// <see cref="LiveEntity.FrameScript"/> models on every entity.
    /// </summary>
    public int Script => FrameScript;

    /// <summary>
    /// tACT +0x38: obj+0xEC and obj+0xF2, the authored heading. gInitObjectFromDef builds the outpost
    /// matrix from it (8002C584.c:364-369), so the spawn yaw already equals the heading and the
    /// message-6 steering has nothing to turn to.
    /// </summary>
    public int Heading { get; }

    /// <summary>
    /// tACT +0x46: the yaw angle of the type-11 child part's basis (8002DC94.c:139-148,170-180). The
    /// child part is spawned with the outpost's own state block, so it takes the alternate mode-0x24
    /// field set - +0x44 the slope flag, +0x3A the lift, +0x46 this angle.
    /// </summary>
    public int ChildAngle { get; }

    /// <summary>The ObjectiveField that books this outpost's captures and message 5, or null.</summary>
    public ObjectiveField? Field { get; internal set; }

    /// <summary>True once the retirement sweep unlinked the outpost (8004D598.c:66).</summary>
    public bool Freed { get; private set; }

    /// <param name="health">obj+0x1C and +0x1E of the outpost and its child part (8002A5F4.c:130,134).</param>
    /// <param name="childFlags">The child part's +0x24 (see <see cref="FromRecord"/>).</param>
    /// <param name="heading">tACT +0x38, the outpost's heading and spawn yaw (8002C584.c:364-369).</param>
    /// <param name="childAngle">tACT +0x46, the child part's yaw (8002DC94.c:139-148,170-180).</param>
    public CaptureObjective(int id, int x, int y, int z, int teamA, int teamB, int markA, int markB,
        int stepA, int stepB, int reachWord, int team = 0, int mark = 0, int value92 = 0, int value93 = 0,
        uint flags = 1, int modelId = 0, int childModelId = 0, int script = 0, short health = 0,
        uint childFlags = ObjectiveChildPart.InitialFlags, int heading = 0, int childAngle = 0)
        : this(id, x, y, z, teamA, teamB, markA, markB, stepA, stepB, reachWord, team, mark, value92, value93,
            flags, modelId, childModelId, script, health, childFlags, heading, childAngle, group: 0,
            propFlags: 0, speed: 0, range: 0, mode: 0, kind: 0, timer: 0, attackDescriptor: null)
    {
    }

    private CaptureObjective(int id, int x, int y, int z, int teamA, int teamB, int markA, int markB,
        int stepA, int stepB, int reachWord, int team, int mark, int value92, int value93,
        uint flags, int modelId, int childModelId, int script, short health,
        uint childFlags, int heading, int childAngle, int group,
        int propFlags, int speed, int range, int mode, int kind, int timer, AttackDescriptorConfig? attackDescriptor)
    {
        Id = id; X = x; Y = y; Z = z;
        TeamA = teamA; TeamB = teamB; MarkA = markA; MarkB = markB; StepA = stepA; StepB = stepB;
        ReachWord = reachWord; Team = team; Mark = mark; Value92 = value92; Value93 = value93;
        Flags = flags; ModelId = modelId; ChildModelId = childModelId; FrameScript = script;
        Heading = heading; ChildAngle = childAngle;
        Group17 = unchecked((byte)group);
        PropFlags = propFlags;
        Speed = speed;
        Range = range;
        Mode = mode;
        Kind = kind;
        Timer = timer;
        Yaw = heading;
        Pitch = 0;
        Pose = ScriptRender.Rotation(heading, 0, 0) with { Tx = x, Ty = y, Tz = z };
        _attackDescriptor = attackDescriptor;
        Health = health; MaxHealth = health;
        if (childModelId != 0)
            ChildPart = new ObjectiveChildPart(childModelId, team, value92, value93, childFlags)
            {
                Parent = this, Health = health, MaxHealth = health,
                // The part is created from the outpost's own state block (gInitObjectFromDef.c:285).
                Group17 = unchecked((byte)group),
            };
    }

    /// <inheritdoc/>
    public override int RecordId => Id;

    /// <inheritdoc/>
    public override int DispatchType => EntityType;

    /// <inheritdoc/>
    public override (int X, int Z) GroundPosition => (X, Z);

    /// <summary>obj+0x50: the child part's vertex the init moves the outpost onto (gInitObjectFromDef.c:385-386).</summary>
    public override int Word50 => Pose.Tx;

    /// <inheritdoc/>
    public override int Word54 => Pose.Ty;

    /// <inheritdoc/>
    public override int Word58 => Pose.Tz;

    /// <summary>
    /// obj+0x5C: <see cref="ReferenceVertex"/> once the model is bound (gInitObjectFromDef.c:397-398);
    /// <see cref="LiveEntity.Coord"/> keeps the capture position.
    /// </summary>
    public override CollisionCoord QueryCoord => Model is { } model
        ? CollisionCoord.FromFrameBounds(ReferenceVertex.X, ReferenceVertex.Y, ReferenceVertex.Z,
            model.FrameBounds, Animation?.Frame ?? 0)
        : base.QueryCoord;

    /// <summary>
    /// The outpost of a type-0x24 record. <paramref name="y"/> replaces the record's y because the
    /// capture point is a model vertex in the world (obj+0x5C), not the source position.
    /// </summary>
    public static CaptureObjective FromRecord(EntityRecord record, int y)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.Type != EntityType) throw new ArgumentException($"type {record.Type} is not an outpost", nameof(record));
        // func_8002A5F4:133-138 copies the flags, drops 0x400000 and promotes 0x80 to 0x01000000.
        uint baseFlags = record.Flags & 0xFFBFFFFFu;
        if ((baseFlags & IgnoreHitsFlag) != 0) baseFlags |= RetiredFlag;
        // The child part runs the same base init, then gInitType11Entity's mode-0x24 branch
        // (8002DC94.c:141: flags = (flags | 0x11) & 0xFFEFDEF7) and 8002C584.c:299-300.
        uint childFlags = ((baseFlags | 0x11) & 0xFFEFDEF7u) | ObjectiveChildPart.InitialFlags;
        int slot = record.U8(0x20);
        int stateFlags = record.U8(0x40);
        int heading = unchecked((short)record.U16(0x38));
        // gInitObjectFromDef (8002C584.c:357-405): prop flags, steering/spin state and attack descriptor.
        int propFlags = 0, speed = 0, mode = 0, kind = 0, range = 0, timer = 0;
        if ((stateFlags & 1) != 0) propFlags = 0x10;                                   // :358-360 fixed target +0xB8
        if ((stateFlags & 2) != 0) propFlags |= 8;                                      // :361-363 pitch aim
        if ((stateFlags & 4) != 0 || (stateFlags & 1) != 0)                             // :371-379 steering
        {
            speed = (unchecked((short)record.U16(0x3C)) * 16 / 218) >> 4;
            range = record.U16(0x3E);
            propFlags |= 1;
            mode = record.U8(0x35);
            kind = unchecked((short)record.U16(0x36));
        }
        if ((stateFlags & 8) != 0)                                                      // :380-384 spin
        {
            speed = (unchecked((short)record.U16(0x3C)) * 16 / 300) >> 4;
            timer = heading;
            propFlags |= 2;
        }
        if ((stateFlags & 0x10) != 0) propFlags |= 0x20;                                // :399-402 ground object
        if ((stateFlags & 0x20) != 0) propFlags |= 0x40;                                // :403-405 heading +-0x300
        AttackDescriptorConfig? descriptor = record.Source.Length >= 0x34
            ? LinkedTurretPlacement.ReadDescriptor(record)                              // :393
            : null;
        var objective = new CaptureObjective(record.Id, record.X, y, record.Z,
            teamA: record.U8(0x48), teamB: record.U8(0x49), markA: record.U8(0x4A), markB: record.U8(0x4B),
            stepA: record.U8(0x4C), stepB: record.U8(0x4D), reachWord: record.U16(0x4E),
            team: record.Team, mark: record.U8(0x1E), value92: record.U8(0x22), value93: record.U8(0x23),
            // func_8002C584:301 adds 0x800000 and :335 sets bit 0.
            flags: baseFlags | PairGateFlag | 1, modelId: record.Model(0), childModelId: record.Model(1),
            script: record.Scripts[2], health: unchecked((short)record.Health), childFlags: childFlags,
            // 8002C584.c:364-369: gBuildRotationMatrix(st+0x38) into obj+0x2C, and the same word into
            // obj+0xEC/+0xF2. The child part takes st+0x46 as its own angle (8002DC94.c:139-148).
            heading: heading, childAngle: unchecked((short)record.U16(0x46)),
            group: record.U8(0x1D), propFlags: propFlags, speed: speed, range: range,
            mode: mode, kind: kind, timer: timer, attackDescriptor: descriptor)
        {
            // 8002C584.c:276-278: state +0x40 bit 0x80 clears the outpost's slot before the base init.
            SlotIndex = (byte)((stateFlags & 0x80) != 0 ? 0 : slot),
            // 8002A5F4.c:122-126: min(source +0x1F, 15); :131 source +0x1A; :108-109 header words 9/10.
            Flags19 = (byte)Math.Min(record.U8(0x1F), 15),
            Word1A = unchecked((short)record.U16(0x1A)),
            DamageScript = record.Scripts[0],
            RetireScript = record.Scripts[1],
        };
        if (objective.ChildPart is { } child)
        {
            // 8002C584.c:288-292: the part keeps the slot unless state +0x40 bit 0x40 is set. Its spawn
            // definition carries no script block (+0x0C is 0, 8002C584.c:284), so +0x94/+0x98 stay 0.
            child.SlotIndex = (byte)((stateFlags & 0x40) != 0 ? 0 : slot);
            child.Flags19 = objective.Flags19;
            child.Word1A = objective.Word1A;
        }
        return objective;
    }

    /// <summary>
    /// The two spawn poses of the pair, as gInitObjectFromDef and gInitType11Entity build them:
    /// </summary>
    /// <remarks>
    /// <para>
    /// The child part (obj+0x104, the type-11 entity of <see cref="ChildModelId"/>) is placed at its
    /// source position with the yaw-only basis of tACT +0x46 (8002DC94.c:139-148,170-180, the
    /// <c>flag &amp; 1 == 0</c> branch; no shipped record sets the slope bit). <paramref name="childModel"/>
    /// supplies its part-0 vertex: gTransformPartVertex (func_80017668) reads part 0 from the low byte
    /// of 4DGI word 9 and transforms it with the child's own matrix.
    /// </para>
    /// <para>
    /// The outpost itself is then moved onto that vertex under the child pose
    /// (8002C584.c:385-386, <c>obj+0x50</c>) and keeps the heading matrix of tACT +0x38
    /// (:364-369), which is also its spawn yaw (<c>obj+0xF2</c>): CONFT's type-0x24 pair is the
    /// outpost platform on top of the shaft the child part draws. A missing or unplaceable child
    /// model leaves the outpost at its own position, the only case where the two origins coincide.
    /// </para>
    /// </remarks>
    public (Gte.Mat ChildPose, Gte.Mat ParentPose) SpawnPoses(Model? childModel)
    {
        var childPose = ScriptRender.Rotation(ChildAngle, 0, 0) with { Tx = X, Ty = Y, Tz = Z };
        if (childModel is not null && childModel.Header.Length > 9
            && childModel.Vertices.TryGetValue(1, out var vertices)
            && (byte)childModel.Header[9] < vertices.Count)
        {
            var part0 = vertices[(byte)childModel.Header[9]];
            var (px, py, pz) = Gte.TransformWorld(Gte.Load(childPose), part0.X, part0.Y, part0.Z);
            return (childPose, ScriptRender.Rotation(Yaw, Pitch, 0) with { Tx = px, Ty = py, Tz = pz });
        }
        return (childPose, ScriptRender.Rotation(Yaw, Pitch, 0) with { Tx = X, Ty = Y, Tz = Z });
    }

    /// <summary>
    /// Completes the <c>gInitObjectFromDef</c> (<c>8002C584.c:385-398</c>) attack slot install and
    /// model/pose binding once the mission's <see cref="EnemyWorld"/> and models are available:
    /// installs <see cref="Slot"/> at <c>obj+0xA0</c> via <c>func_80060668</c> (<c>:393</c>), places
    /// <see cref="Pose"/> on the child's part-0 vertex (<c>:385-386</c>), transforms frame 0 into
    /// <see cref="ReferenceVertex"/> (<c>:397-398</c>), and creates the <see cref="EnemyEntity"/> block
    /// in <paramref name="attackWorld"/>.
    /// </summary>
    public void ArmAttack(EnemyWorld attackWorld, Model? model = null, Model? childModel = null,
        UnitAnimation? animation = null, AttackDescriptorConfig? attackDescriptor = null)
    {
        ArgumentNullException.ThrowIfNull(attackWorld);
        Model = model;
        Animation = animation;
        (_, Pose) = SpawnPoses(childModel);
        var (frameX, frameY, frameZ) = LinkedPropPlacement.FrameVertex(Model, Animation?.Frame ?? 0);
        ReferenceVertex = Gte.TransformWorld(Gte.Load(Pose), frameX, frameY, frameZ);

        var descriptor = attackDescriptor ?? _attackDescriptor;
        if (descriptor is not null)
        {
            EnemyAttackScheduler.InitSlot(Slot, descriptor, attackWorld.Table); // 8002C584.c:393 -> 80060668.c
            if (CaptureMode != 0)
            {
                // Preserve a pre-arm capture's obj+0xA6 / +0xA8 filter writes (8002D1A0.c:202-206).
                Slot.TargetClass06 = 4;
                Slot.Value08 = unchecked((ushort)OpposingTeam);
            }
        }
        _attackWorld = attackWorld;
        if (Slot.Definition is not null && _attackOwner is null)
            _attackOwner = LinkedPropPlacement.CreateAttackOwner(attackWorld, DispatchType, Team, Id);
        SyncAttackOwner();
    }

    private void SyncAttackOwner()
    {
        if (_attackOwner is null) return;
        if (CommandQueue is { } commands)
            _attackOwner.BindCommandQueue(commands);
        _attackOwner.PositionX = Pose.Tx;
        _attackOwner.PositionY = Pose.Ty;
        _attackOwner.PositionZ = Pose.Tz;
        _attackOwner.Vec5CX = ReferenceVertex.X;
        _attackOwner.Vec5CY = ReferenceVertex.Y;
        _attackOwner.Vec5CZ = ReferenceVertex.Z;
        _attackOwner.FacingX = Pose.W[6];
        _attackOwner.FacingY = Pose.W[7];
        _attackOwner.FacingZ = Pose.W[8];
        _attackOwner.HeadingX = Pose.W[6];
        _attackOwner.HeadingY = Pose.W[7];
        _attackOwner.HeadingZ = Pose.W[8];
        _attackOwner.Type18 = unchecked((byte)Team);
        _attackOwner.Team14 = unchecked((ushort)Team);
        _attackOwner.FlagWord24 = Flags;
        _attackOwner.State1C = (Flags & RetiredFlag) != 0 ? unchecked((short)-1) : (short)0;
        _attackOwner.Radius68 = Model is { } model
            ? CollisionCoord.FromFrameBounds(0, 0, 0, model.FrameBounds).Radius
            : 0;
    }

    /// <summary>
    /// The octagonal distance of func_8002D1A0:144-156 (and again :167-178): the larger and smaller
    /// magnitude, a 105/128 blend when the smaller exceeds half the larger, then
    /// <c>big + (small &gt;&gt; 2) - (small &gt;&gt; 6)</c>.
    /// </summary>
    public static int OctagonalDistance(int a, int b)
    {
        int big = Math.Abs(a), small = Math.Abs(b);
        if (big < small) (big, small) = (small, big);
        if ((big >> 1) < small)
        {
            int sum = big + small;
            sum = (sum << 6) + (sum << 3) + (sum << 1) + big + (small << 5);
            small = big - small;
            big = sum >> 7;
        }
        return big + (small >> 2) - (small >> 6);
    }

    /// <summary>The capture limit of func_8002D1A0:157: (obj+0xFC &lt;&lt; 4) + candidate radius + 0x4000.</summary>
    public int Limit(int radius) => (ReachWord << 4) + radius + BaseReach;

    /// <summary>
    /// gTryCaptureObjective (8002D1A0.c:137-212). Returns the capture mode (1 or 2) when
    /// <paramref name="other"/> takes the outpost, otherwise 0. Scoring is left to
    /// <see cref="MatchScore.RecordCapture"/> (8002D1A0.c:213-237) and the post-capture script
    /// hook to <see cref="ObjectiveField.OnPostCaptureScript"/> (8002D1A0.c:238-239).
    /// </summary>
    public int TryCapture(CaptureCandidate other) => TryCapture(other, out _);

    /// <summary>
    /// gTryCaptureObjective (8002D1A0.c:137-212), also returning the resolved claimant in
    /// <paramref name="claimant"/> (the dereferenced <see cref="CaptureCandidate.Carried"/> entity
    /// for type 0x12, or <paramref name="other"/> itself) so scoring and the post-capture script
    /// use the same entity retail does (8002D1A0.c:141-144, 197, 222, 239).
    /// </summary>
    public int TryCapture(CaptureCandidate other, out CaptureCandidate? claimant)
    {
        ArgumentNullException.ThrowIfNull(other);
        claimant = null;
        if (CaptureMode != 0) return 0;                                          // 8002D1A0.c:137
        if (other.Team != TeamA && other.Team != TeamB) return 0;                // 8002D1A0.c:138
        if (other.Type == 1 || other.Type == CaptureCandidate.CarrierType)       // 8002D1A0.c:140
        {
            if (other.Type == CaptureCandidate.CarrierType)                      // 8002D1A0.c:141
            {
                if (other.Carried is null) return 0;                             // 8002D1A0.c:142-143
                other = other.Carried;                                           // 8002D1A0.c:142
            }
            if (other.Busy) return 0;                                            // 8002D1A0.c:147
        }
        else if (other.Type != 5 && other.Type != 0x25) return 0;                // 8002D1A0.c:150-152

        int limit = Limit(other.Radius);                                         // 8002D1A0.c:169
        int flat = OctagonalDistance(Z - other.Z, X - other.X);                  // 8002D1A0.c:156-168
        if (flat - limit >= 0) return 0;                                         // 8002D1A0.c:170
        // 8002D1A0.c:172-195: a strategic drone (0x25) is tested on the ground plane only.
        int dist = other.Type == 0x25 ? flat : OctagonalDistance(flat, Y - other.Y);
        if (dist - limit >= 0) return 0;                                         // 8002D1A0.c:195

        int mode = other.Team == TeamA ? 1 : 2;                                  // 8002D1A0.c:197-198
        CaptureMode = mode;                                                      // 8002D1A0.c:199
        Team = other.Team;                                                       // 8002D1A0.c:200
        StateA6 = 4;                                                             // 8002D1A0.c:202
        StateDE = 4;                                                             // 8002D1A0.c:203
        OpposingTeam = mode == 1 ? TeamB : TeamA;                                // 8002D1A0.c:204-206
        // 8002D1A0.c:202-206 (asm 0x8002D40C..0x8002D440): self+0xA6/+0xA8 are slot+0x06/+0x08
        // inside the obj+0xA0 AttackSlot, and self+0xDE/+0xDC are the prop's own mode/kind.
        Slot.TargetClass06 = 4;                                                  // 8002D1A0.c:202
        Slot.Value08 = unchecked((ushort)OpposingTeam);                          // 8002D1A0.c:204-206
        Mode = 4;                                                                // 8002D1A0.c:203
        Kind = OpposingTeam;                                                     // 8002D1A0.c:206
        Mark = mode == 1 ? MarkA : MarkB;                                        // 8002D1A0.c:207
        Value92 = (byte)(Value92 + StepA * mode);                                // 8002D1A0.c:208
        Value93 = (byte)(Value93 + StepB * mode);                                // 8002D1A0.c:210
        Flags &= ~1u;                                                            // 8002D1A0.c:212
        if (ChildPart is not null)
        {
            // 8002D1A0.c:201, 209, 211: mirror team and counters onto obj-&gt;unk104.
            ChildPart.Team = other.Team;
            ChildPart.Value92 = Value92;
            ChildPart.Value93 = Value93;
        }
        SyncAttackOwner();
        claimant = other;
        return mode;
    }

    /// <summary>
    /// Mirrors bit 0x2000000 of <paramref name="parentFlags"/> and <paramref name="health"/>
    /// (<c>obj-&gt;unk1C</c>) onto <see cref="ChildPart"/>, as <c>gHandleLinkedPropEntity</c>
    /// messages 9, 11 and 14 do on <c>obj-&gt;unk104</c> (8002D664.c:150-170).
    /// </summary>
    public void SyncChildOnDamageMessage(int health, uint parentFlags)
    {
        if (ChildPart is null) return;
        if ((parentFlags & DamageSyncFlag) != 0) ChildPart.Flags |= DamageSyncFlag;
        else ChildPart.Flags &= ~DamageSyncFlag;
        // The halfword store of :160; 8004CE04.c:11,59 reads it back as s16.
        ChildPart.Health = unchecked((short)health);
    }

    /// <summary>
    /// Sets bit 8 on <see cref="ChildPart"/> (<c>obj-&gt;unk104-&gt;flags |= 8</c>), as
    /// <c>gHandleLinkedPropEntity</c> message 4 does on retire (8002D664.c:171-178).
    /// </summary>
    public void RetireChildren()
    {
        if (ChildPart is null) return;
        ChildPart.Flags |= ChildRetireFlag;
    }

    /// <summary>True when a capture would run the obj+0x9C script (8002D1A0.c:238).</summary>
    public bool RunsScriptOnCapture => Script != 0 && (Flags & ScriptFlag) != 0;

    /// <summary>
    /// gHandleLinkedPropEntity (8002D664.c:122-230) for a type-0x24 outpost:
    /// <list type="bullet">
    /// <item>10: a <see cref="CaptureCandidate"/> is offered to gTryCaptureObjective through
    /// <see cref="Field"/> (:141-144); any other payload is an entity type that 8002D1A0.c:140-152
    /// rejects without side effects. Returns the identity answer of :145-149.</item>
    /// <item>9/11/14: the base handler applies the hit, then the child part mirrors bit 0x2000000 and
    /// the health (:150-170).</item>
    /// <item>4: bit 8 on the child part (:171-178), then the base retire.</item>
    /// <item>5: the scoring of :179-225 through <see cref="MatchScore.RecordOutpostMessage5"/>, then the
    /// base handler. The ground-key removal of :180-182 has no counterpart: the port registers no
    /// ground keys.</item>
    /// <item>6: runs <c>gUpdatePropTick</c> (<c>func_8002CC30</c>, 8002D664.c:139-140 ->
    /// 8002CC30.c:162-299): dispatches <c>+0x0C</c> variant commands, checks the <c>+0x28</c> model,
    /// steps the <c>+0xA0</c> attack scheduler (<c>func_80060238</c>), steers/spins and rebuilds
    /// <c>+0x2C</c>/<c>+0x5C</c>, and advances the animation track; returns 0.</item>
    /// </list>
    /// </summary>
    public override int HandleMessage(int message, EntityWorld world, object? data)
    {
        ArgumentNullException.ThrowIfNull(world);
        switch (message)
        {
            case 10:
            {
                if (data is CaptureCandidate candidate) Field?.Offer(this, candidate); // :142-144
                int ret = 0;                                                      // :145
                if (!ReferenceEquals(ChildPart, data)) ret = data is not null ? 1 : 0; // :146-148, unk100 == 0
                return ret;
            }
            case 9:
            case 11:
            case 14:
                BaseHandler(message, this, world, data);                          // :153
                SyncChildOnDamageMessage(Health, Flags);                          // :154-161
                return 0;                                                         // :170
            case 4:
                RetireChildren();                                                 // :172-174
                break;
            case 5:
                if (Field is { } field)                                           // :183-224
                    field.Score.RecordOutpostMessage5(this, SourceUnitWord,
                        key => world.FindUnitById(key)?.RecordId);
                if (_attackOwner is { } owner)
                    owner.Id = 0;
                break;
            case LiveObjectRegistry.MessageFrameTick:
                Message6Count++;
                StepPropTick(data is int dt ? dt : 0);                            // 8002D664.c:139-140 -> 8002CC30.c
                return 0;
        }
        return BaseHandler(message, this, world, data);                           // :205, :229
    }

    /// <summary>
    /// gUpdatePropTick (func_8002CC30, 8002CC30.c:162-299) for a type-0x24 outpost.
    /// </summary>
    private void StepPropTick(int dt)
    {
        if (CommandQueue is { } commands)
        {
            _attackOwner?.BindCommandQueue(commands);
            if (commands[0].Kind != 0)
                DispatchModelVariantCommands(commands);                          // 8002CC30.c:170
        }
        if (Model is null) return;                                               // 8002CC30.c:171
        if (_attackOwner is not null && _attackWorld is not null && Slot.Definition is not null)
        {
            SyncAttackOwner();
            EnemyAttackScheduler.Step(Slot, dt, _attackOwner, null, 1, _attackWorld); // 8002CC30.c:172
        }
        if ((PropFlags & 4) == 0)                                                // 8002CC30.c:173
        {
            if ((PropFlags & 2) != 0)                                            // 8002CC30.c:174-180
            {
                Yaw = (Yaw + dt * Speed) & 0xFFF;                                // 8002CC30.c:175
                MechWalker.RotationMatrix(Timer, 0, Yaw, Pose.W);                // 8002CC30.c:176
                var (frameX, frameY, frameZ) = LinkedPropPlacement.FrameVertex(Model, Animation?.Frame ?? 0);
                ReferenceVertex = Gte.TransformWorld(Gte.Load(Pose), frameX, frameY, frameZ); // 8002CC30.c:177-178
                SyncAttackOwner();
            }
            else if ((PropFlags & 1) != 0)                                       // 8002CC30.c:181
            {
                StepSteering(dt);                                                // 8002CC30.c:182-292
            }
        }
        if (Animation is { IsAnimated: true } anim)                              // 8002CC30.c:293-297
            anim.Advance(dt, 0);
    }

    private void StepSteering(int dt)
    {
        int desiredYaw = Heading, desiredPitch = 0;                              // 8002CC30.c:251-253
        EnemyEntity? aim = null;
        if ((PropFlags & 0x10) != 0)                                             // 8002CC30.c:182-187
        {
            if (Slot.Target18 is { } target && Slot.Target18Value == target.Id)
                aim = target;
        }
        else if (Mode == 0)                                                      // 8002CC30.c:188-192
        {
            desiredYaw = (Yaw + 0x800) & 0xFFF;
        }
        else                                                                     // 8002CC30.c:193-209
        {
            Timer = unchecked((short)(Timer - dt));
            if (Timer <= 0)
            {
                Found = _attackOwner is not null && _attackWorld is not null
                    ? EnemyAttackScheduler.FindTargetEntity(_attackOwner, _attackWorld.Entities.ToArray(),
                        Mode, Kind, 1, Range << 4, unchecked((int)0xFFFF0000), 0, () => (int)_attackWorld.Random())
                    : null;                                                      // 8002CC30.c:195
                Timer = 1500;                                                    // 8002CC30.c:196
                if (Found is not null) FoundId = Found.Id;                       // 8002CC30.c:197
            }
            if (Found is { } found && found.Id == FoundId
                && unchecked(MechMath.VectorLength3D(found.Vec5CX - ReferenceVertex.X,
                    found.Vec5CY - ReferenceVertex.Y, found.Vec5CZ - ReferenceVertex.Z)
                    - (found.Radius68 + (_attackOwner?.Radius68 ?? 0))) < (Range << 4)) // 8002CC30.c:200-208
                aim = found;
        }
        if (aim is not null)                                                     // 8002CC30.c:210-250
        {
            int dx = aim.Vec5CX - ReferenceVertex.X;
            int dy = aim.Vec5CY - ReferenceVertex.Y;
            int dz = aim.Vec5CZ - ReferenceVertex.Z;
            desiredYaw = LobMotion.Atan2(dx, dz) & 0xFFF;                        // 8002CC30.c:210
            desiredPitch = (PropFlags & 8) != 0 ? LinkedTurretPlacement.PitchTowards(dx, dy, dz) : 0; // 8002CC30.c:211-249
        }
        if (Yaw != desiredYaw && (PropFlags & 0x40) != 0)                        // 8002CC30.c:255-262
        {
            int limit = (desiredYaw - Heading) & 0xFFF;
            if (limit > 0x800) limit -= 0x1000;
            if (limit < -0x300) desiredYaw = (Heading - 0x300) & 0xFFF;
            else if (limit > 0x300) desiredYaw = (Heading + 0x300) & 0xFFF;
        }
        if (Yaw != desiredYaw || Pitch != desiredPitch)                          // 8002CC30.c:263-292
        {
            if (Yaw != desiredYaw)
                Yaw = (Yaw + LinkedTurretPlacement.StepAngle(dt, Speed, desiredYaw - Yaw)) & 0xFFF; // 8002CC30.c:264-272
            if (Pitch != desiredPitch)
                Pitch = (Pitch + LinkedTurretPlacement.StepAngle(dt, Speed, desiredPitch - Pitch)) & 0xFFF; // 8002CC30.c:273-285
            ScriptRender.Rotation(Yaw, Pitch, 0).W.CopyTo(Pose.W, 0);            // 8002CC30.c:286
            var (frameX, frameY, frameZ) = LinkedPropPlacement.FrameVertex(Model, Animation?.Frame ?? 0);
            ReferenceVertex = Gte.TransformWorld(Gte.Load(Pose), frameX, frameY, frameZ); // 8002CC30.c:287-288
            SyncAttackOwner();                                                   // 8002CC30.c:289-291
        }
    }

    /// <summary>gDispatchModelVariantCommands (8002CB20, gDispatchModelVariantCommands.c:59-97).</summary>
    private void DispatchModelVariantCommands(EntityCommandQueue commands)
    {
        for (int i = 0; i < EntityCommandQueue.SlotCount;)
        {
            var (op, arg) = commands[i];
            if (op == 0) break;
            switch (op)
            {
                case 0x29:
                case 0x2A:
                case 0x2B:
                case 0x2C:
                    Mode = op - 0x28;
                    Kind = arg;
                    break;
                case 0x2D:
                    if (arg != 0) PropFlags &= ~4;
                    else PropFlags |= 4;
                    break;
                case 0x2E:
                    break;
                default:
                    i++;
                    continue;
            }
            commands.RemoveAt(i);
        }
    }

    /// <summary>Drops the freed outpost from <see cref="Field"/>: retail frees the block (8004D598.c:66).</summary>
    protected internal override void OnFreed()
    {
        Freed = true;
        Field?.Remove(this);
    }
}

/// <summary>
/// The capture counters of the match block D_8009FA94: the two score words at +0x64 (the HUD's score,
/// 80047F30.c:214) and the two totals at +0x7C. The mission scripts read the same words as S[25]/S[26]
/// and S[31]/S[32] and spend S[25]/S[26] on units.
/// </summary>
public sealed class MatchScore
{
    /// <summary>+0x64[2]: indexed by the player block's +0xC1 (the player index).</summary>
    public int[] Score { get; } = new int[2];

    /// <summary>+0x7C[2].</summary>
    public int[] Total { get; } = new int[2];

    /// <summary>Per player index: captures (player block +0x12, func_8002D1A0:219).</summary>
    public int[] Captures { get; } = new int[2];

    /// <summary>Message-5 counter at player block +0x10 (u16), by player slot (8002D664.c:25-29,195,220).</summary>
    public int[] OutpostCaptures { get; } = new int[2];

    /// <summary>Message-5 count at state+0x134-&gt;unk38 (u16; 8002D664.c:39-52,216-218).</summary>
    public int OutpostStateCount { get; private set; }

    /// <summary>Team of the player in slot 0 / 1 of D_8009FA58, or -1 for an empty slot.</summary>
    public int[] PlayerTeams { get; }

    /// <summary>
    /// Message-5 score index (0 or 1 at player block +0xC1) by player slot; null means no +0xAC block
    /// (8002D664.c:213-215). <see cref="PlayerTeams"/> still marks absent player entities.
    /// </summary>
    public int?[] PlayerScoreIndices { get; } = { 0, 1 };

    /// <summary>gPlayerCount (D_8009FA0C): explicit player count tested by func_8002D1A0:204.</summary>
    public int PlayerCount { get; }

    /// <summary>
    /// Team of gSinglePlayerEntity (D_8009F9EC), or -1 when none is active. In a one-player Precinct
    /// Assault match that entity is the strategic drone itself, set by func_800331CC:243 with the
    /// drone's team in obj+0x18 - not the human player of D_8009FA58[0].
    /// </summary>
    public int SinglePlayerTeam { get; private set; }

    /// <summary>gSinglePlayerEntity-&gt;unk14 (entity id), or -1 when unknown/inactive (8002D1A0.c:210).</summary>
    public int SinglePlayerEntityId { get; private set; }

    /// <summary>
    /// gInitStrategicDrone.c:243 (<c>gSinglePlayerEntity = obj</c>): the drone the load walk actually
    /// spawned publishes its team and id. The scene builds the score before the walk; the round word
    /// decides which ladder record the walk builds, so the walk re-publishes the spawned record here.
    /// </summary>
    public void PublishSinglePlayerEntity(int team, int entityId)
    {
        SinglePlayerTeam = team;
        SinglePlayerEntityId = entityId;
    }

    /// <summary>func_8002D1A0:208, e-&gt;unk134-&gt;unk3A of the single-player branch: captures by it.</summary>
    public int SinglePlayerCaptures { get; private set; }

    /// <summary>
    /// Callback for 8002D1A0.c:221 (<c>e-&gt;unk134-&gt;unk18 = 0</c>): resets the strategic drone's
    /// strategy timer (<see cref="StrategicDroneTick.AiState.TickTimer"/>). Outpost message 5 also
    /// uses this reset in its 1P branch (8002D664.c:196).
    /// </summary>
    public Action? OnSinglePlayerCapture { get; set; }

    /// <summary>
    /// Callback for 8002D1A0.c:222 (<c>m-&gt;unkE0 = 6</c>): fired when the capturer's masked id
    /// (<c>other-&gt;unk14 &amp; 0x3FFF</c>) matches <see cref="SinglePlayerEntityId"/>.
    /// Also used for message-5 modes 7 and 8 (8002D664.c:199-202,216-218).
    /// </summary>
    public Action<int>? OnSessionE0Changed { get; set; }

    public MatchScore(int player0Team, int player1Team = -1, int singlePlayerTeam = -1,
        int singlePlayerEntityId = -1, int? playerCount = null)
    {
        PlayerTeams = new[] { player0Team, player1Team };
        PlayerCount = playerCount ?? (player1Team >= 0 ? 2 : 1);
        SinglePlayerTeam = singlePlayerTeam;
        SinglePlayerEntityId = singlePlayerEntityId;
    }

    /// <summary>
    /// func_8002D1A0:201-224. In a one-player match (gPlayerCount == 1) with an active
    /// gSinglePlayerEntity, captures by that entity's team take the :204-210 branch: the
    /// second score/total word (+0x64[1] / +0x7C[1]) and e-&gt;unk134-&gt;unk3A increment, e-&gt;unk134-&gt;unk18
    /// is cleared to 0, m-&gt;unkE0 is set to 6 when <c>(capturerId &amp; 0x3FFF) == SinglePlayerEntityId</c>,
    /// and the player loop :211-224 does not run. Otherwise the loop credits every player in
    /// D_8009FA58 whose team matches, on +0x64 at its own slot index.
    /// </summary>
    public void RecordCapture(int team, int capturerId = -1)
    {
        if (PlayerCount == 1 && SinglePlayerTeam >= 0 && SinglePlayerTeam == team)
        {
            Score[1]++;
            Total[1]++;
            SinglePlayerCaptures++;                                   // e->unk134->unk3A++
            OnSinglePlayerCapture?.Invoke();                          // e->unk134->unk18 = 0
            if (capturerId >= 0 && SinglePlayerEntityId >= 0
                && (capturerId & 0x3FFF) == SinglePlayerEntityId)
                OnSessionE0Changed?.Invoke(6);                        // m->unkE0 = 6
            return;
        }
        for (int i = 0; i < 2; i++)
        {
            if (PlayerTeams[i] < 0 || PlayerTeams[i] != team) continue;
            if (PlayerScoreIndices[i] is not int index) continue;
            Score[index]++;                                           // 8002D1A0.c:229: m->unk64[(*p)->unkAC->unkC1]++
            Total[index]++;                                           // 8002D1A0.c:230: m->unk7C[(*p)->unkAC->unkC1]++
            Captures[i]++;                                            // 8002D1A0.c:231: (*p)->unkAC->unk12++
        }
    }

    /// <summary>
    /// Scores a type-0x24 outpost's message 5 (8002D664.c:183-223), separately from the claiming
    /// side in <see cref="RecordCapture"/> (8002D1A0.c:213-237).
    /// </summary>
    /// <remarks>
    /// Message 5 is the teardown call of gSweepRetiredEntities (8004D598.c:54) for an entity whose id
    /// was cleared. A scoring outpost gets there by damage: health below 0 writes +0x8C
    /// (8002AA1C.c:114-121), the frame sweep sends message 4 (8004CE04.c:59-60), and the base retire
    /// clears the id (8002AD58.c:89, 8004D958.c:59). The level-reset teardown sets 0x4000000 first
    /// (8004CCDC.c:53), so it never scores. The port runs that chain in <see cref="EntityWorld"/>:
    /// <see cref="CaptureObjective.HandleMessage"/> message 5 calls this method from
    /// <see cref="EntityWorld.SweepRetired"/>. Verified against unchanged C by
    /// tests/golden/outpost-message5.vectors.
    /// </remarks>
    /// <param name="objective">The type-0x24 outpost receiving the message.</param>
    /// <param name="sourceUnitWord">
    /// The outpost's raw +0x8C word (8002D664.c:197), written by damage handling (8002AA1C.c:114-121).
    /// </param>
    /// <param name="findUnitEntityId">
    /// Resolves the masked +0x8C lookup key to the active unit's +0x14 id, or null if not found
    /// (8004D664.c:36-45; 8002D664.c:197-199).
    /// </param>
    public void RecordOutpostMessage5(CaptureObjective objective, uint sourceUnitWord, Func<int, int?> findUnitEntityId)
    {
        ArgumentNullException.ThrowIfNull(objective);
        if (objective.CaptureMode == 0 || (objective.Flags & 0x4000000u) != 0) return; // 8002D664.c:183

        int kind = objective.CaptureMode == 1 ? objective.TeamB : objective.TeamA; // 8002D664.c:184
        bool hasState = SinglePlayerTeam >= 0;                                    // 8002D664.c:189,209
        if (PlayerCount == 1 && hasState && SinglePlayerTeam == kind)             // 8002D664.c:185-191
        {
            Score[1]++;                                                          // 8002D664.c:192
            Total[1]++;                                                          // 8002D664.c:193
            OutpostCaptures[0] = unchecked((ushort)(OutpostCaptures[0] + 1));       // 8002D664.c:195
            OnSinglePlayerCapture?.Invoke();                                      // 8002D664.c:196
            if (findUnitEntityId((int)(sourceUnitWord & 0x3FFFFFFFu)) is int foundId
                && (foundId & 0x3FFF) == SinglePlayerEntityId)                     // 8002D664.c:197-199
                OnSessionE0Changed?.Invoke(7);                                    // 8002D664.c:202
            return;                                                              // 8002D664.c:205
        }

        // 8002D664.c:208-223: a missing or nonmatching 1P state falls through to both player slots.
        for (int i = 0; i < 2; i++)
        {
            if (PlayerTeams[i] < 0 || PlayerScoreIndices[i] is not int index
                || PlayerTeams[i] != kind) continue;                             // 8002D664.c:213

            Score[index]++;                                                      // 8002D664.c:214
            Total[index]++;                                                      // 8002D664.c:215
            if (hasState)                                                        // 8002D664.c:216
            {
                OutpostStateCount = unchecked((ushort)(OutpostStateCount + 1));   // 8002D664.c:217
                OnSessionE0Changed?.Invoke(8);                                    // 8002D664.c:218
            }
            else
            {
                int otherSlot = i ^ 1;                                           // 8002D664.c:220
                // 8002D664.c:220 is `players[i ^ 1]->unkAC->unk10++` with no null test. Retail only
                // reaches it with an empty slot in a one-player match without gSinglePlayerEntity
                // (published by 800331CC.c:243, cleared only by 800247A8.c:64; slots are filled by
                // 800579D4.c:189 and cleared only by 8004CCDC.c:59-60 after its sweep). The PS1 has no
                // MMU, so that load reads the word at address 0xAC and bumps a u16 16 bytes past
                // whatever it holds - unmodellable, so the port keeps the score of :214-215 and drops
                // only this counter. The golden vectors leave this row out for the same reason.
                if (PlayerTeams[otherSlot] >= 0 && PlayerScoreIndices[otherSlot].HasValue)
                    OutpostCaptures[otherSlot] = unchecked((ushort)(OutpostCaptures[otherSlot] + 1));
            }
        }
    }
}

/// <summary>
/// The outposts of a running mission and the match score they feed.
/// </summary>
public sealed class ObjectiveField
{
    private readonly List<CaptureObjective> _objectives;

    public IReadOnlyList<CaptureObjective> Objectives => _objectives;
    public MatchScore Score { get; }

    /// <summary>
    /// Hook for <c>gInterpretEntityScript(self-&gt;unk9C, 0, other-&gt;unk14 &amp; 0x7FFF)</c>
    /// (8002D1A0.c:238-239), invoked at claim time right after scoring when
    /// <see cref="CaptureObjective.Script"/> is non-zero and
    /// <see cref="CaptureObjective.ScriptFlag"/> (<c>0x100000</c>) is set on
    /// <see cref="CaptureObjective.Flags"/>. The <c>*self-&gt;unk9C != 0</c> first-byte check
    /// requires the RPNS bytecode buffer and is left to the wired handler.
    /// </summary>
    public Action<CaptureObjective, int>? OnPostCaptureScript { get; set; }

    /// <summary>Outposts captured since the last call of <see cref="TakeCaptures"/>, for logs and the viewer.</summary>
    private readonly List<(CaptureObjective Objective, int Mode)> _recent = new();

    public ObjectiveField(IEnumerable<CaptureObjective> objectives, MatchScore score)
    {
        _objectives = objectives.ToList();
        Score = score;
        foreach (var objective in _objectives) objective.Field = this;
    }

    /// <summary>
    /// The outposts of <paramref name="records"/>. <paramref name="groundY"/> supplies the capture
    /// point's height for a record position.
    /// </summary>
    public static ObjectiveField FromRecords(IEnumerable<EntityRecord> records, Func<int, int, int> groundY,
        MatchScore score) =>
        new(records.Where(r => r.Type == CaptureObjective.EntityType)
            .Select(r => CaptureObjective.FromRecord(r, groundY(r.X, r.Z))), score);

    /// <summary>
    /// Offers every open outpost to <paramref name="other"/> (message 10 of func_8002D664) and books each
    /// capture. Returns the number of outposts taken.
    /// </summary>
    public int Touch(CaptureCandidate other)
    {
        int taken = 0;
        // Offer may not change the list, but a snapshot keeps the walk independent of the sweep.
        foreach (var objective in _objectives.ToArray())
            if (Offer(objective, other) != 0) taken++;
        return taken;
    }

    /// <summary>
    /// gTryCaptureObjective (8002D1A0.c:126-240) for one outpost: the claim of
    /// <see cref="CaptureObjective.TryCapture(CaptureCandidate, out CaptureCandidate?)"/>, the scoring of
    /// <see cref="MatchScore.RecordCapture"/> and the post-capture script hook. Returns the mode, or 0.
    /// </summary>
    public int Offer(CaptureObjective objective, CaptureCandidate other)
    {
        ArgumentNullException.ThrowIfNull(objective);
        int mode = objective.TryCapture(other, out var claimant);
        if (mode == 0 || claimant is null) return 0;
        Score.RecordCapture(claimant.Team, claimant.Id);
        // 8002D1A0.c:238-239: runs inside gTryCaptureObjective after scoring (not at msg 5).
        // Guard order: self-&gt;unk9C != 0 &amp;&amp; (*self-&gt;unk9C != 0, left to VM/hook) &amp;&amp; (self-&gt;unk24 &amp; 0x100000).
        if (objective.Script != 0 && (objective.Flags & CaptureObjective.ScriptFlag) != 0)
            OnPostCaptureScript?.Invoke(objective, claimant.Id & 0x7FFF);
        _recent.Add((objective, mode));
        return mode;
    }

    /// <summary>Attaches a spawned outpost to the field for capture and retirement bookkeeping.</summary>
    public void Add(CaptureObjective objective)
    {
        objective.Field = this;
        _objectives.Add(objective);
    }

    /// <summary>Removes an outpost the retirement sweep freed (8004D598.c:66); it is no longer touched or drawn.</summary>
    internal void Remove(CaptureObjective objective) => _objectives.Remove(objective);

    /// <summary>Returns and clears the captures since the previous call.</summary>
    public IReadOnlyList<(CaptureObjective Objective, int Mode)> TakeCaptures()
    {
        var list = _recent.ToList();
        _recent.Clear();
        return list;
    }
}
