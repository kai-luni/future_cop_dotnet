using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;

namespace FutureCop.View;

public enum WeaponSoundKind
{
    /// <summary>One-shot SE via gPlayNonpositionalSoundEffect (80046C84.c, D_800A1880).</summary>
    OneShot,
    /// <summary>Continuous/looping weapon sound via gRefreshPlayerWeaponSound (80046CF0.c, D_800A1830).</summary>
    WeaponLoopRefresh
}

/// <summary>
/// One sound trigger of the fire path. <paramref name="Owner"/> is the player entity retail forwards
/// as the second argument of gPlayNonpositionalSoundEffect (func_80046C84): <c>obj</c> of
/// gWeaponSlotUpdate.c:181/:186 and <c>owner</c> of gWeaponFireDispatch.c:163. The split-frame origin
/// mix pans the cue by that entity's +0xC1 byte (gComputeSpatialSoundAttenuation.c:69-87); a null
/// owner keeps the centre mix.
/// </summary>
public readonly record struct WeaponSoundEvent(WeaponSoundKind Kind, byte SoundId, int Slot, PlayerUnit? Owner = null);

/// <summary>
/// One live secondary/muzzle/impact effect object spawned through gSpawnTypeAtOwner
/// (func_800402DC) by the player fire paths: the projectile secondary of gWeaponFireDispatch.c:287-297
/// and the beam muzzle/impact/near-player effects of gBeamPartUpdate.c:424-437. Textured kind-0x57
/// spawns own the emitter's particle chain; other effect kinds are still shown as viewer markers.
/// </summary>
/// <param name="Column">The spawn column (def + 0x1B or + 0x1A of the firing half, or s1-&gt;unk15).</param>
/// <param name="Kind">The D_800A7040 row-1 kind byte of the resolved record (0x57..0x5E).</param>
/// <param name="Row">The spawn bank; both fire paths use row 1.</param>
/// <param name="ParamWord">local.unk00 of the spawn block: 0x800 for impact effects (gBeamPartUpdate.c:427), else 0.</param>
/// <param name="LifetimeTicks">How long the marker stays: unk49 of the spawn block (0x60 muzzle, 5 impact), the 0x64 of the arm-anchored t60 block, or the 0x32 node lifetime of the near-player effect.</param>
/// <param name="AnchorShot">The projectile that owns the effect (gSpawnTypeAtOwner's result), or null.</param>
/// <param name="ArmSide">The firing arm record index (state + 0x178 + side * 76): the muzzle anchor; the near-player spawn is fixed to record 0.</param>
/// <param name="NearPlayer">True for the 0x0E gAttachNearPlayerEffect spawn attached to the arm instance.</param>
public sealed record WeaponEffectSpawn(
    byte Column, byte Kind, int Row, int ParamWord, int LifetimeTicks,
    int X, int Y, int Z, Shot? AnchorShot, int ArmSide, bool NearPlayer, int Age = 0)
{
    internal WeaponRibbonEmitter? RibbonEmitter { get; init; }
    internal PeriodicParticleEmitter? PeriodicEmitter { get; init; }
    /// <summary>Message-0 colour state for the root kind-0x59 actor.</summary>
    internal Kind59GlowActor? GlowActor { get; init; }
    /// <summary>Todo 313: the ported kind-0x5D light object (func_80040E60) of the requested record.</summary>
    internal LightObjectEffect? LightObject { get; init; }
    /// <summary>Todo 313: the D_8009F784 light nodes this spawn's func_80040734 requests materialized.</summary>
    internal List<ParticleLight>? LightNodes { get; init; }
    /// <summary>Todo 315: the D_800A22B0 node installed by gAttachPartEffect (gAttachPartEffect.c:199-269).</summary>
    internal BeamSweepNode? SweepNode { get; init; }
    /// <summary>Todo 315: res-&gt;flags (+0x10) team bits (0x08 P1 / 0x10 P2) written by gSpawnBeamContactImpact.c:102-125 and gSweepBeamSegments.c:327-354.</summary>
    internal byte TeamFlags { get; init; }
}

/// <summary>
/// Todo 313: one gEmitObjectBeamSegment (func_800596C4) emission - the firing side, the world
/// from/to points and the D_8009AF94 color word gDrawBeamQuad receives at descriptor +0x10.
/// </summary>
internal readonly record struct BeamSegment(int Side, (int X, int Y, int Z) From, (int X, int Y, int Z) To, uint ColorWord);

/// <summary>
/// The player's fire path inside a level: which button fires which slot, where the shot starts and
/// which way it flies - the parts of func_8006BA50 and func_8006ACB0 a level without opponents needs.
/// </summary>
/// <remarks>
/// <para>
/// The trigger cadence is <see cref="WeaponTrigger"/>, the slot block is <see cref="WeaponSlots"/>, the
/// button logic is <see cref="WeaponInput"/>, the flight arithmetic is <see cref="ShotMotion"/> and a
/// live projectile is <see cref="Shot"/>. This type connects them to the walker and the registry.
/// </para>
/// <para>
/// Muzzle and direction follow the original exactly. func_8006ACB0:123-133 picks one of the two
/// 76-byte arm records at state + 0x178 by the <em>parity of the counter that drives the shot</em>
/// (offset 0 = +0x178 = the fifth hierarchy record = <c>parts[2]</c>, offset 1 = +0x1C4 = the third
/// = <c>parts[3]</c>; func_80052960 / func_80052D7C:57-60) and takes vertex 0 through func_80017668,
/// which yields a world position. With no target, posB = posA + owner->axis
/// (func_8006ACB0:141-151), so normalize(posB - posA) is the walker's own facing axis
/// (sin, 0, cos) - horizontal, no pitch, both muzzles parallel. There is no fan-out angle in retail.
/// </para>
/// <para>
/// Positions are kept in world (position) units, the same frame the level camera works in. The level
/// draws mech-relative, so the renderer subtracts <see cref="MechBody"/>'s world position before
/// composing - keeping world positions here is what stops a shot from travelling along with the mech.
/// </para>
/// </remarks>
public sealed class LevelWeapons
{
    /// <summary>gWeaponSlotUpdate (8006BA50.c:181): empty-ammo click SE id.</summary>
    public const byte EmptyAmmoSoundId = 0x0D;
    /// <summary>gWeaponSlotUpdate (8006BA50.c:186): low-ammo warning SE id when counter == 5.</summary>
    public const byte LowAmmoSoundId = 0x0E;
    /// <summary>gWeaponFireDispatch.c:296 t60.b: the arm-anchored secondary spawn's parameter word.</summary>
    public const int ArmSecondaryLifetime = 0x64;

    private readonly MisFile _file;
    private readonly Dictionary<int, Model> _models = new();
    // D_800A7040 row 1: the bank both player fire tails spawn from (gSpawnTypeAtOwner calls of
    // gWeaponFireDispatch.c:290/:296 and gBeamPartUpdate.c:428/:437 all pass row 1).
    private readonly Dictionary<byte, SpawnTableRecord> _spawnRow1 = new();
    private readonly Dictionary<byte, SpawnTableRecord> _weaponActionRow1 = new();
    private readonly double _shotSlowMotion;
    private readonly WeaponInput _input;
    private readonly List<WeaponSoundEvent> _soundEvents = new();
    private MechBody? _lastBody;
    private IReadOnlyList<PlayerPart>? _lastParts;
    private readonly Dictionary<Shot, Kind15Motion> _kind15 = new();
    private int _fireClock;

    /// <summary>
    /// D_800A22F0 of this mission: the dome blocks the loadout reset allocated, one per kind-13
    /// slot (gResetPlayerWeaponLoadout.c:106-107). Shared with <see cref="Slots"/>.
    /// </summary>
    public DomeEffectPool DomePool => Slots.DomePool;

    /// <summary>
    /// D_800A22B0 (<c>gOwnerNodeListB</c>, capacity 0xA, <c>gInitEffectPools.c:45</c>): active
    /// action-0x11 part-effect driver nodes allocated by <c>gAttachPartEffect</c>, looked up by
    /// <c>gFindActivePartEffectByOwner</c> and swept by <c>gSweepSpritePool</c>.
    /// </summary>
    private readonly List<BeamSweepNode> _beamSweepPool = new(BeamSweepNode.PoolCapacity);

    internal IReadOnlyList<BeamSweepNode> BeamSweepNodes => _beamSweepPool;

    /// <summary>
    /// Binds/clears <c>D_8009F374</c> (<c>gSpawnMotionContext</c>) across the impact
    /// <c>gSpawnTypeAtOwner</c> calls of <c>gSpawnBeamContactImpact.c:99,:126</c> and
    /// <c>gSweepBeamSegments.c:323,:356</c>, so <c>gSpawnObjectFromTable.c:411-413</c>'s radial
    /// contact blast carries the firing owner as its source record.
    /// </summary>
    internal Action<uint, LiveEntity?>? SetSpawnMotionContext { get; set; }

    /// <summary>
    /// Optional resolver for <c>kind == 0x12</c>'s <c>+0xB4</c> linked player entity (and kinds
    /// 2/7/0x0F's <c>+0xC0/+0xC8</c> owner link in <c>gGetEntitySpawnBank.c:47-57</c>), used by
    /// <c>gSpawnBeamContactImpact.c:114-125</c> and <c>gSweepBeamSegments.c:340-352</c>.
    /// </summary>
    internal Func<LiveEntity, PlayerUnit?>? ResolveLinkedPlayer { get; set; }

    internal Action? CycleTarget { get; set; }
    internal Func<CollisionCoord?>? LockedTarget { get; set; }
    /// <summary>
    /// The entity behind <see cref="LockedTarget"/>: the player control's <c>+0x6C</c> handle that
    /// gBeamPartUpdate reads as <c>c</c> (func_8006B23C:236) and sends its callback to (:380-385).
    /// </summary>
    internal Func<LiveEntity?>? LockedEntity { get; set; }
    /// <summary>
    /// func_80017668 gTransformPartVertex on the lock's model instance (<c>c + 0x28</c>) for the
    /// part-vertex aim of a locked 0x0B beam (gBeamPartUpdate.c:273-275): the world position of
    /// part <c>ang</c> of the locked entity, or null when the scene has no part transform for it
    /// (the beam then falls back to its stand-in of that branch).
    /// </summary>
    internal Func<LiveEntity, int, (int X, int Y, int Z)?>? LockedPartVertex { get; set; }
    /// <summary>
    /// The +0x5C centre of a live entity, or null once it is retired: the aim point a shot's
    /// spawn target unkC4 keeps supplying to func_80035B7C:473 while its serial matches.
    /// </summary>
    internal Func<LiveEntity, CollisionCoord?>? EntityAimPoint { get; set; }
    internal bool WorldAlignedPose { get; set; }

    /// <summary>Flag bit 0 of the player-owned dome block of D_800A22F0 (gWeaponEffectUpdate.c).</summary>
    public bool DomeActive => DomePool.Find(Slots)?.Active == true;

    /// <summary>The retail registry the slot ids resolve against (gRegistryFind / D_800A3340).</summary>
    public IReadOnlyDictionary<byte, WeaponRecord> Registry { get; }

    /// <summary>
    /// The equipped slot block (ids, ammo, reserve, timers, cycles): the <c>+0x78..+0x93</c> arrays of
    /// one player entity's control block (gWeaponSlotUpdate.c:19-31,145). Retail keeps one per entity
    /// of D_8009FA58, so a caller that already owns that entity's block - the scene's second player,
    /// whose resupply state refills the same arrays - hands it in through the constructor.
    /// </summary>
    public WeaponSlots Slots { get; }

    /// <summary>Live projectiles, newest last. Positions are world units.</summary>
    public List<Shot> Shots { get; } = new();

    /// <summary>
    /// Live beams of the beam weapons (types 0x0A..0x0C, func_8006B23C), newest last. They are not
    /// projectiles: each one is a muzzle-to-end segment that lives <see cref="Beam.LifeFrames"/> frames.
    /// </summary>
    public List<Beam> Beams { get; } = new();

    /// <summary>
    /// Live secondary/muzzle/impact effect spawns (gSpawnTypeAtOwner of gWeaponFireDispatch.c:287-297
    /// and gBeamPartUpdate.c:424-437), newest last. Shot-anchored entries follow their
    /// <see cref="WeaponEffectSpawn.AnchorShot"/> and die with it; the others age by
    /// <see cref="WeaponEffectSpawn.LifetimeTicks"/> in <see cref="AdvanceBeams"/>.
    /// </summary>
    public List<WeaponEffectSpawn> EffectSpawns { get; } = new();

    /// <summary>
    /// The D_800A7040 creation decisions the player's row-1 gSpawnTypeAtOwner calls go through
    /// (deferral, player-distance gate, child chain). The level scene shares its table here; when
    /// null, <see cref="CreateFromTable"/> spawns nothing.
    /// </summary>
    public SpawnTableFactory? SpawnFactory { get; set; }

    /// <summary>gGetViewGroundAnchor(i) for i &lt; gPlayerCount; null uses the walker position.</summary>
    public Func<IReadOnlyList<(int X, int Z)>>? ViewGroundAnchors { get; set; }

    /// <summary>
    /// Kind-<c>0x5C</c> effect node spawned into <c>D_800A1070[2]</c>: column, spawn position, the
    /// <c>gBuildNodePlacement</c> width (<c>object-&gt;unk12</c>, <c>gSpawnObjectFromTable.c:380</c>),
    /// the node's <c>+0x10</c> team bits (<c>res-&gt;flags</c>), and the optional owner entity passed
    /// to <c>gSpawnTypeAtOwner</c> (<c>gWriteCellEventValue.c:58</c> -&gt; <c>gCreateModelNode.c:174-180</c>
    /// storing owner at anchor <c>+0x04</c> with <c>+0x38 = 0</c>, stored at marker <c>+0x1C</c> by
    /// <c>gSpawnObjectFromTable.c:352</c>; beam-impact spawns pass <c>null</c> per
    /// <c>gSpawnBeamContactImpact.c:101</c> / <c>gSweepBeamSegments.c:325</c> and tag <c>res-&gt;flags</c>).
    /// </summary>
    public Action<byte, int, int, int, short, byte, LiveEntity?>? OnCellEventNode { get; set; }

    /// <summary>
    /// The creation-sound tail of gSpawnObjectFromTable (<c>:424-478</c>) for every object a player
    /// spawn created: (type, soundId11, anchor X, Y, Z). The anchor is what the C measures from: the
    /// parent's <c>holder34</c> target when the spawn block has one (the shot for an owner spawn, the
    /// arm instance translation for the <c>0x40</c> blocks, the player for gWriteCellEventValue),
    /// else the spawn position.
    /// </summary>
    public Action<int, byte, int, int, int>? OnSpawnCreated { get; set; }

    /// <summary>
    /// The player entity of the firing body (<c>D_8009FA58[slot]</c>): the owner the empty/low-ammo
    /// and fire cues carry to gPlayNonpositionalSoundEffect (gWeaponSlotUpdate.c:181/:186,
    /// gWeaponFireDispatch.c:163). The scene resolves the body through its PlayerEntityOf; null
    /// leaves the cue ownerless.
    /// </summary>
    internal Func<MechBody, PlayerUnit?>? OwnerOfBody { get; set; }

    private readonly List<SpawnedTableObject> _created = new();

    /// <summary>
    /// Live dynamic particle lights spawned by emitters with flag bit 1 (value 2) set
    /// (gInitEmitterParticle.c:270-272, gSpawnParticleLight.c:85-107).
    /// </summary>
    public List<ParticleLight> ParticleLights { get; } = new();

    /// <summary>
    /// Todo 313: the D_8009F784 light nodes of kind-0x5D light objects (func_80040E60) spawned
    /// through <see cref="SpawnEffect"/>, materialized from their func_80040734 requests
    /// (gSpawnLightForEffect). Tracked separately from <see cref="ParticleLights"/> because that
    /// list is the emitter-particle path (gSpawnParticleLight) pinned by its own tests; retail
    /// allocates both from the one D_8009F784 pool (gSpawnDynamicLightNode.c, func_80049C38).
    /// Todo 323: each node also materializes as a D_8009F780 grid node in <see cref="MapLightGrid"/>
    /// (grid + update ported; the scene draws the grid through gDrawCellWindowObjects /
    /// gDrawMapCellNode, <see cref="MapCellNodeDraw"/>).
    /// </summary>
    public List<ParticleLight> LightObjectNodes { get; } = new();

    /// <summary>
    /// Todo 323: the D_8009F314 pending-spawn members among <see cref="LightObjectNodes"/>.
    /// gSpawnObjectFromTable.c:420-422 pushes every new object onto the pending list and
    /// gRunEntityWorldTick.c:109-112 drains it into the active bucket only at the tick end, after
    /// gUpdateObjectLights ran (:103 via gRunSceneListPasses.c:47), so a light spawned during a
    /// tick is first integrated on the next one. <see cref="AdmitPendingLightNodes"/> is the drain.
    /// </summary>
    private readonly HashSet<ParticleLight> _pendingLightNodes = new();

    /// <summary>
    /// gRunEntityWorldTick.c:109-112: admit this tick's pending light nodes into the active
    /// bucket (they are already in <see cref="LightObjectNodes"/>; admission only clears the
    /// pending mark so the next <see cref="UpdateMapLights"/> integrates them).
    /// </summary>
    internal void AdmitPendingLightNodes() => _pendingLightNodes.Clear();

    /// <summary>
    /// Todo 323: the D_8009F780 map-light grid (<see cref="MapLightGrid"/>) this block's kind-0x5D
    /// light objects link into through gSpawnDynamicLightEffect / gSpawnDynamicLightNode, fed by
    /// their retained <see cref="LightRequest"/>. The scene allocates it from the GRDB map header
    /// (func_80063DC8 passes the header words +0x04/+0x08 each minus one to gAllocLightGrid,
    /// asm/us/main.s 0x80063FB8-0x80063FC8) and shares one grid between both players' blocks,
    /// like retail's single global D_8009F780. Null until the scene wires it.
    /// </summary>
    public MapLightGrid? MapLightGrid { get; set; }

    /// <summary>
    /// Todo 313: the control +0x2FC word (state-&gt;part of func_800596C4). The type-0x0A branch of
    /// gBeamPartUpdate stores the firing side s7 here (gBeamPartUpdate.c:407-408),
    /// gUpdatePlayerEntity clears it to -1 every frame (gUpdatePlayerEntity.c:209), and the player
    /// draw handler reads it to emit the gDrawBeamQuad segment (gDrawGlowDiscEffect.c:316).
    /// </summary>
    internal int BeamControlPart { get; private set; } = -1;

    /// <summary>
    /// Clears the control <c>+0x2FC</c> word to <c>-1</c> (<c>gUpdatePlayerEntity.c:209</c>).
    /// Called every frame for each player entity independent of the dead/respawn poll gate so a
    /// laser fired on the death frame cannot leave a stale segment for the respawn frame.
    /// </summary>
    internal void ResetBeamControlPart() => BeamControlPart = -1;

    /// <summary>
    /// The beam geometry of the live beams, rebuilt by every <see cref="AdvanceBeams"/> call from
    /// the per-type dispatch of gBeamPartUpdate.c:389-422: ribbons (0x0B, with chain arcs), tracers
    /// (0x0C). Types 0x0A and 0x0E emit no beam geometry in retail and none here. The live dome lobe
    /// ribbons are nodes of the same beam list D_8009F38C, so their strips are appended here too
    /// (<see cref="AppendDomeArcs"/>). The scene feeds these into the draw queue.
    /// </summary>
    public List<BeamPrimitive> BeamPrimitives { get; } = new();

    /// <summary>
    /// The gCreateRibbonBeam nodes (func_8007377C) each 0x0B beam's own gBeamPartUpdate call pushed
    /// onto gBeamNodeList (D_8009F38C, gCreateRibbonBeam.c:190-191): the main ribbon
    /// (gBeamPartUpdate.c:394-401) is created first and each accepted chain arc
    /// (gSpawnChainBeamArcs.c:187-212) is prepended ahead of it in creation order, so the stored
    /// list is in head-first gDrawBeamNodeList.c:47-57 draw order ([arc_{n-1}, ..., arc_0, ribbon]).
    /// Both ribbons and arcs pass flagsArg = 1 (flags = 0x2001: bits 0x02 and 0x08 clear), so
    /// gStepBeamNode.c:84-115,120-136 never refreshes endpoints on ordinary target motion and
    /// gDrawBeamNode.c:158-231 projects the stored world vertices directly.
    /// </summary>
    private readonly Dictionary<Beam, List<BeamPrimitive>> _beamRibbonNodes = new();

    /// <summary>
    /// The gSpawnTracerBeam node (func_8006F0E8) each 0x0C beam's own gBeamPartUpdate call created
    /// (gBeamPartUpdate.c:409-416). The node goes to the tracer pool D_800A3538 and lives in its own
    /// effect list, so it is created once at the shot with one func_80019668 flags draw and later
    /// frames of the beam re-emit it unchanged instead of drawing again.
    /// </summary>
    private readonly Dictionary<Beam, TracerBeam> _beamTracers = new();

    /// <summary>
    /// The mission PRNG the retail calls func_80019668 for (the ribbon wobble seed of
    /// gCreateRibbonBeam, the tracer flags word of gBeamPartUpdate.c:411/:414 and the chain-arc start
    /// index of func_8006A524). A bare instance stays deterministic on zero; the scene injects its
    /// live generator (<see cref="LevelScene"/>), so successive shots draw different values.
    /// </summary>
    public Func<uint> Random { get; set; } = () => 0u;

    /// <summary>
    /// obj+0x18 of the entity the player's projectiles carry as their cached owner (the shot's
    /// +0xC8/+0xCC pair): the team the proximity test of gStepProjectileMotion.c:170-176,182 skips.
    /// 0xFF is the C's value for a shot whose owner pointer was dropped (:170 sets s1 = 0xFF), and
    /// no port entity reports that team, so nothing is skipped until the scene wires its player.
    /// </summary>
    public int OwnerTeam { get; set; } = 0xFF;

    /// <summary>
    /// The two arm recoil timers (state + 0x174 / + 0x176) and their displacement. Retail's only body
    /// reaction to a shot: func_8006ACB0:137-139 stamps 0x84 for slot 1 and func_80057E40:202-215 slides
    /// that arm along its own axis while the timer runs.
    /// </summary>
    public WeaponRecoil Recoil { get; } = new();

    /// <summary>Muzzle side of the last shot (state + 0x178 record index): the counter's low bit.</summary>
    public int MuzzleSide { get; private set; }

    /// <summary>
    /// Arm muzzle of the last shot, before the kind-7 launch lift of gSpawnLobShot.c:110. The shot's
    /// own start position is this point with <see cref="LaunchLift"/> added to Y for the lob
    /// actions 4 and 0x14.
    /// </summary>
    public (int X, int Y, int Z) LastMuzzle { get; private set; }

    /// <summary>
    /// Slow-motion divisor of the projectile clock: a shot advances <c>TicksPerFrame / factor</c>
    /// retail ticks per 60 Hz frame (<see cref="Shot.AdvanceRetailTime"/>). Path, speed and leash stay
    /// retail; only the wall-clock time of the flight is stretched. This is a viewer value, not a
    /// retail one - retail runs at factor 1.
    /// </summary>
    /// <remarks>
    /// Derivation (tACT 0x44a, slot 1 of the boot loadout; all values position units, and the words
    /// are the registry copy the load rule of gScaleDefinitionSubrecordFields.c:33-36 leaves behind,
    /// run on both halves by gRegistryLoad.c:85-86):
    /// <list type="bullet">
    /// <item>start speed unk84 = def + 0x12 &lt;&lt; 1 = 27 &lt;&lt; 1 = 54, because the scaled alternate
    /// word def + 0x14 = (122 &lt;&lt; 8) / 300 = 104 is set (func_8005E47C: args.unk2C,
    /// func_80035904:198);</item>
    /// <item>acceleration (104 * delta) / 16 = +6 per tick up to unkD4 &lt;&lt; 4 = 27 &lt;&lt; 4 = 432
    /// (func_80035B7C:441-447); step s3 = delta * unk84 (:450), added along the unit flight vector
    /// (:522, func_8001ACA4);</item>
    /// <item>leash (unkA6 &lt;&lt; 8) = ((8192 &lt;&lt; 4) &gt;&gt; 8) &lt;&lt; 8 = 131072, the arc word is not
    /// rescaled at load (func_80035904:234, :434).</item>
    /// </list>
    /// The 63-tick ramp covers 15498 units, the 115574 that are left need 268 steps of 432: 331
    /// ticks for the whole leash, i.e. 1.1 s of the retail clock - the mission data already lands in
    /// the 0.3 .. 0.8 s band this viewer aims at (0x3F 227 ticks, 0x20 236, 0x22 236).
    /// The factor is therefore 1, retail time: the 20 the port used before package 1216 belonged to
    /// the raw file words, which were 300x too large and made the same flight 8 ticks long.
    /// </remarks>
    public const double ShotSlowMotionDefault = 1.0;

