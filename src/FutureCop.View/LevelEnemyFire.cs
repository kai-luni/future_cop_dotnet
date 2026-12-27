using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;

namespace FutureCop.View;

/// <summary>
/// The army side of the level's fire path: one <see cref="EnemyWorld"/> holding a view of every
/// spawned Csac unit plus the player, the per-unit attack slot installed by the army handler at
/// +0xA0 (<c>gInitAttackSchedulerSlot</c>, 80060668.c:77-107; 8002AE54), the scheduler step
/// (<c>func_80060238</c>) and the direct shots it fires (func_8005E47C) delivered to their contacts
/// as message 11 (800620D8.c:99-100).
/// </summary>
/// <remarks>
/// <para>
/// Retail keeps these entities in the global table D_800A8F90 and steps each attack slot through
/// message 6 of its owner. The port keeps the same table shape in <see cref="World"/> and builds the
/// per-unit views from the spawned units of <see cref="CsacUnitSpawner"/>; the scene owns the frame
/// and calls <see cref="Tick"/> from <c>LevelScene.RunEntityWorldTick</c>. The slot itself is the
/// unit's own +0xA0 word, not a second copy: the hover tail (800324E0.c:372-373) and the rail handler
/// (800382B4.c:292) already step it, and <see cref="Tick"/> only delivers their shot requests.
/// </para>
/// <para>
/// Direct and lob projectiles from the bound army and Sky Captain weapon dispatchers are flown here.
/// Other spawner branches, including jitter, require their own bindings.
/// </para>
/// </remarks>
/// <summary>
/// One in-flight enemy direct shot as the scene entity pass draws it: the bolt model id (attack
/// definition +0x20 aRSL entry) and the live flight state in world position units.
/// </summary>
public sealed record EnemyShotView(int ModelId, int X, int Y, int Z, int DirX, int DirY, int DirZ)
{
    /// <summary>Elapsed ticks since launch, advanced by the same message-6 steps as speed.</summary>
    public int Age { get; init; }
}

/// <summary>
/// One live muzzle effect of a fired weapon: the spawn column (attack definition W1B), the
/// D_800A7040 row-0 record kind of that column, the world position it was spawned at, and its age
/// in ticks.
/// </summary>
public sealed record EnemyMuzzleEffect(int Column, byte EffectKind, int X, int Y, int Z, int Age);

public sealed class LevelEnemyFire
{
    /// <summary>Id of the player view in <see cref="World"/>, above the spawned unit ids (20000+).</summary>
    public const int PlayerViewId = 1_000_000;

    /// <summary>Height of the aim point above an entity's position (+0x5C of a unit body).</summary>
    public const int AimHeight = 0x400;

    /// <summary>
    /// Ticks a recorded muzzle effect (gSpawnTypeAtOwner at 8005F6E8.c:431-441) stays live. The
    /// CONFT column 0xDC record is a kind-0x5C dome effect whose constructor seeds its initial
    /// counter with 0x14 (gSpawnDomeMeshEffect.c, initialTwenty); the port draws the effect for
    /// that window because the retail tick that counts it down is not ported.
    /// </summary>
    public const int MuzzleEffectLifetime = 0x14;

    private sealed class UnitBinding
    {
        public SpawnedCsacUnit Unit = null!;
        public EnemyEntity View = null!;
    }

    private sealed class Shot
    {
        public bool IsLob;
        public byte ActionType;
        /// <summary>Kind-7 <c>unk1C &lt; 0</c> copied onto action-0x14 burst children on a simultaneous map hit.</summary>
        public bool PendingDetonate;
        public int X, Y, Z;
        public int DirX, DirY, DirZ;
        public int VelX, VelY, VelZ;
        public int Gravity;
        public int BlastRadius;
        public byte SecondaryColumn;
        public int LeashHomeX, LeashHomeZ;
        public int Damage;
        public int ModelId;
        public int? ShooterRecordId;
        public EnemyEntity? ShooterEnemyView;
        public int ShooterViewId;
        public LiveEntity? ShooterEntity;
        public byte Kind;
        /// <summary>The shooter's +0x17 group byte at the launch (gSpawnDirectShot.c:76 / gSpawnLobShot.c:82).</summary>
        public byte Group;
        /// <summary>
        /// The live +0x84 speed word with its acceleration +0xD2, limit word +0xD4 (limit = SpeedWord &lt;&lt; 4)
        /// and pursuit countdown +0xDA (gProjectileInit.c:198-200,237; gGuidedProjectileUpdate.c:441-468).
        /// </summary>
        public int Speed, Accel, SpeedWord;
        public int PursuitState;
        public int Countdown;
        public EnemyEntity? PursuitTarget;
        public int PursuitTargetId;
        /// <summary>Kind-2 <c>+0xD0</c> radial blast word <c>(rawW0E &lt;&lt; 4) &gt;&gt; 8</c> (gSpawnDirectShot.c:110 -> gProjectileInit.c:236 -> gHandleDirectShotProjectile.c:163).</summary>
        public short DirectBlastWord;
        /// <summary>Kind-2 <c>+0xE4</c> mask word (bit 0 = slot flag 0x1000 distance attenuation, gFireEntityWeapon.c:409-413 -> gHandleDirectShotProjectile.c:164).</summary>
        public int DirectMask;
        /// <summary>Kind-2 <c>+0xA6</c> leash halfword <c>(W16 &lt;&lt; 4) &gt;&gt; 8</c> (gProjectileInit.c:234 -> gHandleDirectShotProjectile.c:168).</summary>
        public short LeashWord;
        public byte SlotIndex;
        /// <summary>
        /// D_8009F7A0 when the shot was spawned. gSpawnQueuedEntity.c:57-59 numbers and appends every
        /// entity in one go, so an entity with a higher id lies behind the shot in D_8009FA40.
        /// </summary>
        public int LastOlderId;
        public int Leash;
        public int Age;
        public int HomeX, HomeY, HomeZ;
    }

    private sealed class MuzzleEffect
    {
        public int Column;
        public byte EffectKind;
        public int X, Y, Z;
        public int Age;
    }

    private readonly LevelMap _map;
    private readonly Func<EnemyWorld?>? _armyWorld;
    private readonly Func<EnemyWorld?>? _skyCaptainWorld;

    /// <summary>
    /// func_80047284 handler for this view's fallback <see cref="World"/> (8005F6E8.c:452). The
    /// scene assigns it to the positional mixer hook; when an army world is supplied, that world's
    /// own OnPlaySound (LevelSceneArmy) is the one the scheduler steps against.
    /// </summary>
    public Action<int, int, int, int>? OnPlaySound { get; set; }

    /// <summary>
    /// The creation-sound tail of gSpawnObjectFromTable (gSpawnObjectFromTable.c:424-478) for each
    /// drained spawn the port constructs: (type, soundId11, anchor X, Y, Z). The sound id is the
    /// definition's +0x16 byte (<see cref="SpawnCreationSound.SoundIdOf"/>, 0 when the column has no
    /// record in the spawn's bank); the anchor is the recorded spawn position. The scene binds it
    /// to <see cref="SpawnCreationSound.Emit"/> over its mixer and players.
    /// </summary>
    public Action<int, byte, int, int, int>? OnSpawnCreated { get; set; }

    /// <summary>
    /// The D_800A7040 creation decisions (gSpawnTypeAtOwner / gSpawnObjectFromTable) every drained
    /// spawn goes through: the deferral, the player-distance gate and the child chain. Defaults to
    /// the mission's own table; the scene shares one instance with the player's weapons.
    /// </summary>
    public SpawnTableFactory SpawnFactory { get; set; }

    /// <summary>
    /// Resolves a bolt model id (the attack definition's +0x20 aRSL entry, <see cref="Shot.ModelId"/>)
    /// to its model for the pair test's 3DBB box, as the spawned projectile's coordinate is bound
    /// to its model (gSpawnDirectShot.c:91 -> gProjectileInit -> func_80013BD8 -> gInitModelInstance,
    /// func_80013AF0: radius, height and width of the first 3DBB record). Null or an unresolved id
    /// leaves the shot with a radius/height/width of zero, the null-model branch.
    /// </summary>
    public Func<int, Model?>? ResolveModel { get; set; }

