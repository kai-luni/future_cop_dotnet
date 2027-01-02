using System.Buffers.Binary;

namespace FutureCop.Game;

/// <summary>
/// The player-info target table (<c>gPlayerEntities[i]-&gt;info-&gt;unk300</c>, <c>D_8009FA58</c> /
/// <c>8005A9C4.c:18</c>): the type-35 marker entity each player slot points at, set by
/// <c>gSetPlayerInfoTarget</c> (<c>func_800423F0</c>) and cleared by <c>gClearPlayerInfoTarget</c>
/// (<c>func_80042470</c>).
/// </summary>
public sealed class PlayerInfoTargetTable
{
    private readonly Type35MarkerEntity?[] _targets = new Type35MarkerEntity?[2];

    /// <summary>The target of player slot <paramref name="slot"/>, or null.</summary>
    public Type35MarkerEntity? this[int slot] => (uint)slot < (uint)_targets.Length ? _targets[slot] : null;

    /// <summary>
    /// Port of <c>gSetPlayerInfoTarget</c> (<c>gSetPlayerInfoTarget.c:38-55</c>): side 0 selects
    /// player 0 only, side 1 player 1 only, any other side both slots.
    /// </summary>
    public void SetTarget(Type35MarkerEntity obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        int first = 0, last = 1;
        if (obj.Side == 0) last = first;
        else if (obj.Side == 1) first = 1;
        for (int i = first; i <= last; i++) _targets[i] = obj;
    }

    /// <summary>
    /// Port of <c>gClearPlayerInfoTarget</c> (<c>gClearPlayerInfoTarget.c:38-55</c>): clears the
    /// slots the side selects when they currently point at <paramref name="obj"/>.
    /// </summary>
    public void ClearTarget(Type35MarkerEntity obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        int first = 0, last = 1;
        if (obj.Side == 0) last = first;
        else if (obj.Side == 1) first = 1;
        for (int i = first; i <= last; i++)
            if (ReferenceEquals(_targets[i], obj)) _targets[i] = null;
    }
}

/// <summary>
/// The type-35 radar marker entity (<c>gHandleType35Msg</c>, <c>func_800426A8</c>): the node
/// <c>gDrawRadarMarkers</c> (<c>func_8005A9C4</c>) reads through <c>object-&gt;unkAC-&gt;unk300</c>.
/// One per Precinct Assault map (a single <c>Cact</c> record, id 264 in CONFT/HK/OVMP/SLIM, 263 in
/// JOKE), spawned from the map definition and attached to the players' info target by its side
/// byte on the first message 6.
/// </summary>
/// <remarks>
/// <para>
/// Layout modelled from <c>gInitType35Entity</c> (<c>func_80042504</c>, <c>gInitType35Entity.c</c>),
/// <c>gHandleType35Msg</c> (<c>gHandleType35Msg.c</c>) and <c>gStepType35Commands</c>
/// (<c>func_800425BC</c>, <c>gStepType35Commands.c</c>): the four command slots at +0x0C (the same
/// <c>slots[4]</c> <c>gSendEntityCommand</c> fills at <c>8004DA84.c:57-63</c>), the side byte at
/// +0xA0, the active byte at +0xA1, the 3-bit-strided active mask at +0xA4, the eight flag bytes at
/// +0xA8 (low 5 bits index <c>D_800A6F60</c>) and the eight marker positions at +0xB0
/// (<c>pos[i] = { a, b }</c> s16 pairs, <c>a &lt;&lt; 9</c> = world Z, <c>b &lt;&lt; 9</c> = world X).
/// </para>
/// <para>
/// The definition fields are the tACT source offsets of <c>struct Unk42504Def</c>: side +0x24,
/// +0x26, +0x27, mask s32 +0x28, flag bytes +0x2C, position words +0x34. Every shipped type-35
/// record is 0x54 source bytes long, exactly that layout.
/// </para>
/// </remarks>
public sealed class Type35MarkerEntity : LiveEntity
{
    /// <summary>Entity dispatch type byte of the marker (+0x16, <c>gGetEntityHandlerForType</c> maps it to <c>func_800426A8</c>).</summary>
    public const int EntityType = 35;

    /// <summary>Message 1 answer: the entity size <c>0xD0</c> (<c>gHandleType35Msg.c:25</c>).</summary>
    public const int EntitySize = 0xD0;

    /// <summary>Flag word ORed at init (<c>flags |= 0x20000D</c>, <c>gInitType35Entity.c:139</c>); bit 3 is <see cref="LiveEntity.AlwaysActiveFlag"/>, so the cull always keeps the marker in D_800A8F90.</summary>
    public const uint InitialFlagMask = 0x20000D;

