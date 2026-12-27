using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// pkg-1229: message 12 (<c>gQueryBaseEntityField</c>, <c>func_8002AB8C</c>) on every receiver class
/// the shipped missions put into D_8009FA40, D_8009FA58 or the drone block. Expected values come from
/// the raw tACT bytes and the C writers of the queried words, not from the port's own accessors.
/// </summary>
public sealed class BaseEntityReceiverQueryTests
{
    private const int FieldQueryMessage = 12;
    private const string Conft = "PA/CONFT.MIS";
    private const string M2C = "CW/M2C.MIS";

    /// <summary>Every shipped playable mission (FE.MIS is the menu archive).</summary>
    private static readonly string[] Missions =
    {
        "PA/CONFT.MIS", "PA/HK.MIS", "PA/JOKE.MIS", "PA/OVMP.MIS", "PA/SLIM.MIS",
        "CW/LAX1.MIS", "CW/LAX2.MIS", "CW/M1A1.MIS", "CW/M2C.MIS", "CW/M3A.MIS",
        "CW/M3B.MIS", "CW/M4A1.MIS", "CW/OV.MIS", "CW/UN.MIS",
    };

    private static LevelScene Load(string name)
    {
        string? path = RetailMissions.Find(name);
        Assert.True(path is not null, $"{name} is absent next to the other retail missions");
        var scene = new LevelScene(path!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        return scene;
    }

    /// <summary>The scene's receivers: the entity list, the player slots and the drone's block.</summary>
    private static List<LiveEntity> Receivers(LevelScene scene)
    {
        var list = scene.Entities!.Units.ToList();
        if (scene.PlayerUnit is { } first) list.Add(first);
        if (scene.SecondPlayerUnit is { } second) list.Add(second);
        if (scene.SkyCaptain?.Target is { } drone) list.Add(drone);
        return list;
    }

    /// <summary>
    /// The records that can have created <paramref name="entity"/>: its own type, the parent of a
    /// type-11 base or kind-6 twin (gInitObjectFromDef.c:283-321) or the carrier of a mounted part.
    /// </summary>
    private static List<EntityRecord> SourcesOf(LiveEntity entity, ILookup<int, EntityRecord> byId) =>
        byId[entity.RecordId].Where(r => r.Type == entity.DispatchType
            || entity.DispatchType == 11 && r.Type is 8 or 33 or 36
            || entity.DispatchType == 6 && r.Type == 33
            || entity.DispatchType == 0x15 && r.Type is 20 or 28).ToList();

    private static (short, short, uint, byte, byte, int, int, int, int, short, byte) Words(LiveEntity e) =>
        (e.Health, e.MaxHealth, e.Flags, e.Group17, e.Team18, e.Word50, e.Word54, e.Word58, e.Word84,
            e.Word1A, e.Flags19);

    /// <summary>
    /// Loads all fourteen missions and asks every receiver selectors 0-4 and 6-9. Health, group and
    /// team are the record's +0x18/+0x1D/+0x1C (gInitEntityBase.c:118,120,129); +0x84 is the
    /// base-create 0, except that a flyer holds <c>((s16)(+0x46) &lt;&lt; 12) / 300 &gt;&gt; 8</c>
    /// (gInitHoverEnemy.c:232-233); selector 6 is the s16 +0x44 on a routed class-5/26 mover
    /// (0x800385FC, 0x8002C538) and 0 elsewhere. No query changes a word.
    /// </summary>
    [MissionFact(Conft)]
    public void EveryLoadedReceiver_AnswersItsRecordWords()
    {
        var seen = new SortedDictionary<string, int>();
        var failures = new List<string>();
        int groups = 0, teams = 0, movers = 0, targets = 0;
        foreach (string name in Missions)
        {
            var scene = Load(name);
            var world = scene.Entities!;
            var byId = MissionEntities.Parse(File.ReadAllBytes(RetailMissions.Find(name)!))
                .Where(r => r.Type < 40).ToLookup(r => r.Id);
            foreach (var entity in Receivers(scene))
            {
                string kind = entity.GetType().Name;
                if (entity is PlayerUnit or SkyCaptainTarget)
                {
                    // Op 47 reaches them by tag although the port lists them outside the entity world.
                    // For a player tag, gSpawnCompanionEntity.c:95 copies the tag to the companion and
                    // gSpawnQueuedEntity.c:54-59 appends the companion before the player in D_8009FA40,
                    // so gSendMessageByTag.c:44-46 answers from the companion first.
                    var ask = scene.PurchasePads!.VmState.OnQueryMessageByTag!;
                    Assert.DoesNotContain(world.Units, u => (u.RecordId & 0xFFFF) == entity.RecordId);
                    var expectedReceiver = entity is PlayerUnit playerUnit
                        ? Assert.IsType<PlayerCompanionEntity>(playerUnit.ChildDC)
                        : entity;
                    Assert.All(new[] { 0, 1, 2, 3, 4, 7, 8 }, s =>
                        Assert.Equal(expectedReceiver.HandleMessage(FieldQueryMessage, world, s), ask(entity.RecordId, s)));
                    if (entity is PlayerUnit p)
                    {
                        // Confirm the companion's elevated model-point-0 Y word differs from the player's own Y.
                        Assert.NotEqual(p.HandleMessage(FieldQueryMessage, world, 2), ask(entity.RecordId, 2));
                    }
                    Assert.NotEqual(0, ask(entity.RecordId, 0));
                    Assert.Equal(0, ask(0xBEEF, 0));
                }
                seen[kind] = seen.GetValueOrDefault(kind) + 1;
                var before = Words(entity);
                int Ask(int selector) => entity.HandleMessage(FieldQueryMessage, world, selector);
                (int Health, int Group, int Team, int X, int Z, int Speed) actual =
                    (Ask(0), Ask(7), Ask(8), Ask(1), Ask(3), Ask(4));
                int six = Ask(6), nine = Ask(9), y = Ask(2);
                if (!before.Equals(Words(entity))) failures.Add($"{name} {kind} {entity.RecordId}: side effect");
                int? height = entity switch
                {
                    CactType11Entity e => e.Y,
                    CactClassFiveEntity e => e.Y,
                    CactLinkedPropBase e => e.Y,
                    LinkedPropBaseEntity e => e.Y,
                    ResupplyActorEntity e => e.Y,
                    MountedCarrierChildEntity e => e.Part.Position.Y,
                    CaptureObjective e => e.Pose.Ty,
                    ObjectiveChildPart e => e.Parent!.Y,
                    PlayerUnit e => e.WorldY,
                    SkyCaptainTarget => scene.SkyCaptain!.Drone!.Body.Pos[1],
                    _ => null,                                      // pads, pickups and markers: below
                };
                if (height is { } expectedY ? y != expectedY : entity.DispatchType is not (14 or 16 or 35))
                    failures.Add($"{name} {kind} {entity.RecordId}: y {y}, expected {height}");

                var sources = SourcesOf(entity, byId);
                if (sources.Count == 0)
                {
                    failures.Add($"{name} {kind} {entity.RecordId}: no source record");
                    continue;
                }
                // A linked turret or outpost stands on a part vertex of its base (gInitObjectFromDef.c:317,385-386).
                bool moved = entity is MountedCarrierChildEntity or PlayerUnit or SkyCaptainTarget or CaptureObjective
                        or CactLinkedPropChildEntity or CactLinkedPropEntity { DispatchType: 8 or 33 }
                    || entity is CactClassFiveEntity { RailMover.Network: not null }
                    || entity is SpawnedCsacUnit { IsMobile: true };
                bool Matches(EntityRecord r)
                {
                    int speed = r.Type is 9 or 37 ? (unchecked((short)r.U16(0x46)) << 12) / 300 >> 8 : 0;
                    int arg = entity is CactClassFiveEntity { RailMover.Network: not null }
                        ? unchecked((short)r.U16(0x44)) : 0;
                    int health = unchecked((short)r.U16(0x18));
                    // gInitStrategicDrone.c:184-186 with the round word 0: +0x1E -= ((7 - 0) >> 1) * (+0x1E >> 2).
                    if (r.Type == 37) health -= 3 * (health >> 2);
                    return actual.Health == health && actual.Group == r.U8(0x1D)
                        && actual.Team == r.U8(0x1C) && actual.Speed == speed && nine == 0 && six == arg
                        && (moved || (actual.X, actual.Z) == (r.X, r.Z));
                }
                if (sources.Find(Matches) is not { } source)
                    failures.Add($"{name} {kind} type {entity.DispatchType} id {entity.RecordId}: {actual} six {six} "
                        + $"nine {nine}, record {(sources[0].U16(0x18), sources[0].U8(0x1D), sources[0].U8(0x1C))}");
                else
                {
                    if (source.U8(0x1D) != 0) groups++;
                    if (source.U8(0x1C) != 0) teams++;
                    if (six != 0) targets++;
                    if (actual.Speed != 0) movers++;
                }
            }
        }
        Assert.True(failures.Count == 0, $"{failures.Count}:\n" + string.Join("\n", failures.Take(40)));
        // The sweep reached every class, and the compared words are not all zero.
        foreach (string kind in new[]
                 {
                     nameof(CactType11Entity), nameof(CactClassFiveEntity), nameof(CactLinkedPropEntity),
                     nameof(CactLinkedPropChildEntity), nameof(LinkedPropBaseEntity), nameof(MountedCarrierChildEntity),
                     nameof(ResupplyActorEntity), nameof(Type35MarkerEntity), nameof(CaptureObjective),
                     nameof(ObjectiveChildPart), nameof(PlayerUnit), nameof(SkyCaptainTarget),
                     "AttachmentEntity", "PickupEntity",
                 })
            Assert.True(seen.ContainsKey(kind), $"{kind} was never loaded: {string.Join(", ", seen)}");
        Assert.True(groups > 100 && teams > 100 && movers > 0 && targets > 0,
            $"groups {groups} teams {teams} speeds {movers} selector-6 {targets}");
    }

    /// <summary>
    /// The 0x41/0x42/0x43 arms (gDispatchQueuedEntityCommands.c:142-150) write the one byte the query,
    /// the class views and a later command match read - on one entity of every class that stores
    /// commands (gSendEntityCommand drops them for types 2 and 21).
    /// </summary>
    [MissionFact(Conft)]
    public void CommandArms_MoveTheAnswersOfEveryReceiverClass()
    {
        var done = new HashSet<string>();
        foreach (string name in new[] { Conft, M2C, "CW/M1A1.MIS" })
        {
            var scene = Load(name);
            var world = scene.Entities!;
            var pads = scene.PurchasePads!;
            foreach (var entity in world.Units.ToList())
            {
                if (entity.DispatchType == 0x15 || !done.Add(entity.GetType().Name)) continue;
                world.CullActive(entity.GroundPosition.X, entity.GroundPosition.Z);
                Assert.Contains(entity, world.Active);
                Assert.True(pads.SendEntityCommand(entity, 0x41, 73));
                Assert.True(pads.SendEntityCommand(entity, 0x42, 250));
                Assert.True(pads.SendEntityCommand(entity, 0x43, 131));
                pads.RunEntityCommands(world);
                Assert.Equal(73, entity.HandleMessage(FieldQueryMessage, world, 0));
                Assert.Equal(250, entity.HandleMessage(FieldQueryMessage, world, 7));
                Assert.Equal(131, entity.HandleMessage(FieldQueryMessage, world, 8));
                if (entity is IEntityCommandTarget target) Assert.Equal(250, target.CommandGroup);
                if (entity is ICsacNodeId node) Assert.Equal((250, 131), (node.Field17, node.Field18));
                if (entity is CaptureObjective outpost) Assert.Equal((250, 131), (outpost.Group, outpost.Team));
                if (entity is Type35MarkerEntity marker) Assert.Equal(131, marker.Team);
            }
        }
        Assert.Superset(new HashSet<string>
        {
            nameof(CactType11Entity), nameof(CactClassFiveEntity), nameof(CactLinkedPropEntity),
            nameof(LinkedPropBaseEntity), nameof(Type35MarkerEntity), nameof(CaptureObjective),
            nameof(ObjectiveChildPart), "AttachmentEntity", "PickupEntity",
        }, done);
    }

    /// <summary>
    /// A captured outpost and its child part answer the claimant's team: gTryCaptureObjective.c:200-201
    /// writes the same +0x18 bytes, while the record's group stays.
    /// </summary>
    [MissionFact(Conft)]
    public void Capture_MovesTheTeamAnswerOfTheOutpostAndItsPart()
    {
        var scene = Load(Conft);
        var world = scene.Entities!;
        var outpost = world.Units.OfType<CaptureObjective>().First();
        int group = outpost.HandleMessage(FieldQueryMessage, world, 7);
        Assert.NotEqual(0, group);
        Assert.Equal(0, outpost.HandleMessage(FieldQueryMessage, world, 8));
        var claimant = new CaptureCandidate(0x3210, 5, outpost.TeamB, outpost.X, outpost.Y, outpost.Z, 0);
        Assert.Equal(2, outpost.TryCapture(claimant));
        foreach (var entity in new LiveEntity[] { outpost, outpost.ChildPart! })
        {
            Assert.Equal(outpost.TeamB, entity.HandleMessage(FieldQueryMessage, world, 8));
            Assert.Equal(group, entity.HandleMessage(FieldQueryMessage, world, 7));
        }
    }

    /// <summary>
    /// Selector 4 on moving entities: the rail movers' and the walker's +0x84 are 0 at spawn and the
    /// live speed afterwards (gStepPathMover.c:183, gTickOnFootPhysics.c:912), and selectors 1-3
    /// follow the position.
    /// </summary>
    [MissionFact(M2C)]
    public void MovingReceivers_AnswerTheirLiveSpeedAndPosition()
    {
        var scene = Load(M2C);
        var world = scene.Entities!;
        var player = scene.PlayerUnit!;
        var start = world.Units.OfType<CactClassFiveEntity>().ToDictionary(m => m, m => (m.X, m.Y, m.Z));
        Assert.All(start.Keys, m => Assert.Equal(0, m.HandleMessage(FieldQueryMessage, world, 4)));

        int driven = 0, playerSpeed = 0;
        foreach (var mover in start.Keys.Where(m => m.RailMover is { IsInitialized: true }).Take(12))
            for (int i = 0; i < 90; i++)
            {
                mover.HandleMessage(6, world, RetailClock.TicksPerFrame);
                var rail = mover.RailMover!;
                Assert.Equal(rail.CurrentSpeed, mover.HandleMessage(FieldQueryMessage, world, 4));
                if (rail.CurrentSpeed == 0) continue;
                driven++;
                Assert.Equal((mover.X, mover.Y, mover.Z), (mover.HandleMessage(FieldQueryMessage, world, 1),
                    mover.HandleMessage(FieldQueryMessage, world, 2), mover.HandleMessage(FieldQueryMessage, world, 3)));
            }
        Assert.True(driven > 0, "no shipped mover drove");

        for (int i = 0; i < 40; i++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0x00100000, AnalogPad.Digital);
            Assert.Equal(scene.Walker!.Speed, player.HandleMessage(FieldQueryMessage, world, 4));
            playerSpeed = Math.Max(playerSpeed, scene.Walker!.Speed);
        }
        if (playerSpeed == 0)
        {
            // The pad word above may not steer this loadout; the word itself is the body's +0x84.
            scene.Walker!.Speed = 0x123;
            Assert.Equal(0x123, player.HandleMessage(FieldQueryMessage, world, 4));
        }
    }

