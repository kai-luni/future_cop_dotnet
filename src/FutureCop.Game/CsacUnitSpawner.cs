using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game.Mech;

namespace FutureCop.Game;

/// <summary>
/// Timing and cap fields carried by a Csac request's <c>tSAC</c> (0x74534143) chunk:
/// +0x0C raw respawn delay, +0x0E max concurrent/total cap, +0x10 initial flags, +0x12 remaining
/// spawn count (80060E74.c:124-136, 800616A0.c:4-12).
/// </summary>
/// <param name="RespawnDelayRaw">tSAC +0x0C (s16), multiplied by 5 during func_80060E74 registration.</param>
/// <param name="MaxConcurrent">tSAC +0x0E (s16), compared against TotalSpawned (unk16 &lt; unk0E).</param>
/// <param name="InitialFlags">tSAC +0x10 (u16); bit 0 pauses timer, bits 8..11 and 12..15 queue bursts.</param>
/// <param name="InitialCount">tSAC +0x12 (s16); 0 disables timer spawns, positive decrements, negative is unlimited.</param>
public readonly record struct CsacSpawnerParameters(
    short RespawnDelayRaw,
    short MaxConcurrent,
    ushort InitialFlags,
    short InitialCount)
{
    /// <summary>Conservative default when a caller supplies an EntityRecord without a parsed tSAC chunk.</summary>
    public static CsacSpawnerParameters Default => new(RespawnDelayRaw: -60, MaxConcurrent: 4, InitialFlags: 0, InitialCount: -1);
}

/// <summary>
/// One registered Csac unit spawner entry in the 0x80-slot spawner table (D_8009F800, populated by
/// func_80060E74 and stepped by func_800616A0 / func_8006125C).
/// </summary>
public sealed class CsacSpawnerSlot
{
    public CsacSpawnerSlot(
        EntityRecord record,
        EntityHandlerKind handler,
        int respawnDelay,
        int maxConcurrent,
        ushort flags,
        int remainingCount,
        int initialTimer)
    {
        Record = record;
        Handler = handler;
        ModelId = record.Model();
        RespawnDelay = respawnDelay;
        MaxConcurrent = maxConcurrent;
        Flags = flags;
        RemainingCount = remainingCount;
        Timer = initialTimer;
    }

    /// <summary>The parsed Csac EntityRecord (type, position, team, model, RPNS script offsets).</summary>
    public EntityRecord Record { get; }

    /// <summary>Handler resolved via func_8002AE54 (80060E74.c:157).</summary>
    public EntityHandlerKind Handler { get; }

    /// <summary>Primary Cobj model id from the record's aRSL list (0 if none).</summary>
    public int ModelId { get; }

    /// <summary>Scaled respawn interval (tSAC +0x0C * 5, abs; 80060E74.c:129-131).</summary>
    public int RespawnDelay { get; }

    /// <summary>Maximum spawned/active cap (tSAC +0x0E; 800616A0.c:70).</summary>
    public int MaxConcurrent { get; }

    /// <summary>Spawner flags word (tSAC +0x10): bit 0 = paused, bits 8..11 = mode-1 burst, bits 12..15 = mode-0 burst.</summary>
    public ushort Flags { get; set; }

    /// <summary>Remaining spawns (tSAC +0x12): 0 = exhausted, positive = decremented per spawn, negative = unlimited.</summary>
    public int RemainingCount { get; set; }

    /// <summary>Countdown timer (tSAC +0x14); decremented by elapsed each drain, fires when signed 16-bit &lt; 0.</summary>
    public int Timer { get; set; }

    /// <summary>Total spawns emitted (tSAC +0x16; zeroed in 80060E74.c:128, incremented in 8006125C.c:49).</summary>
    public int TotalSpawned { get; set; }

    /// <summary>RPNS script offsets from the Csac request header (words 9..11).</summary>
    public IReadOnlyList<int> Scripts => Record.Scripts;
}

/// <summary>
/// One live unit instance emitted by <see cref="CsacUnitSpawner"/> and registered into
/// <see cref="MapObjectRegistry.LiveObjects"/> for message-6 broadcasts and, when attached,
/// <see cref="EntityWorld"/> for damage and retirement.
/// </summary>
/// <remarks>
/// <para>
/// Port boundary: retail installs a handler per type (8002AE54.c:56-69,82-91).
/// <see cref="Handler"/> records that choice, but world messages use the base lifecycle for
/// direct hits and RPNS scoring, not the retail type state machines.
/// </para>
/// <para>
/// Type 9: base retirement replaces the flyer's message-4 roll (one draw, plus three on
/// tumbling; 80032F3C.c:74-101) and delayed death after ground impact (800324E0.c:242-295).
/// Spawn heading/wander, target timers and airborne jitter also draw from the shared RNG
/// (80032180.c:263-268, 800320E4.c:50-52, 800324E0.c:167-179,213-225,278-283,310-319).
/// Thus later Cfun timer scripts (80049564.c:54-56) and random RPNS op 11 results
/// (80069D68.c:297-305) can differ. Adding only the death roll cannot restore draw order
/// without the per-frame targeting, motion and terrain-dependent impact.
/// </para>
/// <para>
/// Type 8: the linked type-11 base is a live entity of its own (<see cref="CsacLinkedBaseEntity"/>,
/// <see cref="LinkedBase"/>): it takes its own runtime id, is linked into D_8009FA40 before its
/// unit (8004D4F8.c:54-59, gInitObjectFromDef.c:297), collides with projectiles as its own model
/// instance and forwards messages 11 and 14 to this unit (8002DEA8.c:84-90). Messages 9/11/14
/// mirror this unit's damage flag and health onto it and message 4 sets bit 8 on it
/// (gHandleLinkedPropEntity.c:150-177); a base whose mirrored health went negative is retired by
/// the frame sweep through its own message 4. Only the base of a linked turret exists: a
/// <c>+0x100</c> second child is a kind-33 <c>Cact</c> path (gInitObjectFromDef.c:303-325), which
/// no <c>Csac</c> record takes.
/// </para>
/// <para>
/// Type 5: no animation-driven death sequence (800382B4.c:176-201,205-247).
/// All 10 CONFT records have empty damage scripts and scoring retire scripts; the base path
/// retains the latter without reproducing the contact behavior or the timing of death.
/// </para>
/// <para>
/// Type 28: the mounted children are ported (todo 253b). The message-2 arm spawns one kind-0x15
/// child per present aRSL entry 3+slot through CsacUnitSpawner.SpawnType28Children
/// (gInitType28Entity.c:60-75), each child holding the +0xA0 slot copy gInitActorFromSpawn makes
/// unless the per-slot flag byte carries bit 0x4; the carrier's own +0xA0 word is cleared at
/// :76-77, so the carrier never steps its own scheduler (gHandleType5Entity.c:292-294) and the
/// children fire from their part positions. The msg-6 arm ticks the children after the class-5
/// tick and runs the flag/health sync tail (gHandleType28Entity.c:86-96,114-141), msgs 9/11/14
/// sync the damage, and msg 5 retires the children (:100-112). The children's draw pass is ported
/// in LevelScene's spawned-unit pass (gHandleType28Entity.c:76-88; the kind-0x15 child's own
/// message-3 arm returns 0, gHandleMountedPartMsg.c:76-78). The mounted-part contact forwarding
/// (gHandleMountedPartMsg.c:115-137) is wired on the child and witnessed by direct dispatch; a
/// shipped runtime contact witness remains open (todo 253).
/// </para>
/// </remarks>
public sealed class SpawnedCsacUnit : LiveEntity, IRegisteredMapObject, ICsacNodeId, IGroundSurface, IEntityCommandTarget, IType26Actor
{
    private readonly Func<int, int, int?>? _groundSampler;
    private readonly Func<int, int, int, int>? _querySurfaceHeight;
    private readonly Func<int>? _nextRandom;
    private readonly EntityWorld? _world;
    private readonly CsacHoverWorld? _hoverWorld;
    private readonly EnemyWorld? _attackWorld;
    private EnemyEntity? _attackOwner;
    private Action<int, LiveEntity, uint>? _cameraFocusMessage;
    private readonly PathNetwork? _cameraPathNetwork;
    private readonly byte[] _cameraControl = new byte[4];
    private readonly int[] _cameraBasis = new int[9];
    private readonly Func<Vec3, GroundProbe>? _probeGround;
    private Func<int, int, int, RailTarget?>? _cameraFindTarget;
    private byte _type26AttackState162;
    private byte _type26State15F;
    private byte _type26Flags160;
    private short _type26SpeedLimit158;

    /// <summary>
    /// The carrier-side half of gInitType28Entity.c:76-77: the type-28 spawn init clears the
    /// carrier's +0xA0 word after the child loop, so the class-5 tail (gHandleType5Entity.c:292-294,
    /// gated on +0xA0 != 0) never steps the carrier's own scheduler - the mounted children hold
    /// the attack slots (gInitActorFromSpawn.c copies the slot into each child unless the per-slot
    /// flag byte carries bit 0x4). The carrier's actor block stays a live candidate; only its own
    /// scheduler step is gated here.
    /// </summary>
    private readonly bool _carrierSlotCleared;

    /// <summary>
    /// Dispatch type of <c>gHandleType11EntityMessages</c> (func_8002DEA8), the handler func_8002AE54
    /// installs for type 11 (8002AE54.c:53-105); its message-2 init is gInitType11Entity.
    /// </summary>
    public const int Type11EntityType = 11;

    /// <summary>
    /// Dispatch type 26 (<c>gActorHandlerForType26</c>, 8002AE54.c:53-105). Its message-2 arm is
    /// <c>gSetupType26Entity</c>, which starts with <c>gHandleType5Entity</c>
    /// (<c>gSetupType26Entity.c:68</c>) and therefore reaches the class-5 setup
    /// <c>gInitRailMoverEntity</c> and its <c>flags &amp; 0x4000</c> ground registration
    /// (<c>gInitRailMoverEntity.c:124-126</c>).
    /// </summary>
    public const int Type26EntityType = 26;

    /// <summary>Entity type 29: gHandleGroundPairEntity (<c>func_80030D3C</c>, gGetEntityHandlerForType.c).</summary>
    public const int GroundPairEntityType = 29;