    /// <summary>
    /// gGetViewGroundAnchor(i) for i &lt; gPlayerCount (the (x, z) pairs of D_800A3190) for the
    /// distance gate of gSpawnObjectFromTable.c:299-313. Null uses the player position last handed
    /// to <see cref="Sync"/>.
    /// </summary>
    public Func<IReadOnlyList<(int X, int Z)>>? ViewGroundAnchors { get; set; }
    private (int X, int Z) _syncedPlayer;
    private readonly Dictionary<byte, SpawnTableEntry> _spawnRow0 = new();
    private readonly Dictionary<byte, short> _blastRadiusByKey = new();
    private readonly List<SpawnedTableObject> _created = new();
    private readonly List<UnitBinding> _units = new();
    private readonly List<Shot> _shots = new();
    private readonly List<Shot> _lobShots = new();
    private readonly List<MuzzleEffect> _muzzleEffects = new();
    private readonly EnemyEntity _playerView = new();
    /// <summary>unit.Id -> its view in the army world's candidate table, claimed on first sight.</summary>
    private readonly Dictionary<int, EnemyEntity> _armyViews = new();
    private readonly HashSet<EnemyEntity> _claimedArmyViews = new();

    public LevelEnemyFire(ReadOnlySpan<byte> mission, LevelMap map, AttackDefinitionTable? table = null,
        Func<EnemyWorld?>? armyWorld = null, Func<EnemyWorld?>? skyCaptainWorld = null)
    {
        ArgumentNullException.ThrowIfNull(map);
        _map = map;
        _armyWorld = armyWorld;
        _skyCaptainWorld = skyCaptainWorld;
        // D_800A7040 row 0 (the bank the 8005F6E8.c:432-441 fire tail spawns from): the muzzle
        // effect columns resolve against the mission's standalone tACT spawn-record stream.
        foreach (var entry in EnemySpawnTable.ScanBank(mission, 0))
            _spawnRow0[entry.Column] = entry;
        // Scan tACT type-0x62 entries for def +0x0E (obj->unk02, shifted << 4 into kind-7 +0xB0
        // blast radius by gSpawnLobShot.c:97 -> gInitLinkedProjectile.c:134, and >> 4 into kind-2
        // +0xD0 by gSpawnDirectShot.c:110 -> gProjectileInit.c:236).
        ReadAttackBlastRadii(mission, _blastRadiusByKey);
        SpawnFactory = SpawnTableFactory.FromMission(mission);
        World = new EnemyWorld(0, 64)
        {
            // D_800A2300 is one table per mission: the scene hands its instance over when it has one,
            // so the army world (LevelSceneArmy) and this path search the same definitions.
            Table = table ?? AttackDefinitionLoader.LoadFromMission(mission),
            // func_8005F6E8:289-300 draws its jitter from the mission PRNG; a fixed stream keeps the
            // headless path deterministic, the scene can inject the spawner's generator.
            Random = () => 0u,
        };
        // func_800684AC map ray (8005F6E8.c:328, 398): retail starts at the muzzle the :191
        // transform just produced, not at the actor's +0x5C.
        World.OnTraceMapRay = (actor, target, from) =>
            MechCollision.Ray(
                map,
                new Vec3(from.X, from.Y, from.Z),
                new Vec3(target.Vec5CX, target.Vec5CY, target.Vec5CZ),
                floors: true,
                callerS1: unchecked((int)0x80000000)).Result;
        // func_80017668 part-vertex muzzle (8005F6E8.c:191): the slot's +0x23 part index into the
        // firing unit's own model instance. Linked turrets carry the resolved gun model on their
        // placement; the headless view has no model table for the other unit types, so those fall
        // back to the actor position (the scene binding resolves every model, LevelSceneArmy.cs).
        World.TransformPartVertex = (slot, actor) =>
        {
            var binding = _units.Find(b =>
                ReferenceEquals(b.Unit.AttackSlot, slot) ||
                (b.Unit.LinkedTurret is { } l && ReferenceEquals(l.Slot, slot)));
            return binding is null
                ? (actor.PositionX, actor.PositionY, actor.PositionZ)
                : LevelScene.UnitPartVertex(binding.Unit, slot.Part23, null);
        };
        World.OnPlaySound = (id, x, z, arg) => OnPlaySound?.Invoke(id, x, z, arg);
        World.OnSpawnDirectShot = _ => 1;
        World.OnSpawnLobShotArgs = _ => 1;
        // Types 0x0C and 0x04 of the shipped table spawn tracers / target messages. The headless view
        // only records them; the renderer has no tracer pool yet.
        World.OnSpawnTracerBeam = (_, _, _, _) => 1;
        World.OnTargetMessage = _ => { };
        // The target scripts (flags 0x8000) run in the RPNS VM, which this port does not have.
        World.OnInterpretEntityScript = _ => { };
        _playerView.Id = PlayerViewId;
        _playerView.Mode16 = 1;          // class 1: the type-2 lead solver takes the direct branch
        _playerView.Timer324 = 0;        // 8005F6E8.c:245-249: Tick copies the player's hit flash here
        _playerView.HeadingX = 0;
        _playerView.HeadingY = 0;
        _playerView.HeadingZ = 0;
        _playerView.AltHeadingX = 0;
        _playerView.AltHeadingY = 0;
        _playerView.AltHeadingZ = 0;
    }

    /// <summary>The entity table (D_800A8F90) and the runtime attack definitions (D_800A2300).</summary>
    public EnemyWorld World { get; }

    /// <summary>Number of spawned units that resolved an attack descriptor.</summary>
    public int ArmedUnitCount => _units.Count;

    /// <summary>Direct shots currently in flight.</summary>
    public int ShotCount => _shots.Count;

    /// <summary>Kind-7 enemy lob shots currently in flight (gSpawnLobShot -> func_80036E6C).</summary>
    public int LobShotCount => _lobShots.Count;

    /// <summary>Clears all in-flight direct and lob shots (used by scene-diff tests).</summary>
    internal void ClearShots()
    {
        _shots.Clear();
        _lobShots.Clear();
    }

    /// <summary>
    /// The shots in flight in spawn order as (muzzle X/Y/Z, direction X/Y/Z) pairs: the observable
    /// surface of the delivered func_8005E47C requests (8005F6E8.c:414), whose direction passed the
    /// angle gate against the shooter's live facing (8005F6E8.c:302-320). The muzzle is the shot's
    /// home position, the entity origin the port's func_80017668 part-vertex transform returns.
    /// </summary>
    public IReadOnlyList<(int MuzzleX, int MuzzleY, int MuzzleZ, int DirX, int DirY, int DirZ)> Shots =>
        _shots.Select(s => (s.HomeX, s.HomeY, s.HomeZ, s.DirX, s.DirY, s.DirZ)).ToArray();

    /// <summary>
    /// The shots in flight as draw views: the bolt model is the attack definition's +0x20 aRSL
    /// entry (func_80019BF0-resolved at load, 80060838.c:85-95; gSpawnDirectShot's second argument
    /// at 8005F6E8.c:415), and X/Y/Z is the per-frame position <see cref="Tick"/> integrates.
    /// </summary>
    public IReadOnlyList<EnemyShotView> ShotViews =>
        _shots.Select(s => new EnemyShotView(s.ModelId, s.X, s.Y, s.Z, s.DirX, s.DirY, s.DirZ) { Age = s.Age }).ToArray();

    /// <summary>Kind-7 enemy lob shots currently in flight as draw views.</summary>
    public IReadOnlyList<EnemyShotView> LobShotViews =>
        _lobShots.Select(s => new EnemyShotView(s.ModelId, s.X, s.Y, s.Z, s.DirX, s.DirY, s.DirZ) { Age = s.Age }).ToArray();

