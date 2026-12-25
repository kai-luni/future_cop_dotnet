using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;

namespace FutureCop.View;

/// <summary>
/// View-side driver of the 1P Precinct Assault Sky Captain (entity type 37 / 0x25): spawns the
/// <see cref="StrategicDrone"/> from the mission records and runs its message-6 tick through
/// <see cref="StrategicDroneTick"/> with a thin scene adapter.
/// </summary>
/// <remarks>
/// <para>
/// Interim orchestration until <see cref="StrategicDroneHandler"/> (port of func_800357C0) and the
/// func_800331CC init port land on the game side: only the data members of
/// <see cref="StrategicDrone"/> are used here. The spawn below mirrors the reads of func_80032180
/// (gInitHoverEnemy) and func_800331CC (gInitStrategicDrone) that the tick needs to move the body;
/// it is meant to be replaced by the game-side Create.
/// </para>
/// <para>
/// Retail order (800271A4.c:180): gBroadcastEntityMessage(6, gFrameDelta, 0) reaches the type-37
/// handler, which skips the tick while +0xFA == 5 (800357C0.c:141-144) and otherwise runs
/// func_8003532C. Only that Sky Captain part is driven here, no entity broadcast.
/// </para>
/// <para>
/// The retail drone is ONE block: the fields func_8003532C reads (+0x1C, +0xDC, +0xF4, +0xF8, +0xFA)
/// are the same words func_800324E0 reads. The contract keeps them in two objects
/// (<see cref="StrategicDrone.Body"/> and <see cref="StrategicDrone.Drone"/>), so the adapter copies
/// the shared words body -&gt; drone before the tick and drone -&gt; body before the hover tick.
/// </para>
/// </remarks>
public sealed class SkyCaptainSystem
{
    /// <summary>Entity type of the strategic drone (func_800357C0 is table entry 37).</summary>
    public const int SkyCaptainType = 0x25;

    /// <summary>Unit type func_80035184 searches for (node->type == 16, 80035184.c:31).</summary>
    public const int Type16 = 0x10;

    /// <summary>The active Sky Captain, or null when the mission has none.</summary>
    public StrategicDrone? Drone { get; private set; }

    /// <summary>The record the drone was spawned from.</summary>
    public EntityRecord? Record { get; private set; }

    /// <summary>Team byte of the record (source +0x1C, 8002A5F4.c:118); HoverEnemy has no team word.</summary>
    public int Team { get; private set; }

    /// <summary>First Cobj of the record's aRSL list, the model the view draws (0 = none).</summary>
    public int ModelId { get; private set; }

    /// <summary>AI block +0x00 (800331CC.c:236: player position). AiState has no word for it.</summary>
    public int[] PosA { get; } = new int[3];

    /// <summary>AI block +0x24 (800331CC.c:177: the scaled +0xF4). func_8003526C restores +0xF4 from it.</summary>
    public int BaseF4 { get; private set; }

    /// <summary>
    /// The persistent Precinct Assault build-order state (D_8009FA94). Its strategy level
    /// <see cref="DroneStrategy.Glob.S4C"/> is the session round word +0x4C, which a fresh boot
    /// clears (gGameMain.c:207); the scene sets it from the live word before the spawn reads it.
    /// </summary>
    public DroneStrategy.Glob Economy { get; } = new();

    /// <summary>
    /// Conscious port extension beyond retail: spawns visible, moving tank and aircraft units
    /// whenever <see cref="Economy"/> production counters increase. Inactive unless
    /// <see cref="EnableBuildOrderSpawner"/> is opted into.
    /// </summary>
    public BuildOrderSpawner Spawner { get; } = new();

    private bool _enableBuildOrderSpawner;

    /// <summary>
    /// Opt-in flag for the retired non-retail <see cref="BuildOrderSpawner"/> stopgap. Off by default
    /// so the main scene path uses the retail <see cref="CsacUnitSpawner"/> + <c>Cfun</c> RPNS timer
    /// pipeline (<c>GameSession[44..55]</c> -&gt; <c>ScriptVars</c> -&gt; op 60 <c>SPWID</c>). Kept
    /// behind this switch for existing <c>BuildOrderSpawner</c> tests and callers that want simple
    /// marching placeholder units without full per-type unit AI. Do not enable alongside
    /// <see cref="LevelScene.EnableCsacSpawner"/> when testing retail parity.
    /// Transitioning from <c>false</c> to <c>true</c> re-baselines <see cref="Spawner"/> to the
    /// current <see cref="Economy"/> counters so earlier production does not burst-spawn on toggle.
    /// </summary>
    public bool EnableBuildOrderSpawner
    {
        get => _enableBuildOrderSpawner;
        set
        {
            if (value && !_enableBuildOrderSpawner)
                Spawner.Reset(Economy);
            _enableBuildOrderSpawner = value;
        }
    }

    /// <summary>Units currently spawned by <see cref="Spawner"/> (port extension beyond retail).</summary>
    public IReadOnlyList<BuiltUnit> BuiltUnits => Spawner.Units;

    /// <summary>
    /// The strategy candidates the drone scan reads (<c>D_800A8F90</c> view of the scene), refreshed
    /// by every strategy tick through <c>SceneStrategyUnit.RefreshObjective</c>.
    /// </summary>
    public IReadOnlyList<DroneStrategy.StrategyUnit> StrategyUnits =>
        _strategyUnits.Select(u => u.Strategy).ToList();

    /// <summary>
    /// gGameSession +0x4C, the Precinct Assault round word that doubles as the strategy level, clamped
    /// at spawn by func_800331CC (gInitStrategicDrone.c:134-139).
    /// </summary>
    public int Difficulty { get => Economy.S4C; set => Economy.S4C = value; }

    /// <summary>Spawn at the player when the mission carries no type-0x25 record. Off by default.</summary>
    public bool DebugFallbackSpawn { get; set; }

    /// <summary>func_80019668, seedable so tests are deterministic.</summary>
    public RetailRandom Random { get; set; } = new();

    /// <summary>gGameSession +0xE0 as written by func_8003526C (4) and func_800330E8 mode 1.</summary>
    public int SessionE0 => Economy.FE0;

    /// <summary>Type-16 units func_80035184 can find (built from the type 0x10 records at spawn).</summary>
    public List<StrategicDroneTick.Type16Unit> Type16Units { get; } = new();

    /// <summary>Diagnostics for the strategy timer and attack-target updates.</summary>
    public int StrategyCalls { get; private set; }
    public int AttackTargetCalls { get; private set; }

    /// <summary>The scheduler env (D_800A8F90). Free slots &gt;= 10 so Step passes its budget gate.</summary>
    public EnemyWorld AttackEnv { get; } = new(0, 64);

    /// <summary>
    /// Test seam: the strategy Self view (DroneStrategy.Self) that the func_80033608 port writes
    /// (Aq6/B8Ref), so regressions can drive the production world's own Self instead of a stand-in.
    /// </summary>
    internal DroneStrategy.Self StrategySelf => _strategy;

    private LevelMap? _map;
    private int _frameTime;
    /// <summary>The frame delta of the running <see cref="Advance"/> call (gFrameDelta).</summary>
    private int _frameDelta;
    private readonly int[] _groundProbe = new int[3];
    private Func<int[], int>? _activeGroundHeight;
    private readonly Func<int, int, int> _sampleGround;
    private readonly List<SceneStrategyUnit> _strategyUnits = new();
    private SceneStrategyUnit? _playerUnit;
    private DroneStrategy.Self _strategy = new();
    private DroneAttackTarget _attackTarget = new();
    private DronePursuitTarget _pursuitTarget = new();

    public SkyCaptainSystem()
    {
        _sampleGround = SampleGroundHeight;
    }

    private int SampleGroundHeight(int x, int z)
    {
        _groundProbe[0] = x;
        _groundProbe[1] = 0x100000;
        _groundProbe[2] = z;
        return _activeGroundHeight!(_groundProbe);
    }

    /// <summary>
    /// Mode-3 line-of-sight probe (func_8004E80C / 8004E80C.c:156-158) wired by <see cref="BindMap"/>.
    /// Null when no <see cref="LevelMap"/> is bound so unmodelled headless calls fail loudly.
    /// </summary>
    public Func<EnemyEntity, EnemyEntity, bool>? LineOfSightProbe { get; private set; }

    /// <summary>
    /// Coarse height grid of the bound mission (func_800695A8 gBuildCoarseHeightGrid), sampled
    /// bilinearly by func_80069A38 in the type-9 hover path. Null before <see cref="BindMap"/>.
    /// </summary>
    public HeightGrid? HeightGrid { get; private set; }