    public SpawnedCsacUnit(
        int id,
        CsacSpawnerSlot sourceSlot,
        int spawnMode,
        Func<SpawnedCsacUnit, int, int, int, int>? messageHandler = null,
        Func<int, int, int?>? groundSampler = null,
        PathNetwork? pathNetwork = null,
        Func<int>? nextRandom = null,
        Func<int, int, int, int>? querySurfaceHeight = null,
        EntityWorld? world = null,
        HeightGrid? heightGrid = null,
        IReadOnlyList<AnimationClip>? animationClips = null,
        AttackDefinitionTable? attackTable = null,
        EnemyWorld? attackWorld = null,
        Func<Vec3, GroundProbe>? probeGround = null)
    {
        Id = id;
        SourceSlot = sourceSlot;
        EntityType = sourceSlot.Record.Type;
        Handler = sourceSlot.Handler;
        ModelId = sourceSlot.ModelId;
        X = sourceSlot.Record.X;
        Y = sourceSlot.Record.Y;
        Z = sourceSlot.Record.Z;
        DirX = 0x10000;
        DirZ = 0;
        _groundSampler = groundSampler;
        _querySurfaceHeight = querySurfaceHeight;
        _nextRandom = nextRandom;
        _cameraPathNetwork = pathNetwork;
        _probeGround = probeGround;
        _world = world;
        SpawnMode = spawnMode;
        MessageHandler = messageHandler;

        var record = sourceSlot.Record;
        SeedTeamAndGroup(record);
        if (EntityType == Type26EntityType)
        {
            _type26State15F = (byte)record.U8(0x48);
            _type26Flags160 = (byte)record.U8(0x4F);
        }
        // gInitEntityBase copies the script offsets (8002A5F4.c:108-109), health and flags
        // (8002A5F4.c:130-138) from the spawn definition.
        DamageScript = record.Scripts.ElementAtOrDefault(0);
        RetireScript = record.Scripts.ElementAtOrDefault(1);
        FrameScript = record.Scripts.ElementAtOrDefault(2); // gInitEntityBase.c:107-110
        Health = MaxHealth = unchecked((short)record.Health);
        Word1A = unchecked((short)record.U16(0x1A));   // gInitEntityBase.c:131
        Flags19 = (byte)Math.Min(record.U8(0x1F), 15); // :122-126
        Flags = record.Flags & 0xFFBFFFFFu;
        if ((Flags & IgnoreHitsFlag) != 0) Flags |= RetiredFlag;
        // gInitEntityBase seeds the model UV offset bytes from the spawn record
        // (8002A5F4.c:116-117); func_8002ACB4 applies them on message 3.
        Uv92 = (byte)record.U8(0x22);
        Uv93 = (byte)record.U8(0x23);

        // Per-type retail locomotion setup:
        // - Type 9 flyer: gHandleTumblingFlyer msg 2 -> gInitHoverEnemy (80032F3C.c:70-71 -> 80032180.c:195-278).
        // - Type 5 / 20 / 26 / 28 rail mover: gHandleType5Entity msg 2 -> gInitRailMoverEntity ->
        //   gInitRailSegment (800382B4.c:176-177 -> 800378BC.c:104 -> 80050E0C.c:198-328; type 28
        //   delegates via 800397AC.c:53 and type 20 via gSetupMountedTurretCarrier.c:73, which
        //   forwards message 2 to gHandleType5Entity).
        if (Handler == EntityHandlerKind.CameraOverride)
        {
            // gHandleCameraOverrideMsg performs its rail initialization in message 2.
            DirX = 0;
            DirZ = 0;
        }
        else if (EntityType == BuildOrderSpawner.AircraftEntityType && nextRandom is not null)
        {
            Func<int[], int>? probe = groundSampler is not null
                ? pos => groundSampler(pos[0], pos[2]) ?? pos[1]
                : null;
            HoverMover = HoverEnemyInit.Create(record, probe, nextRandom);
            _hoverWorld = new CsacHoverWorld(nextRandom, groundSampler, heightGrid)
            {
                Owner = this,
                World = world,
            };
            SyncFromHoverMover();
        }
        else if ((EntityType == BuildOrderSpawner.TankEntityType
                  || EntityType == MountedTurretCarrier.EntityType
                  || EntityType == Type26EntityType
                  || EntityType == BuildOrderSpawner.HeavyTankEntityType)
                 && pathNetwork is not null && nextRandom is not null)
        {
            var rail = new RailPathMover();
            rail.Initialize(record, pathNetwork, nextRandom);
            if (rail.IsInitialized)
            {
                if (EntityType == Type26EntityType) _type26SpeedLimit158 = rail.BaseSpeed; // gSetupType26Entity.c:80-82
                if (EntityType == Type26EntityType && (record.U8(0x48) == 0 || record.U8(0x48) == 3))
                {
                    // gSetupType26Entity.c:90-103 via jtbl_80010FAC (asm/us/main.s:1227-1235): modes
                    // 0 and 3 halve +0x10C twice (>> 2) if !(f4f & 1) and clamp +0x10E <= +0x10C.
                    if ((record.U8(0x4F) & 1) == 0)
                        rail.BaseSpeed = unchecked((short)(rail.BaseSpeed >> 2));
                    if (rail.TargetSpeed > rail.BaseSpeed)
                        rail.TargetSpeed = rail.BaseSpeed;
                }
                RailMover = rail;
                Flags |= RailMoverContact.RailEntityFlag;                    // gInitRailSegment.c:220
                SyncFromRailMover();
            }
        }
        else if (EntityType == Type11EntityType)
        {
            // gHandleType11EntityMessages case 2 runs the spawn init gInitType11Entity
            // (8002DEA8.c:68-69 -> func_8002DC94). A type-11 record's mode word is its dispatch type
            // (`w->mode` at tACT +0x04, gInitType11Entity.c:138), so it takes the default field set of
            // :146-152 - never the modes 8/0x21/0x24 alternate set of :139-145 that the linked type-8
            // base uses through LinkedTurretPlacement - and the flag word write of :141 does not apply.
            // Default set: terrain selector tACT +0x24, flag byte +0x25, yaw +0x26, lift +0x28.
            int selector = unchecked((sbyte)record.U8(0x24));
            int rank = selector == 0 ? -1 : selector == 1 ? -2 : selector - 2;   // :153-161
            int lift = record.Source.Length >= 0x2C
                ? BinaryPrimitives.ReadInt32LittleEndian(record.Source.AsSpan(0x28))
                : 0;
            if (querySurfaceHeight is { } surface)
            {
                // :162: pos.y = gQuerySurfaceHeight(&pos, sel) + base.
                Y = unchecked(surface(X, Z, rank) + lift);
            }
            int angle = unchecked((short)record.U16(0x26));
            if ((record.U8(0x25) & 1) != 0 && probeGround is not null)
            {
                // :163-169: flag & 1 refines pos.y = gGetGroundHeight(&pos, &out, 0, 0) + base
                // (a3 = 0 skips dynamic objects) and builds the basis with gBuildBasisFromPair(&out,
                // &vec, basis) (func_800192AC, gBuildBasisFromPair.c:49-55) from the surface normal
                // and vec = (cos, 0, sin) of gSinCos(angle) (func_8001846C).
                var probe = probeGround(new Vec3(X, Y, Z));
                Y = unchecked(probe.Height + lift);
                if (probe.Normal is { } normal)
                {
                    var (sin, cos) = RetailAngles.SinCos(angle);
                    int[] first = { normal.X, normal.Y, normal.Z };
                    int[] second = { cos, 0, sin };
                    var row0 = new int[3];
                    MechMath.GteCross(first, second, row0);
                    MechMath.Normalize(row0);
                    var row2 = new int[3];
                    MechMath.GteCross(row0, first, row2);
                    _type11Basis = new[]
                    {
                        row0[0], row0[1], row0[2],
                        first[0], first[1], first[2],
                        row2[0], row2[1], row2[2],
                    };
                }
            }
            if (_type11Basis is null)
            {
                // :171-180: the explicit yaw matrix [cos, 0, -sin; 0, 0x10000, 0; sin, 0, cos] from
                // gSinCos(angle) (func_8001846C) when flag & 1 is clear (every shipped record on the
                // disc carries +0x25 = 0), or when no normal probe / surface normal was supplied.
                var (sin, cos) = RetailAngles.SinCos(angle);
                _type11Basis = new[] { cos, 0, -sin, 0, 0x10000, 0, sin, 0, cos };
            }
        }

        // The general handler switch of func_8002AE54: types 5, 9 and 28 install the attack
        // scheduler slot at +0xA0 in their message-2 arm (800378BC.c:103, 80032180.c:205,
        // 800397AC.c:31-38). A unit without the attack world keeps the slot unarmed.
        _attackWorld = attackWorld;
        ArmyHandler = ArmyTypeHandler.Create(record, attackTable);
        // gInitType28Entity.c:76-77 clears the carrier's +0xA0 word at the end of the type-28
        // spawn init, after the child loop copied the slot into each child.
        _carrierSlotCleared = EntityType == BuildOrderSpawner.HeavyTankEntityType;
        if (ArmyHandler is not null && attackWorld is not null)
        {
            // The unit's own entity block: func_80060238 uses it as the actor and
            // func_800600E8 as the search context (8004E80C.c:113-134 reads its position).
            _attackOwner = attackWorld.NewOwner();
            _attackOwner.Source = this;
            _attackOwner.Id = id;
            _attackOwner.Mode16 = (byte)EntityType;
            _attackOwner.Type18 = (byte)Team;
            _attackOwner.Word14 = (ushort)RecordId;
            _attackOwner.LineOfSightProbe = attackWorld.DefaultLineOfSightProbe;
            SyncAttackOwner();
            // Type 9 steps the slot from the tail of func_800324E0 (800324E0.c:372-373), and only
            // when the entity's +0xA0 word is set - gInitHoverEnemy stores the slot pointer there
            // (80032180.c:205), so an armed unit carries a non-zero word. Also bind the attack
            // world/owner so gUpdateHoverEnemy.c:171-175 can run gFindTargetEntity and keep state 0
            // alive at gUpdateHoverEnemy.c:228-237.
            if (_hoverWorld is not null)
            {
                _hoverWorld.AttackStep = StepArmyAttack;
                _hoverWorld.AttackWorld = attackWorld;
                _hoverWorld.AttackOwner = _attackOwner;
                if (HoverMover is { } hover && ArmyHandler.HasAttack) hover.FA0 = 1;
            }
        }

        // The animation track (+0x120) exists only when the model carries a clip table: the gate of
        // 800324E0.c:162 / 800382B4.c:255 is the model instance's speed word, which every army model
        // of the mission leaves at 0.
        if (animationClips is { Count: > 0 } && nextRandom is not null)
        {
            Animation = new UnitAnimation(animationClips, nextRandom);
            if (HoverMover is { } hover)
            {
                hover.Animation = Animation;
                hover.F12C = Animation.Frame;
                hover.AnimCounter = 1;
            }
        }
    }

    /// <inheritdoc/>
    public override short Health
    {
        get => HoverMover is { } hover ? hover.F1C : base.Health;
        set
        {
            base.Health = value;
            if (HoverMover is { } hover) hover.F1C = value;
        }
    }

    /// <inheritdoc/>
    public override int RecordId => SourceSlot.Record.Id;

    /// <inheritdoc/>
    public override int DispatchType => EntityType;

    /// <inheritdoc/>
    public override (int X, int Z) GroundPosition => (X, Z);

    /// <inheritdoc/>
    public override int Word54 => Y;

    /// <summary>
    /// obj+0x84: the flyer's spawn speed word (gInitHoverEnemy.c:233) or the rail mover's current
    /// speed (gStepPathMover.c:183). The type-27 actor's word (gSetActorMode.c:134) belongs to its
    /// unported mode machine, so that type keeps the base-create 0.
    /// </summary>
    public override int Word84 => HoverMover?.F84 ?? RailMover?.CurrentSpeed ?? 0;

    /// <inheritdoc/>
    public override CollisionCoord QueryCoord
    {
        get
        {
            if (QueryCoordSource?.Invoke() is { } owned) return owned;
            var coord = CollisionCoordOf();
            // gHandleCameraOverrideMsg.c:91-120 keeps +0x5C on its own reference vertex.
            return Handler == EntityHandlerKind.CameraOverride
                ? coord with { X = CameraReferenceVertex.X, Y = CameraReferenceVertex.Y, Z = CameraReferenceVertex.Z }
                : coord;
        }
    }

    /// <summary>obj+0x5C/+0x68 of a unit whose model instance another system owns (type-0x10 pickups).</summary>
    public Func<CollisionCoord>? QueryCoordSource { get; set; }

    /// <summary>Message 6 of a unit whose model instance another system owns (type-0x10 pickups).</summary>
    public Action<int>? FrameTickSink { get; set; }

    /// <summary>
    /// <see cref="IGroundSurface.Yaw"/>: the entity's answer to message 0xF, which neither the
    /// type-5 nor the linked-prop handler intercepts, so <c>gEntityBaseHandler</c> case 15
    /// (<c>gEntityBaseHandler.c:106-107</c>) answers <c>gAtan2(unk78, unk80) &amp; 0xFFF</c> over the
    /// stored heading vector, the unit's <see cref="DirX"/>/<see cref="DirZ"/>.
    /// </summary>
    int IGroundSurface.Yaw() => LobMotion.Atan2(DirX, DirZ) & 0xFFF;

    // The scan fields of struct Target80031DE8 (80031DE8.c:6-15) that a spawned unit exposes: id at
    // +0x08 (which the loader also copies to the node id at +0x14, see PlayerTarget), type at +0x16
    // and the position at +0x50/+0x58 in C units, so the scan of :121-134 reads it like any entity.
    /// <inheritdoc/>
    int ICsacNodeId.RecordId => RecordId;

    /// <inheritdoc/>
    short ICsacNodeId.NodeId => unchecked((short)RecordId);

    /// <inheritdoc/>
    int ICsacNodeId.DispatchType => DispatchType;

    /// <inheritdoc/>
    int ICsacNodeId.X => X;

    /// <inheritdoc/>
    int ICsacNodeId.Y => Y;

    /// <inheritdoc/>
    int ICsacNodeId.Z => Z;

    /// <summary>obj+0x68 of a Csac unit: the port has no model instance radius (0, like PlayerTarget).</summary>
    int ICsacNodeId.Radius => 0;

    /// <summary>obj+0x17: the group byte (gInitEntityBase.c:120), read by selector 3 of func_8002F8B8.</summary>
    int ICsacNodeId.Field17 => Group17;

    /// <summary>obj+0x18: the team byte (gInitEntityBase.c:118), read by selectors 4 and 5 of func_8002F8B8.</summary>
    int ICsacNodeId.Field18 => Team;

    /// <inheritdoc/>
    public override int HandleMessage(int message, EntityWorld world, object? data)
    {
        if (Handler == EntityHandlerKind.CameraOverride)
        {
            // The registry wrapper owns message 6; EntityWorld owns message 5.
            switch (message)
            {
                case 1: return 0x120;
                case 2: InitializeCameraOverride(); return 0;
                case 5:
                    _cameraFocusMessage?.Invoke(5, this, CameraRailFlags);
                    return BaseHandler(message, this, world, data);
                case 6:
                    Message6Count++;
                    LastDelta = data is int elapsed ? elapsed : 0;
                    StepCameraOverride(LastDelta);
                    return 0;
                case 3: case 4: case 10: case 11: case 13: case 14: return 0;
            }
        }
        if (message == LiveObjectRegistry.MessageFrameTick && data is int ticks) FrameTickSink?.Invoke(ticks);
        if (message == 12)
        {
            // jtbl_800113DC[11] = 0x800385FC and jtbl_8001104C[11] = 0x8002C538: the class-5 handler
            // (types 5, 20 and 28 all end in it) and the type-26 handler answer selector 6 with the
            // s16 +0x11E, the mover's TargetArg; gHandleGroundPairEntity.c:58-60 (type 29) answers
            // every query 0. All other spawnable types take the base query.
            if (EntityType == GroundPairEntityType) return 0;
            if (data is 6 && RailMover is { } mover
                && EntityType is BuildOrderSpawner.TankEntityType or MountedTurretCarrier.EntityType
                    or Type26EntityType or BuildOrderSpawner.HeavyTankEntityType)
                return mover.TargetArg;
        }
        if (message == 4 && HoverMover is { } hover && _nextRandom is not null
            && HoverEnemyTick.EnterDeathTumble(hover, _nextRandom))
            return 0;                             // gHandleTumblingFlyer.c:74-99
        if (_carrierSlotCleared)
        {
            // The type-28 handler gHandleType28Entity (func_800398EC) wraps the class-5 arms with
            // the mounted-child arms; _carrierSlotCleared is set exactly for dispatch type 28.
            if (message == 5)
            {
                // gHandleType28Entity.c:100-112: retire every present child with a nonzero id
                // (gRetireEntity) and clear its +0x158 slot before the class-5 msg-5 tail.
                for (int i = 0; i < Children.Length; i++)
                {
                    if (Children[i] is not MountedCarrierChildEntity child) continue;
                    if (child.RuntimeId != 0)
                    {
                        LiveEntity.Retire(child, world);
                        child.RetireAttackOwner();
                    }
                    Children[i] = null;
                }
            }
            int result28 = ContactRail is { } carrierRail && message is 11 or 13
                ? HandleRailContact(message, carrierRail, world, data)
                : BaseHandler(message, this, world, data);
            if (message is 9 or 11 or 14)
                SyncChildDamage(world);           // gHandleType28Entity.c:114-141
            SyncLinkedBase(message);
            return result28;
        }
        int result = ContactRail is { } rail && message is 11 or 13
            ? HandleRailContact(message, rail, world, data)
            : BaseHandler(message, this, world, data);
        SyncLinkedBase(message);
        return result;
    }

