using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// One player offered to a type-32 resupply pad as the message-10 contact, i.e. the <c>other</c>
/// argument of gCheckResupplyPadProximity (func_80030498).
/// </summary>
/// <param name="Target">The contacting player entity as gTestEntityFieldMatch reads it (D_8009FA58).</param>
/// <param name="Player">The same player's func_8002FC90 block, the payload target of func_8002FC90:169.</param>
/// <param name="PlayerSlots">Both D_8009FA58 entries the flag-bit-2 filter of 8002F8B8.c:110-126 walks.</param>
public sealed record ResupplyContact(
    PlayerTarget Target,
    PlayerResupplyState Player,
    IReadOnlyList<ICsacNodeId?>? PlayerSlots = null);

/// <summary>
/// The writer one pad hands its payload to: the live <see cref="WeaponPickups"/> evaluator
/// (func_8002FC90) and the frame context its co-op gates read.
/// </summary>
/// <param name="Field">The payload evaluator of the running level.</param>
/// <param name="Context">gPlayerEntities, gPlayerCount / gGameSession-&gt;unk5C and gFrameDelta.</param>
public readonly record struct ResupplyWrite(WeaponPickups Field, ResupplyContext Context);

/// <summary>
/// The companion instance block a paid player entity carries at <c>obj +0xDC</c>: the model instance
/// at <c>+0x28</c>, whose <c>+0x04</c> holds the 3x3 basis func_80057E40:186-190 builds from yaw +
/// yawOffset, pitch and roll and whose <c>+0x28</c> holds the world position func_80057E40:191
/// writes from point 0 of the player's main instance.
/// </summary>
/// <param name="Point">
/// The world point the request's parent block resolves to: the companion instance's basis applied to
/// the definition's effect point plus the instance position (func_8003D0F0 then func_8003D9F8, the
/// rotation and the translation store of gBuildNodePlacement.c:283-290).
/// </param>
/// <param name="Basis">The nine 16.16 words of the instance, the block +0x34 of the anchor node.</param>
public readonly record struct ResupplyCompanion((int X, int Y, int Z) Point, int[] Basis);

/// <summary>
/// Everything the <c>+0xDC</c> spawn cell of gUpdateResupplyEntity.c:175-179 needs from the running
/// level: the paid player's companion instance, the mission's D_800A7040 table and the frame's
/// gGetViewGroundAnchor points.
/// </summary>
/// <param name="Companion">The <c>obj-&gt;unkDC + 0x28</c> instance the request's <c>+0x44</c> word names.</param>
/// <param name="Table">D_800A7040 with its D_800A6578 flag grid (func_800402DC, gSpawnTypeAtOwner.c:79-95).</param>
/// <param name="ViewAnchors">gGetViewGroundAnchor(i) for i &lt; gPlayerCount of this frame.</param>
public sealed record ResupplyCell(
    ResupplyCompanion Companion,
    SpawnTableFactory Table,
    IReadOnlyList<(int X, int Z)> ViewAnchors);