    /// <summary>
    /// Wires the enemy attack cluster's terrain raycast hooks (<see cref="LineOfSightProbe"/> and
    /// <see cref="EnemyWorld.OnTraceMapRay"/>) to <see cref="MechCollision.Ray"/> against the loaded
    /// <see cref="LevelMap"/>.
    /// </summary>
    /// <remarks>
    /// Retail call-site semantics verified against the decomp C and MIPS assembly:
    /// <list type="bullet">
    /// <item>
    /// Mode-3 target search (<c>func_8004E80C</c>, <c>src/game/8004E80C.c:150-158</c>,
    /// <c>asm/us/main.s:73612-73638</c>): calls <c>gTraceMapRay(ctx+0x5C, o+0x5C, 0, 0, 0)</c>
    /// with <c>floors = false</c> (<c>sw $zero, 0x10($sp)</c> at <c>main.s:73633</c>); any
    /// non-zero result rejects the candidate (<c>bnez $v0, .L8004EAD0</c> at <c>main.s:73638</c>),
    /// so clear LOS is <c>Result == 0</c>. The endpoints are entity <c>+0x5C</c> (<c>Vec5C</c>,
    /// <c>addiu $a0, $s7, 0x5C</c> / <c>addiu $a1, $s0, 0x5C</c> at <c>main.s:73632, 73634</c>).
    /// At the call site, <c>$s1</c> holds the non-negative range score <c>r</c> returned by
    /// <c>func_8004E5F0</c> (<c>addu $s1, $v0, $zero</c> / <c>bltz $s1</c> at
    /// <c>main.s:73614-73615</c>). Because <see cref="EnemyEntity.LineOfSightProbe"/> does not
    /// receive <c>r</c> and only checks <c>Result == 0</c> (whereas <c>callerS1</c> only affects
    /// tie-breaking among multiple wall hits in the same cell, <c>MechCollision.cs:327-345</c>,
    /// never changing hit vs. miss), <c>callerS1 = 0</c> is passed conservatively.
    /// </item>
    /// <item>
    /// Weapon fire ray (<c>func_8005F6E8</c>, <c>src/game/8005F6E8.c:328, 398</c>,
    /// <c>asm/us/main.s:93005-93012, 93155-93162</c>): calls
    /// <c>gTraceMapRay(pos, (u8*)s1+0x5C, ..., 1)</c> with <c>floors = true</c>
    /// (<c>addiu $v0, $zero, 1; sw $v0, 0x10($sp)</c> at <c>main.s:93005-93006, 93155-93156</c>).
    /// In the prologue (<c>main.s:92741</c>), <c>$s1</c> is loaded with the target entity pointer
    /// <c>a0-&gt;unk18</c> (a PS1 RAM address in <c>0x80000000..0x801FFFFF</c>, i.e. negative signed
    /// 32-bit, matching <c>func_800549F0</c>), so <c>callerS1 = unchecked((int)0x80000000)</c> is
    /// passed. <see cref="EnemyWorld.OnTraceMapRay"/> receives <c>(actor, target, from)</c> where
    /// <c>from</c> is the muzzle <c>pos</c> transformed by <c>func_80017668</c> at
    /// <c>8005F6E8.c:191</c>, the point the C hands to both traces, so the ray starts at the
    /// barrel end rather than at the actor's <c>Vec5C</c>.
    /// </item>
    /// </list>
    /// </remarks>
    public void BindMap(LevelMap map)
    {
        ArgumentNullException.ThrowIfNull(map);
        _map = map;
        // func_800695A8 builds the coarse grid at load time; func_80069A38 samples it later.
        HeightGrid = HeightGrid.Build(map);
        LineOfSightProbe = (ctx, target) =>
            MechCollision.Ray(
                map,
                new Vec3(ctx.Vec5CX, ctx.Vec5CY, ctx.Vec5CZ),
                new Vec3(target.Vec5CX, target.Vec5CY, target.Vec5CZ),
                floors: false,
                callerS1: 0).Result == 0;
        AttackEnv.OnTraceMapRay = (actor, target, from) =>
            MechCollision.Ray(
                map,
                new Vec3(from.X, from.Y, from.Z),
                new Vec3(target.Vec5CX, target.Vec5CY, target.Vec5CZ),
                floors: true,
                callerS1: unchecked((int)0x80000000)).Result;
    }

    /// <summary>The drone is drawn unless it is in the dead state 5 (800324E0.c:292-295).</summary>
    public bool Visible => Drone is not null && Drone.Body.FA != 5;

    /// <summary>
    /// The body as the damage chain sees it (func_800357C0, 800357C0.c:117-201). Wired into the
    /// player's hit candidates by <c>LevelScene.EnableFiring</c>.
    /// </summary>
    public SkyCaptainTarget? Target { get; private set; }

    /// <summary>Local player record id the msg 9/11/14 identity latch compares (800357C0.c:163-195).</summary>
    public int? LocalPlayerId { get; set; }

    /// <summary>The entity world whose script runner the body's messages use (gInterpretEntityScript).</summary>
    public EntityWorld? SourceWorld { get; set; }

    /// <summary>Runs an RPNS offset with the scene's VM: <c>gInterpretEntityScript(entity, offset, a, b)</c>.</summary>
    public Action<int, int, int>? RunScript { get; set; }

    /// <summary>Model lookup for the body's collision coordinate (the scene's model table).</summary>
    public Func<int, Model?>? ModelSource { get; set; }

    /// <summary>
    /// gSpawnEntitySlotTypes(entity-&gt;unk20, entity, arg2, (+0x19 &gt;&gt; 3) &amp; 0x1E, mode)
    /// (func_8003B898) for the drone body - the ground-impact call 800324E0.c:261. LevelScene
    /// wires this to <see cref="MapObjectRegistry.SpawnEntitySlotTypes(byte, MapOccupancySubject, RetireOwnerRecord?, int, int)"/>
    /// with the Captain's occupancy subject, the same registry the retire footprints use
    /// (8002A810.c:128-133); null leaves the call a no-op in headless tests. arg2 is the retire
    /// record; the hover-impact call passes null (800324E0.c:261).
    /// </summary>
    public Func<int, HoverEnemy, RetireOwnerRecord?, int, int, int>? OnSpawnEntitySlotTypes { get; set; }

    /// <summary>
    /// Spawns the Sky Captain from the first type-0x25 record, a Cact before a Csac (the Cact is
    /// built at load time by func_8004D6D4; a Csac only registers a spawner, func_80060E74).
    /// </summary>
    /// <param name="records">MissionEntities.Load of the mission.</param>
    /// <param name="playerPos">Player position (gPlayerEntities +0x50), AI block +0x00.</param>
    /// <param name="groundHeight">func_80066F78 probe; null keeps the record y.</param>
    public void SpawnFromRecords(IReadOnlyList<EntityRecord> records, (int x, int y, int z) playerPos,
        Func<int[], int>? groundHeight = null, int? playerId = null,
        IReadOnlyList<CaptureObjective>? objectives = null)
    {
        PrepareFromRecords(records, playerPos, groundHeight, playerId, objectives);
        CompleteSpawn();
    }

    /// <summary>
    /// The draw-free half of <see cref="SpawnFromRecords"/>: selects the record and sets
    /// <see cref="Record"/>, <see cref="Team"/>, <see cref="ModelId"/> and the strategy candidates.
    /// <see cref="CompleteSpawn"/> builds the drone later, at the position of the record's request
    /// in the load walk, because its four func_80019668 draws belong there in the primary stream
    /// (todo 246).
    /// </summary>
    public void PrepareFromRecords(IReadOnlyList<EntityRecord> records, (int x, int y, int z) playerPos,
        Func<int[], int>? groundHeight = null, int? playerId = null,
        IReadOnlyList<CaptureObjective>? objectives = null)
    {
        ArgumentNullException.ThrowIfNull(records);
        Drone = null;
        Record = null;
        _pendingSpawn = null;
        Type16Units.Clear();
        foreach (var r in records)
            if (r.Type == Type16)
                Type16Units.Add(new StrategicDroneTick.Type16Unit { Pos = new[] { r.X, r.Y, r.Z } });

        var record = records.Where(r => r.Type == SkyCaptainType)
            .OrderBy(r => r.Container == EntityContainer.Cact ? 0 : 1)
            .FirstOrDefault();
        if (record is null)
        {
            if (!DebugFallbackSpawn) return;
            // Debug only: an empty source block at the player, with the hover reads all zero.
            record = new EntityRecord(0, SkyCaptainType, playerPos.x, playerPos.y, playerPos.z, 0, 0x100, 0,
                EntityContainer.Cact, 0, 0, new byte[0x54], Array.Empty<int>(), Array.Empty<ResourceReference>());
        }
        Record = record;
        ModelId = record.Model();
        Team = record.Team;
        LocalPlayerId = playerId;
        BuildStrategyUnits(records, playerId, playerPos, objectives);
        _pendingSpawn = (records, playerPos, groundHeight);
    }