    /// <inheritdoc/>
    internal override RailPathMover? ContactRail =>
        Handler != EntityHandlerKind.CameraOverride && RailMover is { IsInitialized: true } rail ? rail : null;

    byte IType26Actor.State15F { get => _type26State15F; set => _type26State15F = value; }
    byte IType26Actor.Flags160 => _type26Flags160;
    short IType26Actor.SpeedLimit158 => _type26SpeedLimit158;
    AttackSlot? IType26Actor.TargetSlot => ArmyHandler?.Slot;
    EnemyWorld? IType26Actor.TargetWorld => _attackWorld;

    /// <summary>
    /// Messages 11 and 13 of the rail types: gHandleType5Entity.c:187-201 (types 5, 20 and 28) and
    /// gHandleType26Entity.c:98-108.
    /// </summary>
    private int HandleRailContact(int message, RailPathMover rail, EntityWorld world, object? data)
    {
        if (message == 13) RailMoverContact.UpdateApproachSpeed(this, rail);
        else if (EntityType == Type26EntityType) Type26TargetContact.Handle(message, this, this, rail, world, data);
        else RailMoverContact.Resolve(message, this, rail, world, data);
        return 0;
    }

    /// <summary>
    /// The parent-side damage sync tail of gHandleType28Entity.c:114-141 (msgs 9/11/14 and the
    /// msg-6 tail): every present child receives the carrier's flag bit 0x02000000 and health
    /// word; children whose per-slot flag byte carries bit 0x1 are skipped (:127-141).
    /// </summary>
    private void SyncChildDamage(EntityWorld world)
    {
        foreach (var child in Children.OfType<MountedCarrierChildEntity>())
            child.SyncDamage(world, gateOnSlotFlagBit0: true);
    }

    /// <summary>
    /// The child-slot half of <c>gHandleLinkedPropEntity</c> for the <c>obj +0x104</c> slot:
    /// messages 9/11/14 copy bit <see cref="DamagedFlag"/> 0x2000000 and <c>unk1C</c> (health) onto
    /// the base (<c>gHandleLinkedPropEntity.c:150-169</c>), message 4 sets
    /// <see cref="AlwaysActiveFlag"/> 8 on it (<c>:171-177</c>) so the frame sweep retires a base
    /// whose mirrored health went negative. A type-8 unit has no <c>+0x100</c> slot to keep in step
    /// (<c>gInitObjectFromDef.c:337-339</c> clears it), and every other message leaves the base
    /// untouched.
    /// </summary>
    private void SyncLinkedBase(int message)
    {
        if (LinkedBase is not { } linkedBase) return;
        if (message == 4)
        {
            linkedBase.Flags |= AlwaysActiveFlag;                             // :171-174
            return;
        }
        if (message is not (9 or 11 or 14)) return;
        if ((Flags & DamagedFlag) != 0) linkedBase.Flags |= DamagedFlag;      // :154-160
        else linkedBase.Flags &= ~DamagedFlag;
        linkedBase.Health = Health;
    }

    public int Id { get; }
    /// <summary>Type-80 signed camera state byte at entity +0x11E.</summary>
    public sbyte CameraState => unchecked((sbyte)_cameraControl[2]);
    /// <summary>
    /// Type-80 heading at entity +0xEE, which <c>gUpdateChaseCamera.c:278</c> and
    /// <c>gPlacePlayerViews.c:99</c> read. The rail block of this class sits at +0xA0
    /// (<c>addiu $a1, $s0, 0xA0</c> at 0x80039CD4), not at the +0xDC of the class-5 entities, so the
    /// word is the rail's +0x4E, the live (curve-blended) yaw.
    /// </summary>
    public short CameraHeading => unchecked((short)(RailMover?.OldYaw ?? 0));
    /// <summary>
    /// The word at entity +0xDC whose bit 0x40 keeps or takes the focus away
    /// (<c>gHandleCameraOverrideMsg.c:104,123</c>, <c>lw $v0, 0xDC($s0)</c> at 0x80039D68 and
    /// 0x80039E24): the rail's own flag word (+0x3C). Bit 0x40 means the route has no further link
    /// (<c>gInitRailSegment.c:237-240</c>, <c>gStepPathMover.c:209</c>) or command 19 halted the mover
    /// (<c>gProcessPathMoverCommands.c</c>), so the camera override ends with its route.
    /// </summary>
    public uint CameraRailFlags => RailMover?.Flags ?? 0;
    /// <summary>
    /// The four control bytes at entity +0x11C..+0x11F, record +0x38..+0x3B
    /// (<c>gHandleCameraOverrideMsg.c:85-88</c>, <c>lbu 0x38..0x3B($a0)</c> at 0x80039CB8-0x80039CDC):
    /// frame-delta override enable and value, chase-camera state and the solo HUD switch.
    /// </summary>
    public IReadOnlyList<byte> CameraControl => _cameraControl;
    /// <summary>Transformed frame reference vertex at entity +0x5C.</summary>
    public Vec3 CameraReferenceVertex { get; private set; }
    /// <summary>The matrix at entity +0x2C..+0x4F.</summary>
    internal IReadOnlyList<int> CameraBasis => _cameraBasis;

    /// <summary>
    /// The words past the end of the 0x120-byte type-80 block that <c>gOrientEntityBasis</c> reads
    /// (<c>gOrientEntityBasis.c:5-14</c>): +0x12A, +0x130, +0x136 and the vector at +0x140.
    /// </summary>
    /// <remarks>
    /// The block comes from the 0x168-byte pool (<c>gInitializeMissionModule.c</c>
    /// <c>func_80017C68(0x168, 0x82, 0x118, 0x64, 0xFC, 0x145)</c>; <c>gAllocMemory.c</c> mode 3 takes
    /// the first stride that fits), so the reads stay inside its own slot. Neither
    /// <c>gCreateFixedPool</c> nor <c>gTakeFixedPoolSlot</c> clears a slot, so retail finds whatever
    /// the previous occupant or load left there. The port has no such memory: the words default to 0,
    /// a clean slot, which is an assumption and not a retail value.
    /// </remarks>
    internal readonly record struct CameraSlotTail(short Yaw12A, short Pitch130, short Roll136,
        int X140, int Y144, int Z148);

    /// <summary>See <see cref="CameraSlotTail"/>.</summary>
    internal CameraSlotTail SlotTail { get; set; }

    internal void BindCameraOverride(Action<int, LiveEntity, uint>? focusMessage,
        Func<SpawnedCsacUnit, int, int, int, RailTarget?>? findRailTarget)
    {
        _cameraFocusMessage = focusMessage;
        _cameraFindTarget = findRailTarget is null
            ? null : (type, value, range) => findRailTarget(this, type, value, range);
    }

    private void InitializeCameraOverride()
    {
        // gBindModelInstanceWithMatrix.c copies the identity matrix when the asset list names a model.
        if (Model is not null) MechWalker.RotationMatrix(0, 0, 0, _cameraBasis);
        var record = SourceSlot.Record;
        for (int i = 0; i < 4; i++) _cameraControl[i] = (byte)record.U8(0x38 + i);     // :85-88
        var rail = new RailPathMover { TurnBackArm = TurnBackCamera };
        rail.Initialize(record, _cameraPathNetwork,
            _nextRandom ?? throw new InvalidOperationException("Camera override requires the level random stream."),
            _cameraFindTarget, tuningOffset: 0x24);                                    // :89
        if (Model is { FrameBounds.Count: > 0 } model)
            rail.ChildEntry = frame => (uint)frame < (uint)model.FrameBounds.Count
                && model.FrameBounds[frame] is { Length: >= 5 } entry ? (entry[1], entry[4]) : null;
        RailMover = rail;
        if (rail.IsInitialized) SyncFromRailMover();
        Flags &= 0x7FFFFFFFu;                                                          // :90
        RefreshCameraReference();                                                      // :91-102
        _cameraFocusMessage?.Invoke(2, this, CameraRailFlags);                         // :104
    }

    /// <summary>
    /// <c>gStepPathMover.c:253-256</c> on the type-80 block: the matrix of the target yaw turned half
    /// round, the reference vertex through it at the position of the last step, then
    /// <c>gOrientEntityBasis</c>, which overwrites that matrix again.
    /// </summary>
    private void TurnBackCamera()
    {
        if (RailMover is not { } rail) return;
        MechWalker.RotationMatrix((rail.TargetYaw + 0x800) & 0xFFF, 0, 0, _cameraBasis);
        RefreshCameraReference();
        OrientCameraBasis(rail);
    }

    /// <summary>
    /// <c>gOrientEntityBasis</c> (<c>func_80037EB4</c>, <c>gOrientEntityBasis.c:64-102</c>) as it runs
    /// on a type-80 block. The function addresses the class-5 layout, whose rail flags are at +0x118
    /// and whose heading words lie behind them. With the rail at +0xA0 the same offsets hit other
    /// words: +0x118 is the rail's +0x78 (z of the unit vector of the segment being entered), +0xB0 and
    /// +0xB4 are its next-segment deltas (+0x10/+0x12 as one word, +0x14), and +0x12A and up lie behind
    /// the block (<see cref="CameraSlotTail"/>).
    /// </summary>
    private void OrientCameraBasis(RailPathMover rail)
    {
        uint flags = unchecked((uint)rail.NextVector[2]);
        var tail = SlotTail;
        if ((flags & 0x200) != 0)
        {
            // func_80066F78 with a3 = 0: the bare terrain query, no dynamic objects.
            var ground = _probeGround?.Invoke(new Vec3(rail.X, rail.Y, rail.Z));
            if ((flags & 0x100) == 0)
            {
                // :70-74: one part surface normal, three parts of the current up row.
                var normal = ground?.Normal ?? new Vec3(0, 0x10000, 0);
                int[] up =
                {
                    unchecked(normal.X + _cameraBasis[3] * 3) >> 2,
                    unchecked(normal.Y + _cameraBasis[4] * 3) >> 2,
                    unchecked(normal.Z + _cameraBasis[5] * 3) >> 2,
                };
                // gBuildBasisFromPair.c: row 0 = normalized first x second, row 2 = row 0 x first.
                var row0 = new int[3];
                MechMath.GteCross(up, new[] { tail.X140, tail.Y144, tail.Z148 }, row0);
                MechMath.Normalize(row0);
                var row2 = new int[3];
                MechMath.GteCross(row0, up, row2);
                row0.CopyTo(_cameraBasis, 0);
                up.CopyTo(_cameraBasis, 3);
                row2.CopyTo(_cameraBasis, 6);
                return;
            }
            if (ground is { } snapped) rail.Y = snapped.Height;                        // :66
        }
        if ((flags & 0x100) != 0)
        {
            int[] yaw = { tail.Z148, 0, unchecked(-tail.X140), 0, 0x10000, 0, tail.X140, 0, tail.Z148 };
            yaw.CopyTo(_cameraBasis, 0);                                               // :76-90
            return;
        }
        int pitch = tail.Pitch130, roll = tail.Roll136;                                // :92
        if (flags >> 30 != 0)                                                          // :94
        {
            pitch = unchecked((ushort)rail.NextDx | (rail.NextDy << 16));
            roll = rail.NextDz;
        }
        MechWalker.RotationMatrix(tail.Yaw12A, pitch, roll, _cameraBasis);             // :95
        RefreshCameraReference();                                                      // :96-101
    }

    // :91-102 and :109-120. The frame word +0x70 stays 0: gInitModelInstance clears it and this
    // handler never calls gSetModelFrame. The rail owns the entity's +0x50 while it has a route.
    private void RefreshCameraReference()
    {
        var position = RailMover is { Network: not null } rail ? new Vec3(rail.X, rail.Y, rail.Z) : new Vec3(X, Y, Z);
        CameraReferenceVertex = Model is { FrameBounds.Count: > 0 } model
            && model.FrameBounds[0].Length >= 3
            ? MapObjectModelMath.ReferenceVertex(_cameraBasis, position, model.FrameBounds[0])
            : position;
    }

    private void StepCameraOverride(int dt)
    {
        // gApplyCameraOverrideOpcode73.c:47-60 scans and compacts before the rail pass.
        if (CommandQueue is { } queue)
        {
            for (int i = 0; i < EntityCommandQueue.SlotCount && queue[i].Kind != 0;)
            {
                if (queue[i].Kind != 0x73) { i++; continue; }
                _cameraControl[2] = queue[i].Value;
                queue.RemoveAt(i);
            }
            RailMover?.BindCommandQueue(queue);
        }
        if (RailMover is { } rail && _nextRandom is not null)
        {
            int changed = rail.UpdatePathMoverMotion(dt, _nextRandom, _querySurfaceHeight, _cameraFindTarget);
            if (rail.Network is not null) SyncFromRailMover();
            if (changed != 0) RefreshCameraReference();                                // :109-120

            if (rail.Retired && _world is not null) LiveEntity.Retire(this, _world);
        }
        _cameraFocusMessage?.Invoke(6, this, CameraRailFlags);                         // :121-129
    }
    public CsacSpawnerSlot SourceSlot { get; }
    public int EntityType { get; }
    public EntityHandlerKind Handler { get; }
    public int ModelId { get; }
    /// <summary>
    /// The mission model bound to the spawned instance (entity +0x28), resolved from the spawner's
    /// <see cref="CsacUnitSpawner.ResolveModel"/>, or null when the caller has no model table. The
    /// 3DBB records back the coarse collision centre (obj+0x5C) and the model-part test.
    /// </summary>
    public Model? Model { get; internal set; }

