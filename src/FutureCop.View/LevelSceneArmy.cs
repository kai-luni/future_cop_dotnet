using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;

namespace FutureCop.View;

/// <summary>
/// The army attack world of the live level (todo 02): the shot sink, the acquisition candidates
/// and the terrain hooks the per-type handlers of the mobile army types need when their
/// message-6 arm steps the entity +0xA0 slot.
/// </summary>
/// <remarks>
/// <para>
/// func_80060238 fires through func_8005F6E8, which reaches the PlayStation runtime for the muzzle
/// transform, the map ray, the shot spawn and the positional sound. The scene owns those bindings
/// for the spawned type 5/9/28 units the same way <see cref="SkyCaptainSystem.BindMap"/> owns them
/// for the type-0x25 drone (8005F6E8.c:191, 328, 398, 414, 452).
/// </para>
/// <para>
/// Candidates of func_8004E80C are the D_8009FA58 player entities (type 1, the player record's team
/// byte as class), the type-0x25 Sky Captain drone (its own record's team byte, class 2 in the
/// shipped missions) and every spawned army unit, which the spawner registers through
/// <see cref="EnemyWorld.NewOwner"/> on spawn.
/// </para>
/// </remarks>
public sealed partial class LevelScene
{
    private EnemyWorld? _armyWorld;
    private readonly Dictionary<int, EnemyEntity> _armyPlayerViews = new();
    private readonly Dictionary<int, EnemyEntity> _skyCaptainPlayerViews = new();
    private readonly List<string> _armyClassWarnings = new();
    private EnemyEntity? _armySkyCaptainView;

    /// <summary>The attack world of the spawned army units, or null before the level is enabled.</summary>
    public EnemyWorld? ArmyAttackWorld => _armyWorld;

    /// <summary>Diagnostics emitted when a player actor id has no matching type-1 mission record.</summary>
    public IReadOnlyList<string> ArmyClassWarnings => _armyClassWarnings;

    /// <summary>
    /// Direct shots the army units requested through func_8005E47C (8005F6E8.c:414). The port has
    /// no enemy projectile entity yet, so the scene exposes the requests instead of dropping them.
    /// </summary>
    public IReadOnlyList<DirectSpawnArgs> ArmyShots =>
        _armyWorld is null ? Array.Empty<DirectSpawnArgs>() : _armyWorld.DirectShots;

    /// <summary>Positional sounds the army weapons requested (8005F6E8.c:452).</summary>
    public IReadOnlyList<(int Id, int X, int Z, int Arg)> ArmySounds =>
        _armyWorld is null ? Array.Empty<(int, int, int, int)>() : _armyWorld.SoundsPlayed;

