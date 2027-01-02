using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// pkg-1229: message 12 (<c>gQueryBaseEntityField</c>, <c>func_8002AB8C</c>) on the projectiles the
/// running scene fires. The shooters are the missions' own armed entities and the player's own
/// weapons; the only fixtures are the walker's position and a receiver that asks each projectile its
/// words when message 11 hands it over.
/// </summary>
public sealed class BaseEntityShotQueryTests
{
    private const int FieldQueryMessage = 12;

    /// <summary>What one projectile answered at its contact, before its own message 11.</summary>
    private sealed record Hit(ProjectileContact Shot, int[] Answers)
    {
        /// <summary>The shooter's +0x14: args.flags = ent->unk14 | 0x8000 (gSpawnDirectShot.c:73).</summary>
        public int Record => Shot.RecordId & 0x7FFF;
    }

    /// <summary>A type-11 body without part boxes, so only the coarse pair gate decides the contact.</summary>
    private sealed class Receiver : LiveEntity
    {
        public readonly List<Hit> Hits = new();
        public bool AskSelectorFive;
        private (int X, int Z) _ground;
        public Receiver() { Health = MaxHealth = 30000; Flags = AlwaysActiveFlag; Team18 = 0x7F; }
        public override int RecordId => 0x3FF0;
        public override int DispatchType => 11;
        public override (int X, int Z) GroundPosition => _ground;
        public void Place(int x, int y, int z, int radius)
        {
            _ground = (x, z);
            Coord = new CollisionCoord(x, y, z, radius, 0x2000, 0x2000);
        }
        public override int HandleMessage(int message, EntityWorld world, object? data)
        {
            if (message != 11 || data is not ProjectileContact shot) return 0;
            var before = (shot.Health, shot.MaxHealth, shot.Flags, shot.Group17, shot.Team18, shot.Position);
            Hits.Add(new Hit(shot, Enumerable.Range(0, 10).Select(s =>
                s == 5 && !AskSelectorFive ? 0 : shot.HandleMessage(FieldQueryMessage, world, s)).ToArray()));
            Assert.Equal(before, (shot.Health, shot.MaxHealth, shot.Flags, shot.Group17, shot.Team18, shot.Position));
            return 0;
        }
    }

    /// <summary>The attack slot (+0xA0) of an armed entity.</summary>
    private static AttackSlot? SlotOf(LiveEntity entity) => entity switch
    {
        SpawnedCsacUnit u => u.LinkedTurret?.Slot ?? u.LinkedProp?.Slot ?? u.AttackSlot,
        CactLinkedPropBase p => p.Placement.Slot,
        CactClassFiveEntity c => c.ArmyHandler?.Slot,
        MountedCarrierChildEntity m => m.Attack?.Slot,
        CaptureObjective o => o.Slot,
        _ => null,
    };

    /// <summary>gTransformVerticesWide of the 3DBB record's centre, and its radius &lt;&lt; 4.</summary>
    private static (int, int, int, int) Centre(Model model, int[] basis, (int X, int Y, int Z) at)
    {
        var bound = model.FrameBounds[0];
        var (x, y, z) = Gte.TransformWorld(Gte.Load(new Gte.Mat(basis, at.X, at.Y, at.Z)), bound[0], bound[1], bound[2]);
        return (x, y, z, bound[6] << 4);
    }

    private static (int, int, int, int) Words(CollisionCoord c) => (c.X, c.Y, c.Z, c.Radius);

    /// <summary>func_8001A4E8: the largest axis plus a quarter of the other two.</summary>
    private static int Octagonal(int dx, int dy, int dz)
    {
        int[] axes = { Math.Abs(dx), Math.Abs(dy), Math.Abs(dz) };
        Array.Sort(axes);
        return axes[2] + ((axes[0] + axes[1]) >> 2);
    }

    /// <summary>
    /// +0x84 after <paramref name="frames"/> message-6 steps: speed &lt;&lt; 4, or with an acceleration word
    /// speed &lt;&lt; 1 plus <c>(accel * delta) / 16</c> per step up to speed &lt;&lt; 4 (gSpawnDirectShot.c:92-99
    /// and the acceleration block of gGuidedProjectileUpdate.c).
    /// </summary>
    private static int RetailSpeed(AttackDefinition d, int frames)
    {
        int speed = unchecked((short)d.W12), accel = unchecked((short)d.W14);
        if (accel == 0) return speed << 4;
        int word = speed << 1;
        for (int i = 0; i < frames && word < speed << 4; i++)
            word = Math.Min(word + accel * RetailClock.LocomotionTicks / 16, speed << 4);
        return word;
    }

    /// <summary>
    /// Gives every armed entity its own group byte through command 0x42, so an answer names its
    /// shooter even between units of one spawner, which share a record id. A mounted part takes no
    /// command (gSendEntityCommand) and keeps the byte its carrier had at spawn.
    /// </summary>
    private static Dictionary<int, LiveEntity> NameByGroup(LevelScene scene, IEnumerable<LiveEntity> armed)
    {
        var world = scene.Entities!;
        var named = new Dictionary<int, LiveEntity>();
        foreach (var entity in armed)
        {
            int group = named.Count + 100;
            if (group > 250) break;
            world.CullActive(entity.GroundPosition.X, entity.GroundPosition.Z);
            Assert.True(scene.PurchasePads!.SendEntityCommand(entity, 0x42, group));
            scene.PurchasePads.RunEntityCommands(world);
            Assert.Equal(group, entity.Group17);
            named[group] = entity;
        }
        return named;
    }

    private static void PutWalker(LevelScene scene, MechBody walker, int x, int y, int z) =>
        (walker.X, walker.Y, walker.Z) = (x, MechGround.Probe(scene.Map, new Vec3(x, y, z)).Height, z);

    /// <summary>
    /// The message-6 steps a bolt made up to its contact, from the distance it had flown before the
    /// frame. Unmatched is a bolt fired in the contact frame, which made one.
    /// </summary>
    private static (int Steps, bool Matched) StepsOf(Hit hit,
        List<(EnemyShotView View, (int MuzzleX, int MuzzleY, int MuzzleZ, int DirX, int DirY, int DirZ) Launch)> flying,
        AttackDefinition definition, Model model)
    {
        int maxStep = unchecked((short)definition.W12) << 4;
        foreach (var (view, launch) in flying)
        {
            var basis = ShotMotion.FlightBasis(new[] { view.DirX, view.DirY, view.DirZ });
            if (Centre(model, basis, hit.Shot.Position) != Words(hit.Shot.QueryCoord)
                || Octagonal(view.X - hit.Shot.Position.X, view.Y - hit.Shot.Position.Y, view.Z - hit.Shot.Position.Z)
                    > maxStep * RetailClock.LocomotionTicks * 5 / 4)
                continue;
            return (1 + view.Age / RetailClock.LocomotionTicks, true);
        }
        return (1, false);
    }