/// <summary>
/// The type-32 resupply pad (actor script <c>gHandleResupplyEntity</c> func_80030960, tick
/// <c>gUpdateResupplyEntity</c> func_800306A0, init <c>gInitTerrainEntity</c> func_800302E8 and
/// pad proximity <c>gCheckResupplyPadProximity</c> func_80030498): the second retail producer of a
/// <c>gApplyPlayerResupply</c> payload besides the type-0x10 pickup.
/// </summary>
/// <remarks>
/// <para>
/// The record supplies everything the payload write needs: <c>tACT + 0x34</c> (+0xB4, the bitmask,
/// raised into the instant path by the <c>| 0x1000000</c> of func_800302E8:139), <c>tACT + 0x3C</c>
/// (+0xC4, the instant amount of func_8002FC90:146-161), <c>tACT + 0x3A</c> (+0xBE, the state-4
/// delay), <c>tACT + 0x2D</c>/<c>+0x2E</c> (+0xBC/+0xBA, the gTestEntityFieldMatch selector and
/// value of message 10) and <c>tACT + 0x32</c> (+0xC6, the state-0 reach). The state machine of
/// func_800306A0 applies the payload on the first tick of state 5 (countdown exactly 0x190), so a
/// player who touches the pad twice - state 0 latching state 1, the clip-1 event moving to state 2,
/// state 2 latching state 5 - receives its bitmask through func_8002FC90 exactly like a pickup.
/// </para>
/// <para>
/// <b>Modelled beside the payload.</b> The second model instance at +0xD4 with its own track at
/// +0x120 (func_800302E8:151-158, gUpdateResupplyEntity.c:194-199), the +0xD8 spin matrix
/// (func_800188D0, :205), both driven from the same states 2 and 5 as the payload, and the
/// <c>+0xDC</c> spawn cell of :173-180, requested on the same payout tick (<see cref="CellSink"/>,
/// <see cref="CellOutcome"/>).
/// </para>
/// <para>
/// <b>Drawn through the Cact pass.</b> Message 3 (gHandleResupplyEntity.c:87-96) submits the
/// obj+0x28 model of the fallback of :100 through <c>gSubmitModelWithUvOffset(object, 1)</c> at the
/// obj+0x2C basis func_800302E8:167 builds, and in states 2 and 5 (:88) also the second instance of
/// obj+0xD4, at the spin matrix of :205 and the frame of :198 (see
/// <see cref="DrawsSecondInstance"/>). The flag word of :91-95 - bit 0x2000000, the darkened part
/// mode of gDrawModelInstanceParts.c:73-81 - is not carried by the port's face walk, which has no
/// colour-mode input (resupply-binding residual).
/// </para>
/// <para>
/// <b>Not stored by the pad.</b> The +0xA0 word of the owner's control block (:174, :187) is
/// read by gUpdateChaseCamera.c:263-264 (<c>info-&gt;lock != 0</c> selects preset 17); the port
/// models that read through <c>LevelScene.ResupplyPresetLock</c>
/// (src/FutureCop.View/LevelScene.cs:4078), which derives the word from the live pad state, so
/// the pad itself never writes it.
/// </para>
/// </remarks>
public sealed class ResupplyActorEntity : LiveEntity, ICsacNodeId
{
    /// <summary>Dispatch type byte <c>gGetEntityHandlerForType</c> maps to func_80030960 (8002AE54.c:90).</summary>
    public const int EntityType = 32;

    /// <summary>Message-1 answer, the entity block size (gHandleResupplyEntity.c:76).</summary>
    public const int EntitySize = 0x134;

    /// <summary><c>flags |= 0x800001</c> of func_800302E8:141 (bit 0x800000 is the pair gate).</summary>
    public const uint InitialFlagMask = 0x800001;

    /// <summary>Countdown value state 2 latches and state 5 applies at (func_80030498:150, func_800306A0:167).</summary>
    public const short LatchedCountdown = 0x190;

    /// <summary>Ticks of the state-4 delay unit (func_800306A0:230, <c>unkBE * 300</c>).</summary>
    public const int DelayTicks = 300;

    /// <summary>Column of the <c>+0xDC</c> spawn cell (gUpdateResupplyEntity.c:178, <c>0xC8</c>).</summary>
    public const byte CellColumn = 0xC8;

    /// <summary>Bank of the <c>+0xDC</c> spawn cell (gUpdateResupplyEntity.c:178, row <c>1</c>).</summary>
    public const int CellBank = 1;

    /// <summary>Payload bit func_800302E8:139 raises so the instant path never touches the null accumulator.</summary>
    public const uint InstantFlag = WeaponPickups.Instant;

    private Func<int>? _nextRandom;
    private bool _animationSeeded;
    private readonly List<SpawnedTableObject> _cellObjects = new();