    /// <summary>
    /// Re-targets the prepared spawn to the type-0x25 Cact record the load walk actually built: every
    /// shipped Captain record is one rung of the round ladder, its first inline load script tests
    /// <c>GameSession[19]</c> (the round word), and only the request whose scripts pass reaches
    /// gLoadActorChunk (gCreateModuleAssetFromHeader.c:74-83) - so the round decides the record, not
    /// the archive order. No-op after the drone exists or without a prepared spawn.
    /// </summary>
    public void SelectWalkRecord(EntityRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (record.Type != SkyCaptainType || Drone is not null || _pendingSpawn is null) return;
        Record = record;
        ModelId = record.Model();
        Team = record.Team;
    }

    /// <summary>
    /// Message 2 of func_800357C0 for the prepared record: the base init, func_80032180 and
    /// func_800331CC with their four func_80019668 draws (gInitHoverEnemy.c:263,
    /// gInitStrategicDrone.c:198,207,217), then the target block. No-op without a prepared record.
    /// </summary>
    public void CompleteSpawn()
    {
        if (Record is not { } record || _pendingSpawn is not { } pending) return;
        _pendingSpawn = null;
        var (records, playerPos, groundHeight) = pending;
        Drone = Create(record, playerPos, groundHeight);
        Target = new SkyCaptainTarget(this, record);
        Spawner.ConfigureFromRecords(records, Team,
            (Drone.Body.Pos[0], Drone.Body.Pos[1], Drone.Body.Pos[2]), playerPos);
        Spawner.Reset(Economy);
    }

    private (IReadOnlyList<EntityRecord> Records, (int x, int y, int z) PlayerPos, Func<int[], int>? GroundHeight)?
        _pendingSpawn;

    private void BuildStrategyUnits(IReadOnlyList<EntityRecord> records, int? playerId,
        (int x, int y, int z) playerPos, IReadOnlyList<CaptureObjective>? objectives)
    {
        _strategyUnits.Clear();
        _playerUnit = null;
        foreach (var r in records)
        {
            if (r.Type is not (1 or 5 or 6 or 8 or 9 or 0x1C or 0x24)) continue;
            // Other type-1 starts are not active in this one-player scene.
            if (r.Type == 1 && playerId.HasValue && r.Id != playerId) continue;
            var objective = r.Type == CaptureObjective.EntityType
                ? objectives?.FirstOrDefault(o => o.Id == r.Id)
                : null;
            // A freed outpost has no runtime block any more (gSweepRetiredEntities, 8004D598.c:66):
            // it is not a strategy candidate - the scan pass would keep targeting it.
            if (objective is { Freed: true }) continue;
            if (r.Container != EntityContainer.Cact && objective is null) continue;
            var unit = new SceneStrategyUnit(r, objective);
            _strategyUnits.Add(unit);
            if (r.Type == 1 && (playerId == r.Id || (!playerId.HasValue && _playerUnit is null)))
                _playerUnit = unit;
        }
        _playerUnit?.SetPosition(playerPos);
    }

    private sealed class SceneStrategyUnit
    {
        public readonly DroneStrategy.StrategyUnit Strategy;
        public readonly HoverEnemyHit Hit;
        public readonly DroneTarget Target;
        public readonly EnemyEntity Enemy;
        public readonly CaptureObjective? Objective;

        public SceneStrategyUnit(EntityRecord r, CaptureObjective? objective)
        {
            Objective = objective;
            Strategy = new()
            {
                Active = true, Type = r.Type, Team = r.Team, Sub = Math.Min(r.U8(0x1F), 15),
                S1C = (short)r.Health, U1E = r.Health,
            };
            // The archive ID stands in for the runtime block ID (+0x08) in this scene.
            Hit = new() { Id = r.Id, Pos = Strategy.Pos, F14 = r.Id };
            Target = new(r.Id);
            Enemy = new() { Id = r.Id, Mode16 = (byte)r.Type, Type18 = (byte)r.Team, Team14 = (ushort)r.Id };
            SetPosition((r.X, r.Y, r.Z));
        }

        public void SetPosition((int X, int Y, int Z) pos)
        {
            Strategy.Pos[0] = Enemy.PositionX = Enemy.Vec5CX = pos.X;
            Strategy.Pos[1] = Enemy.PositionY = Enemy.Vec5CY = pos.Y;
            Strategy.Pos[2] = Enemy.PositionZ = Enemy.Vec5CZ = pos.Z;
        }

        public void RefreshObjective()
        {
            if (Objective is not { } objective) return;
            // The retirement sweep freed the outpost (gSweepRetiredEntities, 8004D598.c:54):
            // the scan pass of DroneStrategy only reads Active (:164), so a freed objective is
            // taken out of the candidate set instead of keeping its last team state.
            if (objective.Freed)
            {
                Strategy.Active = false;
                return;
            }
            Strategy.Team = objective.Team;
            Enemy.Type18 = (byte)objective.Team;
        }
    }

    /// <summary>Base init (func_8002A5F4) + func_80032180 + the func_800331CC part the tick reads.</summary>
    private StrategicDrone Create(EntityRecord r, (int x, int y, int z) playerPos, Func<int[], int>? groundHeight)
    {
        unchecked
        {
            var d = new StrategicDrone();
            var o = d.Body;
            // func_8002A5F4 (8002A5F4.c:127-159): type, health, flags, position.
            o.Type = (byte)r.Type;
            o.F1C = (short)r.Health;                 // 8002A5F4.c:130 obj+0x1C = src+0x18
            o.F1E = (ushort)o.F1C;                   // 8002A5F4.c:134 obj+0x1E = obj+0x1C
            o.F20 = (byte)r.U8(0x20);                // 8002A5F4.c:127
            o.Flags24 = r.Flags;                     // 8002A5F4.c:133
            o.Pos[0] = r.X; o.Pos[1] = r.Y; o.Pos[2] = r.Z; // 8002A5F4.c:159

            // func_800331CC (gInitStrategicDrone.c:134-139): the round word +0x4C, clamped to 0..9 and
            // stored back before anything else of the spawn reads it.
            int w = StrategicDroneInit.ClampDifficulty(Difficulty);
            Difficulty = w;

            // gInitHoverEnemy.c:205 and gInitStrategicDrone.c:164-165, with the round-dependent
            // angle-gate rewrites of gInitStrategicDrone.c applied to the descriptor flags before
            // each slot init reads them: the body descriptor's +0x26 (:141-147, before gInitHoverEnemy
            // inits the body slot from src+0x24) and slot 0's +0x5A (:155-162, after gInitHoverEnemy,
            // before :164 inits the slot from src+0x58). Slot 1's +0x6A keeps the record's own flags.
            if (AttackEnv.Table.Entries.Length != 0)
            {
                var body = ReadAttackDescriptor(r, 0x24);
                body.FlagsF02 = RewriteBodyGateFlags(body.FlagsF02, w);    // gInitStrategicDrone.c:141-147
                EnemyAttackScheduler.InitSlot(d.BodySlot, body, AttackEnv.Table);
                var slot0 = ReadAttackDescriptor(r, 0x58);
                slot0.FlagsF02 = RewriteSlot0GateFlags(slot0.FlagsF02, w); // gInitStrategicDrone.c:155-162
                EnemyAttackScheduler.InitSlot(d.Slot0, slot0, AttackEnv.Table);
                EnemyAttackScheduler.InitSlot(d.Slot1, ReadAttackDescriptor(r, 0x68), AttackEnv.Table);
                o.FA0 = d.BodySlot.Definition is null ? 0u : 1u;
            }
            // func_80032180 (80032180.c:207-232).
            o.FA = (byte)r.U8(0x38);
            if (o.FA == 2) o.FA = 1;
            byte fb = (byte)r.U8(0x39);
            o.FC = (ushort)(((short)r.U16(0x4C) * 75) >> 6);
            o.FE = (ushort)(((short)r.U16(0x4E) * 75) >> 6);
            o.F100 = o.FA != 0 ? o.FE : o.FC;
            o.F102 = 0xFFFF;
            o.F116 = -1;
            o.C8 = null;
            o.F104 = (byte)r.U8(0x34);
            o.F105 = (byte)r.U8(0x35);
            o.F106 = (short)r.U16(0x36);
            o.F10A = (short)r.U16(0x3C);
            o.F108 = (short)r.U16(0x3A);
            o.F10C = (short)((short)r.U16(0x48) >> 5);
            o.F10E = (short)((short)r.U16(0x4A) >> 5);
            o.F110 = (short)r.U16(0x3E);
            o.F114 = (short)r.U16(0x40);
            o.F112 = (short)r.U16(0x42);
            o.F8 = (short)r.U16(0x44);
            o.F4 = ((short)r.U16(0x46) << 12) / 300;

            // Placement (:235-257). Bit 0 (wander re-roll) is a no-op for type 0x25 in
            // func_800320E4, which would copy an unset +0xDC: not reproduced.
            if ((fb & 8) != 0)
            {
                o.Pos[2] = (short)r.U16(0x50) << 9;
                o.Pos[0] = (short)r.U16(0x52) << 9;
            }
            int ground = groundHeight?.Invoke(o.Pos) ?? o.Pos[1] - (o.F114 << 4);
            o.Pos[1] = ground + (o.F114 << 4);
            o.D0X = o.Pos[0]; o.D4Y = o.Pos[1]; o.D8Z = o.Pos[2];
            if ((fb & 2) != 0) o.Pos[1] += 0x20000;
            else if ((fb & 4) != 0)
            {
                o.FA = 4;
                o.Pos[1] = ground + (o.F6C << 4);
            }
            o.E8[0] = o.E8[1] = o.E8[2] = 0;
            // :259-264 random heading at +0x78 with y = 0, basis from that axis (func_800193F8).
            var (sin, cos) = MechMath.SinCos(Random.Next() & 0xFFF);
            o.Dir[0] = sin; o.Dir[1] = 0; o.Dir[2] = cos;
            BuildBasis(o);
            // :267-268 unsigned reciprocals of the altitude band (guarded: divu by 0 is undefined).
            uint hi = (uint)((o.F112 - o.F114) << 3), lo = (uint)((o.F114 - o.F110) << 3);
            o.F118 = hi == 0 ? 0 : (int)(0x80000000u / hi);
            o.F11C = lo == 0 ? 0 : (int)(0x80000000u / lo);

            // gInitHoverEnemy.c:279-281: the +0x120 track is installed only when the model instance
            // carries a clip table (obj->unk28->unk10 != 0). gSetAnimClipTable (func_80044988) stores
            // clips at data+4, count at data[0], selects clip 0 forwards and clears elapsed/flags; it
            // draws no func_80019668 value, so the four spawn draws keep their stream position.
            // obj+0x12C is the track's own frame word (+0x120 + 0x0C), the argument the tick hands to
            // gSetModelFrame (800324E0.c:162-165).
            if (ModelSource?.Invoke(ModelId) is { } model && model.AnimationClips.Count > 0)
            {
                var animation = new UnitAnimation(model.AnimationClips, Random.Next);
                o.Animation = animation;
                o.F12C = animation.Frame;
                o.AnimCounter = 1;                   // model +0x10 non-zero: the message-6 gate
            }

            // func_800331CC (800331CC.c:134-237); w is the clamped round word of :134-139 above.
            var ai = d.Ai;
            StrategicDroneInit.Apply(o, ai, w, Random.Next());     // :169-203
            BaseF4 = ai.BaseF4;                      // :177 ai+0x24
            ai.Pos[0] = o.Pos[0]; ai.Pos[1] = o.Pos[1]; ai.Pos[2] = o.Pos[2]; // :235 ai+0x0C
            PosA[0] = playerPos.x; PosA[1] = playerPos.y; PosA[2] = playerPos.z; // :236 ai+0x00
            InitStrategy(r, d);
            UpdateStrategicPosition(d);              // :237 func_800330E8

            // The tick reads the same block: share the AI view and the drone words.
            d.Drone.Ai = ai;
            PullFromBody(d);
            return d;
        }
    }

