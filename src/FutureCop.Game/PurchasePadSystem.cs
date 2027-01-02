using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// Kind of retail purchase trigger parsed from a mission file's <c>Cact</c> records.
/// </summary>
public enum PurchasePadKind
{
    /// <summary>
    /// Map zone trigger (<c>Cact</c> type 95 / 0x5F, <c>func_800319D4</c> + <c>func_80031C74</c>).
    /// Used for main-base helipads and tankpads (cost = 1).
    /// </summary>
    MapZone = 95,

    /// <summary>
    /// Trigger/attachment entity (<c>Cact</c> type 14 / 0x0E, <c>func_80030DE0</c> +
    /// <c>func_8003151C</c> + <c>func_80031120</c>). Used for outpost pads (cost = 2, capture = 30)
    /// and dreadnought/fortress pads (cost = 50).
    /// </summary>
    TriggerAttachment = 14,
}

/// <summary>
/// One parsed purchase pad (<c>Cact</c> type 95 or type 14) with its retail trigger geometry,
/// gating flags, and RPNS script offsets.
/// </summary>
public sealed class PurchasePad
{
    /// <summary>Entity record id (tACT +0x00).</summary>
    public int RecordId { get; }

    /// <summary>Full tACT tag stored at MapZone node +0x08 (800319D4.c:114-119, 80031BEC.c:48-49).</summary>
    public int MapZoneCommandTag { get; }

    /// <summary>Whether this pad is a type-95 map zone or a type-14 trigger attachment.</summary>
    public PurchasePadKind Kind { get; }

    /// <summary>tACT +0x1C, the team byte of a type-14 entity (gInitEntityBase.c:118).</summary>
    public byte SourceTeam { get; init; }

    /// <summary>tACT +0x1D, the group byte of a type-14 entity (gInitEntityBase.c:120).</summary>
    public byte SourceGroup { get; init; }

    /// <summary>tACT +0x18, the health word of a type-14 entity (gInitEntityBase.c:129).</summary>
    public short SourceHealth { get; init; }

    /// <summary>World-space centre (tACT +0x08..+0x13), with Y snapped when a surface is available.</summary>
    public int WorldX { get; }
    public int WorldY { get; }
    public int WorldZ { get; }

    /// <summary>
    /// Half-extents in world units (<c>extent &lt;&lt; 4</c> for type 95, <c>80031C74.c:86,92,98</c>;
    /// <c>radius &lt;&lt; 4</c> for type 14, <c>80030DE0.c:111</c>).
    /// </summary>
    public int ExtentX { get; }
    public int ExtentY { get; }
    public int ExtentZ { get; }

    /// <summary>
    /// The raw trigger word at tACT +0x24 (<c>def-&gt;unk24</c>, read before the radius shift):
    /// the type-14 pad entity's obj+0x6C/+0x6E height/width words (<c>80030DE0.c:112</c>,
    /// <c>unk6E = unk6C = def-&gt;unk24</c>), which the collision-grid pair test sums with the
    /// contacting walker's frame-record words and scales by 16 (<c>800620D8.c:92-94</c>).
    /// Type 14 only; a type-95 map zone is a node-list entry, not a grid entity.
    /// </summary>
    public int PairTestWord { get; }

    /// <summary>
    /// The pad entity's collision coordinate (obj+0x5C..+0x6E) for the collision-grid pair test
    /// (<see cref="EntityPairCollision.ReachesPartTest"/>): the world position, the shifted radius
    /// word at obj+0x68 (<see cref="ExtentX"/>) and the raw height/width words at
    /// obj+0x6C/+0x6E (<c>80030DE0.c:111-112</c>). Type 14 only.
    /// </summary>
    public CollisionCoord PairCoord => new(WorldX, WorldY, WorldZ, ExtentX, PairTestWord, PairTestWord);

    /// <summary>
    /// Raw trigger flags byte (type 95: <c>node-&gt;flags</c> at tACT +0x1B, <c>800319D4.c:138</c>;
    /// type 14: <c>self-&gt;unkA0</c> at tACT +0x28, <c>80030DE0.c:115</c>). Bit 0x04 gates on
    /// walker mode (<c>player-&gt;unkAC-&gt;unk40 == 0</c>); bit 0x10 disables type-14 pads.
    /// </summary>
    public byte Flags { get; set; }

    /// <summary>
    /// Entity id matched by the trigger (type 95: <c>node-&gt;id</c> at tACT +0x1C, e.g. 12 for P1,
    /// 16 for P2; type 14: <c>self-&gt;unkA2</c> at tACT +0x2A, rewritten by command 0x78,
    /// <c>gProcessTriggerEntityCommands.c:66-67</c>).
    /// </summary>
    public short TargetId { get; internal set; }

    /// <summary>
    /// Field selector for type-14 triggers (<c>self-&gt;unkA1</c>, <c>8002F8B8.c:64</c>), rewritten by
    /// command 0x79 (<c>gProcessTriggerEntityCommands.c:68-69</c>).
    /// </summary>
    public byte MatchSelector { get; internal set; }

    /// <summary>
    /// The port's "no script" sentinel for <see cref="Script0Offset"/>. Retail never needs one: the
    /// loader rebases every queued request by the RPNS pool base before its tag switch
    /// (gLoadQueuedAssets.c:145, <c>gRegisterResourceWithBias.c:29</c>), and the zone loader copies
    /// that rebased word into <c>node-&gt;script</c> (gLoadMapZone.c:115), so a raw offset of 0 becomes
    /// the pool base - never 0 - and <c>if (node-&gt;script != 0)</c> (gTestMapZoneTrigger.c:106) tests
    /// an absolute address. The port keeps the raw offset, so it needs a separate marker.
    /// </summary>
    public const int NoScript = -1;

    /// <summary>RPNS offset of the primary trigger script (slot 0, executed on pad activation); <see cref="NoScript"/> when absent.</summary>
    public int Script0Offset { get; set; }

    /// <summary>RPNS offset of the enable/capture script (slot 2, executed by cmd 0x7A when flags &amp; 0x20).</summary>
    public int Script2Offset { get; }

    /// <summary>Last frame stamp on which this type-14 pad fired (<c>self-&gt;unkA4</c>, <c>8003151C.c:115</c>).</summary>
    public int LastTriggerFrame { get; set; } = -1;

    /// <summary>
    /// The cached target (<c>node-&gt;target</c>, type 95, <c>80031DE8.c:131,136,178-180</c>), or null.
    /// A map zone never tests the player on its own: <c>func_80031DE8</c> picks it for the node.
    /// </summary>
    public ICsacNodeId? MapZoneTarget { get; set; }

    /// <summary>The cached target's id (<c>node-&gt;targetId</c>, <c>80031DE8.c:103,134,177</c>).</summary>
    public int MapZoneTargetId { get; set; } = -1;

    /// <summary>
    /// The re-selection timer (<c>node->t+0x16</c>, a u16: the loader stores a random byte there,
    /// 800319D4.c:142). When <c>node-&gt;timer &lt; delta</c> (80031DE8.c:119,151-159;
    /// <c>asm/us/main.s:40447-40462</c>), the walk rearms from the existing u16 timer with
    /// <c>+600 + (rand &amp; 0x3F)</c>; on a miss (<c>target == null</c>) it stores that value and
    /// moves to the next node without subtracting <c>delta</c>, while on a hit (<c>target != null</c>)
    /// it adds another <c>+600</c> and falls through to <c>-= delta</c> (all wrapping in 16 bits).
    /// On cached-target id mismatch (:113-116) it is set to 600.
    /// </summary>
    public ushort MapZoneTimer { get; set; }

    /// <summary>True once <c>80031DE8.c:176-184</c> unlinked and freed the map-zone node.</summary>
    public bool Released { get; internal set; }

    /// <summary>Node status byte set by command 0x7C and consumed by the next walk (80031BEC.c:56-57, 80031DE8.c:105-107).</summary>
    public bool MapZoneReleasePending { get; internal set; }

    /// <summary>
    /// The last successful trigger test, with the slot-0 script result (if any), or null before the
    /// first fire. Rejected contacts do not replace it.
    /// </summary>
    public PurchaseResult? LastFire { get; set; }

    /// <summary>
    /// Replaces the map-zone script slot <c>node-&gt;script</c> (<c>node-&gt;f18</c>, 800319D4.c:137,
    /// <c>gLoadMapZone.c:115</c>). Type 95 only; the loader fills it from the record's Cact +0x24
    /// word, a fixture overwrites it.
    /// </summary>
    public void SetMapZoneScript(int scriptOffset)
    {
        if (Kind != PurchasePadKind.MapZone) throw new InvalidOperationException($"pad {RecordId} is no map zone");
        Script0Offset = scriptOffset;
    }

    /// <summary>True when this pad's enable bit is clear (bit 0x10 clear, <c>8003151C.c:106</c>).</summary>
    public bool IsEnabled => (Flags & 0x10) == 0;

    /// <summary>True when this pad rejects hover-mode players (bit 0x04 set, <c>80031C74.c:102</c>, <c>8002F8B8.c:122</c>).</summary>
    public bool RequiresWalkerMode => (Flags & 0x04) != 0;

    private readonly int _retireScriptOffset;
    private LiveEntity? _attachment;

    /// <summary>Type-14 attachments stop triggering as soon as gRetireEntity clears their id.</summary>
    public bool IsRetired => _attachment is { RuntimeId: 0 };

    /// <summary>The live type-14 entity of this pad, or null for a map zone (a node, not an entity).</summary>
    internal LiveEntity? Attachment => _attachment;

    internal void SpawnAttachment(EntityWorld world, PurchasePadSystem system) =>
        _attachment = world.Spawn(new AttachmentEntity(this)
        {
            RetireScript = _retireScriptOffset,
            Owner = system,
            // gInitEntityBase.c:118-120,129,134 on the pad's tACT block.
            Team18 = SourceTeam,
            Group17 = SourceGroup,
            Health = SourceHealth,
            MaxHealth = SourceHealth,
        });

    // Type 95 is a map-zone node, not an entity. Type 14 uses the shared entity lifecycle;
    // keep the obj+0x24 flag word separate from the pad's +0xA0 trigger flags.
    internal sealed class AttachmentEntity : LiveEntity
    {
        public AttachmentEntity(PurchasePad pad) => Pad = pad;

        public PurchasePad Pad { get; }

        /// <summary>The pad system that owns the slots and the RPNS pool of this pad's commands.</summary>
        public PurchasePadSystem? Owner { get; init; }

        /// <summary>
        /// True while the pad phase runs this entity's message 6. The frame's own message-6 broadcast
        /// (<c>800271A4.c:180</c>) reaches a pad the cull kept in D_800A8F90, but the port applies the
        /// slots in the pad phase instead: the scene pushes <see cref="MatchScore"/> into
        /// gGameSession[25/26] at the start of that phase (the port hook of 8002D1A0), so a slot-2
        /// capture script applying a debit between :180 and :181 would be overwritten by it.
        /// </summary>
        public bool PadPhaseMessage { get; internal set; }