    private ResupplyActorEntity(EntityRecord record, Model model, Model? secondModel, int y)
    {
        Record = record;
        Model = model;
        SecondModel = secondModel;
        X = record.X;
        Y = y;
        Z = record.Z;
        SeedTeamAndGroup(record);

        // gInitEntityBase (8002A5F4.c:108-138)
        DamageScript = record.Scripts.ElementAtOrDefault(0);
        RetireScript = record.Scripts.ElementAtOrDefault(1);
        FrameScript = record.Scripts.ElementAtOrDefault(2); // gInitEntityBase.c:107-110
        Health = MaxHealth = unchecked((short)record.Health);
        Word1A = unchecked((short)record.U16(0x1A));
        Flags19 = (byte)Math.Max(15, record.U8(0x1F));
        SlotIndex = (byte)record.U8(0x20);
        Flags = (record.Flags & 0xFFBFFFFFu) | InitialFlagMask;
        if ((Flags & IgnoreHitsFlag) != 0) Flags |= RetiredFlag;
        Uv92 = (byte)record.U8(0x22);
        Uv93 = (byte)record.U8(0x23);

        // func_800302E8:131-138 copies the spawn sub-block (tACT + 8, the record's Source); +0xC6 is
        // the s16 of gCheckResupplyPadProximity.c:31, so the u16 record word sign-extends into it.
        LimitC6 = unchecked((short)record.U16(0x2A));
        MatchField = (byte)record.U8(0x25);
        MatchValue = unchecked((short)record.U16(0x26));
        Payload = BinaryPrimitives.ReadUInt32LittleEndian(record.Source.AsSpan(0x2C)) | InstantFlag;
        Delay = unchecked((short)record.U16(0x32));
        Amount = unchecked((short)record.U16(0x34));

        // func_800302E8:144-145 zeroes the machine state and its countdown; +0xC8 starts at 0 (:167).
        State = 0;
        Countdown = 0;
        Spin = 0;
    }

    /// <summary>
    /// Builds the pad of a <c>Cact</c> or <c>Csac</c> type-32 record using the message-2
    /// initializer func_800302E8.
    /// </summary>
    /// <param name="record">The mission record.</param>
    /// <param name="resolveModel">Cobj lookup of the record's aRSL model id.</param>
    /// <param name="querySurfaceHeight">func_80067684: ground height under x/z for a terrain rank.</param>
    /// <param name="nextRandom">The mission generator the clip flags of func_80044B34 consume.</param>
    /// <returns>The pad, or null when the record is not a modelled type-32 Cact or Csac record.</returns>
    public static ResupplyActorEntity? Create(EntityRecord record, Func<int, Model?> resolveModel,
        Func<int, int, int, int> querySurfaceHeight, Func<int> nextRandom)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(resolveModel);
        ArgumentNullException.ThrowIfNull(querySurfaceHeight);
        ArgumentNullException.ThrowIfNull(nextRandom);
        if (record is not { Container: EntityContainer.Cact or EntityContainer.Csac, Type: EntityType, Source.Length: >= 0x36 })
            return null;
        // func_800302E8:145 reads self->model unconditionally (func_80010234 on model +0x34).
        if (resolveModel(record.Model()) is not { } model) return null;