    /// <summary>Slow-motion divisor this instance flies its shots with.</summary>
    public double ShotSlowMotion => _shotSlowMotion;

    /// <summary>Short description of the last fire attempt, for the log line and the HUD.</summary>
    public string LastShot { get; private set; } = "no weapon fired yet";

    /// <summary>Drains sound triggers emitted since the last call (gPlayNonpositionalSoundEffect / gRefreshPlayerWeaponSound).</summary>
    public IReadOnlyList<WeaponSoundEvent> DrainSoundEvents()
    {
        if (_soundEvents.Count == 0) return Array.Empty<WeaponSoundEvent>();
        var copy = _soundEvents.ToArray();
        _soundEvents.Clear();
        return copy;
    }

    /// <summary>Actions func_8006ACB0 sends to a direct-fire spawner (1, 2, 3, 0x12, 0x13, 0x15).</summary>
    private static readonly HashSet<int> DirectFireActions = new() { 1, 2, 3, 0x12, 0x13, 0x15 };

    public LevelWeapons(MisFile file, double shotSlowMotion = ShotSlowMotionDefault)
        : this(file, new WeaponInput(), shotSlowMotion)
    {
    }

    internal LevelWeapons(MisFile file, WeaponInput input, double shotSlowMotion = ShotSlowMotionDefault,
        DomeEffectPool? domePool = null, WeaponSlots? slots = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        _file = file;
        _input = input;
        _shotSlowMotion = shotSlowMotion > 0 ? shotSlowMotion : 1.0;
        Slots = slots ?? new WeaponSlots();
        if (domePool is not null) Slots.DomePool = domePool;
        Registry = WeaponCatalog.LoadRegistry(file);
        foreach (var record in EnemySpawnTable.ScanBankRecords(file.Bytes, 1))
        {
            _spawnRow1.TryAdd(record.Column, record);
            // gInstallSpawnRecord.c:55-68 replaces the bank slot. Keep the existing
            // beam/secondary lookup separate; their table reader predates these actions.
            if (!_weaponActionRow1.TryGetValue(record.Column, out var previous) ||
                ((SpawnFlags(record) & SpawnFlags(previous)) & 1) == 0)
                _weaponActionRow1[record.Column] = record;
        }
        foreach (var record in Registry.Values)
        {
            foreach (var half in new[] { record.HalfA, record.HalfB })
            {
                if (half is null || _models.ContainsKey(half.ModelId)) continue;
                var model = file.Models.FirstOrDefault(m => m.Id == half.ModelId);
                if (model is not null) _models[half.ModelId] = model;
            }
        }
        // gResetPlayerWeaponLoadout at level start, with the boot loadout
        // (func_80076A2C:194-203): the level must be able to fire without the menu. A caller that
        // hands its own block in has already loaded it (gResetActorAndPlaceView.c:224-234 copies the
        // session ids per port), so that block is not reset to the boot loadout here.
        if (slots is null) Slots.Reset(WeaponSlots.DefaultSlotIds, Registry);
    }

    /// <summary>Re-equips the slots from a loadout, like the menu's confirm handler does.</summary>
    /// <param name="slotIds">Three registry ids.</param>
    /// <param name="difficulty">Session difficulty that scales the ammunition.</param>
    public void Equip(IReadOnlyList<byte> slotIds, int difficulty = WeaponSlots.DefaultDifficulty) =>
        Slots.Reset(slotIds, Registry, difficulty);

    /// <summary>The registry record of a slot, or null when the slot is empty or unknown.</summary>
    public WeaponRecord? RecordOf(int slot)
    {
        if (slot < 0 || slot >= WeaponSlots.Count) return null;
        return Registry.TryGetValue(Slots.SlotIds[slot], out var record) ? record : null;
    }

    /// <summary>
    /// The projectile model of a shot: gWeaponFireDispatch passes <c>config + 0x44</c> (the live
    /// aRSL slot-0 word) to its spawners (func_8006ACB0:225-265), so the model follows the shared
    /// record's resource swap (func_8006BA50:219-221, func_8006BDFC:72-75) instead of the static
    /// first Cobj reference <see cref="ShotDefinition.ModelId"/>. The swapped slot-3 model is
    /// resolved lazily from the archive and cached like the preloaded slot-0 ones.
    /// </summary>
    private Model? ProjectileModel(WeaponRecord record)
    {
        int resourceId = WeaponSlots.ProjectileResourceWords(record).Word44;
        if (_models.TryGetValue(resourceId, out var model)) return model;
        model = _file.Models.FirstOrDefault(m => m.Id == resourceId);
        if (model is not null) _models[resourceId] = model;
        return model;
    }

    /// <summary>
    /// One frame of the weapon input: func_8006C3E0 subtracts the delta from the reload timers, then
    /// gWeaponSlotInput drives the three slot updates. Returns the number of shots that left a muzzle.
    /// </summary>
    /// <param name="body">The walker; its facing axis is the flight direction.</param>
    /// <param name="parts">The five player instances, for the arm muzzle (parts 2 and 3).</param>
    /// <param name="translated">Translated pad word (MechInput.TranslatePadButtons).</param>
    /// <param name="delta">Retail ticks of the frame (5 at 60 Hz).</param>
    public int Advance(MechBody body, IReadOnlyList<PlayerPart> parts, uint translated,
        int delta = RetailClock.TicksPerFrame)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(parts);
        _lastBody = body;
        _lastParts = parts;
        // gUpdatePlayerEntity.c:209: the control +0x2FC word is reset to -1 at the top of the
        // player update, before any slot is read, so the beam segment of gDrawGlowDiscEffect.c:316
        // exists only on frames whose own gBeamPartUpdate call stored a side. LevelScene also calls
        // ResetBeamControlPart every frame independent of the dead/respawn poll gate.
        ResetBeamControlPart();
        Slots.AdvanceTimers(delta);

        // func_80055E10:61: a locked control block returns before any slot is read, so a paused or
        // cut-scene player fires nothing and its button edges do not advance either.
        if (body.Frozen != 0) return 0;