    /// <summary>Source offset of the side byte (+0xA0), <c>def-&gt;value24</c> (<c>gInitType35Entity.c:141</c>).</summary>
    public const int DefSide = 0x24;

    /// <summary>Source offset of the +0xA2 byte (<c>def-&gt;value26</c>).</summary>
    public const int DefValue26 = 0x26;

    /// <summary>Source offset of the +0xA3 byte (<c>def-&gt;value27</c>).</summary>
    public const int DefValue27 = 0x27;

    /// <summary>Source offset of the s32 active mask (+0xA4), <c>def-&gt;value28</c> (<c>gInitType35Entity.c:144</c>).</summary>
    public const int DefMask = 0x28;

    /// <summary>Source offset of the eight flag bytes (+0xA8), <c>def-&gt;bytes</c>.</summary>
    public const int DefFlagBytes = 0x2C;

    /// <summary>Source offset of the position words (+0xB0), <c>def-&gt;words</c>: eight s32 = eight <c>{ a, b }</c> s16 pairs.</summary>
    public const int DefPosWords = 0x34;

    /// <summary>Number of marker slots (flag byte + position pair), <c>8005A9C4.c:132</c>.</summary>
    public const int SlotCount = 8;

    /// <summary>Type-35 command op <c>0x4B</c>: write the 3-bit mask lane <c>arg &gt;&gt; 3</c> (<c>gStepType35Commands.c:56-63</c>).</summary>
    public const byte CommandMaskField = 0x4B;

    /// <summary>Type-35 command op <c>0x4C</c>: write the colour index <c>arg &amp; 0x1F</c> into flag byte <c>arg &gt;&gt; 5</c> (<c>gStepType35Commands.c:65-71</c>).</summary>
    public const byte CommandColourIndex = 0x4C;

    private readonly EntityRecord _record;
    private readonly (int X, int Z) _ground;
    private readonly short[] _pos = new short[SlotCount * 2];

    private Type35MarkerEntity(EntityRecord record)
    {
        _record = record;
        _ground = (record.X, record.Z);
        SeedTeamAndGroup(record);
        Health = MaxHealth = unchecked((short)record.Health);   // gInitEntityBase.c:129,134
    }