    /// <summary>obj+0x18, the live team byte.</summary>
    public int Team => Team18;

    public int X { get; set; }
    public int Y { get; set; }
    public int Z { get; set; }
    /// <summary>
    /// The gun pose of a supported linked type-8 spawn: the type-11 base's instance matrix
    /// (<see cref="BaseModel"/>/<see cref="BasePose"/>, drawn through <see cref="LinkedBase"/>) and
    /// the unit's own turret matrix.
    /// </summary>
    public LinkedTurretPlacement? LinkedTurret { get; internal set; }
    /// <summary>
    /// The type-11 base at <c>obj +0x104</c> of a linked type-8 spawn as the live entity it is in
    /// retail (<c>gInitObjectFromDef.c:280-301</c>, <see cref="CsacLinkedBaseEntity"/>), or null
    /// when this unit is not a linked turret. It is a member of the world in its own right: it takes
    /// the runtime id after the unit's and is linked into <c>D_8009FA40</c> before it
    /// (<c>8004D444.c:57-59</c>).
    /// </summary>
    public CsacLinkedBaseEntity? LinkedBase { get; internal set; }
    /// <summary>
    /// The type-6 linked prop of a spawn whose record is dispatch type 6 (gHandleLinkedPropEntity
    /// for kind 6): its init is the message-2 branch of gInitObjectFromDef without a child and its
    /// tick the message-6 gUpdatePropTick. Mutually exclusive with <see cref="LinkedTurret"/>.
    /// </summary>
    public LinkedPropPlacement? LinkedProp { get; internal set; }
    /// <inheritdoc/>
    int IEntityCommandTarget.CommandGroup => Group17;

    /// <summary>
    /// obj +0x0C: the four { kind, value } command slots gSendEntityCommand fills (8004DA84.c:57-63).
    /// Bound by <see cref="PurchasePadSystem.SendEntityCommand"/> to the slots it fills, so the
    /// linked-prop tick consumes what the script sends store; null until the first send.
    /// </summary>
    public EntityCommandQueue? CommandQueue { get; set; }
    /// <summary>Normalized horizontal facing X in 16.16 fixed-point (0x10000 = 1.0).</summary>
    public int DirX { get; set; }
    /// <summary>Normalized horizontal facing Z in 16.16 fixed-point (0x10000 = 1.0).</summary>
    public int DirZ { get; set; }
    /// <summary>Retail type-9 hover mover state (<c>80032180.c</c>/<c>800324E0.c</c>), or null for other types.</summary>
    public HoverEnemy? HoverMover { get; }
    /// <summary>
    /// Height-grid adapter handed to <see cref="HoverEnemyTick"/> for type-9 units (null for other
    /// types); exposes the bilinear <c>80069A38</c> result next to the point ground probe.
    /// </summary>
    public IHoverEnemyWorld? HoverWorld => _hoverWorld;
    /// <summary>Retail type-5/28 rail path mover (<c>80050E0C.c</c>/<c>8005027C.c</c>/<c>8003802C.c</c>), or null when absent.</summary>
    public RailPathMover? RailMover { get; private set; }
    /// <summary>True when this unit has an initialized retail locomotion mover.</summary>
    public bool IsMobile => HoverMover is not null || RailMover is { IsInitialized: true };
    /// <summary>
    /// The per-type handler func_8002AE54 installs for this dispatch type (types 5, 9 and 28),
    /// or null for the other records a Csac request can carry.
    /// </summary>
    public ArmyTypeHandler? ArmyHandler { get; }
    /// <summary>Entity + 0xA0 attack scheduler slot of the army handler, or null.</summary>
    public AttackSlot? AttackSlot => ArmyHandler?.Slot;
    /// <summary>
    /// The unit's animation track (entity +0x120 with the queue at +0x0C), or null when its model has
    /// no clip table. The draw path submits <see cref="UnitAnimation.Frame"/> through gSetModelFrame
    /// (800324E0.c:163-164, 800382B4.c:282-283).
    /// </summary>
    public UnitAnimation? Animation { get; }
    /// <summary>Specialized mission runtime created on spawn (null for other dispatch types).</summary>
    public IRegisteredMapObject? RuntimeObject { get; internal set; }
    /// <summary>Spawn mode argument passed by func_800616A0 to func_8006125C (1 = normal/timer, 0 = high-nibble burst).</summary>
    public int SpawnMode { get; }
    /// <summary>Number of message-6 ticks received from <see cref="LiveObjectRegistry.BroadcastMessage6"/>.</summary>
    public int Message6Count { get; private set; }
    /// <summary>Last delta passed via message 6.</summary>
    public int LastDelta { get; private set; }
    /// <summary>Optional custom message handler callback for per-type runtime behaviour.</summary>
    public Func<SpawnedCsacUnit, int, int, int, int>? MessageHandler { get; set; }

    public int OnMessage(int message, int arg2, int arg3)
    {
        if (Handler == EntityHandlerKind.CameraOverride) return 0; // EntityWorld delivers message 6.
        if (message == LiveObjectRegistry.MessageFrameTick)
        {
            Message6Count++;
            LastDelta = arg2;
            if (RuntimeObject is null && arg2 > 0)
                StepRetailMover(arg2);
        }
        int runtimeResult = RuntimeObject?.OnMessage(message, arg2, arg3) ?? 0;
        SyncRuntimePosition();
        return MessageHandler?.Invoke(this, message, arg2, arg3) ?? runtimeResult;
    }

    private void StepRetailMover(int dt)
    {
        if (LinkedTurret is { } linked)
        {
            // asm 0x8002CC84-0x8002CC94: the linked-prop tick steps the obj +0xA0 scheduler slot
            // BEFORE steering; on an acquisition hit func_800600E8 writes the target pair at
            // slot +0x18/+0x1C = obj +0xB8/+0xBC (asm 0x80060208/0x80060214), which gUpdatePropTick
            // then validates and aims at (gHandleLinkedPropEntity.c:136-140, gUpdatePropTick.c:181-291).
            // gUpdatePropTick.c:171 (`if (!self->model) return 0;`, asm 0x8002CC60-68) returns
            // before that scheduler step (:172) and before all steering when obj +0x28 - the
            // gun object's own model, LinkedTurretPlacement.GunModel - is null; Create tolerates
            // a missing gun model, so the single retail early return suppresses BOTH halves here.
            // gUpdatePropTick.c:170 (asm 0x8002CC58) runs the +0xC command queue BEFORE that
            // guard, so the opcodes 0x29..0x2D are consumed even for a gunless turret.
            if (CommandQueue is { } commands && commands[0].Kind != 0)
                linked.DispatchModelVariantCommands(commands);
            if (linked.GunModel is not null)
            {
                StepArmyAttack(dt);
                // gUpdatePropTick.c:195: the prop's own search runs over the unit's entity block
                // (its D_800A8F90 entry) and the candidate table; StepArmyAttack synced the block.
                // :293-296 (done:) still advances the gun's own track after the flag-0x04 exit and
                // after the spin, so the track rides along with the tick that owns it.
                linked.Tick(dt, _attackOwner, _attackWorld, Animation);
            }
            return;
        }

        if (LinkedProp is { } prop)
        {
            // Kind 6 runs the same gUpdatePropTick (func_8002CC30): the +0xC queue first (:170),
            // then the +0x28 model guard (:171), the scheduler step (:172), steering, and anim (:293-296).
            prop.StepMessage6(dt, CommandQueue, _attackOwner, _attackWorld, Animation, SyncAttackOwner);
            return;
        }

        if (HoverMover is { } hover && _hoverWorld is not null)
        {
            if (X != hover.Pos[0] || Y != hover.Pos[1] || Z != hover.Pos[2])
            {
                hover.Pos[0] = X;
                hover.Pos[1] = Y;
                hover.Pos[2] = Z;
            }
            _hoverWorld.RefreshTrackedTarget(hover);
            SyncAttackOwner();
            // 80032F3C.c:72-73 -> 800324E0.c:154-386
            HoverEnemyTick.Tick(hover, dt, _hoverWorld);
            SyncFromHoverMover();
            SyncAttackOwner();
            return;
        }

        if (EntityType == Type26EntityType)
        {
            StepType26RetailMover(dt, RailMover);
            return;
        }
        if (RailMover is { IsInitialized: true } rail && _nextRandom is not null)
        {
            int offsetX = unchecked(X - rail.X);
            int offsetY = unchecked(Y - rail.Y);
            int offsetZ = unchecked(Z - rail.Z);
            // 800382B4.c:295 -> 8003802C.c:92 -> 80050D14.c:59 -> 8005027C.c:119-427
            Func<int, int, int>? ground = _groundSampler is not null
                ? (x, z) => _groundSampler(x, z) ?? Y
                : null;
            rail.ModelFrame = Animation?.Frame ?? 0;
            rail.Step(dt, _nextRandom, ground, _querySurfaceHeight);
            X = unchecked(rail.X + offsetX);
            Y = unchecked(rail.Y + offsetY);
            Z = unchecked(rail.Z + offsetZ);
            DirX = rail.Dir[0];
            DirZ = rail.Dir[2];
            // func_800382B4 message 9 tail: func_80060238 on the +0xA0 slot (800382B4.c:292-293).
            StepArmyAttack(dt);
            if (_carrierSlotCleared && _world is not null)
            {
                // gHandleType28Entity.c:86-96: the class-5 tick (the rail step and the gated +0xA0
                // tail above) ran first; now tick every present child (gUpdateMountedTurret) and
                // run the flag/health sync tail (gHandleType28Entity.c:114-141).
                foreach (var child in Children.OfType<MountedCarrierChildEntity>())
                    child.StepFromParent(dt, copyHealthBeforeTick: false);
                SyncChildDamage(_world);
            }
            if (rail.Retired && _world is not null)
                LiveEntity.Retire(this, _world);
            return;
        }

        if (EntityType == Type11EntityType && Animation is { IsAnimated: true } anim)
        {
            // gHandleType11EntityMessages.c:91-95: while model->unk10 != 0,
            // gAdvanceAnimTrack(object, object->unkA0, data, 0) and gSetModelFrame(&object->model, object->unkAC).
            anim.Advance(dt);
        }
    }

    /// <summary>
    /// Type-26 frame step (<c>gHandleType26Entity.c:127-129</c> -> <c>gUpdateType26Actor.c:124-165</c>):
    /// drives the track and scheduler through the actor's <c>+0x162/+0x15F</c> gating instead of
    /// the class-5 unconditional <c>fireFlag: 1</c> tail.
    /// </summary>
    private void StepType26RetailMover(int dt, RailPathMover? rail)
    {
        var record = SourceSlot.Record;
        // gUpdateType26Actor.c:123, before the state-dependent speed and scheduler consumers.
        Type26StateCommands.Process(CommandQueue, ref _type26State15F, ref _type26Flags160, _type26SpeedLimit158, rail);
        byte mode15F = _type26State15F;
        byte clip164 = (byte)record.U8(0x4A);
        byte clip167 = (byte)record.U8(0x4E);
        byte clip15E = (byte)(Animation?.Track.ClipIndex ?? 0);
        if (_type26AttackState162 != 0 && clip15E != clip164 && clip15E != unchecked((byte)(clip164 + 1)))
            _type26AttackState162 = 0;

        int speed = clip15E == clip167
            ? unchecked(dt * 21)
            : (_type26AttackState162 != 0 || mode15F is 7 or 8)
                ? dt
                : unchecked((rail?.CurrentSpeed ?? 0) * dt);

        if (Animation is { IsAnimated: true } anim && anim.Track.Clips is { Count: > 0 } clips)
        {
            uint ev = anim.Advance(speed) >> 1;
            while (ev != 0)
            {
                switch (ev)
                {
                    case 1:
                        if (StepArmyAttack(dt, fireFlag: 0) != 0)
                        {
                            _type26AttackState162 = 2;
                            int nextClip = clip164 + 1;
                            if ((uint)nextClip < (uint)clips.Count)
                                MechAnimation.Play(anim.Track, nextClip, 1, 1);
                        }
                        break;
                    case 2:
                        _type26AttackState162 = 1;
                        if (ArmyHandler is { } handler && _attackOwner is not null && _attackWorld is not null)
                        {
                            SyncAttackOwner();
                            EnemyWeaponFire.FireUnchecked(handler.Slot, _attackOwner, _attackOwner, 1, _attackWorld);
                        }
                        break;
                    case 3:
                        if (_world is not null) LiveEntity.RetireBase(this, _world, retire: true, footprint: true);
                        return;
                }
                ev >>= 6;
            }
            if (rail is not null) rail.ModelFrame = anim.Frame;
        }

        if (_type26AttackState162 == 0 && mode15F is not (7 or 8))
            StepArmyAttack(dt, fireFlag: 1);

        if (mode15F == 7 || _nextRandom is null || rail is not { IsInitialized: true }) return;

        int offsetX = unchecked(X - rail.X);
        int offsetY = unchecked(Y - rail.Y);
        int offsetZ = unchecked(Z - rail.Z);
        Func<int, int, int>? ground = _groundSampler is not null
            ? (x, z) => _groundSampler(x, z) ?? Y
            : null;
        if (CommandQueue is { } commands) rail.BindCommandQueue(commands);
        rail.Step(dt, _nextRandom, ground, _querySurfaceHeight);
        X = unchecked(rail.X + offsetX);
        Y = unchecked(rail.Y + offsetY);
        Z = unchecked(rail.Z + offsetZ);
        DirX = rail.Dir[0];
        DirZ = rail.Dir[2];
        if (rail.Retired && _world is not null)
            LiveEntity.Retire(this, _world);
    }