        int fired = 0;
        _input.Poll(translated, Slots.WeaponState, slot => fired += TryFireSlot(body, parts, slot), CycleTarget);
        return fired;
    }

    /// <summary>
    /// func_80057E40:202-215 for the frame: decays both recoil timers and snapshots the displacement the
    /// pose of this frame uses. Retail runs it before gWeaponSlotInput (func_800588D4:287 vs :290), so a
    /// kick this frame's shot stamps only moves the arm on the next one.
    /// </summary>
    /// <param name="delta">Retail ticks of the frame (<see cref="RetailClock.TicksPerFrame"/> at 60 Hz).</param>
    public void AdvanceRecoil(int delta = RetailClock.TicksPerFrame) => Recoil.Advance(delta);

    /// <summary>gWeaponSlotUpdate (0x8006BA50, lines 169-217). Returns 1 when a shot left the muzzle.</summary>
    /// <param name="body">The walker.</param>
    /// <param name="parts">The player instances (parts 2 and 3 are the two arm records).</param>
    /// <param name="slot">Slot index.</param>
    public int TryFireSlot(MechBody body, IReadOnlyList<PlayerPart> parts, int slot)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(parts);
        if (slot < 0 || slot >= WeaponSlots.Count) return 0;
        if (Slots.Timers[slot] > 0) return 0;

        var record = RecordOf(slot);
        if (record is null)
        {
            LastShot = $"slot {slot} (id 0x{Slots.SlotIds[slot]:X2}) is not in the registry";
            return 0;
        }

        int counter = Slots.CounterOf(slot, out bool secondHalf);
        var half = record.Half(secondHalf);
        if (counter <= 0)
        {
            LastShot = $"slot {slot} ({record.Name}) is empty";
            // func_8006BA50:180-182: empty slot plays SE 0x0D with the player entity (obj) as the
            // cue's owner and returns.
            _soundEvents.Add(new WeaponSoundEvent(WeaponSoundKind.OneShot, EmptyAmmoSoundId, slot, OwnerOfBody?.Invoke(body)));
            return 0;
        }
        if (counter == 5)
        {
            // func_8006BA50:185-187: low-ammo warning plays SE 0x0E with the player entity (obj) as
            // the cue's owner.
            _soundEvents.Add(new WeaponSoundEvent(WeaponSoundKind.OneShot, LowAmmoSoundId, slot, OwnerOfBody?.Invoke(body)));
        }

        // gWeaponFireDispatch.c:170-180: action 2 falls back to 1 only when the control holds no
        // target block (state + 0x6C == 0); with a lock it keeps action 2 and solves the lead
        // direction instead (gSolveLeadDirection, :198-205).
        int action = half.Action;
        var target = LockedTarget?.Invoke();
        if (action == 2 && target is null) action = 1;

        // Beam weapons do not go through gWeaponFireDispatch at all: gWeaponSlotUpdate:188-190 routes
        // the types 10..12 and 14 to gBeamPartUpdate (func_8006B23C), which keeps a segment alive
        // instead of spawning a projectile.
        if (BeamType(half))
        {
            if (half.SoundId > 0)
                _soundEvents.Add(new WeaponSoundEvent(WeaponSoundKind.WeaponLoopRefresh, (byte)half.SoundId, slot));
            return FireBeam(body, parts, slot, half, record, ref counter);
        }
        // gWeaponFireDispatch (8006ACB0.c:159-163) plays before action and model checks, with the
        // player entity (owner) as the cue's owner.
        if (half.SoundId > 0)
            _soundEvents.Add(new WeaponSoundEvent(WeaponSoundKind.OneShot, (byte)half.SoundId, slot, OwnerOfBody?.Invoke(body)));

        // A non-dome dispatch returns success even if its spawner produces no object.
        // gWeaponFireDispatch.c:267-276, 298-302; gWeaponSlotUpdate.c:194-214.
        var state = new CadenceState(Slots.Cycles[slot]) { Timer = Slots.Timers[slot] };
        // func_8006BA50:205-210: the cycle and timer arithmetic of the shot that fires.
        if (!WeaponTrigger.TryFire(ref state, half.Cadence)) return 0;

        // func_8006ACB0:123-133: the arm record follows the parity of the counter, before the decrement.
        MuzzleSide = counter & 1;
        var muzzle = Muzzle(body, parts, MuzzleSide);
        LastMuzzle = muzzle;
        Recoil.Trigger(slot, MuzzleSide); // gWeaponFireDispatch.c:137-139, before dispatch.
        Shot? shot = null;
        switch (action)
        {
            case 5:
            case 9:
            case 4:
            case 0x14:
                if (ProjectileModel(record) is { } kind15Model)
                    shot = SpawnKind15(body, half, kind15Model, muzzle, target);
                break;
            case 0x0D:
                if (!ToggleDome(half))
                {
                    LastShot = $"slot {slot}: {record.Name} dome is off";
                    return 0;
                }
                break;
            case 0x0F:
                // gWriteCellEventValue.c:54-62: spawn column at owner, then write the
                // per-spawn +0x2E value only for kind 0x5C; do not mutate the bank template.
                SpawnCellEvent(body, half);
                break;
            case 0x11:
                // gAttachPartEffect.c:175-271: one attached node per owner, refreshed by
                // subsequent shots rather than allocated once per trigger.
                AttachPartEffect(half, muzzle);
                break;
            case 1:
            case 2:
            case 3:
            case 0x12:
            case 0x13:
            case 0x15:
                if (ProjectileModel(record) is { } model)
                {
                    // gWeaponFireDispatch.c:141-151, :170-176: posB is the locked target's +0x5C
                    // centre (the lock point), else posA + the owner axis, and the launch vector
                    // is normalize(posB - posA). The spawn passes that target to gSpawnDirectShot
                    // for every action but 1 (t1 at :205-212), which stores unk30 = 1 -> unkE0 = 1
                    // (gSpawnDirectShot.c:108-109, gProjectileInit.c:187); action 1 fires at the
                    // lock point without the pursuit word.
                    bool locked = target is not null;
                    var direction = Facing(body);
                    if (target is { } lockPoint)
                    {
                        direction = new[] { lockPoint.X - muzzle.X, lockPoint.Y - muzzle.Y, lockPoint.Z - muzzle.Z };
                        MechMath.Normalize(direction);
                        // :198-205: action 2 replaces that vector with the lead solution, and passes
                        // the lock as t1 with t2 = 0 (no secondary column of its own).
                        if (action == 2) direction = SolveLeadDirection(lockPoint, muzzle, half);
                    }
                    shot = new Shot(half, model, muzzle.X, muzzle.Y, muzzle.Z, 1.0, 0.0,
                        direction: direction, positionDivisor: 1,
                        pursuitState: locked && action != 1 ? 1 : 0)
                    {
                        LastOlderId = BeamHitWorld?.IdCounter,
                    };
                    // unkC4 is the spawn-time target block; the mover keeps reading its +0x5C while
                    // the stored serial matches (func_80035B7C:471-473), whichever entity the
                    // player control's +0x6C handle points at later.
                    if (locked && LockedEntity?.Invoke() is { } pursuitEntity && EntityAimPoint is { } aimPoint)
                    {
                        shot.PursuitTarget = () => aimPoint(pursuitEntity) is { } point
                            ? (point.X, point.Y, point.Z) : null;
                        // gSpawnDirectShot hands the block itself to unkC4 (gProjectileInit.c:212), so
                        // the mover also reads its type byte and +0x324 word (func_80035B7C:482-486).
                        shot.PursuitEntity = pursuitEntity;
                    }
                    Shots.Add(shot);
                }
                break;
        }

        // gWeaponFireDispatch.c:279-297: these branches return before the secondary tail.
        if (action is not (0x0D or 0x0F or 0x11) && half.SecondaryColumn != 0)
            SpawnEffect((byte)half.SecondaryColumn, muzzle.X, muzzle.Y, muzzle.Z,
                paramWord: 0, lifetimeTicks: ArmSecondaryLifetime, anchorShot: shot,
                armSide: MuzzleSide, nearPlayer: false,
                // gWeaponFireDispatch.c:287-297: an owner spawn on the shot makes its +0x50 (the
                // muzzle it was just created at) the holder target; the no-shot arm passes the t60
                // block (b = 0x64, the 0x40 holder bit) with the arm instance state + 0x178 +
                // offset * 76 as the holder.
                soundAnchor: shot is not null ? (shot.X, shot.Y, shot.Z) : ArmInstance(MuzzleSide),
                armHolder: shot is null);

        Slots.Cycles[slot] = state.Cycle;
        Slots.Timers[slot] = state.Timer;
        Slots.SpendAmmo(slot, counter, record);

        LastShot = $"slot {slot} {record.Name}, action 0x{half.Action:X2} from side {MuzzleSide} " +
                   $"at {muzzle.X},{muzzle.Y},{muzzle.Z}, ammo {counter - 1}";
        return 1;
    }

    private bool ToggleDome(ShotDefinition half)
    {
        // gWeaponEffectUpdate.c:53-60: the first block of the owner, whatever slot it was
        // allocated for; an owner without one (a loadout without a kind-13 record) gets the lazy
        // slot-0 block, and a full table fails the call.
        var block = DomePool.FindOrAllocate(Slots);
        if (block is null) return false;
        block.Interval = half.GapTicks;
        // gWeaponEffectUpdate.c:59-66: an untouched block initially has flags and time zero.
        if (_fireClock > block.ToggleDeadline) block.Active = !block.Active;
        block.ToggleDeadline = unchecked(_fireClock + 60);
        // :89-92: an armed press copies the parameters of the firing half into the block, and a
        // contact limit below the target radius follows it at 8/5. The C also mirrors the slot
        // counter of the firing press (stat +0x8A, :82-88) into bit 2 of the block's flags and of
        // the dome mesh's +0x18: while the counter is positive the block is armed, which selects the
        // 1000-damage branch of :352-355, the -0x50 radius kick of :341-346 and the lobe sprite of
        // :370-376; once it is spent the mesh keeps bit 2 instead, which gates the owner-facing dot
        // test of :327-331. The shipped kind-13 id 0x05 carries an empty second half
        // (NoShippedKind13RecordOpensTheArmedLobeSpriteGate), so the spent state is the one it runs.
        if (block.Active)
        {
            block.TargetRadius = half.DamageWord;
            block.ContactLimit = ReadHalfWord(half, 0x10);
            block.Damage = unchecked((short)half.ObjWord00);
            if (block.ContactLimit < block.TargetRadius)
                block.ContactLimit = block.TargetRadius * 8 / 5;
            // gWeaponEffectUpdate.c:78-88: idx = block +0x50 (the slot of the allocation) and the
            // word read is *(s16 *)((u8 *)obj->data + idx * 2 + 0x8A), the reserve counter
            // gResetPlayerWeaponLoadout.c fills from the record's second ammunition half.
            block.Armed = block.Slot < WeaponSlots.Count && Slots.Reserve[block.Slot] > 0;
        }
        return block.Active;
    }

    /// <summary>
    /// gUpdateWorldEffects (func_8005E0AC) for the owner's block, i.e. the per-frame
    /// gUpdateDomeFieldEffect (func_8005D8F4) of one dome weapon: the spring and contact pass of the
    /// armed block, then the ammo upkeep that spends from the counter of the slot the block was
    /// allocated for (+0x54, reserve first, :244-291).
    /// </summary>
    internal void UpdateDomeAmmo(int delta)
    {
        _fireClock = unchecked(_fireClock + delta);
        var block = DomePool.Find(Slots);
        if (block is null) return;
        // :385-388: an unarmed block carries neither a radius nor a radius velocity.
        if (!block.Active)
        {
            block.Radius = 0;
            block.RadiusVelocity = 0;
            return;
        }
        if (_fireClock > block.ToggleDeadline && _fireClock > block.NextSpend)
        {
            int domeSlot = block.Slot;
            int counter = Slots.CounterOf(domeSlot, out bool reserve);
            if (counter > 0)
            {
                counter--;
                if (reserve) Slots.Reserve[domeSlot] = counter;
                else Slots.Ammo[domeSlot] = counter;
            }
            if (counter <= 0) block.Active = false;   // :270, disarmed by the empty counter
            block.NextSpend = unchecked(_fireClock + block.Interval);
        }
        UpdateDomeContact(block, delta);
    }

    /// <summary>
    /// The armed pass of gUpdateDomeFieldEffect.c:208-384: the damped spring that expands the field
    /// toward its target radius, the owner-centred contact volume and the message 0xE the field sends
    /// to every candidate inside it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Spring, :202-206: <c>unk4C - v48</c> is the remaining distance, so
    /// <c>velocity += ((target - radius) * 2 - velocity * 8) * dt &gt;&gt; 8</c> and
    /// <c>radius += velocity</c>. The two radii of the contact comparison are taken from the radius
    /// <em>before</em> that update (<c>v48</c> at :202, then <c>twice</c> and <c>scale</c> of
    /// :207-208).
    /// </para>
    /// <para>
    /// Centre, :209-237: a player owner (<c>+0x16 == 1</c>) copies its 3x4 matrix and lifts the y
    /// translation by 0x1000 (:222); every other owner fetches part 0 through
    /// gTransformPartVertex. The port's owner is the walker, whose +0x50 is <see cref="MechBody"/>
    /// and whose y therefore gets the same 0x1000. The pose is the last one the fire path recorded:
    /// the block update runs before this frame's gWeaponSlotInput, like gUpdateWorldEffects in the
    /// entity world tick that precedes the player update.
    /// </para>
    /// <para>
    /// Contact, :301-368: D_800A8F90 entries are skipped when their id +0x08 is not positive
    /// (:305), when their team byte +0x18 equals the owner's (:308) or when their flag word +0x24
    /// carries 0x01000084 (:311). The broad phase rejects on any axis offset of
    /// <c>+0x4E * 16</c> (:314-326) and the narrow phase compares the sum of the squared offsets -
    /// each shifted right by four, squared and shifted back by twelve - with
    /// <c>(v48^2 &gt;&gt; 12) + ((r + 2 * v48) * r &gt;&gt; 12)</c> for the candidate radius
    /// r = +0x6E (:332-340), after the owner-facing dot test of :327-331. A hit kicks the radius
    /// velocity to -0x10 (:345) and sends message 0xE - kind byte 8, the owner's +0x14 as source,
    /// the damage word as the payload - to the candidate (:350-368). The damage is the block's
    /// +0x50 base word for every kind but 2, 7 and 0xF, which take a 1-in-8 random 0x12C draw
    /// instead (:352-365): the C's 1000-damage branch there is gated on bit 2 (mask 0x4) of the block's
    /// flags word, which gWeaponEffectUpdate.c:82-88 mirrors from the slot's +0x8A reserve word; the port
    /// models it as `DomeEffectBlock.Armed` (DomeEffectPool.cs:40), set at :581, read at :741-766, :850.
    /// </para>
    /// <para>
    /// Matrix copy, :209-237: the owner's 3x4 block lands at <c>+0x18..+0x44</c> and its only
    /// reachable readers are the two the contact pass already uses - the centre
    /// <c>+0x3C/+0x40/+0x44</c> of :315-317, which is <c>centreX/Y/Z</c> here (the player's y lifted by
    /// 0x1000 at :222), and the facing row <c>+0x30..+0x38</c> of the dot test at :328, which is
    /// <see cref="MechBody.AxisX"/>, <c>AxisY</c> and <see cref="MechBody.AxisZ"/>. The copy is
    /// therefore folded into this method instead of being stored.
    /// </para>
    /// <para>
    /// Lobe arcs, :238-244: the twelve lobes of <c>+0x58</c> are stepped with gSpawnLobeArc in index
    /// order right after the matrix copy and before the damage window and the contact walk, so a
    /// lobe arc rides the same expanded radius the contact pass measures. See
    /// <see cref="DomeLobeField"/> for the per-lobe arithmetic and <see cref="AppendDomeArcs"/> for
    /// the colour-drained life of the ribbon node.
    /// </para>
    /// <para>
    /// Armed-lobe sprite, :370-376: the check block runs for every candidate that reaches it - the one
    /// the narrow phase accepts and, through the <c>goto check</c> of :348, the first one it rejects -
    /// and while bit 2 of the block's flags is set it takes the first armed lobe with
    /// gTakeArmedLobePoint (func_8005CED4) and draws a gCreateRibbonBeam from that lobe point to the
    /// candidate's +0x5C centre, then falls through to the message of :350-368 (<c>goto send</c>). The
    /// facing test of :64-69 inside that call measures the candidate's instance origin
    /// <c>+0x50/+0x54/+0x58</c> (see <see cref="InstanceOrigin"/>), while the ribbon's far end stays
    /// the attached <c>+0x5C</c> centre of :373.
    /// The successful path does not clear <c>notified</c>, so the branch repeats over the armed lobes
    /// of the frame and only a check block that finds no lobe to take sets the flag to 0 for the rest
    /// of the walk; when no candidate reaches the block at all, :379-384 disarms every lobe. The gate
    /// is bit 2 of the block's flags, which gWeaponEffectUpdate.c:82-88 keeps closed while the dome
    /// slot's <c>+0x8A</c> reserve word is spent - the shipped state of id 0x05 (see
    /// <see cref="ToggleDome"/>).
    /// </para>
    /// </remarks>
    private void UpdateDomeContact(DomeEffectBlock block, int delta)
    {
        if (delta <= 0) return;
        int v48 = block.Radius;                                             // :202
        block.RadiusVelocity += ((block.TargetRadius - v48) * 2 - block.RadiusVelocity * 8) * delta >> 8;
        block.Radius += block.RadiusVelocity;
        int twice = v48 * 2;                                                // :207
        int scale = (v48 * v48) >> 12;                                       // :208
        var body = _lastBody;
        int centreX = body?.X ?? 0, centreY = (body?.Y ?? 0) + 0x1000, centreZ = body?.Z ?? 0;   // :222
        if (body is not null) StepDomeLobes(block, body, centreX, centreY, centreZ);             // :238-244
        if (BeamHitWorld is not { } world)
        {
            // :302-384 with no candidate of the frame: the check block is never reached, so the armed
            // bits of the twelve lobes are cleared and nothing is drawn.
            if (body is not null) _domeLobes?.ClearArmedLobes();
            return;
        }
        int limit = block.ContactLimit * 16;                                 // :314
        int meshFlags = DomeMeshFlags(block);                                // dome mesh +0x18 byte
        bool notified = true;                                                // :200
        var candidates = new List<LiveEntity>(world.Active.Count + ExtraHitTargets.Count);
        candidates.AddRange(world.Active);
        candidates.AddRange(ExtraHitTargets);
        foreach (var candidate in candidates)
        {
            if (candidate.RuntimeId <= 0 && !ExtraHitTargets.Contains(candidate)) continue;   // :305
            if (EntityCommandDispatch.TeamOf(candidate) == OwnerTeam) continue;              // :308
            if ((candidate.Flags & 0x01000084) != 0) continue;                                // :311
            if (candidate.PairCoord is not { } coord) continue;
            var origin = InstanceOrigin(candidate, coord);                                   // :64-66
            int dx = unchecked(coord.X - centreX), dy = unchecked(coord.Y - centreY),
                dz = unchecked(coord.Z - centreZ);
            if (Math.Abs(dx) >= limit || Math.Abs(dy) >= limit || Math.Abs(dz) >= limit) continue;
            // :327-331: while bit 2 of the dome mesh's +0x18 byte is set, a candidate behind the owner
            // is skipped (gVectorDot(delta, &self->unk30) < 0, 16.16 middle-word products,
            // gVectorDot.c:50-69). unk30..+8 is the owner's +0x44/+0x48/+0x4C row copied at :216-218,
            // the facing axis the port keeps on MechBody. gWeaponEffectUpdate.c:82-88 sets that bit
            // while the slot counter is spent and clears it while it is positive, i.e. it is the
            // complement of the block's armed flag (see ToggleDome).
            if ((meshFlags & 4) != 0)
            {
                int dot = (int)(((long)dx * (body?.AxisX ?? 0)) >> 16)
                    + (int)(((long)dy * (body?.AxisY ?? 0)) >> 16)
                    + (int)(((long)dz * (body?.AxisZ ?? 0)) >> 16);
                if (dot < 0) continue;
            }
            int sx = dx >> 4, sy = dy >> 4, sz = dz >> 4;
            int r2 = (coord.Radius + twice) * coord.Radius;                                    // :335-336
            int dist = (sx * sx >> 12) + (sy * sy >> 12) + (sz * sz >> 12);                     // :332-339
            short damage;
            if (dist >= scale + (r2 >> 12)) goto check;                                        // :340, :348
            // :341-346: a contact drives the spring back, harder while the block is armed.
            block.RadiusVelocity = block.Armed ? -0x50 : -0x10;                                // :342-346
            damage = candidate.DispatchType is 2 or 7 or 0x0F
                ? (short)(block.Armed ? 1000                                                   // :353-354
                    : ((int)(Random() & 7) == 7 ? 0x12C : 0))                                  // :356-361
                : unchecked((short)block.Damage);                                              // :364
        send:
            // :350-368: msg.c = 8, msg.b = the damage word, msg.a = the owner's +0x14 and msg.d =
            // the owner block. The port has no live entity for the player's weapon, so the attack
            // stays null like the beam callbacks (LevelScene hands it out for both).
            candidate.HandleMessage(14, world, new DirectHit(BeamSourceWord, damage, 8, BeamAttacker));
        check:
            // :370-377: the first candidate of the frame takes one sprite per armed lobe (the
            // `goto send` of :375 returns here), and its message follows through that send. The lobe
            // point needs the dome matrix of the copy above, which exists only with an owner (the
            // block itself is allocated per owner, so this holds whenever one is armed).
            if (block.Armed && notified && body is { } owner && _domeLobes is { } lobes
                && lobes.TakeArmedLobePoint(block.Radius, owner.Basis, centreX, centreY,
                    centreZ, meshFlags, origin.X, origin.Y, origin.Z, out var lobePoint))
            {
                // :372-374: the ribbon from the lobe point to the candidate's attached centre, which
                // gAllocAttachedEffectNode takes from the +0x28 coord block, i.e. +0x5C - not the
                // instance origin the facing test just measured.
                _domeArcs.Add(
                    BeamGeometry.ArmedLobeBeam(lobePoint, (coord.X, coord.Y, coord.Z), Random));
                damage = candidate.DispatchType is 2 or 7 or 0x0F
                    ? (short)(block.Armed ? 1000 : ((int)(Random() & 7) == 7 ? 0x12C : 0))
                    : unchecked((short)block.Damage);
                goto send;
            }
            notified = false;                                                                  // :377
        }
        // :379-384: no candidate of the frame reached the check block, so no lobe is armed.
        if (notified) _domeLobes?.ClearArmedLobes();
    }

    /// <summary>
    /// The candidate's instance position <c>+0x50/+0x54/+0x58</c> that the facing test of
    /// gTakeArmedLobePoint.c:64-66 measures - not the <c>+0x5C/+0x60/+0x64</c> collision centre the
    /// narrow phase of gUpdateDomeFieldEffect.c:315-317 uses. Retail keeps the origin at +0x50
    /// (gInitObjectFromDef.c:208) and writes the transformed frame centre to +0x5C. The port binds the
    /// origin as the translation of the instance pose beside the centre
    /// (<see cref="CollisionCoord.FromModel"/>, <see cref="ModelPartPose"/>); a record without a pose
    /// has no separate centre, so its x/z are the position <see cref="LiveEntity.GroundPosition"/>
    /// reports of +0x50/+0x58 and its y the one the record was built from.
    /// </summary>
    /// <param name="candidate">The candidate whose origin the test needs.</param>
    /// <param name="coord">The +0x5C record the narrow phase measured, which carries the origin.</param>
    private static (int X, int Y, int Z) InstanceOrigin(LiveEntity candidate, CollisionCoord coord)
    {
        if (coord.PartPose is { } pose) return (pose.Matrix.Tx, pose.Matrix.Ty, pose.Matrix.Tz);
        var (x, z) = candidate.GroundPosition;
        return (x, coord.Y, z);
    }

    /// <summary>
    /// gUpdateDomeFieldEffect.c:238-244: <c>for (i = 0; i &lt; 12; i++) gSpawnLobeArc(self, self + 0x58 +
    /// i * 0x1C)</c>. The lobe offsets and angles are state of the block, so a new block starts at the
    /// gResetMotionState values of gAllocDomeEffectBlock.c:158-160.
    /// </summary>
    /// <param name="block">The dome block whose twelve lobes step.</param>
    /// <param name="body">The owner the matrix copy of :209-237 came from.</param>
    /// <param name="centreX">Block +0x3C of the copy.</param>
    /// <param name="centreY">Block +0x40.</param>
    /// <param name="centreZ">Block +0x44.</param>
    private void StepDomeLobes(DomeEffectBlock block, MechBody body, int centreX, int centreY, int centreZ)
    {
        if (!ReferenceEquals(_domeLobeBlock, block))
        {
            // gAllocDomeEffectBlock.c:158-160: a fresh block resets all twelve lobes before the
            // first update; the port keeps them beside the block instead of inside it.
            _domeLobeBlock = block;
            _domeLobes = new DomeLobeField();
        }
        _createdArcs.Clear();
        // The matrix at +0x18 is the owner's 3x3 block at +0x2C (:209-237) with its translation
        // zeroed by func_80010820; +0x48 is the radius the spring of :202-206 just advanced.
        _domeLobes!.Step(_fireClock, block.Radius, body.Basis, centreX, centreY, centreZ,
            DomeMeshFlags(block), Random, _createdArcs);
        foreach (var arc in _createdArcs) _domeArcs.Add(arc);
    }

    /// <summary>
    /// One list pass for dome ribbon nodes (gRunSceneListPasses.c:43 -&gt; gTickBeamNodeList.c:58-73
    /// -&gt; gStepBeamNode.c:118-142). The creation pass only sets 0x800 (Activated); subsequent
    /// passes drain its entry colour by <paramref name="step"/> (gFrameDelta) and integrate any
    /// side buffer. A node marked 0x1000 (Retiring) on the previous pass is unlinked before drawing.
    /// </summary>
    private void AppendDomeArcs(int step)
    {
        for (int i = _domeArcs.Count - 1; i >= 0; i--)
        {
            if (!TickBeamListNode(_domeArcs[i], step))
                _domeArcs.RemoveAt(i);
        }
        int insertAt = 0;
        for (int i = 0; i < _domeArcs.Count; i++)
            BeamPrimitives.Insert(insertAt++, _domeArcs[i]);
    }

    /// <summary>
    /// The +0x18 flag byte of the player's dome patch mesh, the byte gSpawnLobeArc reads as
    /// <c>obj-&gt;flags-&gt;flags</c> for its two angle clamps (gSpawnLobeArc.c:68-81) and the contact pass
    /// as the gate of the facing test (:327). gAllocDomeEffectBlock.c:141-149 builds the player mesh
    /// with flags 9, and gWeaponEffectUpdate.c:82-88 moves bit 2 of it against the block's armed flag:
    /// spent reserve sets it (the shipped state of id 0x05, whose second half is empty), a positive one
    /// clears it. Both clamps of gSpawnLobeArc stay on either way (bit 0 of the byte).
    /// </summary>
    private static int DomeMeshFlags(DomeEffectBlock block) => 0x09 | (block.Armed ? 0 : 0x04);

    private DomeLobeField? _domeLobes;
    private DomeEffectBlock? _domeLobeBlock;
    private readonly List<RibbonBeam> _domeArcs = new();
    private readonly List<RibbonBeam> _createdArcs = new();

    private static ushort SpawnFlags(SpawnTableRecord record) => record.Payload.Length >= 0x34
        ? BinaryPrimitives.ReadUInt16LittleEndian(record.Payload.AsSpan(0x32)) : (ushort)0;

    private void SpawnCellEvent(MechBody body, ShotDefinition half)
    {
        byte column = (byte)half.SecondaryColumn;
        if (!_weaponActionRow1.TryGetValue(column, out var record)) return;
        // gWriteCellEventValue.c:58: gSpawnTypeAtOwner(object, column, 0, bank, 0) with the player as
        // owner, so its +0x50 position is the holder target and its +0x28 model instance supplies the
        // anchor scale ((*(s32 *)(owner + 0x28 + 0x40)) >> 4) for gBuildNodePlacement.c:254-262.
        var outcome = CreateFromTable(column, (body.X, body.Y, body.Z), (body.X, body.Y, body.Z),
            (body.X, body.Y, body.Z), anchorScale: AnchorScaleOf(body));
        if (!SpawnTableFactory.IsCreated(outcome)) return;
        int value = 0;
        // gWriteCellEventValue.c:58-60 guards the store with the result of the call, and
        // gSpawnTypeAtOwner.c:84-91 answers 0 for a deferred cell even when it parks the request
        // (:88-90); only the direct arm of :93-95 hands the object back. The parked request is
        // instantiated by a later gStreamDeferredSpawns pass (gStreamDeferredSpawns.c:179-207), which
        // is SpawnAtOwnerOutcome.Streamed here, so that arm creates the object without the store.
        if (outcome == SpawnAtOwnerOutcome.Created
            && record.Kind == SpawnTableEntry.KindDomeMeshEffect && record.Payload.Length >= 0x30)
        {
            value = half.ObjWord00;
            // gSpawnObjectFromTable.c:347-349 installs the source descriptor pointer on the
            // instance. +0x2E is therefore a live bank word, not a change to the MIS bytes: the
            // installed D_800A7040 record is the copy gSpawnObjectFromTable.c:411-413 reads it from.
            BinaryPrimitives.WriteUInt16LittleEndian(record.Payload.AsSpan(0x2E), (ushort)value);
            SpawnFactory?.SetCellEventValue(column, 1, (ushort)value);
        }
        // The spawned object itself: a kind-0x5C record becomes a gSpawnDomeMeshEffect node of the
        // effect list the tick walks. It exists on both arms - the deferred request is instantiated
        // by the same frame's stream pass - so the node is announced whichever one created it, with
        // the object->unk12 width resolved by gBuildNodePlacement.c:254-262 (:380).
        if (record.Kind == SpawnTableEntry.KindDomeMeshEffect)
            // gWriteCellEventValue.c:58 passes owner -> gCreateModelNode.c:174-180 stores owner at
            // anchor +0x04 with +0x38 = 0 -> gSpawnObjectFromTable.c:352 stores anchor at marker
            // +0x1C. gWriteCellEventValue tags no res->flags team bits (teamFlags = 0).
            OnCellEventNode?.Invoke(column, body.X, body.Y, body.Z, _created[0].NodeWidth, 0,
                OwnerOfBody?.Invoke(body));
        // The fire path's own record of the spawn: its lifetime and param word. A kind-0x5C entry is
        // no longer drawn from here - the scene's node list draws it (LevelSceneEnemyVisuals).
        EffectSpawns.Add(new WeaponEffectSpawn(column, record.Kind, 1, value, ArmSecondaryLifetime,
            body.X, body.Y, body.Z, null, MuzzleSide, false));
    }

    /// <summary>
    /// Port of gAttachPartEffect (<c>func_8005CBCC</c>, <c>gAttachPartEffect.c:175-270</c>,
    /// <c>asm/us/main.s:89718-89911</c>): refreshes an existing active <c>D_800A22B0</c> node for
    /// this owner (while <c>!(node-&gt;flags &amp; 2)</c>, <c>gFindActivePartEffectByOwner.c:45-48</c>),
    /// or allocates a new node, computes the arm/lead basis (:207-231), updates the cell flags
    /// (<c>&amp;= 0xFB</c>, <c>|= 1</c>, :233-241), installs callback <c>D_8005CA04</c> (:243-244),
    /// calls <c>gSpawnTypeAtOwner(0, arg5-&gt;unk0F, &amp;local, row, &amp;node-&gt;self)</c> (:246-249),
    /// and initializes <c>unk2B/unk1C/second/unk1E/flags/unk2A/unk14/unk29/unk18/first/unk10</c>.
    /// </summary>
    private void AttachPartEffect(ShotDefinition half, (int X, int Y, int Z) muzzle)
    {
        LiveEntity? owner = _lastBody is { } lastBody ? OwnerOfBody?.Invoke(lastBody) : null;
        LiveEntity? lockedEntity = LockedEntity?.Invoke();

        // gAttachPartEffect.c:188-189, gFindActivePartEffectByOwner.c:45-48:
        // match active node with node->second == arg0 && !(node->flags & 2).
        var existing = FindActivePartEffectByOwner(owner);
        if (existing is not null)
        {
            existing.Lifetime = BeamSweepNode.InitialLifetime;     // :265 node->unk18 = 0x96
            existing.Target = lockedEntity;                        // :266 node->first = arg2
            if (lockedEntity is not null)
                existing.TargetRuntimeId = lockedEntity.RuntimeId; // :267-269 node->unk10 = arg2->unk08
            return;
        }

        if (_lastBody is not { } body || _lastParts is not { } parts) return; // :191 arg3 == 0
        if (_beamSweepPool.Count >= BeamSweepNode.PoolCapacity) return;       // :199 gTakePoolNode == 0

        var node = new BeamSweepNode { Pos = muzzle };                        // :205-206 node->vec = local.vec
        _beamSweepPool.Insert(0, node);

        // gAttachPartEffect.c:207-231: locked target solves lead direction (speed << 4, arc << 4)
        // or normalizes (target - muzzle), then gBuildBasisFromAxis; unlocked copies arm coord.
        Gte.Mat basis;
        if (LockedTarget?.Invoke() is { } target)
        {
            var direction = new int[3];
            if (half.SpeedWord > 0)
            {
                var (dx, dy, dz, scale) = TargetMotion(lockedEntity);
                LeadDirectionSolver.Solve(
                    target: new[] { muzzle.X, muzzle.Y, muzzle.Z },
                    output: direction,
                    step: half.SpeedWord << 4,                        // :209 arg5->unk06 << 4
                    maxDistance: half.ArcWord << 4,                   // :210 arg5->unk0A << 4
                    start: new[] { target.X, target.Y, target.Z },
                    direction: new[] { dx, dy, dz },
                    scale: scale);
            }
            else
            {
                direction[0] = unchecked(target.X - muzzle.X);
                direction[1] = unchecked(target.Y - muzzle.Y);
                direction[2] = unchecked(target.Z - muzzle.Z);
                MechMath.Normalize(direction);                        // :219 func_8001A180
            }
            basis = new Gte.Mat(BeamGeometry.BuildBasisFromAxis(direction), 0, 0, 0); // :221 func_800193F8
        }
        else
        {
            basis = ArmMatrix(body, parts, MuzzleSide);               // :222-231 copy arg3->coord
        }

        byte column = (byte)half.SecondaryColumn;                     // arg5->unk0F = def + 0x1B
        PlayerUnit? linkedPlayer = owner is not null ? ResolveLinkedPlayer?.Invoke(owner) : null;
        int row = owner is not null ? GetEntitySpawnBank(owner, linkedPlayer) : PlayerSpawnBank;

        // gAttachPartEffect.c:233-241: clear bit 2 (&= 0xFB), then set bit 0 (|= 1) in D_800A6578.
        ClearCellFlags(column, 0x04, 0x01, row);

        // gAttachPartEffect.c:243-244: node->self = node; node->callback = D_8005CA04.
        node.CallbackInstalled = true;

        // gAttachPartEffect.c:246-249: gSpawnTypeAtOwner(0, arg5->unk0F, &local, row, &node->self).
        // Cell bit 2 was just cleared and bit 0 set, so deferral cannot hit; non-Created fails.
        // local.flag = 0xC (gAttachPartEffect.c:186): unk49 bits 0x08|0x04 give the anchor the arm/lead
        // basis at local+0x1C and the muzzle at local+0x10, and no 0x40 holder bit - the no-holder arm
        // of gBuildNodePlacement composes the record rotation with that basis (gCreateModelNode.c:185-211).
        var outcome = CreateFromTable(column, muzzle, muzzle, owner: null, ownerBlock: null,
            anchorScale: null, row: row,
            placementAnchor: new PeriodicPlacementAnchor(basis.W, muzzle.X, muzzle.Y, muzzle.Z));
        var record = SpawnFactory?.Resolve(row, column)
            ?? (row == PlayerSpawnBank && _weaponActionRow1.TryGetValue(column, out var r) ? r : null);
        if (outcome != SpawnAtOwnerOutcome.Created || record is null)
        {
            node.Flags = BeamSweepNode.FlagRelease;                   // :248 node->flags = 1
            return;
        }

        WeaponRibbonEmitter? emitter = null;
        if (EmitterEffectParams.FromRecord(record) is { } parameters)
        {
            // gSpawnObjectFromTable.c:383 -> gAttachMessageName(0, ...) -> gInitEmitterParticle.c:344-346:
            // invokes D_8005CA04(3, object, 0, 0) BEFORE seeding the first particle node.
            emitter = new WeaponRibbonEmitter(parameters, muzzle, basis, Random, ParticleLights,
                onBeforeSeed: e => HandleBeamSweepEffect(3, record.Kind, e, node, 0));
        }
        else
        {
            HandleBeamSweepEffect(3, record.Kind, null, node, 0);
        }

        // gAttachPartEffect.c:252-269: populate node fields after successful spawn.
        node.HitKind = KindOf(half);                                  // :253 node->unk2B = arg5->unk13
        node.Damage = unchecked((ushort)half.ObjWord00);              // :254 node->unk1C = arg5->unk00
        node.Owner = owner;                                           // :255 node->second = arg0
        node.ImpactColumn = (byte)half.ObjWord0E;                     // :256 node->unk1E = arg5->unk0E
        node.Flags = 0;                                               // :257 node->flags = 0
        node.ClearHitTargets();                                       // :258 node->unk2A = 0
        if (owner is not null)
            node.OwnerRuntimeId = owner.RuntimeId;                    // :259-261 node->unk14 = owner->unk08
        node.ImpactCooldown = 0;                                      // :262 node->unk29 = 0
        node.Lifetime = BeamSweepNode.InitialLifetime;                // :265 node->unk18 = 0x96
        node.Target = lockedEntity;                                   // :266 node->first = arg2
        if (lockedEntity is not null)
            node.TargetRuntimeId = lockedEntity.RuntimeId;            // :267-269 node->unk10 = arg2->unk08

        EffectSpawns.Add(new WeaponEffectSpawn(column, record.Kind, row, half.ObjWord00,
            BeamSweepNode.InitialLifetime, muzzle.X, muzzle.Y, muzzle.Z, null, MuzzleSide, false)
        {
            RibbonEmitter = emitter,
            SweepNode = node,
        });
    }

    /// <summary>
    /// Port of gFindActivePartEffectByOwner (<c>func_8005CB80</c>,
    /// <c>gFindActivePartEffectByOwner.c:41-50</c>, <c>asm/us/main.s:89689-89714</c>): first active
    /// node in <c>D_800A22B0</c> whose <c>second == target</c> and <c>!(flags &amp; 2)</c>.
    /// </summary>
    private BeamSweepNode? FindActivePartEffectByOwner(LiveEntity? owner)
    {
        for (int i = 0; i < _beamSweepPool.Count; i++)
        {
            var node = _beamSweepPool[i];
            if (ReferenceEquals(node.Owner, owner) && (node.Flags & BeamSweepNode.FlagRetiring) == 0)
                return node;
        }
        return null;
    }

    /// <summary>
    /// Port of gSweepSpritePool (<c>func_8005C0C0</c>, <c>gSweepSpritePool.c:51-72</c>):
    /// releases flag-bit-0 nodes from <c>D_800A22B0</c> and nulls stale <c>first</c>/<c>second</c>
    /// entity references whose runtime id changed (or whose player entity retired).
    /// </summary>
    private void SweepSpritePool()
    {
        for (int i = _beamSweepPool.Count - 1; i >= 0; i--)
        {
            var node = _beamSweepPool[i];
            if ((node.Flags & BeamSweepNode.FlagRelease) != 0)        // :60-62
            {
                _beamSweepPool.RemoveAt(i);
                continue;
            }
            if (node.Target is not null && node.Target.RuntimeId != node.TargetRuntimeId) // :64-66
                node.Target = null;
            if (node.Owner is not null && (node.Owner.RuntimeId != node.OwnerRuntimeId
                || (node.Owner is PlayerUnit player && player.Dead))) // :68-70
                node.Owner = null;
        }
    }

    /// <summary>
    /// Port of gHandleBeamSweepEffect (<c>func_8005CA04</c> / <c>D_8005CA04</c>,
    /// <c>gHandleBeamSweepEffect.c:92-129</c>, <c>asm/us/main.s:89582-89687</c>):
    /// msg 3 updates emitter flags <c>(&amp; ~8) | 1</c> behind <c>obj-&gt;unk20-&gt;type == 0x57</c>
    /// and sets <c>obj-&gt;unk10 |= 1</c>; msg 1 ticks <c>t-&gt;unk18</c> (sending msg 8 on
    /// underflow), checks missing <c>t-&gt;unk08</c> (setting <c>t-&gt;flags |= 2</c> and
    /// <c>obj-&gt;unkF |= 1</c>), and calls <c>gSweepBeamSegments</c>; msg 2 sets
    /// <c>t-&gt;flags |= 1</c>.
    /// </summary>
    internal int HandleBeamSweepEffect(uint msg, byte objType, WeaponRibbonEmitter? emitter,
        BeamSweepNode node, int arg2)
    {
        switch (msg)
        {
            case 3: // gHandleBeamSweepEffect.c:98-103
                if (objType == SpawnTableEntry.KindEmitter && emitter is not null)
                    emitter.ApplyBeamSweepInitFlags();                // :100 obj->unk8E = (obj->unk8E & 0xFFF7) | 1
                emitter?.SetRuntimeFlag10(1);                         // :102 obj->unk10 |= 1
                break;
            case 1: // gHandleBeamSweepEffect.c:104-123
                if (objType == SpawnTableEntry.KindEmitter && emitter is not null)
                {
                    if (node.Lifetime >= 0)                           // :107
                    {
                        int v = unchecked(node.Lifetime - arg2);      // :108
                        node.Lifetime = v;                            // :109
                        if (v < 0)                                    // :110
                        {
                            node.Flags |= BeamSweepNode.FlagRetiring; // :111 t->flags |= 2
                            emitter.StopEmission();                   // :112-114 obj->handler(8, obj, 0, 0)
                        }
                    }
                    if (node.Owner is null)                           // :116-120
                    {
                        node.Flags |= BeamSweepNode.FlagRetiring;     // :118 t->flags |= 2
                        emitter.RetireRequested = true;               // :119 obj->unkF |= 1
                    }
                    SweepBeamSegments(objType, emitter, node);        // :121 func_8005C344
                }
                return 0;
            case 2: // gHandleBeamSweepEffect.c:124-126
                node.Flags |= BeamSweepNode.FlagRelease;              // :125 (*obj->unk1C->unk48)->flags |= 1
                break;
        }
        return 0;
    }

    /// <summary>
    /// Port of gSweepBeamSegments (<c>func_8005C344</c>, <c>gSweepBeamSegments.c:190-390</c>,
    /// <c>asm/us/main.s:89125-89579</c>): raycasts the emitter's segment chain against the map
    /// (calling <see cref="SpawnBeamContactImpact"/> at :253/:268/:280), then scans active entities
    /// in <c>D_800A8F90</c> against the <c>[head, tail]</c> segment, deduplicating via
    /// <c>gInsertSweepHitTarget</c>, delivering message <c>0x0E</c>, and spawning the impact column
    /// with kind 1 / 0x12 team-flag tagging.
    /// </summary>
    internal void SweepBeamSegments(byte objType, WeaponRibbonEmitter emitter, BeamSweepNode tgt)
    {
        if (objType != SpawnTableEntry.KindEmitter) return;           // :220-222
        var particles = emitter.Particles;
        if (particles.Count == 0) return;                             // :224-227

        const int headIdx = 0;
        int tailIdx = particles.Count - 1;                            // :228-230

        // gSweepBeamSegments.c:231-283: map raycast (gTraceMapRay(&tgt->pos, &end->pos, &hit, 0, 1)).
        if (BeamGroundMap is { } map)
        {
            if (particles.Count > 1)                                  // :231 head->next != 0
            {
                var tailP = particles[tailIdx];
                var ray = MechCollision.Ray(map,
                    new Vec3(tgt.Pos.X, tgt.Pos.Y, tgt.Pos.Z),
                    new Vec3(tailP.X, tailP.Y, tailP.Z),
                    floors: true, callerS1: unchecked((int)0x80000000));
                if (ray.Result != 0 && ray.Hit is { } hit)
                {
                    int dHit = MechMath.Sqrt12(MechMath.SumSquares3(
                        unchecked(hit.X - tgt.Pos.X),
                        unchecked(hit.Y - tgt.Pos.Y),
                        unchecked(hit.Z - tgt.Pos.Z)));
                    int s1 = unchecked(dHit << 2) >> 4;               // :239
                    var headP = particles[headIdx];
                    int dHead = MechMath.Sqrt12(MechMath.SumSquares3(
                        unchecked(headP.X - tgt.Pos.X),
                        unchecked(headP.Y - tgt.Pos.Y),
                        unchecked(headP.Z - tgt.Pos.Z)));
                    s1 = unchecked(s1 - (unchecked(dHead << 2) >> 4)); // :244
                    if (s1 < 0)                                       // :245-255
                    {
                        if ((tgt.Flags & BeamSweepNode.FlagRetiring) != 0)
                        {
                            emitter.MarkParticleClipped(headIdx);     // :247 head->flags |= 1
                            return;
                        }
                        emitter.SetParticlePosition(headIdx, hit.X, hit.Y, hit.Z); // :250 head->pos = t.v
                        emitter.MarkParticleClipped(headIdx + 1);     // :251 head->next->flags |= 1
                        SpawnBeamContactImpact((hit.X, hit.Y, hit.Z),
                            unchecked((short)headP.Size) << 4, tgt);  // :253 func_8005C184
                        return;
                    }
                    int pIdx = 0;
                    short step = emitter.Parameters.Limit;            // owner->step (+0x90)
                    while (pIdx < particles.Count)                    // :257-263
                    {
                        if (s1 < 0) break;
                        s1 = unchecked(s1 - step);
                        pIdx++;
                    }
                    if (pIdx < particles.Count)                       // :264-271
                    {
                        tailIdx = pIdx;
                        if (tailIdx + 1 < particles.Count)            // :266 tail->next != 0
                        {
                            emitter.MarkParticleClipped(tailIdx + 1); // :267 tail->next->flags |= 1
                            SpawnBeamContactImpact((hit.X, hit.Y, hit.Z),
                                unchecked((short)headP.Size) << 4, tgt); // :268 head->radius << 4
                        }
                        emitter.SetParticlePosition(tailIdx, hit.X, hit.Y, hit.Z); // :270 tail->pos = t.v
                    }
                }
            }
            else                                                      // :272-283 single segment
            {
                var headP = particles[headIdx];
                var ray = MechCollision.Ray(map,
                    new Vec3(tgt.Pos.X, tgt.Pos.Y, tgt.Pos.Z),
                    new Vec3(headP.X, headP.Y, headP.Z),
                    floors: true, callerS1: unchecked((int)0x80000000));
                if (ray.Result != 0 && ray.Hit is { } hit)
                {
                    if ((tgt.Flags & BeamSweepNode.FlagRetiring) != 0)
                        emitter.MarkParticleClipped(headIdx);         // :276 head->flags |= 1
                    else
                        emitter.SetParticlePosition(headIdx, hit.X, hit.Y, hit.Z); // :278 head->pos = t.v
                    SpawnBeamContactImpact((hit.X, hit.Y, hit.Z),
                        unchecked((short)headP.Size) << 4, tgt);      // :280 func_8005C184
                }
            }
        }

        if ((tgt.Flags & BeamSweepNode.FlagSkipCandidates) != 0) return; // :284-286
        if (headIdx == tailIdx) return;                               // :287-289
        if (BeamHitWorld is not { } world) return;

        var head = particles[headIdx];
        var tail = particles[tailIdx];
        uint ownerSourceWord = OwnerSourceWord(tgt.Owner);
        ushort ownerUnk14 = unchecked((ushort)ownerSourceWord);

        var candidates = new List<LiveEntity>(world.Active.Count + ExtraHitTargets.Count);
        candidates.AddRange(world.Active);
        candidates.AddRange(ExtraHitTargets);
        const int lim = 0x14000;                                      // :304
        foreach (var cand in candidates)
        {
            if (tgt.Owner is not null && ownerUnk14 == CandidateUnk14(cand)) continue; // :293
            if (cand.RuntimeId <= 0 && !ExtraHitTargets.Contains(cand)) continue;      // :296
            if (cand.PairCoord is not { } candCoord) continue;

            // :299-303: lh 0x6E($s0) + lh 0x10($s2), squared >> 8.
            int s4 = unchecked((short)candCoord.Width + (short)tail.Size);
            int dirX = unchecked(tail.X - head.X);
            int dirY = unchecked(tail.Y - head.Y);
            int dirZ = unchecked(tail.Z - head.Z);
            s4 = unchecked((s4 * s4) >> 8);
            if (RetailAbs(dirX) >= lim || RetailAbs(dirY) >= lim || RetailAbs(dirZ) >= lim)
                continue;                                             // :305

            var dir = new[] { dirX, dirY, dirZ };
            MechMath.Normalize(dir);                                  // :306 func_8001A180
            int diffX = unchecked(candCoord.X - tail.X);
            int diffY = unchecked(candCoord.Y - tail.Y);
            int diffZ = unchecked(candCoord.Z - tail.Z);
            int dotTail = MechMath.Dot(diffX, diffY, diffZ, dir[0], dir[1], dir[2]); // :310
            (int X, int Y, int Z) impactPos;
            if (dotTail < 0)                                          // :311-312, neg: :360-388
            {
                int toHeadX = unchecked(candCoord.X - head.X);
                int toHeadY = unchecked(candCoord.Y - head.Y);
                int toHeadZ = unchecked(candCoord.Z - head.Z);
                if (MechMath.Dot(toHeadX, toHeadY, toHeadZ, dir[0], dir[1], dir[2]) <= 0)
                    continue;                                         // :364
                int px = unchecked(tail.X + MechMath.Fmul(dir[0], dotTail));
                int py = unchecked(tail.Y + MechMath.Fmul(dir[1], dotTail));
                int pz = unchecked(tail.Z + MechMath.Fmul(dir[2], dotTail));
                impactPos = (px, py, pz);
                diffX = unchecked(candCoord.X - px);
                diffY = unchecked(candCoord.Y - py);
                diffZ = unchecked(candCoord.Z - pz);
            }
            else
            {
                impactPos = (tail.X, tail.Y, tail.Z);                 // :313
            }

            if (MechMath.SumSquares3(diffX, diffY, diffZ) < s4)       // :314 func_80019FCC < s4
            {
                if (tgt.InsertSweepHitTarget(cand) == 0)              // :315 func_8005C2C8
                {
                    // :316-320: message 0x0E { tgt->unk08->unk14, tgt->unk1C, tgt->unk2B, tgt->unk08 }.
                    cand.HandleMessage(14, world, new DirectHit(
                        ownerSourceWord, unchecked((short)tgt.Damage), tgt.HitKind,
                        tgt.Owner ?? BeamAttacker));
                    // :321-356: spawn impact column unk1E with msg.unk49 = 5, msg.unk00 = tail->radius << 4.
                    SpawnBeamImpactAtPoint(impactPos, unchecked((short)tail.Size) << 4, tgt);
                }
            }
        }
    }

    /// <summary>
    /// Port of gSpawnBeamContactImpact (<c>func_8005C184</c>, <c>gSpawnBeamContactImpact.c:80-128</c>,
    /// <c>asm/us/main.s:88992-89080</c>): decrements <c>node-&gt;unk29</c>, returns early when
    /// <c>(s8)count &gt;= 0</c>, else spawns <c>node-&gt;unk1E</c> through <c>gSpawnTypeAtOwner</c>
    /// with <c>D_8009F374 = node-&gt;unk08</c> and kind 1 / 0x12 team-flag tagging, clears
    /// <c>D_8009F374</c>, and reloads <c>node-&gt;unk29 = 5</c>.
    /// </summary>
    internal bool SpawnBeamContactImpact((int X, int Y, int Z) pos, int arg1, BeamSweepNode node)
    {
        byte count = unchecked((byte)(node.ImpactCooldown - 1));
        node.ImpactCooldown = count;
        if (unchecked((sbyte)count) >= 0) return false;               // :89-93

        bool spawned = SpawnBeamImpactAtPoint(pos, arg1, node);
        node.ImpactCooldown = BeamSweepNode.ImpactCooldownReload;     // :127 always reloads 5
        return spawned;
    }

    /// <summary>
    /// Shared impact-spawn body of <c>gSpawnBeamContactImpact.c:95-126</c> and
    /// <c>gSweepBeamSegments.c:321-356</c>: prepares <c>msg.unk49 = 5</c>, <c>msg.unk00 = arg1</c>,
    /// <c>msg.vec = pos</c>, binds <c>D_8009F374</c>, calls
    /// <c>gSpawnTypeAtOwner(0, node-&gt;unk1E, &amp;msg, gGetEntitySpawnBank(node-&gt;unk08), 0)</c>,
    /// tags <c>res-&gt;flags</c> with <c>0x08</c>/<c>0x10</c> for kind 1 or 0x12, and clears
    /// <c>D_8009F374</c>.
    /// </summary>
    private bool SpawnBeamImpactAtPoint((int X, int Y, int Z) pos, int arg1, BeamSweepNode node)
    {
        LiveEntity? owner = node.Owner;
        PlayerUnit? linkedPlayer = owner is not null ? ResolveLinkedPlayer?.Invoke(owner) : null;
        int row = GetEntitySpawnBank(owner, linkedPlayer);
        // gCreateModelNode.c:230-233: msg.unk49 = 5 (bits 0 and 2) sets anchor scale = unk00 >> 4
        // when unk00 > 0, else 0x100.
        short anchorScale = arg1 > 0 ? unchecked((short)(arg1 >> 4)) : (short)0x100;
        uint sourceWord = owner is not null ? OwnerSourceWord(owner) : 0u;
        SetSpawnMotionContext?.Invoke(sourceWord, owner);             // D_8009F374 = node->unk08
        try
        {
            // The message block carries unk49 = 5 (gSpawnBeamContactImpact.c:95-126): no basis flag
            // and no 0x40 holder bit, so gCreateModelNode builds a source-less anchor with the
            // identity basis D_8009AA38, the impact point as its position and no holder
            // (gCreateModelNode.c:185-236) - the no-holder arm of gBuildNodePlacement applies.
            var outcome = CreateFromTable(node.ImpactColumn, pos, pos, owner: null, ownerBlock: null,
                anchorScale: anchorScale, row: row,
                placementAnchor: new PeriodicPlacementAnchor(Gte.Mat.Identity(0, 0, 0).W, pos.X, pos.Y, pos.Z));
            if (outcome != SpawnAtOwnerOutcome.Created || _created.Count == 0) return false;
            byte teamFlag = ComputeImpactTeamFlag(owner, linkedPlayer);
            var primary = _created[0];
            if (primary.Record.Kind == SpawnTableEntry.KindDomeMeshEffect)
                // gSpawnBeamContactImpact.c:101 / gSweepBeamSegments.c:325 call
                // gSpawnTypeAtOwner(0, ...), so gCreateModelNode.c:185-212 builds a source-less
                // anchor with +0x38 = 1; team bits come from res->flags tagging (:102-125 / :327-354).
                OnCellEventNode?.Invoke(node.ImpactColumn, pos.X, pos.Y, pos.Z, primary.NodeWidth,
                    teamFlag, null);
            EffectSpawns.Add(new WeaponEffectSpawn(node.ImpactColumn, primary.Record.Kind, row,
                arg1, BeamGeometry.ImpactEffectParam, pos.X, pos.Y, pos.Z, null, 0, false)
            {
                GlowActor = primary.GlowActor,
                TeamFlags = teamFlag,
            });
            return true;
        }
        finally
        {
            SetSpawnMotionContext?.Invoke(0, null);                   // D_8009F374 = 0
        }
    }

    /// <summary>
    /// Port of gGetEntitySpawnBank (<c>func_8003BF50</c>, <c>gGetEntitySpawnBank.c:41-69</c>):
    /// returns 1 for kind 1 or 0x12 directly, or when kinds 2/7/0x0F link to a kind-0x12 owner;
    /// 0 otherwise (including null).
    /// </summary>
    internal static int GetEntitySpawnBank(LiveEntity? entity, LiveEntity? linkedOwner = null)
    {
        if (entity is null) return 0;
        return entity.DispatchType switch
        {
            1 or 0x12 => 1,
            7 or 2 or 0x0F => linkedOwner is { DispatchType: 0x12 } ? 1 : 0,
            _ => 0,
        };
    }

    /// <summary>
    /// Port of the kind 1 / 0x12 team-flag tagging in <c>gSpawnBeamContactImpact.c:104-125</c> and
    /// <c>gSweepBeamSegments.c:329-354</c>: <c>unkC1 == 0</c> selects bit <c>0x08</c> (Player 1),
    /// non-zero selects bit <c>0x10</c> (Player 2).
    /// </summary>
    internal static byte ComputeImpactTeamFlag(LiveEntity? owner, PlayerUnit? linkedPlayer = null)
    {
        if (owner is null) return 0;
        if (owner.DispatchType == 1 && owner is PlayerUnit player)
            return player.SlotC1 == 0 ? (byte)0x08 : (byte)0x10;
        if (owner.DispatchType == 0x12 && linkedPlayer is not null)
            return linkedPlayer.SlotC1 == 0 ? (byte)0x08 : (byte)0x10;
        return 0;
    }

    private uint OwnerSourceWord(LiveEntity? owner) =>
        owner is PlayerUnit player ? unchecked((uint)player.RecordId) | 0x8000u : BeamSourceWord;

    private static ushort CandidateUnk14(LiveEntity candidate) =>
        candidate is PlayerUnit player
            ? unchecked((ushort)(player.RecordId | 0x8000))
            : unchecked((ushort)candidate.RecordId);

    private static int RetailAbs(int x) => unchecked(((x >> 31) + x) ^ (x >> 31));

    /// <summary>The runtime cell-flag writes of the attach paths: clear <paramref name="clear"/>, set <paramref name="set"/>.</summary>
    private void ClearCellFlags(byte column, ushort clear, ushort set, int row = PlayerSpawnBank)
    {
        if (SpawnFactory is not { } factory) return;
        factory.SetCellFlags(row, column,
            (ushort)((factory.GetCellFlags(row, column) & ~clear) | set));
    }

    private Shot SpawnKind15(MechBody body, ShotDefinition half, Model model,
        (int X, int Y, int Z) muzzle, CollisionCoord? target)
    {
        // gWeaponFireDispatch.c:248-253 routes actions 4/0x14 to gSpawnLobShot (func_8005E9E4),
        // which queues a kind-7 entity (handler D_80036E6C = func_80036E6C at gSpawnLobShot.c:69,
        // args.kind = 7 at :91);
        // actions 5/9 spawn kind-0xF entities (gWeaponFireDispatch.c:256-258 and :241-246 ->
        // gSpawnStaticProjectile / gSpawnJitterProjectile, handler D_80037708). Both lob
        // families solve the launch vector with gSolveLobVector(def + 0x12 << 4, out, pos,
        // target, def + 0x16 << 4) - gSpawnLobShot.c:97-98,:113 and gWeaponFireDispatch.c:242-243 -
        // and run the descent rate def + 0x16 << 4 (gSpawnLobShot.c:98 stamps sub.unk0C, which the
        // spawn queue lays at template + 0x34 - gSpawnQueuedEntity.c:58 hands the request's args
        // block to the handler as the template - read into unkAC at gInitLinkedProjectile.c:133 and
        // applied at gStepBurstProjectileMotion.c:136-138; the kind-0xF jitter spawner sets the
        // same word directly, gSpawnJitterProjectile.c:163 args.unk34). def + 0x18 is the kind-0xF
        // lifetime word only (gSpawnStaticProjectile.c:139 and gSpawnJitterProjectile.c:174-175 ->
        // args.unk40 -> gInitKind15Projectile.c:130 unkC4, counted down at
        // gStepProjectileMotion.c:267-268); the kind-7 spawner never reads it - gSpawnLobShot.c:92
        // stamps args.unk18 = 0x28 - and the shot stops on the map ray or past the 0x58000 leash
        // from the firer (gHandleProjectileMsg.c:158-160).
        bool lob = half.Action is 9 or 4 or 0x14;
        bool lobShot = half.Action is 4 or 0x14;
        var origin = new[] { muzzle.X, muzzle.Y, muzzle.Z };
        // gSpawnLobShot.c:110: pos->y += (*p)->unk34->unk14 << 4, applied in place before the
        // position is copied into the request (:111) and before the solver runs (:113). The dispatch
        // hands the spawner the record's first resource slot (config + 0x44,
        // gWeaponFireDispatch.c:250), *p is the object it points at - the shot's model, the same
        // word chain the renderer walks - and model + 0x34 is the frame table
        // (struct Model { ... struct ModelFrames *frames; }, gInitModelInstance.c:17-22) whose
        // +0x14 is frames[0].radius (gInitModelInstance.c:4-15), read as the instance radius with
        // `lh +0x14 << 4` by func_80013AF0 (gInitModelInstance.c:83). The lift is therefore the shot
        // model's frame-0 collision radius in world units, the same word
        // CollisionCoord.FromFrameBounds maps. Only this spawner lifts;
        // gSpawnJitterProjectile.c:177 copies the position unchanged.
        if (lobShot) origin[1] += LaunchLift(model);
        // The solver's speed is the load-scaled registry word, not the file word: gRegistryLoad.c:85-86
        // runs gScaleDefinitionSubrecordFields.c:33 (<c>(s16)def[0x12] / 300</c>) on both halves, so the
        // shipped 0x20 record carries 4096 in the file and 13 in the registry copy. gSolveLobVector
        // runs with 13 << 4 (gSpawnLobShot.c:113, gWeaponFireDispatch.c:242) and never reaches its
        // guarded zero divisor for this weapon. The lifetime below is scaled by the same load, so
        // actions 4/0x14 and 9 all solve with the registry word.
        int speedWord = half.SpeedWord;
        int[] velocity = lob ? LobMotion.Solve(speedWord << 4, origin,
            target is { } point ? new[] { point.X, point.Y, point.Z }
                : new[] { muzzle.X + body.AxisX, muzzle.Y + body.AxisY, muzzle.Z + body.AxisZ },
            half.ArcWord << 4) : new int[3];
        var direction = velocity.ToArray();
        if (!lob) direction[2] = 0x10000; // gInitKind15Projectile.c:150-156.
        else MechMath.Normalize(direction);

        // Kind-0xF only: def + 0x18 is the lifetime word, load-scaled to (x << 12) / 218
        // (gScaleDefinitionSubrecordFields.c:37, gSpawnStaticProjectile.c:139 / gSpawnJitterProjectile.c:174);
        // the kind-7 lob shot carries no lifetime and lives until impact or the 0x58000 leash.
        int lifetime = lobShot ? int.MaxValue : half.Lifetime;
        // Only the jitter spawner randomises the word, and it does so after the load scaling
        // (gSpawnJitterProjectile.c:174-175, args.unk40 = v + v * (rand & 0x1F) / 64).
        if (half.Action == 9) lifetime += lifetime * (int)(Random() & 0x1F) / 64;
        // The proximity radius +0xD2 of gStepProjectileMotion.c:168-207 is the spawner's args.unk4A
        // (gInitKind15Projectile.c:133 dest->unkD2 = p->unk4A). Only gSpawnStaticProjectile writes
        // it - args.unk4A = obj->unk04 at gSpawnStaticProjectile.c:142, i.e. def + 0x10 of the
        // firing half - while gSpawnJitterProjectile.c:173 writes zero (action 9 never detonates on
        // proximity) and the kind-7 lob spawner of actions 4/0x14 has no proximity stage at all
        // because its mover gStepBurstProjectileMotion.c:121-178 never tests a radius.
        int proximity = half.Action == 5 ? ReadHalfWord(half, 0x10) : 0;
        var shot = new Shot(half, model, origin[0], origin[1], origin[2], direction: direction, positionDivisor: 1)
        {
            LastOlderId = BeamHitWorld?.IdCounter,
        };
        // gInitKind15Projectile.c:146-155 builds +0x2C once at spawn for kind-0xF projectiles
        // (actions 5 and 9) and gStepProjectileMotion.c:215-217 only rebuilds it when control
        // bit 1 (spin) is set. Kind-7 lob shots (actions 4/0x14) rebuild +0x2C every frame in
        // gHandleProjectileMsg.c:146-157, so their LaunchBasis stays null.
        int[]? launchBasis = lobShot ? null : ShotMotion.FlightBasis(direction);
        _kind15.Add(shot, new Kind15Motion(velocity, lob ? half.ArcWord << 4 : 0x10000, lifetime,
            lobShot ? new[] { body.X, body.Y, body.Z } : null, proximity, launchBasis));
        Shots.Add(shot);
        return shot;
    }

    private short ReadHalfWord(ShotDefinition definition, int offset) =>
        BinaryPrimitives.ReadInt16LittleEndian(_file.Bytes.AsSpan(definition.RecordOffset + 4 + definition.Half * 0x20 + offset));

    /// <summary>
    /// The launch-height word of gSpawnLobShot.c:110: the projectile model's frame-0 collision
    /// radius in world units. <c>(*p)-&gt;unk34-&gt;unk14</c> is the model's frame table
    /// (<c>struct Model { ... struct ModelFrames *frames; }</c>, gInitModelInstance.c:17-22) and the
    /// s16 at +0x14 is <c>frames[0].radius</c> of <c>struct ModelFrame</c> (gInitModelInstance.c:4-15:
    /// header 0x10 plus <c>u16 unk00, s16 unk02, s16 radius</c>). That is exactly the word
    /// gInitModelInstance.c:83 shifts into the instance radius
    /// (<c>instance-&gt;radius = model-&gt;frames-&gt;frames[0].radius &lt;&lt; 4</c>, the same
    /// <c>lh +0x14 &lt;&lt; 4</c> of func_80013AF0), so the <c>&lt;&lt; 4</c> of
    /// gSpawnLobShot.c:110 lands in the same world units. The port keeps the frame records from
    /// frames + 8, which puts that word at <see cref="Model.FrameBounds"/>[0][6] - the same mapping
    /// <see cref="CollisionCoord.FromFrameBounds"/> uses for every instance radius
    /// (EntityLifecycle.cs:37-50, asm func_80013AF0 at 0x80013B08). A model without a 3DBB record
    /// carries no radius and lifts by zero, like the null-model branch of func_80013AF0.
    /// </summary>
    internal static int LaunchLift(Model model) =>
        model.FrameBounds is { Count: > 0 } bounds && bounds[0].Length >= 7 ? bounds[0][6] << 4 : 0;

    private sealed class Kind15Motion
    {
        internal readonly int[] Velocity;
        internal int Gravity;
        internal int Remaining;
        internal bool Stop;
        /// <summary>Launch-side home of a kind-7 lob shot for the 0x58000 leash, else null.</summary>
        internal readonly int[]? LeashHome;
        /// <summary>
        /// <c>+0xD2</c>: the proximity blast radius of gStepProjectileMotion.c:168-207, zero when the
        /// spawner wrote none. Cleared by the contact itself (:198).
        /// </summary>
        internal int Radius;
        /// <summary>
        /// Bit 0 of the control word <c>+0xD0</c>: set on landing (:234), cleared by a proximity
        /// contact (:203), and the gate of the whole motion block at :208.
        /// </summary>
        internal bool MotionDisabled;
        /// <summary>
        /// Bit 1 of the control word <c>+0xD0</c>: set by the contact write of :203 and the gate of the
        /// spin step of :215-217. The spawners write the word zero, so it starts clear.
        /// </summary>
        internal bool Spinning;
        /// <summary><c>+0xD1</c>: the spin angle <c>unkD1 += step</c> advances (:216) and the contact clears (:202).</summary>
        internal int Spin;
        /// <summary>
        /// The instance matrix <c>+0x2C</c> built once at spawn for kind-0xF shots (actions 5 and 9,
        /// gInitKind15Projectile.c:146-155); null for kind-7 lob shots (actions 4/0x14), which
        /// rebuild +0x2C from live direction every frame (gHandleProjectileMsg.c:146-157).
        /// </summary>
        internal readonly int[]? LaunchBasis;
        /// <summary>
        /// The instance matrix <c>+0x2C</c> once the spin pass of :215-217 has rebuilt it, else null.
        /// Until the first rebuild a kind-0xF entity keeps <see cref="LaunchBasis"/>.
        /// </summary>
        internal int[]? SpinBasis;

        internal Kind15Motion(int[] velocity, int gravity, int remaining, int[]? leashHome, int radius,
            int[]? launchBasis)
        {
            Velocity = velocity;
            Gravity = gravity;
            Remaining = remaining;
            LeashHome = leashHome;
            Radius = radius;
            LaunchBasis = launchBasis;
        }
    }

    internal bool IsKind15(Shot shot) => _kind15.ContainsKey(shot);

    /// <summary>
    /// The live velocity (<c>+0xA0..+0xA8</c>) of a kind-7 or kind-0xF shot, or null for a direct one.
    /// Their movers store its length over 300 at +0x84 (gStepBurstProjectileMotion.c:152,
    /// gStepProjectileMotion.c:264).
    /// </summary>
    internal (int X, int Y, int Z)? Kind15Velocity(Shot shot) =>
        _kind15.TryGetValue(shot, out var motion)
            ? (motion.Velocity[0], motion.Velocity[1], motion.Velocity[2]) : null;

    /// <summary>
    /// The spinning instance matrix <c>+0x2C</c> rebuilt by gStepProjectileMotion.c:215-217 once a
    /// proximity contact set control bit 1, or null while the shot is not spinning.
    /// </summary>
    internal int[]? ShotBasis(Shot shot) => _kind15.TryGetValue(shot, out var motion) ? motion.SpinBasis : null;

    /// <summary>
    /// The live <c>+0x2C</c> instance matrix of a kind-0xF projectile (actions 5 and 9): the spin
    /// matrix once spinning (gStepProjectileMotion.c:215-217), else the launch matrix retained from
    /// spawn (gInitKind15Projectile.c:146-155). Returns null for kind-7 (actions 4/0x14) and kind-2
    /// direct shots, which rebuild +0x2C from their live flight direction every frame.
    /// </summary>
    internal int[]? RetainedOrSpinBasis(Shot shot) =>
        _kind15.TryGetValue(shot, out var motion) ? motion.SpinBasis ?? motion.LaunchBasis : null;

    /// <summary>
    /// The kind-0xF lifetime countdown <c>+0xC4</c> of a live shot (gStepProjectileMotion.c:267-268):
    /// the spawner word args.unk40 - def + 0x18 of the firing half, load-scaled and, for action 9,
    /// randomised once at spawn.
    /// </summary>
    internal int Kind15Remaining(Shot shot) =>
        _kind15.TryGetValue(shot, out var motion) ? motion.Remaining : 0;

    internal void RetireKind15(Shot shot)
    {
        if (_kind15.TryGetValue(shot, out var motion)) motion.Stop = true;
    }

    /// <summary>
    /// gStepProjectileMotion.c:208-268 and gHandleProjectileMessage.c:62-98 for the kind-0xF
    /// halves (ground clamp/bounce :219-246, gravity with the zero clamp :242-245, swept ray
    /// :247-261 that snaps to the hit point :259, lifetime countdown :267-268; message-4 blast
    /// :89-93), and the kind-7 lob shot's mover gStepBurstProjectileMotion.c:121-178, which has
    /// <em>no</em> ground clamp and no descent clamp (gravity :136-138), steps <c>arg1 * 218</c>
    /// (:143) and stops on a ray that also tests floor tiles (:144, flag 1 where the kind-0xF
    /// ray :257 passes 0) without snapping to the hit point (:144-149 keeps the position).
    /// The kind-7 shot's blast is message 6 (gHandleProjectileMsg.c:185-187) running
    /// gUpdateLinkedDamageSource (func_80036AB4), which with a positive radius word calls
    /// gApplyRadialContactDamage(position, +0x1A, +0xB0, +0xC0) (gUpdateLinkedDamageSource.c:62-64)
    /// - +0x1A = def + 0x0C (gSpawnLobShot.c:93 args.unk1A -> gInitLinkedProjectile.c:132) and
    /// +0xB0 = def + 0x0E &lt;&lt; 4 (gSpawnLobShot.c:97 sub.unk10 at template + 0x38 ->
    /// gInitLinkedProjectile.c:134). Retail
    /// broadcasts message 6 to every active entity each frame (gBroadcastEntityMessage.c:41-54),
    /// so the blast runs on every frame of the flight, at the position the shot still holds from the
    /// previous step - the launch point included - and never at the position it is swept to; the port
    /// applies the same words and falloff on every one of those frames. The kind-7 shot also retires
    /// past the 0x58000 planar leash from the firer (gHandleProjectileMsg.c:158-160, func_8001A750).
    /// </summary>
    internal void AdvanceKind15(int delta)
    {
        if (delta <= 0 || _kind15.Count == 0) return;
        foreach (var (shot, motion) in _kind15.ToArray())
        {
            if (!Shots.Contains(shot))
            {
                _kind15.Remove(shot);
                continue;
            }

            var velocity = motion.Velocity;
            var old = new Vec3(shot.X, shot.Y, shot.Z);
            var position = shot.Position;
            // LeashHome is set exactly for the kind-7 lob shot, whose mover is
            // gStepBurstProjectileMotion.c; the kind-0xF halves run gStepProjectileMotion.c.
            bool lobShot = motion.LeashHome is not null;
            // gHandleProjectileMsg.c:185-187 sends every message 6 to gUpdateLinkedDamageSource,
            // which with a positive radius word (+0xB0 = def + 0x0E << 4) runs the radial blast at
            // the entity's *current* position and returns (gUpdateLinkedDamageSource.c:62-64).
            // Retail broadcasts message 6 once per frame (gRunSoloSessionFrame.c:180) before the
            // world tick that moves the entity (gRunSoloSessionFrame.c:183), so a kind-7 shot
            // blasts on every frame of its flight, starting on the frame after the spawn, at the
            // position it still holds from the previous step. gApplyRadialContactDamage
            // (func_800410BC) itself has no contact/landing gate: the walk is over the live object
            // list with the falloff radius only. There is no single blast at the retirement point.
            if (lobShot && shot.Definition.DamageWord > 0 && BeamHitWorld is { } blastWorld)
                RadialContactDamage.Apply(blastWorld, new[] { shot.X, shot.Y, shot.Z },
                    shot.Definition.ObjWord00, shot.Definition.DamageWord << 4, BeamSourceWord,
                    BeamAttacker);
            // gStepProjectileMotion.c:168-207: the proximity blast, once per frame before the motion
            // gate and only for a shot whose radius word +0xD2 is set.
            if (motion.Radius != 0) DetonateOnProximity(shot, motion);
            // :208 `if (!(self->unkD0 & 1))`: the landing branch (:234) and the retire marker are the
            // only writers of control bit 0 - the proximity contact of :203 clears it, so the motion,
            // the gravity and the ray keep running after a hit.
            if (!motion.MotionDisabled)
            {
                // :215-217: while control bit 1 is set the spin angle advances by the step and
                // gBuildRotationMatrix builds the instance matrix at +0x2C from it as a pure
                // x-rotation (the z == 0 / y == 0 branch of gBuildRotationMatrix.c:39-52, so
                // m[0] = m[8] = cos, m[6] = -m[2] = sin, m[4] = 0x10000, m[1] = m[3] = m[5] = m[7] = 0).
                if (motion.Spinning)
                {
                    motion.Spin += delta;
                    MechWalker.RotationMatrix(motion.Spin << 4, 0, 0, motion.SpinBasis ??= new int[9]);
                }
                if (!lobShot)
                {
                    int ground = BeamGroundMap is { } map
                        ? LevelGround.Height(map, old.X, old.Y, old.Z, out _) : int.MinValue;
                    if (ground >= old.Y)
                    {
                        position[1] = ground;
                        if (Math.Abs(velocity[0]) < 0x1800 && Math.Abs(velocity[1]) < 0x1800 &&
                            Math.Abs(velocity[2]) < 0x1800)
                        {
                            motion.Stop = true;
                            motion.MotionDisabled = true;   // :234 self->unkD0 |= 1
                        }
                        else
                        {
                            velocity[0] = velocity[0] * 7 / 8;
                            velocity[1] = -(velocity[1] * 5 / 8);
                            velocity[2] = velocity[2] * 7 / 8;
                        }
                    }
                    else
                    {
                        int bias = motion.Gravity * delta / 300;
                        velocity[1] = velocity[1] > 0 && velocity[1] < bias ? 0 : velocity[1] - bias;
                    }
                }
                else
                {
                    // gStepBurstProjectileMotion.c:136-138: unkA0.y = oldA4 - (unkAC * arg1) / 300,
                    // with no zero clamp (the clamp of gStepProjectileMotion.c:244 is kind-0xF only).
                    velocity[1] -= motion.Gravity * delta / 300;
                }

                if (!motion.Stop)
                {
                    var beforeStep = new Vec3(shot.X, shot.Y, shot.Z);
                    for (int i = 0; i < 3; i++)
                        position[i] += MechMath.Fmul(velocity[i], delta * 218);
                    // The kind-7 ray tests floor tiles (gStepBurstProjectileMotion.c:144 passes 1
                    // where gStepProjectileMotion.c:257 passes 0) and keeps the pre-step position on
                    // a hit (:144-149); only the kind-0xF hit snaps to the hit point (:259).
                    if (BeamGroundMap is { } groundMap &&
                        MechCollision.Ray(groundMap, beforeStep, new Vec3(shot.X, shot.Y, shot.Z),
                            floors: lobShot, callerS1: 0).Hit is { } hit)
                    {
                        if (!lobShot)
                        {
                            position[0] = hit.X;
                            position[1] = hit.Y;
                            position[2] = hit.Z;
                        }
                        else
                        {
                            // gStepBurstProjectileMotion.c:144-149: on a hit the position word is
                            // never written, so the lob shot keeps its pre-step position.
                            position[0] = beforeStep.X;
                            position[1] = beforeStep.Y;
                            position[2] = beforeStep.Z;
                        }
                        motion.Stop = true;
                    }
                    velocity.CopyTo(shot.Direction, 0);
                    MechMath.Normalize(shot.Direction);
                }
            }
            // gHandleProjectileMsg.c:158-160: retire the kind-7 shot once it is more than 0x58000
            // (planar, func_8001A750) from the firer's position at spawn.
            if (motion.LeashHome is { } home &&
                EnemyMath.ApproxDistanceXz(new[] { shot.X, shot.Y, shot.Z }, home) > 0x58000)
                motion.Stop = true;
            motion.Remaining -= delta;
            if (!motion.Stop && motion.Remaining > 0) continue;
            // The kind-0xF message-4 blast of gHandleProjectileMessage.c:89-90 runs once when the
            // shot retires. The kind-7 half has no message-4 blast: its blast is the message-6 one
            // already applied for this frame above, and retail sweeps the entity in the frame that
            // stops it, so the final blast lands on the pre-step position exactly once.
            if (!lobShot && BeamHitWorld is { } world)
                RadialContactDamage.Apply(world, position, shot.Definition.ObjWord00,
                    shot.Definition.DamageWord << 4, BeamSourceWord, BeamAttacker);
            Shots.Remove(shot);
            _kind15.Remove(shot);
        }
    }

    /// <summary>
    /// gStepProjectileMotion.c:168-207, the proximity blast of a projectile that carries a radius
    /// word. The entity list D_800A8F90 is walked in order and a candidate is skipped when its id
    /// +0x08 is not positive (:180), when its kind byte +0x16 is 0x0B (:181), when its team byte
    /// +0x18 equals the cached owner's (:182, 0xFF when there is no owner, :170-176) or when bit 0
    /// of its flag word +0x24 is set (:183). A delta axis above 0xFFFF rejects the candidate
    /// (:187-189), and the octagonal sum of the squared deltas - each shifted right by four,
    /// squared and shifted back by twelve - is compared with <c>(h * h) &gt;&gt; 12</c> plus
    /// <c>((r + 2h) * r) &gt;&gt; 12</c> for the candidate radius r = +0x6E (:190-195), i.e. the
    /// two radii combined.
    /// </summary>
    /// <remarks>
    /// The hit transition (:196-204) is kept whole: lifetime 0x12C, velocity (0, -0x8000, 0), the
    /// radius word cleared, gravity 0x8000, the spin angle cleared, control bit 0 <em>cleared</em> and
    /// bit 1 set (<c>unkD0 = (unkD0 &amp; 0xFE) | 2</c>, :203), then <c>gSpawnEntityPrimaryType(self)</c>.
    /// The shot is therefore not stopped by the contact: the motion block of :208 sees bit 0 clear and
    /// keeps falling under the 0x8000 gravity, spinning (:215-217) and living the 0x12C lifetime, until
    /// it retires on the ray (:257), the landing (:233) or the lifetime (:268) - and the blast is the
    /// ordinary message-4 one of that retirement, not a blast at the contact point.
    /// <para>
    /// Retail keeps sweeping after a hit: <c>s4</c> and <c>s5</c> are cached before the loop
    /// (:172-173), so the cleared radius word does not change the comparison and a later candidate of
    /// the same sweep can match too. The port keeps that sweep; each match repeats the writes above,
    /// which are idempotent.
    /// </para>
    /// <para>
    /// The contact closes with <c>gSpawnEntityPrimaryType(self)</c> (:204). That call is a no-op for
    /// this entity, so the port has no node to add for it: the +0x20 slot index of the shot is the
    /// spawner's <c>args.unk48</c>, i.e. <c>obj + 0x0E</c> (gSpawnStaticProjectile.c:137 with
    /// <c>obj = def + 0x0C</c>, gWeaponFireDispatch.c:256-259) copied to <c>+0x20</c> by
    /// gInitKind15Projectile.c:122 - <c>def + 0x1A</c>, the shipped <see cref="ShotDefinition.ObjWord0E"/>
    /// 0xA2 / 0xA7 of id 0x22 - but the same init stamps the +0x24 flag word
    /// <c>(flags | 0x840002) &amp; 0xFFFFDFFF</c> (gInitKind15Projectile.c:144), and bit 0x40000 of
    /// that word is the self-positioned guard of gGetSpawnDescColumn.c:59-61: the column of the
    /// D_800A0C70 slot is never resolved, so gSpawnEntityPrimaryType.c:54-59 does not reach
    /// gSpawnTypeAtOwner. No shipped or edited weapon record can clear the bit, because the init
    /// writes it unconditionally for every kind-0xF projectile.
    /// </para>
    /// </remarks>
    private void DetonateOnProximity(Shot shot, Kind15Motion motion)
    {
        if (BeamHitWorld is not { } world) return;
        int h = motion.Radius;
        int twice = h * 2;
        int scale = (h * h) >> 12;                                  // :173 s5
        int ownTeam = OwnerTeam;                                    // :170-176 s1
        var candidates = new List<LiveEntity>(world.Active.Count + ExtraHitTargets.Count);
        candidates.AddRange(world.Active);
        candidates.AddRange(ExtraHitTargets);
        foreach (var candidate in candidates)
        {
            if (candidate.RuntimeId <= 0 && !ExtraHitTargets.Contains(candidate)) continue;   // :180
            if (candidate.DispatchType == 0x0B) continue;                                     // :181
            if (EntityCommandDispatch.TeamOf(candidate) == ownTeam) continue;                 // :182
            if ((candidate.Flags & 1) != 0) continue;                                         // :183
            if (candidate.PairCoord is not { } c) continue;
            int dx = unchecked(c.X - shot.X), dy = unchecked(c.Y - shot.Y), dz = unchecked(c.Z - shot.Z);
            if (Math.Abs(dx) > 0xFFFF || Math.Abs(dy) > 0xFFFF || Math.Abs(dz) > 0xFFFF) continue;
            int sx = dx >> 4, sy = dy >> 4, sz = dz >> 4;
            int r = c.Radius;                                                                 // :193 +0x6E
            int dist = (sx * sx >> 12) + (sy * sy >> 12) + (sz * sz >> 12);                    // :190-194
            if (dist >= scale + ((r + twice) * r >> 12)) continue;                             // :195
            // :196-203: the whole contact record, not just the radius. The control word keeps the
            // shot alive: bit 0 clears and bit 1 sets, so the motion block of :208 still runs.
            motion.Remaining = 0x12C;
            motion.Velocity[0] = 0;
            motion.Velocity[1] = -0x8000;
            motion.Velocity[2] = 0;
            motion.Radius = 0;
            motion.Gravity = 0x8000;
            motion.Spin = 0;
            motion.MotionDisabled = false;
            motion.Spinning = true;         // (unkD0 & 0xFE) | 2
        }
    }

    /// <summary>
    /// gWeaponSlotUpdate:188-190 sends the slot types 0x0A, 0x0B, 0x0C and 0x0E to gBeamPartUpdate
    /// instead of gWeaponFireDispatch, so a slot id 0x00 (beam, 7500 rounds) fires through here.
    /// </summary>
    private static bool BeamType(ShotDefinition half) => half.Action is 0x0A or 0x0B or 0x0C or 0x0E;

    /// <summary>
    /// func_8006B23C for one pull of the trigger: the beam keeps a muzzle-to-far-end segment alive for
    /// <see cref="Beam.LifeFrames"/> frames. Returns 1 when a new beam started.
    /// </summary>
    private int FireBeam(MechBody body, IReadOnlyList<PlayerPart> parts, int slot, ShotDefinition half,
        WeaponRecord record, ref int counter)
    {
        var state = new CadenceState(Slots.Cycles[slot]) { Timer = Slots.Timers[slot] };
        if (!WeaponTrigger.TryFire(ref state, half.Cadence))
        {
            LastShot = $"slot {slot} {record.Name}: reloading";
            return 0;
        }

        MuzzleSide = counter & 1;
        _lastBody = body;
        _lastParts = parts;
        // gBeamPartUpdate.c:259-264: a 0x0B beam always transforms the first arm record
        // (b + 0x178, side 0); the other beam types pick by the s7 parity of the counter.
        int beamSide = half.Action == 0x0B ? 0 : MuzzleSide;
        var muzzle = Muzzle(body, parts, beamSide);
        LastMuzzle = muzzle;
        var direction = new[] { body.AxisX, body.AxisY, body.AxisZ };
        // func_8006B23C:340-342 uses the raw owner axis and the signed s16 definition word.
        int reach = half.ArcWord;
        var beam = LockedBeam(half, muzzle, beamSide)
            ?? new Beam(half, muzzle.X, muzzle.Y, muzzle.Z, direction, reach, beamSide);
        // gBeamPartUpdate.c:389-402 runs once per firing cycle - gWeaponSlotUpdate.c:178 returns
        // while the +0x78 reload timer is positive (gUpdatePlayerTargetLock.c:56-72 ticks it down) -
        // and its own trace of :346-350 pulls v38 back before :389 builds the strip, so the rings of
        // gBuildRibbonBeamStrip.c:354-356 come from the clipped far end. Their
        // 3 * (segments - 1) primary-Prng draws belong to this frame of the shared stream.
        if (half.Action == 0x0B)
        {
            if (BeamGroundMap is { } ground) beam.ClipToGround(ground);
            var s1 = RibbonParameters(half);
            var ribbon = s1 ?? RibbonParams.Default;
            beam.Rings = BeamGeometry.TessellateStrip(ribbon.Segments, ribbon.Arg9, ribbon.Arg10,
                (beam.X, beam.Y, beam.Z), beam.End, Random, out var velocities);
            beam.RingVelocities = velocities;
            // gCreateRibbonBeam.c:190-191 pushes each node onto the HEAD of gBeamNodeList
            // (D_8009F38C) and gDrawBeamNodeList.c:47-57 walks head-to-tail. The main ribbon
            // (gBeamPartUpdate.c:394-401) is pushed first, then gSpawnChainBeamArcs.c:187-212
            // pushes each accepted arc ahead of it in walk order, giving [arc_{n-1}, ..., arc_0,
            // mainRibbon]. Because flagsArg = 1 sets flags = 0x2001 (bits 0x02 and 0x08 clear,
            // gCreateRibbonBeam.c:125-133), gStepBeamNode.c:84-115,120-136 never refreshes stored
            // endpoints on ordinary target motion and gDrawBeamNode.c:158-231 draws them in place.
            var nodes = new List<BeamPrimitive> { BeamGeometry.Ribbon(beam, s1) };
            // gBeamPartUpdate.c:403-404: gSpawnChainBeamArcs (func_8006A524) runs in the same call
            // that just built the strip, for the second half only, and with 0 as its source when the
            // trace of :346-350 hit the map - a map hit or no lock therefore draws nothing, since
            // func_8006A524 returns before its index draw. Its index draw and the strip
            // tessellation of every arc are part of this frame of the shared stream, and each arc is
            // a pair of nodes of the firing cycle: the port stores the created nodes once at the shot
            // and re-emits them for the rest of the beam's life, stepping them on the list pass
            // (<see cref="AdvanceBeams(bool)"/>) exactly as gTickBeamNodeList steps D_8009F38C.
            if (half.Half == 1 && !beam.ClippedToGround && beam.LockedTarget is { Coord: { } from })
            {
                var candidates = FindArcTargets(beam, beam.LockedTarget, from);
                var points = new List<(int X, int Y, int Z)>(candidates.Count);
                foreach (var candidate in candidates)
                {
                    var c = candidate.Coord!.Value;
                    points.Add((c.X, c.Y, c.Z));
                }
                var arcs = BeamGeometry.Arcs(s1, (from.X, from.Y, from.Z), points, Random,
                    index => DeliverArcHit(candidates[index], half));
                beam.ChainArcs = arcs;
                for (int i = 0; i < arcs.Count; i++)
                    nodes.Insert(0, arcs[i]);
            }
            _beamRibbonNodes[beam] = nodes;
            // The beam now lives until its stored nodes drain and retire on the list pass
            // (gStepBeamNode.c:139-142, gTickBeamNodeList.c:58-63), not for the fixed
            // Beam.LifeFrames tail.
            beam.NodeListLifetime = true;
        }
        else if (half.Action == 0x0C)
        {
            // gBeamPartUpdate.c:409-416: the 0x0C arm calls gSpawnTracerBeam once in the shot's own
            // gBeamPartUpdate call (gWeaponSlotUpdate.c:178 reaches it once per firing cycle while
            // the +0x78 reload timer is positive) with one func_80019668 draw for the flags word.
            // Its trace of :346-350 already clipped v38, so the tracer uses the clipped far end.
            if (BeamGroundMap is { } ground) beam.ClipToGround(ground);
            _beamTracers[beam] = BeamGeometry.Tracer(beam, Random());
        }
        else if (half.Action == 0x0A)
        {
            // gBeamPartUpdate.c:407-408: the type-0x0A branch stores the firing side s7 at the
            // control +0x2FC word; the player draw handler reads it the same frame
            // (gDrawGlowDiscEffect.c:316 -> func_800596C4) and emits the beam segment.
            BeamControlPart = beamSide;
        }
        Beams.Add(beam);

        Slots.Cycles[slot] = state.Cycle;
        Slots.Timers[slot] = state.Timer;
        Slots.SpendAmmo(slot, counter, record);

        LastShot = $"slot {slot} {record.Name}, {beam.Name} from side {MuzzleSide} at " +
                   $"{muzzle.X},{muzzle.Y},{muzzle.Z}, reach {reach}, ammo {counter - 1}";
        return 1;
    }

    /// <summary>
    /// gBeamPartUpdate.c:250-257 plus the fixed set of :398-401: the ribbon words of a 0x0B shot,
    /// the s1 record of row 1 when the definition names a kind-0x58 record, the shipped constants
    /// otherwise. Null for every other action.
    /// </summary>
    internal RibbonParams? RibbonParameters(ShotDefinition def)
    {
        if (def.Action != 0x0B) return null;
        return def.SecondaryColumn != 0
            ? RibbonParams.FromSpawnRecord(_spawnRow1.GetValueOrDefault((byte)def.SecondaryColumn))
            : null;
    }

    /// <summary>
    /// The c != 0 branch of func_8006B23C:270-337: with a locked target the far end <c>v38</c> is
    /// derived from the target's centre <c>c-&gt;vec</c> (+0x5C) instead of the owner axis. A 0x0C
    /// beam ends exactly on the centre (:282-285, fp stays 0). Otherwise the radius
    /// <c>s0 = s3-&gt;unk0E</c>, or <c>(s16)c-&gt;unk6E &gt;&gt; 1</c> when that word is zero (:286-290),
    /// scales a random unit offset built from two func_80019668 angles (:294-317), and the sign of
    /// <c>gVectorDot(v58 - c-&gt;vec, offset)</c> puts it on the muzzle's side of the centre (:318-335).
    /// A 0x0B beam with an s1 record takes the s1 branch instead (:271-281): with
    /// <c>s1-&gt;unk1E &lt; 4</c> the far end is part <c>(s8)unk1E</c> of the lock's instance and fp stays
    /// clear (<c>goto after_movement</c>, :273-275); otherwise the scatter radius is
    /// <c>s1-&gt;unk34 &lt;&lt; 4</c>, or <c>c-&gt;unk68 &gt;&gt; 1</c> when that word is negative (:276-281). Returns
    /// null without a lock.
    /// </summary>
    private Beam? LockedBeam(ShotDefinition half, (int X, int Y, int Z) muzzle, int armSide)
    {
        if (LockedEntity?.Invoke() is not { } c || LockedTarget?.Invoke() is not { } centre) return null;
        int s0;
        if (half.Action == 0x0B && half.SecondaryColumn != 0
            && RibbonParams.FromSpawnRecord(_spawnRow1.GetValueOrDefault((byte)half.SecondaryColumn)) is { } s1)
        {
            int ang = s1.AimPart;
            if (ang < 4)
            {
                // gBeamPartUpdate.c:273-275: v38 = gTransformPartVertex(c + 0x28, (s8)ang) with no
                // random offset and fp still 0. Stand-in when the scene supplies no part transform
                // for this lock: the +0x5C centre, which is NOT the retail far end.
                var vertex = LockedPartVertex?.Invoke(c, ang) ?? (centre.X, centre.Y, centre.Z);
                return new Beam(half, muzzle.X, muzzle.Y, muzzle.Z, vertex, armSide, c, scattered: false);
            }
            // :276-281: the s1 radius word, not s3->unk0E / c->unk6E.
            s0 = s1.RadiusWord < 0 ? centre.Radius >> 1 : s1.RadiusWord << 4;
        }
        else if (half.Action == 0x0C)
        {
            return new Beam(half, muzzle.X, muzzle.Y, muzzle.Z, (centre.X, centre.Y, centre.Z), armSide, c,
                scattered: false);
        }
        else
        {
            s0 = half.DamageWord != 0 ? half.DamageWord : (short)centre.Width >> 1;
        }

        var (sin1, cos1) = RetailAngles.SinCos((int)(Random() & 0xFFF));
        var (sin2, cos2) = RetailAngles.SinCos((int)(Random() & 0xFFF));
        int ma = sin1 >> 2, mb = cos2 >> 2;
        int p1 = unchecked(mb * ma) >> 12;
        int p2 = unchecked(mb * (cos1 >> 2)) >> 12;
        // MUL16: the 64-bit product shifted right by 16, low 32 bits kept.
        int ox = unchecked((int)(((long)p1 * s0) >> 16));
        int oy = unchecked((int)(((long)p2 * s0) >> 16));
        int oz = unchecked((int)(((long)sin2 * s0) >> 16));
        int dot = MechMath.Dot(unchecked(muzzle.X - centre.X), unchecked(muzzle.Y - centre.Y),
            unchecked(muzzle.Z - centre.Z), ox, oy, oz);
        var end = dot < 0
            ? (unchecked(centre.X - ox), unchecked(centre.Y - oy), unchecked(centre.Z - oz))
            : (unchecked(centre.X + ox), unchecked(centre.Y + oy), unchecked(centre.Z + oz));
        return new Beam(half, muzzle.X, muzzle.Y, muzzle.Z, end, armSide, c, scattered: true);
    }

    /// <summary>
    /// func_8006ACB0:170-176: the flight vector without a target, normalize(owner->axis). The axis is
    /// the walker's horizontal facing direction (sin, 0, cos) in 16.16 (func_800549F0:462-464), so the
    /// shot is exactly horizontal and both muzzles fire parallel.
    /// </summary>
    private static int[] Facing(MechBody body)
    {
        var axis = new[] { body.AxisX, 0, body.AxisZ };
        MechMath.Normalize(axis);
        return axis;
    }

    /// <summary>
    /// gWeaponFireDispatch.c:198-205, the action-2 aim: <c>gSolveLeadDirection(&amp;posA, &amp;vec,
    /// *(s16*)(def + 0x12), *(s16*)(def + 0x16) &lt;&lt; 4, &amp;posB, lock + 0x78,
    /// *(s32*)(lock + 0x84))</c>. The marched start is the lock's own <c>+0x5C</c> (<c>posB</c>), the
    /// march runs along the lock's <c>+0x78</c> direction by its <c>+0x84</c> scale, and the solver
    /// resolves the residual back to the muzzle (<c>posA</c> = <paramref name="muzzle"/>).
    /// The step is def + 0x12 of the registry copy, i.e. already divided by 300 by the load rule of
    /// gScaleDefinitionSubrecordFields.c:33 (gRegistryLoad.c:85-86).
    /// </summary>
    /// <remarks>
    /// <see cref="LeadDirectionSolver.Solve"/> is the same function with the same rounding, so the
    /// action-2 aim is the dispatch's call shape of it, not a copy: the enemy path already reaches it
    /// with its own step shift (func_8005F6E8, <see cref="EnemyWeaponFire"/>).
    /// </remarks>
    private int[] SolveLeadDirection(CollisionCoord lockPoint, (int X, int Y, int Z) muzzle,
        ShotDefinition half)
    {
        var (dx, dy, dz, scale) = TargetMotion(LockedEntity?.Invoke());
        var direction = new int[3];
        LeadDirectionSolver.Solve(
            target: new[] { muzzle.X, muzzle.Y, muzzle.Z },
            output: direction,
            step: half.SpeedWord,                 // def + 0x12 of the registry copy, not shifted
            maxDistance: half.ArcWord << 4,       // def + 0x16 << 4
            start: new[] { lockPoint.X, lockPoint.Y, lockPoint.Z },
            direction: new[] { dx, dy, dz },
            scale: scale);
        return direction;
    }

    /// <summary>
    /// The <c>+0x78</c> direction triple and the <c>+0x84</c> scale word of a locked block: the pair
    /// gWeaponFireDispatch.c:198-205 reads for the action-2 march.
    /// <list type="bullet">
    /// <item>A rail mover publishes both words live: gStepPathMover.c:183 writes the current speed to
    /// <c>op + 0x84</c> and :248 the heading to <c>op + 0x78</c>.</item>
    /// <item>A hover unit writes the speed word once at spawn, <c>obj-&gt;unk84 = obj-&gt;unkF4 &gt;&gt; 8</c>
    /// after <c>obj-&gt;unkF4 = (src-&gt;unk46 &lt;&lt; 12) / 300</c> (gInitHoverEnemy.c:232-233), and
    /// gUpdateHoverEnemy.c:346-356 keeps the <c>+0x78</c> accumulator normalised, so the pair is
    /// <see cref="HoverEnemy.Dir"/> and the stored <see cref="HoverEnemy.F84"/>. Only <c>+0xF4</c> is
    /// written again after the spawn - by the difficulty rescale of func_800331CC
    /// (800331CC.c:167-176) and by the rearm and approach restores (gRearmDroneWander.c:132,
    /// gResetDroneApproach.c:73) - so <c>+0x84</c> keeps the spawn word: a locked Sky Captain
    /// answers that stale scale, not its live <c>F4 &gt;&gt; 8</c>, exactly like the C block.</item>
    /// <item>Player locomotion writes the normalized direction and speed every update
    /// (gTickOnFootPhysics.c:910-914, gTickHoverPhysics.c:496-501).</item>
    /// </list>
    /// Other unmodelled blocks answer zeros like an unwritten retail block (gInitEntityBase.c:164 stores
    /// <c>+0x84 = 0</c>): the solver's step is then zero and its result is the plain
    /// <c>normalize(posB - posA)</c> of the lock line.
    /// </summary>
    private static (int X, int Y, int Z, int Scale) TargetMotion(LiveEntity? target) => target switch
    {
        SpawnedCsacUnit { RailMover: { IsInitialized: true } rail } =>
            (rail.Dir[0], rail.Dir[1], rail.Dir[2], rail.CurrentSpeed),
        SpawnedCsacUnit { HoverMover: { } hover } =>
            (hover.Dir[0], hover.Dir[1], hover.Dir[2], hover.F84),
        SkyCaptainTarget { DroneBody: { } captain } =>
            (captain.Dir[0], captain.Dir[1], captain.Dir[2], captain.F84),
        PlayerUnit { MotionBody: { } body } =>
            (body.VelocityX, body.VelocityY, body.VelocityZ, body.Speed),
        _ => (0, 0, 0, 0),
    };

    /// <summary>
    /// func_8006ACB0:133: vertex 0 of the 76-byte arm record at state + 0x178 + side * 76, through
    /// func_80017668, which returns a world position. The two records are the fifth and third
    /// hierarchy entries (func_80052D7C:57-60), i.e. <c>parts[2]</c> and <c>parts[3]</c> of
    /// <see cref="PlayerAssembly"/>. They are composed with the walker's heading, exactly like the
    /// level draws the mech, so the muzzle is where the arm model actually sits.
    /// </summary>
    private Gte.Mat ArmMatrix(MechBody body, IReadOnlyList<PlayerPart> parts, int side)
    {
        int index = 2 + side;
        if (parts.Count <= index) return Gte.Mat.Identity(0, 0, 0);
        var part = parts[index];
        if (WorldAlignedPose) return part.Matrix;
        var (sin, cos) = MechMath.SinCos(body.Angle);
        var heading = new Gte.Mat(new[] { cos, 0, -sin, 0, 0x10000, 0, sin, 0, cos }, 0, 0, 0);
        return ScriptRender.Compose(part.Matrix, heading);
    }

    private (int X, int Y, int Z) Muzzle(MechBody body, IReadOnlyList<PlayerPart> parts, int side)
    {
        int index = 2 + side;
        if (parts.Count <= index) return (body.X, body.Y, body.Z);
        var part = parts[index];
        // The caller hands over the pose of this frame, arms already displaced by the recoil
        // (LevelScene.ApplyRecoil = func_80057E40:202-215, which runs before gWeaponSlotInput), so the
        // muzzle sits where the drawn arm is.
        var local = PlayerAssembly.Point(part.Model, part.Frame, 0, ArmMatrix(body, parts, side));
        // Point already returns engine translation units (func_80017668 applies the <<4 of
        // func_80010234), and the world frame is those units plus the walker position - no second
        // scaling: multiplying again put the muzzle 32k units beside the mech.
        return (body.X + local.X, body.Y + local.Y, body.Z + local.Z);
    }

    /// <summary>
    /// Todo 313: func_800596C4 gEmitObjectBeamSegment, called from the player draw path like
    /// gDrawGlowDiscEffect.c:316. Reads the control +0x2FC word (<see cref="BeamControlPart"/>)
    /// and returns null when negative; otherwise transforms vertex 0 of the arm instance
    /// state + 0x178 + side * 76 (<see cref="Muzzle"/>), offsets the end point by the instance's
    /// +0x1C/+0x20/+0x24 words written as <c>(w &lt;&lt; 4) &gt;&gt; 8</c> per axis, and picks
    /// D_8009AF94[func_80019668() % 3] for the descriptor's +0x10 word.
    /// </summary>
    /// <remarks>
    /// The instance +0x1C/+0x20/+0x24 words are the third column of its rotation matrix:
    /// func_80010750 loads the coord block column-major (block word [3c+r] = M[r][c], confirmed
    /// against the retail asm of func_80010750 and func_80017668), which is the port's
    /// <see cref="Gte.Mat.W"/> layout, so the words are W[6], W[7], W[8] - the arm instance's own
    /// Z axis, the direction the laser segment extends along.
    /// </remarks>
    internal BeamSegment? EmitBeamSegment()
    {
        int side = BeamControlPart;
        if (side < 0 || _lastBody is not { } body || _lastParts is not { } parts)
            return null;
        var arm = ArmMatrix(body, parts, side);
        var from = Muzzle(body, parts, side);
        var to = (unchecked(from.X + ((arm.W[6] << 4) >> 8)),
            unchecked(from.Y + ((arm.W[7] << 4) >> 8)),
            unchecked(from.Z + ((arm.W[8] << 4) >> 8)));
        // gEmitObjectBeamSegment.c:86 draws from func_80019668 (the shared primary stream) during
        // rendering; like retail, this assumes a 1:1 render-to-simulation frame cadence.
        uint color = BeamGeometry.BeamSparkColorTable[(int)(Random() % 3u)];
        return new BeamSegment(side, from, to, color);
    }

    /// <summary>
    /// Advances every live projectile by <paramref name="frames"/> 60 Hz frames of slowed retail time
    /// (<see cref="RetailClock.TicksPerFrame"/> / <see cref="ShotSlowMotion"/> ticks each) and drops
    /// the expired ones.
    /// </summary>
    /// <param name="frames">60 Hz frames to advance.</param>
    public void AdvanceShots(int frames)
    {
        double ticksPerFrame = RetailClock.TicksPerFrame / _shotSlowMotion;
        for (int f = 0; f < frames; f++)
            foreach (var shot in Shots)
                if (!IsKind15(shot)) shot.AdvanceRetailTime(ticksPerFrame);
        Shots.RemoveAll(s => !IsKind15(s) && s.Expired);
    }

    /// <summary>
    /// The mission height field the beam trace clips against. When set, <see cref="AdvanceBeams"/>
    /// re-runs <see cref="Beam.ClipToGround"/> for every live beam each frame before the hit delivery,
    /// like the per-frame <c>gTraceMapRay</c> at func_8006B23C:346. Null leaves the beams unclipped
    /// (wireframe previews and tests that drive the clip by hand).
    /// </summary>
    public LevelMap? BeamGroundMap { get; set; }

    /// <summary>
    /// One frame of the beam path (gBeamPartUpdate, func_8006B23C): re-traces the segment against the
    /// level floor, delivers the direct hits of this frame, runs the gTickBeamNodeList pass over the
    /// stored 0x0B shot nodes (fade, interior drift, auto-retire) and ages the beams by one frame.
    /// The actions without beam-list nodes keep the fixed <see cref="Beam.LifeFrames"/> tail; a 0x0B
    /// beam lives until its nodes drain and retire. The scene owns both wirings - the map through
    /// <see cref="BeamGroundMap"/>, the entity world through <see cref="BeamHitWorld"/>.
    /// </summary>
    /// <summary>
    /// One gTickBeamNodeList pass (gRunSoloSessionFrame.c:183 / gRunSessionFrame.c:231 -&gt;
    /// gRunEntityWorldTick.c:103 -&gt; gRunSceneListPasses.c:43 -&gt; gTickBeamNodeList.c:58-73 -&gt;
    /// gStepBeamNode.c:118-142) over D_8009F38C (dome lobe arcs, armed-lobe sprites, and stored
    /// 0x0B weapon ribbon/chain-arc nodes) with <paramref name="step"/> equal to gFrameDelta.
    /// Unlinks 0x1000 retiring nodes, steps 0x800 active nodes by dt, activates newly created nodes,
    /// and places live nodes ahead of tracer bands in <see cref="BeamPrimitives"/>
    /// (gRunViewScenePasses.c:86-87).
    /// </summary>
    internal void StepBeamListNodes(int step)
    {
        if (step <= 0) return;
        BeamPrimitives.RemoveAll(p => p is RibbonBeam or ChainArcBeam);
        AppendDomeArcs(step);
        for (int i = 0; i < Beams.Count; i++)
        {
            var beam = Beams[i];
            if (!beam.NodeListLifetime || !_beamRibbonNodes.TryGetValue(beam, out var nodes))
                continue;
            for (int j = nodes.Count - 1; j >= 0; j--)
            {
                if (!TickBeamListNode(nodes[j], step))
                    nodes.RemoveAt(j);
            }
            if (nodes.Count == 0)
            {
                // The last node of the shot was unlinked this pass: the beam's visual life is
                // over (gTickBeamNodeList.c:58-63 freed it before the draw of this frame).
                beam.Retire();
                _beamRibbonNodes.Remove(beam);
                continue;
            }
            // gCreateRibbonBeam.c:190-191 prepends each node onto D_8009F38C head-first and
            // gDrawBeamNodeList.c:47-57 walks head-to-tail ahead of gDrawTracerList.
            BeamPrimitives.InsertRange(0, nodes);
        }
        Beams.RemoveAll(b => b.Expired && b.NodeListLifetime);
    }

    /// <summary>
    /// gTickBeamNodeList.c:58-73 for one D_8009F38C node: returns false when flags &amp; 0x1000
    /// (Retiring) requires unlinking before drawing; otherwise steps active (0x800) nodes by
    /// <paramref name="step"/> (gFrameDelta) or sets 0x800 on a newly created node.
    /// </summary>
    private static bool TickBeamListNode(BeamPrimitive node, int step)
    {
        switch (node)
        {
            case RibbonBeam ribbon:
                if (ribbon.Retiring) return false;
                if (ribbon.Activated) StepBeamListNode(ribbon, step);
                else ribbon.Activated = true;
                return true;
            case ChainArcBeam arc:
                if (arc.Retiring) return false;
                if (arc.Activated) StepBeamListNode(arc, step);
                else arc.Activated = true;
                return true;
            default:
                return true;
        }
    }

    public void AdvanceBeams() => AdvanceBeams(stepEmitters: true, stepListPasses: true, step: RetailClock.TicksPerFrame);

    internal void AdvanceBeams(bool stepEmitters, bool stepListPasses = false, int step = RetailClock.TicksPerFrame)
    {
        // One gWeaponSlotUpdate call at an eligible firing tick creates one beam and delivers
        // damage once (gWeaponSlotUpdate.c:173-192, gBeamPartUpdate.c:352-385). The scene advances
        // queued beams before polling the next trigger. Older segments are only a visual tail.
        if (stepListPasses)
        {
            BeamPrimitives.Clear();
            // Without a scene frame this call is the frame: gStepGameplayFrameTime comes first.
            MapLightGrid?.StepFrameTime(step);
            // The dome lobe arcs and 0x0B shot strips are nodes of D_8009F38C
            // (gTickBeamNodeList.c:58-73); standalone callers run the list pass here.
            StepBeamListNodes(step);
        }
        else
        {
            // Scene world ticks run StepBeamListNodes once per frame with gFrameDelta; preserve
            // the ribbon/arc nodes it emitted and rebuild only the tracer entries here.
            BeamPrimitives.RemoveAll(p => p is TracerBeam);
        }
        foreach (var beam in Beams)
        {
            beam.HitEntityThisFrame = false;
            beam.LastHitEntity = null;
        }
        if (BeamGroundMap is { } map)
            foreach (var beam in Beams)
                beam.ClipToGround(map);
        if (BeamHitWorld is { } world) DeliverBeamHits(world);
        foreach (var beam in Beams)
        {
            if (beam.Expired) continue;
            UpdateBeamFrame(beam);
        }
        foreach (var beam in Beams) beam.Advance();
        AgeEffectSpawns();
        if (stepListPasses)
            UpdateMapLights(step);
        if (stepEmitters)
        {
            AdvanceRibbonEmitters(step, BeamGroundMap);
            SyncPeriodicEmitters(step, advanceStandalone: true, BeamGroundMap);
            SyncGlowActors(step, advanceStandalone: true);
        }
        foreach (var expired in Beams.Where(b => b.Expired))
        {
            _beamRibbonNodes.Remove(expired);
            _beamTracers.Remove(expired);
        }
        Beams.RemoveAll(b => b.Expired);
        // Standalone driver (no scene world tick): this call is one tick, so its end is the
        // D_8009F314 drain - nodes spawned during the call are first integrated on the next one
        // (gRunEntityWorldTick.c:103 vs :109-112).
        if (stepListPasses)
            AdmitPendingLightNodes();
    }

    /// <summary>
    /// One gStepBeamNode step (func_80071B40, gStepBeamNode.c:117-145) of a stored 0x0B shot node
    /// with the frame delta as <c>dt</c>: the per-channel drain deltas of :118-120, the entry timer
    /// drain of gStepBeamEntryTimers.c:69-117, the interior-vertex integration of :130-136 and the
    /// 0x1000 retire raise of :139-142. The node's flags are 0x2001 (flagsArg = 1,
    /// gCreateRibbonBeam.c:125-133), so the 0x4000 skip, the repeat timer (:121-127) and the blink
    /// gate never run and flags bit 0 always enables the retire raise.
    /// </summary>
    private static void StepBeamListNode(BeamPrimitive node, int step)
    {
        RibbonParams p;
        IReadOnlyList<(int X, int Y, int Z)> rings;
        (short X, short Y, short Z)[]? velocities;
        (byte R, byte G, byte B) colour;
        switch (node)
        {
            case RibbonBeam ribbon:
                p = ribbon.Params; rings = ribbon.Rings; velocities = ribbon.Velocities;
                colour = ribbon.EntryColour;
                break;
            case ChainArcBeam arc:
                p = arc.Params; rings = arc.Rings; velocities = arc.Velocities;
                colour = arc.EntryColour;
                break;
            default:
                throw new InvalidOperationException("unexpected beam list node");
        }
        // gStepBeamNode.c:118-120: x/y/z are the node's gradient steps (+0x1E/+0x20/+0x22, stored
        // s16 by gCreateRibbonBeam.c:142-152 and read back as u16 here) times the frame delta,
        // shifted down by 8.
        int dr = ((p.GradientStep(p.R) & 0xFFFF) * step) >> 8;
        int dg = ((p.GradientStep(p.G) & 0xFFFF) * step) >> 8;
        int db = ((p.GradientStep(p.B) & 0xFFFF) * step) >> 8;
        // gStepBeamEntryTimers.c:69-92: each entry colour byte drains by its own channel's delta,
        // clamped at 0 (a byte below its delta reads 0 instead of wrapping).
        int r = colour.R, g = colour.G, b = colour.B;
        if (r != 0) r = r < dr ? 0 : r - dr;
        if (g != 0) g = g < dg ? 0 : g - dg;
        if (b != 0) b = b < db ? 0 : b - db;
        colour = ((byte)r, (byte)g, (byte)b);
        // gStepBeamEntryTimers.c:100-117: a channel still reports activity only while its delta is
        // non-zero and its drained byte is non-zero.
        bool running = (dr != 0 && r != 0) || (dg != 0 && g != 0) || (db != 0 && b != 0);
        // gStepBeamNode.c:130-136: while the node is active (field14 = arg10 non-zero, which is
        // exactly when the s16 side buffer exists) the interior vertices j = 1..count-1 integrate
        // their velocities by (vel * dt) >> 3; the two end vertices never move.
        if (velocities is not null && rings is (int X, int Y, int Z)[] points)
        {
            unchecked
            {
                for (int j = 1; j < points.Length - 1; j++)
                {
                    points[j] = (points[j].X + ((velocities[j].X * step) >> 3),
                        points[j].Y + ((velocities[j].Y * step) >> 3),
                        points[j].Z + ((velocities[j].Z * step) >> 3));
                }
            }
        }
        // gStepBeamNode.c:139-142: with no entry still reporting activity and flags bit 0 set, the
        // node raises 0x1000; gTickBeamNodeList.c:58-63 unlinks it on the next pass. The node is
        // still drawn on this pass, with the colour the drain left.
        bool retiring = !running;
        switch (node)
        {
            case RibbonBeam ribbon:
                ribbon.EntryColour = colour;
                ribbon.Retiring = retiring;
                break;
            case ChainArcBeam arc:
                arc.EntryColour = colour;
                arc.Retiring = retiring;
                break;
        }
    }

    /// <summary>
    /// One frame of one beam's gBeamPartUpdate tail (func_8006B23C:389-437): the per-type geometry
    /// of :389-422 into <see cref="BeamPrimitives"/>, then the impact effect (:424-429) and the
    /// muzzle effect (:431-437) as gSpawnTypeAtOwner spawns at row 1, and for 0x0E the near-player
    /// arm attachment (:418-421). fp is the trace-hit flag of :346-350 plus the port's stand-in for
    /// a locked target (<see cref="Beam.HitEntityThisFrame"/>).
    /// </summary>
    private void UpdateBeamFrame(Beam beam)
    {
        var def = beam.Definition;
        int action = def.Action;
        // gBeamPartUpdate.c:252-257: a 0x0B beam resolves def + 0x1B as the s1 record of row 1,
        // accepted only when its kind byte is 0x58.
        RibbonParams? s1 = RibbonParameters(def);

        if (action == 0x0B)
        {
            // Stored 0x0B nodes live on D_8009F38C and are emitted in head-first LIFO order by
            // StepBeamListNodes; only a synthetic beam added without FireBeam takes the fallback.
            if (!beam.NodeListLifetime && !_beamRibbonNodes.ContainsKey(beam))
            {
                BeamPrimitives.Insert(0, BeamGeometry.Ribbon(beam, s1));
                if (beam.ChainArcs is { Count: > 0 } arcs)
                    for (int i = 0; i < arcs.Count; i++)
                        BeamPrimitives.Insert(0, arcs[i]);
            }
        }
        else if (action == 0x0C)
        {
            // The gSpawnTracerBeam node was created once by the shot's gBeamPartUpdate call
            // (gBeamPartUpdate.c:411-415) and handed to the tracer pool D_800A3538
            // (gSpawnTracerBeam.c:46-51); its func_80019668 flags draw belongs to that call only,
            // so the per-frame path re-emits the stored primitive without drawing again.
            if (_beamTracers.TryGetValue(beam, out var tracer))
                BeamPrimitives.Add(tracer);
        }
        // 0x0A stores s7 at the control +0x2FC word in the shot's own gBeamPartUpdate call
        // (gBeamPartUpdate.c:407-408, ported in <see cref="FireBeam"/> as
        // <see cref="BeamControlPart"/>); the segment itself is emitted from the player draw path
        // (func_800596C4 via gDrawGlowDiscEffect.c:316), not here, and 0x0E only attaches its arm
        // sprite below: neither emits geometry into <see cref="BeamPrimitives"/>.

        bool fp = beam.ClippedToGround || beam.HitEntityThisFrame;
        // Impact effect, gBeamPartUpdate.c:424-429: column s3->unk1A (def + 0x1A) at the far end
        // v38, with local.unk49 = 5 and local.unk00 = 0x800. unk49 = 5 carries no basis flag and no
        // 0x40 holder bit, so gCreateModelNode builds a source-less anchor with the identity basis
        // and the far end as its position (gCreateModelNode.c:185-236) - the no-holder arm of
        // gBuildNodePlacement applies to the created emitter.
        if (fp && def.ObjWord0E != 0)
            SpawnEffect((byte)def.ObjWord0E, beam.End.X, beam.End.Y, beam.End.Z,
                BeamGeometry.ImpactEffectFlag, BeamGeometry.ImpactEffectParam, null, beam.ArmSide, false,
                // unk49 = 5 has no 0x40 instance bit and no owner: the sound uses the object's own
                // translation, the far end v38 the block positions it at.
                (beam.End.X, beam.End.Y, beam.End.Z),
                new PeriodicPlacementAnchor(Gte.Mat.Identity(0, 0, 0).W, beam.End.X, beam.End.Y, beam.End.Z));
        // Muzzle effect, gBeamPartUpdate.c:431-437: id = s1->unk15 or s3->unk1B (:266-268), with
        // local.unk49 = 0x60 and local.unk44 = the firing arm instance. The 0x0E branch clears id
        // and fp (:420-421), so it spawns neither.
        byte muzzleId = action == 0x0E ? (byte)0 : BeamGeometry.MuzzleEffectColumn(def, s1);
        if (muzzleId != 0)
            SpawnEffect(muzzleId, beam.X, beam.Y, beam.Z, 0, BeamGeometry.MuzzleEffectParam,
                // unk49 = 0x60 carries the 0x40 bit with unk44 = the firing arm instance (:433-435).
                null, beam.ArmSide, false, ArmInstance(beam.ArmSide), armHolder: true);
        // 0x0E: gAttachNearPlayerEffect (:418-421, func_8005BDE4) attaches the sprite spawned from
        // source->unk0F (def + 0x1B) at row 1 - gGetEntitySpawnBank returns 1 for the player - to
        // the first arm record (b + 0x178, fixed: not the s7 parity instance of the muzzle
        // transform at :258-264), gated on the arm being within 0x1FFFF of a player ground anchor.
        if (action == 0x0E && def.SecondaryColumn != 0 && NearPlayerGatePasses(beam))
            AttachNearPlayerEffect((byte)def.SecondaryColumn, beam);
    }

    /// <summary>
    /// gAttachNearPlayerEffect.c:208-263: refreshes an active near-player node's 0x32-tick lifetime
    /// (gFindActiveEffectByOwner) or spawns a new emitter attached to the arm instance. The lookup
    /// key is the owner alone (node-&gt;second == owner, gFindActiveEffectByOwner.c:43-47): a hit keeps
    /// the node's record and refreshes unk18 to 0x32, node-&gt;first to arg2 and, when arg2 is nonzero,
    /// unk10 to arg2-&gt;unk08. The instance is always the first
    /// arm record, b + 0x178 (gBeamPartUpdate.c:418), whichever arm's parity fired the beam.
    /// </summary>
    private void AttachNearPlayerEffect(byte column, Beam beam)
    {
        for (int i = 0; i < EffectSpawns.Count; i++)
        {
            var existing = EffectSpawns[i];
            if (!existing.NearPlayer)
                continue;
            EffectSpawns[i] = existing with { Age = 0, X = beam.X, Y = beam.Y, Z = beam.Z };
            return;
        }
        // gAttachNearPlayerEffect.c:238-240: the new-node path clears bit 2 of the column's cell
        // flags (bit 0 untouched) before gSpawnTypeAtOwner, so the deferral cannot hit; the 0x40
        // param block makes the arm instance b + 0x178 the parent's holder (:226-228, :247).
        ClearCellFlags(column, 0x04, 0);
        SpawnEffect(column, beam.X, beam.Y, beam.Z, 0, BeamGeometry.NearPlayerLifetime, null,
            0, true, ArmInstance(0), armHolder: true);
    }

    /// <summary>
    /// The gSpawnTypeAtOwner fire tail (func_800402DC): resolves the column in D_800A7040 row 1 and
    /// records the spawn. An unresolvable column returns 0 in retail (gSpawnTypeAtOwner.c:81-83)
    /// and spawns nothing here.
    /// </summary>
    private void SpawnEffect(byte column, int x, int y, int z, int paramWord, int lifetimeTicks,
        Shot? anchorShot, int armSide, bool nearPlayer, (int X, int Y, int Z) soundAnchor,
        PeriodicPlacementAnchor? placementAnchor = null, bool armHolder = false)
    {
        if (column == 0) return;
        if (!_spawnRow1.TryGetValue(column, out var record)) return;
        // The owner's transform block: the arm instance for a muzzle spawn, the shot's flight
        // basis otherwise. It is the block gGetObjectTransform (func_8003D9C4) walks to from the
        // spawned object (gCreateModelNode.c:175-181), so the periodic emitter's point tiles cull
        // and rotate by it (gDrawObjectPointTiles.c:57-106), and the ribbon emitter's basis.
        Gte.Mat basis;
        if (nearPlayer && _lastBody is not null && _lastParts is not null)
            basis = ArmMatrix(_lastBody, _lastParts, armSide);
        else
        {
            int[] direction = anchorShot?.Direction ?? (_lastBody is { } body ? Facing(body) : new[] { 0, 0, 0x10000 });
            basis = new Gte.Mat(ShotMotion.FlightBasis(direction), 0, 0, 0);
        }
        // An owner spawn (gWeaponFireDispatch.c:289) hands the shot entity - id from
        // gSpawnQueuedEntity - to gSpawnTypeAtOwner; every other player spawn passes owner 0.
        short? anchorScale = anchorShot?.Model is { FrameBounds.Count: > 0 } shotModel
            && shotModel.FrameBounds[0].Length >= 7
            ? shotModel.FrameBounds[0][6]
            : null;
        // gCreateModelNode.c:214-235: an ownerless param block whose flags carry the 0x40 holder
        // bit (the beam muzzle's unk49 = 0x60, the near-player block, the no-shot t60 block with
        // b = 0x64 of gWeaponFireDispatch.c:293-297) makes the arm instance the anchor's holder,
        // so a zero raw width inherits the arm instance's radius word (ModelInstance.radius >> 4,
        // gSetModelFrame.c:74) at gBuildNodePlacement.c:254-255.
        if (armHolder && _lastParts is { } parts
            && (uint)(2 + armSide) < (uint)parts.Count)
        {
            var arm = parts[2 + armSide];
            if ((uint)arm.Frame < (uint)arm.Model.FrameBounds.Count
                && arm.Model.FrameBounds[arm.Frame].Length >= 7)
                anchorScale = arm.Model.FrameBounds[arm.Frame][6];
        }
        if (!SpawnTableFactory.IsCreated(CreateFromTable(column, (x, y, z), soundAnchor,
                anchorShot is not null ? (anchorShot.X, anchorShot.Y, anchorShot.Z) : null, basis.W,
                anchorScale, placementAnchor: placementAnchor))) return;
        WeaponRibbonEmitter? emitter = null;
        // gSpawnObjectFromTable.c:331 dispatches kind 0x57 to gCreateEmitterObject (func_800762B0)
        // with no flag gate; the record's +0x56 flags word copied to object +0x8E
        // (gCreateEmitterObject.c:190-207) only selects, through its bit 2 (flag 4), the untextured
        // draw of gDrawRibbonList.c:318-334, 396-472 (DR_TPAGE 0xE10006A0 then two POLY_G4 0x3A
        // half-ribbons per segment), which LevelScene.QueueWeaponRibbonEmitters already emits, so
        // flag-4 records build the emitter too.
        if (EmitterEffectParams.FromRecord(record) is { } parameters)
            emitter = new WeaponRibbonEmitter(parameters, (x, y, z), basis, Random, ParticleLights);
        // gSpawnObjectFromTable.c:347-351 / gApplySpawnTypeFlags.c:38-44: periodic emitters and
        // kind-0x59 glow actors are constructed solely through SpawnFactory so jitter PRNG draws,
        // cell flags, node widths, and message 0 run in retail order before radial contacts and
        // recursive child constructors.
        PeriodicParticleEmitter? periodicEmitter = _created.Count > 0 ? _created[0].PeriodicEmitter : null;
        Kind59GlowActor? glowActor = _created.Count > 0 ? _created[0].GlowActor : null;
        // Todo 313: kind-0x5D light objects (func_80040E60) of the requested record and its child
        // chain (gSpawnObjectFromTable.c:500) get their constructor and their func_80040734 light
        // request; each request materializes as a D_8009F784 node in <see cref="LightObjectNodes"/>
        // and, todo 323, as a D_8009F780 grid node in <see cref="MapLightGrid"/>.
        // The negative-angle randomization draw of gSpawnDynamicLightNode.c:170-181 is not
        // reproduced (it would shift the shared mission Prng stream); the raw request word is
        // kept instead, per todo 323.
        LightObjectEffect? lightObject = null;
        List<ParticleLight>? lightNodes = null;
        // The anchor node gCreateModelNode builds for the request; every object of the chain keeps it
        // (gSpawnObjectFromTable.c:353,500). Only parent-relative lights read it here.
        SpawnAnchorNode? parent = null;
        Func<(SpawnModelInstance Instance, bool Live)>? owner = null;
        foreach (var created in _created)
        {
            if (created.Record.Kind != LightObjectEffect.SpawnKind) continue;
            var light = new LightObjectEffect(created.Record);
            (int X, int Y, int Z)? local = null;
            if ((light.Flags1A & 0x100) != 0 && created.Placement is { Length: >= 12 } placement)
            {
                owner ??= LightParentOwner((x, y, z), anchorShot, armHolder, armSide);
                parent ??= new SpawnAnchorNode(owner().Instance);
                // gBuildNodePlacement.c:265-283: the holder's effect point plus the record's offset, left
                // in the holder's space. The factory knows this owner without its model, so its block
                // holds the offset alone. The slot is the record's own (:251), except for the requested
                // object of an arm block: +0x49 bit 0x20 selects its +0x48 byte (:216-217), 0 on both arm
                // paths (gBeamPartUpdate.c:434-435, gWeaponFireDispatch.c:293-294).
                sbyte slot = armHolder && created.Depth == 0 ? (sbyte)0
                    : unchecked((sbyte)created.Record.Payload[0x1E]);
                var point = parent.Holder!.EffectPoint(slot);
                local = (unchecked(placement[9] + point.X), unchecked(placement[10] + point.Y),
                    unchecked(placement[11] + point.Z));
            }
            var node = AddObjectLight(created, light, (x, y, z), local, parent, owner, column);
            (lightNodes ??= new List<ParticleLight>()).Add(node);
            if (created.Depth == 0) lightObject = light;
        }
        EffectSpawns.Add(new WeaponEffectSpawn(column, record.Kind, 1, paramWord, lifetimeTicks,
            x, y, z, anchorShot, armSide, nearPlayer)
        {
            RibbonEmitter = emitter, PeriodicEmitter = periodicEmitter, GlowActor = glowActor,
            LightObject = lightObject, LightNodes = lightNodes,
        });
    }

    /// <summary>
    /// Port of a player projectile's message-4 impact spawn (<c>gRetireEntityBase.c:112-132</c> -&gt;
    /// <c>gSpawnEntitySlotTypes.c:75-76</c> with <c>entity-&gt;flags &amp; 0x40000</c> and
    /// <c>gGetEntitySpawnBank</c> = 1): spawns <paramref name="column"/> (e.g. MG col <c>0x53</c>,
    /// kind <c>0x59</c> + child <c>0x54</c> kind <c>0x5D</c>) at the projectile impact position. The
    /// projectile's own instance is the holder of the anchor node, so every object of the chain is
    /// placed at the model's effect point (<c>gBuildNodePlacement.c:264-309</c>).
    /// </summary>
    internal bool SpawnProjectileImpact(byte column, (int X, int Y, int Z) position,
        int[] flightBasis, short anchorScale, Model? model = null)
    {
        if (column == 0) return false;
        if (!_spawnRow1.TryGetValue(column, out var record)) return false;
        var anchorNode = model is { FrameBounds.Count: > 0 }
            ? new SpawnAnchorNode(new SpawnModelInstance(model, flightBasis, position.X, position.Y, position.Z, 0))
            : null;
        var outcome = CreateFromTable(column, position, position, owner: position,
            ownerBlock: flightBasis, anchorScale: anchorScale, row: PlayerSpawnBank, anchorNode: anchorNode);
        // gRetireEntityBase.c:140-142 clears the projectile's id in the same call, so the frame's
        // gSyncAttachedNodes detaches the node before any timer of the chain can run.
        if (anchorNode is not null) SpawnFactory?.DetachAnchorOwner(anchorNode, column, PlayerSpawnBank);
        if (!SpawnTableFactory.IsCreated(outcome) || _created.Count == 0) return false;

        var primary = _created[0];
        LightObjectEffect? lightObject = null;
        List<ParticleLight>? lightNodes = null;
        foreach (var created in _created)
        {
            if (created.Record.Kind != LightObjectEffect.SpawnKind) continue;
            var light = new LightObjectEffect(created.Record);
            // gSpawnObjectFromTable.c:368-381: the light object sits at its own resolved placement; a
            // parent-relative one keeps the block's local translation under the detached node.
            (int X, int Y, int Z)? local = (light.Flags1A & 0x100) != 0 && anchorNode is not null
                && created.Placement is { Length: >= 12 } placement
                ? (placement[9], placement[10], placement[11]) : null;
            var node = AddObjectLight(created, light, created.Position, local, anchorNode, null, column);
            (lightNodes ??= new List<ParticleLight>()).Add(node);
            if (created.Depth == 0) lightObject = light;
        }
        EffectSpawns.Add(new WeaponEffectSpawn(column, record.Kind, PlayerSpawnBank,
            BeamGeometry.ImpactEffectFlag, BeamGeometry.ImpactEffectParam,
            position.X, position.Y, position.Z, null, 0, false)
        {
            PeriodicEmitter = primary.PeriodicEmitter,
            GlowActor = primary.GlowActor,
            LightObject = lightObject,
            LightNodes = lightNodes,
        });
        return true;
    }

    /// <summary>
    /// One kind-0x5D object of a created chain: its placement words, the func_80040734 request and the
    /// D_8009F784 / D_8009F780 node that request materializes.
    /// </summary>
    /// <param name="created">The object the spawn factory created.</param>
    /// <param name="light">Its light object (func_80040E60).</param>
    /// <param name="world">The world position of a light that is not parent-relative.</param>
    /// <param name="local">The parent-relative translation of a flags bit 0x100 light, else null.</param>
    /// <param name="parent">The anchor node <paramref name="local"/> is relative to.</param>
    /// <param name="owner">The live owner behind <paramref name="parent"/>, null once it is detached.</param>
    /// <param name="column">The requested spawn column.</param>
    private ParticleLight AddObjectLight(in SpawnedTableObject created, LightObjectEffect light,
        (int X, int Y, int Z) world, (int X, int Y, int Z)? local, SpawnAnchorNode? parent,
        Func<(SpawnModelInstance Instance, bool Live)>? owner, byte column)
    {
        // gSpawnObjectFromTable.c:380 stores the placement halfword over dest->unk12 before message 0
        // builds the request, and :368-381 copies the placement translation over the +0x58 position.
        light.SetPlacementSize(created.NodeWidth);
        if (local is { } offset)
        {
            light.Parent = parent;
            light.SetSpawnPosition(offset.X, offset.Y, offset.Z);
        }
        else
        {
            light.SetSpawnPosition(world.X, world.Y, world.Z);
        }
        // gHandleLightObjectMsg.c:79-87: message 0 requests the light at the gResolveNodeTransform
        // position, which for bit 0x100 is the same sum gUpdateObjectLights.c:105-114 takes.
        var at = light.ResolvePosition();
        var request = light.BuildLightRequest(at);
        var node = new ParticleLight
        {
            ObjectLightRequest = request,
            ObjectLight = light,
            ParentOwner = local is null ? null : owner,
            ParentColumn = column,
            X = at.X, Y = at.Y, Z = at.Z,
            Red = request.Red, Green = request.Green, Blue = request.Blue,
            Radius = request.Width << 4,
            Angle = request.Angle,
            Kind = (byte)request.Kind,
            Lifetime = -1,
        };
        LightObjectNodes.Add(node);
        _pendingLightNodes.Add(node);
        // Todo 323: the same request materializes as a D_8009F780 grid node through
        // gSpawnDynamicLightEffect -> gSpawnDynamicLightNode (MapLightGrid.SpawnFromRequest),
        // placed by gUpdateDynamicLightNode at the spawn position.
        node.MapLightNode = MapLightGrid?.SpawnFromRequest(request, at);
        return node;
    }

    /// <summary>
    /// The holder instance behind the anchor node of a <see cref="SpawnEffect"/> request, read anew on
    /// every call: the owning shot's (gCreateModelNode.c:181), the firing arm's (+0x44 of a block with
    /// the 0x40 bit, :215-217), or a fixed point without either.
    /// </summary>
    private Func<(SpawnModelInstance Instance, bool Live)> LightParentOwner((int X, int Y, int Z) at,
        Shot? anchorShot, bool armHolder, int armSide)
    {
        if (anchorShot is { } shot)
            return () => (new SpawnModelInstance(shot.Model, ShotMotion.FlightBasis(shot.Direction),
                shot.X, shot.Y, shot.Z, 0), Shots.Contains(shot));
        if (armHolder)
            return () =>
            {
                if (_lastBody is { } body && _lastParts is { } parts && (uint)(2 + armSide) < (uint)parts.Count)
                {
                    var arm = ArmMatrix(body, parts, armSide);
                    return (new SpawnModelInstance(parts[2 + armSide].Model, arm.W,
                        body.X + arm.Tx, body.Y + arm.Ty, body.Z + arm.Tz, parts[2 + armSide].Frame), true);
                }
                return (new SpawnModelInstance(null, Gte.Mat.Identity(0, 0, 0).W, at.X, at.Y, at.Z, 0), true);
            };
        var still = new SpawnModelInstance(null, Gte.Mat.Identity(0, 0, 0).W, at.X, at.Y, at.Z, 0);
        return () => (still, true);
    }

    /// <summary>
    /// gSyncAttachedNodes (gRunEntityWorldTick.c:76, ahead of the list passes) for the anchor nodes of
    /// parent-relative lights: an attached node reads its owner's current instance, and one whose owner
    /// left the world detaches (gSyncAttachedNodes.c:116-171).
    /// </summary>
    private void SyncLightParents()
    {
        foreach (var node in LightObjectNodes)
        {
            if (node.ParentOwner is not { } owner || node.ObjectLight?.Parent is not { Detached: false } parent)
                continue;
            var (instance, live) = owner();
            parent.FollowOwner(instance);
            if (!live) SpawnFactory?.DetachAnchorOwner(parent, node.ParentColumn, PlayerSpawnBank);
        }
    }

    /// <summary>
    /// gSpawnTypeAtOwner(owner, column, block, 1, ...) through <see cref="SpawnFactory"/>, with the
    /// outcome the C's caller sees: <see cref="SpawnAtOwnerOutcome.Rejected"/> without a factory.
    /// Every created object - the requested one and its child chain - reports its creation sound at
    /// <paramref name="soundAnchor"/>.
    /// </summary>
    /// <remarks>
    /// The outcome keeps the two arms of gSpawnTypeAtOwner apart: <see cref="SpawnAtOwnerOutcome.Created"/>
    /// is <c>gSpawnObjectFromTable</c>'s object (<c>gSpawnTypeAtOwner.c:93-95</c>), while
    /// <see cref="SpawnAtOwnerOutcome.Streamed"/> is the deferred request of :84-91, whose call
    /// returns 0 and whose object a later gStreamDeferredSpawns pass creates. A reader of the
    /// returned value - gWriteCellEventValue.c:58-60 is the only one - must not act on the latter.
    /// </remarks>
    /// <summary>
    /// The owner's <c>gCreateModelNode</c> scale halfword <c>unk3C</c> (<c>gCreateModelNode.c:235</c>):
    /// <c>*(s32 *)(owner + 0x28 + 0x40) &gt;&gt; 4</c>, i.e. <c>ModelInstance.radius &gt;&gt; 4</c>
    /// (<c>gInitModelInstance.c:83</c>, <c>gSetModelFrame.c:74</c>).
    /// </summary>
    private static short AnchorScaleOf(MechBody body) =>
        body.FrameBounds is { } bounds && (uint)body.InstanceFrame < (uint)bounds.Count
            && bounds[body.InstanceFrame].Length >= 7
            ? bounds[body.InstanceFrame][6]
            : (short)0;

    private SpawnAtOwnerOutcome CreateFromTable(byte column, (int X, int Y, int Z) position,
        (int X, int Y, int Z) soundAnchor, (int X, int Y, int Z)? owner = null, int[]? ownerBlock = null,
        short? anchorScale = null, int row = PlayerSpawnBank, PeriodicPlacementAnchor? placementAnchor = null,
        SpawnAnchorNode? anchorNode = null)
    {
        if (SpawnFactory is not { } factory) return SpawnAtOwnerOutcome.Rejected;
        _created.Clear();
        var anchors = ViewGroundAnchors?.Invoke()
            ?? (_lastBody is { } body ? new[] { (body.X, body.Z) } : Array.Empty<(int X, int Z)>());
        var outcome = factory.SpawnTypeAtOwner(column, row, position, anchors, _created,
            owner, ownerBlock, anchorScale, placementAnchor, anchorNode);
        if (!SpawnTableFactory.IsCreated(outcome)) return outcome;
        foreach (var created in _created)
            OnSpawnCreated?.Invoke(created.Type, created.SoundId, soundAnchor.X, soundAnchor.Y, soundAnchor.Z);
        return outcome;
    }

    /// <summary>gGetEntitySpawnBank (func_8003BF50) answers 1 for the player entity.</summary>
    private const int PlayerSpawnBank = 1;

    /// <summary>
    /// The translation of the arm instance <c>state + 0x178 + side * 76</c> (instance <c>+0x28</c>:
    /// the coord block at <c>+0x04</c> is the 3x3 matrix followed by the translation,
    /// gTransformPartVertex.c:29-32), i.e. where that arm's model matrix puts its origin in the
    /// world. It is the <c>holder34</c> target of the spawn blocks that carry the 0x40 instance bit
    /// (gCreateModelNode: block +0x44 replaces +0x34).
    /// </summary>
    private (int X, int Y, int Z) ArmInstance(int side)
    {
        if (_lastBody is not { } body) return LastMuzzle;
        if (_lastParts is not { } parts || parts.Count <= 2 + side) return (body.X, body.Y, body.Z);
        var arm = ArmMatrix(body, parts, side);
        return (body.X + arm.Tx, body.Y + arm.Ty, body.Z + arm.Tz);
    }

    /// <summary>
    /// The proximity gate of gAttachNearPlayerEffect (func_8005BDE4 step 1-2): the arm instance
    /// position within gVectorLength3D &lt;= 0x1FFFF of a player ground anchor. The port's anchor is
    /// the walker's own position (the single player), squared comparison in long math.
    /// </summary>
    private bool NearPlayerGatePasses(Beam beam)
    {
        if (_lastBody is not { } anchor) return true;
        long dx = beam.X - anchor.X, dy = beam.Y - anchor.Y, dz = beam.Z - anchor.Z;
        long gate = BeamGeometry.NearPlayerGate;
        return dx * dx + dy * dy + dz * dz <= gate * gate;
    }

    /// <summary>
    /// The candidate scan of gSpawnChainBeamArcs (func_8006A524): entities of the world with a
    /// positive runtime id, a different kind than the beam object, flag bit 0 clear, and every
    /// axis of the position delta within 0x7FFF - at most two accepted, starting the walk at a
    /// random index like the original's func_80019668() % count.
    /// </summary>
    /// <param name="beam">The beam whose kind byte the candidates of the same class are rejected for.</param>
    /// <param name="current">The arc source <c>current</c>, the lock <c>c</c> of the shot (skipped).</param>
    /// <param name="from">The source position the per-axis delta is measured from.</param>
    /// <returns>The accepted candidates, in the walk order of :153-196: each one takes its arc
    /// (:190-198) and its message 0x0E (:200-205) in that order.</returns>
    private List<LiveEntity> FindArcTargets(Beam beam, LiveEntity? current, CollisionCoord from)
    {
        var targets = new List<LiveEntity>();
        if (BeamHitWorld is not { } world) return targets;
        // The beam object's kind byte ctx->unk18 is not ported; the firing half's action stands in.
        int beamKind = beam.Definition.Action;
        var candidates = new List<LiveEntity>(world.Active.Count + ExtraHitTargets.Count);
        candidates.AddRange(world.Active);
        candidates.AddRange(ExtraHitTargets);
        if (candidates.Count == 0) return targets;
        int index = (int)(Random() % (uint)candidates.Count);
        int attempts = BeamGeometry.ArcAttempts;
        for (int i = 0; i < candidates.Count; i++)
        {
            var entity = candidates[(index + i) % candidates.Count];
            if (entity.RuntimeId <= 0) continue;
            if (ReferenceEquals(entity, current)) continue;
            if (entity.DispatchType == beamKind) continue;
            if ((entity.Flags & 1) != 0) continue;
            if (entity.Coord is not { } c) continue;
            if (Math.Abs((long)c.X - from.X) > BeamGeometry.ArcDeltaLimit
                || Math.Abs((long)c.Y - from.Y) > BeamGeometry.ArcDeltaLimit
                || Math.Abs((long)c.Z - from.Z) > BeamGeometry.ArcDeltaLimit) continue;
            attempts--;
            if (attempts < 0) break;
            targets.Add(entity);
        }
        return targets;
    }

    /// <summary>
    /// gSpawnChainBeamArcs.c:200-205, the L_join block of the accepted candidate: after its
    /// gCreateRibbonBeam the original sends message 0x0E to the candidate (<c>item-&gt;func4(0xE,
    /// item, &amp;call, 0)</c>, :205) with <c>call.unk00 = ctx-&gt;unk14</c> (:201, the beam's source
    /// word), <c>call.unk04 = *arg3</c> (:203, the u16 at <c>s3 + 0x0C</c>, the same damage word the
    /// direct callback of :383-385 sends), <c>call.unk06 = 8</c> (:202, the kind byte) and
    /// <c>call.ctx = ctx</c> (:204, the beam object in the attacker slot of the hit record). This is
    /// the hit callback of an arc: the port's handler is the shared base handler,
    /// <see cref="EntityLifecycle.ApplyBaseDamage"/> (8002AA1C.c:91-134).
    /// </summary>
    private void DeliverArcHit(LiveEntity candidate, ShotDefinition half)
    {
        if (BeamHitWorld is not { } world) return;
        candidate.HandleMessage(14, world, new DirectHit(
            BeamSourceWord, unchecked((short)half.ObjWord00), 8, BeamAttacker));
    }

    /// <summary>
    /// Todo 313: removes the effect spawn at <paramref name="i"/> and releases the D_8009F784
    /// light nodes its kind-0x5D objects materialized (gHandleLightObjectMsg.c:77-83 message 10
    /// frees the light with the object).
    /// </summary>
    private void RemoveEffectSpawnAt(int i)
    {
        if (EffectSpawns[i].LightNodes is { } nodes)
            foreach (var node in nodes)
            {
                // gHandleLightObjectMsg.c:77-83 message 10: gFreeLightGridNode unlinks the light
                // from its map cell and returns it to the D_8009F784 pool.
                if (node.MapLightNode is { } light)
                    MapLightGrid?.FreeNode(light);
                LightObjectNodes.Remove(node);
                _pendingLightNodes.Remove(node);
            }
        EffectSpawns.RemoveAt(i);
    }

    /// <summary>
    /// Ages the effect spawns by one 60 Hz frame of retail ticks: shot-anchored entries follow their
    /// projectile and die with it, the rest after their <see cref="WeaponEffectSpawn.LifetimeTicks"/>.
    /// </summary>
    private void AgeEffectSpawns()
    {
        for (int i = EffectSpawns.Count - 1; i >= 0; i--)
        {
            var e = EffectSpawns[i];
            if (e.RibbonEmitter is not null || e.PeriodicEmitter is not null || e.GlowActor is not null) continue;
            if (e.AnchorShot is { } shot)
            {
                if (!Shots.Contains(shot))
                    RemoveEffectSpawnAt(i);
                else
                    EffectSpawns[i] = e with { X = shot.X, Y = shot.Y, Z = shot.Z };
                continue;
            }
            var aged = e with { Age = e.Age + RetailClock.TicksPerFrame };
            if (aged.Age > aged.LifetimeTicks)
            {
                if (e.SweepNode is { } sweepNode)
                    HandleBeamSweepEffect(2, e.Kind, null, sweepNode, 0);
                RemoveEffectSpawnAt(i);
            }
            else
                EffectSpawns[i] = aged;
        }
    }

    /// <summary>
    /// Todo 323: the per-frame map-light placement of gRunSceneListPasses.c:47 ->
    /// gUpdateObjectLights (func_80040A00) over the kind-0x5D bucket gListHeads[0], calling
    /// gUpdateDynamicLightNode (func_80049980) for every live light node
    /// (gUpdateObjectLights.c:57-124). Each admitted node runs the full retail integration:
    /// the flags0f bit-3 skip gate (:65), the velocity and position integration (:68-76), the
    /// signed size step (:77), the angle steps (:78-83), the colour step (:84-96, ported in
    /// <see cref="LightObjectEffect.StepColour"/>), the size-derived scale (:97-98) and the placement
    /// (:99-119) with the live position and angle words, parent-relative under flags1a bit 0x100
    /// (<see cref="LightObjectEffect.ResolvePosition"/>).
    /// </summary>
    /// <remarks>
    /// Nodes still on the D_8009F314 pending list (spawned during this tick) are skipped:
    /// gRunEntityWorldTick.c:103 runs this pass before the :109-112 drain admits them, so a light
    /// is first integrated on the frame after its spawn. D_8009FAA4 is not touched here: both weapon
    /// blocks share one grid, whose clock steps once at the top of the frame
    /// (<see cref="MapLightGrid.StepFrameTime"/>).
    /// </remarks>
    internal void UpdateMapLights(int step, bool colourSteppingDisabled = false)
    {
        if (step <= 0 || MapLightGrid is not { } grid)
            return;
        SyncLightParents();
        foreach (var node in LightObjectNodes)
        {
            // gRunEntityWorldTick.c:103 vs :109-112: a node spawned during this tick still waits
            // on the D_8009F314 pending list, so gUpdateObjectLights does not see it yet.
            if (_pendingLightNodes.Contains(node))
                continue;
            if (node.MapLightNode is not { } light || node.ObjectLight is not { } owner)
                continue;
            // gUpdateObjectLights.c:64-83 with the :65 flags0f bit-3 skip gate.
            if (!owner.IntegrateMotion(step))
                continue;
            // :84-96 updates the inner node colour by gFrameDelta before placing it.
            if (!colourSteppingDisabled)
                (light.Red, light.Green, light.Blue) = owner.StepColour(light.Red, light.Green, light.Blue, step);
            // :97-98 scale from the live size word; :99-119 the placement with the live position and
            // angle words (the deliberate x/z/y argument order).
            int scale = owner.LightScale;
            var at = owner.ResolvePosition();
            grid.UpdateNode(light, at.X, at.Z, at.Y, scale, scale,
                owner.AngleWord, owner.Unk1EWord, 0);
        }
    }

    // gRunEntityWorldTick.c:78-105 order:
    // 1. gUpdateWorldEffects -> gSweepSpritePool (D_800A22B0);
    // 2. gUpdateSpawnNodeLifecycle -> message 10 teardown (calling D_8005CA04 msg 2);
    // 3. gRunSceneListPasses -> gRunPolygonPass (bucket 5 emitters);
    // 4. gDispatchSpawnSlotTicks -> D_8005CA04 msg 1 (target-lifetime tick + gSweepBeamSegments).
    internal void AdvanceRibbonEmitters(int step, LevelMap? ground)
    {
        if (step <= 0) return;

        // 1. gSweepSpritePool (gRunEntityWorldTick.c:78 -> gUpdateWorldEffects.c:50 -> gSweepSpritePool.c:51-72).
        SweepSpritePool();

        // 2. gUpdateSpawnNodeLifecycle teardown for attached emitters whose unk0F bit 0 was set
        //    on a prior frame (gRunEntityWorldTick.c:83-94 -> gInitEmitterParticle.c:366-379).
        for (int i = EffectSpawns.Count - 1; i >= 0; i--)
        {
            var effect = EffectSpawns[i];
            if (effect.RibbonEmitter is not { RetireRequested: true } emitter) continue;
            if (effect.SweepNode is { CallbackInstalled: true } node)
                HandleBeamSweepEffect(2, effect.Kind, emitter, node, 0);
            emitter.ReleaseAllLights();
            RemoveEffectSpawnAt(i);
        }

        // 3. gRunPolygonPass (gRunEntityWorldTick.c:103 -> gRunSceneListPasses.c:50 -> gRunPolygonPass.c:167-310).
        List<(byte Kind, WeaponRibbonEmitter Emitter, BeamSweepNode Node)>? sweepTicks = null;
        for (int i = EffectSpawns.Count - 1; i >= 0; i--)
        {
            var effect = EffectSpawns[i];
            if (effect.RibbonEmitter is not { } emitter) continue;
            var shot = effect.AnchorShot;
            var position = shot is not null ? (shot.X, shot.Y, shot.Z)
                : effect.NearPlayer && _lastBody is not null && _lastParts is not null
                    ? Muzzle(_lastBody, _lastParts, effect.ArmSide)
                    : (effect.X, effect.Y, effect.Z);
            bool attached = effect.SweepNode is { CallbackInstalled: true };
            bool retired = shot is null ? !attached && effect.Age + step > effect.LifetimeTicks : !Shots.Contains(shot);
            if (!emitter.Advance(step, position, retired, ground))
            {
                if (attached)
                {
                    // gRunPolygonPass.c:182,:291 sets self->flagsF |= 1; teardown (msg 10 -> msg 2)
                    // runs on the next gUpdateSpawnNodeLifecycle pass, after this frame's msg 1.
                    emitter.RetireRequested = true;
                    (sweepTicks ??= new()).Add((effect.Kind, emitter, effect.SweepNode!));
                }
                else
                {
                    RemoveEffectSpawnAt(i);
                }
            }
            else
            {
                EffectSpawns[i] = effect with
                {
                    Age = effect.Age + step,
                    X = position.Item1,
                    Y = position.Item2,
                    Z = position.Item3,
                };
                if (attached)
                    (sweepTicks ??= new()).Add((effect.Kind, emitter, effect.SweepNode!));
            }
        }

        // 4. gDispatchSpawnSlotTicks (gRunEntityWorldTick.c:105 -> gDispatchSpawnSlotTicks.c:47-54 -> D_8005CA04 msg 1).
        if (sweepTicks is not null)
        {
            for (int i = 0; i < sweepTicks.Count; i++)
            {
                var (kind, emitter, node) = sweepTicks[i];
                HandleBeamSweepEffect(1, kind, emitter, node, step);
            }
        }
    }

    internal void SyncPeriodicEmitters(int step, bool advanceStandalone, LevelMap? ground)
    {
        var pool = SpawnFactory?.ParticlePoolState;
        for (int i = EffectSpawns.Count - 1; i >= 0; i--)
        {
            var effect = EffectSpawns[i];
            if (effect.PeriodicEmitter is not { } emitter) continue;

            if (effect.AnchorShot is { } shot)
            {
                if (Shots.Contains(shot))
                {
                    // gGetObjectTransform reads the owner's block on every draw, so the block
                    // follows the live shot: its position and its flight basis.
                    emitter.UpdateOwnerPosition(shot.X, shot.Y, shot.Z);
                    emitter.UpdateOwnerBlock(ShotMotion.FlightBasis(shot.Direction), shot.X, shot.Y, shot.Z);
                    EffectSpawns[i] = effect with { X = shot.X, Y = shot.Y, Z = shot.Z };
                }
                else if (!emitter.OwnerRetired)
                {
                    emitter.RetireOwner(pool);
                }
            }
            else if (effect.NearPlayer)
            {
                if (_lastBody is not null && _lastParts is not null)
                {
                    var pos = Muzzle(_lastBody, _lastParts, effect.ArmSide);
                    emitter.UpdateOwnerPosition(pos.X, pos.Y, pos.Z);
                    emitter.UpdateOwnerBlock(ArmMatrix(_lastBody, _lastParts, effect.ArmSide).W, pos.X, pos.Y,
                        pos.Z);
                    effect = effect with { X = pos.X, Y = pos.Y, Z = pos.Z };
                }
                int nextAge = effect.Age + step;
                EffectSpawns[i] = effect with { Age = nextAge };
                if (nextAge > effect.LifetimeTicks && !emitter.OwnerRetired)
                    emitter.RetireOwner(pool);
            }

            if (advanceStandalone)
            {
                var standalonePool = pool ?? new PeriodicParticlePoolState();
                Func<int, int, int, int>? groundHeight = ground is not null
                    ? (wx, wy, wz) => LevelGround.Height(ground, wx, wy, wz, out _)
                    : null;
                if (!emitter.AdvanceFrame(step, standalonePool, groundHeight))
                {
                    RemoveEffectSpawnAt(i);
                    continue;
                }
            }

            if (emitter.IsRetired || emitter.IsFreed)
                RemoveEffectSpawnAt(i);
        }
    }

    internal void SyncGlowActors(int step, bool advanceStandalone)
    {
        var pool = SpawnFactory?.ParticlePoolState;
        for (int i = EffectSpawns.Count - 1; i >= 0; i--)
        {
            var effect = EffectSpawns[i];
            if (effect.GlowActor is not { } actor) continue;

            if (effect.AnchorShot is { } shot)
            {
                if (Shots.Contains(shot))
                {
                    actor.UpdateOwnerBlock(ShotMotion.FlightBasis(shot.Direction), shot.X, shot.Y, shot.Z);
                    EffectSpawns[i] = effect with { X = shot.X, Y = shot.Y, Z = shot.Z };
                }
                else if (!actor.OwnerRetired)
                {
                    actor.RetireOwner(pool);
                }
            }
            else if (effect.NearPlayer)
            {
                if (_lastBody is not null && _lastParts is not null)
                {
                    var pos = Muzzle(_lastBody, _lastParts, effect.ArmSide);
                    actor.UpdateOwnerBlock(ArmMatrix(_lastBody, _lastParts, effect.ArmSide).W,
                        pos.X, pos.Y, pos.Z);
                    effect = effect with { X = pos.X, Y = pos.Y, Z = pos.Z };
                }
                int nextAge = effect.Age + step;
                EffectSpawns[i] = effect with { Age = nextAge };
                if (nextAge > effect.LifetimeTicks && !actor.OwnerRetired)
                    actor.RetireOwner(pool);
            }

            if (advanceStandalone)
            {
                if (!actor.AdvanceFrame(step, pool))
                {
                    RemoveEffectSpawnAt(i);
                    continue;
                }
            }

            if (actor.IsRetired || actor.IsFreed)
                RemoveEffectSpawnAt(i);
        }
    }

    /// <summary>
    /// The entity world the beam hits deliver message 14 into (func_8006B23C `do_cb`,
    /// 8006B23C.c:196-201). <see cref="LevelScene.EnableFiring"/> wires it to the live entity world;
    /// null keeps the beams decorative (previews, tests that deliver by hand).
    /// </summary>
    public EntityWorld? BeamHitWorld { get; set; }

    /// <summary>
    /// Additional targets for beam (message 14) and projectile (message 11) contacts. Retail's
    /// collision grid includes the type-0x25 Sky Captain; the port drives it from its own drone
    /// system (800357C0.c) instead of <see cref="EntityWorld.Active"/>.
    /// </summary>
    public List<LiveEntity> ExtraHitTargets { get; } = new();

    /// <summary>
    /// The source word of a beam hit, <c>cb.unk00 = self-&gt;unk14</c> (func_8006B23C:198): the firing
    /// entity's record id - the scene passes the player actor id ORed with 0x8000, the same word
    /// <see cref="ProjectileContact"/> carries for shots, and ApplyBaseDamage strips it with 0x7FFF
    /// (8002AA1C.c:98).
    /// </summary>
    public uint BeamSourceWord { get; set; }

    /// <summary>
    /// The attacking entity of a beam hit, <c>cb.unk08 = self</c> (func_8006B23C:200). The port has no
    /// live entity for the player's weapon object, so this stays null by default; message 14 then
    /// leaves the wounded entity's SourceUnitWord unchanged (the 8002AA1C.c:116 guard).
    /// </summary>
    public LiveEntity? BeamAttacker { get; set; }

    /// <summary>
    /// The direct-hit callback of gBeamPartUpdate (func_8006B23C:380-385, <c>do_cb</c>, the same
    /// record 8005F018.c:407 builds) delivers message 14
    /// with the <see cref="DirectHit"/> payload - damage <c>s3-&gt;unk0C</c> (def + 0x0C, the same
    /// word the projectile stores at +0x1A), kind <c>e-&gt;unk1F</c> (def + 0x1F, the byte
    /// gWeaponSlotUpdate passes as gBeamPartUpdate's arg2), source <c>self-&gt;unk14</c> - only to the
    /// locked entity. Returns the number of direct callbacks delivered this frame.
    /// </summary>
    /// <remarks>
    /// <para>
    /// With no lock (<c>c == 0</c>), gBeamPartUpdate.c:363-364,376-377 skips the callback;
    /// the visual segment does not test entities. A map hit skips both the direct callback
    /// and the radial spread (gBeamPartUpdate.c:356-378).
    /// </para>
    /// <para>
    /// The radial spread of the second half runs before the callback: a half-1 beam whose
    /// <c>s3-&gt;unk0E</c> is positive calls gApplyRadialContactDamage at the lock's instance origin
    /// or, without a lock, at the beam end. The strength is <c>s3-&gt;unk0C</c> and the radius is
    /// <c>unk0E &lt;&lt; 4</c> (gBeamPartUpdate.c:352-365).
    /// </para>
    /// <para>
    /// Each eligible trigger update computes a fresh aim point and delivers at most one callback
    /// in retail (gWeaponSlotUpdate.c:173-195, gBeamPartUpdate.c:237-385). The scene delivers the
    /// queued beam on its first <see cref="AdvanceBeams"/> tick, after clipping it with the port's
    /// height-field trace. Older beams keep their aim point only for the visual tail.
    /// </para>
    /// </remarks>
    /// <param name="world">The entity world the beams deliver into (see <see cref="BeamHitWorld"/>).</param>
    public int DeliverBeamHits(EntityWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        int hits = 0;
        foreach (var beam in Beams)
        {
            if (beam.LockedTarget is not null)
            {
                hits += DeliverLockedBeamHit(world, beam);
                continue;
            }
            if (beam.Age != 0) continue;  // The visual tail does not deliver another radial hit.
            var definition = beam.Definition;
            // gBeamPartUpdate.c:352-377: without a lock, a positive second-half spread may still
            // hit around v38 on a clear trace, but never falls through to the direct callback.
            if (definition.Half == 1 && definition.Action != 0x0E && definition.DamageWord > 0
                && !beam.ClippedToGround)
            {
                RadialContactDamage.Apply(world, new[] { beam.End.X, beam.End.Y, beam.End.Z },
                    unchecked((short)definition.ObjWord00), definition.DamageWord << 4,
                    BeamSourceWord, BeamAttacker);
            }
        }
        return hits;
    }

    /// <summary>
    /// The c != 0 tail of func_8006B23C:352-385 for a beam aimed at a locked target. Retail runs no
    /// segment test here: the callback goes to <c>c</c> itself. A first-half beam (and a second-half
    /// beam whose <c>s3-&gt;unk0E</c> is not positive) delivers it unless the map trace hit
    /// (<c>chk_s5</c>, :368-372). A second-half beam with a positive <c>unk0E</c> spreads
    /// gApplyRadialContactDamage when the trace missed (:356-360) and then calls back only when
    /// <c>(c-&gt;unk24 &amp; 0x200080) == 0x200000</c> (:361-363); a map hit skips both. The spread is
    /// centred on <c>c + 0x50</c>, the lock's instance origin (:358). Type 0x0E never calls back
    /// (:352).
    /// The callback is sent to the beam's target only while it is still the current lock, since retail
    /// re-reads <c>b-&gt;unk6C</c> on every frame (:236).
    /// </summary>
    private int DeliverLockedBeamHit(EntityWorld world, Beam beam)
    {
        var definition = beam.Definition;
        var c = beam.LockedTarget!;
        // fp of :294 plus the c of gSpawnChainBeamArcs (:404, read only when the trace missed).
        beam.HitEntityThisFrame = beam.LockScatter;
        beam.LastHitEntity = c;
        if (beam.Age != 0 || definition.Action == 0x0E || !ReferenceEquals(LockedEntity?.Invoke(), c)) return 0;
        if (beam.ClippedToGround) return 0;
        if (definition.Half == 1 && definition.DamageWord > 0)
        {
            // :358: the blast centre is c + 0x50, the lock's instance origin (obj+0x50/+0x54/+0x58),
            // not the beam end. The x/z words are the entity's ground position; the y word (+0x54) has
            // no general record in the port and the +0x5C y stands in for it - func_800410BC never
            // reads it on this call: the distance is planar (func_8001A750) and the band and cone
            // tests are off for the unwrapped gBeamPartUpdate call.
            var (originX, originZ) = c.GroundPosition;
            RadialContactDamage.Apply(world, new[] { originX, c.Coord?.Y ?? 0, originZ },
                unchecked((short)definition.ObjWord00), definition.DamageWord << 4,
                BeamSourceWord, BeamAttacker);
            if ((c.Flags & 0x200080) != 0x200000) return 0;
        }
        c.HandleMessage(14, world, new DirectHit(
            BeamSourceWord, unchecked((short)definition.ObjWord00), KindOf(definition), BeamAttacker));
        return 1;
    }

    /// <summary>def + 0x1F of a half: the byte gWeaponSlotUpdate passes into gBeamPartUpdate as its arg2.</summary>
    private byte KindOf(ShotDefinition half)
    {
        int offset = half.RecordOffset + 0x04 + half.Half * 0x20 + 0x1F;
        var bytes = _file.Bytes;
        return (uint)offset < bytes.Length ? bytes[offset] : (byte)0;
    }
}