        public override int RecordId => Pad.RecordId;
        public override int DispatchType => (int)PurchasePadKind.TriggerAttachment;
        public override (int X, int Z) GroundPosition => (Pad.WorldX, Pad.WorldZ);

        /// <summary>obj+0x54: the surface height gInitTriggerAttachmentEntity.c:150 stores.</summary>
        public override int Word54 => Pad.WorldY;

        /// <summary>
        /// obj+0x5C/+0x68: the snapped position and the trigger radius
        /// (gInitTriggerAttachmentEntity.c:111,150), the coordinate the pad pair test reads.
        /// </summary>
        public override CollisionCoord QueryCoord => Pad.PairCoord;

        /// <summary>
        /// gDispatchTriggerAttachmentEntity (<c>gDispatchTriggerAttachmentEntity.c:103-129</c>):
        /// message 6 runs gProcessTriggerEntityCommands when the entity holds a queued pair
        /// (<c>if (self-&gt;unk0C != 0)</c>, :123-126) and returns 0 like every other message of the
        /// class handler that this port reaches; the rest is the base chain.
        /// </summary>
        public override int HandleMessage(int message, EntityWorld world, object? data)
        {
            if (message == 6)
            {
                if (PadPhaseMessage && Owner is { } owner && owner.QueuedCommandCount(this) > 0)
                    owner.ProcessPadCommands(this);
                return 0;
            }
            return BaseHandler(message, this, world, data);
        }
    }

    public PurchasePad(
        int recordId,
        PurchasePadKind kind,
        int worldX, int worldY, int worldZ,
        int extentX, int extentY, int extentZ,
        byte flags,
        short targetId,
        byte matchSelector,
        int script0Offset,
        int script2Offset,
        int retireScriptOffset = 0,
        int? mapZoneCommandTag = null,
        int pairTestWord = 0)
    {
        RecordId = recordId;
        MapZoneCommandTag = mapZoneCommandTag ?? recordId;
        Kind = kind;
        WorldX = worldX;
        WorldY = worldY;
        WorldZ = worldZ;
        ExtentX = extentX;
        ExtentY = extentY;
        ExtentZ = extentZ;
        Flags = flags;
        TargetId = targetId;
        MatchSelector = matchSelector;
        Script0Offset = script0Offset;
        Script2Offset = script2Offset;
        _retireScriptOffset = retireScriptOffset;
        PairTestWord = pairTestWord;
    }
}

/// <summary>
/// One <c>Cfun</c> script timer entry (<c>tFUN</c> + <c>tEXT</c>, <c>80049564.c:4-11</c>).
/// In <c>CONFT.MIS</c>, timers 7..21 drain queued tank counts in <c>gScriptVmVars</c> and
/// dispatch op 60 (<c>SPWID</c>) to the corresponding tank <c>Csac</c> spawner.
/// </summary>
public sealed class ScriptTimerEntry
{
    public int Count { get; set; }
    public int Period { get; }
    public int Remaining { get; set; }
    public int TriggerOffset { get; }
    public int ActionOffset { get; }

    public ScriptTimerEntry(int count, int period, int remaining, int triggerOffset, int actionOffset)
    {
        Count = count;
        Period = period;
        Remaining = remaining;
        TriggerOffset = triggerOffset;
        ActionOffset = actionOffset;
    }
}

/// <summary>
/// Result of attempting to trigger a <see cref="PurchasePad"/>.
/// </summary>
public readonly record struct PurchaseResult(
    bool Triggered,
    bool Accepted,
    int SfxId,
    int ScoreBefore,
    int ScoreAfter);

/// <summary>
/// The fields the map-zone candidate scan of <c>func_80031DE8</c> (80031DE8.c:121-132) reads from a
/// target entity: <c>id</c> at +0x08, <c>nodeId</c> at +0x14, <c>type</c> at +0x16 and the position
/// <c>x</c>/<c>y</c> at +0x50/+0x58 (the struct Target80031DE8 of 80031DE8.c:6-15).
/// </summary>
public interface ICsacNodeId
{
    /// <summary>obj+0x08: the entity id a node caches as its targetId (80031DE8.c:103,121).</summary>
    int RecordId { get; }

    /// <summary>obj+0x14: the node id a map zone's node compares with (80031DE8.c:126).</summary>
    short NodeId { get; }

    /// <summary>obj+0x16: the dispatch type; 0x15 and 0x12 are never candidates (80031DE8.c:127-128).</summary>
    int DispatchType { get; }

    /// <summary>obj+0x50: world x.</summary>
    int X { get; }

    /// <summary>obj+0x5C: world y (the <c>unk54</c> field of the struct is unused).</summary>
    int Y { get; }

    /// <summary>obj+0x58: world z (read as <c>target-&gt;y</c> at 80031DE8.c:133).</summary>
    int Z { get; }

    /// <summary>obj+0x68: the model instance radius the box test of 80031C74.c:84-100 subtracts.</summary>
    int Radius { get; }

    /// <summary>
    /// <c>e-&gt;unkAC-&gt;unk40 != 0</c> for a type-1 entity (the player's control block, 80031C74.c:102):
    /// true rejects the entity in a flag-4 node and in a flag-4 type-14 pad (8002F8B8.c:122). Every
    /// other type never reads that word, so an implementation without a control block answers false.
    /// </summary>
    bool Busy => false;

    /// <summary>
    /// obj+0x17 (copied from the source block's +0x1D, gInitEntityBase.c:120), the byte selector 3 of
    /// func_8002F8B8 compares (8002F8B8.c:83-85). An implementation that does not carry the byte
    /// answers 0.
    /// </summary>
    int Field17 => 0;

    /// <summary>
    /// obj+0x18, the team byte (source +0x1C, gInitEntityBase.c:118), compared by selector 4 and
    /// shifting the argument of selector 5 (8002F8B8.c:87-94). An implementation that does not carry
    /// the byte answers 0.
    /// </summary>
    int Field18 => 0;

    /// <summary>
    /// obj+0xC8, the partner entity selector 7 dereferences (8002F8B8.c:96-103; a type-2 entity
    /// carries the attachment there after gApplyTriggerAttachmentContact.c:84). Null when the port
    /// holds no partner for the entity.
    /// </summary>
    ICsacNodeId? Partner => null;
}

/// <summary>
/// Drives the retail Precinct Assault purchase path: loads <c>RPNS</c>, <c>Cact</c> type-95/14
/// purchase pads, and <c>Cfun</c> tank-queue timers from a mission file, executes the RPNS
/// purchase scripts through <see cref="RpnsScriptVm"/>, routes op 60 (<c>func_8006158C</c>) into
/// <see cref="CsacUnitSpawner.ApplyCommandById"/>, and routes op 56 (<c>cmd 0x7A</c>) pad-enable
/// commands (<c>func_80031004</c>).
/// </summary>
/// <remarks>
/// A pad buys one unit at a time, not one per mission. The four dreadnought scripts of CONFT.MIS
/// latch their offer in a <c>gScriptVmVars</c> word (<c>ScriptVars[18]</c> at pool 0x63F for Cact 47,
/// <c>[20]</c> at 0x65F for Cact 51, <c>[19]</c>/<c>[21]</c> at 0x67F/0x69F for the P2 sides):
/// <c>push 1; push latch; op 32</c> stores exactly 1 (80069D68.c:240-241), and the gate is
/// <c>op 37</c> = <c>a = (b &lt; a)</c> (80069D68.c:340-341) with <c>a = 1</c>, so a stored 1 refuses
/// the next attempt (the else arm stores 73 through op 30, <c>gGameSession[a + 0x39] = b</c>,
/// 80069D68.c:234-235, with a = 3, i.e. session word 60: the port's <c>SfxPurchaseDenied</c>).
/// Nothing in the RPNS pool raises that word back -
/// the Cact record's second script slot does: the unit the pad queues (Csac 7/8/57/6) carries a
/// retire script that stores 0 in the same word (pool 0x6CB / 0x6E3 / 0x6BF / 0x6D7) and pays 5 to
/// the opposing score words. <c>gRetireEntity</c> runs the entity's +0x98 script through
/// <c>gInterpretEntityScript</c> (8004D958.c:54); that +0x98 word is the record's second script slot,
/// the same word the loader fills from request +0x24/+0x28 (the zone loader documents the request's
/// +0x24 word as the script it stores at node +0x18, gLoadMapZone.c:95). So the pad re-arms only when
/// its bought unit is destroyed - never on a timer and never by the Cfun blob.
/// </remarks>
public sealed class PurchasePadSystem
{
    private const uint TagShoc = 0x53484F43u;
    private const uint TagShdr = 0x53484452u;
    private const uint TagSdat = 0x53444154u;
    private const uint TagFill = 0x46494C4Cu;
    private const uint TagCact = 0x43616374u;
    private const uint TagCsac = 0x43736163u;
    private const uint TagCfun = 0x4366756Eu;
    private const uint TagTact = 0x74414354u;
    private const uint TagTfun = 0x7446554Eu;
    private const uint TagText = 0x74455854u;
    private const int SectorStride = 0x6000;

    /// <summary>Number of entries of the pending-message table D_800A2090 (16 bits of D_8009F7A8, 8004D9EC.c:52-53).</summary>
    public const int PendingCommandSlots = 16;

    /// <summary>Timer a pending message receives, in frame ticks (8004D9EC.c:66, 8004DB74.c:42).</summary>
    public const int PendingCommandPeriod = 600;

    private readonly List<PurchasePad> _pads = new();
    private readonly List<PurchasePad> _activeMapZones = new();
    private readonly Dictionary<int, PurchasePad> _padsById = new();
    private readonly List<ScriptTimerEntry> _timers = new();
    private readonly byte[] _timerBytecode;
    private readonly CsacUnitSpawner? _spawner;
    private readonly EntityWorld _entityWorld;

    // The four entry slots of obj+0x0C per entity (keyed weakly: a swept entity leaves no trace)
    // and the 16-message table D_800A2090 of gEnqueuePendingMessage (8004D9EC.c:52-68).
    private readonly ConditionalWeakTable<LiveEntity, EntityCommandQueue> _commandQueues = new();
    private readonly PendingEntityCommand[] _pendingCommands = new PendingEntityCommand[PendingCommandSlots];

    /// <summary>Extracted RPNS bytecode pool.</summary>
    public RpnsPool Pool { get; }

    /// <summary>Mutable VM state (scores in GameSession[25/26], unit counts in [27..30], tank queues in ScriptVars).</summary>
    public RpnsVmState VmState { get; }

    /// <summary>All purchase pads loaded from the mission.</summary>
    public IReadOnlyList<PurchasePad> Pads => _pads;

    /// <summary>Live map-zone nodes in load order. Retail prepends, so the walk reads them in reverse.</summary>
    public IReadOnlyList<PurchasePad> ActiveMapZones => _activeMapZones;

    /// <summary>All <c>Cfun</c> script timers loaded from the mission.</summary>
    public IReadOnlyList<ScriptTimerEntry> Timers => _timers;

