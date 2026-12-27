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
/// Only the type-2 direct shot of the shipped Precinct Assault data is flown here. The lob, static,
/// targeted and jitter spawners stay unimplemented in <see cref="EnemyWeaponFire"/>: PA/CONFT.MIS
/// carries attack definitions of types 0x02, 0x03, 0x0C and 0x04 only, so those branches are
/// unreachable from retail data.
/// </para>
/// </remarks>
/// <summary>
/// One in-flight enemy direct shot as the scene entity pass draws it: the bolt model id (attack
/// definition +0x20 aRSL entry) and the live flight state in world position units.
/// </summary>
public sealed record EnemyShotView(int ModelId, int X, int Y, int Z, int DirX, int DirY, int DirZ);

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
        public int X, Y, Z;
        public int DirX, DirY, DirZ;
        public int Scale;
        public int Damage;
        public int ModelId;
        public int? ShooterRecordId;
        public byte Kind;
        /// <summary>The shooter's +0x17 group byte at the launch (gSpawnDirectShot.c:76).</summary>
        public byte Group;
        /// <summary>
        /// The live +0x84 speed word with its acceleration +0xD2 and limit +0xD4 &lt;&lt; 4
        /// (gProjectileInit.c:198-200). The flight below still uses the constant <see cref="Scale"/>.
        /// </summary>
        public int Speed, Accel, SpeedLimit;
        public byte SlotIndex;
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
    private readonly List<SpawnedTableObject> _created = new();
    private readonly List<UnitBinding> _units = new();
    private readonly List<Shot> _shots = new();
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

    /// <summary>Clears all in-flight direct shots (used by scene-diff tests).</summary>
    internal void ClearShots() => _shots.Clear();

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
        _shots.Select(s => new EnemyShotView(s.ModelId, s.X, s.Y, s.Z, s.DirX, s.DirY, s.DirZ)).ToArray();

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
        AdvanceShots(delta, player, playerCoord, world, additionalPlayers);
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
            foreach (var args in environment.DirectShots) SpawnShot(args, ShooterGroup(args, world));
            environment.DirectShots.Clear();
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
    /// The live +0x17 byte of the entity that fired: gSpawnDirectShot.c:76 copies <c>ent-&gt;unk17</c>
    /// into the projectile's source block. The request names its shooter by the attack slot it was
    /// fired from, which one entity owns; units of one spawner share their record id. The drone keeps
    /// its three slots in the strategic-drone body, so its block is matched by the id.
    /// </summary>
    private static byte ShooterGroup(DirectSpawnArgs args, EntityWorld world)
    {
        foreach (var entity in world.Units)
        {
            bool fired = entity switch
            {
                SpawnedCsacUnit unit => ReferenceEquals(unit.AttackSlot, args.Slot)
                    || ReferenceEquals(unit.LinkedTurret?.Slot, args.Slot)
                    || ReferenceEquals(unit.LinkedProp?.Slot, args.Slot),
                CactLinkedPropBase prop => ReferenceEquals(prop.Placement.Slot, args.Slot),
                CactClassFiveEntity carrier => ReferenceEquals(carrier.ArmyHandler?.Slot, args.Slot),
                MountedCarrierChildEntity part => ReferenceEquals(part.Attack?.Slot, args.Slot),
                CaptureObjective outpost => ReferenceEquals(outpost.Slot, args.Slot),
                _ => false,
            };
            if (fired) return entity.Group17;
        }
        foreach (var entity in world.ExtraRadialRecipients)
            if (entity.RecordId == args.ShooterRecordId) return entity.Group17;
        return 0;
    }

    private void SpawnShot(DirectSpawnArgs args, byte group)
    {
        int speed = unchecked((short)args.Def.W12);
        if (args.Def.W14 != 0) speed <<= 1; else speed <<= 4;   // func_8005E47C.c:96-97 step scale
        int leash = unchecked((short)args.Def.W16) << 4;
        _shots.Add(new Shot
        {
            X = args.MuzzleX,
            Y = args.MuzzleY,
            Z = args.MuzzleZ,
            DirX = args.AimX,
            DirY = args.AimY,
            DirZ = args.AimZ,
            Scale = speed,
            Speed = speed,
            Accel = unchecked((short)args.Def.W14),
            SpeedLimit = unchecked((short)args.Def.W12) << 4,
            Damage = args.Def.W0C,                                  // weapon obj+0x00, 8005F6E8.c:414
            // The kind-2 projectile's own model: the definition's +0x20 aRSL entry resolved at
            // load (80060838.c:85-95), passed to gSpawnDirectShot as its second argument
            // (8005F6E8.c:415) and drawn while the shot flies.
            ModelId = args.Def.ResolvedW20,
            ShooterRecordId = args.ShooterRecordId,
            Kind = args.Kind,
            Group = group,
            SlotIndex = (byte)args.Def.W1A,
            HomeX = args.MuzzleX, HomeY = args.MuzzleY, HomeZ = args.MuzzleZ,
            Leash = leash > 0 ? leash & ~0xFF : int.MaxValue,
        });
    }

    private void AdvanceShots(int delta, PlayerUnit player, CollisionCoord playerCoord, EntityWorld world,
        IReadOnlyList<(PlayerUnit Player, CollisionCoord Coord)>? additionalPlayers)
    {
        if (_shots.Count == 0) return;
        var active = world.Active.ToArray();
        for (int i = _shots.Count - 1; i >= 0; i--)
        {
            var shot = _shots[i];
            shot.Age += delta;
            shot.Speed = ShotMotion.AdvanceSpeed(shot.Speed, shot.SpeedLimit, shot.Accel, delta);
            for (int step = 0; step < delta; step++)
            {
                shot.X = unchecked(shot.X + (int)(((long)shot.DirX * shot.Scale) >> 16));
                shot.Y = unchecked(shot.Y + (int)(((long)shot.DirY * shot.Scale) >> 16));
                shot.Z = unchecked(shot.Z + (int)(((long)shot.DirZ * shot.Scale) >> 16));
            }
            // The bolt's own pair coordinate: the 3DBB box of its model at the shot's position with
            // the flight basis of its direction (the player-weapon path's shot coordinate,
            // LevelScene.DeliverShotContacts), so gTestPartPairHit can test both models' parts.
            CollisionCoord shotCoord = ResolveModel?.Invoke(shot.ModelId) is { } boltModel
                ? CollisionCoord.FromModel(shot.X, shot.Y, shot.Z, boltModel, basis: ShotMotion.FlightBasis(new[] { shot.DirX, shot.DirY, shot.DirZ }))
                : new CollisionCoord(shot.X, shot.Y, shot.Z, 0, 0, 0);
            bool hit = DeliverContacts(shot, shotCoord, player, playerCoord, world, active, additionalPlayers);
            int leashX = shot.X - shot.HomeX, leashY = shot.Y - shot.HomeY, leashZ = shot.Z - shot.HomeZ;
            int dist = Octagonal(leashX, leashY, leashZ);
            if (hit || dist > shot.Leash || shot.Age > 0x5DC) _shots.RemoveAt(i);
        }
    }

    private bool DeliverContacts(Shot shot, CollisionCoord shotCoord, PlayerUnit player,
        CollisionCoord playerCoord, EntityWorld world, LiveEntity[] active,
        IReadOnlyList<(PlayerUnit Player, CollisionCoord Coord)>? additionalPlayers)
    {
        // Retail cell-grid producers (gBuildSingleViewObjectGrid.c:150-160 and
        // gBuildDualViewObjectListsAndGrid.c:270-290) walk D_800A8F90 front-to-back and
        // head-prepend (LIFO) each entry into its cell bucket. A newly spawned projectile sits at
        // the bucket head (a = projectile) and tests older entries in reverse list order:
        // runtime-spawned active entities first, then players in reverse slot order, with each
        // player BEFORE its companion (since gSpawnQueuedEntity.c:54-59 appends companion before
        // player in D_800A8F90). Both player and companion supply 0x200 (gInitPlayerUnit.c:204,
        // gInitCompanionEntity.c:99), and scheduler-fired direct shots lack +0x24 bit 0x40
        // (gFireEntityWeapon.c:193-199; gSpawnDirectShot.c:85-87), so message 11 reaches both.
        ProjectileContact? contact = null;
        bool spawned = false;

        bool OfferEntity(LiveEntity entity, CollisionCoord coord, bool requireRuntimeId)
        {
            // gBuildSingleViewObjectGrid.c:99,136: skip entries with id <= 0 or flag 4.
            if ((requireRuntimeId && entity.RuntimeId <= 0) || (entity.Flags & 4) != 0)
                return false;
            // gProcessCellCollisionPairs.c:48-49 -> gHandleDirectShotProjectile.c:127-143 (a = projectile).
            if (!PassesShotGate(shot, entity)) return false;
            // gProcessCellCollisionPairs.c:50-52: target message-10 veto skips the pair without
            // spawning the contact or consuming the shot.
            if ((entity.Flags & LiveEntity.PairGateFlag) != 0)
            {
                contact ??= CreateContact(shot, shotCoord);
                if (entity.HandleMessage(10, world, contact) == 0) return false;
            }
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
            // gTestEntityPairCollision.c:98-100: a = projectile receives message 11 first (setting
            // val1c = -1 without clearing id or setting flag 4, so the shot stays in the cell loop
            // for any remaining overlap such as the companion), then b = entity receives message 11.
            // Message 4 is NOT sent here: retail defers it to gProcessDeferredEntityUpdates
            // (8004CE04.c:54-60) on the next frame.
            contact.HandleMessage(11, world, entity);
            entity.HandleMessage(11, world, contact);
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
        // gHandleDirectShotProjectile.c:127-143 rejects the owner by masked record id and
        // rejects same-kind type-2 projectiles. It does not compare teams for other entities.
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