    /// <summary>
    /// Live muzzle effects drained from the gSpawnTypeAtOwner fire tail (8005F6E8.c:431-441):
    /// the column is the attack definition's W1B, the position the recorded muzzle (the part-vertex
    /// transform above), and <see cref="EnemyMuzzleEffect.EffectKind"/> the D_800A7040 row-0 kind
    /// of that column. Entries live <see cref="MuzzleEffectLifetime"/> ticks.
    /// </summary>
    public IReadOnlyList<EnemyMuzzleEffect> MuzzleEffects =>
        _muzzleEffects.Select(e => new EnemyMuzzleEffect(e.Column, e.EffectKind, e.X, e.Y, e.Z, e.Age)).ToArray();

    /// <summary>Number of muzzle effects currently alive.</summary>
    public int MuzzleEffectCount => _muzzleEffects.Count;

    /// <summary>Total hits delivered to the player since construction.</summary>
    public int HitsDelivered { get; private set; }

    /// <summary>
    /// Rebuilds the per-unit views of <paramref name="units"/> and the player view. Units are
    /// identified by their stable <see cref="SpawnedCsacUnit.Id"/>; retired units drop out of the
    /// table, exactly like the cull of D_800A8F90 (func_8004DF28).
    /// </summary>
    public void Sync(IReadOnlyList<SpawnedCsacUnit> units, int playerX, int playerY, int playerZ, int playerTeam)
    {
        ArgumentNullException.ThrowIfNull(units);
        _syncedPlayer = (playerX, playerZ);
        // gRetireEntity (func_8004D958.c:59) clears obj +0x08 when an entity retires. The spawned
        // unit's attack-table view carries that same word, so a retired unit must leave the
        // candidate scan (8004E80C.c:115, `o->unk08 <= 0`) and fail the cached slot pair
        // (80060238.c:236-238) - a turret then stops firing at it and re-acquires a live target
        // instead (todo 110). The retired units stay in the spawner's list, so this per-frame
        // pass is where the port clears the word.
        var army = _armyWorld?.Invoke();
        if (army is not null)
        {
            foreach (var unit in units)
            {
                if (!_armyViews.TryGetValue(unit.Id, out var view))
                {
                    view = null;
                    foreach (var candidate in army.Entities)
                    {
                        if (_claimedArmyViews.Contains(candidate)) continue;
                        if (candidate.Word14 != (unit.RecordId & 0xFFFF)
                            || candidate.Type18 != unchecked((byte)unit.Team)) continue;
                        if (candidate.PositionX == unit.X && candidate.PositionZ == unit.Z)
                        {
                            view = candidate;
                            break;
                        }
                        view ??= candidate;
                    }
                    if (view is null) continue;
                    _armyViews[unit.Id] = view;
                    _claimedArmyViews.Add(view);
                }
                if ((unit.Flags & LiveEntity.RetiredFlag) != 0)
                    view.Id = 0;
            }
        }
        var live = new HashSet<int>();
        foreach (var unit in units)
        {
            if (unit.RuntimeId == 0) continue;
            if ((unit.Flags & LiveEntity.RetiredFlag) != 0) continue;
            live.Add(unit.Id);
            var binding = _units.Find(b => b.Unit.Id == unit.Id);
            if (binding is null)
            {
                // The unit's own +0xA0 slot is the single scheduler slot: the army handler installed
                // it at spawn (8002AE54, CsacUnitSpawner.cs:200) and the hover/rail step drives it.
                // A record without a slot has no attack definition to arm, so it stays unbound.
                if (unit.AttackSlot is null) continue;
                var view = new EnemyEntity
                {
                    Id = unit.Id,
                    Team14 = (ushort)unit.Team,
                    Type18 = (byte)unit.Team,
                    Word14 = (ushort)unit.RecordId,
                    State1C = 0,
                    FlagWord24 = 0,
                };
                view.LineOfSightProbe = (self, target) =>
                    MechCollision.Ray(
                        _map,
                        new Vec3(self.Vec5CX, self.Vec5CY, self.Vec5CZ),
                        new Vec3(target.Vec5CX, target.Vec5CY, target.Vec5CZ),
                        floors: false,
                        callerS1: 0).Result == 0;
                binding = new UnitBinding { Unit = unit, View = view };
                _units.Add(binding);
            }

            var v = binding.View;
            v.PositionX = unit.X;
            v.PositionY = unit.Y;
            v.PositionZ = unit.Z;
            v.Vec5CX = unit.X;
            v.Vec5CY = unchecked(unit.Y + AimHeight);
            v.Vec5CZ = unit.Z;
            int dx = unit.DirX, dz = unit.DirZ;
            if (dx == 0 && dz == 0) (dx, dz) = DirectionTo(unit.X, unit.Z, playerX, playerZ);
            v.FacingX = dx; v.FacingY = 0; v.FacingZ = dz;
            v.HeadingX = dx; v.HeadingY = 0; v.HeadingZ = dz;
            v.AltHeadingX = dx; v.AltHeadingY = 0; v.AltHeadingZ = dz;
        }

        // Same +0x08 clear as the army views above: a retired unit's view leaves the table and
        // its cached slot pairs (80060238.c:236-238), so no turret keeps firing at it (todo 110).
        foreach (var b in _units)
            if (!live.Contains(b.Unit.Id))
                b.View.Id = 0;
        _units.RemoveAll(b => !live.Contains(b.Unit.Id));
        _playerView.PositionX = playerX;
        _playerView.PositionY = playerY;
        _playerView.PositionZ = playerZ;
        _playerView.Vec5CX = playerX;
        _playerView.Vec5CY = unchecked(playerY + AimHeight);
        _playerView.Vec5CZ = playerZ;
        _playerView.Type18 = (byte)playerTeam;

        World.Entities.Clear();
        World.Entities.Add(_playerView);
        foreach (var b in _units)
        {
            World.Entities.Add(b.View);
            if (b.Unit.AttackSlot is not { } slot) continue;
            // Keep the scene's existing player-target bridge ahead of the mover-owned step.
            // A valid cached target without 0x4000 fires directly (80060238.c:265-271).
            if (slot.Target18 is null && PlayerMatchesClass(slot))
            {
                slot.Target18 = _playerView;
                slot.Target18Value = PlayerViewId;
            }
        }
    }

    /// <summary>
    /// Steps the armed units' attack slots that no mover drives, flies the direct shots the army
    /// world recorded, and delivers their contacts (800620D8.c:99-100).
    /// </summary>
    public void Tick(int delta, PlayerUnit player, CollisionCoord playerCoord, EntityWorld world,
        IReadOnlyList<(PlayerUnit Player, CollisionCoord Coord)>? additionalPlayers = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        _playerView.Timer324 = player.HitFlash31A;   // 8005F6E8.c:245-249: aim direct while it is set
        // The army world is the shot queue the units already write to: the hover tail steps the unit's
        // +0xA0 slot (800324E0.c:372-373) and the rail handler does the same (800382B4.c:292), both
        // with the scene's OnSpawnDirectShot stub. Delivering those requests here keeps one slot and
        // one queue per unit; the local world is only the fallback for a caller without an army.
        var environment = _armyWorld?.Invoke() ?? World;
        foreach (var b in _units)
        {
            if ((b.Unit.Flags & LiveEntity.RetiredFlag) != 0) continue;
            if (b.Unit.AttackSlot is not { } slot) continue;
            // The mover-driven types step their own slot once per message 6; only a unit without a
            // mover is left for the scene, and its request lands in the same army queue.
            if (!b.Unit.IsMobile) EnemyAttackScheduler.Step(slot, delta, b.View, null, 1, environment);
        }
        DrainRequests(environment, world);
        // The Sky Captain steps its three slots against its own D_800A8F90 view
        // (SkyCaptainSystem.AttackEnv, SkyCaptainSystem.StepSlot) but fires through the same
        // func_8005F6E8 tail, so its shot and impact requests queue there instead of on the army
        // world. Draining both keeps one shot list and one contact pass per level.
        if (_skyCaptainWorld?.Invoke() is { } captain && !ReferenceEquals(captain, environment))
            DrainRequests(captain, world);
        for (int i = _muzzleEffects.Count - 1; i >= 0; i--)
        {
            var effect = _muzzleEffects[i];
            effect.Age += delta;
            if (effect.Age > MuzzleEffectLifetime) _muzzleEffects.RemoveAt(i);
        }
        AdvanceShots(delta, player, playerCoord, world, environment, additionalPlayers);
    }