    public PurchasePadSystem(
        RpnsPool pool,
        RpnsVmState? vmState = null,
        CsacUnitSpawner? spawner = null,
        IEnumerable<PurchasePad>? pads = null,
        IEnumerable<ScriptTimerEntry>? timers = null,
        byte[]? timerBytecode = null,
        EntityWorld? world = null,
        RetailRandom? random = null)
    {
        ArgumentNullException.ThrowIfNull(pool);
        Pool = pool;
        VmState = vmState ?? new RpnsVmState();
        _spawner = spawner;
        _timerBytecode = timerBytecode ?? Array.Empty<byte>();
        Random = random ?? spawner?.Random ?? new RetailRandom();

        var entityWorld = world ?? new EntityWorld();
        _entityWorld = entityWorld;
        if (pads is not null)
        {
            foreach (var pad in pads)
            {
                _pads.Add(pad);
                _padsById[pad.RecordId] = pad;
                if (pad.Kind == PurchasePadKind.TriggerAttachment)
                    pad.SpawnAttachment(entityWorld, this);
                else if (pad.Kind == PurchasePadKind.MapZone && !pad.Released)
                    _activeMapZones.Add(pad);
            }
        }
        if (timers is not null)
            _timers.AddRange(timers);

        // Wire op 60 (func_8006158C) -> CsacUnitSpawner.ApplyCommandById
        var prevSpawner = VmState.OnSpawnerCommandById;
        VmState.OnSpawnerCommandById = (id, cmd, arg2) =>
        {
            _spawner?.ApplyCommandById(id, cmd, arg2);
            prevSpawner?.Invoke(id, cmd, arg2);
        };

        // Wire op 61 (gSendSpawnerCommandByGroup, 80061600.c:55-61 -> func_800614BC):
        // compares each registered spawner's tACT +0x08 +0x1D group byte (80060E74.c:144).
        var prevSpawnerGroup = VmState.OnSpawnerCommandByGroup;
        VmState.OnSpawnerCommandByGroup = (group, cmd, arg2) =>
        {
            if (_spawner is not null)
            {
                foreach (var slot in _spawner.Slots)
                {
                    if (slot.Record.U8(0x1D) == group)
                        CsacUnitSpawner.ApplyCommand(slot, cmd, arg2);
                }
            }
            prevSpawnerGroup?.Invoke(group, cmd, arg2);
        };

        // gSendEntityCommand (8004DA84.c:81-87) stores the pair in the addressed entity's obj +0x0C
        // slots whatever the kind. The entry pass of func_8004CECC applies every kind for every live
        // entity, so the tag/group/team walks store for all of them; the IEntityCommandTarget classes
        // keep the same queue object their own tick consumers read (linked-prop variant dispatch,
        // attack scheduler, pad message 6).

        // RPNS op 56 (8004DC64.c:46-62): map zones, timers and the no-op bypass the entity list.
        var prevTag = VmState.OnCommandByTag;
        VmState.OnCommandByTag = (tag, op, arg) =>
        {
            if (op == 0x7C)
                ApplyMapZoneCommand(tag, arg);
            else if (op == 0x7E)
                // gSendCommandByTag.c:50-52: kind 0x7E forwards (arg0, 0x7E, value) straight to
                // gSetScriptTimerCount (func_8004953C), never to the entity list.
                SetScriptTimerCount(tag, op, arg);
            else if (op != 0x69)
            {
                // Scripts can run during dispatch; keep the iteration stable across callbacks.
                foreach (var entity in entityWorld.Units.ToArray())
                {
                    if (entity.RuntimeId == 0 || entity.RecordId != tag) continue;

                    switch (op)
                    {
                        case 0x7A when entity is PurchasePad.AttachmentEntity:
                            // gSendEntityCommand stores the pair in the pad's four +0x0C slots
                            // (8004DA84.c:57-63) whatever the kind; the enable/disable itself runs
                            // in the next frame's message 6 (gDispatchTriggerAttachmentEntity.c:123-126
                            // -> gProcessTriggerEntityCommands.c:52-84, todo 204).
                            SendEntityCommand(entity, op, arg);
                            break;
                        case 0x3D:
                            // gSendEntityCommand(entity, 0x3D, arg, 1) stores the pair in the
                            // entity's entry slots (8004DA84.c:57-68); the retire happens on the
                            // entry pass of func_8004CECC (8004CECC.c:108-114), never nested in
                            // the script that issued the command.
                            SendEntityCommand(entity, op, arg);
                            break;
                        default:
                            // 8004DC64.c:58-62: every other kind goes to the matching entity's slots.
                            SendEntityCommand(entity, op, arg);
                            break;
                    }
                }
            }
            prevTag?.Invoke(tag, op, arg);
        };

        // RPNS op 57 (80069D68.c:389-391 -> gSendCommandByGroup, func_8004DD68): every listed
        // entity whose group byte (+0x17) matches receives gSendEntityCommand(entity, kind, value, 1)
        // (8004DD68.c:42-46).
        var prevGroup = VmState.OnCommandByGroup;
        VmState.OnCommandByGroup = (group, kind, value) =>
        {
            if (entityWorld is { } units)
            {
                foreach (var entity in units.Units.ToArray())
                {
                    if (entity.RuntimeId == 0) continue;
                    int entityGroup = entity is IEntityCommandTarget target
                        ? target.CommandGroup
                        : EntityCommandDispatch.GroupOf(entity);
                    if (entityGroup == group)
                        SendEntityCommand(entity, kind, value);
                }
            }
            prevGroup?.Invoke(group, kind, value);
        };
    }

    // 80031BEC.c:48-60: only the first still-linked node with this id receives the command.
    private void ApplyMapZoneCommand(int id, int mode)
    {
        for (int index = _activeMapZones.Count - 1; index >= 0; index--)
        {
            var node = _activeMapZones[index];
            if (node.MapZoneCommandTag != id) continue;
            switch (mode)
            {
                case 0:
                    node.Flags |= 0x10;
                    break;
                case 1:
                    node.MapZoneTimer = 0;
                    node.Flags = (byte)(node.Flags & ~0x10);
                    break;
                default:
                    node.MapZoneReleasePending = true;
                    break;
            }
            return;
        }
    }

    /// <summary>
    /// gSetScriptTimerCount (func_8004953C, <c>gSetScriptTimerCount.c:34-41</c>): only the exact
    /// kind 0x7E writes the addressed timer's repeat count, storing the full signed value and
    /// leaving every other field of the entry untouched. The PS1 original performs no index
    /// bounds check; the port addresses only valid entries of the live table and does not infer
    /// out-of-bounds behaviour.
    /// </summary>
    internal void SetScriptTimerCount(int index, int kind, int value)
    {
        if (kind != 0x7E) // gSetScriptTimerCount.c:39
            return;
        if ((uint)index >= (uint)_timers.Count)
            return;
        _timers[index].Count = value; // gSetScriptTimerCount.c:40
    }

    /// <summary>Unlinks the indexed MapZone, retaining its mission record and last observation.</summary>
    /// <returns>True when the released node was the head, ending this frame's walk.</returns>
    public bool ReleaseMapZoneAt(int index)
    {
        // 80031DE8.c:176-184,201-204: releasing the head makes prev null and ends the walk.
        var node = _activeMapZones[index];
        _activeMapZones.RemoveAt(index);
        node.MapZoneReleasePending = false;
        node.Released = true;
        return index == _activeMapZones.Count;
    }