    /// <summary>
    /// Runs the attack scheduler step for <paramref name="dt"/> when the unit owns an actor block
    /// and an attack world: the army handler's slot for the mobile types, or the linked turret's
    /// obj +0xA0 slot (asm 0x8002CC84-0x8002CC94); otherwise it is the retail <c>+0xA0 == 0</c>
    /// guard (800382B4.c:292, 800324E0.c:372).
    /// </summary>
    private int StepArmyAttack(int dt) => StepArmyAttack(dt, fireFlag: 1);

    private int StepArmyAttack(int dt, int fireFlag)
    {
        if (_attackOwner is null || _attackWorld is null)
            return 0;
        SyncAttackOwner();
        // gInitType28Entity.c:76-77 cleared this carrier's +0xA0 word: the class-5 tail
        // (gHandleType5Entity.c:292-294) skips the scheduler step, so the carrier itself never
        // fires - its mounted children step the slots they copied at spawn.
        if (_carrierSlotCleared)
            return 0;
        if (ArmyHandler is { } handler)
            return handler.Step(dt, _attackOwner, _attackWorld, fireFlag);
        if (LinkedTurret is { Slot.Definition: not null } linked)
            return EnemyAttackScheduler.Step(linked.Slot, dt, _attackOwner, null, fireFlag, _attackWorld);
        if (LinkedProp is { Slot.Definition: not null } prop)
            return EnemyAttackScheduler.Step(prop.Slot, dt, _attackOwner, null, fireFlag, _attackWorld);
        return 0;
    }

    /// <summary>
    /// Gives a linked type-8 turret or type-6 prop with an armed +0xA0 slot its own entity block
    /// in the attack world: func_80060238 uses it as the actor and func_800600E8 as the search
    /// context (8004E80C.c:113-134 reads its position), and it joins the candidate table like
    /// every spawned entity (8004D4F8.c:56-59).
    /// </summary>
    internal void ArmLinkedPropAttack(EnemyWorld attackWorld)
    {
        if (LinkedTurret is not { Slot.Definition: not null } && LinkedProp is not { Slot.Definition: not null }) return;
        _attackOwner = LinkedPropPlacement.CreateAttackOwner(attackWorld, EntityType, Team, RecordId);
        _attackOwner.Source = this;
        SyncAttackOwner();
    }

    /// <summary>
    /// Publishes the unit's live position, facing and team into its actor block, and binds the
    /// block's +0x0C view to the entity's own command slots.
    /// </summary>
    private void SyncAttackOwner()
    {
        if (_attackOwner is null) return;
        // func_80060238 (gStepAttackScheduler.c:162-167) applies the commands of its arg2, the
        // entity block itself, whose +0x0C slots are gSendEntityCommand's store (8004DA84.c:57-63):
        // the attack opcodes 0x1E..0x26 sent to this unit must reach func_8005FFB8 through THIS
        // entity's queue. The turret, hover and rail paths all step through here
        // (StepArmyAttack), exactly like the C, which passes the entity block on every caller.
        if (CommandQueue is { } commands)
            _attackOwner.BindCommandQueue(commands);
        ArmyHandler?.Slot.Target18?.FollowSource();
        if (LinkedProp is { } prop)
        {
            prop.SyncAttackOwner(_attackOwner, X, Y, Z, Team, Flags);
            return;
        }
        _attackOwner.PositionX = X;
        _attackOwner.PositionY = Y;
        _attackOwner.PositionZ = Z;
        // obj +0x68 of the same block: the model-instance radius gInitModelInstance
        // (func_80013AF0) writes from frame 0 of the unit's own model, which the linked tick's
        // target search subtracts as self->radius (gUpdatePropTick.c:206).
        _attackOwner.Radius68 = CollisionCoordOf().Radius;
        if (LinkedTurret is { } linked)
        {
            // obj +0x5C of a linked prop is the transformed frame vertex the tick keeps current
            // (gUpdatePropTick.c:283-285); acquisition and fire aim through it.
            _attackOwner.Vec5CX = linked.ReferenceVertex.X;
            _attackOwner.Vec5CY = linked.ReferenceVertex.Y;
            _attackOwner.Vec5CZ = linked.ReferenceVertex.Z;
            // obj +0x44..+0x4C (= matrix +0x18/+0x1C/+0x20 = TurretPose.W[6..8], row 2 in the
            // row-major W layout) and its +0x78 cache: the turret's live forward vector, which
            // gFireEntityWeapon.c:303 dots against the aim vector in the angle gate and
            // gUpdatePropTick.c:289-291 rebuilds every tick - not the spawn direction.
            _attackOwner.FacingX = linked.TurretPose.W[6];
            _attackOwner.FacingY = linked.TurretPose.W[7];
            _attackOwner.FacingZ = linked.TurretPose.W[8];
            _attackOwner.HeadingX = linked.TurretPose.W[6];
            _attackOwner.HeadingY = linked.TurretPose.W[7];
            _attackOwner.HeadingZ = linked.TurretPose.W[8];
        }
        else
        {
            _attackOwner.Vec5CX = X;
            _attackOwner.Vec5CY = Y;
            _attackOwner.Vec5CZ = Z;
            _attackOwner.FacingX = DirX;
            _attackOwner.FacingY = 0;
            _attackOwner.FacingZ = DirZ;
            _attackOwner.HeadingX = DirX;
            _attackOwner.HeadingY = 0;
            _attackOwner.HeadingZ = DirZ;
        }
        _attackOwner.Team14 = unchecked((ushort)Team);
        _attackOwner.FlagWord24 = Flags;
        // A retired unit must stop being a candidate of func_8004E80C (8004E80C.c:131).
        _attackOwner.State1C = (Flags & RetiredFlag) != 0 ? unchecked((short)-1) : (short)0;
    }

    internal void RetireAttackOwner()
    {
        if (_attackOwner is null) return;
        _attackOwner.Id = 0;
        _attackOwner.FlagWord24 = Flags | RetiredFlag;
        _attackOwner.State1C = unchecked((short)-1);
    }

    private void SyncFromHoverMover()
    {
        if (HoverMover is not { } hover) return;
        X = hover.Pos[0];
        Y = hover.Pos[1];
        Z = hover.Pos[2];
        DirX = hover.Dir[0];
        DirZ = hover.Dir[2];
    }

    private void SyncFromRailMover()
    {
        if (RailMover is not { } rail) return;
        X = rail.X;
        Y = rail.Y;
        Z = rail.Z;
        DirX = rail.Dir[0];
        DirZ = rail.Dir[2];
    }

    private sealed class CsacHoverWorld : IHoverEnemyWorld
    {
        private readonly Func<int> _nextRandom;
        private readonly Func<int, int, int?>? _groundSampler;
        private readonly HeightGrid? _heightGrid;

        internal SpawnedCsacUnit? Owner { get; set; }
        internal EntityWorld? World { get; set; }

        public CsacHoverWorld(Func<int> nextRandom, Func<int, int, int?>? groundSampler, HeightGrid? heightGrid)
        {
            _nextRandom = nextRandom;
            _groundSampler = groundSampler;
            _heightGrid = heightGrid;
        }

        public int NextRandom() => _nextRandom();
        // 800324E0.c:330 calls gSampleHeightGridBilinear (80069A38) on the mission's coarse grid;
        // the point probe func_80066F78 stays the fallback for callers without a grid and for the
        // separate gGetGroundHeight uses (800324E0.c:368, 8003802C.c:102).
        public int SampleHeightBilinear(int[] pos) => _heightGrid is not null
            ? _heightGrid.Sample(pos)
            : _groundSampler?.Invoke(pos[0], pos[2]) ?? 0;
        public int GetGroundHeight(int[] pos) => _groundSampler?.Invoke(pos[0], pos[2]) ?? 0;
        public HoverEnemyHit? FindTargetEntity(HoverEnemy o)
        {
            if (Owner is not null && AttackWorld is { } world && AttackOwner is { } owner)
            {
                Owner.SyncFromHoverMover();
                Owner.SyncAttackOwner();
                // gUpdateHoverEnemy.c:171-175: gFindTargetEntity(o, o->f105, o->f106, o->f104,
                // o->f108 << 4, 0xFFFF0000, 0). State 0 survives gUpdateHoverEnemy.c:228-237 only
                // while o->fC8 != 0, which is what allows the tail at gUpdateHoverEnemy.c:371-373
                // to step the +0xA0 attack scheduler.
                var found = EnemyAttackScheduler.FindTargetEntity(
                    owner,
                    world.Entities.ToArray(),
                    o.F105,
                    o.F106,
                    o.F104,
                    o.F108 << 4,
                    unchecked((int)0xFFFF0000),
                    0,
                    _nextRandom);
                if (found is not null)
                {
                    _trackedEntity = found;
                    _trackedHit = new HoverEnemyHit
                    {
                        Id = found.Id,
                        F14 = found.Team14,
                        Pos = new[] { found.PositionX, found.PositionY, found.PositionZ },
                    };
                    return _trackedHit;
                }
            }
            _trackedEntity = null;
            _trackedHit = null;
            return null;
        }

        internal EnemyWorld? AttackWorld { get; set; }
        internal EnemyEntity? AttackOwner { get; set; }
        private EnemyEntity? _trackedEntity;
        private HoverEnemyHit? _trackedHit;

        internal void RefreshTrackedTarget(HoverEnemy o)
        {
            if (_trackedEntity is { } entity && _trackedHit is { } hit && ReferenceEquals(o.C8, hit))
            {
                hit.Id = entity.Id;
                hit.F14 = entity.Team14;
                hit.Pos[0] = entity.PositionX;
                hit.Pos[1] = entity.PositionY;
                hit.Pos[2] = entity.PositionZ;
            }
            else
            {
                _trackedEntity = null;
                _trackedHit = null;
            }
        }

        // 800324E0.c:372-373 steps the entity's +0xA0 slot; the unit forwards that to its
        // ArmyTypeHandler slot so a type-9 drone fires from the same place as retail.
        public Func<int, int>? AttackStep { get; set; }
        public void StepAttackScheduler(HoverEnemy o, int dt)
        {
            Owner?.SyncFromHoverMover();
            AttackStep?.Invoke(dt);
        }
        public void SpawnEntitySlotTypes(int tableIndex, HoverEnemy o, RetireOwnerRecord? a2, int a3, int a4) { }
        public void FlagQuartileChange(HoverEnemy o, int previousHealth)
        {
            if (Owner is not { } unit || World is not { } world) return;
            // Sync +0x1E/+0x19/+0x20 onto the unit; unit.Health reads HoverMover.F1C live so the
            // caller's post-hook `o.F1C = -1` reaches ProcessDeferredUpdates as unk1C < 0.
            unit.MaxHealth = unchecked((short)o.F1E);
            unit.Flags19 = o.F19;
            unit.SlotIndex = o.F20;
            if (!ReferenceEquals(unit.HoverMover, o)) unit.Health = o.F1C;
            LiveEntity.FlagQuartileChange(unit, world, previousHealth);
        }
        public int SessionWord13() => 0;
        public int FrameTime() => 0;
        public void RunDeathScript(HoverEnemy o) { }
        public bool IsPlayerBlockClass(int id) => false;
        public void CreditPlayerKill() { }
        public void AdvanceAnimation(HoverEnemy o, int dt)
        {
            // gUpdateHoverEnemy.c:162-165: gAdvanceAnimTrack(o, o + 0x120, dt, 0) and
            // gSetModelFrame(o->unk28, o->unk12C).
            if (o.Animation is not { } anim) return;
            anim.Advance(dt);
            o.F12C = anim.Frame;
        }
    }

    /// <summary>Scratch rotation for <see cref="FillBasis"/> and the coarse-centre refresh.</summary>
    private readonly int[] _basis = new int[9];

    /// <summary>
    /// The basis gInitType11Entity writes at entity +0x2C (<c>gInitType11Entity.c:163-180</c>), or
    /// null for the other dispatch types. Set once at spawn from the slope-aligned pair
    /// (<c>:163-169</c>) when <c>+0x25 &amp; 1 != 0</c> and a normal probe is supplied, otherwise
    /// from the record's yaw at tACT +0x26 (<c>:171-180</c>).
    /// </summary>
    private readonly int[]? _type11Basis;

    /// <summary>
    /// Fills <paramref name="basis"/> with the rotation of this unit, the same basis the draw path
    /// hands to the GTE: the hover basis while the flyer has one, the authored turret basis or fixed
    /// yaw of a ground mover, the authored yaw of a type-11 unit, otherwise the identity.
    /// </summary>
    /// <remarks>
    /// Flyers use the three-axis body basis <c>gUpdateHoverEnemy</c> builds at +0x2C with
    /// gBuildBasisZFromPair (800324E0.c:382); ground movers take the fixed-yaw branch of
    /// gOrientEntityBasis (+0x140 path direction, func_80037EB4, gOrientEntityBasis.c:75-90), which
    /// gStepPathMover re-runs every step (8005027C.c:256); a linked prop uses the turret basis its own
    /// tick builds (gUpdatePropTick.c:176-178/286-288), a type-11 unit the basis its spawn init wrote
    /// (gInitType11Entity.c:163-180). A unit without an initialized mover keeps the identity placement
    /// - testing DirX/DirZ instead would rotate a unit whose rail-mover initialization failed, because
    /// the spawner's default heading is (0x10000, 0).
    /// </remarks>
    public void FillBasis(int[] basis)
    {
        ArgumentNullException.ThrowIfNull(basis);
        if (LinkedTurret is { } linked)
        {
            linked.TurretPose.W.CopyTo(basis, 0);
            return;
        }
        if (LinkedProp is { } prop)
        {
            prop.Pose.W.CopyTo(basis, 0);
            return;
        }
        if (HoverMover is { } hover && (hover.BasisRows[2][0] | hover.BasisRows[2][1] | hover.BasisRows[2][2]) != 0)
        {
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    basis[i * 3 + j] = hover.BasisRows[i][j];
            return;
        }
        if (IsMobile)
        {
            basis[0] = DirZ; basis[1] = 0; basis[2] = -DirX;
            basis[3] = 0; basis[4] = 0x10000; basis[5] = 0;
            basis[6] = DirX; basis[7] = 0; basis[8] = DirZ;
            return;
        }
        if (_type11Basis is { } type11)
        {
            // A type-11 unit keeps the basis its spawn init built (gInitType11Entity.c:163-180); no
            // other arm of the handler rewrites it, so the draw, the collision centre and the
            // ground-object pose all use the spawn basis.
            type11.CopyTo(basis, 0);
            return;
        }
        ModelPartPose.Identity.CopyTo(basis, 0);
    }