    private bool PlayerMatchesClass(AttackSlot slot) => slot.TargetClass06 switch
    {
        1 => _playerView.Mode16 == slot.Value08,
        2 => _playerView.Team14 == (ushort)slot.Value08,
        3 => _playerView.Type17 == (byte)slot.Value08,
        4 => _playerView.Type18 == slot.Value08,
        5 => (1 << _playerView.Type18 & slot.Value08) != 0,
        _ => false,
    };

    /// <summary>
    /// Turns the func_8005F6E8 effects one attack world queued into live scene effects: the
    /// func_8005E47C direct shots (8005F6E8.c:414-416) become flying <see cref="_shots"/>, and the
    /// gSpawnTypeAtOwner fire tail (8005F6E8.c:431-448) becomes muzzle effects. With a null
    /// owner-ret the recorded position is the muzzle the shot left from; the owner-attached branch
    /// (ret != 0) carries no position in this port - the scene's shot stub returns 0 - so only the
    /// position branch is drawn.
    /// </summary>
    private void DrainRequests(EnemyWorld environment, EntityWorld world)
    {
        if (environment.DirectShots.Count > 0)
        {
            foreach (var args in environment.DirectShots)
                SpawnShot(args, ResolveShooterEntity(args.Slot, args.ShooterRecordId, world), world.IdCounter);
            environment.DirectShots.Clear();
        }
        if (environment.LobShotRequests.Count > 0)
        {
            foreach (var args in environment.LobShotRequests)
                SpawnLobShot(args, ResolveShooterEntity(args.Slot, args.ShooterRecordId, world), world.IdCounter);
            environment.LobShotRequests.Clear();
        }
        if (environment.TypeAtOwnerSpawns.Count > 0)
        {
            var anchors = ViewGroundAnchors?.Invoke() ?? new[] { _syncedPlayer };
            foreach (var spawn in environment.TypeAtOwnerSpawns)
            {
                if (spawn.Position is not { Length: >= 3 }) continue;
                // gSpawnTypeAtOwner.c:81-94 and gSpawnObjectFromTable: an empty cell, a deferred cell,
                // the player-distance gate or a kind without constructor create no object, so neither
                // the effect nor its creation sound exists.
                _created.Clear();
                var position = (spawn.Position[0], spawn.Position[1], spawn.Position[2]);
                var outcome = SpawnFactory.SpawnTypeAtOwner((byte)spawn.Column, spawn.Row,
                    position, anchors, _created, spawn.OwnedByEntity ? position : null, anchorNode: spawn.Anchor);
                // The only request with a node comes from gRetirePlayerUnit.c:99; :102-103 changes the
                // owner's id word right after it, so the frame's gSyncAttachedNodes detaches the node.
                if (spawn.Anchor is { } node) SpawnFactory.DetachAnchorOwner(node, (byte)spawn.Column, spawn.Row);
                if (!SpawnTableFactory.IsCreated(outcome)) continue;
                _spawnRow0.TryGetValue((byte)spawn.Column, out var record);
                _muzzleEffects.Add(new MuzzleEffect
                {
                    Column = spawn.Column,
                    EffectKind = record?.Kind ?? 0,
                    X = spawn.Position[0],
                    Y = spawn.Position[1],
                    Z = spawn.Position[2],
                    Age = 0,
                });
                // gSpawnObjectFromTable.c:424-478. Both drained shapes anchor on the recorded
                // position: the enemy tail's parent block carries no 0x40 holder bit
                // (gFireEntityWeapon.c:439 objBuf[0x59] = 4, :446 objBuf[0x49] = 5), so the sound
                // takes the object's matrix translation, which gCreateModelNode copied from that
                // position; the player's spawns pass the player entity as owner, whose holder
                // target is entity + 0x28 and whose +0x50 x/z is the recorded unit position. The child
                // chain (gSpawnObjectFromTable.c:486-502) keeps the same parent, so its objects play
                // at the same anchor, each after its parent.
                foreach (var created in _created)
                    OnSpawnCreated?.Invoke(created.Type, created.SoundId,
                        spawn.Position[0], spawn.Position[1], spawn.Position[2]);
            }
            environment.TypeAtOwnerSpawns.Clear();
        }
    }

    /// <summary>
    /// Resolves the live entity that fired: gSpawnDirectShot.c:76 / gSpawnLobShot.c:82 copies
    /// <c>ent-&gt;unk17</c> into the projectile's source block, and gSpawnLobShot.c:105 ->
    /// gInitLinkedProjectile.c:137 stores <c>ent</c> at <c>unkC0</c> for message-10 filtering and
    /// message-4 radial blast source attribution (<c>gUpdateLinkedDamageSource.c:63</c>).
    /// </summary>
    private static LiveEntity? ResolveShooterEntity(AttackSlot slot, int? shooterRecordId, EntityWorld world)
    {
        foreach (var entity in world.Units)
        {
            bool fired = entity switch
            {
                SpawnedCsacUnit unit => ReferenceEquals(unit.AttackSlot, slot)
                    || ReferenceEquals(unit.LinkedTurret?.Slot, slot)
                    || ReferenceEquals(unit.LinkedProp?.Slot, slot),
                CactLinkedPropBase prop => ReferenceEquals(prop.Placement.Slot, slot),
                CactClassFiveEntity carrier => ReferenceEquals(carrier.ArmyHandler?.Slot, slot),
                MountedCarrierChildEntity part => ReferenceEquals(part.Attack?.Slot, slot),
                CaptureObjective outpost => ReferenceEquals(outpost.Slot, slot),
                _ => false,
            };
            if (fired) return entity;
        }
        foreach (var entity in world.ExtraRadialRecipients)
            if (entity.RecordId == shooterRecordId) return entity;
        return null;
    }

