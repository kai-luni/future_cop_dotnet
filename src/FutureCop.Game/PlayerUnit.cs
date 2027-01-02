namespace FutureCop.Game;

/// <summary>
/// Viewer hooks of the player unit: the effects the retail handlers reach through the game session.
/// Every hook defaults to null, so a headless test can run the damage and death path unchanged.
/// </summary>
public sealed class PlayerUnitHooks
{
    /// <summary>Spawn the hit reaction effect at the player.</summary>
    public Action<PlayerUnit, int>? SpawnTypeAtOwner { get; init; }

    /// <summary>gSetEntityGaugeValue(info, 0, health): func_800588D4:210 and func_80058714:167.</summary>
    public Action<PlayerUnit, int>? Gauge { get; init; }

    /// <summary>Death effects of func_80058D78:97-100 (retirement projectile, type-3/type-9 spawns, sound 0x41).</summary>
    public Action<PlayerUnit>? Retired { get; init; }

    /// <summary>gRespawnPlayerEntity:167-177 (gauge reset, ammo refill of slots 0..2, animation reset).</summary>
    public Action<PlayerUnit>? Respawned { get; init; }

    /// <summary>gAddCameraShake word of gApplyPlayerHealthDamage:130.</summary>
    public Action<PlayerUnit, int>? Shake { get; init; }

    /// <summary>gPlayNonpositionalSoundEffect(id, object) of the player handlers (gRetirePlayerUnit.c:100 plays 0x41).</summary>
    public Action<PlayerUnit, int>? Sound { get; init; }

    /// <summary>gSignalFirstTeamRetirement (func_80025CFC) of the non-session retire path (gRetirePlayerUnit.c:134-135).</summary>
    public Action<PlayerUnit>? FirstTeamRetirement { get; init; }

    /// <summary>
    /// gGameSession-&gt;active == 1 (D_8009FA94 + 0x5C == 1): selects the respawnable session arm
    /// of gRetirePlayerUnit.c:100,104 and the message-4 ignore arm of gHandleCompanionMessage.c:93.
    /// </summary>
    public Func<bool>? SessionActive { get; init; }

    /// <summary>
    /// D_8009F9EC (<c>gSinglePlayerEntity</c>): the type-37 Sky Captain strategic drone published by
    /// gInitStrategicDrone.c:243 and compared by gRetirePlayerUnit.c:120 in solo (<c>gPlayerCount == 1</c>).
    /// </summary>
    public Func<LiveEntity?>? SinglePlayerOpponent { get; init; }

    /// <summary>
    /// gRetirePlayerUnit.c:117-130 inside the <c>gGameSession-&gt;active == 1</c> branch: invoked when
    /// <c>gFindUnitById(SourceUnitWord &amp; 0x3FFFFFFF)</c> resolves a killer entity whose masked
    /// <c>+0x14</c> tag (<c>&amp; 0x3FFF</c>) matches <c>D_8009F9EC</c> (Sky Captain in solo) or
    /// <c>D_8009FA58[SlotC1 ^ 1]</c> (rival player in 2P). Parameters are
    /// <c>(victim, killerEntity, creditedEntity)</c>.
    /// </summary>
    public Action<PlayerUnit, LiveEntity, LiveEntity>? KillCredit { get; init; }

    /// <summary>
    /// gFrameTime (D_8009FAA4): stamped into the victim's state block <c>+0x20</c>
    /// (<c>PlayerStatWords.Word32(0x10)</c>, results id 15 "First Death") when still zero on an
    /// active-session retirement (gRetirePlayerUnit.c:115).
    /// </summary>
    public Func<int>? FrameTime { get; init; }

    /// <summary>D_8009FA8C[slot] != 0: the player is invulnerable this frame (gApplyPlayerHealthDamage:89-95).</summary>
    public Func<PlayerUnit, bool>? Invulnerable { get; init; }

    /// <summary>
    /// D_8009FA58: the two player entity slots func_80058378:99-109 mirrors the damage to, in slot
    /// order. A null entry is the empty slot the C skips.
    /// </summary>
    public IReadOnlyList<PlayerUnit?>? PlayerEntities { get; init; }