    // gInitAttackSchedulerSlot.c:15-25: offsets within each 16-byte source descriptor.
    private static AttackDescriptorConfig ReadAttackDescriptor(EntityRecord r, int offset) => new()
    {
        Key = (short)r.U16(offset), FlagsF02 = (ushort)r.U16(offset + 2),
        SearchF04 = (byte)r.U8(offset + 4), TargetClassF05 = (byte)r.U8(offset + 5),
        RangeF06 = (ushort)r.U16(offset + 6), AngleF08 = (ushort)r.U16(offset + 8),
        AngleF0A = (ushort)r.U16(offset + 10), Field0C = (ushort)r.U16(offset + 12),
        RateF0E = (short)r.U16(offset + 14),
    };

    // gInitStrategicDrone.c:141-147: f = (src->unk26 | 0x20) & 0xFFF8, then |2 for a round word
    // above 0, |6 at round 0. Bit 0x20 arms the scheduler's burst toggle (80060238.c:187-189);
    // bits 0/1/2 are the angle-gate refusals for front/back/side targets (8005F6E8.c:309-319).
    private static ushort RewriteBodyGateFlags(ushort flags, int w)
    {
        int f = (flags | 0x20) & 0xFFF8;
        return (ushort)(w > 0 ? f | 2 : f | 6);
    }

    // gInitStrategicDrone.c:155-162: g = (src->unk5A | 0x20) & 0xFFF8, then |6 below round 3,
    // |2 below round 7, and the masked word alone from round 7 on.
    private static ushort RewriteSlot0GateFlags(ushort flags, int w)
    {
        int g = (flags | 0x20) & 0xFFF8;
        if (w < 3) return (ushort)(g | 6);
        if (w < 7) return (ushort)(g | 2);
        return (ushort)g;
    }

    private void InitStrategy(EntityRecord r, StrategicDrone d)
    {
        // 800331CC.c:199-236, additional AI/session fields shared by the two ticks.
        byte mirrorBase = (byte)r.U8(0x54);
        bool hasBodySlot = (short)r.U16(0x24) >= 0;
        _strategy = new()
        {
            Team = Team,
            Pos = d.Body.Pos,
            Aq6 = 4,
            // func_80060668 initializes entity slot +0xA0; its +0x0A comes from input +0x0C.
            Aa = hasBodySlot ? (short)r.U16(0x30) : (short)0,
            Strats = new() { PosA = PosA, PosB = d.Ai.Pos, B1B = mirrorBase, C1C = Random.Next() & 1 },
        };
        _attackTarget = new()
        {
            MirrorBase = mirrorBase,
            BaseValue = hasBodySlot ? unchecked((ushort)(((short)r.U16(0x32) << 12) / 218)) : (ushort)0,
        };
        _attackTarget.Set(null);
        // gInitStrategicDrone.c:204-206: the two AI slot modes and the body slot mode (+0xA6)
        // park at 4, and the body slot value (+0xA8) plus both AI slot values take the mirror
        // base word (ai+0x1B, record +0x54 written at :199). The body slot is authoritative:
        // func_80033608's null path gates and restores through it.
        d.Slot0.TargetClass06 = d.Slot1.TargetClass06 = 4;
        d.BodySlot.TargetClass06 = 4;
        d.Slot0.Value08 = d.Slot1.Value08 = d.BodySlot.Value08 = mirrorBase;
        _pursuitTarget = new();

        Economy.FE0 = 0;
        Economy.F9C = d.Ai.Mode;
        Economy.F68 = Economy.FB8 = Economy.FBC = 0;
        Array.Clear(Economy.A0);
        foreach (var slot in Economy.C) Array.Clear(slot);
        if (Difficulty > 0)
        {
            int v = Math.Min(10, 9 + (Random.Next() & 3) - Difficulty);
            Economy.F74 = Economy.FB0 = v;
            Economy.FB4 = 10 - v;
            // gInitStrategicDrone.c:224-227: keep session word 30 (F78) when v == 10, while FB4 is 0.
            if (v < 10) Economy.F78 = 10 - v;
        }
        else
        {
            Economy.F74 = Economy.FB0 = 0;
            Economy.F78 = Economy.FB4 = 0;
        }
    }

    /// <summary>Message 6 against the live scene: terrain height and LOS/fire raycasts from the level map.</summary>
    public void Advance(int dt, LevelScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (!ReferenceEquals(_map, scene.Map)) BindMap(scene.Map);
        _playerUnit?.SetPosition(scene.MechWorld);
        if (_playerUnit is { } player && scene.Walker is { } walker)
        {
            player.Strategy.AuxA326 = walker.HitTimer;
            player.Strategy.U1E = (ushort)walker.Health;
        }
        // +0x68 aliases the second score word on the 1P HUD (8002D1A0.c:204-207).
        var score = scene.Objectives?.Score.Score;
        if (Drone is not null && score is not null) Economy.F68 = score[1];
        // Exactly one spawner path may run: when the retail CSAC path is enabled on the scene,
        // suppress the retired BuildOrderSpawner so both paths can never spawn or move units
        // simultaneously.
        AdvanceCore(dt, pos => LevelGround.Height(scene.Map, pos[0], pos[1], pos[2], out _),
            runBuildOrderSpawner: !scene.EnableCsacSpawner);
        if (Drone is not null && score is not null) score[1] = Economy.F68;
        // Message 10 of func_8002D664 hands the touching entity to gTryCaptureObjective. The strategic
        // drone is gSinglePlayerEntity (func_800331CC:243): a type-0x25 candidate whose entity id is
        // Record.Id (source +0x00 -> obj+0x14, 8002A5F4.c:116). func_8002D1A0:160-163 tests 0x25 on
        // the ground plane only; the instance radius (obj+0x68) is not derived yet so 0 is passed.
        if (Drone is { Body.FA: not 5 } drone && scene.Objectives is { } field && field.Objectives.Count > 0)
        {
            var body = drone.Body;
            int taken = field.Touch(new CaptureCandidate(Record?.Id ?? 0, SkyCaptainType, Team,
                body.Pos[0], body.Pos[1], body.Pos[2], 0));
            if (taken > 0 && score is not null)
            {
                // Keep Economy.F68 immediately aligned with score[1]; TickTimer = 0 (8002D1A0.c:209)
                // and Economy.FE0 = 6 (8002D1A0.c:210) are applied by MatchScore callbacks.
                Economy.F68 = score[1];
            }
        }
    }