    private static void ReadAttackBlastRadii(ReadOnlySpan<byte> data, Dictionary<byte, short> dst)
    {
        const uint tact = 0x74414354;
        for (int p = 0; p + 12 <= data.Length; p += 4)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(p, 4)) != tact) continue;
            int length = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(p + 4, 4));
            if (length < 0x14 + 0x20 || p + length > data.Length) continue;
            if (data[p + 8 + 4] != 0x62) continue;
            int e = p + 8 + 0x14;
            dst.TryAdd(data[e], BinaryPrimitives.ReadInt16LittleEndian(data.Slice(e + 0x0E, 2)));
        }
    }

    private void SpawnLobShot(LobSpawnArgs args, LiveEntity? shooterEntity, int lastOlderId)
    {
        // gSpawnLobShot.c:110-113: lift pos.Y by model frame-0 radius << 4 in place before copying
        // args.position and running gSolveLobVector(obj->unk06 << 4, &sub, pos, a6, obj->unk0A << 4).
        int lift = ResolveModel?.Invoke(args.Def.ResolvedW20) is { } model ? LevelWeapons.LaunchLift(model) : 0;
        int[] lifted = { args.MuzzleX, unchecked(args.MuzzleY + lift), args.MuzzleZ };
        int gravity = unchecked((short)args.Def.W16) << 4;
        int[] velocity = LobMotion.Solve(
            unchecked((short)args.Def.W12) << 4,
            lifted,
            new[] { args.TargetX, args.TargetY, args.TargetZ },
            gravity);
        var dir = new[] { velocity[0], velocity[1], velocity[2] };
        int speed = MechMath.VectorLength3D(dir[0], dir[1], dir[2]) / 300;
        MechMath.Normalize(dir);
        short rawW0E = _blastRadiusByKey.TryGetValue(args.Def.Key, out var r) ? r : (short)0;
        _lobShots.Add(new Shot
        {
            IsLob = true,
            ActionType = args.ShotType,
            X = lifted[0],
            Y = lifted[1],
            Z = lifted[2],
            HomeX = lifted[0],
            HomeY = lifted[1],
            HomeZ = lifted[2],
            LeashHomeX = args.Shooter.Vec5CX,
            LeashHomeZ = args.Shooter.Vec5CZ,
            VelX = velocity[0],
            VelY = velocity[1],
            VelZ = velocity[2],
            DirX = dir[0],
            DirY = dir[1],
            DirZ = dir[2],
            Gravity = gravity,
            BlastRadius = rawW0E << 4,
            SecondaryColumn = args.Column,
            Speed = speed,
            Damage = args.Def.W0C,
            ModelId = args.Def.ResolvedW20,
            ShooterRecordId = args.ShooterRecordId,
            ShooterEnemyView = args.Shooter,
            ShooterViewId = args.Shooter.Id,
            ShooterEntity = shooterEntity,
            Kind = args.Kind,
            Group = shooterEntity?.Group17 ?? 0,
            SlotIndex = (byte)args.Def.W1A,
            Leash = 0x58000,
            LastOlderId = lastOlderId,
        });
    }

    private void SpawnShot(DirectSpawnArgs args, LiveEntity? shooterEntity, int lastOlderId)
    {
        int speedWord = unchecked((short)args.Def.W12);
        int accel = unchecked((short)args.Def.W14);
        int speed = accel != 0 ? speedWord << 1 : speedWord << 4;   // gSpawnDirectShot.c:92-99
        int leash = unchecked((short)args.Def.W16) << 4;
        short leashWord = unchecked((short)(leash >> 8));           // gProjectileInit.c:234: unkA6 = unk3C >> 8
        short rawW0E = _blastRadiusByKey.TryGetValue(args.Def.Key, out var r) ? r : (short)0;
        short directBlastWord = unchecked((short)((rawW0E << 4) >> 8)); // gSpawnDirectShot.c:110 -> gProjectileInit.c:236: unkD0 = (obj->unk02 << 4) >> 8
        // gSpawnDirectShot.c:108-109 sets unk30=1 iff target != 0; gProjectileInit.c:187,218-220
        // copies unkE0=unk30 and promotes class 0x13 with live target from state 1 to state 2 climb.
        int pursuitState = args.Target is not null ? (args.ShotType == 0x13 ? 2 : 1) : 0;
        _shots.Add(new Shot
        {
            ActionType = (byte)args.ShotType,
            X = args.MuzzleX,
            Y = args.MuzzleY,
            Z = args.MuzzleZ,
            DirX = args.AimX,
            DirY = args.AimY,
            DirZ = args.AimZ,
            Speed = speed,
            Accel = accel,
            SpeedWord = speedWord,
            PursuitState = pursuitState,
            Countdown = ShotMotion.DecayCountdownStart,
            PursuitTarget = args.Target,
            PursuitTargetId = args.Target?.Id ?? 0,
            DirectBlastWord = directBlastWord,
            DirectMask = args.Mask,
            LeashWord = leashWord,
            Damage = args.Def.W0C,                                  // weapon obj+0x00, 8005F6E8.c:414
            // The kind-2 projectile's own model: the definition's +0x20 aRSL entry resolved at
            // load (80060838.c:85-95), passed to gSpawnDirectShot as its second argument
            // (8005F6E8.c:415) and drawn while the shot flies.
            ModelId = args.Def.ResolvedW20,
            ShooterRecordId = args.ShooterRecordId,
            ShooterEntity = shooterEntity,
            Kind = args.Kind,
            Group = shooterEntity?.Group17 ?? 0,
            SlotIndex = (byte)args.Def.W1A,
            HomeX = args.MuzzleX, HomeY = args.MuzzleY, HomeZ = args.MuzzleZ,
            Leash = leash > 0 ? leash & ~0xFF : int.MaxValue,
            LastOlderId = lastOlderId,
        });
    }

    private void AdvanceShots(int delta, PlayerUnit player, CollisionCoord playerCoord, EntityWorld world,
        EnemyWorld environment, IReadOnlyList<(PlayerUnit Player, CollisionCoord Coord)>? additionalPlayers)
    {
        if (_shots.Count == 0 && _lobShots.Count == 0) return;
        var active = world.Active.ToArray();
        for (int i = _shots.Count - 1; i >= 0; i--)
        {
            var shot = _shots[i];
            shot.Age += delta;
            // gGuidedProjectileUpdate.c:348-352: drop stale shooter link unkC8 when retired.
            if (shot.ShooterEntity is { RuntimeId: 0 } shooterEntity
                && !world.ExtraRadialRecipients.Contains(shooterEntity))
            {
                shot.ShooterEntity = null;
            }
            // gGuidedProjectileUpdate skips motion once message 11 marked it dead;
            // deferred message 4 runs before the following pair sweep.
            if (shot.PendingDetonate)
            {
                DetonateDirectShot(shot, world);
                _shots.RemoveAt(i);
                continue;
            }
            // gGuidedProjectileUpdate.c:354-357,434-436: check octagonal distance against quantized
            // home << 8 before entering the movement block; expiry sets unk1C = -1 (deferred msg 4).
            int homeX = unchecked((short)(shot.HomeX >> 8)) << 8;
            int homeY = unchecked((short)(shot.HomeY >> 8)) << 8;
            int homeZ = unchecked((short)(shot.HomeZ >> 8)) << 8;
            int leashDist = Octagonal(shot.X - homeX, shot.Y - homeY, shot.Z - homeZ);
            if (leashDist > shot.Leash)
            {
                DetonateDirectShot(shot, world);
                _shots.RemoveAt(i);
                continue;
            }
            // gGuidedProjectileUpdate.c:437: snapshot pre-step position into unkA8..unkB0 before
            // movement for the map-ray segment and below-ground midpoint average at :536-550.
            int prevX = shot.X, prevY = shot.Y, prevZ = shot.Z;
            // gGuidedProjectileUpdate.c:441-450: accelerate live Speed toward SpeedWord << 4, then
            // take step distance = delta * Speed once before any state-1/3 speed halving.
            shot.Speed = ShotMotion.AdvanceSpeed(shot.Speed, shot.SpeedWord << 4, shot.Accel, delta);
            int distance = unchecked(delta * shot.Speed);
            bool decayKilled = false;
            switch (shot.PursuitState)
            {
                case 2: // gGuidedProjectileUpdate.c:453-458: climb state (action 0x13)
                    if (unchecked(shot.Y - homeY) >= 0x4001)
                        shot.PursuitState = 1;
                    shot.DirY = unchecked(shot.DirY * 3 + 0x18000) / 4;
                    var climbDir = new[] { shot.DirX, shot.DirY, shot.DirZ };
                    MechMath.Normalize(climbDir);
                    shot.DirX = climbDir[0];
                    shot.DirY = climbDir[1];
                    shot.DirZ = climbDir[2];
                    break;
                case 1:
                case 3: // gGuidedProjectileUpdate.c:459-515: decay countdown + target pursuit
                    decayKilled = !ShotMotion.DecaySpeed(ref shot.Speed, ref shot.SpeedWord, ref shot.Countdown, delta);
                    if (shot.PursuitTarget is { } target && target.Id > 0 && target.Id == shot.PursuitTargetId)
                    {
                        // The target is fixed at spawn and its id must still match the saved id.
                        // Shipped direct-shot definitions contain no action 0x12/0x15 re-acquisition.
                        var toAim = new[]
                        {
                            unchecked(target.Vec5CX - shot.X),
                            unchecked(target.Vec5CY - shot.Y),
                            unchecked(target.Vec5CZ - shot.Z),
                        };
                        int remaining = MechMath.NormalizeGetLength(toAim);
                        if (remaining <= 0x7FFF && ((target.Mode16 == 1 && target.Timer324 > 0)
                            || (target.Mode16 == 0x12 && target.TimerB4Sub324 > 0)))
                        {
                            shot.PursuitState = 0;
                        }
                        if (shot.PursuitState == 3)
                        {
                            toAim[1] = unchecked(toAim[1] + 0xA000);
                            remaining = MechMath.NormalizeGetLength(toAim);
                        }
                        if (distance >= remaining)
                        {
                            distance = remaining;
                            if (distance < 8)
                            {
                                shot.PursuitState = 0;
                            }
                            else
                            {
                                shot.DirX = toAim[0];
                                shot.DirY = toAim[1];
                                shot.DirZ = toAim[2];
                            }
                        }
                        else
                        {
                            var dir = new[] { shot.DirX, shot.DirY, shot.DirZ };
                            MechMath.EaseVectorQuarter(toAim, dir);
                            MechMath.Normalize(dir);
                            shot.DirX = dir[0];
                            shot.DirY = dir[1];
                            shot.DirZ = dir[2];
                        }
                    }
                    else
                    {
                        shot.PursuitState = 0;
                    }
                    break;
            }
            // gGuidedProjectileUpdate.c:522-523: single gVectorAddScaled integration.
            shot.X = unchecked(shot.X + (int)(((long)shot.DirX * distance) >> 16));
            shot.Y = unchecked(shot.Y + (int)(((long)shot.DirY * distance) >> 16));
            shot.Z = unchecked(shot.Z + (int)(((long)shot.DirZ * distance) >> 16));
            // gGuidedProjectileUpdate.c:536-550: per-step map-ray collision (floors = 0) snapping
            // to sp50, else ground-height check pulling position halfway back to unkA8..unkB0.
            bool mapClipped = false;
            var ray = MechCollision.Ray(
                _map,
                new Vec3(prevX, prevY, prevZ),
                new Vec3(shot.X, shot.Y, shot.Z),
                floors: false,
                callerS1: 0);
            if (ray.Result != 0)
            {
                mapClipped = true;
                if (ray.Hit is { } hitPos)
                {
                    shot.X = hitPos.X;
                    shot.Y = hitPos.Y;
                    shot.Z = hitPos.Z;
                }
            }
            else
            {
                int ground = LevelGround.Height(_map, shot.X, shot.Y, shot.Z, out _);
                if (shot.Y < ground)
                {
                    mapClipped = true;
                    shot.X = unchecked(shot.X + prevX) >> 1;
                    shot.Y = unchecked(shot.Y + prevY) >> 1;
                    shot.Z = unchecked(shot.Z + prevZ) >> 1;
                }
            }
            // gProcessDeferredEntityUpdates handles message 4 before the collision grid is built.
            if (decayKilled || mapClipped)
            {
                DetonateDirectShot(shot, world);
                _shots.RemoveAt(i);
                continue;
            }
            // The bolt's own pair coordinate: the 3DBB box of its model at the shot's position with
            // the flight basis of its direction (the player-weapon path's shot coordinate,
            // LevelScene.DeliverShotContacts), so gTestPartPairHit can test both models' parts.
            CollisionCoord shotCoord = ResolveModel?.Invoke(shot.ModelId) is { } boltModel
                ? CollisionCoord.FromModel(shot.X, shot.Y, shot.Z, boltModel, basis: ShotMotion.FlightBasis(new[] { shot.DirX, shot.DirY, shot.DirZ }))
                : new CollisionCoord(shot.X, shot.Y, shot.Z, 0, 0, 0);
            bool hit = DeliverContacts(shot, shotCoord, player, playerCoord, world, active, additionalPlayers);
            // gHandleDirectShotProjectile.c:144-156 marks contact negative without retiring it;
            // gRunSoloSessionFrame.c:180-192 / gRunSessionFrame.c:228-235 run deferred message 4
            // (gProcessDeferredEntityUpdates.c:54-60) before the next frame's pair sweep.
            if (hit)
                shot.PendingDetonate = true;
            else if (shot.Leash == int.MaxValue && shot.Age > 0x5DC)
            {
                // Port fallback for an unbounded leash; bounded shots use the pre-move check above
                // (gGuidedProjectileUpdate.c:354-357,434-436), not a post-contact age cutoff.
                _shots.RemoveAt(i);
            }
        }
        List<Shot>? burstChildren = null;
        for (int i = _lobShots.Count - 1; i >= 0; i--)
        {
            var lob = _lobShots[i];
            lob.Age += delta;
            AdvanceLobShot(i, lob, delta, player, playerCoord, world, active, environment, additionalPlayers, ref burstChildren);
        }
        if (burstChildren is not null)
            _lobShots.AddRange(burstChildren);
    }

    /// <summary>
    /// Kind-2 message 4 (<c>gHandleDirectShotProjectile.c:163-174</c>, asm <c>0x80036824-0x8003690C</c>):
    /// when <c>self->unkD0 &gt; 0</c> (<c>(rawW0E &lt;&lt; 4) &gt;&gt; 8</c>), optionally attenuates
    /// <c>self->unk1A</c> by distance from quantized home (<c>unkA0..A4 &lt;&lt; 8</c>) over
    /// <c>unkA6</c> when <c>unkE4 &amp; 1</c> is set, and calls
    /// <c>gApplyRadialContactDamage(pos, amount, unkD0 &lt;&lt; 8, unkC8)</c> for positive amount.
    /// A player below zero health gets no message 4 here: the players precede every projectile in
    /// D_800A8F90, so gProcessDeferredEntityUpdates.c:54-60 reaches them on the next frame's walk
    /// (<c>LevelScene.QueueLethalPlayerTransitions</c>).
    /// </summary>
    private static void DetonateDirectShot(Shot shot, EntityWorld world)
    {
        if (shot.DirectBlastWord <= 0) return;
        short baseDamage = unchecked((short)shot.Damage);
        short amount;
        if ((shot.DirectMask & 1) != 0 && shot.LeashWord != 0)
        {
            int hx = unchecked((short)(shot.HomeX >> 8)) << 8;
            int hy = unchecked((short)(shot.HomeY >> 8)) << 8;
            int hz = unchecked((short)(shot.HomeZ >> 8)) << 8;
            int vx = unchecked(hx - shot.X);
            int vy = unchecked(hy - shot.Y);
            int vz = unchecked(hz - shot.Z);
            int dist8 = (MechMath.Sqrt12(MechMath.SumSquares3(vx, vy, vz)) << 2) >> 8;
            amount = unchecked((short)(baseDamage - (dist8 * baseDamage) / shot.LeashWord));
        }
        else
        {
            amount = baseDamage;
        }
        if (amount <= 0) return;
        bool shooterLive = shot.ShooterEntity is { } se
            && (se.RuntimeId > 0 || world.ExtraRadialRecipients.Contains(se));
        uint sourceWord = shooterLive ? (uint)(shot.ShooterRecordId ?? 0) : 0u;
        LiveEntity? source = shooterLive ? shot.ShooterEntity : null;
        RadialContactDamage.Apply(world, new[] { shot.X, shot.Y, shot.Z },
            amount, shot.DirectBlastWord << 8, sourceWord, source);
    }

    /// <summary>
    /// Kind-7 lob tick (<c>func_80036E6C</c> message 6 via <c>jtbl_80011380</c> ->
    /// <c>gStepBurstProjectileMotion.c:121-178</c>, basis selection <c>gHandleProjectileMsg.c:146-160</c>,
    /// and message-4 detonation <c>gUpdateLinkedDamageSource.c:62-64</c>).
    /// </summary>
    private void AdvanceLobShot(int index, Shot shot, int delta, PlayerUnit player, CollisionCoord playerCoord,
        EntityWorld world, LiveEntity[] active, EnemyWorld environment,
        IReadOnlyList<(PlayerUnit Player, CollisionCoord Coord)>? additionalPlayers, ref List<Shot>? burstChildren)
    {
        // gStepBurstProjectileMotion.c:131-133: drop stale shooter link unkC0 when its +0x08 id changed.
        if (shot.ShooterEnemyView is not null && shot.ShooterEnemyView.Id != shot.ShooterViewId)
        {
            shot.ShooterEnemyView = null;
            shot.ShooterEntity = null;
        }
        if (shot.ShooterEntity is { RuntimeId: 0 } shooterEntity
            && !world.ExtraRadialRecipients.Contains(shooterEntity))
        {
            shot.ShooterEntity = null;
            shot.ShooterEnemyView = null;
        }

        // gStepBurstProjectileMotion.c:136-141: downward bias with apex crossing detection.
        int oldVy = shot.VelY;
        int newVy = unchecked(oldVy - (shot.Gravity * delta) / 300);
        shot.VelY = newVy;
        bool crossedZero = oldVy >= 0 && newVy < 0;

        // gStepBurstProjectileMotion.c:143-149: swept move by delta * 218 with floor-testing ray;
        // a map hit refuses the step (keeps pre-step position) and marks unk1C = -1.
        int stepScale = unchecked(delta * 218);
        int nextX = unchecked(shot.X + (int)(((long)shot.VelX * stepScale) >> 16));
        int nextY = unchecked(shot.Y + (int)(((long)shot.VelY * stepScale) >> 16));
        int nextZ = unchecked(shot.Z + (int)(((long)shot.VelZ * stepScale) >> 16));
        bool mapHit = MechCollision.Ray(_map,
            new Vec3(shot.X, shot.Y, shot.Z),
            new Vec3(nextX, nextY, nextZ),
            floors: true, callerS1: 0).Result != 0;
        if (!mapHit)
        {
            shot.X = nextX;
            shot.Y = nextY;
            shot.Z = nextZ;
        }

        // gStepBurstProjectileMotion.c:151-153: refresh direction and speed = len / 300.
        var dir = new[] { shot.VelX, shot.VelY, shot.VelZ };
        shot.Speed = MechMath.VectorLength3D(dir[0], dir[1], dir[2]) / 300;
        MechMath.Normalize(dir);
        shot.DirX = dir[0];
        shot.DirY = dir[1];
        shot.DirZ = dir[2];

        // gStepBurstProjectileMotion.c:155-177 + gAllocAndLinkEntity.c + gRunSessionFrame.c:224-232:
        // action 0x14 (20) allocates four class-4 children onto D_8009FA40 when vertical motion
        // crosses from >= 0 to < 0, copying *self (including live unkC0 link, unk78/unk84, and
        // unk1C = -1 if mapHit already set it). Because D_800A8F90 was built before message 6,
        // the children are admitted on the NEXT frame, where they run message 6, check their own
        // 0x58000 leash, and then receive deferred message 4 in gProcessDeferredEntityUpdates if
        // PendingDetonate (unk1C < 0) was copied or triggered.
        if (shot.ActionType == 20 && crossedZero)
        {
            burstChildren ??= new List<Shot>(4);
            var rng = environment.Random;
            for (int c = 0; c < 4; c++)
            {
                int vx = unchecked(shot.VelX + ((c & 1) != 0 ? 0x2000 : -0x2000) + ((int)(rng() & 0x3FFF) - 0x2000));
                int vy = unchecked(shot.VelY - ((int)(rng() & 0x1FFF) + (c << 13)));
                int vz = unchecked(shot.VelZ + ((c & 2) != 0 ? 0x2000 : -0x2000) + ((int)(rng() & 0x3FFF) - 0x2000));
                burstChildren.Add(new Shot
                {
                    IsLob = true,
                    ActionType = 4,
                    PendingDetonate = shot.PendingDetonate || mapHit,
                    X = shot.X,
                    Y = shot.Y,
                    Z = shot.Z,
                    HomeX = shot.X,
                    HomeY = shot.Y,
                    HomeZ = shot.Z,
                    LeashHomeX = shot.LeashHomeX,
                    LeashHomeZ = shot.LeashHomeZ,
                    VelX = vx,
                    VelY = vy,
                    VelZ = vz,
                    DirX = shot.DirX,
                    DirY = shot.DirY,
                    DirZ = shot.DirZ,
                    Gravity = shot.Gravity,
                    BlastRadius = shot.BlastRadius,
                    SecondaryColumn = shot.SecondaryColumn,
                    Speed = shot.Speed,
                    Damage = shot.Damage,
                    ModelId = shot.ModelId,
                    ShooterRecordId = shot.ShooterRecordId,
                    ShooterEnemyView = shot.ShooterEnemyView,
                    ShooterViewId = shot.ShooterViewId,
                    ShooterEntity = shot.ShooterEntity,
                    Kind = shot.Kind,
                    Group = shot.Group,
                    SlotIndex = shot.SlotIndex,
                    Leash = shot.Leash,
                    LastOlderId = world.IdCounter, // gAllocAndLinkEntity.c numbers and appends the child
                });
            }
        }

        // gHandleProjectileMsg.c:158-160: planar distance > 0x58000 from unkC8 calls gRetireEntity
        // directly inside message 6, zeroing +0x08 so neither pair collision nor message-4 blast runs.
        bool leashExpired = EnemyMath.ApproxDistanceXz(
            new[] { shot.X, shot.Y, shot.Z }, new[] { shot.LeashHomeX, 0, shot.LeashHomeZ }) > 0x58000;
        if (leashExpired)
        {
            _lobShots.RemoveAt(index);
            return;
        }

        // Message 6 runs even when an earlier pair sweep set unk1C negative. Message 4
        // then retires the projectile before the grid can deliver another contact.
        if (shot.PendingDetonate || mapHit)
        {
            DetonateLob(shot, world);
            _lobShots.RemoveAt(index);
            return;
        }

        // gHandleProjectileMsg.c:146-157: near-z basis choice for pair test.
        int[] basis = Math.Abs(shot.DirX) + Math.Abs(shot.DirY) < 0x10
            ? ShotMotion.FlightBasisYZ(dir)
            : ShotMotion.FlightBasis(dir);
        CollisionCoord shotCoord = ResolveModel?.Invoke(shot.ModelId) is { } lobModel
            ? CollisionCoord.FromModel(shot.X, shot.Y, shot.Z, lobModel, basis: basis)
            : new CollisionCoord(shot.X, shot.Y, shot.Z, 0, 0, 0);
        if (DeliverContacts(shot, shotCoord, player, playerCoord, world, active, additionalPlayers))
            shot.PendingDetonate = true;
    }

    /// <summary>
    /// Kind-7 message 4 (<c>jtbl_80011380</c> -> 0x80036FCC -> <c>gUpdateLinkedDamageSource.c:62-64</c>):
    /// calls <c>gApplyRadialContactDamage(self->unk50, self->unk1A, self->unkB0, self->unkC0)</c>
    /// when <c>unkB0 &gt; 0</c>, passing the shooter entity's <c>+0x14</c> (without the projectile's
    /// <c>0x8000</c> bit) and <c>unkC0</c>, or <c>0/null</c> once the shooter retired.
    /// </summary>
    private static void DetonateLob(Shot shot, EntityWorld world)
    {
        if (shot.BlastRadius <= 0) return;
        bool shooterLive = shot.ShooterEnemyView is not null;
        uint sourceWord = shooterLive ? (uint)(shot.ShooterRecordId ?? 0) : 0u;
        LiveEntity? source = shooterLive ? shot.ShooterEntity : null;
        RadialContactDamage.Apply(world, new[] { shot.X, shot.Y, shot.Z },
            unchecked((short)shot.Damage), shot.BlastRadius, sourceWord, source);
    }

    private bool DeliverContacts(Shot shot, CollisionCoord shotCoord, PlayerUnit player,
        CollisionCoord playerCoord, EntityWorld world, LiveEntity[] active,
        IReadOnlyList<(PlayerUnit Player, CollisionCoord Coord)>? additionalPlayers)
    {
        // Retail cell-grid producers (gBuildSingleViewObjectGrid.c:150-160 and
        // gBuildDualViewObjectListsAndGrid.c:270-290) walk D_800A8F90 front-to-back and
        // head-prepend (LIFO) each entry into its cell bucket, so gProcessCellCollisionPairs.c:39-58
        // visits a bucket newest first with the newer entity of each pair as a: an entity spawned
        // after the projectile is a, and the projectile is a against everything older. The order is
        // runtime-spawned active entities first, then players in reverse slot order, with each
        // player BEFORE its companion (since gSpawnQueuedEntity.c:54-59 appends companion before
        // player in D_800A8F90). The port treats all candidates as one cell; a pair across two
        // cells is ordered by cell position instead (gSweepCollisionGridPairs.c). Both player and
        // companion supply 0x200 (gInitPlayerUnit.c:204, gInitCompanionEntity.c:99), and
        // scheduler-fired direct shots lack +0x24 bit 0x40 (gFireEntityWeapon.c:193-199;
        // gSpawnDirectShot.c:85-87), so message 11 reaches both.
        ProjectileContact? contact = null;
        bool spawned = false;

        bool EntityAccepts(LiveEntity entity) => (entity.Flags & LiveEntity.PairGateFlag) == 0
            || entity.HandleMessage(10, world, contact ??= CreateContact(shot, shotCoord)) != 0;

        bool OfferEntity(LiveEntity entity, CollisionCoord coord, bool requireRuntimeId)
        {
            // gBuildSingleViewObjectGrid.c:99,136: skip entries with id <= 0 or flag 4.
            if ((requireRuntimeId && entity.RuntimeId <= 0) || (entity.Flags & 4) != 0)
                return false;
            // Players and companions precede every shot in the list; their id may carry DeadIdBit.
            bool entityFirst = entity is not (PlayerUnit or PlayerCompanionEntity)
                && entity.RuntimeId > shot.LastOlderId;
            // gProcessCellCollisionPairs.c:50-52: message 10 to a, then to b. Either veto skips the
            // pair without spawning the contact or consuming the shot.
            bool accepted = entityFirst
                ? EntityAccepts(entity) && PassesShotGate(shot, entity)
                : PassesShotGate(shot, entity) && EntityAccepts(entity);
            if (!accepted) return false;
            // gTestEntityPairCollision.c:91-95: coarse distance/height slab, then gTestPartPairHit.
            if (!EntityPairCollision.ReachesPartTest(coord, shotCoord) ||
                EntityPairCollision.PartHitMask(coord, shotCoord) == 0)
                return false;

            contact ??= CreateContact(shot, shotCoord);
            // Spawn the contact once before message 11 so it carries a live RuntimeId (+0x08) for
            // gApplyEntityBaseDamage.c:120 and gApplyPlayerHitDamage.c:84-86 (+0x8C kill-credit word).
            if (!spawned)
            {
                world.Spawn(contact);
                spawned = true;
            }
            // gTestEntityPairCollision.c:98-100: message 11 to a, then to b. The projectile's own
            // message 11 sets val1c = -1 without clearing id or setting flag 4, so the shot stays in
            // the cell loop for any remaining overlap such as the companion. An entity newer than
            // the projectile runs first and still reads the live val1c. Message 4 is NOT sent here:
            // retail defers it to gProcessDeferredEntityUpdates (8004CE04.c:54-60) on the next frame.
            if (entityFirst) entity.HandleMessage(11, world, contact);
            contact.HandleMessage(11, world, entity);
            if (!entityFirst) entity.HandleMessage(11, world, contact);
            if (entity is PlayerUnit or PlayerCompanionEntity) HitsDelivered++;
            return true;
        }

        // 1. Active entities and Sky Captain extra radial recipients in reverse (LIFO) order.
        var extras = world.ExtraRadialRecipients;
        for (int i = extras.Count - 1; i >= 0; i--)
        {
            var entity = extras[i];
            if (entity is PlayerUnit or PlayerCompanionEntity || entity.PairCoord is not { } coord) continue;
            OfferEntity(entity, coord, requireRuntimeId: false);
        }
        for (int i = active.Length - 1; i >= 0; i--)
        {
            var entity = active[i];
            if (entity is PlayerUnit or PlayerCompanionEntity || entity.PairCoord is not { } coord) continue;
            OfferEntity(entity, coord, requireRuntimeId: true);
        }

        // 2. Players in reverse slot order, each player BEFORE its companion (LIFO of companion -> player).
        void OfferPlayerAndCompanion(PlayerUnit targetPlayer, CollisionCoord targetCoord)
        {
            OfferEntity(targetPlayer, targetCoord, requireRuntimeId: true);
            if (targetPlayer.ChildDC is PlayerCompanionEntity companion && companion.PairCoord is { } companionCoord)
                OfferEntity(companion, companionCoord, requireRuntimeId: true);
        }

        if (additionalPlayers is not null)
        {
            for (int i = additionalPlayers.Count - 1; i >= 0; i--)
            {
                var (extraPlayer, extraCoord) = additionalPlayers[i];
                if (!ReferenceEquals(extraPlayer, player))
                    OfferPlayerAndCompanion(extraPlayer, extraCoord);
            }
        }
        OfferPlayerAndCompanion(player, playerCoord);

        return spawned;
    }

    private static bool PassesShotGate(Shot shot, LiveEntity target)
    {
        // Kind-7 msg 10 (jtbl_80011380 -> 0x80036F94, gHandleProjectileMsg.c:175-182): reject when
        // self->unk14 == other->unk14 or self->unkC0 == other (shooter link, cleared if retired).
        if (shot.IsLob)
        {
            if (shot.ShooterEntity is not null && ReferenceEquals(shot.ShooterEntity, target))
                return false;
            if (shot.ShooterEntity is null && shot.ShooterEnemyView is not null
                && shot.ShooterRecordId is int lobOwner && (lobOwner & 0x3FFF) == (target.RecordId & 0x3FFF))
                return false;
            return true;
        }
        // Kind-2 msg 10 (gHandleDirectShotProjectile.c:127-143): reject same shooter and same-kind
        // type-2 projectiles.
        if (shot.ShooterRecordId is int owner && (owner & 0x3FFF) == (target.RecordId & 0x3FFF))
            return false;
        return target is not ProjectileContact other || other.Kind != shot.Kind;
    }

    private static ProjectileContact CreateContact(Shot shot, CollisionCoord shotCoord) =>
        // gSpawnDirectShot.c:73-76,101 carries the firing unit's record id (+0x14), team (+0x18),
        // and the weapon damage (copied to live +0x1A by gProjectileInit.c:209).
        new(shot.ShooterRecordId ?? 0, unchecked((short)shot.Damage), shot.SlotIndex, shot.X, shot.Z, shot.Y)
        {
            Kind = shot.Kind,
            Group17 = shot.Group,
            Speed = shot.Speed,
            InstanceCoord = shotCoord,
        };

    private static (int X, int Z) DirectionTo(int fromX, int fromZ, int toX, int toZ)
    {
        long dx = (long)toX - fromX, dz = (long)toZ - fromZ;
        double len = Math.Sqrt((double)dx * dx + (double)dz * dz);
        if (len < 1) return (0, 0x10000);
        return ((int)Math.Round(dx / len * 65536.0), (int)Math.Round(dz / len * 65536.0));
    }

    private static int Octagonal(int x, int y, int z)
    {
        if (x < 0) x = -x;
        if (y < 0) y = -y;
        if (z < 0) z = -z;
        if (x < y) (x, y) = (y, x);
        if (x < z) (x, z) = (z, x);
        return x + ((y + z) >> 2);
    }
}