    internal void SyncRuntimePosition()
    {
        if (RuntimeObject is Elevator lift)
        {
            (X, Y, Z) = (lift.X, lift.Y, lift.Z);
        }
        else if (RuntimeObject is MountedTurretCarrier carrier)
        {
            (X, Y, Z) = (carrier.Position.X, carrier.Position.Y, carrier.Position.Z);
        }
        if (Coord is { } coord)
            Coord = coord with { X = X, Y = Y, Z = Z };
    }

    /// <summary>
    /// obj+0x5C of this unit for the projectile pair pass and the banded radial walk: see
    /// <see cref="CollisionCoordOf"/>. <see cref="LiveEntity.Coord"/> keeps the world origin and the
    /// first-frame bounds; both consumers of obj+0x5C read the transformed centre.
    /// </summary>
    public override CollisionCoord? PairCoord => Coord is null ? null : CollisionCoordOf();

    /// <summary>
    /// The pair-collision coordinate of this unit at its current position: obj+0x5C is the live matrix
    /// applied to the selected 3DBB frame centre, not the world origin (gUpdateHoverEnemy.c:383-384
    /// for the flyer and the strategic drone, gUpdateFallMotion.c:121-122 and gStepPathMover.c:254-255
    /// for the rail mover, gUpdatePropTick.c:176-178/286-288 for a linked prop, gTickActor.c:378-379
    /// for the generic tick; the spawn-side writers are gInitMoverObject.c:170-182 and
    /// gInitObjectFromDef.c:398, while gInitHoverEnemy writes nothing). The model-part pose keeps the
    /// world origin obj+0x50 as its translation. A unit without a mover takes the same transform
    /// through the identity basis: gInitObjectFromDef.c:398 and gTickActor.c:378-379 are the generic
    /// actor writers and run for a standing unit too, so its centre is not the world origin.
    /// </summary>
    public CollisionCoord CollisionCoordOf()
    {
        if (Model is { } model)
        {
            FillBasis(_basis);
            return CollisionCoord.FromModel(X, Y, Z, model, Animation?.Frame ?? 0, _basis);
        }
        return CollisionCoord.FromFrameBounds(X, Y, Z,
            Model?.FrameBounds ?? (IReadOnlyList<short[]>)Array.Empty<short[]>());
    }

    /// <summary>
    /// The live object fields of this unit for the ground-object query (<c>func_8006320C</c> through
    /// <c>Entry.obj</c>): the flag word at +0x24, the matrix at +0x2C (basis rows plus the world
    /// origin at +0x50), and the frame centre at +0x5C with the probe radius halfword at +0x6E and
    /// the frame index at +0x70.
    /// func_8006320C reads only that halfword (asm 0x80063284 <c>lh 0x46(obj + 0x28)</c>), which
    /// func_80013AF0 writes at 0x80013B44 from frame-0 word 7 (<see cref="CollisionCoord.Width"/>);
    /// the +0x68 dword (0x80013B1C, word 6 &lt;&lt; 4) is the culling radius and is not read by the
    /// probe. The box walk starts at the instance frame index +0x70 (asm 0x800632B4), which the
    /// handler's animation step commits through <c>func_800175F8</c>
    /// (<c>gHandleType5Entity.c:283</c> for the rail mover and its type-28 twin,
    /// <c>gUpdatePropTick.c:293-296</c> for the linked prop).
    /// A unit without a model keeps the unbound radius 0, which makes the strict radius
    /// test reject every position, as the null-model branch of the C does.
    /// </summary>
    internal GroundObjectPose GroundObjectPose()
    {
        // obj +0x70: the frame func_800175F8 last committed from the +0x12C / +0xD4 word.
        short frame = Animation?.Frame ?? 0;
        var coord = CollisionCoordOf();
        FillBasis(_basis);
        return new GroundObjectPose(Flags, _basis, X, Y, Z, new Vec3(coord.X, coord.Y, coord.Z),
            (short)coord.Width, frame);                                        // 0x80063284, 0x800632B4
    }
}

/// <summary>
/// Per-participant spawned unit statistics incremented by <c>gTrySpawnRegisteredUnit</c>
/// (<c>8006125C.c:4-7,50-73</c>) when <c>gGameSession-&gt;active == 1</c> (<c>+0x5C</c>).
/// Counters <see cref="Type1"/>..<see cref="Type4"/> correspond to <c>info-&gt;type</c>
/// (<c>tACT +0x1D</c>, values 1..4).
/// </summary>
public sealed class SpawnerUnitStats
{
    public ushort Type1 { get; internal set; }
    public ushort Type2 { get; internal set; }
    public ushort Type3 { get; internal set; }
    public ushort Type4 { get; internal set; }

    internal void Increment(int infoType)
    {
        switch (infoType)
        {
            case 1: Type1++; break;
            case 2: Type2++; break;
            case 3: Type3++; break;
            case 4: Type4++; break;
        }
    }

    internal void Clear() => Type1 = Type2 = Type3 = Type4 = 0;
}

/// <summary>
/// Retail-keyed unit spawner built from parsed <c>Csac</c> <see cref="EntityRecord"/> entries
/// (ports func_80060E74 registration, func_8006158C / func_800614BC command dispatch,
/// func_800616A0 per-frame drain, and func_8006125C gated spawn + statistics).
/// Supersedes the non-retail <see cref="BuildOrderSpawner"/> stopgap when paired with
/// <see cref="PurchasePadSystem"/> and its retail <c>Cfun</c> RPNS timers.
/// </summary>
/// <remarks>
/// <para>
/// Gate predicate note (8006125C.c:47): in retail, <c>gTrySpawnRegisteredUnit</c> calls
/// <c>gInterpretEntityScript(s-&gt;arg1, 0, -1, 0)</c> as its precondition. For every Precinct
/// Assault record the retail gate script is empty (<c>0x00</c>), so the default
/// <see cref="GatePredicate"/> accepts unconditionally. The Precinct Assault unit purchase/price
/// gate lives in the RPNS script pool instead (VM opcodes 25 and 52 decrementing
/// <c>gGameSession[25/26]</c> from RPNS buy-zone scripts, as proven in
/// <c>docs/precinct-assault-map-objects.md</c> in the C repository). The live mission binds
/// <see cref="RunRegisteredScript"/> to execute the two inline scripts against its shared VM.
/// </para>
/// </remarks>
public sealed class CsacUnitSpawner
{
    /// <summary>Fixed capacity matching D_8009F800 (80060E28.c:6).</summary>
    public const int Capacity = LiveObjectRegistry.Capacity;

    /// <summary>Retail spawner command 0x46: pause/resume timer via flags bit 0 (800614BC.c:47-56).</summary>
    public const int CommandSetEnabled = 0x46;

    /// <summary>Retail spawner command 0x47: queue a burst spawn in flags bits 8..11 or 12..15 (800614BC.c:57-86).</summary>
    public const int CommandQueueBurst = 0x47;

    /// <summary>
    /// High-altitude probe Y passed to <see cref="MapObjectRegistry.GroundHeight"/> so
    /// <c>func_80066F78</c> returns the highest floor surface at (X, Z) rather than trapping units
    /// beneath rising terrain.
    /// </summary>
    public const int GroundProbeY = 0x100000;

    private readonly CsacSpawnerSlot?[] _slots = new CsacSpawnerSlot?[Capacity];
    private readonly List<SpawnedCsacUnit> _spawnedUnits = new();
    private readonly Dictionary<int, PathNetwork> _pathNetworks = new();
    private readonly List<PathNetwork> _pathNetworkSlots = new();
    private readonly MapObjectRegistry? _registry;
    private readonly EntityWorld? _world;
    private int _count;
    private int _nextRuntimeId = 20000;

    /// <summary>Creates a spawner with optional map-object and entity-world registration.</summary>
    public CsacUnitSpawner(MapObjectRegistry? registry = null, RetailRandom? random = null, EntityWorld? world = null)
    {
        _registry = registry;
        _world = world;
        Random = random ?? new RetailRandom();
    }

    /// <summary>PRNG used by func_80060E74:135 to seed positive initial respawn delays.</summary>
    public RetailRandom Random { get; set; }

    /// <summary>
    /// Coarse height grid of the loaded mission (<c>gBuildCoarseHeightGrid</c>, func_800695A8),
    /// sampled bilinearly by func_80069A38 for type-9 hover units. Null keeps the point ground
    /// probe for callers without a mission grid.
    /// </summary>
    public HeightGrid? HeightGrid { get; set; }

    /// <summary>
    /// D_800A2300 attack definitions of the loaded mission (<see cref="AttackDefinitionLoader"/>).
    /// Every spawned type 5/9/28 unit resolves its record descriptor against this table
    /// (func_80060668). Null leaves their +0xA0 slots unarmed.
    /// </summary>
    public AttackDefinitionTable? AttackTable { get; set; }

    /// <summary>
    /// Attack world the spawned units fire into (actor blocks, shot sink, target list).
    /// Null keeps the spawner headless: units walk but do not fight.
    /// </summary>
    public EnemyWorld? AttackWorld { get; set; }

    /// <summary>
    /// Clip table of a spawned model (model +0x30), resolved per model id by the scene. Null or an
    /// empty table leaves the unit without an animation track, which is the retail state of every
    /// army model in the shipped Precinct Assault missions (800324E0.c:162 gate).
    /// </summary>
    public Func<int, IReadOnlyList<AnimationClip>?>? AnimationClips { get; set; }

    /// <summary>Mission models used to resolve a type-8 turret's visible base and attachment.</summary>
    public Func<int, Model?>? ResolveModel { get; set; }

    /// <summary>Number of registered Csac spawner slots (D_8009F800.count).</summary>
    public int Count => _count;

    /// <summary>Registered spawner slots in registration order [0..Count-1].</summary>
    public IReadOnlyList<CsacSpawnerSlot> Slots
    {
        get
        {
            if (_count == 0) return Array.Empty<CsacSpawnerSlot>();
            var list = new CsacSpawnerSlot[_count];
            for (int i = 0; i < _count; i++) list[i] = _slots[i]!;
            return list;
        }
    }

    /// <summary>Units spawned by this spawner since creation or the last <see cref="Reset"/>.</summary>
    public IReadOnlyList<SpawnedCsacUnit> SpawnedUnits => _spawnedUnits;

    /// <summary>
    /// Pluggable gate predicate modeling <c>gInterpretEntityScript(s-&gt;arg1, 0, -1, 0)</c> at
    /// 8006125C.c:47. Defaults to accepting every spawn because the retail gate script is 0x00
    /// for every PA record and the price gate resides in the RPNS buy-zone scripts instead.
    /// </summary>
    public Func<CsacSpawnerSlot, int, bool> GatePredicate { get; set; } = static (_, _) => true;

    /// <summary>
    /// Optional post-spawn script hook modeling <c>gInterpretEntityScript(s-&gt;arg2, 0, -1, 0)</c>
    /// at 8006125C.c:76.
    /// </summary>
    public Action<CsacSpawnerSlot, SpawnedCsacUnit>? OnPostSpawnScript { get; set; }

    /// <summary>Type-32 handler invoked at gSpawnTargetableEntityId, before the post-spawn step.</summary>
    public Func<CsacSpawnerSlot, ResupplyActorEntity?>? SpawnResupply { get; set; }

    /// <summary>Run the registered Csac bytecode gate and post-spawn script (gTrySpawnRegisteredUnit).</summary>
    public Func<CsacSpawnerSlot, int, bool>? RunRegisteredScript { get; set; }

    /// <summary>
    /// Optional message handler factory attached to newly spawned <see cref="SpawnedCsacUnit"/>
    /// instances when they are created.
    /// </summary>
    public Func<SpawnedCsacUnit, int, int, int, int>? UnitMessageHandler { get; set; }

    /// <summary>Type-80 focus ownership transitions from gHandleCameraOverrideMsg.</summary>
    public Action<int, LiveEntity, uint>? CameraFocusMessage { get; set; }

    /// <summary>
    /// <c>gFindTargetEntity(self, type, value, 1, range, 0xFFFF0000, 0)</c> over D_800A8F90 for the rail
    /// of a type-80 unit (<c>gSelectNextPathNode.c:114-115</c>). The scene binds it, because the table
    /// is spread over the entity world, the map-object registry, the Sky Captain and the players.
    /// </summary>
    public Func<SpawnedCsacUnit, int, int, int, RailTarget?>? FindRailTarget { get; set; }

    /// <summary>
    /// Optional terrain height sampler <c>(x, z) -&gt; groundY</c> used by spawned units.
    /// When null, falls back to the attached <see cref="MapObjectRegistry.GroundHeight"/> probed at
    /// <see cref="GroundProbeY"/>.
    /// </summary>
    public Func<int, int, int>? GroundHeight { get; set; }

    /// <summary>
    /// Optional <c>func_80067684</c> surface-height-by-rank sampler <c>(x, z, mode) -&gt; height</c>
    /// used by <see cref="RailPathMover"/> vertical transitions (<c>80050B54.c:92</c>) and
    /// <see cref="LoadPathNetworks"/> (<c>800511E4.c:118</c>).
    /// </summary>
    public Func<int, int, int, int>? QuerySurfaceHeight { get; set; }