    /// <summary>Builds the marker entity of a type-35 <c>Cact</c> record; message 2 still has to run the init.</summary>
    public static Type35MarkerEntity FromRecord(EntityRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.Type != EntityType)
            throw new ArgumentException($"type {record.Type} is not a type-35 marker", nameof(record));
        return new Type35MarkerEntity(record);
    }

    /// <inheritdoc/>
    public override int RecordId => _record.Id;

    /// <inheritdoc/>
    public override int DispatchType => EntityType;

    /// <inheritdoc/>
    public override (int X, int Z) GroundPosition => _ground;

    /// <summary>obj+0x54: the source y; gInitType35Entity never snaps the marker to the ground.</summary>
    public override int Word54 => _record.Y;

    /// <summary>obj+0x18: the team byte of the record, matched by <c>gSendCommandByTeam</c> (<c>gSendCommandByTeam.c:42-45</c>).</summary>
    public int Team => Team18;

    /// <summary>obj+0xA0: the side byte; 0 attaches player 0 only, 1 player 1 only, any other value both (<c>gSetPlayerInfoTarget.c:38-46</c>).</summary>
    public sbyte Side { get; private set; }

    /// <summary>obj+0xA1: the active byte; set at init, cleared by the first message 6 after the attach (<c>gHandleType35Msg.c:43-47</c>).</summary>
    public bool Active { get; private set; }

    /// <summary>obj+0xA2, copied from the record <c>+0x26</c>.</summary>
    public byte ValueA2 { get; private set; }

    /// <summary>obj+0xA3, copied from the record <c>+0x27</c>.</summary>
    public byte ValueA3 { get; private set; }

    /// <summary>obj+0xA4: the 3-bit-strided active mask the radar walks (<c>0x249249</c> lane bits, <c>8005A9C4.c:130</c>).</summary>
    public uint ActiveMask { get; private set; }

    /// <summary>obj+0xA8..+0xAF: the eight flag bytes; the low 5 bits index <c>D_800A6F60</c> (<c>8005A9C4.c:137</c>).</summary>
    public byte[] FlagBytes { get; } = new byte[SlotCount];

    /// <summary>obj+0x0C..+0x13: the four <c>{ kind, value }</c> command slots <c>gSendEntityCommand</c> fills and <c>gStepType35Commands</c> consumes.</summary>
    public EntityCommandQueue Commands { get; } = new();

    /// <summary>The player-info target table the marker attaches itself to on message 6; set by the spawning level.</summary>
    public PlayerInfoTargetTable? PlayerTargets { get; set; }

    /// <summary>Position pair <paramref name="i"/>'s a word (world Z &gt;&gt; 9) at obj+0xB0 + 4*i.</summary>
    public short PosA(int i) => _pos[i * 2];

    /// <summary>Position pair <paramref name="i"/>'s b word (world X &gt;&gt; 9) at obj+0xB0 + 4*i + 2.</summary>
    public short PosB(int i) => _pos[i * 2 + 1];

    /// <summary>
    /// <c>gSendEntityCommand</c>'s slot store for a type-35 (<c>8004DA84.c:57-63</c>): type 35 is
    /// not in the filtered list, so the pair goes into the first slot whose kind is zero.
    /// </summary>
    public bool SendCommand(byte kind, byte value) => Commands.TryEnqueue(kind, value);

    /// <summary>
    /// <c>gHandleType35Msg</c> (<c>func_800426A8</c>, <c>gHandleType35Msg.c:22-66</c>): message 1
    /// answers <see cref="EntitySize"/>, message 2 runs <c>gInitType35Entity</c>, message 6
    /// attaches the player-info target once and steps the queued commands, message 5 clears the
    /// target, messages 3/4/7..11/13/14 return 0 and everything else is the base handler.
    /// </summary>
    public override int HandleMessage(int message, EntityWorld world, object? data)
    {
        ArgumentNullException.ThrowIfNull(world);
        switch (message)
        {
            case 1:
                return EntitySize;
            case 2:
                InitFromRecord();
                return 0;
            case 6:
                if (Active)
                {
                    PlayerTargets?.SetTarget(this);       // gHandleType35Msg.c:44-46
                    Active = false;
                }
                if (Commands.Count > 0)                   // self->unk0C != 0, gHandleType35Msg.c:48-51
                    StepCommands();
                return 0;
            case 3:
            case 4:
            case 7:
            case 8:
            case 9:
            case 10:
            case 11:
            case 13:
            case 14:
                return 0;
            case 5:
                PlayerTargets?.ClearTarget(this);         // gHandleType35Msg.c:64-65
                return 0;
            default:
                return BaseHandler(message, this, world, data);
        }
    }

    /// <summary>
    /// <c>gInitType35Entity</c> (<c>func_80042504</c>, <c>gInitType35Entity.c:133-147</c>): the base
    /// flag normalization of <c>gInitEntityBase</c> (<c>8002A5F4.c:133-138</c>), then
    /// <c>flags |= 0x20000D</c> and the definition fields side, active byte, +0xA2/+0xA3, mask,
    /// flag bytes and position words.
    /// </summary>
    private void InitFromRecord()
    {
        uint baseFlags = _record.Flags & 0xFFBFFFFFu;
        if ((baseFlags & IgnoreHitsFlag) != 0) baseFlags |= RetiredFlag;
        Flags = baseFlags | InitialFlagMask;
        Side = unchecked((sbyte)_record.U8(DefSide));
        Active = true;
        ValueA2 = unchecked((byte)_record.U8(DefValue26));
        ValueA3 = unchecked((byte)_record.U8(DefValue27));
        ActiveMask = unchecked((uint)BinaryPrimitives.ReadInt32LittleEndian(_record.Source.AsSpan(DefMask)));
        for (int i = 0; i < SlotCount; i++)
            FlagBytes[i] = unchecked((byte)_record.U8(DefFlagBytes + i));
        for (int i = 0; i < _pos.Length; i++)
            _pos[i] = unchecked((short)_record.U16(DefPosWords + i * 2));
    }

    /// <summary>
    /// Port of <c>gStepType35Commands</c> (<c>func_800425BC</c>, <c>gStepType35Commands.c:56-71</c>):
    /// walks the four command slots, applies op <c>0x4B</c> (3-bit mask lane <c>arg &gt;&gt; 3</c>)
    /// and op <c>0x4C</c> (colour index <c>arg &amp; 0x1F</c> into flag byte <c>arg &gt;&gt; 5</c>),
    /// consumes each recognized slot via <c>gRemoveEntityCommand</c> and rechecks the same index;
    /// any other op advances the cursor and stays queued.
    /// </summary>
    public void StepCommands()
    {
        int i = 0;
        while (i < EntityCommandQueue.SlotCount)
        {
            if (i >= Commands.Count) break;               // op == 0 ends the walk
            var (op, arg) = Commands[i];
            switch (op)
            {
                case CommandMaskField:
                {
                    // gStepType35Commands.c:57-62 - t = arg >> 3; lane = t * 3; mask lane = arg & 7.
                    int lane = arg >> 3;
                    if ((uint)lane < SlotCount)
                    {
                        int shift = lane * 3;
                        ActiveMask = (ActiveMask & ~(7u << shift)) | (uint)((arg & 7) << shift);
                    }
                    Commands.RemoveAt(i);                 // func_8002A5B4, then recheck slot i
                    continue;
                }
                case CommandColourIndex:
                {
                    // gStepType35Commands.c:65-70 - t = arg >> 5; q[0xA8] = (q[0xA8] & 0xE0) | (arg & 0x1F).
                    int slot = arg >> 5;
                    int colour = arg & 0x1F;
                    if ((uint)slot < SlotCount)
                        FlagBytes[slot] = (byte)((FlagBytes[slot] & 0xE0) | colour);
                    Commands.RemoveAt(i);
                    continue;
                }
                default:
                    i++;
                    continue;
            }
        }
    }
}

