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
        int perTick = definition.W14 != 0 ? definition.W12 << 1 : definition.W12 << 4;   // the port's flight
        foreach (var (view, launch) in flying)
        {
            var basis = ShotMotion.FlightBasis(new[] { view.DirX, view.DirY, view.DirZ });
            if (Centre(model, basis, hit.Shot.Position) != Words(hit.Shot.QueryCoord)
                || Octagonal(view.X - hit.Shot.Position.X, view.Y - hit.Shot.Position.Y, view.Z - hit.Shot.Position.Z)
                    > perTick * RetailClock.LocomotionTicks * 5 / 4)
                continue;
            double flown = Math.Sqrt(Math.Pow((double)view.X - launch.MuzzleX, 2)
                + Math.Pow((double)view.Y - launch.MuzzleY, 2) + Math.Pow((double)view.Z - launch.MuzzleZ, 2));
            return (1 + (int)Math.Round(flown / (perTick * RetailClock.LocomotionTicks)), true);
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

    private static (LevelScene Scene, Receiver Receiver, Shot Shot) Fire(byte id)
    {
        var scene = new LevelScene(RetailMissions.Find("PA/CONFT.MIS")!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var walker = scene.Walker!;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        (walker.X, walker.Y, walker.Z, walker.Angle) = (outpost.X, outpost.Y, outpost.Z - 0xE000, 0x400);
        (walker.AxisX, walker.AxisY, walker.AxisZ) = (0x10000, 0, 0);
        scene.AdvanceWalker(1, 0, AnalogPad.Digital);
        scene.Weapons!.LockedTarget = () => null;
        scene.Weapons.Equip(new byte[] { id, 1, 0 });
        for (int i = 0; i < 6 && scene.Weapons.Shots.Count == 0; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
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
            Assert.Equal(expected, receiver.Hits.Any(h => h.Shot.RecordId == (scene.Actor.Id | 0x8000)));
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
    /// TODO 363: action 9 (weapon 0x24, gSpawnJitterProjectile -> kind-15 handler func_80037708)
    /// is also a kind-15 entity whose +0x2C matrix is built once from its launch vector
    /// (gInitKind15Projectile.c:146-155) and retained while arcing (gStepProjectileMotion.c:215-217).
    /// </summary>
    [ConftFact]
    public void JitterLob_Action9RetainsLaunchBasisInDrawAndQueryWhileArcing()
    {
        var (scene, receiver, shot) = Fire(0x24);
        Assert.Equal(9, shot.Definition.Action);
        int[] launchBasis = ShotMotion.FlightBasis(shot.Direction);
        int[] launchDir = shot.Direction.ToArray();

        for (int i = 0; i < 6; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Contains(shot, scene.Weapons!.Shots);
        Assert.NotEqual(launchDir, shot.Direction);
        Assert.Null(scene.Weapons.ShotBasis(shot));
        Assert.Equal(launchBasis, scene.ShotDrawBasis(shot));
        Assert.NotEqual(ShotMotion.FlightBasis(shot.Direction), scene.ShotDrawBasis(shot));

        var (hit, _, _) = Meet(scene, receiver, shot);
        var expectedCoord = CollisionCoord.FromModel(hit.Shot.Position.X, hit.Shot.Position.Y, hit.Shot.Position.Z,
            shot.Model, basis: launchBasis);
        Assert.Equal(Words(expectedCoord), Words(hit.Shot.QueryCoord));
        Assert.NotNull(hit.Shot.QueryCoord.PartPose);
        Assert.Equal(launchBasis, hit.Shot.QueryCoord.PartPose!.Value.Matrix.W);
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
            Assert.Equal(expected, receiver.Hits.Any(h => h.Shot.RecordId == (scene.Actor.Id | 0x8000)));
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

        var fire = scene.EnemyFire!;
        int maxModel17 = 0;
        for (int f = 0; f < 120; f++)
        {
            int px = actor.X + (int)((long)actor.DirX * 0x8000 >> 16);
            int pz = actor.Z + (int)((long)actor.DirZ * 0x8000 >> 16);
            PutWalker(scene, scene.Walker!, px, actor.Y, pz);
            scene.PlayerUnit!.Health = 400;
            scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
            int count = fire.LobShotViews.Count(v => v.ModelId == slot.Definition.ResolvedW20);
            if (count > maxModel17) maxModel17 = count;
            if (maxModel17 >= 5) break; // parent + 4 burst children
        }
        Assert.True(maxModel17 >= 5, $"OV action-0x14 lob should burst into 4 children (max simultaneous {maxModel17})");
    }

    /// <summary>
    /// TODO 361 fidelity (focused adapter checks for retired-shooter source clearing, leash-before-blast
    /// retirement, and next-frame action-0x14 burst child timing per gAllocAndLinkEntity + gRunSessionFrame):
    /// Part 1 retires M3A turret 267 while its lob is in flight -> blast source becomes 0/null with exact
    /// QEMU-MIPS falloff 116 at dx=0x1000.
    /// Part 2 (focused adapter fixture) verifies planar distance &gt; 0x58000 from unkC8 retires via
    /// gRetireEntity in message 6 without running message-4 radial blast even on a simultaneous map hit.
    /// Part 3 (focused adapter fixture) verifies action-0x14 apex crossing + map hit on a beyond-leash
    /// parent defers burst children to the next frame rather than detonating 4x before the parent leash.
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

        // Part 3 (focused adapter fixture): action-0x14 simultaneous apex crossing + map hit beyond
        // 0x58000 defers the 4 burst children onto the next frame (gAllocAndLinkEntity -> D_8009FA40)
        // instead of calling DetonateLob 4x before parent leash retirement; on frame 1 the children
        // also check their own 0x58000 leash and retire without blasting.
        headFire.World.LobShotRequests.Add(new LobSpawnArgs(
            new AttackSlot { Definition = def13 }, def13,
            gx, ground + 0x100, gz, gx + 0x100, ground - 0x100, gz,
            1u, 20, 0, farShooter, null)
        { ShooterRecordId = 267, Kind = 2 });
        headFire.Tick(RetailClock.LocomotionTicks, player, new CollisionCoord(-0x100000, 0, -0x100000, 64, 64, 64), world);
        Assert.Equal(0, leashBystander.RadialHits);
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