    /// <summary>
    /// Wires the retail 1P capture side effects of <c>func_8002D1A0:209-210</c> onto
    /// <paramref name="score"/>: clearing <see cref="StrategicDroneTick.AiState.TickTimer"/>
    /// (<c>e-&gt;unk134-&gt;unk18 = 0</c>) and setting <see cref="DroneStrategy.Glob.FE0"/> = 6 when
    /// the capturer id matches <c>gSinglePlayerEntity-&gt;unk14</c>.
    /// </summary>
    public void BindScore(MatchScore score)
    {
        ArgumentNullException.ThrowIfNull(score);
        score.OnSinglePlayerCapture = () =>
        {
            if (Drone is { } d) d.Ai.TickTimer = 0;
        };
        score.OnSessionE0Changed = value => Economy.FE0 = value;
    }

    /// <summary>Message 6 with an explicit func_80066F78 probe (testable without a mission).</summary>
    public void Advance(int dt, Func<int[], int> groundHeight) =>
        AdvanceCore(dt, groundHeight, runBuildOrderSpawner: true);

    private void AdvanceCore(int dt, Func<int[], int> groundHeight, bool runBuildOrderSpawner)
    {
        _frameTime = unchecked(_frameTime + dt);
        // The damage of the last frame reaches the body before the tick reads it: the collision pass
        // writes the target's health, and +0x1C is the word the tick and the draw share.
        if (Drone is { } live && Target is { } targetBody) live.Body.F1C = targetBody.Health;
        // 800357C0.c:141-144: msg 6 returns 0 while +0xFA == 5, the drone tick does not run.
        if (Drone is { } d && d.Body.FA != 5)
        {
            PullFromBody(d);
            StrategicDroneTick.Tick(d.Drone, new TickWorld(this, d, groundHeight), dt);
        }
        if (Drone is { } sync && Target is { } after) after.Health = sync.Body.F1C;
        // 8004CE04.c:59-64 runs once per frame after the message 6 pass: negative health receives
        // message 4 (func_800357C0 answers it with the +0x100 countdown and re-arms the body once it
        // expires, 800357C0.c:148-161, instead of retiring it), otherwise a 0x4000 quartile latch
        // clears and refreshes slot spawns. The drone body is not in EntityWorld.Units, so its
        // deferred arm lives here and delegates to EntityWorld.ProcessDeferredUpdate.
        if (Target is { } deferred && SourceWorld is { } world)
        {
            _frameDelta = dt;
            world.ProcessDeferredUpdate(deferred);
        }
        if (Drone is { } rearmSync && Target is { } rearms) rearms.Health = rearmSync.Body.F1C;
        if (Target is { } moving) moving.RefreshCoord();
        // Opt-in port extension beyond retail: materialize build-order production and keep already
        // spawned units moving even when the drone is inactive or in state 5, unless the live CSAC
        // spawner owns unit movement on the scene.
        if (_enableBuildOrderSpawner && runBuildOrderSpawner)
        {
            _activeGroundHeight = groundHeight;
            try
            {
                if (Drone is not null) Spawner.SyncFromEconomy(Economy, Team, _sampleGround);
                Spawner.AdvanceUnits(dt, _sampleGround);
            }
            finally
            {
                _activeGroundHeight = null;
            }
        }
    }

    /// <summary>
    /// func_800357C0 message dispatch (800357C0.c:117-201): messages 1/2/6 answer locally, message 4
    /// counts the dead body down, and everything else reaches the flyer handler func_80032F3C after
    /// the msg 9/11/14 identity latch.
    /// </summary>
    /// <param name="target">The body block the base handler reads and writes.</param>
    internal int HandleDroneMessage(int message, EntityWorld world, SkyCaptainTarget target, object? data)
    {
        var body = Drone?.Body;
        if (body is null) return -1;
        switch (message)
        {
            case 1: return 0x138;                                                 // :135-136
            case 2: return 0;                                                     // :138-139 (already spawned)
            case 6: return 0;                                                     // :141-146 (ticked by Advance)
            case 4 when body.FA == 5:
                // :148-161: the corpse timer, then gRearmDroneWander.
                StepDeadDrone(Drone!, _frameDelta);
                return 0;
        }
        // :163-197: messages 9/11/14 raise the AI event word when the id is the local player's. The
        // port's source word carries the 0x8000 player-space flag (LevelScene.EnableFiring), which
        // ApplyBaseDamage strips with 0x7FFF.
        if (message is 9 or 11 or 14 && LocalPlayerId is { } player && Target is not null)
        {
            int id = message switch
            {
                // :163-170: message 9 reads the attacker from the record's +0x08 and compares its
                // +0x14 with the player's. The port's AreaHit carries that entity in Source; the
                // projectile blast has no live source entity, so its source word holds the
                // shooter-derived id instead - stripped of the 0x8000 flag like the other area hits.
                9 => data is AreaHit area
                    ? area.Source is { } attacker ? attacker.RecordId & 0x7FFF : (int)(area.SourceWord & 0x7FFFu)
                    : -1,
                14 => data is DirectHit hit ? (int)(hit.SourceWord & 0x3FFF) : -1,
                11 when data is ProjectileContact contact => contact.RecordId & 0x7FFF,
                11 => data is LiveEntity other ? other.RecordId : -1,
                _ => -1,
            };
            if (id == player) Economy.FE0 = 5;
        }
        return HoverHandler(message, world, target, data);
    }

    /// <summary>
    /// gHandleTumblingFlyer (80032F3C.c:61-101): message 4 makes the flyer tumble when it is neither
    /// falling nor down, and retires it otherwise; message 11/14 reach gEntityBaseHandler.
    /// </summary>
    private int HoverHandler(int message, EntityWorld world, SkyCaptainTarget target, object? data)
    {
        if (message == 4 && Drone is { } d
            && HoverEnemyTick.EnterDeathTumble(d.Body, () => Random.Next()))
            return 0;
        return LiveEntity.BaseHandler(message, target, world, data);
    }

    /// <summary>
    /// Message 4 of a dead body (800357C0.c:148-161): subtract the frame delta from +0x100 and re-arm
    /// the drone when the s16 result is no longer positive.
    /// </summary>
    private void StepDeadDrone(StrategicDrone d, int dt)
    {
        int diff = d.Body.F100 - dt;
        d.Body.F100 = unchecked((ushort)diff);
        if ((short)diff > 0) return;
        RearmDrone();
    }

    /// <summary>
    /// gRearmDroneWander (gRearmDroneWander.c:128-161) through the one port,
    /// <see cref="StrategicDroneHandler.RearmDroneWander"/>: health back to the spawn maximum, the AI
    /// record words restored, the attack target parked (func_80033608(self, 0), :139), mode 0 and the
    /// strategic position refreshed (func_800330E8, :142-143), the body back at its home position
    /// with a random heading and the initial state of the spawn (AI record +0x1D) re-armed.
    /// </summary>
    private void RearmDrone()
    {
        if (Drone is not { } d) return;
        StrategicDroneHandler.RearmDroneWander(d, new RearmWorld(this, d));
        if (Target is { } target)
        {
            target.Health = d.Body.F1C;
            target.RefreshCoord();
        }
    }

    /// <summary>The scene callees gRearmDroneWander reaches; the handler uses no other member.</summary>
    private sealed class RearmWorld : IStrategicDroneWorld
    {
        private readonly SkyCaptainSystem _sys;
        private readonly StrategicDrone _d;

        public RearmWorld(SkyCaptainSystem sys, StrategicDrone d)
        {
            _sys = sys; _d = d;
        }