        // func_800302E8:145-161: the sub-block type byte picks the terrain rank, and pos.y becomes
        // the ground height plus the signed lift word << 4.
        int kind = record.U8(0x24);
        int rank = kind == 0 ? -1 : kind == 1 ? -2 : kind - 2;
        int lift = unchecked((short)record.U16(0x28)) << 4;
        int y = unchecked(querySurfaceHeight(record.X, record.Z, rank) + lift);
        // func_800302E8:151-158: data->unk04 is the request's aRSL list (EntityDef +0x04,
        // gLoadActorChunk.c:145-152), so data->unk04->unk18 is the name slot of its third entry and
        // the instance binds that resource when the slot is non-zero. The 128 shipped type-32
        // records all carry three entries - a Cobj, an empty slot and a Cobj - so their instance is
        // the pad's second Cobj; an entry that names no Cobj is no model in the port's registry.
        Model? second = record.Resources.Count > 2 && record.Resources[2].Type == "Cobj"
            ? resolveModel(record.Resources[2].Id)
            : null;
        var pad = new ResupplyActorEntity(record, model, second, y) { _nextRandom = nextRandom };
        // func_800302E8:167: gBuildRotationMatrix(sub->unk30, 0, 0, self->coord) - the sub-block's
        // signed yaw word (tACT + 0x38) is the rotation of the main instance at obj+0x2C.
        MechWalker.RotationMatrix(unchecked((short)record.U16(0x30)), 0, 0, pad.Basis);
        // gInitTerrainEntity.c:178: gTransformPartVertex(&self->model, 0, self->unkFC) stores part 0
        // of the main instance at +0xFC, which is the position word of the second instance's
        // coordinate block (obj+0xD4 + 0x28, gProjectModelInstance.c:9-14). It is written once at
        // spawn, so the second model does not follow the main track.
        pad.SecondPosition = PartZero(model, pad);
        // func_800302E8:125: gSetAnimClipTable(model->unk10, track, 1, 0) - clip 0, forward.
        pad.SeedAnimation();
        return pad;
    }

    /// <summary>
    /// Point 0 of <paramref name="model"/> at the main instance's coordinate block, the
    /// <c>gTransformPartVertex</c> read of gInitTerrainEntity.c:178 (func_80017668 at spawn frame 0):
    /// null when the model carries no part-0 point data. Every shipped pad model carries it.
    /// </summary>
    private static (int X, int Y, int Z)? PartZero(Model model, ResupplyActorEntity pad)
    {
        bool hasPoint = model.IsScripted
            ? model.AttachmentPointCount > 0 && model.AttachmentPoints.Count > 0
            : model.Header.Length > 9 && model.Vertices.TryGetValue(1, out var frame) && frame.Count > 0;
        return hasPoint ? PlayerAssembly.Point(model, 0, 0, new Gte.Mat(pad.Basis, pad.X, pad.Y, pad.Z)) : null;
    }

    /// <summary>Original <c>Cact</c> or <c>Csac</c> mission record.</summary>
    public EntityRecord Record { get; }

    /// <summary>The record's first Cobj (<c>obj +0x28</c>).</summary>
    public Model Model { get; }

    /// <summary>The main animation track at <c>obj +0xA0</c> and its frame at <c>+0x70</c>.</summary>
    public UnitAnimation Animation { get; private set; } = null!;

    /// <summary>
    /// <c>obj +0xD4</c> (<c>instanceD4.model</c>): the model func_800302E8:151-158 binds, the aRSL
    /// list's third entry. Null when the record carries no third entry or it is not a Cobj.
    /// </summary>
    public Model? SecondModel { get; }

    /// <summary>
    /// <c>obj +0x120</c>: the second instance's own animation track, started on clip 0 only when
    /// <see cref="SecondModel"/> carries a clip table (func_800302E8:157-159) and advanced in
    /// states 2 and 5 (func_800306A0:194-199). Null when there is no such model.
    /// </summary>
    public UnitAnimation? SecondAnimation { get; private set; }

    /// <summary>
    /// Frame of the second instance: what gSetModelFrame (<c>func_800175F8</c>, func_800306A0:198)
    /// writes from <c>obj +0x12C</c>, the frame word of the track at +0x120.
    /// </summary>
    public short SecondFrame { get; private set; }

    /// <summary>
    /// <c>obj +0xD8</c>: the yaw matrix func_800188D0 builds from the spin angle in states 2 and 5
    /// (func_800306A0:205), row-major 16.16. Zero until the first state-2/5 tick writes it, like
    /// the fresh pool block of the C: func_800302E8 never initialises it.
    /// </summary>
    public int[] Matrix { get; } = new int[9];

    /// <summary>
    /// <c>obj +0x2C</c>: the main instance's rotation, <c>gBuildRotationMatrix(sub-&gt;unk30, 0, 0,
    /// self-&gt;coord)</c> of func_800302E8:167 - the spawn sub-block's signed yaw word
    /// (<c>tACT + 0x38</c>), row-major 16.16.
    /// </summary>
    public int[] Basis { get; } = new int[9];

    /// <summary>
    /// <c>obj +0xFC</c>: part 0 of the main instance as <c>gTransformPartVertex(&amp;self-&gt;model,
    /// 0, self-&gt;unkFC)</c> stores it once at spawn (gInitTerrainEntity.c:178). It is the position
    /// word of the second instance's coordinate block (obj+0xD4 + 0x28), so it places the model
    /// message 3 submits. Null only when the record's model carries no part-0 point data.
    /// </summary>
    public (int X, int Y, int Z)? SecondPosition { get; private set; }

    /// <summary>World x (<c>obj +0x50</c>).</summary>
    public int X { get; }

    /// <summary>Ground-placed world y (<c>obj +0x54</c>, func_800302E8:158-160).</summary>
    public int Y { get; }

    /// <summary>World z (<c>obj +0x58</c>).</summary>
    public int Z { get; }

    /// <summary>Team byte (<c>obj +0x18</c>, from tACT +0x1C).</summary>
    public int Team => Team18;

    /// <summary>Group byte (<c>obj +0x17</c>, from tACT +0x1D).</summary>
    public int Group => Group17;

    /// <summary>
    /// <c>obj +0xB4</c>: the payload bitmask func_8002FC90 interprets. The record word tACT +0x34
    /// with bit 0x01000000 raised by func_800302E8:139, so the interval path's accumulator
    /// arguments of the call at func_800306A0:169 are never dereferenced.
    /// </summary>
    public uint Payload { get; }

    /// <summary><c>obj +0xC4</c>, the instant amount passed to func_8002FC90 (tACT +0x3C).</summary>
    public short Amount { get; }

    /// <summary><c>obj +0xBE</c>, the state-4 delay in units of <see cref="DelayTicks"/> (tACT +0x3A).</summary>
    public short Delay { get; }

    /// <summary><c>obj +0xC6</c>: the state-0 horizontal reach, shifted left 4 (tACT +0x32).</summary>
    public int LimitC6 { get; }

    /// <summary><c>obj +0xBC</c>: the gTestEntityFieldMatch selector of message 10 (tACT +0x2D).</summary>
    public byte MatchField { get; }

    /// <summary><c>obj +0xBA</c>: the value that selector compares with (tACT +0x2E).</summary>
    public short MatchValue { get; }

    /// <summary><c>obj +0xBD</c>: the state-machine byte (0 idle, 1 latched, 2 armed, 3 spent, 4 delay, 5 payout).</summary>
    public int State { get; private set; }

    /// <summary><c>obj +0xCC</c>: the payout countdown, u16 in the C and read as s16 (func_800306A0:167,183).</summary>
    public short Countdown { get; private set; }

    /// <summary><c>obj +0xC0</c>: the state-4 timer (func_800306A0:230-240).</summary>
    public int Timer { get; private set; }

    /// <summary><c>obj +0xC8</c>: the 12-bit spin angle (func_800306A0:200-204).</summary>
    public int Spin { get; private set; }

    /// <summary><c>obj +0xD0</c>: the player the pad latched in state 2 (func_80030498:148-155).</summary>
    public PlayerResupplyState? Target { get; private set; }

    /// <summary>
    /// gHandleResupplyEntity.c:87-96, message 3: the second instance at obj+0xD4 is submitted only
    /// in states 2 and 5 (:88), and obj+0x24 bit 0x20 answers the message without any submission
    /// (:89). Every other state falls through to the base handler of :100, which submits the
    /// obj+0x28 model alone.
    /// </summary>
    public bool DrawsSecondInstance => (State == 2 || State == 5) && (Flags & 0x20) == 0;

    /// <summary>
    /// The production writer of the level: the live <see cref="WeaponPickups"/> field and its frame
    /// context. Null until the level's pickup path exists; the pad then applies nothing, like a
    /// func_8002FC90 call whose player entity was never registered.
    /// </summary>
    public Func<ResupplyWrite?>? Sink { get; set; }

    /// <summary>
    /// The <c>+0xDC</c> spawn cell of gUpdateResupplyEntity.c:175-179 for one paid player: the level
    /// answers with that player's companion instance, its D_800A7040 table and the frame's view
    /// anchors, or null when the player carries no companion block - the C's <c>obj-&gt;unkDC == 0</c>,
    /// which skips the cell.
    /// </summary>
    public Func<PlayerResupplyState, ResupplyCell?>? CellSink { get; set; }

    /// <summary>
    /// Outcome of the last <c>gSpawnTypeAtOwner(obj, 0xC8, block, 1, 0)</c> request of :178, or null
    /// when the cell was skipped (no companion instance of the paid player).
    /// </summary>
    public SpawnAtOwnerOutcome? CellOutcome { get; private set; }

    /// <summary>
    /// The world point the last cell request was made at: the <c>+0x44</c> parent block's instance
    /// (<c>obj-&gt;unkDC + 0x28</c>) as gBuildNodePlacement resolves it.
    /// </summary>
    public (int X, int Y, int Z)? CellPoint { get; private set; }

    /// <summary>Objects the cell requests created, requested object first, then its child chain.</summary>
    public IReadOnlyList<SpawnedTableObject> CellObjects => _cellObjects;

    /// <summary>Number of <c>:178</c> cell requests this pad made.</summary>
    public int CellRequests { get; private set; }

    /// <summary>Payloads handed to func_8002FC90 by this pad.</summary>
    public int Payouts { get; private set; }

    /// <summary>Number of message-6 ticks delivered to this pad.</summary>
    public int Message6Count { get; private set; }

    /// <inheritdoc/>
    public override int RecordId => Record.Id;

    /// <inheritdoc/>
    public override int DispatchType => EntityType;

    /// <inheritdoc/>
    public override (int X, int Z) GroundPosition => (X, Z);

    /// <inheritdoc/>
    public override int Word54 => Y;

    /// <summary><c>obj +0x28</c> .. <c>+0x68</c>: the model coordinate func_80030498 subtracts.</summary>
    public CollisionCoord ModelCoord => CollisionCoord.FromModel(X, Y, Z, Model, Animation.Frame);

    /// <inheritdoc/>
    public override CollisionCoord? PairCoord => ModelCoord;

    int ICsacNodeId.RecordId => RecordId;
    short ICsacNodeId.NodeId => unchecked((short)RecordId);
    int ICsacNodeId.DispatchType => DispatchType;
    int ICsacNodeId.X => X;
    int ICsacNodeId.Y => Y;
    int ICsacNodeId.Z => Z;
    int ICsacNodeId.Radius => ModelCoord.Radius;
    int ICsacNodeId.Field17 => Group;
    int ICsacNodeId.Field18 => Team;

    /// <inheritdoc/>
    public override int HandleMessage(int message, EntityWorld world, object? data)
    {
        ArgumentNullException.ThrowIfNull(world);
        switch (message)
        {
            case 1:
                return EntitySize;
            case 6:
                Message6Count++;
                return data is int dt ? Tick(dt) : 0;                        // gHandleResupplyEntity.c:97-98
            case 10:
                Contact(data);                                              // gHandleResupplyEntity.c:80-86
                return 1;
            default:
                return BaseHandler(message, this, world, data);
        }
    }

    /// <summary>func_800302E8:125 runs <c>gSetAnimClipTable(model-&gt;unk10, track, 1, 0)</c>.</summary>
    private void SeedAnimation()
    {
        Animation = new UnitAnimation(Model.AnimationClips, () => _nextRandom?.Invoke() ?? 0);
        // func_800302E8:157-159: the second track starts on clip 0 only when its model's clip table
        // word (model +0x10) is non-zero; without one func_80044B34 returns at its first test.
        if (SecondModel is { AnimationClips.Count: > 0 } second)
            SecondAnimation = new UnitAnimation(second.AnimationClips, () => _nextRandom?.Invoke() ?? 0);
        _animationSeeded = true;
    }

    /// <summary>
    /// func_80030960 case 10 (gHandleResupplyEntity.c:80-86): only states 0 and 2 collide, the
    /// field match of func_8002F8B8 gates the proximity test, and its filter bit is the state-2 arm.
    /// </summary>
    private void Contact(object? data)
    {
        if (State != 0 && State != 2) return;
        if (data is not ResupplyContact contact) return;
        if (!PurchasePadSystem.TestEntityFieldMatch(MatchField, MatchValue, contact.Target,
                contact.PlayerSlots, State == 2))
            return;
        PadProximity(contact);
    }

    /// <summary>
    /// gCheckResupplyPadProximity (func_80030498:74-159): the octagonal 2D distance of the pad and
    /// the contact against the state's reach, then the same fold on |dy|; state 0 starts clip 1 and
    /// latches state 1, state 2 latches the payout.
    /// </summary>
    private void PadProximity(ResupplyContact contact)
    {
        var a = ModelCoord;
        var b = contact.Target;
        int dz = unchecked(a.Z - b.Z);
        int dx = unchecked(a.X - b.X);
        if (dz < 0) dz = -dz;
        int ax = dx;
        if (ax < 0) ax = -ax;
        if (dz < ax)
        {
            dz ^= ax;
            ax ^= dz;
            dz ^= ax;
        }
        int sum = unchecked(dz + ax);
        if ((dz >> 1) < ax)
        {
            sum = unchecked((sum << 6) + (sum << 3) + (sum << 1) + dz + (ax << 5));
            ax = unchecked(dz - ax);
            dz = sum >> 7;
        }
        int dist = unchecked(dz + (ax >> 2) - (ax >> 6));

        int limit = State == 0 ? unchecked((LimitC6 << 4) + b.Radius + 0x4000) : unchecked(a.Radius + b.Radius);
        if (dist >= limit) return;

        dz = dist;
        dx = unchecked(a.Y - b.Y);
        if (dz < 0) dz = -dz;
        ax = dx;
        if (ax < 0) ax = -ax;
        if (dz < ax)
        {
            dz ^= ax;
            ax ^= dz;
            dz ^= ax;
        }
        sum = unchecked(dz + ax);
        if ((dz >> 1) < ax)
        {
            sum = unchecked((sum << 6) + (sum << 3) + (sum << 1) + dz + (ax << 5));
            ax = unchecked(dz - ax);
            dz = sum >> 7;
        }
        if (unchecked(dz + (ax >> 2) - (ax >> 6)) >= limit) return;

        if (State == 0)
        {
            MechAnimation.Play(Animation.Track, 1, 1, 1);              // :145
            State = 1;                                                  // :146
            return;
        }

        // :149-155: latch the payout and keep the contacted entity, unwrapping a type-0x12 proxy.
        State = 5;
        Countdown = LatchedCountdown;
        var player = contact.Player;
        Target = player.EntityType == 0x12 ? player.ProxyTarget : player;
    }

    /// <summary>gUpdateResupplyEntity (func_800306A0:160-244) over the state fields it drives.</summary>
    private int Tick(int delta)
    {
        if (State == 5)
        {
            // :167-181: the whole payout block runs on the first tick of state 5 only, in the C's own
            // order - func_8002FC90, then the owner's block. The countdown of :182 drains after it on
            // every tick.
            if (Countdown == LatchedCountdown)
            {
                ApplyPayload();                                              // :167-169
                // :173-180: a type-1 owner takes the +0xA0 word of its control block, which
                // gUpdateChaseCamera.c:263-264 reads as info->lock (non-zero selects preset 17);
                // the port derives that read in LevelScene.ResupplyPresetLock
                // (src/FutureCop.View/LevelScene.cs:4078) instead of storing the word, and then,
                // when its +0xDC companion block is non-zero, requests cell 0xC8 of bank 1 with a
                // parent block that holds byte 0x40 at +0x49 and the companion instance +0x28 at
                // +0x44. gCreateModelNode.c:215-217 makes that instance the new object's transform
                // block, so gBuildNodePlacement.c:253-290 resolves the placement from it.
                if (Target is { EntityType: 1 } paid && CellSink?.Invoke(paid) is { } cell)   // :173-180
                {
                    _cellObjects.Clear();
                    CellPoint = cell.Companion.Point;
                    CellOutcome = cell.Table.SpawnTypeAtOwner(CellColumn, CellBank, cell.Companion.Point,
                        cell.ViewAnchors, _cellObjects, cell.Companion.Point, cell.Companion.Basis);
                    CellRequests++;
                }
            }
            Countdown = unchecked((short)(Countdown - delta));               // :182
            if (Countdown <= 0 && Target is { EntityType: 1 })               // :183-191
            {
                MechAnimation.Play(Animation.Track, 3, 1, 1);                // :188
                State = 3;                                                   // :189
            }
        }

        // :194-205: states 2 and 5 step the second instance's track with a null script
        // (gAdvanceAnimTrack(0, +0x120, delta, 0)) and submit its frame, then turn the spin.
        if (State == 2 || State == 5)
        {
            if (SecondAnimation is { IsAnimated: true } second)
            {
                second.Advance(delta);                                       // :197
                SecondFrame = second.Frame;                                  // :198
            }
            Spin = (Payload & 0xF0) != 0
                ? unchecked((Spin - (delta << 4))) & 0xFFF
                : unchecked((Spin + (delta << 2))) & 0xFFF;
            MechWalker.RotationMatrix(Spin, 0, 0, Matrix);                    // :205
        }

        if (!_animationSeeded) return 0;

        // :208-221: the main track advances and its event word selects the next state; bit 0 is the
        // clip end, so the switch reads the first 6-bit event code.
        uint advance = Animation.Advance(delta);
        switch ((advance >> 1) & 0x3F)
        {
            case 1:
                State = 2;                                                   // :224-226
                break;
            case 2:
                State = 4;                                                   // :227-232
                if (Delay >= 0) Timer = Delay * DelayTicks;
                break;
        }

        if (State == 4 && Delay >= 0)                                        // :235-241
        {
            Timer -= delta;
            if (Timer <= 0)
            {
                MechAnimation.Play(Animation.Track, 0, 1, 0);
                State = 0;
            }
        }
        return 0;
    }

    /// <summary>
    /// func_800306A0:169: <c>func_8002FC90(owner, +0xB4, +0xC4, 0, 0)</c>. The payload carries the
    /// instant bit (func_800302E8:139), so the two null accumulator arguments of the interval path
    /// are unreachable and the local accumulator is discarded, as in the C.
    /// </summary>
    private void ApplyPayload()
    {
        if (Sink?.Invoke() is not { } write || Target is not { } target) return;
        int accumulator = 0;
        write.Field.Apply(write.Context, target, Payload, Amount, ref accumulator, 1);
        Payouts++;
    }
}