    /// <summary>
    /// gPlayerCount (D_8009FA0C) and gGameSession-&gt;unk5C of the func_80058378:99 gate, the same
    /// pair func_8002FC90 reads for the shared resupply gauge (<see cref="CoOpSharing"/>).
    /// </summary>
    public Func<CoOpSharing>? Sharing { get; init; }
}

/// <summary>
/// The player entity of the solo session, i.e. the handler 8005908C puts on the player object:
/// func_8005908C itself, the hit path func_800584BC -&gt; func_80058378 -&gt; func_80058210, the death
/// func_80058D78 and the respawn func_80058714.
/// </summary>
/// <remarks>
/// <para>
/// The class carries the words of the two retail blocks the handlers write: the entity header
/// (+0x1C health, +0x1E max health, +0x19 hit-kind nibble, +0x24 flags) from <see cref="LiveEntity"/>
/// and the player info block behind +0xAC (+0x318 respawn countdown, +0x31A hit flash, +0x324 damage
/// timer, +0x326 invulnerability, +0xA2 gauge charge, +0xC1 slot, +0xC4 checkpoint).
/// </para>
/// <para>
/// Death is retail's own: the entity keeps its runtime id (gRetirePlayerUnit calls
/// gRetireEntityBase with arg1 = 0, gRetireEntityBase.c:140-142), gains 0x01000010 plus 0xA5 and
/// counts +0x318 down to the respawn - 1200 ticks if info+0xDE was clear, 150 if it was set
/// (gRetirePlayerUnit.c:93-105).
/// </para>
/// </remarks>
public sealed class PlayerUnit : LiveEntity
{
    /// <summary>func_80058D78:105: respawn countdown when info+0xDE was clear.</summary>
    public const short RespawnTicks = 1200;

    /// <summary>func_80058D78:105: respawn countdown when info+0xDE was set.</summary>
    public const short QuickRespawnTicks = 150;

    /// <summary>func_800584BC:79: hit flash of a kind-0x10 hit written to info+0x31A.</summary>
    public const short HitFlashTicks = 600;

    /// <summary>func_80058D78:106-107: flag bits set on the dead player and its child part.</summary>
    public const uint DeadFlags = 0xA5;

    /// <summary>gSetEntityGaugeValue clamps the charge word to 0x1C2 (func_80058210:106-111).</summary>
    public const int GaugeChargeMax = 0x1C2;

    /// <summary>gRetirePlayerUnit.c:100: gPlayNonpositionalSoundEffect(0x41, o) on the first retirement.</summary>
    public const int DeathSound = 0x41;

    /// <summary>gRetirePlayerUnit.c:102-103 / gRespawnPlayerEntity.c:129-132: id bit +0x08 set on retire and cleared on respawn.</summary>
    public const int DeadIdBit = 0x800000;

    private readonly int _recordId;
    private readonly PlayerUnitHooks _hooks;
    private int _checkpointX, _checkpointY, _checkpointZ;

    public PlayerUnit(int recordId, int x, int y, int z, short maxHealth, PlayerUnitHooks? hooks = null)
    {
        _recordId = recordId;
        _hooks = hooks ?? new PlayerUnitHooks();
        WorldX = x;
        WorldY = y;
        WorldZ = z;
        _checkpointX = x;
        _checkpointY = y;
        _checkpointZ = z;
        Health = MaxHealth = maxHealth;
        // gInitEntityBase sets the always-active bit from the record flags and the pair gate keeps
        // the 0x800000 message-10 veto, as the player's retail +0x24 does (8002A5F4.c:130-138).
        Flags = AlwaysActiveFlag | PairGateFlag;
    }

    /// <summary>gInitEntityBase.c:133-137 followed by gInitPlayerUnit.c:204-207.</summary>
    public void InitializeRecordFlags(uint source)
    {
        uint flags = source & 0xFFBFFFFFu;
        if ((flags & 0x80u) != 0) flags |= 0x01000000u;
        Flags = (flags & 0xFEFFFFAEu) | 0x40800308u;
    }

    /// <summary>
    /// gInitPlayerUnit.c:205: spawns the companion at +0xDC (<see cref="LiveEntity.ChildDC"/>) right after
    /// the player took its own id, so the companion gets the next one (gSpawnQueuedEntity.c:55-59).
    /// A player has one companion for its whole life; a second call returns it.
    /// </summary>
    public PlayerCompanionEntity SpawnCompanion(EntityWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (ChildDC is PlayerCompanionEntity spawned) return spawned;
        var companion = new PlayerCompanionEntity(this);
        world.AssignRuntimeId(companion);
        ChildDC = companion;
        return companion;
    }