    /// <summary>
    /// Optional <c>func_80066F78</c> (<c>gGetGroundHeight</c>) surface-normal probe
    /// <c>pos -&gt; GroundProbe</c> used by the type-11 slope-aligned spawn branch
    /// (<c>gInitType11Entity.c:163-169</c>, tACT +0x25 bit 0) and by the linked type-8/33/36
    /// base placements (tACT +0x44 bit 0, todo 231). The production <c>LevelScene</c> setup
    /// binds the bare terrain query (todo 184b); a null probe keeps the yaw-only fallback.
    /// </summary>
    public Func<Vec3, GroundProbe>? ProbeGround { get; set; }

    /// <summary>Loaded <c>Cnet</c> path networks keyed by resource id for type-5 and type-28 rail movers.</summary>
    public IDictionary<int, PathNetwork> PathNetworks => _pathNetworks;

    /// <summary>
    /// Loads all <c>Cnet</c> (<c>0x436E6574</c>) path networks from a mission archive via
    /// <see cref="PathNetwork.LoadFromMission"/> (<c>800511E4.c</c>) and registers them in
    /// <see cref="PathNetworks"/>.
    /// </summary>
    public int LoadPathNetworks(ReadOnlySpan<byte> missionBytes, Func<int, int, int, int>? querySurfaceHeight = null)
    {
        if (querySurfaceHeight is not null)
            QuerySurfaceHeight = querySurfaceHeight;
        var loaded = PathNetwork.LoadFromMission(missionBytes, querySurfaceHeight ?? QuerySurfaceHeight,
            _pathNetworks);
        int fresh = 0;
        foreach (var (id, net) in loaded)
        {
            if (_pathNetworks.ContainsKey(id)) continue;
            _pathNetworks.Add(id, net);
            _pathNetworkSlots.Add(net); // func_800511E4:97-99, in stream order
            fresh++;
        }
        return fresh;
    }

    /// <summary>func_8004F0F0: select a loaded table by slot and change bit 1 for modes 0 or 1.</summary>
    public void SetPathNodeBlocked(int slot, int mode, int entry)
    {
        if ((uint)slot >= (uint)_pathNetworkSlots.Count || (mode != 0 && mode != 1)) return;
        // The original does not bounds-check the entry; managed indexing throws for invalid entries.
        var node = _pathNetworkSlots[slot].Nodes[entry];
        node.NodeFlags = mode == 1 ? (byte)(node.NodeFlags | 2) : (byte)(node.NodeFlags & ~2);
    }

    private int? SampleGround(int x, int z)
    {
        if (GroundHeight is { } sampler)
            return sampler(x, z);
        if (_registry?.GroundHeight is { } registrySampler)
            return registrySampler(new Vec3(x, GroundProbeY, z));
        return null;
    }

    private PathNetwork? ResolvePathNetwork(EntityRecord record)
    {
        foreach (var res in record.Resources)
        {
            if (res.Type == "Cnet" && _pathNetworks.TryGetValue(res.Id, out var net))
                return net;
        }
        return null;
    }

    /// <summary>gGameSession +0x5C: when 1, <see cref="TrySpawn"/> increments per-participant stats (8006125C.c:50).</summary>
    public int SessionActive { get; set; }

    /// <summary>Team id of gSinglePlayerEntity (+0x18), or -1 when absent (8006125C.c:52).</summary>
    public int SinglePlayerTeam { get; set; } = -1;

    /// <summary>Team id of gPlayerEntities[0] (+0x18), or -1 when absent (8006125C.c:54).</summary>
    public int Player0Team { get; set; } = -1;

    /// <summary>Team id of gPlayerEntities[1] (+0x18), or -1 when absent (8006125C.c:56).</summary>
    public int Player1Team { get; set; } = -1;

    /// <summary>Spawn statistics for gSinglePlayerEntity (8006125C.c:52-53,61-70).</summary>
    public SpawnerUnitStats SinglePlayerStats { get; } = new();

    /// <summary>Spawn statistics for gPlayerEntities[0] (8006125C.c:54-55,61-70).</summary>
    public SpawnerUnitStats Player0Stats { get; } = new();

    /// <summary>Spawn statistics for gPlayerEntities[1] (8006125C.c:56-57,61-70).</summary>
    public SpawnerUnitStats Player1Stats { get; } = new();

    /// <summary>Clears all registered spawner slots, tracked spawned units, and spawn statistics.</summary>
    public void Reset()
    {
        Array.Clear(_slots);
        _count = 0;
        _spawnedUnits.Clear();
        SinglePlayerStats.Clear();
        Player0Stats.Clear();
        Player1Stats.Clear();
    }

    /// <summary>
    /// Registers one <c>Csac</c> <see cref="EntityRecord"/> into the 0x80-slot table
    /// (func_80060E74). Returns the created slot, or null when the table is full or the record
    /// is not a Csac record.
    /// </summary>
    public CsacSpawnerSlot? Register(EntityRecord record, CsacSpawnerParameters? parameters = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.Container != EntityContainer.Csac || _count >= Capacity) return null;

        var p = parameters ?? CsacSpawnerParameters.Default;
        // 80060E74.c:129-136: raw delay scaled by 5; negative delay is negated and used directly
        // as the first timer, positive delay draws one PRNG value modulo the scaled delay.
        int scaled = p.RespawnDelayRaw * 5;
        int delay;
        int initialTimer;
        if (scaled < 0)
        {
            delay = -scaled;
            initialTimer = delay;
        }
        else if (scaled > 0)
        {
            delay = scaled;
            initialTimer = (int)((uint)Random.Next() % (uint)delay);
        }
        else
        {
            delay = 0;
            initialTimer = 0;
        }