/// <summary>
/// The <c>Cact</c> actor path of <c>gLoadActorChunk</c> (<c>func_8004D6D4</c>, 8004D6D4.c:145-164)
/// for type-32 resupply pads: the sequential runtime id, the D_8009FA40 append and the message-2
/// initializer func_800302E8 that retail runs for every actor it loads.
/// </summary>
public static class ResupplyActorLoader
{
    /// <summary>
    /// Spawns one type-32 <c>Cact</c> record into <paramref name="world"/> as
    /// <see cref="ResupplyActorEntity"/>. Returns null when the record is not a modelled type-32
    /// record (no type-32 placement exists in any shipped Precinct Assault map, so this is the only
    /// caller that produces one).
    /// </summary>
    /// <param name="record">The mission record.</param>
    /// <param name="world">The entity world D_8009FA40.</param>
    /// <param name="resolveModel">Cobj lookup of the record's aRSL model id.</param>
    /// <param name="querySurfaceHeight">func_80067684, the ground height under the pad.</param>
    /// <param name="nextRandom">The mission generator the clip flags consume.</param>
    /// <param name="sink">func_800306A0:169's func_8002FC90 writer of the running level.</param>
    /// <param name="cellSink">
    /// func_800306A0:175-178's companion instance and spawn table of the running level, or null when
    /// the level has no D_800A7040 table for the cell.
    /// </param>
    public static ResupplyActorEntity? SpawnRecord(EntityRecord record, EntityWorld world,
        Func<int, Model?> resolveModel, Func<int, int, int, int> querySurfaceHeight,
        Func<int> nextRandom, Func<ResupplyWrite?>? sink,
        Func<PlayerResupplyState, ResupplyCell?>? cellSink = null, bool targetable = false)
    {
        ArgumentNullException.ThrowIfNull(world);
        var pad = ResupplyActorEntity.Create(record, resolveModel, querySurfaceHeight, nextRandom);
        if (pad is null) return null;
        world.Spawn(pad, targetable);
        pad.Sink = sink;
        pad.CellSink = cellSink;
        return pad;
    }
}