    /// <summary>
    /// gGameSession-&gt;active == 1 (D_8009FA94 + 0x5C == 1): prefers the explicit
    /// <see cref="PlayerUnitHooks.SessionActive"/> gate when wired, falling back to
    /// <see cref="PlayerUnitHooks.Sharing"/>'s <see cref="CoOpSharing.SharedGaugesBlocked"/>
    /// (the same +0x5C word) or true for bare headless PlayerUnit fixtures that bind neither.
    /// </summary>
    internal bool SessionActive => _hooks.SessionActive?.Invoke()
        ?? _hooks.Sharing?.Invoke().SharedGaugesBlocked
        ?? true;

    /// <summary>
    /// True once a non-session retirement (<c>gGameSession-&gt;active != 1</c>) replaced the entity's
    /// handler with <c>gHandleRetiredPlayerMsg</c> (func_800578B4, gRetirePlayerUnit.c:136). While
    /// set, every message returns 0 (message 5 forwards to <c>gHandlePlayerEntityMsg(5)</c>, which
    /// also returns 0).
    /// </summary>
    public bool RetiredHandlerActive { get; private set; }

    /// <inheritdoc/>
    public override int RecordId => _recordId;

    /// <summary>Entity type 1: the player unit of 80059ABC.c.</summary>
    public override int DispatchType => 1;

    /// <summary>
    /// obj+0x18: the team byte gInitEntityBase copies from the actor record's +0x1C
    /// (<c>gInitEntityBase.c:118</c>, run by gInitPlayerUnit's base-handler call,
    /// <c>gInitPlayerUnit.c:172</c>). gFindNearestOpposingEntity compares it with the seeker's own
    /// byte (<c>gFindNearestOpposingEntity.c:67-69</c>), for a player seeker as for a candidate.
    /// The runtime id at obj+0x08 is the shared counter's (<see cref="EntityWorld.AssignRuntimeId"/>,
    /// <c>gSpawnQueuedEntity.c:57</c>).
    /// The property is the same word as <see cref="LiveEntity.Team18"/> - both are obj+0x18 - so
    /// the setter writes the live byte the message-12 selector-8 query and the 0x43 command arm
    /// read (gDispatchQueuedEntityCommands.c:148-150); the scene seeds it from the actor record
    /// in RegisterPlayerEntity.
    /// </summary>
    public int Team
    {
        get => Team18;
        set => Team18 = unchecked((byte)value);
    }

    /// <inheritdoc/>
    public override (int X, int Z) GroundPosition => (WorldX, WorldZ);

    /// <inheritdoc/>
    public override int Word54 => WorldY;

    /// <summary>obj+0x84: the locomotion speed (gTickOnFootPhysics.c:912, gTickHoverPhysics.c:498).</summary>
    public override int Word84 => MotionBody?.Speed ?? 0;

    /// <summary>
    /// obj+0x5C/+0x68 of the player's own model instance (gUpdatePlayerEntity.c:281-286), which the
    /// scene owns; the port's collision passes take it from there instead of <see cref="LiveEntity.PairCoord"/>.
    /// </summary>
    public override CollisionCoord QueryCoord => QueryCoordSource?.Invoke() ?? base.QueryCoord;

    /// <summary>The scene's model-derived coordinate of this unit, or null without a scene.</summary>
    public Func<CollisionCoord>? QueryCoordSource { get; set; }

    /// <summary>obj+0x50/+0x54/+0x58, kept in sync with the walker body by the viewer.</summary>
    public int WorldX { get; set; }
    public int WorldY { get; set; }
    public int WorldZ { get; set; }

    /// <summary>
    /// The player's live locomotion entity words: gTickOnFootPhysics.c:910-914 and
    /// gTickHoverPhysics.c:496-501 write +0x78 and +0x84 in the body updated by the frame.
    /// </summary>
    public FutureCop.Game.Mech.MechBody? MotionBody { get; set; }

    /// <summary>info+0xA2: the charge word the gauge display consumes (func_80058210:104-114).</summary>
    public int GaugeCharge { get; set; }