        public int NextRandom() => _sys.Random.Next();
        public void SetSessionE0(int value) => _sys.Economy.FE0 = value;
        // func_80033608(self, 0): the null target path of the scene's attack-slot port.
        public void SetDroneAttackTarget(StrategicDrone drone) =>
            new TickWorld(_sys, _d, static _ => 0).SetDroneAttackTarget(_sys._strategy, null);
        public void UpdateDroneStrategicPosition(StrategicDrone drone) => _sys.UpdateStrategicPosition(_d);
        public void BuildBasisFromAxis(HoverEnemy o) => BuildBasis(o);

        public int FrameDelta => throw new NotSupportedException();
        public int PlayerUnk14 => throw new NotSupportedException();
        public int InitStrategicDrone(StrategicDrone drone) => throw new NotSupportedException();
        public void UpdateStrategicDrone(StrategicDrone drone) => throw new NotSupportedException();
        public int InitHoverEnemy(StrategicDrone drone) => throw new NotSupportedException();
        public int UpdateHoverEnemy(StrategicDrone drone) => throw new NotSupportedException();
        public int EntityBaseHandler(int message, StrategicDrone drone) => throw new NotSupportedException();
    }

    /// <summary>Copies the words the tick shares with the body (+0x1C/+0xDC/+0xF4/+0xF8/+0xFA).</summary>
    private static void PullFromBody(StrategicDrone d)
    {
        var o = d.Body; var s = d.Drone;
        s.Unk1C = o.F1C;
        s.BodyPos[0] = o.Pos[0]; s.BodyPos[1] = o.Pos[1]; s.BodyPos[2] = o.Pos[2];
        s.Pos[0] = o.DC[0]; s.Pos[1] = o.DC[1]; s.Pos[2] = o.DC[2];
        s.UnkF4 = o.F4;
        s.UnkF8 = o.F8;
        s.UnkFA = o.FA;
    }

    private static void PushToBody(StrategicDrone d)
    {
        var o = d.Body; var s = d.Drone;
        o.F1C = (short)s.Unk1C;
        o.DC[0] = s.Pos[0]; o.DC[1] = s.Pos[1]; o.DC[2] = s.Pos[2];
        o.F4 = s.UnkF4;
        o.F8 = s.UnkF8;
        o.FA = s.UnkFA;
    }

    /// <summary>func_800330E8 (800330E8.c:65-83): +0xDC from AI mode, +0x00 and +0x0C.</summary>
    private void UpdateStrategicPosition(StrategicDrone d)
    {
        var ai = d.Ai;
        var r = DroneStrategicPosition.Update(ai.Mode,
            new DronePosition(PosA[0], PosA[1], PosA[2]),
            new DronePosition(ai.Pos[0], ai.Pos[1], ai.Pos[2]),
            new DronePosition(d.Body.DC[0], d.Body.DC[1], d.Body.DC[2]), SessionE0);
        d.Body.DC[0] = r.Position.X; d.Body.DC[1] = r.Position.Y; d.Body.DC[2] = r.Position.Z;
        Economy.FE0 = r.SessionFieldE0;
    }

    /// <summary>Basis from the heading axis: row2 = axis, row0 = up x axis, row1 = axis x row0.</summary>
    private static void BuildBasis(HoverEnemy o)
    {
        int[] up = { 0, 0x10000, 0 };
        MechMath.GteCross(up, o.Dir, o.BasisRows[0]);
        MechMath.Normalize(o.BasisRows[0]);
        MechMath.GteCross(o.Dir, o.BasisRows[0], o.BasisRows[1]);
        o.BasisRows[2][0] = o.Dir[0]; o.BasisRows[2][1] = o.Dir[1]; o.BasisRows[2][2] = o.Dir[2];
    }

    /// <summary>
    /// World-space marker segments at the body (first light, no retail geometry): the three basis
    /// rows scaled to <paramref name="arm"/> position units, from <see cref="HoverEnemy.Pos"/>.
    /// </summary>
    public IReadOnlyList<((int X, int Y, int Z) A, (int X, int Y, int Z) B)> MarkerSegments(int arm = 0x8000)
    {
        if (!Visible) return Array.Empty<((int, int, int), (int, int, int))>();
        var o = Drone!.Body;
        var p = (o.Pos[0], o.Pos[1], o.Pos[2]);
        var list = new List<((int, int, int), (int, int, int))>(3);
        foreach (var row in o.BasisRows)
            list.Add((p, (o.Pos[0] + Fmul(row[0], arm), o.Pos[1] + Fmul(row[1], arm), o.Pos[2] + Fmul(row[2], arm))));
        return list;
    }

    /// <summary>func_80035184 (80035184.c:30-52): nearest type-16 unit by octagonal x/z distance from +0x50.</summary>
    public StrategicDroneTick.Type16Unit? FindNearestType16(out int distance)
    {
        unchecked
        {
            StrategicDroneTick.Type16Unit? best = null;
            int bestDist = 0;
            distance = 0;
            if (Drone is null) return null;
            var p = Drone.Body.Pos;
            // The +0xC8 & 0x20000 filter (:31) is a runtime flag; every listed unit counts.
            foreach (var u in Type16Units)
            {
                int x = p[0] - u.Pos[0];
                int s = x >> 31; x = (s + x) ^ s;
                int z = p[2] - u.Pos[2];
                s = z >> 31; z = (s + z) ^ s;
                int min = z < x ? z : x;
                int dist = x + (z - min / 2);
                if (best is null || dist < bestDist) { best = u; bestDist = dist; }
            }
            if (best is not null) distance = bestDist;
            return best;
        }
    }

    private static int Fmul(int a, int b) => unchecked((int)(((long)a * b) >> 16));

    /// <summary>The strategy, timer and mover services share one scene and one drone.</summary>
    internal sealed class TickWorld : StrategicDroneTick.IWorld, DroneStrategy.IWorld, IHoverEnemyWorld
    {
        private readonly SkyCaptainSystem _sys;
        private readonly StrategicDrone _d;
        private readonly Func<int[], int> _ground;

        public TickWorld(SkyCaptainSystem sys, StrategicDrone d, Func<int[], int> ground)
        {
            _sys = sys; _d = d; _ground = ground;
        }

        public int NextRandom() => _sys.Random.Next();
        public int Difficulty() => _sys.Difficulty;
        public int SessionWord => _sys.Difficulty;

        public StrategicDroneTick.Type16Unit? FindNearest(StrategicDroneTick.DroneEntity self, out int distance) =>
            _sys.FindNearestType16(out distance);

        /// <summary>func_8003526C (8003526C.c, gResetDroneApproach).</summary>
        public void ResetDroneApproach(StrategicDroneTick.DroneEntity self)
        {
            unchecked
            {
                var o = _d.Body;
                int old1C = self.Unk1C;               // s32 old1C = self->unk1C (gResetDroneApproach.c:64)
                o.F1C = (short)o.F1E;                 // self->unk1C = self->unk1E (:65)
                self.Unk1C = o.F1C;
                if (o.F20 != 0 && (o.Flags24 & 0x40000) == 0)
                    FlagQuartileChange(o, old1C);     // (:66-68)
                self.Ai.Limit = (short)(((short)o.F1E >> 1) - (NextRandom() & 0x3F));
                self.UnkFA = 0;
                PushToBody(_d);
                _sys.UpdateStrategicPosition(_d);     // writes +0xDC
                PullFromBody(_d);
                self.Ai.TickTimer = 0;
                self.UnkF4 = _sys.BaseF4;
                self.UnkF8 = self.Ai.PromoteTo;
                _sys.Economy.FE0 = 4;
            }
        }

        public void SetDroneAttackTarget(StrategicDroneTick.DroneEntity self) =>
            SetDroneAttackTarget(_sys._strategy, null);

        public void UpdateDroneStrategy(StrategicDroneTick.DroneEntity self)
        {
            _sys.StrategyCalls++;
            foreach (var unit in _sys._strategyUnits) unit.RefreshObjective();

            var strategy = _sys._strategy;
            strategy.Strats.Mode = self.Ai.Mode;
            strategy.Fa = self.UnkFA;
            strategy.C8Ref = _sys._strategyUnits.Find(u => ReferenceEquals(u.Hit, _d.Body.C8))?.Strategy;
            DroneStrategy.Tick(strategy, this);
            self.Ai.Mode = (byte)strategy.Strats.Mode;
            self.UnkFA = (byte)strategy.Fa;
        }

        public IEnumerable<DroneStrategy.StrategyUnit> Units => _sys._strategyUnits.Select(u => u.Strategy);
        public DroneStrategy.Glob G => _sys.Economy;
        public DroneStrategy.StrategyUnit? PlayerEntities => _sys._playerUnit?.Strategy;
        private static readonly byte[] DefaultClaimOrder = { 3, 2, 1, 0 };
        private static readonly byte[] AlternateClaimOrder = { 1, 0, 3, 2 };
        public byte[] SlotClaimOrder => DefaultClaimOrder;
        public byte[] AlternateSlotClaimOrder => AlternateClaimOrder;
        public int Sqrt12(int v) => MechMath.Sqrt12(v);
        public void SetSinglePlayerAiS4C(int value) => _sys._strategy.Strats.S4C = value;

