using System.Reflection;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Message 11 of the rail types against the retail machine code: gResolveRailMoverContact
/// (func_800379D4) behind gHandleType5Entity, and gHandleType26Contact (func_8002C3B0) with
/// gConsiderType26Target (func_8002BFB4) behind gHandleType26Entity. The receivers and the partner are
/// the port's production entities on a synthetic path network; <see cref="PairMessageRetailVectors"/>
/// holds the words.
/// </summary>
public sealed class RailMoverContactTests
{
    private const int SelfId = 60, PartnerId = 77, ThirdId = 78;
    private const uint RailFlag = 0x80000000;

    private static readonly PathNetwork Network = new(7, Enumerable.Range(0, 5)
        .Select(i => new PathNode { Neighbor0 = (i + 1) % 5 }).ToArray());

    private static EntityRecord Record(int type, EntityContainer container, int id, int team) =>
        new(id, type, 0, 0, 0, 0, 1000, team, container, 0, 0, new byte[0x54], new[] { 0, 0, 0 },
            Array.Empty<ResourceReference>());

    /// <summary>A mission actor (Cact) or a spawner unit (Csac) of <paramref name="type"/>, spawned.</summary>
    internal static (LiveEntity Entity, RailPathMover Rail) Spawn(EntityWorld world, bool spawner, int type,
        int recordId, int team, PathNetwork network)
    {
        LiveEntity entity;
        RailPathMover rail;
        var table = new AttackDefinitionTable(new[] { new AttackDefinition { Key = 0, W02 = 1 } });
        if (spawner)
        {
            var record = Record(type, EntityContainer.Csac, recordId, team);
            var unit = new SpawnedCsacUnit(1, new CsacSpawnerSlot(record, EntityTypeDispatch.ResolveHandler(type), 0, 1, 0, -1, 0),
                1, pathNetwork: network, nextRandom: () => 0, world: world, attackTable: table, attackWorld: new EnemyWorld(8, 0));
            (entity, rail) = (unit, unit.RailMover!);
        }
        else
        {
            var actor = CactClassFiveEntity.Create(Record(type, EntityContainer.Cact, recordId, team), _ => null,
                network, table, null, () => 0, null, null, null)!;
            actor.ArmAttack(new EnemyWorld(8, 0));
            (entity, rail) = (actor, actor.RailMover!);
        }
        world.Spawn(entity);
        Assert.True(rail.IsInitialized);
        Assert.Same(rail, entity.ContactRail);
        Assert.NotEqual(0u, entity.Flags & RailFlag);                        // gInitRailSegment.c:220
        return (entity, rail);
    }