    /// <summary>info+0x318: the respawn countdown, stepped by func_800588D4:227-236.</summary>
    public short RespawnTimer318 { get; set; }

    /// <summary>info+0x31A: hit flash countdown, set to 600 by a kind-0x10 hit (func_800584BC:79).</summary>
    public short HitFlash31A { get; set; }

    /// <summary>
    /// <see cref="HitFlash31A"/> as the step of func_800588D4:223-225 leaves it: the word less
    /// <paramref name="delta"/> while it is positive, otherwise untouched. The same step
    /// <see cref="Tick"/> stores; the player update reads the result before the mask test of
    /// gUpdatePlayerFormAndMotion.c:254, as the C does.
    /// </summary>
    public short HitFlashAfter(int delta) => HitFlash31A > 0 ? (short)(HitFlash31A - delta) : HitFlash31A;

    /// <summary>info+0x324: damage timer decremented by func_800588D4:294-296.</summary>
    public short DamageTimer324 { get; set; }

    /// <summary>info+0x326: invulnerability countdown, a positive value drops every hit (func_80058210:97-99).</summary>
    public short Invulnerability326 { get; set; }

    /// <summary>info+0xC1: the player slot the gauge table D_8009FA8C is indexed with.</summary>
    public byte SlotC1 { get; init; }

    /// <summary>
    /// The checkpoint info+0xC4 the respawn restores. gRespawnPlayerEntity copies the full
    /// <c>Vec3s32</c> into the model coordinate (80058714.c:138), so all three axes are kept.
    /// </summary>
    public (int X, int Y, int Z) Checkpoint
    {
        get => (_checkpointX, _checkpointY, _checkpointZ);
        set { _checkpointX = value.X; _checkpointY = value.Y; _checkpointZ = value.Z; }
    }

    /// <summary>
    /// True while the player has been retired in an active session and waits for the respawn countdown.
    /// gRetirePlayerUnit.c:106 sets 0xA5 and gUpdatePlayerEntity.c:232 clears <c>-0xA6</c>
    /// (<c>0xFFFFFF5A == ~0xA5</c>, asm/us/main.s:84984 <c>addiu $a1, $zero, -0xA6</c>), clearing all
    /// four bits of 0xA5 before gRespawnPlayerEntity runs.
    /// </summary>
    public bool Dead => (Flags & DeadFlags) != 0;

    /// <summary>How often the player has been retired; the countdown instead depends on info+0xDE.</summary>
    public int DeathCount { get; private set; }

    /// <summary>Message 6 of the player handler (func_800588D4): the timers and the respawn trigger.</summary>
    public void Tick(int delta)
    {
        if (RetiredHandlerActive) return;                                                       // gHandleRetiredPlayerMsg.c:23-29
        // :209-210: the gauge is republished from the live health on every tick.
        _hooks.Gauge?.Invoke(this, Health);
        if (Invulnerability326 > 0) Invulnerability326 = (short)(Invulnerability326 - delta);   // :297-299
        if (DamageTimer324 > 0) DamageTimer324 = (short)(DamageTimer324 - delta);               // :294-296
        if (HitFlash31A > 0) HitFlash31A = HitFlashAfter(delta);                                // :223-225
        if (RespawnTimer318 > 0)
        {
            RespawnTimer318 = (short)(RespawnTimer318 - delta);                                 // :227-228
            if (RespawnTimer318 > 0) return;                                                    // :229-231
            Flags &= ~DeadFlags;                                                                // :232 (-0xA6 == ~0xA5)
            Respawn();
        }
    }