        public void SetDroneAttackTarget(DroneStrategy.Self self, DroneStrategy.StrategyUnit? unit)
        {
            _sys.AttackTargetCalls++;
            var target = unit is null ? null : FindStrategyUnit(unit);
            var attack = _sys._attackTarget;
            // func_80033608.c:95: the null branch gates on the live owner slot mode (+0xA6),
            // not a separate mode field - the attack scheduler rewrites the live slot mode
            // through opcodes 0x1F-0x23 (8005FFB8.c:80-87), which a shadow mode never sees.
            bool modeChanged = target is null && _d.BodySlot.TargetClass06 != 4;
            bool targetChanged = target is not null && !ReferenceEquals(attack.Target, target.Target);
            attack.Set(target?.Target);
            self.Aq6 = attack.Mode;
            // func_80033608's null path parks the slot but leaves +0xB8 intact.
            if (target is not null)
            {
                self.B8Ref = unit;
                if (targetChanged)
                {
                    // The same call also writes the owner's own +0xB8/+0xBC
                    // (gSetDroneAttackTarget.c:83,87), which is the body slot at +0xA0:
                    // +0x18/+0x1C, so the hover-stepped descriptor is aimed at the same
                    // entity as the two AI slots (+0x50/+0x78).
                    _d.BodySlot.Target18 = target.Enemy;
                    _d.BodySlot.Target18Value = attack.CachedValue;
                }
                ApplyAttackMirror(_d.Slot0, attack.First, target, targetChanged);
                ApplyAttackMirror(_d.Slot1, attack.Second, target, targetChanged);
                return;
            }

            // func_80033608.c:91-104 (null branch): the live owner reload word (+0xB4) feeds
            // the owner retry (+0xB6) and both AI slot retries (+0x66/+0x8E); only when the
            // live owner mode (+0xA6) is not 4 do all three modes park at 4 and all three
            // values restore to the mirror base word (ai+0x1B, record +0x54). The body slot is
            // the owner block, so it takes the same writes as the two AI slots; the existing
            // target pointer is retained.
            short reload = _d.BodySlot.RetryReload14;               // :91 half = owner->valueB4
            _d.BodySlot.Retry16 = reload;                           // :94 owner->valueB6
            _d.Slot0.Retry16 = reload;                              // :93 mirror->value66
            _d.Slot1.Retry16 = reload;                              // :92 mirror->value8E
            if (modeChanged)
            {
                _d.BodySlot.TargetClass06 = 4;                      // :99 owner->modeA6
                _d.Slot0.TargetClass06 = 4;                         // :98 mirror->mode56
                _d.Slot1.TargetClass06 = 4;                         // :97 mirror->mode7E
                _d.BodySlot.Value08 = _d.Slot0.Value08 = _d.Slot1.Value08 =
                    attack.RestoredValue;                           // :101-104 <- mirror base word
            }
        }

        private static void ApplyAttackMirror(AttackSlot slot, DroneAttackMirror mirror,
            SceneStrategyUnit target, bool targetChanged)
        {
            if (targetChanged)
            {
                slot.Target18 = target.Enemy;
                slot.Target18Value = mirror.CachedValue;
            }
        }

        public void SetDronePursuitTarget(DroneStrategy.Self self, DroneStrategy.StrategyUnit unit)
        {
            var target = FindStrategyUnit(unit);
            var pursuit = _sys._pursuitTarget;
            pursuit.Set(target.Target);
            self.C8Ref = unit;
            self.Fa = pursuit.Dirty;
            _d.Body.C8 = target.Hit;
            _d.Body.CC = pursuit.CachedValue;
        }

        public void UpdateStrategicPosition(DroneStrategy.Self self)
        {
            _d.Ai.Mode = (byte)self.Strats.Mode;
            // The timer owns +0xDC until the hover tick pushes its shared words back.
            Array.Copy(_d.Drone.Pos, _d.Body.DC, 3);
            _sys.UpdateStrategicPosition(_d);
            Array.Copy(_d.Body.DC, _d.Drone.Pos, 3);
        }

        private SceneStrategyUnit FindStrategyUnit(DroneStrategy.StrategyUnit unit) =>
            _sys._strategyUnits.First(u => ReferenceEquals(u.Strategy, unit));

        /// <summary>func_8004D958: the unit leaves the search list.</summary>
        public void RetireEntity(StrategicDroneTick.Type16Unit unit) => _sys.Type16Units.Remove(unit);

        /// <summary>
        /// func_80060238 on ai+0x50 / ai+0x78 with (self, 0, 1) (8003532C.c:231-232). A slot without
        /// a definition returns at 80060238.c:159-161 until the game-side init fills it.
        /// </summary>
        public void StepAttackScheduler(StrategicDroneTick.AiState ai, int which, StrategicDroneTick.DroneEntity self, int delta)
        {
            StepSlot(which == 0 ? _d.Slot0 : _d.Slot1, delta);
        }

        private void StepSlot(AttackSlot slot, int delta)
        {
            var o = _d.Body;
            var owner = new EnemyEntity
            {
                Mode16 = o.Type,
                State1C = o.F1C,
                FlagWord24 = o.Flags24,
                // obj+0x14/+0x18 come from the spawn record (8002A5F4.c:116-118): the id the
                // fire tail saves into the shot request (gSpawnDirectShot.c:73,102) and the
                // team byte the class-4 filter of the search compares (8004E80C.c:130-132).
                Word14 = (ushort)(_sys.Record?.Id ?? 0),
                Team14 = (ushort)_sys.Team,
                Type18 = (byte)_sys.Team,
                PositionX = o.Pos[0], PositionY = o.Pos[1], PositionZ = o.Pos[2],
                // Entity +0x44 is the third row of the body basis (800324E0.c:17: the rows sit at
                // +0x2C/+0x38/+0x44). func_80019310 gBuildBasisZFromPair writes rows[2] = the +0x78
                // direction (80019310.c:46-49) at the hover tail (800324E0.c:382), and the spawn
                // basis func_800193F8 stores the same row (800193F8.c:52-60). The angle gate of
                // func_8005F6E8 dots this word against the aim vector (8005F6E8.c:302-320, dot at
                // :303), so the owner carries the live row. The hover tick steps the slots before
                // its tail rebuilds the basis (800324E0.c:373 before :382), so the row read here is
                // the previous frame's - exactly the word retail reads at +0x44.
                FacingX = o.BasisRows[2][0], FacingY = o.BasisRows[2][1], FacingZ = o.BasisRows[2][2],
                // Retail updates entity +0x5C via gGteTransformVerticesWide (800324E0.c:384) from
                // the model vertex table; HoverEnemy has no model transform yet, so +0x50 is used
                // as the world-space aim/visibility anchor.
                Vec5CX = o.Pos[0], Vec5CY = o.Pos[1], Vec5CZ = o.Pos[2],
                HeadingX = o.Dir[0], HeadingY = o.Dir[1], HeadingZ = o.Dir[2],
                LineOfSightProbe = _sys.LineOfSightProbe,
            };
            EnemyAttackScheduler.Step(slot, delta, owner, null, 1, _sys.AttackEnv);
        }

        public void CopyUnitPos(StrategicDroneTick.DroneEntity self, StrategicDroneTick.Type16Unit unit)
        {
            self.Pos[0] = unit.Pos[0]; self.Pos[1] = unit.Pos[1]; self.Pos[2] = unit.Pos[2];
        }

        /// <summary>func_800324E0 on the shared block.</summary>
        public void UpdateHoverEnemy(StrategicDroneTick.DroneEntity self, int delta)
        {
            PushToBody(_d);
            HoverEnemyTick.Tick(_d.Body, delta, this);
            PullFromBody(_d);
        }

        // IHoverEnemyWorld. 800324E0.c:330 samples the mission's coarse height grid bilinearly
        // (func_80069A38); the point probe func_80066F78 stays in use for gGetGroundHeight
        // (800324E0.c:368) and for callers without a grid.
        public int SampleHeightBilinear(int[] pos) =>
            _sys.HeightGrid is { } grid ? grid.Sample(pos) : _ground(pos);
        public int GetGroundHeight(int[] pos) => _ground(pos);
        /// <summary>
        /// The hover tick guards its own func_8004E80C search with <c>type != 0x25</c>
        /// (800324E0.c:167), so a type-0x25 body never runs it and this stays null without
        /// blocking anything: the +0xC8 word only steers the movement (800324E0.c:224-226).
        /// The attack slots take their target from the func_80033608 mirror into +0xB8/+0xBC
        /// (gSetDroneAttackTarget.c:83,87) or, without a cached target, from func_800600E8's
        /// search over <see cref="SkyCaptainSystem.AttackEnv"/>.Entities (the D_800A8F90 view).
        /// </summary>
        public HoverEnemyHit? FindTargetEntity(HoverEnemy o) => null;
        public void StepAttackScheduler(HoverEnemy o, int dt) => StepSlot(_d.BodySlot, dt); // gUpdateHoverEnemy.c:371-373