    /// <summary>
    /// Builds the army attack world: D_800A2300 from the mission's 0x62 chunks
    /// (<see cref="AttackDefinitionLoader"/>), the map ray hooks of func_8005F6E8 and the shot sink.
    /// </summary>
    private void EnableArmyAttackWorld()
    {
        if (_armyWorld is not null || _csacSpawner is not { } spawner) return;
        var world = new EnemyWorld(0, 0x100)
        {
            // Nine definitions in CONFT.MIS; the slot stores the key, not the index.
            Table = AttackDefinitionLoader.LoadFromMission(_file.Bytes),
        };
        world.Random = () => unchecked((uint)spawner.Random.Next());
        // func_80017668 part-vertex muzzle (8005F6E8.c:191): the slot's +0x23 part index into the
        // firing unit's own model instance (obj + 0x28). The slot identifies the spawned unit, so
        // a linked turret resolves its gun model and live TurretPose (the barrel end the prop tick
        // aims), and the other unit types resolve their mission model with the drawn basis. A unit
        // without a resolvable model falls back to the entity origin.
        world.TransformPartVertex = (slot, actor) =>
        {
            var vertex = ArmySlotPartVertex(slot);
            return vertex ?? (actor.PositionX, actor.PositionY, actor.PositionZ);
        };
        // func_800684AC map ray of the fire path (8005F6E8.c:328, 398): retail traces from the
        // muzzle pos that :191 just transformed to the target's +0x5C word, so the binding takes
        // the start from the caller and only owns the far end.
        world.OnTraceMapRay = (actor, target, from) =>
            MechCollision.Ray(
                Map,
                new Vec3(from.X, from.Y, from.Z),
                new Vec3(target.Vec5CX, target.Vec5CY, target.Vec5CZ),
                floors: true,
                callerS1: unchecked((int)0x80000000)).Result;
        world.DefaultLineOfSightProbe = (ctx, target) =>
            MechCollision.Ray(
                Map,
                new Vec3(ctx.Vec5CX, ctx.Vec5CY, ctx.Vec5CZ),
                new Vec3(target.Vec5CX, target.Vec5CY, target.Vec5CZ),
                floors: false,
                callerS1: 0).Result == 0;
        // The port has no enemy projectile entity yet; LevelEnemyFire drains the shot requests
        // from ArmyShots into its own shots every frame, while the func_80047284 sound requests
        // (8005F6E8.c:452) play positionally through the level mixer (positional world sfx). SoundsPlayed /
        // ArmySounds stay observable for tests. The id is the definition's +0x1C word of the key the
        // unit record names at source +0x24 (ArmyTypeHandler.ReadDescriptor): in CONFT.MIS the type-5
        // tanks (key 1 / 6) and the type-9 flyers (key 1 / 6) play 0x4E, the type-28 heavy tanks (key 3)
        // 0x50 and the type-9 lob units (records 6 / 8, key 4) 0x51 - every one resolves in the mission
        // bank. Only key 2 carries 0x00; no mobile record uses it, and retail stays silent for it too
        // (func_80047284 skips the 0xFF slot). ArmyFireSoundTests pins these.
        world.OnSpawnDirectShot = _ => 0;
        world.OnSpawnLobShotArgs = _ => 0;
        world.OnPlaySound = PlayWorldSound;
        // todo 253 (type-20 child): the +0x9C script block the mounted child copies from its carrier
        // (gInitActorFromSpawn.c:225-230) offsets into this pool; the arm gates it on its first byte.
        world.ScriptPool = _purchasePads?.Pool;
        // gInterpretEntityScript(self->unk9C, arg1, arg2, self) on the scheduler's target-loss
        // (gStepAttackScheduler.c:250-262) / acquisition (gAcquireAttackTarget.c:94-98) gates: run the
        // block through the same global RPNS VM the purchase pads use, with the mounted child that
        // owns the stepped attack-owner view as the script-owning entity (op-47 self-query).
        world.OnInterpretEntityScript = args =>
        {
            if (_purchasePads is null || args.Ctx.SpawnBlock is not { } block) return;
            LiveEntity? child = null;
            if (_entities is not null)
                foreach (var e in _entities.Units)
                    if (e is MountedCarrierChildEntity c && ReferenceEquals(c.AttackOwner, args.Ctx))
                    {
                        child = c;
                        break;
                    }
            RunEntityScript(block.Offset, args.Arg1, args.Arg2, child);
        };
        _armyWorld = world;
        spawner.AttackTable = world.Table;
        spawner.AttackWorld = world;
        SyncArmyObjectives(world);
        foreach (int id in _playerTargets.Keys.ToList())
            SyncArmyPlayerTarget(id, _playerTargets[id]);
    }

    /// <summary>
    /// Installs the <c>obj +0xA0</c> attack slot (<c>gInitObjectFromDef.c:393 -> func_80060668</c>)
    /// and binds the <see cref="EnemyWorld"/> owner block for every type-0x24 outpost in
    /// <see cref="_objectives"/> that has not yet been armed (initial load and Csac respawns).
    /// </summary>
    private void SyncArmyObjectives(EnemyWorld world)
    {
        if (_objectives is null) return;
        foreach (var objective in _objectives.Objectives)
        {
            if (objective.IsAttackArmed) continue;
            _modelsById.TryGetValue(objective.ModelId, out var model);
            _modelsById.TryGetValue(objective.ChildModelId, out var childModel);
            UnitAnimation? animation = model is { AnimationClips.Count: > 0 } && _csacSpawner is not null
                ? new UnitAnimation(model.AnimationClips, _csacSpawner.Random.Next)
                : null;
            objective.ArmAttack(world, model, childModel, animation);
        }
    }