    /// <summary>
    /// gApplyPlayerHitDamage (func_80058378) for an amount and its source word: the health, the
    /// gauge charge, the camera shake, the damaged bit and the damage script.
    /// </summary>
    public void ApplyHit(int amount, uint source, byte kind = 0)
    {
        if (amount <= 0) return;
        // w26 the hit-kind nibble (func_800584BC:89-93).
        if (kind >= 2) Flags19 = (byte)(Flags19 | ((kind << 3) & 0x7F0));
        ApplyHealthDamage(amount);
        if (Health < 0) SourceUnitWord = source;                                                // :84-86
        Flags |= DamagedFlag;                                                                   // :89
        if (ChildDC is { } companion) companion.Flags |= DamagedFlag;                           // :90
        if (DamageScript != 0) { /* func_80058378:93-97 runs the damage script; no RPNS here */ }
        // :99-109: with gPlayerCount >= 2 and gGameSession->unk5C == 0 the same amount also runs
        // through func_80058210 on the other D_8009FA58 entry - skipping the index that equals this
        // unit's info+0xC1 and a null slot - with the amount unscaled. The C calls the health
        // function, not this one, so the partner takes no damaged bit, no source word and no script.
        if ((_hooks.Sharing?.Invoke() ?? CoOpSharing.Solo) is { PlayerCount: >= 2, SharedGaugesBlocked: false }
            && _hooks.PlayerEntities is { } players)
        {
            for (int i = 0; i < 2 && i < players.Count; i++)
                if (SlotC1 != i && players[i] is { } other) other.ApplyHealthDamage(amount);
        }
    }

    /// <summary>
    /// gApplyPlayerHealthDamage (func_80058210): the invulnerability gates, the s16 health
    /// subtraction, the mirror of the new health to the companion at +0xDC (:102), the gauge charge
    /// and the camera shake word. Only the damage path mirrors: the resupply heal
    /// (gApplyPlayerResupply.c:163) and the respawn refill (gRespawnPlayerEntity.c:166) write the
    /// player's +0x1C alone.
    /// </summary>
    private void ApplyHealthDamage(int amount)
    {
        if (amount <= 0) return;
        if (_hooks.Invulnerable?.Invoke(this) == true) return;                                   // :89-95
        if (Invulnerability326 > 0) return;                                                      // :97-99
        Health = unchecked((short)(Health - amount));                                            // :101
        if (ChildDC is { } child) child.Health = Health;                                         // :102
        int value = GaugeCharge + ((amount * 5) << 10) / Math.Max(1, (int)MaxHealth);            // :104
        GaugeCharge = value < 0 ? 0 : Math.Min(value, GaugeChargeMax);                           // :106-114
        int shake = value < 0 ? 0 : Math.Min(value, 0x200);                                      // :116-124
        _hooks.Shake?.Invoke(this, shake);                                                       // :130
    }

    /// <summary>
    /// Message 4 of the player handler: gRetirePlayerUnit (func_80058D78). The entity keeps its
    /// runtime id (gRetireEntityBase is called with arg1 = 0, gRetireEntityBase.c:140-142), sets
    /// bit 0x800000 on both player and companion +0x08 ids (:102-103), and branches on
    /// <c>gGameSession-&gt;active == 1</c> (:104): active sessions enter the dead-flag respawn countdown
    /// with stat/kill-credit accounting (:105-130), while non-session play raises the team retirement
    /// horn and switches both player and companion to their retired handlers (:132-137).
    /// </summary>
    public int Retire() => Retire(null);

    /// <inheritdoc cref="Retire()"/>
    public int Retire(EntityWorld? world)
    {
        bool first = MotionBody?.Grab is null or 0;                                              // gRetirePlayerUnit.c:93
        if (MotionBody is { } body) body.Grab = 0;                                               // :94
        if ((Flags & RetiredFlag) != 0) return 0;                                                // :95 -> gRetireEntityBase:101-103
        DeathCount++;
        Flags |= RetireFlags;                                                                    // :94 -> gRetireEntityBase:105
        bool sessionActive = SessionActive;
        RuntimeId |= DeadIdBit;                                                                  // :102 o->flags8 |= 0x800000
        var companion = ChildDC as PlayerCompanionEntity;
        companion?.MarkRetiredIdBit();                                                           // :103 o->child->flags8 |= 0x800000
        if (first) _hooks.Retired?.Invoke(this);                                                 // :96-99
        if (sessionActive)
        {
            if (first) _hooks.Sound?.Invoke(this, DeathSound);                                   // :100 (active == 1 only)
            Flags |= DeadFlags;                                                                  // :106
            companion?.ApplySessionDeadFlags();                                                  // :107
            RespawnTimer318 = first ? RespawnTicks : QuickRespawnTicks;                          // :105
            // gRetirePlayerUnit.c:110-112: refill both +0x1C words from the player's +0x1E.
            if (companion is not null) companion.Health = MaxHealth;
            Health = MaxHealth;
            if (MotionBody is { Stats: { } stats })
            {
                if (stats.Word32(0x10) == 0 && _hooks.FrameTime is { } frameTime)
                    stats.SetWord32(0x10, frameTime());                                          // :115 First Death (+0x20)
                stats[11] = unchecked((ushort)(stats[11] + 1));                                  // :116 count16 (+0x16)
            }
            if (world is not null) ReadKillCredit(world);                                        // :117-130
        }
        else
        {
            _hooks.FirstTeamRetirement?.Invoke(this);                                            // :133-134 (func_80025CFC)
            _hooks.Gauge?.Invoke(this, Health);                                                  // :135 gSetEntityGaugeValue(data, 0, o->angle)
            RetiredHandlerActive = true;                                                         // :136 o->update = gHandleRetiredPlayer
            companion?.InstallRetiredHandler();                                                  // :137 o->child->update = gHandleRetiredPlayerChild
        }
        return 1;
    }