/// <summary>
/// Team-keyed entity command dispatch: <c>gSendCommandByTeam</c> (<c>func_8004DDF4</c>,
/// <c>gSendCommandByTeam.c:42-45</c>) walks the entity list <c>D_8009FA40</c> and forwards the
/// pair to every entry whose team (+0x18) matches and whose id (+0x08) is non-zero, with retry 1.
/// </summary>
public static class EntityCommandDispatch
{
    /// <summary>
    /// The +0x18 team word of a live entity. Only the entity types the port models with a team
    /// carry one (outposts and their child parts, spawned Csac units, the type-35 marker); the
    /// others report -1 so no script team matches them.
    /// </summary>
    public static int TeamOf(LiveEntity entity) => entity switch
    {
        CaptureObjective objective => objective.Team,
        ObjectiveChildPart part => part.Team,
        Type35MarkerEntity marker => marker.Team,
        SpawnedCsacUnit unit => unit.Team,
        _ => -1,
    };

    /// <summary>
    /// Port of <c>gSendCommandByTeam</c> (<c>func_8004DDF4</c>): <paramref name="send"/> is
    /// <c>gSendEntityCommand(entity, kind, value, 1)</c> (<c>8004DA84.c:21-69</c>) at each match.
    /// </summary>
    /// <param name="units">The entity list D_8009FA40 (<see cref="EntityWorld.Units"/>).</param>
    /// <param name="team">Team value matched against +0x18.</param>
    /// <param name="kind">Command kind.</param>
    /// <param name="value">Command value.</param>
    /// <param name="send">The per-entity delivery; its return value is ignored like the C's.</param>
    /// <returns>Number of matched entities.</returns>
    public static int SendCommandByTeam(IReadOnlyList<LiveEntity> units, int team, int kind, int value,
        Func<LiveEntity, int, int, bool> send)
    {
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(send);
        int delivered = 0;
        foreach (var entity in units)
        {
            if (entity.RuntimeId == 0 || TeamOf(entity) != team) continue;   // gSendCommandByTeam.c:43-44
            send(entity, kind, value);
            delivered++;
        }
        return delivered;
    }

    /// <summary>
    /// The live +0x17 group byte of an entity this fallback delivers to. Only spawned Csac units are
    /// matched here; the others report -1 so no script group matches them.
    /// </summary>
    public static int GroupOf(LiveEntity entity) => entity switch
    {
        SpawnedCsacUnit unit => unit.Group17,
        _ => -1,
    };

    /// <summary>
    /// Port of <c>gSendCommandByGroup</c> (<c>func_8004DD68</c>, <c>gSendCommandByGroup.c:42-46</c>):
    /// <paramref name="send"/> is <c>gSendEntityCommand(entity, kind, value, 1)</c> at each match.
    /// </summary>
    /// <param name="units">The entity list D_8009FA40 (<see cref="EntityWorld.Units"/>).</param>
    /// <param name="group">Group value matched against +0x17.</param>
    /// <returns>Number of matched entities.</returns>
    public static int SendCommandByGroup(IReadOnlyList<LiveEntity> units, int group, int kind, int value,
        Func<LiveEntity, int, int, bool> send)
    {
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(send);
        int delivered = 0;
        foreach (var entity in units)
        {
            if (entity.RuntimeId == 0 || GroupOf(entity) != group) continue;    // gSendCommandByGroup.c:43-44
            send(entity, kind, value);
            delivered++;
        }
        return delivered;
    }
}