    private static void SetWord(object target, string name, object value)
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        if (target.GetType().GetField(name, Any) is { } field) field.SetValue(target, value);
        else target.GetType().GetProperty(name, Any)!.SetValue(target, value);
    }

    internal static void Load(RailPathMover rail, Queue<long> w, short? target = null)
    {
        rail.CurrentSpeed = (int)w.Dequeue();
        rail.BaseSpeed = (short)w.Dequeue();
        rail.TargetSpeed = target ?? rail.BaseSpeed;
        rail.Progress = (int)w.Dequeue();
        rail.SegLength = (short)w.Dequeue();
        rail.HoldTimer = (short)w.Dequeue();
        rail.CurIndex = (short)w.Dequeue();
        rail.OldIndex = (short)w.Dequeue();
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(5, true)]
    [InlineData(26, false)]
    [InlineData(26, true)]
    public void Message11MatchesTheRetailHandler(int type, bool spawner)
    {
        string table = type == 5 ? PairMessageRetailVectors.RailType5 : PairMessageRetailVectors.RailType26;
        int rows = 0, exchanges = 0, damaged = 0, partnerDamaged = 0, targets = 0;
        foreach (var row in PairMessageRetailVectors.Rows(table))
        {
            var w = new Queue<long>(row[0].Select(long.Parse));
            var world = new EntityWorld();
            var (self, rail) = Spawn(world, spawner, type, 0x55, 2, Network);
            var (partner, partnerRail) = Spawn(world, spawner: true, 5, 0, 1, Network);
            var third = new Bystander();
            world.Spawn(third);
            (self.RuntimeId, partner.RuntimeId, third.RuntimeId) = (SelfId, PartnerId, ThirdId);

            self.MaxHealth = 1000;
            self.Health = (short)w.Dequeue();
            self.Flags19 = (byte)w.Dequeue();
            self.Flags = (uint)w.Dequeue();
            rail.Flags = (uint)w.Dequeue();
            short target = (short)w.Dequeue();
            Load(rail, w, target);
            rail.TargetArg = 9;
            byte state = (byte)w.Dequeue(), flags160 = (byte)w.Dequeue();
            short speed158 = (short)w.Dequeue(), ammo = (short)w.Dequeue();
            int current = (int)w.Dequeue(), cached = (int)w.Dequeue();
            partner.RuntimeId = (int)w.Dequeue();
            int partnerRecord = (int)w.Dequeue();
            partner.Team18 = (byte)w.Dequeue();
            partner.Flags19 = (byte)w.Dequeue();
            third.Flags19 = (byte)w.Dequeue();
            partner.Word1A = (short)w.Dequeue();
            partner.Flags = (uint)w.Dequeue();
            Load(partnerRail, w);
            Assert.Empty(w);

            var entities = new[] { null, partner, third };
            int[] savedIds = { 0, PartnerId, ThirdId };
            IType26Actor? actor = null;
            LiveEntity contact = new RecordAlias(partner, partnerRecord);
            entities[1] = contact;
            if (type == 26)
            {
                actor = (IType26Actor)self;
                SetWord(self, spawner ? "_type26State15F" : "StateByte15F", state);
                SetWord(self, spawner ? "_type26Flags160" : "StateByte160", flags160);
                SetWord(self, spawner ? "_type26SpeedLimit158" : "StateWord158", speed158);
                var slot = actor.TargetSlot!;
                slot.AmmoGate20 = ammo;
                slot.Target18 = entities[current] is { } held ? actor.TargetWorld!.TargetViewOf(held) : null;
                slot.Target18Value = savedIds[current];
                if (entities[cached] is { } route) rail.SetCachedTarget(route);
            }
            else if (spawner)
            {
                if (state == 1) continue;                    // +0x15A == 1 needs a mission actor's message 4
            }
            else SetWord(self, "SubState15A", state);

            int result = self.HandleMessage(11, world, contact);

            var o = row[1].Select(long.Parse).ToArray();
            string at = $"row {rows}: {string.Join(' ', row[0])}";
            void Same(long expected, long actual, string word) =>
                Assert.True(expected == actual, $"{word}: retail {expected}, port {actual}; {at}");
            Same(o[0], result, "return");
            Same(o[1], self.Health, "+1C");
            Same(o[2], self.Flags19, "+19");
            Same(o[3], self.Flags, "+24");
            Same(o[4], self.SourceUnitWord, "+8C");
            Same(o[5], rail.Flags, "+118");
            Same(o[6], rail.TargetArg, "+11E");
            Same(o[7], rail.CurrentSpeed, "+84");
            Same(o[8], rail.BaseSpeed, "+10C");
            Same(o[9], rail.TargetSpeed, "+10E");
            Same(o[10], rail.HoldTimer, "+11C");
            if (type == 26)
            {
                var slot = actor!.TargetSlot!;
                Same(o[11], actor.State15F, "+15F");
                Same(o[12], slot.Target18 is null ? 0 : Array.IndexOf(entities, slot.Target18.Source), "+B8");
                if (o[12] != current) { Same(o[13], slot.Target18Value, "+BC"); targets++; }
                Same(o[14], Array.IndexOf(entities, rail.CachedTargetEntity), "+138");
                if (o[14] != cached) { Same(o[15], rail.CachedTargetId, "+13C"); targets++; }
            }
            Same(o[16], partnerRail.CurrentSpeed, "partner +84");
            Same(o[17], partnerRail.BaseSpeed, "partner +10C");
            Same(o[18], partnerRail.HoldTimer, "partner +11C");
            // The swap hands the base handler to the partner itself (gResolveRailMoverContact.c:115-118,139).
            Same(o[19], contact.Health, "partner +1C");
            Same(o[20], contact.Flags, "partner +24");
            Same(o[21], contact.SourceUnitWord, "partner +8C");
            if (o[19] != 900) partnerDamaged++;
            if (o[10] is 300 or -300) exchanges++;
            if (o[1] != long.Parse(row[0][0])) damaged++;
            rows++;
        }
        Assert.True(rows >= 30, $"{rows} rows");
        Assert.True(exchanges > 5 && damaged > 3 && partnerDamaged > 0,
            $"{exchanges} exchanges, {damaged}/{partnerDamaged} base notifications");
        if (type == 26) Assert.True(targets > 5, $"{targets} target changes");
    }

    /// <summary>
    /// func_80037B28 for the message-13 arm: the whole table, with the closest partner in obj+0x88.
    /// </summary>
    [Fact]
    public void Message13MatchesTheRetailChaseSpeed()
    {
        var other = new PathNetwork(8, Network.Nodes);
        int rows = 0, changed = 0;
        foreach (var row in PairMessageRetailVectors.Rows(PairMessageRetailVectors.Chase))
        {
            var w = new Queue<long>(row[0].Select(long.Parse));
            var world = new EntityWorld();
            var (self, rail) = Spawn(world, spawner: false, (int)w.Dequeue(), 1, 1, Network);
            rail.Flags = (uint)w.Dequeue();
            self.Distance90 = (short)w.Dequeue();
            (rail.Dir[0], rail.Dir[1], rail.Dir[2]) = ((int)w.Dequeue(), 0, (int)w.Dequeue());
            int ox = (int)w.Dequeue(), oy = (int)w.Dequeue(), oz = (int)w.Dequeue();
            int h1 = (int)w.Dequeue(), h2 = (int)w.Dequeue();
            bool hasRail = w.Dequeue() != 0, sameNetwork = w.Dequeue() != 0;
            var (partner, partnerRail) = Spawn(world, spawner: false, 5, 2, 2, sameNetwork ? Network : other);
            if (!hasRail) partner.Flags &= ~RailFlag;
            self.Coord = new CollisionCoord(1000, 1000, 1000, 0, h1, 0);
            partner.Coord = new CollisionCoord(1000 + ox, 1000 + oy, 1000 + oz, 0, h2, 0);
            Load(rail, w, target: 3);
            rail.NextIndex = (short)w.Dequeue();
            Load(partnerRail, w);
            Assert.Empty(w);
            self.Closest88 = partner;
            var before = (rail.TargetSpeed, rail.HoldTimer);

            Assert.Equal(0, self.HandleMessage(13, world, null));

            string at = $"row {rows}: {string.Join(' ', row[0])}";
            long[] actual = { rail.TargetSpeed, rail.HoldTimer, partnerRail.TargetSpeed, partnerRail.HoldTimer };
            Assert.True(row[1].Select(long.Parse).SequenceEqual(actual),
                $"retail {string.Join(' ', row[1])}, port {string.Join(' ', actual)}; {at}");
            if (before != (rail.TargetSpeed, rail.HoldTimer)) changed++;
            rows++;
        }
        Assert.True(rows >= 60 && changed > 15, $"{rows} rows, {changed} changed");
    }

    /// <summary>
    /// The height window of leaf_gameplay_harness.c (@leaf 80037B28): |dy| 0x1401 is out, 0x1400 is in.
    /// </summary>
    [Theory]
    [InlineData(0x1401, false)]
    [InlineData(-0x1401, false)]
    [InlineData(0x1400, true)]
    [InlineData(-0x1400, true)]
    public void ChaseHeightWindowIsExact(int dy, bool slows)
    {
        var world = new EntityWorld();
        var (self, rail) = Spawn(world, spawner: false, 5, 1, 1, Network);
        var (partner, _) = Spawn(world, spawner: false, 5, 2, 2, new PathNetwork(8, Network.Nodes));
        (rail.Dir[0], rail.Dir[1], rail.Dir[2]) = (0x10000, 0, 0);
        self.Coord = new CollisionCoord(0, 0, 0, 0, 0, 0);
        partner.Coord = new CollisionCoord(0x6000, dy, 0, 0, 0, 0);
        (self.Closest88, self.Distance90) = (partner, 0);
        self.HandleMessage(13, world, null);
        Assert.Equal(slows ? 300 : 0, rail.HoldTimer);
    }

    /// <summary>
    /// leaf_fifty_a_harness.c (@leaf 8004EC74): message 13 goes only to an entry with an id above 0 and a
    /// closest partner, whose two words are then reset; the others keep theirs, and an empty list sends none.
    /// </summary>
    [Fact]
    public void DispatcherSendsMessage13OnlyToEligibleEntries()
    {
        var world = new EntityWorld();
        var entries = new[] { new Recorder(), new Recorder(), new Recorder() };
        (entries[0].RuntimeId, entries[0].Closest88, entries[0].Distance90) = (0, entries[1], 11);
        (entries[1].RuntimeId, entries[1].Closest88, entries[1].Distance90) = (5, null, 22);
        (entries[2].RuntimeId, entries[2].Closest88, entries[2].Distance90) = (7, entries[1], 33);

        CollisionGridPairs.DispatchClosestMessages(world,
            entries.Select(e => new CollisionListEntry(e, default)).ToList());

        Assert.Equal(new[] { 0, 0, 1 }, entries.Select(e => e.Messages.Count));
        Assert.Equal((13, (object?)null), entries[2].Messages[0]);
        Assert.Equal((null, 0x7F00), (entries[2].Closest88, (int)entries[2].Distance90));
        Assert.Equal((entries[1], 11, 22), (entries[0].Closest88, (int)entries[0].Distance90, (int)entries[1].Distance90));
        CollisionGridPairs.DispatchClosestMessages(world, Array.Empty<CollisionListEntry>());
        Assert.Equal(1, entries.Sum(e => e.Messages.Count));
    }

    private sealed class Recorder : LiveEntity
    {
        public List<(int, object?)> Messages { get; } = new();
        public override int RecordId => 0;
        public override int DispatchType => 5;
        public override (int X, int Z) GroundPosition => (0, 0);
        public override int HandleMessage(int message, EntityWorld world, object? data)
        {
            Messages.Add((message, data));
            return 0;
        }
    }

    /// <summary>
    /// The shipped CONFT heavy tank (type 28, contact damage 10) runs into a light one (type 5, damage 1)
    /// in the scene's own frame, and the collision sweep delivers message 11 to both. The light tank
    /// trades speed and takes none of the heavy one's 10 points (gResolveRailMoverContact.c:98-141). The
    /// heavy tank's record carries rail flag 8, which sends its own callback straight to the base handler
    /// (:92-94): it loses the light tank's one point.
    /// </summary>
    [ConftFact]
    public void HeavyAndLightPrecinctAssaultTanksTradeSpeedInTheSceneSweep()
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(mission);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var records = MissionEntities.Parse(File.ReadAllBytes(mission))
            .Where(r => r.Container == EntityContainer.Csac).ToList();
        var heavyRecord = records.First(r => r.Type == 28);
        var parameters = new CsacSpawnerParameters(RespawnDelayRaw: -60, MaxConcurrent: 2, InitialFlags: 0, InitialCount: 0);
        var spawner = scene.CsacSpawner!;
        var heavy = Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(heavyRecord, parameters)!, 1));
        // The light tank of the same side on the same path.
        var light = records.Where(r => r.Type == 5 && r.Team == heavyRecord.Team)
            .Select(r => (SpawnedCsacUnit)spawner.TrySpawn(spawner.Register(r, parameters)!, 1)!)
            .First(u => ReferenceEquals(u.RailMover!.Network, heavy.RailMover!.Network));
        Assert.Equal((10, 1), ((int)heavy.Word1A, (int)light.Word1A));        // gInitEntityBase.c:131, record +0x1A
        Assert.NotEqual(0u, (heavy.Flags | light.Flags) & 0x200);
        Assert.Equal((8u, 0u), (heavy.RailMover!.Flags & 0xC8, light.RailMover!.Flags & 0xC8));

        // Both stand on the heavy tank's segment, the light one ahead; the player only keeps them active.
        var (front, back) = (light.RailMover, heavy.RailMover);
        (front.CurIndex, front.OldIndex, front.NextIndex) = (back.CurIndex, back.OldIndex, back.NextIndex);
        (front.SegLength, front.Progress) = (back.SegLength, back.Progress + 0x100);
        (front.X, front.Y, front.Z) = (back.X, back.Y, back.Z);
        (light.X, light.Y, light.Z) = (heavy.X, heavy.Y, heavy.Z);
        light.Coord = light.Coord!.Value with { X = heavy.Coord!.Value.X, Y = heavy.Coord.Value.Y, Z = heavy.Coord.Value.Z };
        (front.CurrentSpeed, back.CurrentSpeed) = (4, 40);
        var walker = scene.Walker!;
        (walker.X, walker.Z) = (heavy.X + 0x8000, heavy.Z);
        var hits = new List<(LiveEntity, LiveEntity)>();
        var before = (0, 0);
        scene.WalkerWorld!.Candidates.HitTrace = (receiver, partner, _) =>
        {
            if (receiver != heavy && receiver != light) return;
            if (hits.Count == 0) before = (front.CurrentSpeed, back.CurrentSpeed);
            hits.Add((receiver, partner));
        };
        var health = (heavy.Health, light.Health);

        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, default);

        Assert.Equal(new[] { true, true }, new[] { hits.Contains((heavy, light)), hits.Contains((light, heavy)) });
        Assert.Equal(2, hits.Count);
        Assert.Equal((health.Item1 - 1, (int)health.Item2), ((int)heavy.Health, (int)light.Health));
        Assert.Equal((-300, 300), ((int)front.HoldTimer, (int)back.HoldTimer));
        // The one exchange of the light tank's callback (:126-134).
        Assert.Equal(Math.Min(front.BaseSpeed << 1, before.Item1 + (before.Item2 >> 1)), front.CurrentSpeed);
        Assert.Equal(before.Item2 >> 1, back.CurrentSpeed);
    }

    /// <summary>
    /// Every rail actor of three shipped missions carries the record words the contact reads: +0x1A, the
    /// target priority min(+0x1F, 15) (gInitEntityBase.c:122-131) and the rail flag (gInitRailSegment.c:220).
    /// </summary>
    [RetailFact]
    public void ShippedRailActorsCarryTheirRecordWords()
    {
        int actors = 0, units = 0;
        var words = new HashSet<(int, int)>();
        foreach (string name in new[] { "PA/CONFT.MIS", "CW/M3B.MIS", "CW/M4A1.MIS" })
        {
            string path = Path.Combine(LevelTerrainTests.FindDisc()!, name);
            var scene = new LevelScene(path);
            scene.EnableMechMovement();
            scene.EnableFiring();
            foreach (var record in MissionEntities.Parse(File.ReadAllBytes(path)).Where(r =>
                         r.Container == EntityContainer.Csac && r.Type is 5 or 20 or 26 or 28))
                if (scene.CsacSpawner!.Register(record, new CsacSpawnerParameters(-60, 1, 0, 0)) is { } slot)
                    scene.CsacSpawner.TrySpawn(slot, 1);
            foreach (var entity in scene.Entities!.Units)
            {
                EntityRecord record;
                if (entity is CactClassFiveEntity actor) (record, actors) = (actor.Record, actors + 1);
                else if (entity is SpawnedCsacUnit { ContactRail: not null } unit) (record, units) = (unit.SourceSlot.Record, units + 1);
                else continue;
                Assert.Equal(unchecked((short)record.U16(0x1A)), entity.Word1A);
                Assert.Equal(Math.Min(record.U8(0x1F), 15), entity.Flags19 & 0xF);
                Assert.Equal(entity.ContactRail is not null, (entity.Flags & RailFlag) != 0);
                words.Add((entity.Word1A, entity.Flags19 & 0xF));
            }
        }
        Assert.True(actors > 40 && units > 15 && words.Count > 4, $"{actors} actors, {units} units, {words.Count} word pairs");
        Assert.Contains(words, w => w.Item1 >= 500);
    }

    /// <summary>
    /// A shipped type-26 actor that walks into the player takes him as its target: command 1 of
    /// gDispatchType26Command points obj+0xB8 at the block the attack scheduler reads, and an actor of
    /// path mode 0 or 9..14 starts to follow him (gConsiderType26Target.c:103-104).
    /// </summary>
    [RetailFact]
    public void ShippedType26ActorTakesTheTouchingPlayerAsItsTarget()
    {
        string path = Path.Combine(LevelTerrainTests.FindDisc()!, "CW/M3B.MIS");
        var scene = new LevelScene(path);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var player = scene.PlayerUnit!;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, default);       // publishes the player's block
        var actor = scene.Entities!.Units.OfType<CactClassFiveEntity>().First(e =>
            e.DispatchType == 26 && e.StateByte15F == 0 && e.Health >= 5 && e.Team18 != player.Team18
            && e.ArmyHandler!.Slot.AmmoGate20 != 0);
        var slot = actor.ArmyHandler!.Slot;
        var centre = CollisionCoord.FromModel(actor.X, actor.Y, actor.Z, actor.Model!, 0, actor.Basis);
        actor.Flags |= 0x20000000;
        var body = scene.Walker!;
        (body.X, body.Y, body.Z) = (centre.X, centre.Y, centre.Z);
        scene.Entities.CullActive(centre.X, centre.Z);
        var hits = new List<LiveEntity>();
        scene.WalkerWorld!.Candidates.HitTrace = (receiver, partner, _) =>
        {
            if (receiver == actor && partner == player) hits.Add(partner);
        };
        var masks = Enumerable.Repeat(0xFFFF, 25).ToArray();
        var view = new CollisionView(new CameraGroundAnchorPair(centre.X, centre.Z), masks);
        var before = (slot.Target18, actor.StateByte15F);
        uint mode = (actor.RailMover!.Flags >> 24) & 0xF;
        bool follows = mode is 0 or (>= 9 and < 15);

        scene.WalkerWorld.Candidates.Update(scene.Entities, scene.BuildCollisionList(scene.Entities),
            new CollisionGridSession(0, 1, 60, 60, 2), view, default);

        Assert.Equal((null, (byte)0), before);
        Assert.Single(hits);
        Assert.Equal(1, actor.StateByte15F);
        Assert.Same(player, slot.Target18!.Source);
        Assert.Contains(slot.Target18, scene.ArmyAttackWorld!.Entities);
        Assert.Equal(slot.Target18.Id, slot.Target18Value);
        Assert.Equal(follows ? 2u : mode, (actor.RailMover.Flags >> 24) & 0xF);
        if (follows) Assert.Equal(player.RecordId & 0x7FFF, actor.RailMover.TargetArg);
        Assert.Equal((actor.StateWord158, actor.StateWord158), (actor.RailMover.BaseSpeed, actor.RailMover.TargetSpeed));
    }

    private sealed class Bystander : LiveEntity
    {
        public override int RecordId => 0x200;
        public override int DispatchType => 8;
        public override (int X, int Z) GroundPosition => (0, 0);
        public override int HandleMessage(int message, EntityWorld world, object? data) => 0;
    }

    /// <summary>The partner under the record id of the vector; every other word is the partner's own.</summary>
    private sealed class RecordAlias : LiveEntity
    {
        private readonly LiveEntity _entity;

        internal RecordAlias(LiveEntity entity, int recordId)
        {
            (_entity, RecordId) = (entity, recordId);
            RuntimeId = entity.RuntimeId;
            (Health, MaxHealth) = (900, 1000);
            (Team18, Flags19, Word1A, Flags) = (entity.Team18, entity.Flags19, entity.Word1A, entity.Flags);
        }

        public override int RecordId { get; }
        public override int DispatchType => _entity.DispatchType;
        public override (int X, int Z) GroundPosition => _entity.GroundPosition;
        internal override RailPathMover? ContactRail => _entity.ContactRail;
        public override int HandleMessage(int message, EntityWorld world, object? data) => 0;
    }
}