    /// <summary>
    /// gRetirePlayerUnit.c:117-130: resolves the lethal killer from <see cref="LiveEntity.SourceUnitWord"/>
    /// (<c>+0x8C</c>) via <c>gFindUnitById(id &amp; 0x3FFFFFFF)</c>. With <c>gPlayerCount == 1</c> (:119-123),
    /// matches against <c>D_8009F9EC</c> (the type-37 Sky Captain strategic drone, gInitStrategicDrone.c:243)
    /// and notifies <see cref="PlayerUnitHooks.KillCredit"/> (the caller increments Sky Captain's
    /// <c>unk134 + 0x3C</c> = <c>defaults-&gt;values[10]</c>; <c>unk134 + 0x18 = 0</c> is an unconsumed field).
    /// With <c>gPlayerCount != 1</c> (:124-130), selects <c>D_8009FA58[SlotC1 ^ 1]</c>, increments its
    /// <c>info + 0x14</c> (<c>Stats[10]</c>) when the killer's masked tag matches, and notifies
    /// <see cref="PlayerUnitHooks.KillCredit"/>. A null find is safely skipped (retail's 2P arm lacks a
    /// null check on <c>found</c>).
    /// </summary>
    private void ReadKillCredit(EntityWorld world)
    {
        if (SourceUnitWord == 0) return;                                                         // :117
        var found = world.FindUnitById(unchecked((int)(SourceUnitWord & 0x3FFFFFFF)));           // :118
        if (found is null) return;
        int maskedKillerTag = found.RecordId & 0x3FFF;
        var sharing = _hooks.Sharing?.Invoke() ?? CoOpSharing.Solo;
        if (sharing.PlayerCount == 1)                                                            // :119
        {
            var opponent = _hooks.SinglePlayerOpponent?.Invoke();                                // :120 D_8009F9EC
            if (opponent is not null && (opponent.RecordId & 0xFFFF) == maskedKillerTag)
                _hooks.KillCredit?.Invoke(this, found, opponent);                                // :121-122
        }
        else                                                                                     // :123
        {
            int otherSlot = SlotC1 ^ 1;                                                          // :124-128
            if (_hooks.PlayerEntities is { } players && (uint)otherSlot < (uint)players.Count
                && players[otherSlot] is { } other
                && (other.RecordId & 0xFFFF) == maskedKillerTag)                                 // :129
            {
                if (other.MotionBody is { Stats: { } otherStats })
                    otherStats[10] = unchecked((ushort)(otherStats[10] + 1));                    // :129 count14 (+0x14)
                _hooks.KillCredit?.Invoke(this, found, other);
            }
        }
    }