        /// <summary>
        /// func_8003B898 on the body block, e.g. the ground-impact call 800324E0.c:261:
        /// gSpawnEntitySlotTypes(o-&gt;f20, o, 0, (o-&gt;f19 &gt;&gt; 3) &amp; 0x1E, 2).
        /// </summary>
        public void SpawnEntitySlotTypes(int tableIndex, HoverEnemy o, RetireOwnerRecord? a2, int a3, int a4) =>
            _ = _sys.OnSpawnEntitySlotTypes?.Invoke(tableIndex, o, a2, a3, a4);
        public void FlagQuartileChange(HoverEnemy o, int previousHealth)
        {
            if (_sys.Target is not { } owner || _sys.SourceWorld is not { } world) return;
            owner.Health = o.F1C;
            owner.MaxHealth = unchecked((short)o.F1E);
            owner.Flags19 = o.F19;
            owner.SlotIndex = o.F20;
            LiveEntity.FlagQuartileChange(owner, world, previousHealth);
        }
        public int SessionWord13() => _sys.Difficulty;
        public int FrameTime() => _sys._frameTime;

        /// <summary>
        /// 800324E0.c:272-273: <c>gInterpretEntityScript(o-&gt;f98, 0, -1, o)</c> at the ground impact of a
        /// type-0x25 body; +0x98 is the record's retire script (8002A5F4.c:109), script 1775 of CONFT
        /// record 287, which awards the kill score and latches the defeat flag.
        /// </summary>
        public void RunDeathScript(HoverEnemy o) => _sys.RunScript?.Invoke(o.F98, 0, -1);

        public bool IsPlayerBlockClass(int id) => false;

        public void CreditPlayerKill() { }

        /// <summary>800324E0.c:162-165: gAdvanceAnimTrack on +0x120, then gSetModelFrame on +0x12C.</summary>
        public void AdvanceAnimation(HoverEnemy o, int dt)
        {
            if (o.Animation is not { } anim) return;
            anim.Advance(dt);
            o.F12C = anim.Frame;
        }
    }
}

/// <summary>
/// The Sky Captain body as the damage chain sees it. func_800357C0 (800357C0.c:117-201) is the
/// type-0x25 handler, and retail's pair collision sends message 11 or 14 to it exactly like to any
/// other entity in the query grid (800620D8.c:99-100); the port's entity list never holds the drone,
/// so this block hands the same messages to the same base handler.
/// </summary>
public sealed class SkyCaptainTarget : LiveEntity
{
    private readonly SkyCaptainSystem _system;

    internal SkyCaptainTarget(SkyCaptainSystem system, EntityRecord record)
    {
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(record);
        _system = system;
        RecordIdValue = record.Id;
        // gInitEntityBase copies the script offsets (8002A5F4.c:108-109), health, flags and the
        // slot column of the spawn definition (8002A5F4.c:127-138).
        DamageScript = record.Scripts.ElementAtOrDefault(0);
        RetireScript = record.Scripts.ElementAtOrDefault(1);
        FrameScript = record.Scripts.ElementAtOrDefault(2); // gInitEntityBase.c:107-110
        Health = MaxHealth = unchecked((short)record.Health);
        SlotIndex = (byte)record.U8(0x20);
        // gInitEntityBase seeds the model UV offset bytes from the spawn record
        // (8002A5F4.c:116-117); the type-0x25 handler draws message 3 through the base
        // handler (gEntityBaseHandler.c:83-87).
        Uv92 = (byte)record.U8(0x22);
        Uv93 = (byte)record.U8(0x23);
        SeedTeamAndGroup(record);
        if (system.Drone is { } drone)
        {
            Health = MaxHealth = unchecked((short)drone.Body.F1E);
            drone.Body.F98 = RetireScript;   // +0x98: the script the impact of :257 runs
        }
        RefreshCoord();
    }

    private int RecordIdValue { get; }

    /// <inheritdoc/>
    public override int RecordId => RecordIdValue;

    /// <inheritdoc/>
    public override int DispatchType => SkyCaptainSystem.SkyCaptainType;

    /// <summary>
    /// obj+0x5C for the projectile pair pass: the live body basis +0x2C applied to the selected 3DBB
    /// frame centre <c>o-&gt;f70</c> of the model at +0x28, the store gUpdateHoverEnemy.c:381-384 runs
    /// at the tail of every tick. Every path of the drone update func_8003532C ends in that routine
    /// (gUpdateStrategicDrone.c:233), so the Captain takes the same writer as a CSAC flyer.
    /// <see cref="LiveEntity.Coord"/> stays at obj+0x50 with the bounds of the committed frame; the
    /// pair test and the banded radial walk both read the transformed centre.
    /// </summary>
    public override CollisionCoord? PairCoord
    {
        get
        {
            // A null Coord is the grounded corpse, whose flag 4 keeps it out of the pair pass.
            if (Coord is null) return null;
            return BodyCoord ?? Coord;
        }
    }

    private CollisionCoord? BodyCoord
    {
        get
        {
            if (_system.Drone is not { } d ||
                _system.ModelSource?.Invoke(_system.ModelId) is not { } model) return null;
            var body = d.Body;
            var basis = new int[9];
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                    basis[r * 3 + c] = body.BasisRows[r][c];
            return CollisionCoord.FromModel(body.Pos[0], body.Pos[1], body.Pos[2], model,
                Math.Max(0, (int)body.F12C), basis);
        }
    }

    /// <summary>
    /// obj+0x5C/+0x68 for the message-12 query. The grounded corpse leaves the pair pass through its
    /// flag word, not by losing the coordinate, so this does not follow <see cref="PairCoord"/>'s null.
    /// </summary>
    public override CollisionCoord QueryCoord => BodyCoord ?? base.QueryCoord;

    /// <inheritdoc/>
    public override int Word54 => _system.Drone?.Body.Pos[1] ?? 0;

    /// <summary>obj+0x84: written once at spawn (gInitHoverEnemy.c:233).</summary>
    public override int Word84 => _system.Drone?.Body.F84 ?? 0;

    /// <inheritdoc/>
    public override (int X, int Z) GroundPosition =>
        _system.Drone is { } d ? (d.Body.Pos[0], d.Body.Pos[2]) : (0, 0);

    /// <summary>
    /// The drone body behind this block, for a reader that needs its <c>+0x78</c>/<c>+0x84</c>
    /// pair: the action-2 aim marches along the locked target's own direction and speed
    /// (gWeaponFireDispatch.c:198-205), and for the Captain those are the hover body words
    /// gUpdateHoverEnemy.c:346-356 advance and gInitHoverEnemy.c:233 stored.
    /// </summary>
    internal HoverEnemy? DroneBody => _system.Drone?.Body;

    /// <summary>
    /// obj+0x28 coordinate: position +0x50 with the radius, height and width of the instance's
    /// committed 3DBB record. func_80013AF0 initialises them from frame 0 and gSetModelFrame.c:70-76
    /// replaces all three on every frame change, which the flyer tick runs right after the track
    /// advance (800324E0.c:162-165) - so the record is the one of obj+0x12C, not frame 0.
    /// </summary>
    internal void RefreshCoord()
    {
        // The grounded corpse carries flag 4 in retail and is out of the pair pass until rearm.
        if (_system.Drone is not { Body.FA: not 5 } d) { Coord = null; return; }
        var bounds = _system.ModelSource?.Invoke(_system.ModelId)?.FrameBounds;
        var o = d.Body;
        int record = (uint)o.F12C < (uint)(bounds?.Count ?? 0) ? o.F12C : 0;
        Coord = bounds is { Count: > 0 }
            ? CollisionCoord.FromFrameBounds(o.Pos[0], o.Pos[1], o.Pos[2], bounds, record)
            : new CollisionCoord(o.Pos[0], o.Pos[1], o.Pos[2], 0, 0, 0);
    }

    /// <inheritdoc/>
    public override int HandleMessage(int message, EntityWorld world, object? data)
    {
        ArgumentNullException.ThrowIfNull(world);
        int result = _system.HandleDroneMessage(message, world, this, data);
        // The damage of message 11/14 lands in +0x1C, the word the tick and the draw read.
        if (_system.Drone is { } d) d.Body.F1C = Health;
        return result;
    }
}