        var handler = EntityTypeDispatch.ResolveHandler(record.Type);
        var slot = new CsacSpawnerSlot(record, handler, delay, p.MaxConcurrent, p.InitialFlags, p.InitialCount, initialTimer);
        _slots[_count++] = slot;
        return slot;
    }

    /// <summary>
    /// Registers every <c>Csac</c> record from <paramref name="records"/> up to <see cref="Capacity"/>
    /// and returns the number of slots registered.
    /// </summary>
    public int RegisterFromRecords(
        IReadOnlyList<EntityRecord> records,
        Func<EntityRecord, CsacSpawnerParameters?>? parameterResolver = null)
    {
        ArgumentNullException.ThrowIfNull(records);
        int added = 0;
        foreach (var record in records)
        {
            if (record.Container != EntityContainer.Csac) continue;
            if (_count >= Capacity) break;
            var parameters = parameterResolver?.Invoke(record);
            if (Register(record, parameters) is not null)
                added++;
        }
        return added;
    }

    /// <summary>
    /// Load a type-80 Cact through gLoadActorChunk.c:145-164 and gSpawnQueuedEntity:
    /// message 2 runs before the entity is appended, without a targetable-spawn flag.
    /// </summary>
    public SpawnedCsacUnit? SpawnPlacedCameraOverride(EntityRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.Container != EntityContainer.Cact ||
            EntityTypeDispatch.ResolveHandler(record.Type) != EntityHandlerKind.CameraOverride || _world is null)
            return null;
        var slot = new CsacSpawnerSlot(record, EntityHandlerKind.CameraOverride, 0, 0, 0, 0, 0);
        var unit = new SpawnedCsacUnit(_nextRuntimeId++, slot, 0, UnitMessageHandler,
            SampleGround, ResolvePathNetwork(record), Random.Next, QuerySurfaceHeight, _world,
            HeightGrid, AnimationClips?.Invoke(slot.ModelId), AttackTable, AttackWorld, ProbeGround)
        {
            Model = ResolveModel?.Invoke(slot.ModelId),
        };
        unit.BindCameraOverride(CameraFocusMessage, FindRailTarget);
        _world.SpawnBeforeAppend(unit, () =>
        {
            _registry?.QueueOrApplyEntityOccupancy(unit);
            unit.HandleMessage(2, _world, null);
        });
        return unit;
    }

    /// <summary>
    /// Port of func_8006158C (gApplySpawnerCommandById) + func_800614BC
    /// (gApplyRegisteredSpawnerCommand): finds the first registered slot whose record Id matches
    /// <paramref name="recordId"/> and applies command 0x46 or 0x47.
    /// </summary>
    public bool ApplyCommandById(int recordId, int command, int arg2)
    {
        for (int i = 0; i < _count; i++)
        {
            var slot = _slots[i]!;
            if (slot.Record.Id != recordId) continue;
            ApplyCommand(slot, command, arg2);
            return true;
        }
        return false;
    }

    /// <summary>Port of func_800614BC on a resolved spawner slot.</summary>
    public static void ApplyCommand(CsacSpawnerSlot slot, int command, int arg2)
    {
        ArgumentNullException.ThrowIfNull(slot);
        switch (command)
        {
            case CommandSetEnabled:
                if (arg2 != 0)
                {
                    if ((slot.Flags & 1) != 0)
                    {
                        slot.Flags = (ushort)(slot.Flags & 0xFFFE);
                        slot.Timer = 0;
                    }
                }
                else
                {
                    slot.Flags = (ushort)(slot.Flags | 1);
                }
                break;

            case CommandQueueBurst:
                if (slot.TotalSpawned >= slot.MaxConcurrent || slot.RemainingCount == 0)
                    return;
                if (arg2 != 0)
                {
                    uint raw = slot.Flags;
                    uint part = (((raw >> 8) & 0xFu) + 1u) & 0xFu;
                    slot.Flags = (ushort)((raw & 0xF0FFu) | (part << 8));
                }
                else
                {
                    uint raw = slot.Flags;
                    uint high = ((raw & 0xF000u) + 0x1000u) & 0xF000u;
                    slot.Flags = (ushort)((raw & 0x0FFFu) | high);
                }
                break;
        }
    }

    /// <summary>
    /// Port of func_800616A0 (gUpdateRegisteredSpawners): drains queued burst counts (flags
    /// bits 8..11 and 12..15), clears the upper byte of flags, and ticks active interval timers
    /// by <paramref name="elapsed"/>, firing due spawns through <see cref="TrySpawn"/>.
    /// Returns the number of units spawned during this drain pass.
    /// </summary>
    public int Drain(int elapsed)
    {
        int spawned = 0;
        for (int index = 0; index < _count; index++)
        {
            var slot = _slots[index]!;
            int burst1 = (slot.Flags >> 8) & 0xF;
            for (int i = 0; i < burst1; i++)
            {
                if (TrySpawnEntity(slot, spawnMode: 1) is not null) spawned++;
            }
            int burst0 = (slot.Flags >> 12) & 0xF;
            for (int i = 0; i < burst0; i++)
            {
                if (TrySpawnEntity(slot, spawnMode: 0) is not null) spawned++;
            }

            ushort flags = slot.Flags;
            slot.Flags = (ushort)(flags & 0xFF);

            if (slot.TotalSpawned < slot.MaxConcurrent && slot.RemainingCount != 0 && (flags & 1) == 0)
            {
                slot.Timer = unchecked((short)(slot.Timer - elapsed));
                if (slot.Timer < 0)
                {
                    slot.Timer = unchecked((short)(slot.Timer + slot.RespawnDelay));
                    if (TrySpawnEntity(slot, spawnMode: 1) is not null) spawned++;
                }
            }
        }
        return spawned;
    }

    /// <summary>
    /// Port of func_8006125C (gTrySpawnRegisteredUnit): evaluates <see cref="GatePredicate"/>,
    /// updates counters, creates a <see cref="SpawnedCsacUnit"/>, registers it into the attached
    /// <see cref="MapObjectRegistry"/> (when allocated) and <see cref="EntityWorld"/>, and invokes
    /// <see cref="OnPostSpawnScript"/>.
    /// </summary>
    public SpawnedCsacUnit? TrySpawn(CsacSpawnerSlot slot, int spawnMode) =>
        TrySpawnEntity(slot, spawnMode) as SpawnedCsacUnit;

    /// <summary>Spawns the registered handler's entity, including type-32 resupply actors.</summary>
    public LiveEntity? TrySpawnEntity(CsacSpawnerSlot slot, int spawnMode)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (!GatePredicate(slot, spawnMode)) return null;
        if (RunRegisteredScript is { } runScript && !runScript(slot, 0)) return null;

        if (slot.RemainingCount > 0) slot.RemainingCount--;
        slot.TotalSpawned++;

        // 8006125C.c:50-73: update per-participant spawn stats in player-first order when active == 1.
        if (SessionActive == 1)
        {
            int teamId = slot.Record.Team;          // info->id at tACT +0x1C (8006125C.c:8)
            int infoType = slot.Record.U8(0x1D);    // info->type at tACT +0x1D (8006125C.c:8)
            if (SinglePlayerTeam >= 0 && SinglePlayerTeam == teamId)
                SinglePlayerStats.Increment(infoType);
            else if (Player0Team >= 0 && Player0Team == teamId)
                Player0Stats.Increment(infoType);
            else if (Player1Team >= 0 && Player1Team == teamId)
                Player1Stats.Increment(infoType);
        }

        if (slot.Record.Type == ResupplyActorEntity.EntityType)
        {
            // gTrySpawnRegisteredUnit.c:75 dispatches the registered handler directly. A pad is
            // itself the targetable entity; creating a generic wrapper would spend a second id.
            var pad = SpawnResupply?.Invoke(slot);
            RunRegisteredScript?.Invoke(slot, 1);
            return pad;
        }

        var pathNetwork = ResolvePathNetwork(slot.Record);
        var unit = new SpawnedCsacUnit(_nextRuntimeId++, slot, spawnMode, UnitMessageHandler,
            SampleGround, pathNetwork, Random.Next, QuerySurfaceHeight, _world, HeightGrid,
            AnimationClips?.Invoke(slot.ModelId), AttackTable, AttackWorld, ProbeGround);
        // gInitEntityBase (func_8002A5F4) binds the Cobj at entity +0x28; the tick then reads the
        // 3DBB records behind it for obj+0x5C (gUpdateHoverEnemy.c:384, gUpdateFallMotion.c:122).
        unit.Model = ResolveModel?.Invoke(slot.ModelId);
        unit.BindCameraOverride(CameraFocusMessage, FindRailTarget);
        if (unit.RailMover is { } rail && unit.Model is { FrameBounds.Count: > 0 } model)
        {
            // gInitEntityBase (func_8002A5F4) binds the Cobj at entity +0x28.
            // gIndexModelChunks (func_80012E48) points to 3DBB chunk +8, so the
            // extra +8 in gStepPathMoverVerticalMotion (func_80050B54) reaches
            // the first parsed record, with signed halfwords at +2 and +8.
            rail.ChildEntry = frame => (uint)frame < (uint)model.FrameBounds.Count
                && model.FrameBounds[frame] is { Length: >= 5 } entry
                ? (entry[1], entry[4])
                : null;
        }
        if (ResolveModel is { } resolveModel && QuerySurfaceHeight is { } surfaceHeight
            // todo 231 parity: LinkedTurretPlacement.Create takes the slope branch (tACT +0x44
            // bit 0, gInitType11Entity.c:163-169) when given a func_80066F78 surface-normal probe.
            // The scene binds ProbeGround (todo 184b), so a bit-set Csac base takes the same
            // slope branch the Cact loader's scene path supplies; no shipped Csac record sets
            // the bit (todo 231 census), so the branch stays latent on retail data.
            && LinkedTurretPlacement.Create(slot.Record, resolveModel, surfaceHeight, AttackTable,
                probeGround: ProbeGround) is { } placement)
        {
            unit.LinkedTurret = placement;
            var pose = placement.TurretPose;
            (unit.X, unit.Y, unit.Z) = (pose.Tx, pose.Ty, pose.Tz);
            // gInitObjectFromDef.c:280-301: the type-11 base is a second entity at obj +0x104,
            // spawned from the same st block as the unit, with its own model instance (so its own
            // +0x68 radius and its own pair collisions) and the unit as its +0xB4 back-link (:298).
            // gInitType11Entity.c:181-183 starts its track when the base model carries a clip table;
            // no shipped Csac type-8 record has one (todo 251 census), so that path is latent.
            unit.LinkedBase = new CsacLinkedBaseEntity(slot.Record, placement.BaseModel, placement.BasePose,
                unit, AnimationClips?.Invoke(placement.BaseModel.Id) is { Count: > 0 } baseClips
                    ? new UnitAnimation(baseClips, Random.Next)
                    : null);
            // :301: with a base spawned, the parent sets 0x800000 on its own flag word too, which
            // is what makes the pair loop ask its message 10 (800623FC.c).
            unit.Flags |= LiveEntity.PairGateFlag;
            // asm 0x8002CA44-0x8002CA4C armed the obj +0xA0 slot above; the entity block it searches
            // and fires from is the spawned unit's own entry in D_800A8F90 (8004D4F8.c:56-59).
            if (AttackWorld is { } attackWorld)
                unit.ArmLinkedPropAttack(attackWorld);
            // gInitObjectFromDef.c:399-401: st->unk40 (tACT +0x40) bit 0x10 registers the prop as a
            // ground object. No shipped Csac linked-prop record opens this gate (the only shipped
            // record with the bit is the Cact type-6 M4A1 163, loaded by CactLinkedPropLoader); the
            // census is recorded with the close of todo 123 (commit 8149623), whose residual
            // ground-object sites live in docs/todo/253-ground-object-residual-sites.md.
            if ((slot.Record.U8(0x40) & 0x10) != 0)
                _registry?.RegisterGroundObject(GroundObjectEntry.ForEntity(unit, placement.GunModel,
                    0, unit.GroundObjectPose));
        }
        else if (ResolveModel is { } resolve && QuerySurfaceHeight is { } surface
            // The same bound probe as the type-8 call above (todo 184b): kinds 33/36 Csac bases
            // with tACT +0x44 bit 0 take the slope branch instead of keeping the yaw-only base
            // pose; no shipped Csac record sets the bit (todo 231 census), so this stays latent.
            && LinkedPropPlacement.Create(slot.Record, resolve, surface, AttackTable,
                probeGround: ProbeGround) is { } prop)
        {
            // Dispatch type 6: the same handler's init without a child (gInitObjectFromDef.c:297-299,
            // the ground placement of :387-391); the unit is placed at the prop's obj +0x50.
            unit.LinkedProp = prop;
            (unit.X, unit.Y, unit.Z) = (prop.Pose.Tx, prop.Pose.Ty, prop.Pose.Tz);
            if (AttackWorld is { } attackWorld)
                unit.ArmLinkedPropAttack(attackWorld);
            if ((slot.Record.U8(0x40) & 0x10) != 0)
                _registry?.RegisterGroundObject(GroundObjectEntry.ForEntity(unit, prop.Model,
                    0, unit.GroundObjectPose));
        }
        // gInitRailMoverEntity.c:124-126 (asm/us/main.s:46711-46717): the class-5 message-2 setup ends
        // with `if (self->flags & 0x4000) gRegisterGroundObject(self, 0)` on the +0x118 rail flag word
        // (RailMover.Flags, written by gInitRailSegment.c:234 from tACT +0x34). The record flag word
        // at obj +0x24 is not tested there.
        if ((unit.EntityType == BuildOrderSpawner.TankEntityType
                || unit.EntityType == MountedTurretCarrier.EntityType
                || unit.EntityType == SpawnedCsacUnit.Type26EntityType
                || unit.EntityType == BuildOrderSpawner.HeavyTankEntityType)
            && ((unit.RailMover?.Flags ?? 0) & 0x4000) != 0)
            _registry?.RegisterGroundObject(GroundObjectEntry.ForEntity(unit, unit.Model,
                0, unit.GroundObjectPose));
        unit.SlotIndex = (byte)slot.Record.U8(0x20); // 8002A5F4.c:127
        unit.RuntimeObject = _registry?.CreateMissionObject(slot.Record, unit.Id);
        unit.SyncRuntimePosition();
        _spawnedUnits.Add(unit);
        if (_registry is { LiveObjects.IsAllocated: true })
            _registry.LiveObjects.Register(unit);

        // 8006125C.c:74-76 calls gSpawnTargetableEntityId before the post-spawn script.
        // 8004D4F8.c:56-59 adds the initialized entity to the list with the spawned-unit flag,
        // and gInitEntityBase ends with gQueueOrApplyMapOccupancy (8002A5F4.c:167).
        // Outposts already have a specialized entity that the scene spawns instead.
        if (unit.DispatchType != CaptureObjective.EntityType)
        {
            if (_world is { } world && unit.LinkedBase is { } linkedBase)
            {
                // gSpawnTargetableEntityId (8004D4F8.c:54-59): the unit takes its id first, its
                // message-2 init runs gInitObjectFromDef (8002C584.c:279-301) - the map occupancy of
                // gInitEntityBase (8002A5F4.c:167) and then the type-11 base spawn of :297, each in
                // that order - and the unit is appended last. The base therefore takes the next
                // runtime id while D_8009FA40 holds it before its unit. Unlike the unit it carries
                // no spawned-unit flag: it is a gSpawnQueuedEntity member, not a targetable spawn.
                world.SpawnBeforeAppend(unit, () =>
                {
                    _registry?.QueueOrApplyEntityOccupancy(unit);
                    world.Spawn(linkedBase);
                    _registry?.QueueOrApplyEntityOccupancy(linkedBase);   // gInitType11Entity.c:140
                });
                unit.Flags |= LiveEntity.SpawnedUnitFlag;                 // 8004D4F8.c:59
            }
            else if (_world is { } carrierWorld && unit.EntityType == BuildOrderSpawner.HeavyTankEntityType)
            {
                // gInitType28Entity.c:60-75 runs inside the parent's message-2 arm, so the
                // children take the ids after the parent and link in before it
                // (gSpawnQueuedEntity.c:57-59); SpawnBeforeAppend reproduces that order.
                carrierWorld.SpawnBeforeAppend(unit, () => SpawnType28Children(unit, carrierWorld));
                unit.Flags |= LiveEntity.SpawnedUnitFlag;                 // 8004D4F8.c:59
                _registry?.QueueOrApplyEntityOccupancy(unit);
            }
            else if (_world is { } cameraWorld && unit.Handler == EntityHandlerKind.CameraOverride)
            {
                cameraWorld.SpawnBeforeAppend(unit, () =>
                {
                    _registry?.QueueOrApplyEntityOccupancy(unit);
                    unit.HandleMessage(2, cameraWorld, null);
                });
                unit.Flags |= LiveEntity.SpawnedUnitFlag;
            }
            else
            {
                _world?.Spawn(unit, targetable: true);
                _registry?.QueueOrApplyEntityOccupancy(unit);
            }
        }

        RunRegisteredScript?.Invoke(slot, 1);
        OnPostSpawnScript?.Invoke(slot, unit);
        return unit;
    }

    /// <summary>
    /// The gInitType28Entity.c:62 presence test for type-28 slot <paramref name="slot"/>: the
    /// resolved aRSL entry 3+slot word must be nonzero. Retail resolves each nonzero pair through
    /// func_80019BF0 (gFindRegisteredResource, gLoadActorChunk.c:146-156) against the live registry
    /// D_8009F5B8 at spawn time; the port approximates registry membership with the mission model
    /// table, the same approximation CactClassFiveEntity.Type28SlotPresent uses for the Cact load
    /// path. On every shipped type-28 record the raw nonzero word and the resolved model agree.
    /// </summary>
    private bool Type28SlotPresent(EntityRecord record, int slot)
    {
        var resources = record.Resources;
        if (resources.Count <= 3 + slot) return false;
        var entry = resources[3 + slot];
        return entry.Type == "Cobj" && entry.Id != 0 && ResolveModel?.Invoke(entry.Id) is not null;
    }

    /// <summary>
    /// gInitType28Entity.c:60-75 on a spawned type-28 <c>Csac</c> unit: one kind-0x15 child per
    /// present aRSL entry 3+slot, in slot order. Each child takes the next runtime id and links in
    /// before the parent (gSpawnQueuedEntity.c:57-59), queues its own map occupancy through its
    /// gInitEntityBase tail (8002A5F4.c:167 - the type-28 loop has no second queue, unlike the
    /// type-20 arm at gSetupMountedTurretCarrier.c:79), and carries flag 0x10 (:69). The child's
    /// +0xA0 slot is the copy gInitActorFromSpawn makes of the carrier's slot unless the per-slot
    /// flag byte (tACT +0x4C+i) carries bit 0x4; the port initializes the same slot directly from
    /// the descriptor the copy would carry (tACT +0x24 for slot 0, the per-slot config at
    /// +0x44+0x10i that :62-64 re-installs into the carrier's slot before spawning child i). The
    /// carrier's own +0xA0 word is cleared at :76-77 (<see cref="SpawnedCsacUnit"/>'s
    /// _carrierSlotCleared gate), so the carrier never fires itself.
    /// </summary>
    private void SpawnType28Children(SpawnedCsacUnit unit, EntityWorld world)
    {
        var record = unit.SourceSlot.Record;
        if (ResolveModel is not { } resolveModel) return;
        for (int slot = 0; slot < 4; slot++)
        {
            if (!Type28SlotPresent(record, slot))
            {
                unit.Children[slot] = null; // gInitType28Entity.c:71 writes 0 for absent slots.
                continue;
            }
            var attack = (record.U8(0x4C + slot) & 4) == 0
                ? ArmyTypeHandler.CreateMountedPartSlot(record, AttackTable,
                    slot == 0 ? 0x24 : 0x44 + 0x10 * slot)
                : null;
            var child = new MountedCarrierChildEntity(unit, resolveModel, slot, attack);
            world.SpawnBeforeAppend(child, () =>
            {
                _registry?.QueueOrApplyEntityOccupancy(child); // the child's gInitEntityBase.c:167 tail
                child.FinishSpawn();                          // gInitActorFromSpawn.c:232-240
            });
            unit.Children[slot] = child;
            child.Flags |= 0x10;                               // gInitType28Entity.c:69
            child.ArmChildAttack(AttackWorld, Random.Next);
        }
    }

    /// <summary>
    /// Port of func_80061020 (gRecordSpawnedUnitRetirement), run by the retirement sweep for every
    /// entity with the spawned-unit flag (8004D598.c:51-53): the live counter of every registered
    /// slot whose record id matches the retired unit's record id drops by one, so the drain gate
    /// of func_800616A0 (<c>TotalSpawned &lt; MaxConcurrent</c>) frees the slot to spawn a
    /// replacement - this is what lets a destroyed outpost come back.
    /// </summary>
    /// <remarks>
    /// The retail function keeps decrementing every matching entry and has no floor at zero;
    /// a slot never spawned through <see cref="TrySpawn"/> goes to -1 exactly as in the C. The
    /// statistics half of func_80061020 - the +0xAC kill counters of the player blocks and the
    /// +0x134 mirrors, incremented by definition type when D_8009FA94 +0x5C is 1 - has no ported
    /// counterpart and is left out; the unk18 timer reset it performs for types 1..4 is already
    /// modelled on the capture path through <see cref="MatchScore.OnSinglePlayerCapture"/>.
    /// </remarks>
    public void RecordSpawnedUnitRetirement(LiveEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        // The sweep unlinks and frees the same instance (8004D598.c:54-66); stop its broadcasts too.
        if (entity is SpawnedCsacUnit unit)
        {
            unit.RetireAttackOwner();
            _registry?.LiveObjects.Unregister(unit);
        }

        int targetId = entity.RecordId;
        for (int i = 0; i < _count; i++)
        {
            if (_slots[i]!.Record.Id == targetId)
                _slots[i]!.TotalSpawned--;
        }
    }
}