    /// <summary>
    /// gRespawnPlayerEntity (func_80058714): clears bit 0x800000 on both +0x08 runtime ids (:129-132,
    /// leaving <see cref="LiveEntity.PairGateFlag"/> on +0x24 intact), clears the retire and damaged
    /// bits (:162), restores the checkpoint position (:138) and player full health (:166), resets the
    /// charge and refills the ammo.
    /// </summary>
    public void Respawn()
    {
        RuntimeId &= ~DeadIdBit;                                                                 // :129-131 (arg0->unk08 &= 0xFF7FFFFF)
        RetiredHandlerActive = false;
        Flags19 &= 0x0F;                                                                         // :135
        // :138 copies the controller's full checkpoint Vec3 (info+0xC4) into the model coordinate.
        WorldX = _checkpointX;
        WorldY = _checkpointY;
        WorldZ = _checkpointZ;
        Flags &= 0xFCFFFFEFu;                                                                    // :162 (retire/damaged/0x10)
        (ChildDC as PlayerCompanionEntity)?.RespawnWithOwner();                                  // :132, :163
        Health = MaxHealth;                                                                      // :166
        GaugeCharge = 0;                                                                         // :164 + :173-175
        RespawnTimer318 = 0;
        HitFlash31A = 0;
        _hooks.Gauge?.Invoke(this, Health);                                                      // :167
        _hooks.Respawned?.Invoke(this);                                                          // :169-177
    }

    /// <summary>
    /// Message 9 (gHandlePlayerEntityMsg.c:105-115): base countdown first, then restore its
    /// subtraction and apply the ordinary player hit, including invulnerability and shared damage.
    /// </summary>
    private void ApplyCountdownDamage(EntityWorld world, AreaHit area)
    {
        if (ReferenceEquals(area.Source, this)) return;
        int amount = BaseHandler(9, this, world, area);
        if (amount <= 0) return;
        if (ChildDC is { } child) child.Flags |= DamagedFlag;
        Health = unchecked((short)(Health + amount));                                            // :114
        ApplyHit(amount, unchecked((uint)(area.Source?.RuntimeId ?? 0)));                        // :115
    }

    /// <summary>obj+0xC4 == <paramref name="other"/>, resolved through the entry a registry object has in the list.</summary>
    private bool IsPlatform(object? other)
    {
        if (MotionBody?.Platform is not { } platform || other is null) return false;
        return ReferenceEquals(platform, other)
            || other is CollisionListProxy proxy && ReferenceEquals(platform, proxy.Source)
            || other is SpawnedCsacUnit { RuntimeObject: { } runtime } && ReferenceEquals(platform, runtime);
    }

    /// <inheritdoc/>
    public override int HandleMessage(int message, EntityWorld world, object? data)
    {
        // gHandleRetiredPlayerMsg (func_800578B4, gRetirePlayerUnit.c:136): forwards only mode 5
        // to gHandlePlayerEntityMsg(5) (which returns 0) and returns 0 for every other message.
        if (RetiredHandlerActive) return 0;
        switch (message)
        {
            case 1: return 0xF4;                                                                 // :81-82
            case 2: return 0;                                                                     // :83-85
            case 3: return 0;                                                                     // :86-87
            case 4: return Retire(world);                                                         // :96-98
            case 5: return 0;                                                                     // :99-104
            case 6: return 0;                                                                     // the viewer calls Tick
            case 9:
                if (data is AreaHit area) ApplyCountdownDamage(world, area);
                return 0;                                                                          // :105-116
            case 10:
                // gHandlePlayerEntityMsg.c:88-93: the pair gate answers 1 unless the other side is
                // the ground object the unit stands on (+0xC4, func_80053514) or its own companion (+0xDC).
                return data == this || IsPlatform(data) || ChildDC is { } companion && companion == data ? 0 : 1;
            case 11:
                // gHandlePlayerHitMessage.c:95-111 reads the partner itself as the hit record: flags
                // +0x24, amount +0x1A, source +0x08 and, as the kind at +0x06, byte 2 of its handler
                // pointer. The enemy-fire pass sends its contact before the contact has an id; its
                // record id stands in there.
                if (data is not LiveEntity other || (other.Flags & 0x40) != 0) return 0;
                ApplyHit(other.Word1A, (uint)(other.RuntimeId > 0 ? other.RuntimeId : other.RecordId),
                    unchecked((byte)(other.HandlerAddress >> 16)));
                return 0;
            case 14:
                if (data is not DirectHit direct) return 0;
                if (direct.Kind == 0x10)
                {
                    HitFlash31A = HitFlashTicks;
                    _hooks.SpawnTypeAtOwner?.Invoke(this, 0xCD);
                }
                ApplyHit(direct.Damage, direct.SourceWord, direct.Kind);                            // :117-119
                return 0;
            default:
                return BaseHandler(message, this, world, data);                                     // :120-125
        }
    }
}