    /// <summary>
    /// A Csac-spawned mover runs the same handler as a Cact one: gHandleType5Entity (0x800385FC, also
    /// the default arm of types 20 and 28) and gHandleType26Entity (0x8002C538) answer selector 6 with
    /// +0x11E and every other selector from the base; type 29 (gHandleGroundPairEntity.c:58-60)
    /// answers message 12 with 0, and a type-11 unit has no selector 6.
    /// </summary>
    [MissionFact("CW/UN.MIS")]
    public void SpawnedUnits_KeepTheirHandlersMessage12Arm()
    {
        int nonzero = 0;
        var types = new HashSet<int>();
        foreach (string name in Missions)
        {
            var bytes = File.ReadAllBytes(RetailMissions.Find(name)!);
            var networks = Load(name).CsacSpawner!.PathNetworks;
            foreach (var record in MissionEntities.Parse(bytes).Where(r =>
                         r.Container == EntityContainer.Csac && r.Type is 5 or 9 or 11 or 20 or 26 or 28 or 29))
            {
                var world = new EntityWorld();
                var slot = new CsacSpawnerSlot(record, EntityTypeDispatch.ResolveHandler(record.Type),
                    respawnDelay: 0, maxConcurrent: 1, flags: 0, remainingCount: 1, initialTimer: 0);
                var unit = new SpawnedCsacUnit(1, slot, spawnMode: 0,
                    pathNetwork: CactClassFiveLoader.ResolvePathNetwork(record, networks), nextRandom: () => 0x400);
                world.Spawn(unit);
                int Ask(int selector) => unit.HandleMessage(FieldQueryMessage, world, selector);
                types.Add(record.Type);
                if (record.Type == 29)
                {
                    Assert.All(Enumerable.Range(0, 10), s => Assert.Equal(0, Ask(s)));
                    continue;
                }
                bool routed = record.Type is 5 or 20 or 26 or 28 && unit.RailMover is not null;
                int expected = routed ? unchecked((short)record.U16(0x44)) : 0;
                Assert.Equal(expected, Ask(6));
                if (expected != 0) nonzero++;
                Assert.Equal(unchecked((short)record.U16(0x18)), Ask(0));
                Assert.Equal(record.U8(0x1D), Ask(7));
                Assert.Equal(record.U8(0x1C), Ask(8));
                Assert.Equal(0, Ask(9));
                Assert.Equal(record.Type == 9 ? (unchecked((short)record.U16(0x46)) << 12) / 300 >> 8 : 0, Ask(4));

                // One live byte: the query, the group match of op 57 and the node view move together.
                unit.Group17 = 99;
                Assert.Equal((99, 99, 99, 99), (Ask(7), ((IEntityCommandTarget)unit).CommandGroup,
                    ((ICsacNodeId)unit).Field17, EntityCommandDispatch.GroupOf(unit)));
            }
        }
        Assert.Superset(new HashSet<int> { 5, 9, 11, 20, 26, 28, 29 }, types);
        Assert.True(nonzero > 0, "no shipped Csac mover carries a selector-6 word");
    }