    /// <summary>
    /// The M2C turrets fire accelerating bolts (definition word +0x14 set): +0x84 starts at speed
    /// &lt;&lt; 1 and the answer follows each step up to speed &lt;&lt; 4.
    /// </summary>
    [MissionFact("CW/M2C.MIS")]
    public void AcceleratingBolts_AnswerTheSpeedOfTheirStep()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M2C.MIS")!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var world = scene.Entities!;
        var receiver = new Receiver();
        world.Spawn(receiver);
        var seenSpeeds = new SortedSet<int>();
        int between = 0;
        foreach (var turret in world.Units.OfType<CactLinkedPropEntity>()
                     .Where(e => e.Placement.Slot.Definition is { W14: not 0 }).ToList())
            for (int frame = 0; frame < 360; frame++)
            {
                var walker = scene.Walker!;
                PutWalker(scene, walker, turret.X + new[] { 0x1800, 0x1C00, 0x2000, 0x2400, 0x2800, 0x3000 }[frame / 60], turret.Y, turret.Z);
                scene.PlayerUnit!.Health = 400;
                receiver.Place(walker.X, walker.Y + LevelEnemyFire.AimHeight, walker.Z, 0x1000);
                var flying = scene.EnemyFire!.ShotViews.Zip(scene.EnemyFire.Shots).ToList();
                int seen = receiver.Hits.Count;
                scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
                foreach (var hit in receiver.Hits.Skip(seen).Where(h => h.Record == turret.RecordId))
                {
                    var definition = turret.Placement.Slot.Definition!;
                    var (steps, _) = StepsOf(hit, flying, definition, scene.ModelById(definition.ResolvedW20)!);
                    Assert.True(RetailSpeed(definition, steps) == hit.Answers[4],
                        $"{hit.Record}: speed {hit.Answers[4]} after {steps} steps, expected {RetailSpeed(definition, steps)}");
                    seenSpeeds.Add(hit.Answers[4]);
                    if (hit.Answers[4] > definition.W12 << 1 && hit.Answers[4] < definition.W12 << 4) between++;
                }
            }
        Assert.True(between > 0 && seenSpeeds.Count >= 3, $"between {between}, speeds {string.Join(",", seenSpeeds)}");
    }

    /// <summary>
    /// TODO 362: M2C's key-2 weapon (entry 0x1c1aac, raw +0x12=0x1000 and +0x14=0x28)
    /// is fired by a placed turret. gScaleDefinitionSubrecordFields divides speed by 300 and
    /// multiplies acceleration by 256/300; func_80035B7C advances that speed before one
    /// gVectorAddScaled with delta * speed. Track an actual shot across two scene frames.
    /// </summary>
    [MissionFact("CW/M2C.MIS")]
    public void AcceleratingTurretBolt_UsesItsLiveSpeedForFlight()
    {
        var path = RetailMissions.Find("CW/M2C.MIS")!;
        var bytes = File.ReadAllBytes(path);
        Assert.Equal((byte)2, bytes[0x1c1aac]);
        Assert.Equal((byte)2, bytes[0x1c1aad]);
        Assert.Equal(0x1000, BitConverter.ToUInt16(bytes, 0x1c1aac + 0x12));
        Assert.Equal(0x28, BitConverter.ToUInt16(bytes, 0x1c1aac + 0x14));
        var scene = new LevelScene(path);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var turrets = scene.Entities!.Units.OfType<CactLinkedPropEntity>()
            .Where(e => e.Placement.Slot.Definition is { Key: 2, Type: 2 }).ToList();
        Assert.NotEmpty(turrets);
        var definition = turrets[0].Placement.Slot.Definition!;
        Assert.Equal(13, definition.W12);
        Assert.Equal(34, definition.W14);
        var fire = scene.EnemyFire!;
        var army = scene.ArmyAttackWorld!;
        var spawn = army.OnSpawnDirectShot!;
        var requests = new List<DirectSpawnArgs>();
        army.OnSpawnDirectShot = args =>
        {
            requests.Add(args);
            return spawn(args);
        };
        int seen = 0, newSeen = 0;
        foreach (var turret in turrets)
        {
            for (int frame = 0; frame < 360; frame++)
            {
                var walker = scene.Walker!;
                PutWalker(scene, walker, turret.X + new[] { 0x1800, 0x1c00, 0x2000, 0x2400, 0x2800, 0x3000 }[frame / 60], turret.Y, turret.Z);
                scene.PlayerUnit!.Health = 400;
                var previous = fire.Shots.ToHashSet();
                int requestCount = requests.Count;
                scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
                var frameRequests = requests.Skip(requestCount).Where(r =>
                    turrets.Any(t => ReferenceEquals(t.Placement.Slot, r.Slot)) &&
                    r.Def.Key == 2 && r.ShotType == 2 && r.Target is null).ToList();
                var fresh = fire.ShotViews.Zip(fire.Shots).Where(p => !previous.Contains(p.Second)).ToList();
                seen += fire.ShotCount;
                newSeen += fresh.Count;
                var candidates = fresh
                    .Select(p => (p.First, p.Second, Request: frameRequests.SingleOrDefault(r =>
                        r.MuzzleX == p.Second.MuzzleX && r.MuzzleY == p.Second.MuzzleY && r.MuzzleZ == p.Second.MuzzleZ &&
                        r.AimX == p.Second.DirX && r.AimY == p.Second.DirY && r.AimZ == p.Second.DirZ)))
                    .Where(p => p.Request is not null && p.First.ModelId == p.Request.Def.ResolvedW20).ToList();
                if (candidates.Count != 1) continue;
                var after = candidates[0].First;
                var launch = candidates[0].Second;
                Assert.Equal(RetailClock.LocomotionTicks, after.Age);
                Assert.Equal((launch.DirX, launch.DirY, launch.DirZ), (after.DirX, after.DirY, after.DirZ));
                const int firstStepSpeed = 43; // initial 13*2, plus (34*8/16)
                Assert.Equal(launch.MuzzleX + (int)(((long)launch.DirX * (8 * firstStepSpeed)) >> 16), after.X);
                Assert.Equal(launch.MuzzleY + (int)(((long)launch.DirY * (8 * firstStepSpeed)) >> 16), after.Y);
                Assert.Equal(launch.MuzzleZ + (int)(((long)launch.DirZ * (8 * firstStepSpeed)) >> 16), after.Z);
                scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
                var continuing = fire.ShotViews.Zip(fire.Shots).Where(p => p.Second == launch).ToList();
                Assert.Single(continuing);
                var next = continuing[0].First;
                Assert.Equal(2 * RetailClock.LocomotionTicks, next.Age);
                Assert.Equal((after.DirX, after.DirY, after.DirZ), (next.DirX, next.DirY, next.DirZ));
                const int secondStepSpeed = 60; // 43 plus (34*8/16)
                Assert.Equal(after.X + (int)(((long)after.DirX * (8 * secondStepSpeed)) >> 16), next.X);
                Assert.Equal(after.Y + (int)(((long)after.DirY * (8 * secondStepSpeed)) >> 16), next.Y);
                Assert.Equal(after.Z + (int)(((long)after.DirZ * (8 * secondStepSpeed)) >> 16), next.Z);
                return;
            }
        }
        Assert.Fail($"no isolated key-2 turret bolt: turrets {turrets.Count}, seen {seen}, new {newSeen}");
    }

    /// <summary>
    /// Shots of placed turrets, carriers, mounted parts and spawned units: the shooter's live group and
    /// team (gSpawnDirectShot.c:76-77), health 0x28 (:91), the live speed at +0x84
    /// (<see cref="RetailSpeed"/>) and the bolt model's centre and radius at +0x5C/+0x68 (end of
    /// gGuidedProjectileUpdate.c).
    /// </summary>
    [MissionFact("PA/CONFT.MIS")]
    public void EnemyShots_AnswerTheirShootersWords()
    {
        var shooters = new HashSet<(string, int)>();
        var speeds = new HashSet<int>();
        int transformed = 0;
        foreach (string name in new[] { "CW/M1A1.MIS", "CW/M3B.MIS", "CW/LAX1.MIS" })
        {
            var scene = new LevelScene(RetailMissions.Find(name)!) { EnableCsacSpawner = true };
            scene.EnableMechMovement();
            scene.EnableFiring();
            var world = scene.Entities!;
            var table = AttackDefinitionLoader.LoadFromMission(File.ReadAllBytes(RetailMissions.Find(name)!));
            var receiver = new Receiver();
            world.Spawn(receiver);
            var spawner = scene.CsacSpawner!;
            foreach (var type in spawner.Slots.Where(s => s.Record.Type is 5 or 8 or 26).GroupBy(s => s.Record.Type).ToList())
                foreach (var slot in type.Take(4))
                    spawner.ApplyCommandById(slot.Record.Id, CsacUnitSpawner.CommandQueueBurst, 1);
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            var armed = world.Units.Where(e => e is not MountedCarrierChildEntity && SlotOf(e)?.Definition is not null).ToList();
            var named = NameByGroup(scene, armed);
            var stops = named.Values.GroupBy(e => (e.GetType(), e.DispatchType)).SelectMany(g => g.Take(4))
                .Concat(world.Units.OfType<MountedCarrierChildEntity>().Take(6)).ToList();
            foreach (var stop in stops)
                for (int frame = 0; frame < 60; frame++)
                {
                    var walker = scene.Walker!;
                    PutWalker(scene, walker, stop.GroundPosition.X + 0x3000, stop.Word54, stop.GroundPosition.Z);
                    scene.PlayerUnit!.Health = 400;
                    receiver.Place(walker.X, walker.Y + LevelEnemyFire.AimHeight, walker.Z, 0x1000);
                    var flying = scene.EnemyFire!.ShotViews.Zip(scene.EnemyFire.Shots).ToList();
                    int seen = receiver.Hits.Count;
                    scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
                    foreach (var hit in receiver.Hits.Skip(seen))
                    {
                        if (!named.TryGetValue(hit.Answers[7], out var shooter) || shooter.RecordId != hit.Record)
                            shooter = world.Units.FirstOrDefault(u => u is MountedCarrierChildEntity && u.RecordId == hit.Record);
                        if (shooter is null)
                        {
                            // A unit the spawner added after the naming still has its record's byte.
                            Assert.Contains(world.Units, u => u.RecordId == hit.Record && u.Group17 == hit.Answers[7]);
                            continue;
                        }
                        Assert.Equal((shooter.Group17, shooter.Team18), (hit.Answers[7], hit.Answers[8]));
                        Assert.Equal((hit.Shot.Position.X, hit.Shot.Position.Y, hit.Shot.Position.Z, 0, 0),
                            (hit.Answers[1], hit.Answers[2], hit.Answers[3], hit.Answers[6], hit.Answers[9]));
                        // -1 when the same bolt already touched another entity of this pass.
                        Assert.Contains(hit.Answers[0], new[] { 0x28, -1 });

                        byte key = SlotOf(shooter)!.Definition!.Key;
                        var definition = table.Entries.Take(table.Count).First(d => d.Key == key);
                        var model = scene.ModelById(definition.ResolvedW20)!;
                        Assert.Equal(model.FrameBounds[0][6] << 4, hit.Shot.QueryCoord.Radius);
                        var (steps, matched) = StepsOf(hit, flying, definition, model);
                        if (matched && model.FrameBounds[0][2] != 0) transformed++;
                        Assert.True(RetailSpeed(definition, steps) == hit.Answers[4],
                            $"{name} {shooter.GetType().Name} {hit.Record}: speed {hit.Answers[4]} after {steps} steps, "
                            + $"expected {RetailSpeed(definition, steps)}");
                        shooters.Add((shooter.GetType().Name, shooter.DispatchType));
                        speeds.Add(hit.Answers[4]);
                    }
                }
        }
        Assert.Superset(new HashSet<(string, int)>
        {
            (nameof(CactLinkedPropEntity), 8), (nameof(CactLinkedPropEntity), 6), (nameof(CactClassFiveEntity), 5),
            (nameof(SpawnedCsacUnit), 26), (nameof(SpawnedCsacUnit), 8), (nameof(SpawnedCsacUnit), 5),
            (nameof(MountedCarrierChildEntity), 0x15),
        }, shooters);
        Assert.True(transformed > 0 && speeds.Count >= 3, $"transformed {transformed}, speeds {string.Join(",", speeds)}");
    }

    /// <summary>
    /// The two shooters no Crime War mission has: a captured outpost, whose team byte changed at run
    /// time, and the Sky Captain, whose block is outside the entity list.
    /// </summary>
    [MissionFact("PA/CONFT.MIS")]
    public void OutpostAndSkyCaptainShots_CarryTheirGroups()
    {
        var scene = new LevelScene(RetailMissions.Find("PA/CONFT.MIS")!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var world = scene.Entities!;
        var receiver = new Receiver();
        world.Spawn(receiver);
        var outpost = world.Units.OfType<CaptureObjective>().First();
        int enemy = scene.PlayerUnit!.Team == outpost.TeamA ? outpost.TeamB : outpost.TeamA;
        Assert.Equal(2, outpost.TryCapture(new CaptureCandidate(0x3210, 5, enemy, outpost.X, outpost.Y, outpost.Z, 0)));
        NameByGroup(scene, new LiveEntity[] { outpost });
        var drone = scene.SkyCaptain!.Target!;
        drone.Group17 = 0x5A;                                       // the shipped record's byte is 0
        void Hunt(LiveEntity shooter, Func<(int X, int Y, int Z)> at)
        {
            for (int frame = 0; frame < 900 && receiver.Hits.All(h => h.Record != shooter.RecordId); frame++)
            {
                var (x, y, z) = at();
                PutWalker(scene, scene.Walker!, x + 0x6000, y, z);
                scene.PlayerUnit.Health = 400;
                receiver.Place(scene.Walker!.X, scene.Walker.Y + LevelEnemyFire.AimHeight, scene.Walker.Z, 0x2000);
                scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            }
            var hit = receiver.Hits.Find(h => h.Record == shooter.RecordId);
            Assert.True(hit is not null, $"{shooter.GetType().Name} never hit: {string.Join(",", receiver.Hits.Select(h => h.Record))}");
            Assert.Equal((shooter.Group17, shooter.Team18), (hit!.Answers[7], hit.Answers[8]));
            Assert.NotEqual(0, hit.Answers[7]);
            Assert.True(hit.Answers[4] > 0 && hit.Shot.QueryCoord.Radius > 0);
        }
        Hunt(outpost, () => (outpost.X, outpost.Y, outpost.Z));
        Assert.Equal(enemy, outpost.Team);
        Hunt(drone, () => { var p = scene.SkyCaptain.Drone!.Body.Pos; return (p[0], p[1], p[2]); });
    }

    /// <summary>
    /// A linked prop the spawner creates fires from its placement's slot. The shipped ones (four type-6
    /// records of M1A1) come disarmed and without a target class; a script arms them with 0x1E and 0x1F
    /// (gApplyAttackCommands, 8005FFB8.c:80-94), here for the player class.
    /// </summary>
    [MissionFact("CW/M1A1.MIS")]
    public void SpawnedLinkedPropShots_CarryTheirUnitsGroup()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M1A1.MIS")!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var world = scene.Entities!;
        var receiver = new Receiver();
        world.Spawn(receiver);
        foreach (var slot in scene.CsacSpawner!.Slots.Where(s => s.Record.Type == 6).ToList())
            scene.CsacSpawner.ApplyCommandById(slot.Record.Id, CsacUnitSpawner.CommandQueueBurst, 1);
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        var units = world.Units.OfType<SpawnedCsacUnit>().Where(u => u.EntityType == 6).ToList();
        Assert.Equal(4, units.Count);
        var named = NameByGroup(scene, units);
        foreach (var unit in units)
        {
            Assert.NotNull(unit.LinkedProp!.Slot.Definition);
            world.CullActive(unit.X, unit.Z);
            Assert.True(scene.PurchasePads!.SendEntityCommand(unit, 0x1E, 1));
            Assert.True(scene.PurchasePads.SendEntityCommand(unit, 0x1F, 1));
            for (int frame = 0; frame < 480; frame++)
            {
                var (sin, cos) = MechMath.SinCos(frame / 60 * 0x200);
                PutWalker(scene, scene.Walker!, unit.X + (sin >> 3) * 3 / 2, unit.Y, unit.Z + (cos >> 3) * 3 / 2);
                scene.PlayerUnit!.Health = 400;
                receiver.Place(unit.X, unit.Y, unit.Z, 0x2000);     // the four stand within one bolt step
                scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            }
        }
        // An armed unit keeps firing while the loop is at its neighbours.
        var hits = receiver.Hits.Where(h => units.Any(u => u.RecordId == h.Record)).ToList();
        Assert.NotEmpty(hits);
        Assert.All(hits, h => Assert.Equal((h.Record, 0), (named[h.Answers[7]].RecordId, h.Answers[8])));
    }

    /// <summary>
    /// Selector 5 of an enemy bolt in a split scene: the gap from the bolt model's transformed centre
    /// and radius to the nearer of the two real players.
    /// </summary>
    [MissionFact("CW/M2C.MIS")]
    public void EnemyShot_SelectorFiveMeasuresFromTheBoltsModel()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M2C.MIS")!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        var frontEnd = new PrecinctAssaultFrontEnd();
        frontEnd.SelectCrimeWar2P(3);
        scene.EnableFiring(frontEnd.Session);
        scene.EnableSecondPlayer();
        var world = scene.Entities!;
        var receiver = new Receiver { AskSelectorFive = true };
        world.Spawn(receiver);
        int hits = 0;
        foreach (var turret in world.Units.OfType<CactLinkedPropEntity>()
                     .Where(e => e.DispatchType == 8 && e.Placement.Slot.Definition is not null).Take(8).ToList())
            for (int frame = 0; frame < 60; frame++)
            {
                PutWalker(scene, scene.Walker!, turret.X + 0x5000, turret.Y, turret.Z);
                PutWalker(scene, scene.SecondPlayer!, turret.X + 0x9000, turret.Y, turret.Z);
                scene.PlayerUnit!.Health = scene.SecondPlayerUnit!.Health = 400;
                receiver.Place(turret.X + 0x2000, turret.Y, turret.Z, 0x1000);
                int seen = receiver.Hits.Count;
                scene.AdvanceSplitFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
                foreach (var hit in receiver.Hits.Skip(seen).Where(h => h.Record == turret.RecordId))
                {
                    var model = scene.ModelById(turret.Placement.Slot.Definition!.ResolvedW20)!;
                    int radius = model.FrameBounds[0][6] << 4;
                    var c = hit.Shot.QueryCoord;
                    int[] gaps = new[] { 0, 1 }.Select(i => world.PlayerEntitySlot!(i)!.Value).Select(p =>
                        Octagonal(c.X - p.X, c.Y - p.Y, c.Z - p.Z) - (radius + p.Radius)).ToArray();
                    Assert.NotEqual(gaps[0], gaps[1]);
                    Assert.Equal(Math.Max(0, gaps.Min()), hit.Answers[5]);
                    if (gaps.Min() > 0) hits++;
                }
            }
        Assert.True(hits > 0, "no turret bolt reached the receiver clear of both players");
    }

    private static (LevelScene Scene, Receiver Receiver, Shot Shot) Fire(byte id, bool specialSlot = false)
    {
        var scene = new LevelScene(RetailMissions.Find("PA/CONFT.MIS")!);
        scene.EnableMechMovement();
        if (specialSlot)
        {
            var session = new PrecinctAssaultSession { PlayerOption = 0, Split = 0 };
            session.Loadout[0] = 0x00; session.Loadout[1] = 0x10; session.Loadout[2] = id;
            scene.EnableFiring(session);
            var body = scene.Walker!;
            var pickup = scene.Pickups!.Items.Single(i => i.SectionId == 294);
            for (int i = 0; i < 40 && scene.Weapons!.Slots.Reserve[2] <= 0; i++)
            {
                (body.X, body.Y, body.Z) = (pickup.X, pickup.Y, pickup.Z);
                scene.AttachWalker(body);
                scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            }
            Assert.True(scene.Weapons!.Slots.Reserve[2] > 0);
            // The resupply reserve selects half B. Fire it through the normal frame path until
            // half A becomes active; weapon 0x20's B action is 0x14, its A action is 4.
            scene.Weapons.LockedTarget = () => null;
            for (int i = 0; i < 3000 && scene.Weapons.Slots.Reserve[2] > 0; i++)
                scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.WeaponMask, AnalogPad.Digital);
            Assert.Equal(0, scene.Weapons.Slots.Reserve[2]);
            for (int i = 0; i < 600 && scene.Weapons.Shots.Count != 0; i++)
                scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            Assert.Empty(scene.Weapons.Shots);
        }
        else scene.EnableFiring();
        var walker = scene.Walker!;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        (walker.X, walker.Y, walker.Z, walker.Angle) = (outpost.X, outpost.Y, outpost.Z - 0xE000, 0x400);
        (walker.AxisX, walker.AxisY, walker.AxisZ) = (0x10000, 0, 0);
        scene.AdvanceWalker(1, 0, AnalogPad.Digital);
        scene.Weapons!.LockedTarget = () => null;
        if (!specialSlot) scene.Weapons.Equip(new byte[] { id, 1, 0 });
        uint fireMask = specialSlot ? WeaponInput.WeaponMask : WeaponInput.PrimaryMask;
        for (int i = 0; i < 6 && scene.Weapons.Shots.Count == 0; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, fireMask, AnalogPad.Digital);
        Assert.True(scene.Weapons.Shots.Count > 0,
            $"player health={scene.PlayerUnit!.Health} dead={scene.PlayerUnit.Dead} retired={scene.PlayerUnit.RetiredHandlerActive} deaths={scene.PlayerUnit.DeathCount} timer={scene.PlayerUnit.RespawnTimer318} ammo={scene.Weapons.Slots.Ammo[2]} reserve={scene.Weapons.Slots.Reserve[2]} reload={scene.Weapons.Slots.Timers[2]} button={scene.Weapons.Slots.WeaponState}");
        var shot = scene.Weapons.Shots.First();
        var receiver = new Receiver();
        scene.Entities!.Spawn(receiver);
        return (scene, receiver, shot);
    }

    /// <summary>Flies the shot into the receiver; also returns its velocity and position one frame earlier.</summary>
    private static (Hit Hit, (int X, int Y, int Z) Before, (int X, int Y, int Z) From) Meet(LevelScene scene,
        Receiver receiver, Shot shot)
    {
        for (int i = 0; i < 8; i++)
        {
            var before = scene.Weapons!.Kind15Velocity(shot)!.Value;
            var from = (shot.X, shot.Y, shot.Z);
            receiver.Place(shot.X, shot.Y, shot.Z, 0x3000);
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            if (receiver.Hits.Count > 0) return (receiver.Hits[0], before, from);
        }
        throw new Xunit.Sdk.XunitException("the shot never met the receiver");
    }

    [ConftFact]
    public void LethalDirectPlayerSplashCreditsItsFiringCompanion()
    {
        // The retail dispatcher passes owner->unkDC to gSpawnDirectShot, and the
        // message-4 blast uses that saved entity (gHandleDirectShotProjectile.c:173).
        var catalog = new LevelScene(RetailMissions.Find("PA/CONFT.MIS")!);
        catalog.EnableMechMovement();
        catalog.EnableFiring();
        var candidate = catalog.Weapons!.Registry.Values.First(r =>
            r.HalfA.Action is 1 or 2 or 3 or 0x12 or 0x13 or 0x15
            && r.HalfA.DamageWord >= 16 && r.HalfA.ObjWord00 > 0 && r.HalfA.AmmoWord > 0);
        var (scene, receiver, shot) = Fire(candidate.Id);
        Assert.True(ProjectileBlast.FromDefinition(shot.Definition, shot.X, shot.Y, shot.Z).RadiusWord > 0);
        for (int i = 0; i < 8 && receiver.Hits.Count == 0; i++)
        {
            receiver.Place(shot.X, shot.Y, shot.Z, 0x3000);
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        }
        Assert.NotEmpty(receiver.Hits);
        scene.EnableSecondPlayer();
        var victim = scene.SecondPlayerUnit!;
        victim.Health = victim.ChildDC!.Health = 1;
        var contact = receiver.Hits[0].Shot;
        victim.WorldX = contact.Position.X;
        victim.WorldY = contact.Position.Y;
        victim.WorldZ = contact.Position.Z;
        var source = Assert.IsType<PlayerCompanionEntity>(scene.PlayerUnit!.ChildDC);
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.True(victim.Health < 0);
        Assert.Equal((uint)source.RuntimeId, victim.SourceUnitWord);
        Assert.False(victim.Dead);
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.True(victim.Dead);
        Assert.Equal(1, scene.Walker!.Stats[10]);
    }

    [ConftTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectPlayerSplashClearsARecycledCompanion(bool recycleAfterContact)
    {
        var catalog = new LevelScene(RetailMissions.Find("PA/CONFT.MIS")!);
        catalog.EnableMechMovement();
        catalog.EnableFiring();
        var candidate = catalog.Weapons!.Registry.Values.First(r =>
            r.HalfA.Action is 1 or 2 or 3 or 0x12 or 0x13 or 0x15
            && r.HalfA.DamageWord >= 16 && r.HalfA.ObjWord00 > 0 && r.HalfA.AmmoWord > 0);
        var (scene, receiver, shot) = Fire(candidate.Id);
        var companion = scene.PlayerUnit!.ChildDC!;
        Assert.Equal(companion.RuntimeId, shot.DirectSource?.RuntimeId);
        if (!recycleAfterContact)
        {
            scene.Entities!.AssignRuntimeId(companion);
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            Assert.Null(shot.DirectSource); // gGuidedProjectileUpdate.c:348-351 on the flight step.
        }
        for (int i = 0; i < 8 && receiver.Hits.Count == 0; i++)
        {
            receiver.Place(shot.X, shot.Y, shot.Z, 0x3000);
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        }
        var contact = Assert.Single(receiver.Hits).Shot;
        Assert.True(contact.Blast.RadiusWord > 0);
        if (recycleAfterContact) scene.Entities!.AssignRuntimeId(companion);
        var probe = new BlastProbe(0x3FE0, contact.Position.X, contact.Position.Z, y: contact.Position.Y);
        scene.Entities!.ExtraRadialRecipients.Add(probe);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        var hit = Assert.Single(probe.AreaHits);
        Assert.Null(hit.Source);
        Assert.Equal(0u, hit.SourceWord);
    }

    [ConftFact]
    public void LethalPlayerLobBlastRetiresVictimOnNextDeferredPass()
    {
        var (scene, receiver, shot) = Fire(0x20);
        Meet(scene, receiver, shot);
        scene.EnableSecondPlayer();
        var victim = scene.SecondPlayerUnit!;
        victim.Health = victim.ChildDC!.Health = 1;
        victim.WorldX = shot.X;
        victim.WorldY = shot.Y;
        victim.WorldZ = shot.Z;
        var source = Assert.IsType<PlayerCompanionEntity>(scene.PlayerUnit!.ChildDC);
        int sourceId = source.RuntimeId;
        Assert.Equal(0, scene.Walker!.Stats[10]);
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Equal(0, victim.DeathCount); // players precede projectiles in gProcessDeferredEntityUpdates
        Assert.False(victim.Dead);
        Assert.True(victim.Health < 0);
        Assert.Equal((uint)sourceId, victim.SourceUnitWord);
        Assert.Same(source, scene.Entities!.FindUnitById(sourceId));
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.True(victim.Dead);
        Assert.Equal(1, victim.DeathCount);
        Assert.Equal(1, scene.Walker.Stats[10]);
    }

    [ConftFact]
    public void PlayerLobContactBlastsOnceAfterTheNextMotionStep()
    {
        // jtbl_80011380: contact marks health negative; the next frame's message 6 moves,
        // then the deferred message 4 invokes func_80036AB4 before the pair sweep.
        var (scene, receiver, shot) = Fire(0x20);
        var hit = Meet(scene, receiver, shot);
        Assert.Same(shot, scene.Weapons!.Shots.Single(s => ReferenceEquals(s, shot)));
        var source = scene.PlayerUnit!.ChildDC;
        var probe = new BlastProbe(0x3FE0, shot.X, shot.Z, y: shot.Y);
        scene.Entities!.ExtraRadialRecipients.Add(probe);
        var contact = (shot.X, shot.Y, shot.Z);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.DoesNotContain(shot, scene.Weapons.Shots);
        Assert.NotEqual(contact, (shot.X, shot.Y, shot.Z));
        var area = Assert.Single(probe.AreaHits);
        Assert.Same(source, area.Source);
        Assert.Equal((uint)scene.PlayerUnit.RecordId, area.SourceWord);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Single(probe.AreaHits);
    }

    /// <summary>
    /// Selector 4 of the kind-7 and kind-0xF shots: gStepBurstProjectileMotion.c:136-152 and
    /// gStepProjectileMotion.c:242-264 take the gravity off the velocity, move by it and store its
    /// length over 300. Checked against that step and, independently, against the distance flown.
    /// Selector 0 is the spawner's own word (gSpawnLobShot.c 0x28, gSpawnStaticProjectile.c 0x3E8,
    /// gSpawnJitterProjectile.c 0x4E20).
    /// </summary>
    [ConftTheory]
    [InlineData(0x20, 4, 0x28)]
    [InlineData(0x22, 5, 0x3E8)]
    [InlineData(0x24, 9, 0x4E20)]
    public void PlayerLobShots_AnswerTheSpeedOfTheirMotion(byte id, int action, int health)
    {
        var (scene, receiver, shot) = Fire(id);
        Assert.Equal(action, shot.Definition.Action);
        Assert.True(scene.Weapons!.IsKind15(shot));
        scene.PlayerUnit!.Group17 = 0x5A;
        var (hit, v, from) = Meet(scene, receiver, shot);
        int bias = (action == 5 ? 0x10000 : shot.Definition.ArcWord << 4) * RetailClock.TicksPerFrame / 300;
        int vy = action != 4 && v.Y > 0 && v.Y < bias ? 0 : v.Y - bias;
        int expected = MechMath.VectorLength3D(v.X, vy, v.Z) / 300;
        Assert.Equal(expected, hit.Answers[4]);
        Assert.True(expected > 0);
        double flown = Math.Sqrt(Math.Pow(hit.Shot.Position.X - from.X, 2) + Math.Pow(hit.Shot.Position.Y - from.Y, 2)
            + Math.Pow(hit.Shot.Position.Z - from.Z, 2));
        double speed = flown * 65536 / (RetailClock.TicksPerFrame * 218) / 300;
        Assert.InRange(hit.Answers[4], speed * 0.9 - 2, speed * 1.15 + 2);   // func_8001A074 approximates the root
        Assert.Equal((health, 0x5A, (int)scene.PlayerUnit.Team18), (hit.Answers[0], hit.Answers[7], hit.Answers[8]));
    }

    /// <summary>
    /// The +0x5C centre of the static lob, whose shipped model is off centre by (-16, 36, 0): under the
    /// launch basis of the +z axis while it falls (gInitKind15Projectile.c:150-156), and under the spin
    /// matrix once a proximity contact set control bit 1 (gStepProjectileMotion.c:203,215-217).
    /// </summary>
    [ConftTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void StaticLob_KeepsItsLaunchBasisUntilItSpins(bool spins)
    {
        var (scene, receiver, shot) = Fire(0x22);
        Assert.Equal((-16, 36, 0), (shot.Model.FrameBounds[0][0], shot.Model.FrameBounds[0][1], shot.Model.FrameBounds[0][2]));
        if (spins)
        {
            // In the reach of the proximity stage (:190-195) and outside the height slab of the pair test.
            var decoy = new Decoy(shot.X, shot.Y - 0x4E20, shot.Z);
            scene.Entities!.Spawn(decoy);
            for (int i = 0; i < 6; i++) scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            Assert.NotNull(scene.Weapons!.ShotBasis(shot));
            LiveEntity.Retire(decoy, scene.Entities);
        }
        var (hit, _, _) = Meet(scene, receiver, shot);
        var at = hit.Shot.Position;
        var words = Words(hit.Shot.QueryCoord);
        // gBuildBasisFromAxis of (0, 0, 0x10000) is the identity.
        var falling = Centre(shot.Model, new[] { 0x10000, 0, 0, 0, 0x10000, 0, 0, 0, 0x10000 }, at);
        Assert.InRange(falling.Item1, at.X - (16 << 4) - 16, at.X - (16 << 4) + 16);
        Assert.InRange(falling.Item2, at.Y + (36 << 4) - 16, at.Y + (36 << 4) + 16);
        if (!spins)
        {
            Assert.Equal(falling, words);
            return;
        }
        var spinning = Enumerable.Range(1, 40).Select(step =>
        {
            var basis = new int[9];
            MechWalker.RotationMatrix(step * RetailClock.TicksPerFrame << 4, 0, 0, basis);
            return Centre(shot.Model, basis, at);
        });
        Assert.Contains(words, spinning);
        Assert.NotEqual(falling, words);
    }

    /// <summary>
    /// TODO 363: gInitKind15Projectile.c:146-155 initializes the static lob's zero velocity to +z
    /// and builds +0x2C once via gBuildBasisFromAxis (func_800193F8); gStepProjectileMotion.c:215-217
    /// leaves +0x2C untouched while not spinning even after :262-265 turns direction downwards.
    /// gHandleProjectileMessage.c:70-73 and gTestEntityPairCollision.c:91-95 use that retained
    /// matrix and transformed centre for both the coarse and part tests.
    /// </summary>
    [ConftFact]
    public void StaticLob_PairPassUsesRetainedLaunchBasisWhileFalling()
    {
        var (scene, _, shot) = Fire(0x22);
        Assert.Equal((-16, 36, 0), (shot.Model.FrameBounds[0][0], shot.Model.FrameBounds[0][1], shot.Model.FrameBounds[0][2]));
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Contains(shot, scene.Weapons!.Shots);
        Assert.True(shot.Direction[1] < 0);
        Assert.Null(scene.Weapons.ShotBasis(shot));

        var receivers = new List<Receiver>();
        for (int x = -768; x <= 768; x += 192)
        for (int y = -192; y <= 1152; y += 192)
        {
            var r = new Receiver();
            r.Place(shot.X + x, shot.Y + y, shot.Z, 64);
            scene.Entities!.Spawn(r);
            receivers.Add(r);
        }
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        // Retail func_800193F8 on (0, 0, 0x10000), verified by QEMU unit-movers.vectors basis_axis_posz.
        int[] retailLaunchBasis = { 65504, 0, 0, 0, 65504, 0, 0, 0, 65536 };
        var retail = CollisionCoord.FromModel(shot.X, shot.Y, shot.Z, shot.Model, basis: retailLaunchBasis);
        int expectedHits = 0;
        foreach (var receiver in receivers)
        {
            var target = receiver.Coord!.Value;
            bool expected = EntityPairCollision.ReachesPartTest(target, retail)
                && EntityPairCollision.PartHitMask(target, retail) != 0;
            if (expected) expectedHits++;
            Assert.Equal(expected, receiver.Hits.Any(h => h.Shot.RecordId == (scene.Actor.Id | 0xC000)));
        }
        Assert.True(expectedHits > 0, "no target tested the shipped static-lob pose");
    }

    /// <summary>
    /// TODO 363: gInitKind15Projectile.c:146-155 builds the static lob's +0x2C matrix once from +z,
    /// and gStepProjectileMotion.c:215-217 leaves +0x2C untouched while not spinning even as gravity
    /// turns direction downward to (0, -0x10000, 0). ShotDrawBasis must return that same retained
    /// launch basis instead of collapsing to FlightBasis((0, -0x10000, 0)) with zero rows 0 and 1.
    /// </summary>
    [ConftFact]
    public void StaticLob_DrawBasisStaysLaunchIdentityWhileFalling()
    {
        var (scene, _, shot) = Fire(0x22);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Contains(shot, scene.Weapons!.Shots);
        Assert.True(shot.Direction[1] < 0);
        Assert.Null(scene.Weapons.ShotBasis(shot));
        // Retail func_800193F8 on (0, 0, 0x10000), verified by QEMU unit-movers.vectors basis_axis_posz.
        int[] retailLaunchBasis = { 65504, 0, 0, 0, 65504, 0, 0, 0, 65536 };
        Assert.Equal(retailLaunchBasis, scene.ShotDrawBasis(shot));
        Assert.NotEqual(ShotMotion.FlightBasis(shot.Direction), scene.ShotDrawBasis(shot));
    }

    /// <summary>
    /// CONFT's special-slot weapon 0x22 reaches column 0xA7 on contact. Its kind-59 record has flag 4,
    /// so gBuildNodePlacement.c:283-305 copies the retiring projectile holder's basis into the
    /// effect placement. This observes the spawned actor, not the projectile metadata itself.
    /// </summary>
    [ConftFact]
    public void StaticLob_ImpactActorReceivesRetainedBasis()
    {
        var scene = new LevelScene(RetailMissions.Find("PA/CONFT.MIS")!);
        scene.EnableMechMovement();
        var session = new PrecinctAssaultSession { PlayerOption = 0, Split = 0 };
        session.Loadout[0] = 0x00;
        session.Loadout[1] = 0x10;
        session.Loadout[2] = 0x22;
        scene.EnableFiring(session);
        var walker = scene.Walker!;
        var pickup = scene.Pickups!.Items.Single(i => i.SectionId == 294);
        for (int i = 0; i < 40 && scene.Weapons!.Slots.Reserve[2] <= 0; i++)
        {
            (walker.X, walker.Y, walker.Z) = (pickup.X, pickup.Y, pickup.Z);
            scene.AttachWalker(walker);
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        }
        Assert.True(scene.Weapons!.Slots.Reserve[2] > 0);
        scene.Weapons.LockedTarget = () => null;
        for (int i = 0; i < 6 && scene.Weapons.Shots.Count == 0; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.WeaponMask, AnalogPad.Digital);
        var shot = Assert.Single(scene.Weapons.Shots);
        Assert.Equal(5, shot.Definition.Action);
        for (int i = 0; i < 6; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Contains(shot, scene.Weapons.Shots);
        Assert.True(shot.Direction[1] < 0);
        var receiver = new Receiver();
        scene.Entities!.Spawn(receiver);
        Assert.Equal((-16, 36, 0), (shot.Model.FrameBounds[0][0], shot.Model.FrameBounds[0][1], shot.Model.FrameBounds[0][2]));
        Meet(scene, receiver, shot);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.DoesNotContain(shot, scene.Weapons!.Shots);
        Assert.Equal(0xA7, shot.Definition.ObjWord0E);
        var fx = Assert.Single(scene.Weapons.EffectSpawns.Where(e => e.Column == 0xA7));
        var actor = Assert.IsType<Kind59GlowActor>(fx.GlowActor);
        Assert.Contains(actor, scene.GlowActors);
        Assert.Equal(4, actor.Flags1A & 0x104);
        // func_800193F8 (+z), from the original-C unit-movers basis_axis_posz vector.
        Assert.Equal(new[] { 65504, 0, 0, 0, 65504, 0, 0, 0, 65536 }, actor.Matrix[..9]);
    }

    /// <summary>
    /// A shot fired by player two must be drawn with the matrix owned by that player's
    /// weapon block. The retail +Z matrix is the original-C unit-movers basis_axis_posz vector.
    /// </summary>
    [ConftFact]
    public void SecondPlayerStaticLob_DrawUsesItsRetainedBasis()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3, beforeStart: frontEnd =>
        {
            Assert.InRange(2, frontEnd.LoadoutTable[2].Min, frontEnd.LoadoutTable[2].Max);
            frontEnd.LoadoutSelection[2, 1] = 2;
        });
        var scene = flow.Level!;
        var weapons = scene.SecondWeapons!;
        Assert.Equal(0x22, weapons.Slots.SlotIds[2]);
        var walker = scene.SecondPlayer!;
        var pickup = scene.Pickups!.Items.Single(i => i.SectionId == 294);
        for (int i = 0; i < 40 && weapons.Slots.Reserve[2] <= 0; i++)
        {
            (walker.X, walker.Y, walker.Z) = (pickup.X, pickup.Y, pickup.Z);
            scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        }
        Assert.True(weapons.Slots.Reserve[2] > 0);
        for (int i = 0; i < 40; i++)
            scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        weapons.LockedTarget = () => null;
        for (int i = 0; i < 6 && weapons.Shots.Count == 0; i++)
            scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital,
                WeaponInput.WeaponMask, AnalogPad.Digital);
        var shot = Assert.Single(weapons.Shots);
        Assert.Equal(5, shot.Definition.Action);
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Contains(shot, weapons.Shots);
        Assert.True(shot.Direction[1] < 0);
        int[] retailLaunchBasis = { 65504, 0, 0, 0, 65504, 0, 0, 0, 65536 };
        Assert.Equal(retailLaunchBasis, scene.ShotDrawBasis(shot));
        scene.RenderSplit(flow.Camera, flow.SecondCamera);
        var withShot = (byte[])scene.Rgb.Clone();
        weapons.Shots.Remove(shot);
        scene.RenderSplit(flow.Camera, flow.SecondCamera);
        Assert.NotEqual(withShot, scene.Rgb);
    }

    /// <summary>
    /// Unlike kind-0xF, action 4's kind-7 handler rebuilds the matrix from the live direction
    /// each step (gHandleProjectileMsg.c:146-157). The fixture fires the shipped weapon 0x20.
    /// FlightBasis itself has separate original-C vector coverage in ShotFlightBasisFixedPointTests;
    /// this regression distinguishes the live direction from the previously captured launch direction.
    /// </summary>
    [ConftFact]
    public void PlayerKind7_UsesLiveFlightBasisAfterItsArcChanges()
    {
        var (scene, receiver, shot) = Fire(0x20, specialSlot: true);
        Assert.Equal(4, shot.Definition.Action);
        int[] launch = ShotMotion.FlightBasis(shot.Direction);
        for (int i = 0; i < 6; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Contains(shot, scene.Weapons!.Shots);
        var live = ShotMotion.FlightBasis(shot.Direction);
        Assert.NotEqual(launch, live);
        Assert.Equal(live, scene.ShotDrawBasis(shot));

        var (hit, _, _) = Meet(scene, receiver, shot);
        Assert.NotNull(hit.Shot.QueryCoord.PartPose);
        Assert.Equal(ShotMotion.FlightBasis(shot.Direction), hit.Shot.QueryCoord.PartPose!.Value.Matrix.W);
    }

    /// <summary>
    /// TODO 363: once proximity contact sets control bit 1 on weapon 0x22 (gStepProjectileMotion.c:203,
    /// 215-217), the pair pass must test the off-centre (-16, 36, 0) model using the live x-spin
    /// matrix at +0x2C, matching gHandleProjectileMessage.c:70-73 and gTestEntityPairCollision.c:91-95.
    /// </summary>
    [ConftFact]
    public void StaticLob_SpinningPairPassUsesSpinMatrixOverReceiverGrid()
    {
        var (scene, _, shot) = Fire(0x22);
        var decoy = new Decoy(shot.X, shot.Y - 0x4E20, shot.Z);
        scene.Entities!.Spawn(decoy);
        for (int i = 0; i < 11; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Contains(shot, scene.Weapons!.Shots);
        var spinBefore = scene.Weapons.ShotBasis(shot);
        Assert.NotNull(spinBefore);
        LiveEntity.Retire(decoy, scene.Entities);

        var vel = scene.Weapons.Kind15Velocity(shot)!.Value;
        int nextVy = vel.Y - (0x8000 * RetailClock.TicksPerFrame) / 300;
        int nextY = shot.Y + (int)(((long)nextVy * (RetailClock.TicksPerFrame * 218)) >> 16);
        var receivers = new List<Receiver>();
        for (int x = -1536; x <= 1536; x += 192)
        for (int z = -1536; z <= 1536; z += 192)
        {
            var r = new Receiver();
            r.Place(shot.X + x, nextY + 576, shot.Z + z, 64);
            scene.Entities.Spawn(r);
            receivers.Add(r);
        }
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        // After step 12, spin angle = 12 * 5 << 4 = 960; build from gBuildRotationMatrix.
        var spinBasis = new int[9];
        MechWalker.RotationMatrix(12 * RetailClock.TicksPerFrame << 4, 0, 0, spinBasis);
        int[] retailLaunchBasis = { 65504, 0, 0, 0, 65504, 0, 0, 0, 65536 };
        var retailSpin = CollisionCoord.FromModel(shot.X, shot.Y, shot.Z, shot.Model, basis: spinBasis);
        var identityLaunch = CollisionCoord.FromModel(shot.X, shot.Y, shot.Z, shot.Model, basis: retailLaunchBasis);
        int expectedHits = 0, launchDiffs = 0;
        foreach (var receiver in receivers)
        {
            var target = receiver.Coord!.Value;
            bool expected = EntityPairCollision.ReachesPartTest(target, retailSpin)
                && EntityPairCollision.PartHitMask(target, retailSpin) != 0;
            bool ifIdentity = EntityPairCollision.ReachesPartTest(target, identityLaunch)
                && EntityPairCollision.PartHitMask(target, identityLaunch) != 0;
            if (expected) expectedHits++;
            if (expected != ifIdentity) launchDiffs++;
            Assert.Equal(expected, receiver.Hits.Any(h => h.Shot.RecordId == (scene.Actor.Id | 0xC000)));
        }
        Assert.True(expectedHits > 0, "no receiver tested the spinning static-lob pose");
        Assert.True(launchDiffs > 0, "receiver grid did not distinguish spinning pose from launch pose");
    }

    /// <summary>
    /// TODO 361: LAX2 type-5 Cact record 22 carries key 2 / action 4 (0x1bdd7c: w0c=75, w0e=0,
    /// w12=20, w16=6144, w1b=0xe4, model 100). Placing the player in front of it and stepping
    /// AdvanceSoloFrame reaches gFireEntityWeapon case 4 -> gSpawnLobShot (func_8005E9E4) ->
    /// kind-7 handler func_80036E6C (lifted launch, LobMotion.Solve, gStepBurstProjectileMotion).
    /// </summary>
    [MissionFact("CW/LAX2.MIS")]
    public void EnemyLob_Lax2Record22SpawnsAndFliesKind7Projectile()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/LAX2.MIS")!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var actor = scene.Entities!.Units.OfType<CactClassFiveEntity>().Single(c => c.RecordId == 22);
        var slot = actor.ArmyHandler!.Slot;
        Assert.Equal(2, slot.Definition!.Key);
        Assert.Equal(4, slot.Definition.Type);
        var model = scene.ModelById(slot.Definition.ResolvedW20)!;
        int expectedLift = LevelWeapons.LaunchLift(model);
        Assert.True(expectedLift > 0);

        int px = actor.X + (int)((long)actor.DirX * 16000 >> 16);
        int pz = actor.Z + (int)((long)actor.DirZ * 16000 >> 16);
        PutWalker(scene, scene.Walker!, px, actor.Y, pz);
        scene.PlayerUnit!.Health = 400;

        var army = scene.ArmyAttackWorld!;
        (int X, int Y, int Z)? observedMuzzle = null;
        var realMuzzle = army.TransformPartVertex!;
        army.TransformPartVertex = (s, a) =>
        {
            var m = realMuzzle(s, a);
            if (ReferenceEquals(s, slot)) observedMuzzle = m;
            return m;
        };

        var fire = scene.EnemyFire!;
        int targetY = scene.Walker!.Y;
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

        Assert.NotNull(observedMuzzle);
        Assert.True(fire.LobShotCount > 0, "LAX2 record 22 should spawn a live kind-7 lob shot");
        var view = Assert.Single(fire.LobShotViews, v => v.ModelId == slot.Definition.ResolvedW20);
        // gSpawnLobShot.c:110 lifts muzzle.Y by model frame-0 radius << 4 before gSolveLobVector.
        int[] lifted = { observedMuzzle!.Value.X, observedMuzzle.Value.Y + expectedLift, observedMuzzle.Value.Z };
        int[] dst = { px, targetY, pz };
        int[] expectedVel = LobMotion.Solve(unchecked((short)slot.Definition.W12) << 4, lifted, dst,
            unchecked((short)slot.Definition.W16) << 4);
        int gravity = unchecked((short)slot.Definition.W16) << 4;
        int vy1 = expectedVel[1] - (gravity * RetailClock.LocomotionTicks) / 300;
        int step = RetailClock.LocomotionTicks * 218;
        int ex1 = lifted[0] + (int)(((long)expectedVel[0] * step) >> 16);
        int ey1 = lifted[1] + (int)(((long)vy1 * step) >> 16);
        int ez1 = lifted[2] + (int)(((long)expectedVel[2] * step) >> 16);
        Assert.Equal((ex1, ey1, ez1), (view.X, view.Y, view.Z));
        Assert.Equal(RetailClock.LocomotionTicks, view.Age);

        // Frame 1: verify second-step gravity integration and message-11 contact delivery with
        // retail kind-7 speed (VectorLength3D(vel)/300), health 0x28 and W0C damage 75.
        int vy2 = vy1 - (gravity * RetailClock.LocomotionTicks) / 300;
        int ex2 = ex1 + (int)(((long)expectedVel[0] * step) >> 16);
        int ey2 = ey1 + (int)(((long)vy2 * step) >> 16);
        int ez2 = ez1 + (int)(((long)expectedVel[2] * step) >> 16);
        var receiver = new Receiver();
        receiver.Place(ex2, ey2, ez2, 0x1000);
        scene.Entities.Spawn(receiver);
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        var hit = Assert.Single(receiver.Hits, h => h.Record == 22);
        Assert.Equal((ex2, ey2, ez2), hit.Shot.Position);
        Assert.Equal(0x28, hit.Answers[0]); // gSpawnLobShot.c:92 args.unk18 = 0x28
        Assert.Equal(MechMath.VectorLength3D(expectedVel[0], vy2, expectedVel[2]) / 300, hit.Answers[4]);
        Assert.Equal((short)75, hit.Shot.Word1A); // def +0x0C (W0C)
    }

    /// <summary>
    /// The message-11 order of a projectile pair follows the list: gSpawnQueuedEntity.c:57-59 appends,
    /// the grid head-prepends (gBuildSingleViewObjectGrid.c:150-160), and gTestEntityPairCollision.c:99-100
    /// calls the newer entity first. A receiver older than the lob therefore reads the -1 the lob's own
    /// message 11 stored (jtbl_80011380 case 11), and a newer one still reads the spawn word 0x28.
    /// </summary>
    [MissionFact("CW/LAX2.MIS")]
    public void EnemyLobContact_CallsTheNewerEntityFirst()
    {
        Assert.Equal(-1, LobHealthAtContact(receiverOlder: true));
        Assert.Equal(0x28, LobHealthAtContact(receiverOlder: false));
    }

    private static int LobHealthAtContact(bool receiverOlder)
    {
        var scene = new LevelScene(RetailMissions.Find("CW/LAX2.MIS")!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var actor = scene.Entities!.Units.OfType<CactClassFiveEntity>().Single(c => c.RecordId == 22);
        int px = actor.X + (int)((long)actor.DirX * 16000 >> 16);
        int pz = actor.Z + (int)((long)actor.DirZ * 16000 >> 16);
        PutWalker(scene, scene.Walker!, px, actor.Y, pz);
        scene.PlayerUnit!.Health = 400;

        var receiver = new Receiver();
        receiver.Place(0, 0, 0, 0);
        if (receiverOlder) scene.Entities.Spawn(receiver);
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        var lob = Assert.Single(scene.EnemyFire!.LobShotViews);
        Assert.Empty(receiver.Hits);
        if (!receiverOlder) scene.Entities.Spawn(receiver);

        receiver.Place(lob.X, lob.Y, lob.Z, 0x4000);
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        var hit = Assert.Single(receiver.Hits, h => h.Record == 22);
        Assert.Equal(-1, hit.Shot.Health);
        return hit.Answers[0];
    }

    /// <summary>
    /// TODO 361: M3A type-8 Cact turret record 267 (and 72/75/78) carries key 13 / action 4
    /// (0x1ad04c: w0c=200, w0e=614 -> blast radius 9824, w12=23, w16=8192, model 81). Verifies real
    /// production reach, kind-7 flight, exact shooter attribution and exact independent QEMU-MIPS
    /// gApplyRadialContactDamage (func_800410BC) falloff: 116 at dx=0x1000 (4096) and 74 at dx=0x1800 (6144).
    /// </summary>
    [MissionFact("CW/M3A.MIS")]
    public void EnemyLob_M3aTurretRecord267SpawnsKind7ShotAndBlastsOnImpact()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M3A.MIS")!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var turret = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(c => c.RecordId == 267);
        var slot = turret.Placement.Slot;
        Assert.Equal(13, slot.Definition!.Key);
        Assert.Equal(4, slot.Definition.Type);

        var fire = scene.EnemyFire!;
        EnemyShotView? lob = null;
        for (int f = 0; f < 120 && lob is null; f++)
        {
            PutWalker(scene, scene.Walker!, turret.X + 0x6000, turret.Y, turret.Z);
            scene.PlayerUnit!.Health = 400;
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            lob = fire.LobShotViews.FirstOrDefault(v => v.ModelId == slot.Definition.ResolvedW20);
        }
        Assert.NotNull(lob);

        // Place two bystanders at fixed planar offsets dx=0x1000 (4096) and dx=0x1800 (6144) from
        // the pre-step shot position. Because gStepBurstProjectileMotion.c:143-149 refuses the step
        // on map hit, detonation occurs at that exact pre-step position, so planar distances are
        // exactly 4096 and 6144 (QEMU-MIPS func_800410BC oracle: 116 and 74 for strength=200, radius=9824).
        var bystanderNear = new RadialListener(0x3FF2);
        var bystanderFar = new RadialListener(0x3FF3);
        int impactCount = 0;
        for (int f = 0; f < 180 && bystanderNear.RadialHits == 0; f++)
        {
            var current = fire.LobShotViews.FirstOrDefault(v => v.ModelId == slot.Definition.ResolvedW20);
            if (current is not null)
            {
                bystanderNear.Place(current.X + 0x1000, current.Y, current.Z);
                bystanderFar.Place(current.X + 0x1800, current.Y, current.Z);
                if (bystanderNear.RuntimeId == 0) scene.Entities.Spawn(bystanderNear);
                if (bystanderFar.RuntimeId == 0) scene.Entities.Spawn(bystanderFar);
            }
            scene.PlayerUnit!.Health = 400;
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            if (current is not null && !fire.LobShotViews.Any(v => v.ModelId == slot.Definition.ResolvedW20))
                impactCount++;
        }
        Assert.True(bystanderNear.RadialHits > 0, $"M3A lob detonation should deliver radial blast (impacts {impactCount})");
        Assert.NotNull(bystanderNear.LastAreaHit);
        Assert.NotNull(bystanderFar.LastAreaHit);
        Assert.Equal(267u, bystanderNear.LastAreaHit!.SourceWord);
        Assert.Same(turret, bystanderNear.LastAreaHit.Source);
        Assert.Equal((ushort)116, bystanderNear.LastAreaHit.Amount); // QEMU-MIPS func_800410BC(200, 9824, d=4096)
        Assert.Equal((ushort)74, bystanderFar.LastAreaHit!.Amount);  // QEMU-MIPS func_800410BC(200, 9824, d=6144)
    }

    [MissionFact("CW/M3A.MIS")]
    public void SchedulerFiredEnemyLobDamagesPlayerAtCOracleFalloff()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M3A.MIS")!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var turret = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(c => c.RecordId == 267);
        var definition = turret.Placement.Slot.Definition!;
        Assert.Equal(13, definition.Key);
        Assert.Equal(4, definition.Type);
        var fire = scene.EnemyFire!;
        EnemyShotView? lob = null;
        for (int f = 0; f < 120 && lob is null; f++)
        {
            PutWalker(scene, scene.Walker!, turret.X + 0x6000, turret.Y, turret.Z);
            scene.PlayerUnit!.Health = 400;
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            lob = fire.LobShotViews.FirstOrDefault(v => v.ModelId == definition.ResolvedW20);
        }
        Assert.NotNull(lob);
        var listener = new RadialListener(0x3FF2);
        for (int f = 0; f < 180 && listener.RadialHits == 0; f++)
        {
            var current = fire.LobShotViews.FirstOrDefault(v => v.ModelId == definition.ResolvedW20);
            Assert.NotNull(current);
            PutWalker(scene, scene.Walker!, current!.X + 0x1000, current.Y, current.Z);
            listener.Place(current.X + 0x1000, current.Y, current.Z);
            if (listener.RuntimeId == 0) scene.Entities.Spawn(listener);
            scene.PlayerUnit!.Health = 400;
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        }
        Assert.Equal(1, listener.RadialHits);
        Assert.Equal((ushort)116, listener.LastAreaHit!.Amount); // QEMU-MIPS strength 200, radius 9824, d=4096.
        Assert.Equal(284, scene.PlayerUnit!.Health);
    }

    /// <summary>
    /// TODO 361/362, review F1 for kind-7 lobs: a lob whose swept step hits the map keeps its
    /// pre-step position and marks unk1C = -1 (gStepBurstProjectileMotion.c:143-146), and the same
    /// frame's deferred message 4 (gRunSoloSessionFrame.c:180-183 ->
    /// gProcessDeferredEntityUpdates.c:59-60) retires and blasts it before the grid pass
    /// (gBuildSingleViewObjectGrid.c:99) can offer it to any pair. A pair-capable receiver at the
    /// death position therefore takes no message 11 while the radial blast still lands there.
    /// Pass 1 flies the scheduler-fired M3A record-267 lob and discovers the fatal frame and the
    /// pre-step position from production observations only; the exact QEMU-MIPS
    /// func_800410BC(200, 9824, d=4096) falloff 116 at dx=0x1000 proves the blast centre is that
    /// pre-step position (a contact death would blast one message-6 step later at a moved centre).
    /// Pass 2 replays the deterministic script and places a receiver and a centre listener at that
    /// position one frame ahead; the centre listener takes 199, the value the C fixed-point
    /// falloff delivers for planar distances 0..49 (derivation below), which pins the blast centre
    /// to a 49-unit box around the observed pre-step position rather than claiming exact coordinates.
    /// </summary>
    [MissionFact("CW/M3A.MIS")]
    public void EnemyLob_MapDeathPrecedesPairSweep()
    {
        (int Frame, (int X, int Y, int Z) Pos, RadialListener Bystander) FlyLob(
            Action<int, LevelScene, (int X, int Y, int Z)>? atFrameStart = null)
        {
            var scene = new LevelScene(RetailMissions.Find("CW/M3A.MIS")!) { EnableCsacSpawner = true };
            scene.EnableMechMovement();
            scene.EnableFiring();
            var turret = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(c => c.RecordId == 267);
            var definition = turret.Placement.Slot.Definition!;
            var fire = scene.EnemyFire!;
            EnemyShotView? lob = null;
            for (int f = 0; f < 120 && lob is null; f++)
            {
                PutWalker(scene, scene.Walker!, turret.X + 0x6000, turret.Y, turret.Z);
                scene.PlayerUnit!.Health = 400;
                scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
                lob = fire.LobShotViews.FirstOrDefault(v => v.ModelId == definition.ResolvedW20);
            }
            Assert.NotNull(lob);
            // Park the walker clear of the solved target point so the lob cannot contact him.
            PutWalker(scene, scene.Walker!, lob!.X + 0x10000, lob.Y, lob.Z + 0x10000);
            var bystander = new RadialListener(0x3FF2);
            for (int f = 0; f < 200; f++)
            {
                var current = fire.LobShotViews.FirstOrDefault(v => v.ModelId == definition.ResolvedW20);
                if (current is null)
                    throw new Xunit.Sdk.XunitException($"the record-267 lob left flight before frame {f} without a blast");
                atFrameStart?.Invoke(f, scene, (current.X, current.Y, current.Z));
                bystander.Place(current.X + 0x1000, current.Y, current.Z);
                if (bystander.RuntimeId == 0) scene.Entities!.Spawn(bystander);
                scene.PlayerUnit!.Health = 400;
                scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
                if (!fire.LobShotViews.Any(v => v.ModelId == definition.ResolvedW20))
                    return (f, (current.X, current.Y, current.Z), bystander);
            }
            throw new Xunit.Sdk.XunitException("the record-267 lob did not leave flight within 200 frames");
        }

        // Pass 1: observe the fatal frame and prove the death was a map hit at the pre-step position.
        var first = FlyLob();
        Assert.Equal(1, first.Bystander.RadialHits);
        Assert.Equal(267u, first.Bystander.LastAreaHit!.SourceWord);
        Assert.Equal((ushort)116, first.Bystander.LastAreaHit!.Amount);  // QEMU-MIPS func_800410BC(200, 9824, d=4096)

        // Pass 2: replay the deterministic script; at the fatal frame's start the lob must still be
        // at the observed pre-step position, where a pair-capable receiver and a centre listener wait.
        Receiver? receiver = null;
        RadialListener? centre = null;
        var second = FlyLob((f, scene, pos) =>
        {
            if (f != first.Frame) return;
            Assert.Equal(first.Pos, pos);
            receiver = new Receiver();
            receiver.Place(pos.X, pos.Y, pos.Z, 0x2000);
            scene.Entities!.Spawn(receiver);
            centre = new RadialListener(0x3FF3);
            centre.Place(pos.X, pos.Y, pos.Z);
            scene.Entities.Spawn(centre);
        });
        Assert.Equal(first.Frame, second.Frame);
        Assert.Equal(first.Pos, second.Pos);
        Assert.NotNull(receiver);
        Assert.NotNull(centre);
        // The map-dead lob is retired before the grid pass: no message 11 reaches the receiver...
        Assert.DoesNotContain(receiver!.Hits, h => h.Record == 267);
        // ...while the blast lands at the pre-step position and at dx=0x1000 with the QEMU-pinned
        // falloff. The centre value 199 is C fixed-point arithmetic, not a QEMU run:
        // gApplyRadialContactDamage.c:146-171 builds the field strength * (0x80000000 / (radius >> 1))
        // and :194-205 delivers ((radius - d) * field) >> 32, so for this lob (strength = definition
        // W0C = 200, radius = blast word << 4 = 9824) amount(d) = ((9824 - d) * 87438200) >> 32.
        // That reproduces the QEMU-MIPS oracle points 116 at d=4096 and 74 at d=6144 and equals 199
        // for planar d in [0, 49], pinning the centre to a 49-unit box around the pre-step position.
        Assert.Equal(1, centre!.RadialHits);
        Assert.Equal(267u, centre.LastAreaHit!.SourceWord);
        Assert.Equal((ushort)199, centre.LastAreaHit!.Amount);
        Assert.Equal(1, second.Bystander.RadialHits);
        Assert.Equal((ushort)116, second.Bystander.LastAreaHit!.Amount);
    }

    /// <summary>
    /// TODO 361/362, review F2: a lob that contacts a target in the pair sweep marks unk1C = -1 too
    /// late for that frame's deferred message 4 (gRunSoloSessionFrame.c:180-183), so it takes one
    /// more message-6 step and blasts at the post-step position in the next frame
    /// (gProcessDeferredEntityUpdates.c:59-60 -> gUpdateLinkedDamageSource.c:62-64). The next-step
    /// blast centre is pinned without port helpers: gStepBurstProjectileMotion.c:136-143 biases only
    /// the velocity Y word between steps, so the next step repeats the previously observed planar
    /// (X/Z) step; a listener at contact + that step takes 199, the value the C fixed-point falloff
    /// (gApplyRadialContactDamage.c:146-171,194-205: amount(d) = ((9824 - d) * 87438200) >> 32 for
    /// this lob, reproducing the QEMU-MIPS oracle points 116 at d=4096 and 74 at d=6144) delivers
    /// for planar d in [0, 49], while a listener at the contact position takes strictly less.
    /// The pin therefore localizes the centre to a 49-unit box around the predicted next-step point,
    /// not to exact coordinates; an exact pin would need a QEMU run of the lob step itself.
    /// </summary>
    [MissionFact("CW/M3A.MIS")]
    public void EnemyLob_ContactBlastIsDeferredUntilNextMotionStep()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M3A.MIS")!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var turret = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(c => c.RecordId == 267);
        var definition = turret.Placement.Slot.Definition!;
        var fire = scene.EnemyFire!;
        EnemyShotView? lob = null;
        for (int f = 0; f < 120 && lob is null; f++)
        {
            PutWalker(scene, scene.Walker!, turret.X + 0x6000, turret.Y, turret.Z);
            scene.PlayerUnit!.Health = 400;
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            lob = fire.LobShotViews.FirstOrDefault(v => v.ModelId == definition.ResolvedW20);
        }
        Assert.NotNull(lob);
        var launch = (lob!.X, lob.Y, lob.Z);
        var receiver = new Receiver();
        receiver.Place(lob.X, lob.Y, lob.Z, 0x2000);
        var bystander = new RadialListener(0x3FF2);
        bystander.Place(lob.X + 0x1000, lob.Y, lob.Z);
        scene.Entities.Spawn(receiver);
        scene.Entities.Spawn(bystander);
        PutWalker(scene, scene.Walker!, lob.X + 0x10000, lob.Y, lob.Z + 0x10000);
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        Assert.Contains(receiver.Hits, h => h.Record == 267);
        Assert.Equal(0, bystander.RadialHits);
        // The contact-dead lob is still in flight at its post-step position: the position the
        // frame's pair sweep tested and the pre-step position of the following message-6 step.
        var contact = Assert.Single(fire.LobShotViews, v => v.ModelId == definition.ResolvedW20);
        // gStepBurstProjectileMotion.c:136-143 biases only the velocity Y word, so the next step
        // repeats the observed planar step: the message-4 blast centre is contact + that step.
        var atCentre = new RadialListener(0x3FF3);
        atCentre.Place(unchecked(contact.X + (contact.X - launch.X)), contact.Y,
            unchecked(contact.Z + (contact.Z - launch.Z)));
        var atContact = new RadialListener(0x3FF4);
        atContact.Place(contact.X, contact.Y, contact.Z);
        scene.Entities.Spawn(atCentre);
        scene.Entities.Spawn(atContact);
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        Assert.Equal(1, bystander.RadialHits);
        Assert.Equal(1, atCentre.RadialHits);
        Assert.Equal(267u, atCentre.LastAreaHit!.SourceWord);
        Assert.Equal((ushort)199, atCentre.LastAreaHit!.Amount);   // planar d in [0, 49] from the centre
        Assert.Equal(1, atContact.RadialHits);
        Assert.True(atContact.LastAreaHit!.Amount < atCentre.LastAreaHit!.Amount,
            $"blast remained at the contact position: {atContact.LastAreaHit!.Amount}");
    }

    /// <summary>
    /// TODO 361: OV Cact record 330 (type 5, key 6, action 0x14 = 20 burst lob: 0x1d1cd0, w0c=50,
    /// w0e=204, w12=13, w16=2867, model 17). Verifies production reach and action-0x14 apex burst
    /// into four class-4 children (gStepBurstProjectileMotion.c:155-177).
    /// </summary>
    [MissionFact("CW/OV.MIS")]
    public void EnemyLob_OvRecord330SpawnsAction14BurstShot()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/OV.MIS")!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var actor = scene.Entities!.Units.OfType<CactClassFiveEntity>().Single(c => c.RecordId == 330);
        var slot = actor.ArmyHandler!.Slot;
        Assert.Equal(6, slot.Definition!.Key);
        Assert.Equal(0x14, slot.Definition.Type);
        Assert.Equal(0xE2, slot.Definition.W1B);
        var ovFactory = SpawnTableFactory.FromMission(File.ReadAllBytes(RetailMissions.Find("CW/OV.MIS")!));
        var m3bFactory = SpawnTableFactory.FromMission(File.ReadAllBytes(RetailMissions.Find("CW/M3B.MIS")!));
        // The currently ported loader finds these columns only in bank 0. Retail's child
        // call explicitly requests bank 1; do not fabricate a bank-1 effect for this test.
        Assert.NotNull(ovFactory.Resolve(0, 0xE2));
        Assert.NotNull(m3bFactory.Resolve(0, 0xDD));
        Assert.Null(ovFactory.Resolve(1, 0xE2));
        Assert.Null(m3bFactory.Resolve(1, 0xDD));

        var fire = scene.EnemyFire!;
        int maxAtApex = 0;
        for (int f = 0; f < 120; f++)
        {
            int px = actor.X + (int)((long)actor.DirX * 0x8000 >> 16);
            int pz = actor.Z + (int)((long)actor.DirZ * 0x8000 >> 16);
            PutWalker(scene, scene.Walker!, px, actor.Y, pz);
            scene.PlayerUnit!.Health = 400;
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            // Newly allocated children copy the parent's position before their first message 6.
            // Other key-6 shots cannot independently manufacture four copies at that point.
            int atApex = fire.LobShotViews.Where(v => v.ModelId == slot.Definition.ResolvedW20)
                .GroupBy(v => (v.X, v.Y, v.Z)).Select(g => g.Count()).DefaultIfEmpty().Max();
            maxAtApex = Math.Max(maxAtApex, atApex);
            if (maxAtApex >= 4) break;
        }
        Assert.True(maxAtApex >= 4, $"no four newborn burst children at an apex (max {maxAtApex})");
    }

    /// <summary>
    /// TODO 361 fidelity checks for retired-shooter source clearing and leash-before-blast retirement:
    /// Part 1 retires M3A turret 267 while its lob is in flight -> blast source becomes 0/null with exact
    /// QEMU-MIPS falloff 116 at dx=0x1000.
    /// Part 2 (focused adapter fixture) verifies planar distance &gt; 0x58000 from unkC8 retires via
    /// gRetireEntity in message 6 without running message-4 radial blast even on a simultaneous map hit.
    /// </summary>
    [MissionFact("CW/M3A.MIS")]
    public void EnemyLob_RetiredShooterClearsBlastSourceAndLeashExpirySkipsBlast()
    {
        // Part 1: retire shooter while its M3A key-13 lob is in flight -> blast source becomes 0/null.
        var scene = new LevelScene(RetailMissions.Find("CW/M3A.MIS")!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var turret = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(c => c.RecordId == 267);
        var slot = turret.Placement.Slot;
        var fire = scene.EnemyFire!;
        EnemyShotView? lob = null;
        for (int f = 0; f < 120 && lob is null; f++)
        {
            PutWalker(scene, scene.Walker!, turret.X + 0x6000, turret.Y, turret.Z);
            scene.PlayerUnit!.Health = 400;
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            lob = fire.LobShotViews.FirstOrDefault(v => v.ModelId == slot.Definition!.ResolvedW20);
        }
        Assert.NotNull(lob);

        LiveEntity.Retire(turret, scene.Entities);
        var shooterView = scene.ArmyAttackWorld!.Entities.FirstOrDefault(e => e.Word14 == 267 && e.Id > 0);
        if (shooterView is not null) shooterView.Id = 0;

        var bystander = new RadialListener(0x3FF2);
        for (int f = 0; f < 180 && bystander.RadialHits == 0; f++)
        {
            var current = fire.LobShotViews.FirstOrDefault(v => v.ModelId == slot.Definition!.ResolvedW20);
            if (current is not null)
            {
                bystander.Place(current.X + 0x1000, current.Y, current.Z);
                if (bystander.RuntimeId == 0) scene.Entities.Spawn(bystander);
            }
            scene.PlayerUnit!.Health = 400;
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        }
        Assert.True(bystander.RadialHits > 0, "retired-shooter lob should still detonate");
        Assert.Equal(0u, bystander.LastAreaHit!.SourceWord);
        Assert.Null(bystander.LastAreaHit.Source);
        Assert.Equal((ushort)116, bystander.LastAreaHit.Amount);

        // Part 2 (focused adapter fixture): leash expiry (> 0x58000 from unkC8) retires via gRetireEntity
        // in message 6 without firing message-4 radial blast, even when the same step hits the map floor.
        string path = RetailMissions.Find("CW/M3A.MIS")!;
        var bytes = File.ReadAllBytes(path);
        var table = AttackDefinitionLoader.LoadFromMission(bytes);
        var def13 = Assert.Single(table.Entries, d => d.Key == 13);
        var headFire = new LevelEnemyFire(bytes, scene.Map, table);
        var world = new EntityWorld();
        var player = new PlayerUnit(1, 0, -0x100000, -0x100000, 1000);
        world.Spawn(player);
        int gx = turret.X + 0x6000, gz = turret.Z;
        int ground = LevelGround.Height(scene.Map, gx, turret.Y + 0x4000, gz, out _);
        var farShooter = new EnemyEntity { Id = 777, Word14 = 267, Vec5CX = gx + 0x70000, Vec5CY = ground, Vec5CZ = gz };
        var leashBystander = new RadialListener(0x3FF4);
        leashBystander.Place(gx + 0x800, ground, gz);
        world.Spawn(leashBystander);
        world.CullActive(gx, gz);
        headFire.World.LobShotRequests.Add(new LobSpawnArgs(
            new AttackSlot { Definition = def13 }, def13,
            gx, ground + 0x200, gz, gx, ground - 0x4000, gz,
            1u, 4, 0, farShooter, null)
        { ShooterRecordId = 267, Kind = 2 });
        headFire.Tick(RetailClock.LocomotionTicks, player, new CollisionCoord(-0x100000, 0, -0x100000, 64, 64, 64), world);
        Assert.Equal(0, headFire.LobShotCount);
        Assert.Equal(0, leashBystander.RadialHits);

    }

    private sealed class RadialListener : LiveEntity
    {
        private readonly int _recordId;
        public int RadialHits;
        public AreaHit? LastAreaHit;
        private (int X, int Z) _ground;
        public RadialListener(int recordId = 0x3FF2)
        {
            _recordId = recordId;
            Health = MaxHealth = 30000;
            Flags = AlwaysActiveFlag;
            Team18 = 0x7E;
        }
        public override int RecordId => _recordId;
        public override int DispatchType => 11;
        public override (int X, int Z) GroundPosition => _ground;
        public void Place(int x, int y, int z)
        {
            _ground = (x, z);
            Coord = new CollisionCoord(x, y, z, 64, 64, 64);
        }
        public override int HandleMessage(int message, EntityWorld world, object? data)
        {
            if (message == 9)
            {
                RadialHits++;
                LastAreaHit = data as AreaHit;
            }
            return 0;
        }
    }

    /// <summary>
    /// TODO 362: PA/JOKE.MIS Sky Captain Slot0 (+0x58) carries key 8 / action 3 (0x1aa0e8: raw W12=8192->27,
    /// raw W14=122->104, W16=12288). Action 3 retains the target in gFireEntityWeapon.c:405-408 so
    /// gSpawnDirectShot.c:108 sets unkE0=1 (pursuit state 1). Verifies live speed acceleration,
    /// EaseVectorQuarter steering toward a laterally moved target, and exact gVectorAddScaled step.
    /// </summary>
    [MissionFact("PA/JOKE.MIS")]
    public void AcceleratedEnemyBolt_JokeCaptainAction3SteersAndAcceleratesInPursuitState1()
    {
        var scene = new LevelScene(RetailMissions.Find("PA/JOKE.MIS")!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var sky = scene.SkyCaptain!;
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        var slot = drone.Slot0;
        Assert.Equal(8, slot.Definition!.Key);
        Assert.Equal(3, slot.Definition.Type);
        Assert.Equal(27, unchecked((short)slot.Definition.W12));
        Assert.Equal(104, unchecked((short)slot.Definition.W14));

        var captured = new List<DirectSpawnArgs>();
        var realSpawn = sky.AttackEnv.OnSpawnDirectShot!;
        sky.AttackEnv.OnSpawnDirectShot = args =>
        {
            captured.Add(args);
            return realSpawn(args);
        };

        var walker = scene.Walker!;
        walker.AxisX = walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
        void ParkAhead(int lateralOffset)
        {
            var f = drone.Body.BasisRows[2];
            walker.X = drone.Body.Pos[0] + (int)((long)f[0] * 0x8000 >> 16) + (int)((long)-f[2] * lateralOffset >> 16);
            walker.Y = drone.Body.Pos[1];
            walker.Z = drone.Body.Pos[2] + (int)((long)f[2] * 0x8000 >> 16) + (int)((long)f[0] * lateralOffset >> 16);
        }
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        ParkAhead(0);
        scene.AttachWalker(walker);

        var fire = scene.EnemyFire!;
        DirectSpawnArgs? req = null;
        for (int frame = 0; frame < 120 && req is null; frame++)
        {
            ParkAhead(0);
            scene.PlayerUnit!.Health = 1000;
            captured.Clear();
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            req = captured.FirstOrDefault(r => ReferenceEquals(r.Slot, slot));
        }
        Assert.NotNull(req);
        Assert.NotNull(req!.Target);
        var shot0 = Assert.Single(fire.ShotViews, v => v.ModelId == slot.Definition.ResolvedW20 && v.Age == RetailClock.LocomotionTicks);
        var prevDir = new[] { shot0.DirX, shot0.DirY, shot0.DirZ };
        var prevPos = (shot0.X, shot0.Y, shot0.Z);

        ParkAhead(0x6000);
        scene.PlayerUnit!.Health = 1000;
        int aimX = walker.X, aimY = walker.Y, aimZ = walker.Z;
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

        const int speed2 = 158; // 54 + 52 + 52 (clamped <= 27<<4 = 432)
        int dist = RetailClock.LocomotionTicks * speed2;
        var toAim = new[] { aimX - prevPos.X, aimY - prevPos.Y, aimZ - prevPos.Z };
        int remaining = MechMath.NormalizeGetLength(toAim);
        Assert.True(dist < remaining);
        var expectedDir = prevDir.ToArray();
        MechMath.EaseVectorQuarter(toAim, expectedDir);
        MechMath.Normalize(expectedDir);
        Assert.NotEqual(prevDir, expectedDir);
        int ex = prevPos.X + (int)(((long)expectedDir[0] * dist) >> 16);
        int ey = prevPos.Y + (int)(((long)expectedDir[1] * dist) >> 16);
        int ez = prevPos.Z + (int)(((long)expectedDir[2] * dist) >> 16);

        var shot1 = Assert.Single(fire.ShotViews, v => v.ModelId == slot.Definition.ResolvedW20 && v.Age == 2 * RetailClock.LocomotionTicks);
        Assert.Equal((expectedDir[0], expectedDir[1], expectedDir[2]), (shot1.DirX, shot1.DirY, shot1.DirZ));
        Assert.Equal((ex, ey, ez), (shot1.X, shot1.Y, shot1.Z));
    }

    /// <summary>
    /// TODO 362: exercises remaining gGuidedProjectileUpdate.c paths served by LevelEnemyFire:
    /// (a) state-2 climb for shipped CW/M4A1.MIS key 13 / action 0x13 (0x1d73e0, W12=8, W14=174),
    /// (b) state-1 pursuit speed-halving decay at unkDA = 0x5DC (1500 ticks) on shipped key 11 / action 3
    /// (0x1d396c, W12=5, W14=174) lowering both Speed and SpeedWord so acceleration cannot ramp back up.
    /// </summary>
    [MissionFact("CW/M4A1.MIS")]
    public void AcceleratedEnemyBolt_M4a1PursuitClampDecayAndAction13ClimbMatchC()
    {
        string path = RetailMissions.Find("CW/M4A1.MIS")!;
        var scene = new LevelScene(path);
        var bytes = File.ReadAllBytes(path);
        var table = AttackDefinitionLoader.LoadFromMission(bytes);
        var def13 = Assert.Single(table.Entries, d => d.Key == 13);
        Assert.Equal(0x13, def13.Type);
        Assert.Equal(8, unchecked((short)def13.W12));
        Assert.Equal(174, unchecked((short)def13.W14));

        var fire = new LevelEnemyFire(bytes, scene.Map, table);
        var world = new EntityWorld();
        var player = new PlayerUnit(1, 0, -0x100000, -0x100000, 1000);
        world.Spawn(player);
        var target = new EnemyEntity { Id = 42, Mode16 = 1, Vec5CX = 0x100000, Vec5CY = 0x8000, Vec5CZ = 0 };
        var slot = new AttackSlot { Definition = def13 };
        fire.World.DirectShots.Add(new DirectSpawnArgs(
            slot, def13, 0, 0x1000, 0, 0x10000, 0, 0, 1u, 0x13, 1, 1, 0, 0, target)
        { ShooterRecordId = 399, Kind = 3 });
        var farPlayer = new CollisionCoord(-0x100000, 0, -0x100000, 64, 64, 64);

        // Step 1 (delta=8): speed = 16 + 87 = 103, DirY = 0x6000 normalized.
        fire.Tick(8, player, farPlayer, world);
        var climbExpectedDir = new[] { 0x10000, 0x6000, 0 };
        MechMath.Normalize(climbExpectedDir);
        var s1 = Assert.Single(fire.ShotViews);
        Assert.Equal((climbExpectedDir[0], climbExpectedDir[1], climbExpectedDir[2]), (s1.DirX, s1.DirY, s1.DirZ));
        Assert.Equal((int)(((long)climbExpectedDir[0] * (8 * 103)) >> 16), s1.X);
        Assert.Equal(0x1000 + (int)(((long)climbExpectedDir[1] * (8 * 103)) >> 16), s1.Y);

        // Step 2 (delta=8): speed clamps to 8<<4 = 128.
        fire.Tick(8, player, farPlayer, world);
        var s2 = Assert.Single(fire.ShotViews);
        var climbDir2 = new[] { climbExpectedDir[0], (climbExpectedDir[1] * 3 + 0x18000) / 4, climbExpectedDir[2] };
        MechMath.Normalize(climbDir2);
        Assert.Equal((climbDir2[0], climbDir2[1], climbDir2[2]), (s2.DirX, s2.DirY, s2.DirZ));
        Assert.Equal(s1.X + (int)(((long)climbDir2[0] * (8 * 128)) >> 16), s2.X);

        // State-1 pursuit decay at tick 1500 on shipped key 11 / action 3.
        fire.ClearShots();
        var def11 = Assert.Single(table.Entries, d => d.Key == 11);
        Assert.Equal(3, def11.Type);
        Assert.Equal(5, unchecked((short)def11.W12));
        Assert.Equal(174, unchecked((short)def11.W14));
        var orbitTarget = new EnemyEntity { Id = 99, Mode16 = 1, Vec5CX = 0x18000, Vec5CY = 0x1000, Vec5CZ = 0 };
        fire.World.DirectShots.Add(new DirectSpawnArgs(
            new AttackSlot { Definition = def11 }, def11, 0, 0x1000, 0, 0x10000, 0, 0, 1u, 3, 1, 1, 0, 0, orbitTarget)
        { ShooterRecordId = 162, Kind = 6 });

        for (int f = 0; f < 187; f++)
        {
            var cur = fire.ShotViews.FirstOrDefault();
            if (cur is not null) orbitTarget.Vec5CX = cur.X + (f % 2 == 0 ? 0x6000 : -0x6000);
            fire.Tick(8, player, farPlayer, world);
        }
        var beforeDecay = Assert.Single(fire.ShotViews);
        Assert.Equal(1496, beforeDecay.Age);
        orbitTarget.Vec5CX = beforeDecay.X + 0x6000;
        orbitTarget.Vec5CY = beforeDecay.Y;
        orbitTarget.Vec5CZ = beforeDecay.Z;
        fire.Tick(8, player, farPlayer, world);
        var onDecay = Assert.Single(fire.ShotViews);
        orbitTarget.Vec5CX = onDecay.X + 0x6000;
        orbitTarget.Vec5CY = onDecay.Y;
        orbitTarget.Vec5CZ = onDecay.Z;
        fire.Tick(8, player, farPlayer, world);
        var afterDecay = Assert.Single(fire.ShotViews);
        long dxAfter = afterDecay.X - onDecay.X, dyAfter = afterDecay.Y - onDecay.Y, dzAfter = afterDecay.Z - onDecay.Z;
        double stepLen = Math.Sqrt(dxAfter * dxAfter + dyAfter * dyAfter + dzAfter * dzAfter);
        Assert.InRange(stepLen, 310, 330); // 8 * 40 = 320 (would be 640 if SpeedWord weren't lowered)
    }

    /// <summary>
    /// TODO 362 direct-shot message-4 radial blast (gHandleDirectShotProjectile.c:163-174, asm
    /// 0x80036824-0x8003690C): CW/M2C.MIS Cact type-8 turret record 217 fires key 12 / action 2
    /// (0x1ca514: raw W0C=85, W0E=409 -> unkD0=(409&lt;&lt;4)&gt;&gt;8=25 -> blast radius 25&lt;&lt;8=6400,
    /// W12=6144->20, W14=122->104 accelerating, slot flags 0x26 so unkE4&amp;1==0). Verifies live
    /// acceleration (speed 40->92->144) and exact independent QEMU-MIPS func_800410BC radial falloff
    /// on impact: 57 at dx=0x800 (2048) and 30 at dx=0x1000 (4096), attributed to turret 217.
    /// </summary>
    [MissionFact("CW/M2C.MIS")]
    public void AcceleratedEnemyBolt_M2cTurret217Key12BlastsOnImpactWithRetailFalloff()
    {
        var path = RetailMissions.Find("CW/M2C.MIS")!;
        var bytes = File.ReadAllBytes(path);
        Assert.Equal((byte)12, bytes[0x1ca514]);
        Assert.Equal((byte)2, bytes[0x1ca515]);
        Assert.Equal(85, BitConverter.ToUInt16(bytes, 0x1ca514 + 0x0C));
        Assert.Equal(409, BitConverter.ToInt16(bytes, 0x1ca514 + 0x0E));
        Assert.Equal(6144, BitConverter.ToInt16(bytes, 0x1ca514 + 0x12));
        Assert.Equal(122, BitConverter.ToInt16(bytes, 0x1ca514 + 0x14));

        var scene = new LevelScene(path) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var turret = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(e => e.RecordId == 217);
        var slot = turret.Placement.Slot;
        Assert.Equal(12, slot.Definition!.Key);
        Assert.Equal(2, slot.Definition.Type);
        Assert.Equal(20, unchecked((short)slot.Definition.W12));
        Assert.Equal(104, unchecked((short)slot.Definition.W14));

        var fire = scene.EnemyFire!;
        var army = scene.ArmyAttackWorld!;
        var requests = new List<DirectSpawnArgs>();
        var realSpawn = army.OnSpawnDirectShot!;
        army.OnSpawnDirectShot = args => { requests.Add(args); return realSpawn(args); };

        DirectSpawnArgs? fired = null;
        EnemyShotView? after0 = null;
        (int Dx, int Dz)[] offsets = { (0, 0x3000), (0, -0x3000), (0x3000, 0), (-0x3000, 0), (0, 0x6000), (0, -0x6000) };
        for (int f = 0; f < 360 && fired is null; f++)
        {
            var (ox, oz) = offsets[(f / 60) % offsets.Length];
            PutWalker(scene, scene.Walker!, turret.X + ox, turret.Y, turret.Z + oz);
            scene.PlayerUnit!.Health = 1000;
            int before = requests.Count;
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            var req = requests.Skip(before).FirstOrDefault(r => ReferenceEquals(r.Slot, slot));
            if (req is null) continue;
            var view = fire.ShotViews.Zip(fire.Shots).FirstOrDefault(p =>
                p.Second.MuzzleX == req.MuzzleX && p.Second.MuzzleY == req.MuzzleY && p.Second.MuzzleZ == req.MuzzleZ
                && p.First.ModelId == req.Def.ResolvedW20);
            if (view.First is null) continue;
            fired = req;
            after0 = view.First;
        }
        Assert.NotNull(fired);
        Assert.NotNull(after0);
        // Frame 0 step: speed0 = (20<<1) + (104*8)/16 = 40 + 52 = 92; dist0 = 8 * 92 = 736.
        Assert.Equal(fired!.MuzzleX + (int)(((long)fired.AimX * (8 * 92)) >> 16), after0!.X);
        Assert.Equal(fired.MuzzleY + (int)(((long)fired.AimY * (8 * 92)) >> 16), after0.Y);
        Assert.Equal(fired.MuzzleZ + (int)(((long)fired.AimZ * (8 * 92)) >> 16), after0.Z);

        // Frame 1 step: speed1 = 92 + 52 = 144; dist1 = 8 * 144 = 1152. Place receiver at exact
        // predicted frame-1 position to trigger contact impact & message-4 radial blast, and two
        // RadialListeners at dx=0x800 (2048) and dx=0x1000 (4096) from that exact impact centre.
        int ix = after0.X + (int)(((long)after0.DirX * (8 * 144)) >> 16);
        int iy = after0.Y + (int)(((long)after0.DirY * (8 * 144)) >> 16);
        int iz = after0.Z + (int)(((long)after0.DirZ * (8 * 144)) >> 16);
        var receiver = new Receiver();
        receiver.Place(ix, iy, iz, 0x200);
        var bystanderNear = new RadialListener(0x3FF5);
        var bystanderFar = new RadialListener(0x3FF6);
        bystanderNear.Place(ix + 0x800, iy, iz);
        bystanderFar.Place(ix + 0x1000, iy, iz);
        scene.Entities.Spawn(receiver);
        scene.Entities.Spawn(bystanderNear);
        scene.Entities.Spawn(bystanderFar);

        PutWalker(scene, scene.Walker!, turret.X + 0x10000, turret.Y, turret.Z + 0x10000);
        scene.PlayerUnit!.Health = 1000;
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

        Assert.Single(receiver.Hits, h => h.Record == 217 && h.Shot.Position == (ix, iy, iz));
        Assert.Equal(0, bystanderNear.RadialHits);
        Assert.Equal(0, bystanderFar.RadialHits);
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        Assert.Equal(1, bystanderNear.RadialHits);
        Assert.Equal(1, bystanderFar.RadialHits);
        Assert.Equal(217u, bystanderNear.LastAreaHit!.SourceWord);
        Assert.Same(turret, bystanderNear.LastAreaHit.Source);
        Assert.Equal((ushort)57, bystanderNear.LastAreaHit.Amount); // QEMU-MIPS func_800410BC(85, 6400, d=2048)
        Assert.Equal((ushort)30, bystanderFar.LastAreaHit!.Amount);  // QEMU-MIPS func_800410BC(85, 6400, d=4096)
    }

    /// <summary>
    /// TODO 362 movement tail: when gTraceMapRay returns 0 and shot.Y &lt; gGetGroundHeight(cur, 0, 0, 0),
    /// gGuidedProjectileUpdate.c:540-550 sets unk1C = -1 and pulls position halfway back toward the
    /// pre-step position: (cur + prev) &gt;&gt; 1 per axis. Drives real CW/M2C.MIS Cact turret record 213
    /// (key 2 / action 2, W12=13, W14=34) into real terrain at fixed ground elevation -16384 (-0x4000),
    /// asserting fixed QEMU-MIPS func_8001ACA4 pre-step and midpoint coordinates without calling port
    /// motion/ground helpers to compute expectations.
    /// </summary>
    [MissionFact("CW/M2C.MIS")]
    public void AcceleratedEnemyBolt_BelowGroundClipAveragesWithPrevPositionAndRetires()
    {
        var scene = new LevelScene(RetailMissions.Find("CW/M2C.MIS")!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var turret213 = scene.Entities!.Units.OfType<CactLinkedPropEntity>().Single(t => t.RecordId == 213);
        var turret223 = scene.Entities.Units.OfType<CactLinkedPropEntity>().Single(t => t.RecordId == 223);
        var slot = turret223.Placement.Slot;
        Assert.Equal(2, slot.Definition!.Key);
        Assert.Equal(2, slot.Definition.Type);

        var fire = scene.EnemyFire!;
        var requests = new List<DirectSpawnArgs>();
        var army = scene.ArmyAttackWorld!;
        var realSpawn = army.OnSpawnDirectShot!;
        army.OnSpawnDirectShot = args => { requests.Add(args); return realSpawn(args); };

        // Frame 0: turret 223 fires key-2 accelerating bolt from fixed muzzle (866752, -7568, 549632)
        // along aim (-64681, -8937, -5057) toward the walker parked near turret 213.
        PutWalker(scene, scene.Walker!, turret213.X + 0x2000, turret213.Y, turret213.Z);
        scene.PlayerUnit!.Health = 400;
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        var req = Assert.Single(requests, r => ReferenceEquals(r.Slot, slot));
        Assert.Equal((866752, -7568, 549632), (req.MuzzleX, req.MuzzleY, req.MuzzleZ));
        Assert.Equal((-64681, -8937, -5057), (req.AimX, req.AimY, req.AimZ));
        var launchHome = (X: req.MuzzleX, Y: req.MuzzleY, Z: req.MuzzleZ);
        int modelId = req.Def.ResolvedW20;

        // Advance 42 further frames with the walker well clear of the bolt to reach exact QEMU-MIPS
        // func_8001ACA4 step-42 position (803093, -16368, 544631), 16 units above ground -16384.
        for (int step = 1; step <= 42; step++)
        {
            PutWalker(scene, scene.Walker!, 866752, -7568, 549632 + 0x10000);
            scene.PlayerUnit!.Health = 400;
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        }
        var preClip = Assert.Single(fire.ShotViews.Zip(fire.Shots),
            p => p.Second.MuzzleX == launchHome.X && p.Second.MuzzleY == launchHome.Y
                && p.Second.MuzzleZ == launchHome.Z && p.First.ModelId == modelId).First;
        Assert.Equal((803093, -16368, 544631), (preClip.X, preClip.Y, preClip.Z));

        // Step 43 (QEMU-MIPS func_8001ACA4 unclipped = (801450, -16595, 544502) < ground -16384):
        // gGuidedProjectileUpdate.c:540-550 averages ((unclipped + prev) >> 1) = (802271, -16482, 544566).
        // Receiver radius 0x180 (384) covers the midpoint but NOT unclipped (dx = 821 > 384).
        var receiver = new Receiver();
        receiver.Place(802271, -16482, 544566, 0x180);
        scene.Entities.Spawn(receiver);
        PutWalker(scene, scene.Walker!, 802271, -16482, 544566 + 0x10000);
        scene.PlayerUnit!.Health = 400;
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

        // Deferred message 4 retires the map-clipped shot before the pair sweep.
        Assert.DoesNotContain(receiver.Hits, h => h.Record == 223);
        Assert.DoesNotContain(fire.Shots, s => s.MuzzleX == launchHome.X && s.MuzzleY == launchHome.Y && s.MuzzleZ == launchHome.Z);
    }

    /// <summary>
    /// TODO 362 movement tail: gGuidedProjectileUpdate.c:536-539 traces gTraceMapRay(prev, cur,
    /// sp50, 0, 0) on every direct-shot step; on a wall hit it sets unk1C = -1 and snaps position
    /// to sp50 before message 4 retires the shot; the pair sweep cannot deliver its contact. Drives real
    /// PA/JOKE.MIS Sky Captain Slot0 (key 8 / action 3) into a real map wall, asserting fixed
    /// pre-step, QEMU-MIPS unclipped-vs-snapped separation, and fixed wall-snap coordinate
    /// (1382100, 14571, 1015808) without calling port motion/ray helpers to compute expectations.
    /// </summary>
    [MissionFact("PA/JOKE.MIS")]
    public void AcceleratedEnemyBolt_MapRayCollisionSnapsToHitPointAndRetires()
    {
        var scene = new LevelScene(RetailMissions.Find("PA/JOKE.MIS")!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var sky = scene.SkyCaptain!;
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        var slot = drone.Slot0;
        Assert.Equal(8, slot.Definition!.Key);
        Assert.Equal(3, slot.Definition.Type);

        var captured = new List<DirectSpawnArgs>();
        var realSpawn = sky.AttackEnv.OnSpawnDirectShot!;
        sky.AttackEnv.OnSpawnDirectShot = args => { captured.Add(args); return realSpawn(args); };

        var walker = scene.Walker!;
        walker.AxisX = walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
        void ParkAhead()
        {
            var f = drone.Body.BasisRows[2];
            walker.X = drone.Body.Pos[0] + (int)((long)f[0] * 0x8000 >> 16);
            walker.Y = drone.Body.Pos[1];
            walker.Z = drone.Body.Pos[2] + (int)((long)f[2] * 0x8000 >> 16);
        }
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        ParkAhead();
        scene.AttachWalker(walker);

        var fire = scene.EnemyFire!;
        DirectSpawnArgs? req = null;
        for (int f = 0; f < 120 && req is null; f++)
        {
            ParkAhead();
            scene.PlayerUnit!.Health = 1000;
            captured.Clear();
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            req = captured.FirstOrDefault(r => ReferenceEquals(r.Slot, slot));
        }
        Assert.NotNull(req);
        Assert.Equal((1401360, 22832, 1003360), (req!.MuzzleX, req.MuzzleY, req.MuzzleZ));
        var launchHome = (X: req.MuzzleX, Y: req.MuzzleY, Z: req.MuzzleZ);
        int modelId = slot.Definition.ResolvedW20;

        // Steps 0..1: steer slightly down toward the wall edge, then drop pursuit via DamageTimer324 = 200
        // (gGuidedProjectileUpdate.c:481-486). Steps 2..7 fly straight toward the map wall.
        for (int step = 0; step < 8; step++)
        {
            var cur = Assert.Single(fire.ShotViews.Zip(fire.Shots),
                p => p.Second.MuzzleX == launchHome.X && p.Second.MuzzleY == launchHome.Y
                    && p.Second.MuzzleZ == launchHome.Z && p.First.ModelId == modelId).First;
            scene.PlayerUnit!.Health = 1000;
            if (step <= 1)
            {
                walker.X = cur.X + (int)((long)cur.DirX * 0x4000 >> 16);
                walker.Y = 0;
                walker.Z = cur.Z + (int)((long)cur.DirZ * 0x4000 >> 16);
                if (step == 1) scene.PlayerUnit.DamageTimer324 = 200;
            }
            else
            {
                scene.PlayerUnit.DamageTimer324 = 200;
                walker.X = cur.X + 0x10000;
                walker.Y = cur.Y;
                walker.Z = cur.Z + 0x10000;
            }
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        }

        var preWall = Assert.Single(fire.ShotViews.Zip(fire.Shots),
            p => p.Second.MuzzleX == launchHome.X && p.Second.MuzzleY == launchHome.Y
                && p.Second.MuzzleZ == launchHome.Z && p.First.ModelId == modelId).First;
        Assert.Equal((1384359, 15612, 1014348), (preWall.X, preWall.Y, preWall.Z));
        Assert.Equal((-51296, -23640, 33179), (preWall.DirX, preWall.DirY, preWall.DirZ));

        // Step 8: QEMU-MIPS func_8001ACA4 unclipped step is (1381653, 14365, 1016097); wall ray
        // snaps to fixed shipped-map hit point (1382100, 14571, 1015808). Receiver radius 0x100 (256)
        // covers the snapped hit point but NOT the unclipped position (dx = 447 > 256).
        var receiver = new Receiver();
        receiver.Place(1382100, 14571, 1015808, 0x100);
        scene.Entities!.Spawn(receiver);
        scene.PlayerUnit!.Health = 1000;
        scene.PlayerUnit.DamageTimer324 = 200;
        walker.X = preWall.X + 0x10000;
        walker.Y = preWall.Y;
        walker.Z = preWall.Z + 0x10000;
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

        Assert.DoesNotContain(receiver.Hits, h => h.Shot.Position == (1382100, 14571, 1015808));
        Assert.DoesNotContain(fire.Shots, s => s.MuzzleX == launchHome.X && s.MuzzleY == launchHome.Y && s.MuzzleZ == launchHome.Z);
    }

    private sealed class Decoy : LiveEntity
    {
        private readonly (int X, int Z) _ground;
        public Decoy(int x, int y, int z)
        {
            _ground = (x, z);
            Health = MaxHealth = 30000;
            Flags = AlwaysActiveFlag;
            Team18 = 0x7F;
            Coord = new CollisionCoord(x, y, z, 0x400, 0x400, 0x400);
        }
        public override int RecordId => 0x3FF1;
        public override int DispatchType => 5;
        public override (int X, int Z) GroundPosition => _ground;
        public override int HandleMessage(int message, EntityWorld world, object? data) => 0;
    }
}