    /// <summary>
    /// func_80017668 (8005F6E8.c:191) for the owner of the attack slot <paramref name="slot"/>:
    /// the slot's +0x23 part index into the firing entity's own obj +0x28 instance. The owner is
    /// the spawned unit whose army handler slot (<see cref="SpawnedCsacUnit.AttackSlot"/>) or
    /// linked turret/prop slot (<see cref="LinkedTurretPlacement.Slot"/>,
    /// <see cref="LinkedPropPlacement.Slot"/>) this is, or the Cact linked prop armed against
    /// this world through <see cref="CactLinkedPropEntity.ArmAttack"/> (its obj +0xA0 slot,
    /// gInitObjectFromDef.c:393, stepped by the same gStepAttackScheduler); null when no live
    /// entity owns the slot, so the caller keeps the actor-position fallback.
    /// </summary>
    private (int X, int Y, int Z)? ArmySlotPartVertex(AttackSlot slot)
    {
        foreach (var unit in _csacSpawner?.SpawnedUnits ?? Enumerable.Empty<SpawnedCsacUnit>())
        {
            if (ReferenceEquals(unit.AttackSlot, slot)
                || unit.LinkedTurret is { } linked && ReferenceEquals(linked.Slot, slot)
                || unit.LinkedProp is { } prop && ReferenceEquals(prop.Slot, slot))
                return UnitPartVertex(unit, slot.Part23, id => _modelsById.TryGetValue(id, out var m) ? m : null);
        }
        if (_entities is { Units.Count: > 0 } entities)
        {
            foreach (var entity in entities.Units)
            {
                if (entity is CactLinkedPropEntity cact && cact.RuntimeId != 0
                    && ReferenceEquals(cact.Placement.Slot, slot))
                    return UnitPartVertex(cact, slot.Part23);
                if (entity is CactClassFiveEntity c5 && c5.RuntimeId != 0
                    && c5.ArmyHandler is { } handler && ReferenceEquals(handler.Slot, slot))
                {
                    if (c5.Model is { } model)
                    {
                        int frame = Math.Max(0, (int)(c5.Animation?.Frame ?? 0));
                        return PointVertex(model, frame, slot.Part23,
                            new Gte.Mat(c5.Basis, c5.X, c5.Y, c5.Z), (c5.X, c5.Y, c5.Z));
                    }
                    return (c5.X, c5.Y, c5.Z);
                }
                if (entity is CaptureObjective objective && objective.RuntimeId != 0
                    && ReferenceEquals(objective.Slot, slot))
                {
                    if (objective.Model is { } model)
                    {
                        int frame = Math.Max(0, (int)(objective.Animation?.Frame ?? 0));
                        return PointVertex(model, frame, slot.Part23, objective.Pose,
                            (objective.Pose.Tx, objective.Pose.Ty, objective.Pose.Tz));
                    }
                    return (objective.Pose.Tx, objective.Pose.Ty, objective.Pose.Tz);
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Publishes one D_8009FA58 player entity into the candidate table: type 1, the player's
    /// authored class byte (obj +0x18 = the record team, source +0x1C) and the walker's live
    /// position as both the +0x50 position and the +0x5C aim vector (8004E80C.c:113-134 compares
    /// +0x5C and the class byte). Called from the per-frame player-target sync, which runs before
    /// the message-6 broadcast the army handlers and linked turrets search during.
    /// </summary>
    private void SyncArmyPlayerTarget(int id, PlayerTarget target)
    {
        if (_armyWorld is not { } world) return;
        SyncArmyObjectives(world);
        SyncArmySkyCaptainCandidate(world);
        InvalidateStaleArmyCandidates();
        if (!_armyPlayerViews.TryGetValue(id, out var view))
        {
            view = world.NewOwner();
            _armyPlayerViews[id] = view;
            view.Id = id;
            view.Mode16 = 1;    // dispatch type 1 = the player walker/mech
            int team = ResolvePlayerTeam(id);
            view.Type18 = unchecked((byte)team);
            view.Team14 = unchecked((ushort)team);
        }
        else if (view.Id <= 0)
        {
            view.Id = id;       // re-attached: valid candidate again
        }
        // The unit behind the view, which a contacted type-26 actor takes as its target.
        var playerUnit = _playerEntitySlots.FirstOrDefault(unit => unit is not null && unit.RecordId == id);
        view.Source = playerUnit;
        view.Timer324 = playerUnit?.DamageTimer324 ?? 0;
        view.PositionX = target.X;
        view.PositionY = target.Y;
        view.PositionZ = target.Z;
        view.Vec5CX = target.X;
        view.Vec5CY = target.Y;
        view.Vec5CZ = target.Z;
        // obj +0x68 of the player entity (func_80013AF0 over the walker model, the same word
        // PlayerCollisionRadius exposes); the linked-prop target search subtracts it as
        // target->radius in the range limit of gUpdatePropTick.c:206.
        view.Radius68 = target.Radius;
    }

    /// <summary>
    /// Publishes the type-0x25 Sky Captain drone into the candidate table with its authored class
    /// byte (obj +0x18 = the record team, 2 in every shipped mission) and its live +0x5C vector, so
    /// a class-2 search (CONFT type-8 records with filter value 2, e.g. record 26) can find it. An
    /// absent or dead drone invalidates the view (id 0, skipped by 8004E80C.c:115).
    /// </summary>
    private void SyncArmySkyCaptainCandidate(EnemyWorld world)
    {
        SyncArmyObjectives(world);
        if (_skyCaptain is not { Record: { } record, Drone: { } drone } || !_skyCaptain.Visible)
        {
            if (_armySkyCaptainView is { } stale) stale.Id = 0;
            return;
        }
        if (_armySkyCaptainView is not { } view)
        {
            view = world.NewOwner();
            _armySkyCaptainView = view;
            view.Mode16 = (byte)record.Type;
            view.Type18 = unchecked((byte)_skyCaptain.Team);
            view.Team14 = unchecked((ushort)_skyCaptain.Team);
        }
        view.Id = record.Id;
        view.Source = _skyCaptain.Target;
        view.PositionX = drone.Body.Pos[0];
        view.PositionY = drone.Body.Pos[1];
        view.PositionZ = drone.Body.Pos[2];
        // obj+0x5C is not the body position +0x50: every drone tick ends in gUpdateHoverEnemy
        // (gUpdateStrategicDrone.c:233), which stores the basis-transformed 3DBB frame centre there
        // (gUpdateHoverEnemy.c:381-384) - the port's SkyCaptainTarget.PairCoord. The type-2 fire
        // path aims at that word (gFireEntityWeapon.c:254-256, gSolveLeadDirection on s1+0x5C) and
        // the target search's line-of-sight ray ends there (gFindTargetEntity.c:157).
        if (_skyCaptain.Target?.PairCoord is { } centre)
        {
            view.Vec5CX = centre.X;
            view.Vec5CY = centre.Y;
            view.Vec5CZ = centre.Z;
            // obj +0x68 of the drone entity, the radius gInitModelInstance writes from frame 0 of
            // its model; the linked-prop range limit of gUpdatePropTick.c:206 reads it as
            // target->radius.
            view.Radius68 = centre.Radius;
        }
        else
        {
            view.Vec5CX = drone.Body.Pos[0];
            view.Vec5CY = drone.Body.Pos[1];
            view.Vec5CZ = drone.Body.Pos[2];
        }
        view.FlagWord24 = drone.Body.Flags24;
    }

    /// <summary>
    /// Invalidates candidate views whose player target is no longer registered: func_8004E80C
    /// skips id &lt;= 0 (8004E80C.c:115), and a cached slot pair fails its id validation
    /// (80060238.c:236-238, gUpdatePropTick.c:183) once the view's id no longer matches +0xBC.
    /// </summary>
    private void InvalidateStaleArmyCandidates()
    {
        foreach (var (id, view) in _armyPlayerViews)
            if (!_playerTargets.ContainsKey(id))
                view.Id = 0;
    }

    /// <summary>
    /// Publishes one D_8009FA58 player entity into the Sky Captain's attack world
    /// (<see cref="SkyCaptainSystem.AttackEnv"/>, its view of D_800A8F90): the same candidate the
    /// army world receives in <see cref="SyncArmyPlayerTarget"/>. Retail keeps the players in the
    /// global table the attack scheduler searches (800600E8.c:74-76 -> 8004E80C.c:113), so a
    /// type-0x25 slot whose func_80033608 mirror holds no target can acquire the player through
    /// its class filter (class 4, the player's team byte as +0x18, in the shipped missions).
    /// Called from the per-frame player-target sync (<see cref="UpdatePlayerTargets"/> path).
    /// </summary>
    private void SyncSkyCaptainPlayerTarget(int id, PlayerTarget target)
    {
        if (_skyCaptain is not { } sky) return;
        foreach (var (pid, stale) in _skyCaptainPlayerViews)
            if (!_playerTargets.ContainsKey(pid))
                stale.Id = 0;
        if (!_skyCaptainPlayerViews.TryGetValue(id, out var view))
        {
            view = new EnemyEntity { Id = id, Mode16 = 1 };
            view.LineOfSightProbe = sky.LineOfSightProbe;
            _skyCaptainPlayerViews[id] = view;
            sky.AttackEnv.Entities.Add(view);
        }
        else if (view.Id <= 0)
        {
            view.Id = id;       // re-attached: valid candidate again
        }
        int team = ResolvePlayerTeam(id);
        view.Type18 = unchecked((byte)team);
        view.Team14 = unchecked((ushort)team);
        var playerUnit = _playerEntitySlots.FirstOrDefault(unit => unit is not null && unit.RecordId == id);
        view.Timer324 = playerUnit?.DamageTimer324 ?? 0;
        view.PositionX = target.X;
        view.PositionY = target.Y;
        view.PositionZ = target.Z;
        view.Vec5CX = target.X;
        view.Vec5CY = target.Y;
        view.Vec5CZ = target.Z;
    }

    private int ResolvePlayerTeam(int id)
    {
        if (id == Actor.Id) return _playerTeam;
        var record = MissionEntities.Load(_file).FirstOrDefault(r => r.Type == 1 && r.Id == id);
        if (record is not null) return record.Team;

        string warning = $"Missing type-1 actor record for id {id} in {MissionPath}; falling back to class 0.";
        if (!_armyClassWarnings.Contains(warning))
        {
            _armyClassWarnings.Add(warning);
            System.Diagnostics.Trace.TraceWarning(warning);
        }
        return 0;
    }
}