    /// <summary>
    /// Selector 5 of every receiver in a split scene with both real players: the gap to the nearer
    /// player, written out here from the +0x5C centre and +0x68 radius the C stores for the class.
    /// </summary>
    [MissionFact(M2C)]
    public void SplitScene_SelectorFiveMeasuresFromEachClassesOwnCentre()
    {
        var scene = new LevelScene(RetailMissions.Find(M2C)!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        var frontEnd = new PrecinctAssaultFrontEnd();
        frontEnd.SelectCrimeWar2P(3);
        scene.EnableFiring(frontEnd.Session);
        scene.EnableSecondPlayer();
        var world = scene.Entities!;
        foreach (var mover in world.Units.OfType<CactClassFiveEntity>().ToList())
            for (int i = 0; i < 30; i++) mover.HandleMessage(6, world, RetailClock.TicksPerFrame);

        var players = new[] { world.PlayerEntitySlot!(0)!.Value, world.PlayerEntitySlot(1)!.Value };
        var classes = new HashSet<string>();
        int positive = 0, clamped = 0;
        foreach (var entity in Receivers(scene))
        {
            // The centre from the raw model frame record, for the classes whose basis is public.
            (int X, int Y, int Z, int Radius) centre = entity switch
            {
                CactClassFiveEntity { Model: { } model } m =>
                    Centre(model, m.Animation?.Frame ?? 0, m.Basis, m.X, m.Y, m.Z),
                CactType11Entity t => Centre(t.Model, t.Animation.Frame, t.Basis, t.X, t.Y, t.Z),
                LinkedPropBaseEntity b => Centre(b.Model, 0, b.Basis, b.X, b.Y, b.Z),
                ResupplyActorEntity r => Centre(r.Model, r.Animation.Frame, ModelPartPose.Identity, r.X, r.Y, r.Z),
                PlayerUnit p => At(ReferenceEquals(p, scene.PlayerUnit) ? players[0] : players[1]),
                _ => (entity.QueryCoord.X, entity.QueryCoord.Y, entity.QueryCoord.Z, entity.QueryCoord.Radius),
            };
            Assert.Equal(centre, (entity.QueryCoord.X, entity.QueryCoord.Y, entity.QueryCoord.Z, entity.QueryCoord.Radius));
            int min = int.MaxValue;
            foreach (var p in players)
                min = Math.Min(min, Octagonal(centre.X - p.X, centre.Y - p.Y, centre.Z - p.Z) - (centre.Radius + p.Radius));
            int expected = Math.Max(0, min);
            Assert.True(expected == entity.HandleMessage(FieldQueryMessage, world, 5),
                $"{entity.GetType().Name} {entity.RecordId}: expected {expected}, "
                + $"got {entity.HandleMessage(FieldQueryMessage, world, 5)}");
            classes.Add(entity.GetType().Name);
            if (expected > 0) positive++; else clamped++;
        }
        Assert.Contains(nameof(CactClassFiveEntity), classes);
        Assert.Contains(nameof(CactType11Entity), classes);
        Assert.Contains(nameof(PlayerUnit), classes);
        Assert.True(positive > 0 && clamped >= 2, $"positive {positive}, clamped {clamped}"); // both players overlap themselves
    }

    /// <summary>
    /// The +0x5C words of the classes the port keeps out of its collision passes: a type-35 marker has
    /// no model and keeps the source position (gInitEntityBase.c:160), a trigger pad has the snapped
    /// position and the radius +0x24 &lt;&lt; 4 (gInitTriggerAttachmentEntity.c:111,150), an outpost its
    /// transformed vertex, and a pickup the source position until its first tick, then its frame centre
    /// under the spin yaw (gHandleRotatingPropMsg.c, case 6).
    /// </summary>
    [MissionFact(Conft)]
    public void QueryCoordinates_OfReceiversOutsideTheCollisionPasses()
    {
        var scene = Load(Conft);
        var world = scene.Entities!;
        var records = MissionEntities.Parse(File.ReadAllBytes(RetailMissions.Find(Conft)!));

        var marker = world.Units.OfType<Type35MarkerEntity>().Single();
        var source = records.Single(r => r.Type == 35);
        Assert.Equal(new CollisionCoord(source.X, source.Y, source.Z, 0, 0, 0), marker.QueryCoord);
        Assert.Equal(source.Y, marker.HandleMessage(FieldQueryMessage, world, 2));

        var pads = world.Units.Where(e => e.DispatchType == 14).ToList();
        Assert.NotEmpty(pads);
        foreach (var pad in pads)
        {
            var record = records.Single(r => r.Type == 14 && r.Id == pad.RecordId);
            Assert.Equal(scene.PurchasePads!.FindPad(pad.RecordId)!.WorldY, pad.HandleMessage(FieldQueryMessage, world, 2));
            Assert.Equal((record.X, record.Z, unchecked((short)record.U16(0x24)) << 4),
                (pad.QueryCoord.X, pad.QueryCoord.Z, pad.QueryCoord.Radius));
            Assert.Equal(pad.Word54, pad.QueryCoord.Y);
        }

        foreach (var outpost in world.Units.OfType<CaptureObjective>())
        {
            Assert.Equal(outpost.ReferenceVertex, (outpost.QueryCoord.X, outpost.QueryCoord.Y, outpost.QueryCoord.Z));
            Assert.Equal(outpost.Model!.FrameBounds[0][6] << 4, outpost.QueryCoord.Radius);
            Assert.Equal((outpost.Pose.Tx, outpost.Pose.Ty, outpost.Pose.Tz), (outpost.Word50, outpost.Word54, outpost.Word58));
            var part = outpost.ChildPart!;
            Assert.Equal(Centre(scene.ModelById(part.ModelId)!, 0, ScriptRender.Rotation(outpost.ChildAngle, 0, 0).W,
                    outpost.X, outpost.Y, outpost.Z),
                (part.QueryCoord.X, part.QueryCoord.Y, part.QueryCoord.Z, part.QueryCoord.Radius));
        }

        // The drone's block keeps the body's centre while the grounded corpse is out of the pair pass.
        var body = scene.SkyCaptain!.Drone!.Body;
        var drone = scene.SkyCaptain.Target!;
        var rows = body.BasisRows.SelectMany(row => row).ToArray();
        var centre = Centre(scene.ModelById(scene.SkyCaptain.ModelId)!, Math.Max(0, (int)body.F12C), rows,
            body.Pos[0], body.Pos[1], body.Pos[2]);
        Assert.Equal(centre, (drone.QueryCoord.X, drone.QueryCoord.Y, drone.QueryCoord.Z, drone.QueryCoord.Radius));
        var state = body.FA;
        body.FA = 5;
        drone.RefreshCoord();
        Assert.Null(drone.PairCoord);
        Assert.Equal(centre, (drone.QueryCoord.X, drone.QueryCoord.Y, drone.QueryCoord.Z, drone.QueryCoord.Radius));
        body.FA = state;
        drone.RefreshCoord();

        int offAxis = 0;
        var pickups = world.Units.Where(e => e.DispatchType == 16).ToList();
        Assert.NotEmpty(pickups);
        foreach (var pickup in pickups)
        {
            var record = records.Single(r => r.Type == 16 && r.Id == pickup.RecordId);
            var model = scene.ModelById(record.Model())!;
            Assert.True(unchecked((short)record.U16(0x38)) < 0);                              // every shipped one spins
            int step = ((unchecked((short)record.U16(0x3A)) << 4) / 218) >> 4;
            Assert.NotEqual(0, step);
            Assert.Equal((record.X, record.Y, record.Z, model.FrameBounds[0][6] << 4),
                (pickup.QueryCoord.X, pickup.QueryCoord.Y, pickup.QueryCoord.Z, pickup.QueryCoord.Radius));
            pickup.HandleMessage(6, world, 5);
            pickup.HandleMessage(6, world, 7);
            var basis = new int[9];
            MechWalker.RotationMatrix((12 * step) & 0xFFF, 0, 0, basis);
            Assert.Equal(Centre(model, 0, basis, record.X, pickup.Word54, record.Z),
                (pickup.QueryCoord.X, pickup.QueryCoord.Y, pickup.QueryCoord.Z, pickup.QueryCoord.Radius));
            if ((model.FrameBounds[0][0], model.FrameBounds[0][2]) != (0, 0)) offAxis++;
        }
        Assert.True(offAxis > 0);   // the yaw is visible in the coordinate
    }

    /// <summary>
    /// Two rules no shipped record separates: a marker above ground keeps its source height
    /// (gInitType35Entity never snaps it), and an outpost part's centre turns with the part's own yaw
    /// (gInitType11Entity.c:170-186) - shown with an off-axis shipped model as the part.
    /// </summary>
    [MissionFact(Conft)]
    public void MarkerHeightAndTurnedPart_ComeFromTheirOwnRecordWords()
    {
        var world = new EntityWorld();
        var records = MissionEntities.Parse(File.ReadAllBytes(RetailMissions.Find(Conft)!));
        var marker = Type35MarkerEntity.FromRecord(records.Single(r => r.Type == 35) with { Y = 0x1234 });
        Assert.Equal(0x1234, marker.HandleMessage(FieldQueryMessage, world, 2));
        Assert.Equal(0x1234, marker.QueryCoord.Y);

        var model = new MisFile(RetailMissions.Find(Conft)!).Models
            .First(m => m.FrameBounds.Count > 0 && m.FrameBounds[0][2] != 0);
        var outpost = new CaptureObjective(112, 0x10000, 0x200, 0x20000, 1, 2, 1, 2, 0, 0, 0,
            childModelId: model.Id, childAngle: 0x400);
        var part = outpost.ChildPart!;
        part.Coord = CollisionCoord.FromModel(outpost.X, outpost.Y, outpost.Z, model);   // the scene's binding
        var expected = Centre(model, 0, ScriptRender.Rotation(0x400, 0, 0).W, 0x10000, 0x200, 0x20000);
        Assert.Equal(expected, (part.QueryCoord.X, part.QueryCoord.Y, part.QueryCoord.Z, part.QueryCoord.Radius));
        Assert.NotEqual(part.PairCoord!.Value.X, part.QueryCoord.X);
    }

    /// <summary>
    /// A player's shot answers as the type-2 entity it is: the shooter's team and group
    /// (gSpawnDirectShot.c:76-77), spawn health 0x28 until its contact sets -1, and the speed scale at
    /// +0x84 (gProjectileInit.c:198).
    /// </summary>
    [Fact]
    public void ProjectileContact_AnswersTheShootersBytesAndItsSpeed()
    {
        var world = new EntityWorld { PlayerEntitySlot = slot => new PlayerQuerySlot(slot == 0 ? 0x4000 : 0x9000, 0, 0, 0x100) };
        var shot = new ProjectileContact(12, damage: 40, slotIndex: 0, x: 1, z: 3, y: 2)
        {
            Kind = 131, Group17 = 250, Speed = 0x120, InstanceCoord = new CollisionCoord(0, 0, 0, 0x80, 0, 0),
        };
        world.Spawn(shot);
        int[] expected = { 0x28, 1, 2, 3, 0x120, 0x4000 - 0x180, 0, 250, 131, 0 };
        Assert.Equal(expected, Enumerable.Range(0, 10).Select(s => shot.HandleMessage(FieldQueryMessage, world, s)));
        Assert.Null(shot.PairCoord);   // the query coordinate adds the shot to no collision pass
        shot.HandleMessage(11, world, null);
        Assert.Equal(-1, shot.HandleMessage(FieldQueryMessage, world, 0));
    }

    /// <summary>
    /// The same words on a shot the running scene fires: the projectile that enters D_8009FA40 at its
    /// contact carries the live bytes of the player that fired it and the flight's speed scale, and the
    /// player's own group byte is its record's +0x1D.
    /// </summary>
    [MissionFact(Conft)]
    public void FiredShot_CarriesItsShootersLiveBytes()
    {
        var scene = Load(Conft);
        var world = scene.Entities!;
        var walker = scene.Walker!;
        var weapons = scene.Weapons!;
        weapons.Equip(WeaponSlots.DefaultSlotIds);
        scene.PlayerUnit!.Group17 = 0x5A;                       // command 0x42 on the player
        for (int i = 0; i < 6 && weapons.Shots.Count == 0; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.SecondaryMask, AnalogPad.Digital);
        var shot = weapons.Shots[0];
        Assert.False(weapons.IsKind15(shot));
        // No part pose: the pair test is the coarse radius and height slab alone.
        var target = new CaptureObjective(0x7000, shot.X, shot.Y, shot.Z, 1, 2, 0, 0, 0, 0, 0, team: 0x7F,
            flags: LiveEntity.AlwaysActiveFlag, health: 5000)
        {
            Coord = new CollisionCoord(shot.X, shot.Y, shot.Z, 0x20000, 0x2000, 0x2000),
        };
        world.Spawn(target);
        ProjectileContact? contact = null;
        for (int i = 0; i < 4 && contact is null; i++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            contact = world.Units.OfType<ProjectileContact>().FirstOrDefault();
        }
        Assert.NotNull(contact);
        int[] expected = { -1, contact!.Position.X, contact.Position.Y, contact.Position.Z, shot.SpeedScale };
        Assert.Equal(expected, Enumerable.Range(0, 5).Select(s => contact.HandleMessage(FieldQueryMessage, world, s)));
        Assert.True(shot.SpeedScale > 0);
        Assert.Equal(0x5A, contact.HandleMessage(FieldQueryMessage, world, 7));
        Assert.Equal(scene.PlayerUnit.Team, contact.HandleMessage(FieldQueryMessage, world, 8));
        Assert.NotEqual(0, scene.PlayerUnit.Team);
        Assert.Equal(contact.InstanceCoord, contact.QueryCoord);
    }

    /// <summary>
    /// The player group wire: four shipped type-1 records carry a nonzero +0x1D, among them actors a
    /// scene spawns, and the 0x42 write survives later frames.
    /// </summary>
    [MissionFact(Conft)]
    public void PlayerUnit_AnswersItsActorRecordsGroup()
    {
        int nonzero = 0;
        foreach (string name in Missions)
        {
            var records = MissionEntities.Parse(File.ReadAllBytes(RetailMissions.Find(name)!)).Where(r => r.Type == 1).ToList();
            if (records.All(r => r.U8(0x1D) == 0)) continue;
            foreach (var actor in records)
            {
                var scene = Load(name);
                var unit = new[] { scene.PlayerUnit!, scene.SecondPlayerUnit }.FirstOrDefault(u => u?.RecordId == actor.Id);
                if (unit is null)
                {
                    scene.EnableSecondPlayer();
                    unit = scene.SecondPlayerUnit!;
                    if (unit.RecordId != actor.Id) continue;
                }
                Assert.Equal(actor.U8(0x1D), unit.HandleMessage(FieldQueryMessage, scene.Entities!, 7));
                if (actor.U8(0x1D) != 0) nonzero++;
            }
        }
        Assert.True(nonzero > 0, "no spawned actor has a group byte");
    }

    private static (int, int, int, int) At(PlayerQuerySlot p) => (p.X, p.Y, p.Z, p.Radius);

    /// <summary>gTransformVerticesWide of the 3DBB record's centre and its radius &lt;&lt; 4.</summary>
    private static (int, int, int, int) Centre(Model model, int frame, int[] basis, int x, int y, int z)
    {
        var bound = model.FrameBounds[frame];
        var (cx, cy, cz) = Gte.TransformWorld(Gte.Load(new Gte.Mat(basis, x, y, z)), bound[0], bound[1], bound[2]);
        return (cx, cy, cz, bound[6] << 4);
    }

    /// <summary>func_8001A4E8: the largest axis plus a quarter of the other two.</summary>
    private static int Octagonal(int dx, int dy, int dz)
    {
        int[] axes = { Math.Abs(dx), Math.Abs(dy), Math.Abs(dz) };
        Array.Sort(axes);
        return axes[2] + ((axes[0] + axes[1]) >> 2);
    }
}