    /// <summary>
    /// Loads the <c>RPNS</c> pool, all type-95 and type-14 purchase pads, and all <c>Cfun</c>
    /// script timers directly from a PS1 mission (<c>.MIS</c>) file.
    /// </summary>
    public static PurchasePadSystem? LoadFromMission(
        ReadOnlySpan<byte> missionBytes,
        CsacUnitSpawner? spawner = null,
        RpnsVmState? vmState = null,
        RetailRandom? random = null,
        EntityWorld? world = null,
        Func<int, int, int, int>? groundHeight = null,
        Action<int>? registerSpawner = null,
        Action<int>? loadActor = null)
    {
        var pool = RpnsPool.Extract(missionBytes);
        if (pool is null)
            return null;

        var rng = random ?? spawner?.Random ?? new RetailRandom();
        if (vmState is null)
        {
            vmState = new RpnsVmState();
            vmState.InitRetailRandomState(rng); // 80069B58.c:47-54
        }
        // gInitializeMissionModule clears D_800A8540 even when the caller supplies VM state.
        Array.Clear(vmState.MissionTable);

        // The node timers of 800319D4.c:142 draw from the loaders' shared generator, which is kept on
        // the constructed system so the scene uses the exact same RNG state without replaying draws.
        int zoneDraws = 0;
        var pads = new List<PurchasePad>();
        var timers = new List<ScriptTimerEntry>();
        byte[] timerBytecode = Array.Empty<byte>();

        for (int off = 0; off + 0x30 <= missionBytes.Length; off += 4)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[off..]) != TagShoc ||
                BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 0x10)..]) != TagShdr)
            {
                continue;
            }

            uint tag = BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 0x18)..]);
            if (tag == TagCsac)
            {
                // 80024EC8.c:108–202: dispatch Csac and Cact/Cfun in stream order on the same RNG.
                registerSpawner?.Invoke(off);
                continue;
            }
            if (tag != TagCact && tag != TagCfun)
                continue;

            int headerLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 4)..]);
            uint reqId = BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 0x1C)..]);

            // gCreateModuleAssetFromHeader.c:74-83: every non-Csac request runs the two
            // NUL-terminated load scripts inlined in its header - the first at +0x38, and
            // only when the first returns a non-zero low byte does it run the second at
            // +0x38 + the +0x30 length and allocate/build the record's asset (when the low
            // byte is 0, it jumps to done without allocating or running the second script).
            // CONFT.MIS Cact 12 (SHOC 0x181F80) carries `80 84 1f ... 80 83 1f ...` there, zeroing
            // countdowns 2..6 and 9 that the Cfun trigger scripts test (e.g. T27/T29).
            // Only Cact and Cfun requests are walked beyond this point. Verified across the five
            // PA missions (CONFT/OVMP/SLIM/JOKE/HK): every other non-Csac tag's second script is
            // the single NUL byte `00` (empty), and its first script - when not empty - is a pure
            // comparison expression containing no store opcode (0x1d/0x1f). Skipping those tags
            // is therefore behaviourally identical to the C, which walks the same two scripts.
            if (headerLen > 0x38 && off + headerLen <= missionBytes.Length)
            {
                var loadRegion = missionBytes.Slice(off + 0x38, headerLen - 0x38);
                int status = RpnsScriptVm.Execute(loadRegion, vmState, arg1: 0, arg2: -1);
                if ((status & 0xFF) == 0)
                    continue;

                int second = BinaryPrimitives.ReadInt32LittleEndian(missionBytes[(off + 0x30)..]);
                if ((uint)second < (uint)loadRegion.Length)
                    RpnsScriptVm.Execute(loadRegion[second..], vmState, arg1: 0, arg2: -1);
            }

            // gLoadActorChunk: a Cact request whose load scripts passed spawns its actor here, in
            // archive order (gCreateModuleAssetFromHeader.c:74-83). The caller places the actors it
            // owns (the Sky Captain) by the request's SHOC offset.
            if (tag == TagCact) loadActor?.Invoke(off);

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
            int pktEnd = Math.Min(missionBytes.Length, pkt + (int)BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(pkt + 4)..]));

            if (tag == TagCfun)
            {
                int tfun = -1, text = -1;
                for (int q = pkt + 20; q + 12 <= pktEnd; q += 4)
                {
                    uint sub = BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[q..]);
                    if (sub == TagTfun && BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(q + 8)..]) == reqId)
                        tfun = q;
                    else if (sub == TagText && BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(q + 8)..]) == reqId)
                        text = q;
                }
                if (tfun >= 0 && text >= 0)
                {
                    // gLoadScriptTimers (80049420.c:79-81) overwrites gScriptTimerTicks and
                    // gScriptTimerCount (D_8009F770/D_8009F774) before scaling entries: every
                    // accepted Cfun load publishes its own entry table together with its tEXT
                    // buffer, replacing the previous request's publication instead of appending
                    // to it. gTickScriptTimers (80049564.c:44-45) reads only that pair. The walk
                    // and the random draws above still run for superseded requests.
                    timers.Clear();
                    timerBytecode = Array.Empty<byte>();
                    int fsize = (int)BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(tfun + 4)..]);
                    int tsize = (int)BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(text + 4)..]);
                    if (text + 12 <= missionBytes.Length && tsize >= 12 && text + tsize <= missionBytes.Length)
                        timerBytecode = missionBytes.Slice(text + 12, tsize - 12).ToArray();
                    int count = (fsize - 12) / 20;
                    for (int i = 0; i < count; i++)
                    {
                        int e = tfun + 12 + i * 20;
                        if (e + 20 > missionBytes.Length) break;
                        int entryCount = BinaryPrimitives.ReadInt32LittleEndian(missionBytes[e..]);
                        int rawPeriod = BinaryPrimitives.ReadInt32LittleEndian(missionBytes[(e + 4)..]);
                        // gLoadScriptTimers (80049420.c:85-92): multiply raw period by 5;
                        // negative product sets period = remaining = |t|, non-negative sets
                        // remaining = (uint)func_80019668() % (uint)period (overwriting raw +0x08).
                        int scaled = rawPeriod * 5;
                        int period;
                        int remaining;
                        if (scaled < 0)
                        {
                            period = -scaled;
                            remaining = -scaled;
                        }
                        else if (scaled > 0)
                        {
                            period = scaled;
                            remaining = (int)((uint)rng.Next() % (uint)period);
                        }
                        else
                        {
                            period = 0;
                            remaining = 0;
                        }
                        // 80049420.c:77,93-94 & 80019C38.c:60: retail adds r2 (tEXT payload base = text + 12)
                        // to trigger/action offsets to form RAM pointers. Since _timerBytecode starts at
                        // text + 12, these raw offsets already index _timerBytecode directly.
                        int triggerOffset = BinaryPrimitives.ReadInt32LittleEndian(missionBytes[(e + 12)..]);
                        int actionOffset = BinaryPrimitives.ReadInt32LittleEndian(missionBytes[(e + 16)..]);
                        timers.Add(new ScriptTimerEntry(entryCount, period, remaining, triggerOffset, actionOffset));
                    }
                }
                continue;
            }

            // Cact header: script offsets at +0x24, +0x28, +0x2C
            int s0 = (int)BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 0x24)..]);
            int s1 = (int)BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 0x28)..]);
            int s2 = (int)BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(off + 0x2C)..]);
            for (int q = pkt + 20; q + 12 <= pktEnd; q += 4)
            {
                if (BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[q..]) != TagTact ||
                    BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(q + 8)..]) != reqId)
                {
                    continue;
                }

                int tlen = (int)BinaryPrimitives.ReadUInt32LittleEndian(missionBytes[(q + 4)..]);
                if (tlen < 0x20 || q + tlen > missionBytes.Length)
                    break;
                var src = missionBytes.Slice(q + 8, tlen - 8);
                int recordId = BinaryPrimitives.ReadUInt16LittleEndian(src);
                byte entityType = src[4];
                if (entityType != 95 && entityType != 14)
                    break;
                int wx = BinaryPrimitives.ReadInt32LittleEndian(src[8..]);
                int wz = BinaryPrimitives.ReadInt32LittleEndian(src[16..]);
                int sourceY = BinaryPrimitives.ReadInt32LittleEndian(src[12..]);

                // Only an offset outside the RPNS pool drops the record (todo 203): both loaders
                // install a record whose script is empty (gLoadMapZone.c:110-143,
                // gInitTriggerAttachmentEntity.c:100-158) and draw one func_80019668() value per
                // installed record. A record whose +0x24 word points at a zero byte runs that byte as
                // an empty script that returns at once - the queued offset is rebased by the pool base
                // before the tag switch (gLoadQueuedAssets.c:145), so node->script is never 0 and the
                // non-zero test of gTestMapZoneTrigger.c:106 passes.
                // Retail has no range test at all (gLoadMapZone.c:115 stores obj->f24 as it stands,
                // gLoadActorChunk.c:145-165 spawns a type-0x0E definition as it stands), so this guard
                // only covers a corrupt mission in which retail would keep a wild node->script pointer.
                // The 15 shipped missions never exercise it (todo 158 census): all 836 type-95/14
                // records have +0x24 inside the pool, and every Cact request carries exactly one tACT
                // record, so break and continue install the same pads either way.
                if ((uint)s0 >= (uint)pool.Length)
                    break;

                if (entityType == 95 && src.Length >= 0x1E)
                {
                    int rank = SurfaceRank(unchecked((sbyte)src[0x1A]));
                    int wy = groundHeight?.Invoke(wx, wz, rank) ?? sourceY;
                    // 800319D4.c:134-138: extents halved, then << 4 in 80031C74.c:86,92,98
                    short rawZ = BinaryPrimitives.ReadInt16LittleEndian(src[0x14..]);
                    short rawX = BinaryPrimitives.ReadInt16LittleEndian(src[0x16..]);
                    short rawY = BinaryPrimitives.ReadInt16LittleEndian(src[0x18..]);
                    byte flags = src[0x1B];
                    short targetId = BinaryPrimitives.ReadInt16LittleEndian(src[0x1C..]);
                    pads.Add(new PurchasePad(
                        recordId, PurchasePadKind.MapZone,
                        MapZoneCoordinate(wx), MapZoneCoordinate(wy), MapZoneCoordinate(wz),
                        (rawX / 2) << 4, (rawY / 2) << 4, (rawZ / 2) << 4,
                        flags, targetId, matchSelector: 2,
                        s0, s2, mapZoneCommandTag: (int)reqId)
                    {
                        // 800319D4.c:142: node->t16 (u16) = func_80019668() & 0xFF, in record order.
                        MapZoneTimer = (ushort)(rng.Next() & 0xFF),
                    });
                    zoneDraws++;
                }
                else if (entityType == 14 && src.Length >= 0x2C)
                {
                    int rank = SurfaceRank(BinaryPrimitives.ReadInt16LittleEndian(src[0x26..]));
                    int wy = groundHeight?.Invoke(wx, wz, rank) ?? sourceY;
                    // 80030DE0.c:111-115: radius = unk24 << 4, flags = unk28, sel = unk29, val = unk2A
                    short rawRadius = BinaryPrimitives.ReadInt16LittleEndian(src[0x24..]);
                    int radius = rawRadius << 4;
                    byte flags = src[0x28];
                    byte selector = src[0x29];
                    short matchVal = BinaryPrimitives.ReadInt16LittleEndian(src[0x2A..]);
                    pads.Add(new PurchasePad(
                        recordId, PurchasePadKind.TriggerAttachment,
                        wx, wy, wz,
                        radius, radius, radius,
                        flags, matchVal, selector,
                        s0, s2, retireScriptOffset: s1, pairTestWord: rawRadius)
                    {
                        SourceTeam = src[0x1C],
                        SourceGroup = src[0x1D],
                        SourceHealth = BinaryPrimitives.ReadInt16LittleEndian(src[0x18..]),
                    });
                }
                break;
            }
        }

        var system = new PurchasePadSystem(pool, vmState, spawner, pads, timers, timerBytecode, world, random: rng)
        {
            ZoneLoadDraws = zoneDraws,
        };
        return system;
    }

    // 800319D4.c:117–132 stores signed halfwords; the scan and the box shift them back to world units.
    private static int MapZoneCoordinate(int value) => unchecked((short)(value >> 8)) << 8;

    // Both loaders select the same gQuerySurfaceHeight mode (800319D4.c:121-132, 80030DE0.c:139-150).
    private static int SurfaceRank(int surfaceType) => surfaceType switch { 0 => -1, 1 => -2, _ => surfaceType - 2 };

    /// <summary>Looks up a loaded purchase pad by its <c>Cact</c> record id.</summary>
    public PurchasePad? FindPad(int recordId) =>
        _padsById.TryGetValue(recordId, out var pad) ? pad : null;

    /// <summary>
    /// Copies the live score and total words from <see cref="MatchScore"/> into the VM's session bank.
    /// Both are updated directly on capture in retail (<c>8002D1A0.c:213-230</c>).
    /// </summary>
    public void SyncFromMatchScore(MatchScore score)
    {
        ArgumentNullException.ThrowIfNull(score);
        VmState.GameSession[RpnsVmState.SessionScoreP1] = score.Score[0];
        VmState.GameSession[RpnsVmState.SessionScoreP2] = score.Score[1];
        VmState.GameSession[31] = score.Total[0];
        VmState.GameSession[32] = score.Total[1];
    }

    /// <summary>
    /// Copies scores (<c>gGameSession[25/26]</c>, +0x64) and totals (<c>gGameSession[31/32]</c>,
    /// +0x7C) back into <see cref="MatchScore"/> after script execution (<c>8002D1A0.c:218-230</c>).
    /// </summary>
    public void SyncToMatchScore(MatchScore score)
    {
        ArgumentNullException.ThrowIfNull(score);
        score.Score[0] = VmState.GameSession[RpnsVmState.SessionScoreP1];
        score.Score[1] = VmState.GameSession[RpnsVmState.SessionScoreP2];
        score.Total[0] = VmState.GameSession[31];
        score.Total[1] = VmState.GameSession[32];
    }

    /// <summary>
    /// Copies Sky Captain <see cref="DroneStrategy.Glob"/> strategy and build-order words
    /// (<c>D_8009FA94+0x4C, +0x84, +0x88, +0x9C..+0xE0</c>, <c>800336DC.c:62-82</c>) into
    /// <see cref="RpnsVmState.GameSession"/> so retail <c>Cfun</c> script timers (e.g.,
    /// <c>CONFT.MIS</c> T0/T1/T5/T6/T32..T39) can drain the build-order words at
    /// <c>+0xB0..+0xDC</c> (indices 44..55) into <see cref="CsacUnitSpawner"/>. Score words
    /// (<c>+0x64/+0x68/+0x7C/+0x80</c>) are synced by <see cref="SyncFromMatchScore"/>. The P2 unit
    /// counts (<c>+0x74/+0x78</c>, indices 29/30) need no copy: <see cref="DroneStrategy.Glob.BindSessionBank"/>
    /// makes them the same storage, as in retail. The P1 counts (indices 27/28) have no native writer
    /// and stay owned by the RPNS scripts.
    /// </summary>
    public void SyncFromEconomy(DroneStrategy.Glob economy)
    {
        ArgumentNullException.ThrowIfNull(economy);
        var s = VmState.GameSession;
        if (s.Length <= 56) return;
        s[19] = economy.S4C;                          // +0x4C
        s[33] = economy.F84;                          // +0x84
        s[34] = economy.F88;                          // +0x88
        s[39] = economy.F9C;                          // +0x9C
        for (int i = 0; i < 4; i++) s[40 + i] = economy.A0[i]; // +0xA0..+0xAC
        s[44] = economy.FB0;                          // +0xB0
        s[45] = economy.FB4;                          // +0xB4
        s[46] = economy.FB8;                          // +0xB8
        s[47] = economy.FBC;                          // +0xBC
        for (int i = 0; i < 4; i++)
        {
            s[48 + i * 2] = economy.C[i][0];          // +0xC0 + i*8
            s[49 + i * 2] = economy.C[i][1];          // +0xC4 + i*8
        }
        s[56] = economy.FE0;                          // +0xE0
    }

    /// <summary>
    /// Copies <see cref="RpnsVmState.GameSession"/> strategy and build-order words back into
    /// <see cref="DroneStrategy.Glob"/> after <c>Cfun</c> timers and RPNS scripts run (for instance,
    /// after <c>CONFT.MIS</c> timers zero <c>GameSession[44..55]</c> upon queuing unit spawns).
    /// </summary>
    public void SyncToEconomy(DroneStrategy.Glob economy)
    {
        ArgumentNullException.ThrowIfNull(economy);
        var s = VmState.GameSession;
        if (s.Length <= 56) return;
        economy.S4C = s[19];
        economy.F84 = s[33];
        economy.F88 = s[34];
        economy.F9C = s[39];
        for (int i = 0; i < 4; i++) economy.A0[i] = s[40 + i];
        economy.FB0 = s[44];
        economy.FB4 = s[45];
        economy.FB8 = s[46];
        economy.FBC = s[47];
        for (int i = 0; i < 4; i++)
        {
            economy.C[i][0] = s[48 + i * 2];
            economy.C[i][1] = s[49 + i * 2];
        }
        economy.FE0 = s[56];
    }

    /// <summary>
    /// The <c>0x7A</c> arm of the pad command consumer (<c>gProcessTriggerEntityCommands.c:65-78</c>,
    /// the message-6 pass <see cref="ProcessPadCommands"/> runs):
    /// <paramref name="arg"/> == 0 disables the pad (sets bit 0x10); <paramref name="arg"/> != 0
    /// enables it (clears bit 0x10) and, if bit 0x20 is set, executes its slot-2 script
    /// (outpost capture cost-30 deduction and turret/helipad activation in <c>CONFT.MIS</c>).
    /// </summary>
    public void ApplyPadCommand7A(PurchasePad pad, int arg)
    {
        ArgumentNullException.ThrowIfNull(pad);
        if (pad.IsRetired) return;
        if (arg != 0)
        {
            byte oldFlags = pad.Flags;
            pad.Flags = (byte)(oldFlags & ~0x10);
            if ((oldFlags & 0x20) != 0 && (uint)pad.Script2Offset < (uint)Pool.Length && Pool.Bytes[pad.Script2Offset] != 0)
            {
                RpnsScriptVm.Execute(Pool.Slice(pad.Script2Offset), VmState, arg1: 0, arg2: -1);
            }
        }
        else
        {
            pad.Flags = (byte)(pad.Flags | 0x10);
        }
    }

    /// <summary>
    /// gProcessTriggerEntityCommands (<c>gProcessTriggerEntityCommands.c:52-84</c>): the message-6
    /// consumer of a type-14 pad's four <c>+0x0C</c> slots. It reads slot <c>i</c> until a free slot,
    /// applies <c>0x78</c> (<c>unkA2 = arg</c>, :66-67), <c>0x79</c> (<c>unkA1 = arg</c>, :68-69) and
    /// <c>0x7A</c> (:70-79, <see cref="ApplyPadCommand7A"/>), consumes each applied pair with
    /// gRemoveEntityCommand (func_8002A5B4) without advancing the cursor (:82) and leaves any other
    /// kind queued (:80-81).
    /// </summary>
    /// <param name="entity">The <see cref="PurchasePad.AttachmentEntity"/> whose message 6 ran.</param>
    internal void ProcessPadCommands(PurchasePad.AttachmentEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var queue = CommandQueueOf(entity);
        int index = 0;
        while (index < queue.Count)
        {
            var (op, arg) = queue[index];
            switch (op)
            {
                case 0x78:
                    entity.Pad.TargetId = unchecked((short)arg);   // self->unkA2 = arg
                    break;
                case 0x79:
                    entity.Pad.MatchSelector = arg;                // self->unkA1 = arg
                    break;
                case 0x7A:
                    ApplyPadCommand7A(entity.Pad, arg);
                    break;
                default:
                    index++;
                    continue;
            }
            queue.RemoveAt(index);                                     // func_8002A5B4, slot i re-read
        }
    }

    // gDispatchTriggerAttachmentEntity.c:123-126: the message 6 of every type-14 entity consumes its
    // +0x0C slots. Retail broadcasts message 6 over the culled table D_800A8F90 (800271A4.c:180),
    // which the cull of 8004DF28.c:113-143 rebuilt from D_8009FA40 in that same frame, so a pad the
    // distance test of :142 dropped does not consume its slots. The port walks that set
    // (EntityWorld.Active) here for the pad class, in table order; a pad outside the range keeps its
    // pairs queued for a later frame. The phase sits after the pad phase's score sync and before the
    // pad scripts, so an enable still lands on the frame after the command was sent and a slot-2
    // capture script that debits gGameSession[25] is not overwritten by the sync.
    public void StepPadCommandSlots()
    {
        // D_800A8F90 is this frame's membership; a snapshot keeps the walk stable when a slot-2
        // capture script spawns or retires an entity.
        foreach (var active in _entityWorld.Active.ToArray())
        {
            if (active is not PurchasePad.AttachmentEntity entity || entity.RuntimeId == 0)
                continue;
            entity.PadPhaseMessage = true;
            entity.HandleMessage(6, _entityWorld, null);
            entity.PadPhaseMessage = false;
        }
    }

    private IReadOnlyList<ICsacNodeId?> _targetCandidates = Array.Empty<ICsacNodeId?>();

    /// <summary>
    /// A read-only snapshot of the candidate table D_800A8F90 the map-zone scan of 80031DE8.c:119-144
    /// walks (<c>gCommandListHead.count</c> / <c>targets[]</c>), null entries skipped. The owning scene
    /// publishes <see cref="EntityWorld.Active"/> here each frame through
    /// <see cref="SyncTargetCandidates"/>; the walker entity D_8009FA58[0] can be listed as well
    /// (func_80031DE8 tests it as a node of node id -1, never as a candidate). Reading this property
    /// returns an isolated read-only snapshot when backed by the internal per-frame buffer, so callers
    /// holding the table are unaffected by subsequent frame rebuilds or
    /// <see cref="AddTargetCandidate"/> mutations; caller-assigned tables are returned as assigned.
    /// </summary>
    public IReadOnlyList<ICsacNodeId?> TargetCandidates
    {
        get => ReferenceEquals(_targetCandidates, _syncedCandidates)
            ? (_syncedCandidates.Count == 0 ? Array.Empty<ICsacNodeId?>() : Array.AsReadOnly(_syncedCandidates.ToArray()))
            : _targetCandidates;
        set => _targetCandidates = value;
    }

    /// <summary>
    /// True when the frame must rebuild <see cref="TargetCandidates"/> from the active entities and
    /// <see cref="ExtraCandidates"/>: set again by <see cref="SyncTargetCandidates"/> and by
    /// <see cref="AddTargetCandidate"/>, cleared when a caller assigns the table itself (the retail
    /// scan reads gCommandListHead.count every frame, 80031DE8.c:119, so a stale one is never walked).
    /// </summary>
    public bool TargetCandidatesStale { get; set; } = true;

    /// <summary>
    /// True while a caller keeps its own D_800A8F90 in <see cref="TargetCandidates"/> (a test scene
    /// that supplies the table); the frame then does not rewrite it from the active entities.
    /// </summary>
    public bool OwnsTable { get; set; }

    /// <summary>
    /// Further candidates of the scan D_800A8F90 that no loader can produce yet (a Csac unit spawned
    /// from a Csac template of the port), appended after the active entities and never dropped, unlike
    /// the per-frame active list.
    /// </summary>
    public List<ICsacNodeId> ExtraCandidates { get; } = new();

    /// <summary>The empty, immutable list a scene exposes before its pads exist.</summary>
    public static IList<ICsacNodeId> ReadOnlyCandidates => Array.AsReadOnly(Array.Empty<ICsacNodeId>());

    /// <summary>
    /// Generator draws the loader spent on node timers (800319D4.c:142).
    /// </summary>
    public int ZoneLoadDraws { get; private init; }

    /// <summary>PRNG of the map-zone rescan jitter (<c>func_80019668() &amp; 0x3F</c>, 80031DE8.c:149).</summary>
    public RetailRandom Random { get; set; }

    private readonly List<ICsacNodeId?> _syncedCandidates = new();
    private readonly HashSet<ICsacNodeId> _seenCandidates = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Publishes the frame's D_800A8F90 as <see cref="TargetCandidates"/>: the active entities, the
    /// live player entities (which retail links into D_8009FA40 with flag 8 in 800579D4.c:207 so
    /// 8004DF28.c:142 / 8004E248.c:140 always include them in D_800A8F90), and whatever an owner
    /// added with <see cref="AddTargetCandidate"/>. Entities that do not expose the scan fields
    /// (<see cref="ICsacNodeId"/>) are empty slots, which the scan skips; duplicate references are
    /// omitted.
    /// </summary>
    public void SyncTargetCandidates(
        IReadOnlyList<LiveEntity>? active,
        IEnumerable<ICsacNodeId>? players = null)
    {
        if (OwnsTable) return;
        var list = _syncedCandidates;
        var seen = _seenCandidates;
        list.Clear();
        seen.Clear();
        if (active is not null)
        {
            for (int i = 0; i < active.Count; i++)
            {
                if (active[i] is ICsacNodeId candidate)
                {
                    if (seen.Add(candidate))
                        list.Add(candidate);
                }
                else
                {
                    list.Add(null);
                }
            }
        }
        if (players is not null)
        {
            foreach (var player in players)
            {
                if (player is not null && seen.Add(player))
                    list.Add(player);
            }
        }
        foreach (var extra in ExtraCandidates)
        {
            if (seen.Add(extra))
                list.Add(extra);
        }
        _targetCandidates = list;
        TargetCandidatesStale = false;
    }

    /// <summary>
    /// Selects the map-zone target for <paramref name="node"/> from the current candidate table
    /// without allocating a snapshot copy.
    /// </summary>
    public ICsacNodeId? SelectMapZoneTarget(PurchasePad node) =>
        SelectMapZoneTarget(node, _targetCandidates);

    /// <summary>
    /// Adds a candidate to the D_800A8F90 scan besides the active entities; a null entry is an empty
    /// slot of the retail table and is skipped by the scan.
    /// </summary>
    public void AddTargetCandidate(ICsacNodeId? candidate)
    {
        if (candidate is not null && !ExtraCandidates.Any(c => ReferenceEquals(c, candidate)))
        {
            ExtraCandidates.Add(candidate);
            if (!_targetCandidates.Any(c => ReferenceEquals(c, candidate)))
            {
                // Make the candidate visible to a scan that runs before the next frame rebuild.
                if (ReferenceEquals(_targetCandidates, _syncedCandidates))
                {
                    _syncedCandidates.Add(candidate);
                }
                else
                {
                    var list = new ICsacNodeId?[_targetCandidates.Count + 1];
                    for (int i = 0; i < _targetCandidates.Count; i++) list[i] = _targetCandidates[i];
                    list[^1] = candidate;
                    _targetCandidates = list;
                }
            }
        }
        TargetCandidatesStale = true;
    }

    /// <summary>
    /// Re-selects the cached target of a map zone out of the scan of 80031DE8.c:119-160, the same
    /// call the per-frame walk makes when the node's timer ran out. Rearms <see cref="PurchasePad.MapZoneTimer"/>
    /// from its existing u16 value with <c>+600 + (rand &amp; 0x3F)</c>; on a miss stores that value
    /// without subtracting <paramref name="delta"/>, and on a hit adds another <c>+600</c> and
    /// subtracts <paramref name="delta"/> (all wrapping in 16 bits, <c>asm/us/main.s:40447-40462</c>).
    /// </summary>
    public ICsacNodeId? RescanMapZoneTarget(PurchasePad node, int delta)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node.Kind != PurchasePadKind.MapZone) throw new ArgumentException($"{node.RecordId} is no map zone", nameof(node));
        if (node.Released || node.MapZoneReleasePending || !node.IsEnabled) return node.MapZoneTarget;
        var target = SelectMapZoneTarget(node, _targetCandidates);
        if (!ReferenceEquals(node.MapZoneTarget, target))
        {
            node.MapZoneTarget = target;
            if (target is not null) node.MapZoneTargetId = target.RecordId;
        }
        // 80031DE8.c:151-159 (asm/us/main.s:40447-40462): rearm from existing u16 timer with
        // +600 + (rand & 0x3F); miss stores and skips the second +600 and -= delta; hit adds
        // another +600 and subtracts delta, all in 16-bit unsigned arithmetic.
        ushort rearmed = unchecked((ushort)(node.MapZoneTimer + 0x258 + (Random.Next() & 0x3F)));
        if (target is null)
        {
            node.MapZoneTimer = rearmed;
            return null;
        }
        node.MapZoneTimer = unchecked((ushort)(rearmed + 0x258 - delta));
        return target;
    }

    /// <summary>
    /// Runs the script of a map zone whose box test fired (<c>func_80031C74</c>, 80031C74.c:106-108):
    /// <c>gInterpretEntityScript(node-&gt;script, 0, other-&gt;unk14 &amp; 0x7FFF, 0)</c>. The VM of the C
    /// node list is the same one the pads share, so a node the node list owned needs no separate VM.
    /// The script slot is the record's Cact slot 0, the request's +0x24 word (<c>gLoadMapZone.c:115</c>);
    /// a slot the port marks <see cref="NoScript"/> skips the call.
    /// </summary>
    public PurchaseResult FireMapZone(PurchasePad pad, ICsacNodeId target)
    {
        ArgumentNullException.ThrowIfNull(pad);
        ArgumentNullException.ThrowIfNull(target);
        int scoreSlot = ScoreSlotForTarget(target);
        int before = VmState.GameSession[scoreSlot];
        // 80031C74.c:106-115: a missing script only skips the VM call, not the box hit.
        // The script word is node+0x18 (asm/us/main.s:40283); node+0x1C is the cached target
        // (80031DE8.c:112-118), which is the word zeroed by the loader (gLoadMapZone.c:139).
        // Retail's non-zero test (gTestMapZoneTrigger.c:106) tests an absolute pointer: the queued
        // request's +0x24 word is rebased by the RPNS pool base before the tag switch
        // (gLoadQueuedAssets.c:145, gRegisterResourceWithBias.c:29) and the zone loader then copies
        // the rebased value into node->script (gLoadMapZone.c:115), so a raw offset of 0 becomes the
        // pool base and still runs the pool's first script (CONFT.MIS Cact 106). The port keeps the
        // raw offset, so only an offset the port has no script for is negative (<see cref="NoScript"/>).
        var result = pad.Script0Offset < 0
            ? new PurchaseResult(true, false, 0, before, before)
            : RunPadScript(pad.Script0Offset, target.RecordId, before, scoreSlot);
        // 80031C74.c:110-113: flag 1 retires a live non-player target after the script,
        // setting 0x04000000 (ResetFlag) before gRetireEntity.
        if ((pad.Flags & 1) != 0 && target.DispatchType != 1 && target is LiveEntity { RuntimeId: > 0 } entity)
        {
            entity.Flags |= LiveEntity.ResetFlag;
            LiveEntity.Retire(entity, _entityWorld);
        }
        pad.LastFire = result;
        return result;
    }

    /// <summary>
    /// The candidate scan of 80031DE8.c:119-144 over D_800A8F90: every entity with a positive id
    /// (:121), <c>candidate-&gt;nodeId == node-&gt;id</c> (:122) and a type other than 0x15 or 0x12 (:123-124);
    /// of those the nearest by the unsigned octile distance <c>dx + dy - min / 2</c> (:130-140). Null
    /// slots are empty table entries. The node id of a pad is its <see cref="PurchasePad.TargetId"/>
    /// (<c>node-&gt;id</c>, tACT +0x1C, 800319D4.c:137); node -1 never enters this scan (:100).
    /// </summary>
    public static ICsacNodeId? SelectMapZoneTarget(PurchasePad node, IReadOnlyList<ICsacNodeId?> candidates)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(candidates);
        ICsacNodeId? target = null;
        long bestDist = 0;
        foreach (var candidate in candidates)
        {
            if (candidate is null or PlayerTarget { IsDetached: true } or LiveEntity { RuntimeId: 0 }) continue;
            if (candidate.RecordId <= 0) continue;                         // :123
            if (candidate.NodeId != node.TargetId) continue;               // :124
            if (candidate.DispatchType is 0x15 or 0x12) continue;          // :125-126
            // Both candidate.X/Z and node.WorldX/Z are already in full world units
            // (retail stores node->x/y >> 8 in s16 at 800319D4.c:117-118 and shifts << 8 at :127,:130).
            long dx = Math.Abs((long)candidate.X - node.WorldX);           // :127-128
            long dy = Math.Abs((long)candidate.Z - node.WorldZ);           // :130-131
            long dist = dx + dy - Math.Min(dx, dy) / 2;                    // :133-137
            if (target is null || dist < bestDist)                         // :138-142
            {
                target = candidate;
                bestDist = dist;
            }
        }
        return target;
    }

    /// <summary>
    /// <c>gTestEntityFieldMatch</c> (<c>func_8002F8B8</c>, gTestEntityFieldMatch.c:58-130): compares one
    /// field of <paramref name="entity"/> (the entity message 10 carries) with <paramref name="value"/>.
    /// <list type="bullet">
    /// <item>selector 8: the kind (+0x16) with kind 0x12 reported as 1 (:65-70)</item>
    /// <item>selector 1: the kind (+0x16) (:72-74)</item>
    /// <item>selector 2: +0x14, and kind 0x15 fails before the compare (:76-81)</item>
    /// <item>selector 3: +0x17 (:83-85)</item>
    /// <item>selector 4: +0x18 (:87-89)</item>
    /// <item>selector 5: +0x18, with the value masked to <c>value &amp; (1 &lt;&lt; +0x18)</c> (:91-94)</item>
    /// <item>selector 7: no compare; true only for a kind-2 entity whose +0xC8 partner is a kind-0x12
    /// entity (:96-103)</item>
    /// </list>
    /// Selector 6 and the default leave the compared word unassigned in the decompilation (:105-108),
    /// so this port rejects them instead of guessing a value. On a match, <paramref name="filter"/>
    /// (unkA0 bit 2) walks the D_8009FA58 entries: a kind-1 entity only consults the slot holding
    /// itself, and any other consulted slot whose <c>unkAC-&gt;unk40</c> is non-zero fails the test
    /// (:111-126). Without a table, the contacting entity is the only slot the test can know.
    /// </summary>
    public static bool TestEntityFieldMatch(
        byte selector,
        short value,
        ICsacNodeId entity,
        IReadOnlyList<ICsacNodeId?>? playerSlots,
        bool filter)
    {
        ArgumentNullException.ThrowIfNull(entity);
        int val;
        switch (selector)
        {
            case 8:
                val = entity.DispatchType;
                if (val == 0x12) val = 1;
                break;

            case 1:
                val = entity.DispatchType;
                break;

            case 2:
                val = (ushort)entity.NodeId;
                if (entity.DispatchType == 0x15) return false;
                break;

            case 3:
                val = entity.Field17;
                break;

            case 4:
                val = entity.Field18;
                break;

            case 5:
                val = entity.Field18;
                value &= (short)(1 << val);
                break;

            case 7:
                return entity.DispatchType == 2 && entity.Partner is { } partner && partner.DispatchType == 0x12;

            default:
                return false;
        }

        if (val != value) return false;
        if (!filter) return true;

        // PORT CONVENIENCE, not retail: the C always walks the two D_8009FA58 slots. Production
        // callers pass the real table; this fallback exists so a test can drive the check without
        // one. It is reachable only when a caller omits the argument.
        if (playerSlots is null)
        {
            playerSlots = entity.DispatchType == 1
                ? new ICsacNodeId?[] { entity }
                : Array.Empty<ICsacNodeId?>();
        }

        foreach (var slot in playerSlots)
        {
            if (entity.DispatchType == 1 && !ReferenceEquals(entity, slot)) continue;
            if (slot is { Busy: true }) return false;
        }

        return true;
    }

    /// <summary>
    /// Tests <paramref name="target"/> against <paramref name="pad"/>'s retail trigger box and, on a
    /// hit, executes its RPNS script (<c>func_80031C74</c>, 80031C74.c:84-108): every axis needs
    /// <c>|node &lt;&lt; 8 - target| - target radius - (extent &lt;&lt; 4) &lt; 0</c>; a busy type-1 target is
    /// rejected when the node has flag 4 (:102); the script runs with <c>arg2 = target id &amp; 0x7FFF</c>.
    /// The caller owns the target choice (the candidate scan of 80031DE8.c:119-144 for a map zone).
    /// </summary>
    /// <param name="pad">The purchase pad to test.</param>
    /// <param name="target">The target the node carries (its candidate id, 80031DE8.c:126).</param>
    /// <param name="frameTime">Current frame counter (<c>D_8009FAA4</c>) for type-14 same-frame dedupe.</param>
    /// <param name="scoreSlot">Optional reporting override; otherwise select the score bank from the target record.</param>
    /// <param name="playerSlots">
    /// The two D_8009FA58 entries the flag-4 filter of <see cref="TestEntityFieldMatch"/> walks for a
    /// type-14 pad (<c>gPlayerEntities[0..1]</c>, 8002F8B8.c:116-125). Null when the caller has no
    /// table; the filter then only knows the contacting entity itself.
    /// </param>
    public PurchaseResult TryTriggerPad(
        PurchasePad pad,
        ICsacNodeId target,
        int frameTime = 0,
        int? scoreSlot = null,
        IReadOnlyList<ICsacNodeId?>? playerSlots = null)
    {
        ArgumentNullException.ThrowIfNull(pad);
        ArgumentNullException.ThrowIfNull(target);
        int reportingSlot = scoreSlot ?? ScoreSlotForTarget(target);
        int before = VmState.GameSession[reportingSlot];

        if (pad.IsRetired || !pad.IsEnabled)
            return new PurchaseResult(false, false, 0, before, before);

        // Zone occupancy alone does not spend: both entries reject a type-1 target while the contacted
        // player's own control-block special phase is off the L1 press edge. Type 95 (map zone):
        // gTestMapZoneTrigger.c:102 (`other->ptrAC->unk40 != 0` under flag bit 0x04) returns before the
        // script call at :106. Type 14 (trigger attachment): gDispatchTriggerAttachmentEntity.c:105-109
        // feeds ((unkA0 >> 2) & 1) into the gTestEntityFieldMatch.c:110-125 sweep of each D_8009FA58
        // entry's unkAC->unk40, and message 11 runs the contact and its script
        // (gApplyTriggerAttachmentContact.c:100-103). The phase comes from the player's own translated
        // pad word (gWeaponSlotInput.c:61-65, gDecodeButtonEdge.c:43-55, L1 = 0x02000000 at
        // gMapPadButtons.c:71); the map/view toggle word of gRunSessionFrame.c:186 is a different one.
        if (pad.Kind == PurchasePadKind.TriggerAttachment)
        {
            // Type 14 (gDispatchTriggerAttachmentEntity.c:104-109, message 10): the authored selector
            // and value (tACT +0x29/+0x2A) are tested against the contacting entity, and flag bit
            // 0x04 (unkA0 bit 2) enables the D_8009FA58 walk of 8002F8B8.c:111-126. There is no
            // wildcard: selector 2 compares +0x14 with the value as authored.
            if (!TestEntityFieldMatch(pad.MatchSelector, pad.TargetId, target, playerSlots, pad.RequiresWalkerMode))
                return new PurchaseResult(false, false, 0, before, before);
        }
        else
        {
            // Retail walker-mode gate of type 95: gTestMapZoneTrigger.c:102 rejects a type-1 entity
            // whose unkAC->unk40 != 0 when flag bit 0x04 is set. The type half of the C test
            // (other->unk16 == 1) applies to any type-1 entity, not only to the PlayerTarget.
            if (pad.RequiresWalkerMode && target.DispatchType == 1 && target.Busy)
                return new PurchaseResult(false, false, 0, before, before);

            // Target entity id match of a map zone: node->id (80031DE8.c:126).
            if (pad.TargetId != -1 && pad.MatchSelector == 2 && pad.TargetId != target.RecordId)
                return new PurchaseResult(false, false, 0, before, before);
        }

        // Type-14 same-frame dedupe (8003151C.c:115).
        if (pad.LastTriggerFrame == frameTime &&
            (pad.Flags & 0x04) != 0)
        {
            return new PurchaseResult(false, false, 0, before, before);
        }

        pad.LastTriggerFrame = frameTime;
        var result = RunPadScript(pad.Script0Offset, target.RecordId, before, reportingSlot);
        pad.LastFire = result;
        return result;
    }

    // CONFT.MIS player records 12 and 16 correspond to the two HUD score words
    // (gDrawInGameHud uses score[player->valuec1]). Keep P1 for non-player targets.
    private static int ScoreSlotForTarget(ICsacNodeId target) =>
        target.DispatchType == 1 && (target.RecordId & 0x7FFF) == 16
            ? RpnsVmState.SessionScoreP2 : RpnsVmState.SessionScoreP1;

    /// <summary>
    /// Runs a trigger script with <c>arg1 = 0</c> and <c>arg2 = target id &amp; 0x7FFF</c>
    /// (80031C74.c:108, 8003151C.c:115-122) and reports the session score slot and SFX around it.
    /// </summary>
    private PurchaseResult RunPadScript(int offset, int targetId, int before, int scoreSlot)
    {
        VmState.SessionPointerBank[RpnsVmState.PointerBankSfxSlot] = 0;
        RpnsScriptVm.Execute(Pool.Slice(Math.Max(0, offset)), VmState, arg1: 0, arg2: targetId & 0x7FFF);
        int sfx = VmState.SessionPointerBank[RpnsVmState.PointerBankSfxSlot];
        return new PurchaseResult(
            Triggered: true,
            Accepted: sfx == RpnsVmState.SfxPurchaseAccepted,
            SfxId: sfx,
            ScoreBefore: before,
            ScoreAfter: VmState.GameSession[scoreSlot]);
    }

    /// <summary>
    /// gSendEntityCommand (func_8004DA84, <c>8004DA84.c:21-69</c>) for one entity: the dispatch-type
    /// filter, the four kind/value entry slots at obj+0x0C, and the pending-message fallback of
    /// gEnqueuePendingMessage (func_8004D9EC, <c>8004D9EC.c:47-68</c>) when all four are occupied.
    /// </summary>
    /// <returns>True for immediate acceptance or a stored pair, false when the table is full and
    /// <paramref name="retry"/> is clear (<c>8004DA84.c:65-68</c>).</returns>
    public bool SendEntityCommand(LiveEntity entity, int kind, int value, bool retry = true)
    {
        ArgumentNullException.ThrowIfNull(entity);
        // :25-55: types 2/3/4/7/15/23 report success without storing anything, and 18/21 take only
        // the queued kinds of gIsQueuedCommandKind (func_8004DA58, 8004DA58.c:26-39).
        if (!AcceptsEntityCommand(entity.DispatchType, kind))
            return true;
        var queue = CommandQueueOf(entity);
        // The entity's obj +0x0C slots are this queue, so its own tick (the linked-prop variant
        // dispatch of gUpdatePropTick.c:170 and the attack scheduler pass at :172 ->
        // gStepAttackScheduler.c:162-167 -> func_8005FFB8) consumes what the sends store here.
        if (entity is IEntityCommandTarget target) target.CommandQueue = queue;
        if (queue.TryEnqueue((byte)kind, (byte)value))
            return true;                                                        // :57-63
        return retry && EnqueuePendingCommand(entity, (byte)kind, (byte)value);  // :65-68
    }

    /// <summary>
    /// Type filter of gSendEntityCommand (<c>8004DA84.c:25-55</c>): true when the pair may be stored
    /// or the type reports the command as accepted without acting on it.
    /// </summary>
    public static bool AcceptsEntityCommand(int dispatchType, int kind) => dispatchType switch
    {
        18 or 21 => IsQueuedCommandKind(kind),
        2 or 3 or 4 or 7 or 15 or 23 => false,
        _ => true,
    };

    /// <summary>
    /// gIsQueuedCommandKind (func_8004DA58, <c>8004DA58.c:26-39</c>): the only kinds a type-18/21
    /// entity accepts, 0x3C..0x45 and 0x64..0x65, both checked as unsigned ranges.
    /// </summary>
    public static bool IsQueuedCommandKind(int kind) =>
        (uint)(kind - 0x3C) < 10 || (uint)(kind - 0x64) < 2;

    /// <summary>The four entry slots (obj+0x0C) of <paramref name="entity"/>, created on first use.</summary>
    public EntityCommandQueue CommandQueueOf(LiveEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return _commandQueues.GetValue(entity, static _ => new EntityCommandQueue());
    }

    /// <summary>Number of pairs waiting in <paramref name="entity"/>'s four entry slots.</summary>
    public int QueuedCommandCount(LiveEntity entity) =>
        _commandQueues.TryGetValue(entity, out var queue) ? queue.Count : 0;

    /// <summary>Number of occupied entries of the 16-message table D_800A2090.</summary>
    public int PendingCommandCount
    {
        get
        {
            int count = 0;
            foreach (var pending in _pendingCommands)
                if (pending.Target is not null) count++;
            return count;
        }
    }

    /// <summary>
    /// Read-only view of the 16 pending-message entries of D_800A2090 for the parity tests
    /// (docs/todo/74-pending-message-queue.md); an entry is occupied when
    /// <see cref="PendingEntityCommand.Target"/> is non-null, like a set bit of D_8009F7A8.
    /// </summary>
    internal ReadOnlySpan<PendingEntityCommand> PendingCommands => _pendingCommands;

    /// <summary>
    /// The entry pass of func_8004CECC (<c>8004CECC.c:67-241</c>) and the retry walk of
    /// gStepPendingMessages (func_8004DB74, <c>8004DB74.c</c>) that precedes it. It walks the frame's
    /// active table D_800A8F90 (<see cref="EntityWorld.Active"/>, the same set
    /// gApplyRadialContactDamage reads): every active entity with a positive runtime id consumes up to
    /// four queued pairs. An entity the frame's cull dropped keeps its pairs queued, so a command
    /// never runs earlier than in retail. <see cref="TargetCandidates"/> is not the set to walk here:
    /// it is the map-zone scan's projection of the table (only the entities that expose the Csac node
    /// fields, with a null slot for every other active entity), so an entity without them would lose
    /// its commands. The arms are the retail ones: 0x38/0x41/0x42/0x43/0x3A write the header words,
    /// 0x39 clears the sound bit before the +0x21 store, 0x3B/0x3F/0x40/0x45 toggle flag bits, 0x3C
    /// clears 0x1000080 and sends message 14, 0x3D sets the reset bit (plus the no-retire bit for the
    /// value 1) and runs gRetireEntity (func_8004D958, <c>:106-113</c>), 0x3E writes the radar mark
    /// byte, 0x44 writes the model UV offset and 0x64/0x65 report a spawn command
    /// (<see cref="EntityWorld.OnSpawnCommand"/>). 0x38/0x44/0x45 also mirror onto the children of
    /// kinds 1/20/28 (<c>:122-205</c>). Compaction follows func_8002A5B4 (<c>:212</c>); a kind without
    /// a handler here advances the cursor and stays queued (<c>:207-211</c>).
    /// </summary>
    /// <param name="world">
    /// The entity world whose active table D_800A8F90 the pass walks (<see cref="EntityWorld.Active"/>,
    /// built by the frame's <see cref="EntityWorld.CullActive"/> from D_8009FA40).
    /// </param>
    /// <param name="elapsedTicks">Ticks subtracted from each pending-message timer this call.</param>
    /// <returns>Number of entry pairs applied.</returns>
    public int RunEntityCommands(EntityWorld world, int elapsedTicks = 0)
    {
        ArgumentNullException.ThrowIfNull(world);
        StepPendingCommands(elapsedTicks);
        int applied = 0;
        // A snapshot keeps the walk stable when a retire script spawns or links an entity; D_800A8F90
        // is the frame's membership, not the linked list D_8009FA40.
        foreach (var entity in world.Active.ToArray())
        {
            if (entity.RuntimeId == 0) continue;                                  // :69-71
            if (!_commandQueues.TryGetValue(entity, out var queue)) continue;
            if (queue.Count == 0) continue;                                       // :73-76
            // :76-240 reads the entry at index, applies the arm and compacts the pair away; retail
            // leaves the index alone, so the loop re-reads the pair that moved up and one entity can
            // run four pairs. The default arm advances the cursor instead and keeps the pair.
            for (int index = 0; index < EntityCommandQueue.SlotCount && index < queue.Count;)
            {
                var (op, arg) = queue[index];
                switch (op)
                {
                    case 0x39:
                        // :83-89: the positional channel stop (gStopSoundChannelByIndex,
                        // func_800457B8) has no counterpart - the port allocates no channels, see
                        // LiveEntity.Retire - but the flag clear and the +0x21 store are retail's.
                        if ((entity.Flags & 0x400000) != 0) entity.Flags &= ~0x400000u;
                        entity.Word21 = arg;
                        break;
                    case 0x3A:
                        entity.Word1A = arg;                                      // :90-92
                        break;
                    case 0x3B:
                        // :180-183: the inverted test of this one arm.
                        if (arg != 0) entity.Flags &= ~4u;
                        else entity.Flags |= 4u;
                        break;
                    case 0x3C:
                    {
                        entity.Flags &= ~0x1000080u;                              // :94
                        // :97-103: a small argument turns into "one more than the current health",
                        // i.e. a lethal hit; the mask clears it for an entity already at or below 0.
                        short damage = arg < 2
                            ? (entity.Health >= 0 ? unchecked((short)((ushort)entity.Health + 1)) : (short)0)
                            : unchecked((short)arg);
                        // :104: the payload is {0, value, kind 1, null attacker} of message 14.
                        if (damage > 0)
                            entity.HandleMessage(14, world, new DirectHit(0, damage, 1, null));
                        break;
                    }
                    case 0x3D:
                        entity.Flags |= LiveEntity.ResetFlag;                     // :107
                        if (arg == 1) entity.Flags |= LiveEntity.NoRetireScriptFlag; // :108
                        LiveEntity.Retire(entity, world);                         // :109
                        break;
                    case 0x3E:
                        entity.Word23 = arg;                                      // :111-113
                        break;
                    case 0x3F:
                        if (arg != 0) entity.Flags |= 0x1000080u;                 // :114-117
                        else entity.Flags &= ~0x1000080u;
                        break;
                    case 0x40:
                        if (arg != 0) entity.Flags |= 0x20000u;                   // :118-121
                        else entity.Flags &= ~0x20000u;
                        break;
                    case 0x38:
                    {
                        // :122-141: health = arg * 100, mirrored onto the child of a kind-20 entity and
                        // onto the four child slots of a kind-28 entity.
                        short health = unchecked((short)(arg * 100));
                        entity.Health = health;
                        if (entity.DispatchType is 20 or 28)
                        {
                            for (int slot = 0; slot < ChildSlotCount(entity); slot++)
                                if (ChildSlot(entity, slot) is { } child) child.Health = health;
                        }
                        break;
                    }
                    case 0x41:
                        entity.Health = arg;                                      // :142-144
                        break;
                    case 0x42:
                        entity.Group17 = arg;                                     // :145-147
                        break;
                    case 0x43:
                        entity.Team18 = arg;                                      // :148-150
                        break;
                    case 0x44:
                    {
                        // :151-174: the model UV offset. The high byte is arg >> 8, which for the
                        // zero-extended byte is always 0 (asm 0x8004D184: sra $a3, $s1, 8).
                        entity.Uv92 = 0;
                        entity.Uv93 = arg;
                        if (entity.DispatchType is 1 or 20 or 28)
                        {
                            byte high = (byte)(arg >> 8);
                            for (int slot = 0; slot < ChildSlotCount(entity); slot++)
                            {
                                if (ChildSlot(entity, slot) is not { } child) continue;
                                child.Uv92 = high;
                                child.Uv93 = arg;
                            }
                        }
                        break;
                    }
                    case 0x45:
                    {
                        // :184-205: hide (clear 0x20) or show the entity and its children.
                        if (arg != 0) entity.Flags &= ~0x20u;
                        else entity.Flags |= 0x20u;
                        if (entity.DispatchType is 1 or 20 or 28)
                        {
                            for (int slot = 0; slot < ChildSlotCount(entity); slot++)
                            {
                                if (ChildSlot(entity, slot) is not { } child) continue;
                                if (arg != 0) child.Flags &= ~0x20u;
                                else child.Flags |= 0x20u;
                            }
                        }
                        break;
                    }
                    case 0x64:
                    case 0x65:
                        // :176-179: gDispatchSpawnCommand (func_8003FD10) - 0x64 spawns
                        // (gSpawnTypeAtOwner, func_800402DC), 0x65 retires by owner and kind
                        // (func_8003FB90). The spawn cell table is not ported, so the world only
                        // reports the pair; the entry is consumed like every handled one.
                        world.OnSpawnCommand?.Invoke(op, entity, arg);
                        break;
                    default:
                        index++;                                                  // :207-211
                        continue;
                }
                queue.RemoveAt(index);                                             // :212
                applied++;
            }
        }
        return applied;
    }

    /// <summary>
    /// Number of child pointers the propagation arms of the entry pass walk: the four +0x158 slots of
    /// a kind-28 entity, otherwise the single child of kinds 1 and 20 (<c>8004CECC.c:154-174</c>).
    /// </summary>
    private static int ChildSlotCount(LiveEntity entity) => entity.DispatchType == 28 ? 4 : 1;

    /// <summary>
    /// The child a propagation arm reaches for <paramref name="slot"/> (<c>8004CECC.c:160-166</c> and
    /// asm 0x8004D18C-0x8004D1E4): +0xDC of a kind-1 entity, children[0] (+0x158) of a kind-20 entity
    /// and the slot-th +0x158 pointer of a kind-28 entity.
    /// </summary>
    private static LiveEntity? ChildSlot(LiveEntity entity, int slot) => entity.DispatchType switch
    {
        1 => slot == 0 ? entity.ChildDC : null,
        20 => slot == 0 ? entity.Children[0] : null,
        28 => entity.Children[slot],
        _ => null,
    };

    // gEnqueuePendingMessage (8004D9EC.c:52-68): the first free of the 16 message entries with the
    // target's current id and a 600-tick timer; a full table reports failure before the target is
    // read. Internal (not private) so the parity tests can drive the slot scan directly.
    internal bool EnqueuePendingCommand(LiveEntity target, byte kind, byte value)
    {
        for (int index = 0; index < _pendingCommands.Length; index++)
        {
            if (_pendingCommands[index].Target is not null) continue;
            _pendingCommands[index] = new PendingEntityCommand(target, target.RuntimeId, kind, value);
            return true;
        }
        return false;
    }

    // gStepPendingMessages (8004DB74.c): each occupied entry loses the elapsed ticks, an expired one
    // refills its 600-tick period and retries delivery with retry cleared. An id change or a stored
    // pair clears the entry; a still-full slot table keeps it. Internal (not private) so the parity
    // tests can drive the timer walk directly.
    internal int StepPendingCommands(int elapsedTicks)
    {
        int delivered = 0;
        for (int index = 0; index < _pendingCommands.Length; index++)
        {
            ref var pending = ref _pendingCommands[index];
            if (pending.Target is not { } target) continue;
            pending.Timer -= elapsedTicks;
            if (pending.Timer > 0) continue;
            pending.Timer += PendingCommandPeriod;
            // 8004DB74.c:44 clears only the mask bit, so the entry bytes (timer included) stay
            // readable; the port's occupancy bit is the null Target, the rest is kept as well.
            if (target.RuntimeId != pending.Id) { pending.Target = null; continue; }
            if (SendEntityCommand(target, pending.Kind, pending.Value, retry: false))
            {
                pending.Target = null;
                delivered++;
            }
        }
        return delivered;
    }

    /// <summary>
    /// The pad command-slot walk (<see cref="StepPadCommandSlots"/>) followed by the <c>Cfun</c>
    /// timer walk (<see cref="TickScriptTimers"/>) in one call, for callers that drive the pad system
    /// without a frame driver. The level frame runs the two in their own phases (todo 257).
    /// </summary>
    public int TickTimers(int elapsedTicks)
    {
        // The pad phase opens with the slots the previous frame's scripts left (message 6); the Cfun
        // timers and the pad scripts of this frame follow.
        StepPadCommandSlots();
        return TickScriptTimers(elapsedTicks);
    }

    /// <summary>Test observation: invoked at the start of every <see cref="TickScriptTimers"/> walk.</summary>
    internal Action? TimerWalkTrace { get; set; }

    /// <summary>
    /// Steps the <c>Cfun</c> script timers (<c>func_80049564</c>, <c>80049564.c:49-82</c>) by
    /// <paramref name="elapsedTicks"/>. When a timer's trigger script returns non-zero, runs its
    /// action script (draining queued tank purchases into <see cref="CsacUnitSpawner"/> and
    /// enabling dreadnought pads once score &gt;= 50). Its only caller in retail is
    /// <c>func_80026D9C</c> (<c>gTickScriptTimersOnScratchpad.c</c>), which the frame runs after the
    /// registered spawners (<c>gRunSoloSessionFrame.c:211</c>, <c>gRunSessionFrame.c:319</c>).
    /// </summary>
    public int TickScriptTimers(int elapsedTicks)
    {
        TimerWalkTrace?.Invoke();
        if (_timerBytecode.Length == 0 || _timers.Count == 0)
            return 0;
        int fired = 0;
        foreach (var timer in _timers)
        {
            if (timer.Count == 0)
                continue;
            timer.Remaining -= elapsedTicks;
            if (timer.Remaining >= 0) // 80049564.c:51: fires only when remaining < 0
                continue;
            timer.Remaining += timer.Period;
            if (RpnsScriptVm.Execute(_timerBytecode.AsSpan(timer.TriggerOffset), VmState) != 0)
            {
                RpnsScriptVm.Execute(_timerBytecode.AsSpan(timer.ActionOffset), VmState);
                if (timer.Count > 0)
                    timer.Count--;
                fired++;
            }
        }
        return fired;
    }
}

internal interface IEntityCommandTarget
{
    EntityCommandQueue? CommandQueue { get; set; }
    int CommandGroup { get; }
}

/// <summary>
/// One entry of the pending-message table D_800A2090 (struct EntityMessage of
/// <c>8004D9EC.c:6-12</c>): kind and value bytes, the target's id at enqueue time and the timer.
/// </summary>
internal struct PendingEntityCommand
{
    public PendingEntityCommand(LiveEntity target, int id, byte kind, byte value)
    {
        Target = target;
        Id = id;
        Kind = kind;
        Value = value;
        Timer = PurchasePadSystem.PendingCommandPeriod;
    }

    public LiveEntity? Target;
    public int Id;
    public byte Kind;
    public byte Value;
    public int Timer;
}
