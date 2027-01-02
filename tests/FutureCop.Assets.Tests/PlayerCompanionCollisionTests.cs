using System.Reflection;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The player's type-0x12 companion: the words func_80057914 spawns it with, its handler func_80059ABC,
/// its place in D_800A8F90 and its model instance. The numbers come from interpreting the retail machine
/// code of SLUS_007.39, the pose table with the CONFT models. The contact of two whole mechs is in
/// <see cref="RivalContactCrimeWarReachabilityTests"/>.
/// </summary>
public sealed class PlayerCompanionCollisionTests
{
    private sealed class Partner : LiveEntity
    {
        private readonly uint _handler;
        public Partner(uint handler = 0x8002D664) => _handler = handler;
        public override uint HandlerAddress => _handler;
        public override int RecordId => 0x222;
        public override int DispatchType => 5;
        public override (int X, int Z) GroundPosition => (0, 0);
        public override int HandleMessage(int message, EntityWorld world, object? data) => 1;
    }

    private static (PlayerUnit Player, PlayerCompanionEntity Companion) Pair(EntityWorld world, PlayerUnitHooks? hooks = null)
    {
        var player = new PlayerUnit(12, 0, 0, 0, 1000, hooks);
        player.InitializeRecordFlags(0x80000);
        world.AssignRuntimeId(player);
        return (player, player.SpawnCompanion(world));
    }

    /// <summary>func_80057914 -> func_8005920C -> func_8002A5F4 with gInitPlayerUnit.c:206-208.</summary>
    [Theory]
    [InlineData(0x40800308u, 0x00A20318u)]
    [InlineData(0x40880308u, 0x00AA0318u)]
    [InlineData(0x40C00308u, 0x00A20318u)]   // gInitEntityBase.c:135 drops 0x400000
    [InlineData(0x40800388u, 0x01A20398u)]   // :136-138, the ignore-hits bit
    public void SpawnCopiesThePlayersWords(uint playerFlags, uint companionFlags)
    {
        var world = new EntityWorld();
        var player = new PlayerUnit(12, 0, 0, 0, 321)
        {
            Group17 = 7, Team18 = 2, Flags19 = 5, SlotIndex = 9, Uv92 = 3, Uv93 = 4, Word1A = 6, Flags = playerFlags,
        };
        world.AssignRuntimeId(player);

        var companion = player.SpawnCompanion(world);

        Assert.Equal(companionFlags, companion.Flags);
        Assert.Equal(player.RuntimeId + 1, companion.RuntimeId);
        Assert.Equal((12, 0x12), (companion.RecordId, companion.DispatchType));
        Assert.Equal((7, 2, 0, 0), (companion.Group17, companion.Team18, companion.Flags19, companion.SlotIndex));
        Assert.Equal((6, 321, 321), (companion.Word1A, companion.Health, companion.MaxHealth));
        Assert.Equal((3, 4), (companion.Uv92, companion.Uv93));
        Assert.Equal(0x80059ABCu, companion.HandlerAddress);
        Assert.Same(player, companion.Owner);
        Assert.Same(companion, player.ChildDC);

        Assert.Same(companion, player.SpawnCompanion(world));                     // one per player
        Assert.Equal(companion.RuntimeId, world.IdCounter);
    }

    /// <summary>
    /// Either side alone refuses its own pair (gHandlePlayerEntityMsg.c:88-93, gHandleCompanionMessage.c:81-82),
    /// in both list orders; a rival's player and companion are let through by both.
    /// </summary>
    [Fact]
    public void OwnPairIsRefusedByEachSideAndARivalByNeither()
    {
        var world = new EntityWorld();
        var (player, companion) = Pair(world);
        var (rival, rivalCompanion) = Pair(world);
        Assert.Equal(0, player.HandleMessage(10, world, companion));
        Assert.Equal(0, companion.HandleMessage(10, world, player));
        foreach (LiveEntity other in new LiveEntity[] { rival, rivalCompanion, new Partner() })
        {
            Assert.Equal(1, player.HandleMessage(10, world, other));
            Assert.Equal(1, companion.HandleMessage(10, world, other));
        }

        List<(LiveEntity, LiveEntity)> Sweep(LiveEntity a, LiveEntity b)
        {
            var tested = new List<(LiveEntity, LiveEntity)>();
            CollisionGridPairs.ProcessCellCollisionPairs(new CollisionGridNode(a, new CollisionGridNode(b, null)), world,
                (_, x, y, _) => tested.Add((x, y)));
            return tested;
        }

        foreach (var silent in new LiveEntity[] { player, companion })
        {
            uint flags = silent.Flags;
            silent.Flags &= ~LiveEntity.PairGateFlag;                             // the other side is asked alone
            Assert.Empty(Sweep(player, companion));
            Assert.Empty(Sweep(companion, player));
            silent.Flags = flags;
        }
        Assert.Single(Sweep(companion, rivalCompanion));
        Assert.Single(Sweep(rival, companion));
    }

    /// <summary>
    /// Message 11 through func_80059ABC on the retail rows of func_800584BC: the player takes the partner's
    /// words exactly as from its own message 11 and gApplyPlayerHealthDamage.c:102 mirrors the new health
    /// to the companion at +0xDC.
    /// </summary>
    [Fact]
    public void Message11HurtsThePlayerWithThePartnersWords()
    {
        int rows = 0, applied = 0;
        foreach (var row in PairMessageRetailVectors.Rows(PairMessageRetailVectors.Player))
        {
            var w = row[0].Select(long.Parse).ToArray();
            var world = new EntityWorld();
            var (player, companion) = Pair(world);
            player.Flags19 = (byte)w[3];
            var partner = new Partner((uint)w[0]) { Word1A = (short)w[1], Flags = (uint)w[2], RuntimeId = (int)w[4] };

            Assert.Equal(long.Parse(row[1][0]), companion.HandleMessage(11, world, partner));

            string at = $"row {rows}: {string.Join(' ', row[0])}";
            bool hit = row[1][1] == "1";
            Assert.True(1000 - long.Parse(row[1][2]) == player.Health, $"health {player.Health}; {at}");
            Assert.True(long.Parse(row[1][4]) == player.Flags19, $"flags19 {player.Flags19}; {at}");
            Assert.Equal((player.Health, 0), (companion.Health, companion.Flags19));
            // gApplyPlayerHitDamage.c:89-90 marks both.
            Assert.Equal(hit, (player.Flags & LiveEntity.DamagedFlag) != 0);
            Assert.Equal(hit, (companion.Flags & LiveEntity.DamagedFlag) != 0);
            player.Health = 0;
            companion.HandleMessage(11, world, partner);
            Assert.True(long.Parse(row[1][3]) == player.SourceUnitWord, $"source {player.SourceUnitWord}; {at}");
            if (hit) Assert.Equal(player.Health, companion.Health);
            applied += hit ? 1 : 0;
            rows++;
        }
        Assert.True(rows >= 45 && applied > 10 && applied < rows, $"{rows} rows, {applied} applied");
    }

    /// <summary>Message 14 reaches the player with its record, the kind-0x10 effect included, and mirrors health to the companion.</summary>
    [Fact]
    public void Message14HurtsThePlayer()
    {
        var world = new EntityWorld();
        var effects = new List<(PlayerUnit, int)>();
        var (player, companion) = Pair(world, new PlayerUnitHooks { SpawnTypeAtOwner = (unit, column) => effects.Add((unit, column)) });
        player.Flags19 = 5;

        Assert.Equal(0, companion.HandleMessage(14, world, new DirectHit(77, 25, 5, null)));
        Assert.Equal((975, 975, 37, 0), (player.Health, companion.Health, player.Flags19, player.HitFlash31A));
        Assert.Empty(effects);

        player.Flags19 = 5;
        Assert.Equal(0, companion.HandleMessage(14, world, new DirectHit(77, 25, 0x10, null)));
        Assert.Equal((950, 950, 133, 600), (player.Health, companion.Health, player.Flags19, player.HitFlash31A));
        Assert.Equal(new[] { (player, 0xCD) }, effects);
    }

    /// <summary>The remaining arms of func_80059ABC. Message 4 retires only while gGameSession->unk5C is not 1.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void OtherMessagesAnswerAsRetail(bool sessionActive, int retired)
    {
        var world = new EntityWorld();
        var (player, companion) = Pair(world, new PlayerUnitHooks { Sharing = () => new CoOpSharing(1, sessionActive) });
        int Send(int message, object? data = null) => companion.HandleMessage(message, world, data);

        Assert.Equal((0xB8, 0, 0, 1), (Send(1), Send(5), Send(6, 5), Send(16)));
        Assert.Equal((0, 0), (Send(9, new AreaHit(0, null, 50)), Send(13)));
        Assert.Equal((1000, 1000), (player.Health, companion.Health));
        Assert.Equal(retired, Send(4));
        Assert.Equal(retired == 1, companion.RuntimeId == 0);
    }

    /// <summary>
    /// A death takes both player and companion out of the sweep and the respawn brings both back:
    /// gRetirePlayerUnit.c:102-107 sets 0x800000 on both +0x08 runtime ids and 0xA5 on both +0x24 flags;
    /// gUpdatePlayerEntity.c:232-233 clears -0xA6 (~0xA5, clearing bit 0 and preserving bit 1);
    /// gRespawnPlayerEntity.c:129-132 clears 0x800000 on both +0x08 runtime ids without stripping
    /// <see cref="LiveEntity.PairGateFlag"/> (0x800000) from +0x24 flags.
    /// </summary>
    [Fact]
    public void CompanionLeavesAndReentersTheSweepWithItsPlayer()
    {
        var world = new EntityWorld();
        var (player, companion) = Pair(world);
        player.Flags |= 0x2u;                                                     // bit 1 must survive ~0xA5 (-0xA6)
        int playerId = player.RuntimeId;
        int companionId = companion.RuntimeId;
        uint playerFlags = player.Flags;
        uint companionFlags = companion.Flags;
        companion.HandleMessage(11, world, new Partner { Word1A = 3 });
        Assert.Equal((997, 997), (player.Health, companion.Health));

        Assert.Equal(1, player.HandleMessage(4, world, null));
        // gRetirePlayerUnit.c:110-112 copies the player's max to both health words.
        Assert.Equal(1000, player.Health);
        Assert.Equal(1000, companion.Health);
        Assert.Equal(playerFlags | LiveEntity.DamagedFlag | LiveEntity.RetireFlags | 0xA5u, player.Flags);
        Assert.Equal(playerId | PlayerUnit.DeadIdBit, player.RuntimeId);
        Assert.Equal(companionFlags | LiveEntity.DamagedFlag | 0xA5u, companion.Flags);
        Assert.Equal(companionId | PlayerUnit.DeadIdBit, companion.RuntimeId);

        player.Tick(PlayerUnit.RespawnTicks - 1);
        Assert.Equal(playerId | PlayerUnit.DeadIdBit, player.RuntimeId);
        Assert.Equal(companionId | PlayerUnit.DeadIdBit, companion.RuntimeId);

        player.Tick(1);
        Assert.Equal(playerFlags, player.Flags);                                  // PairGateFlag + bit 1 preserved, bit 0 cleared
        Assert.NotEqual(0u, player.Flags & LiveEntity.PairGateFlag);
        Assert.Equal(0u, player.Flags & 1u);
        Assert.Equal(2u, player.Flags & 2u);
        Assert.Equal(playerId, player.RuntimeId);
        Assert.Equal(companionFlags, companion.Flags);
        Assert.Equal(companionId, companion.RuntimeId);
    }

    /// <summary>
    /// Non-session retirement (<c>gGameSession-&gt;active != 1</c>, gRetirePlayerUnit.c:132-137):
    /// sets 0x800000 on both +0x08 runtime ids, skips 0xA5 dead flags, respawn timer, sound 0x41 and
    /// kill credit, runs FirstTeamRetirement, and installs gHandleRetiredPlayer /
    /// gDispatchRetiredPlayerChildMessage so message 12 (and 4/10/11) answer 0 on both entities.
    /// </summary>
    [Fact]
    public void NonSessionRetireInstallsRetiredHandlersAndSkipsSessionRespawnAndCredit()
    {
        var world = new EntityWorld();
        int horns = 0, sounds = 0, credits = 0;
        var skyCaptain = new OpponentEntity(287);
        var player = new PlayerUnit(12, 0, 0, 0, 1000, new PlayerUnitHooks
        {
            SessionActive = () => false,
            SinglePlayerOpponent = () => skyCaptain,
            FirstTeamRetirement = _ => horns++,
            Sound = (_, _) => sounds++,
            KillCredit = (_, _, _) => credits++,
        });
        player.InitializeRecordFlags(0x80000);
        world.AssignRuntimeId(player);
        var companion = player.SpawnCompanion(world);
        var shot = world.Spawn(new ProjectileContact(287, 1005, 0, 0, 0));
        int playerId = player.RuntimeId;
        int companionId = companion.RuntimeId;

        player.HandleMessage(11, world, shot);
        Assert.Equal(-5, player.Health);
        Assert.Equal(-5, companion.Health);

        Assert.Equal(1, player.HandleMessage(4, world, null));
        Assert.Equal(1, horns);
        Assert.Equal(0, sounds);
        Assert.Equal(0, credits);
        Assert.Equal(0, player.RespawnTimer318);
        Assert.False(player.Dead);
        Assert.Equal(0u, player.Flags & PlayerUnit.DeadFlags);
        Assert.Equal(0u, companion.Flags & PlayerUnit.DeadFlags);
        Assert.Equal(playerId | PlayerUnit.DeadIdBit, player.RuntimeId);
        Assert.Equal(companionId | PlayerUnit.DeadIdBit, companion.RuntimeId);
        Assert.True(player.RetiredHandlerActive);
        Assert.True(companion.RetiredHandlerActive);

        // gHandleRetiredPlayerMsg / gDispatchRetiredPlayerChildMessage answer 0 to message 12, 10, 4, 5.
        foreach (int msg in new[] { 4, 5, 10, 12 })
        {
            Assert.Equal(0, player.HandleMessage(msg, world, 0));
            Assert.Equal(0, companion.HandleMessage(msg, world, 0));
        }
    }

    /// <summary>
    /// gRetirePlayerUnit.c:117-130 kill credit inside <c>gGameSession-&gt;active == 1</c>:
    /// solo (<c>gPlayerCount == 1</c>) credits <c>D_8009F9EC</c> (the type-37 Sky Captain drone,
    /// gInitStrategicDrone.c:243) and NEVER credits solo self-kill; 2P (<c>gPlayerCount == 2</c>)
    /// credits <c>D_8009FA58[SlotC1 ^ 1]</c> and skips when the killer tag does not match.
    /// </summary>
    [Fact]
    public void KillCreditTargetsSkyCaptainInSoloAndRivalInTwoPlayer()
    {
        // Solo: killer matches D_8009F9EC (Sky Captain record 287), NOT local player record 12.
        var soloWorld = new EntityWorld();
        var skyCaptain = new OpponentEntity(287);
        var soloCredits = new List<(PlayerUnit Victim, LiveEntity Killer, LiveEntity Credited)>();
        var soloPlayer = new PlayerUnit(12, 0, 0, 0, 100, new PlayerUnitHooks
        {
            SessionActive = () => true,
            Sharing = () => new CoOpSharing(1, true),
            SinglePlayerOpponent = () => skyCaptain,
            KillCredit = (v, k, c) => soloCredits.Add((v, k, c)),
        });
        soloWorld.AssignRuntimeId(soloPlayer);
        soloPlayer.SpawnCompanion(soloWorld);

        // Self-tagged killer must NOT earn solo kill credit.
        var selfShot = soloWorld.Spawn(new ProjectileContact(12, 150, 0, 0, 0, fromCompanion: true));
        Assert.Equal(12 | 0xC000, selfShot.RecordId);
        soloPlayer.HandleMessage(11, soloWorld, selfShot);
        Assert.Equal((uint)selfShot.RuntimeId, soloPlayer.SourceUnitWord);
        Assert.Equal(1, soloPlayer.HandleMessage(4, soloWorld, null));
        Assert.Empty(soloCredits);

        // Sky Captain killer DOES earn solo kill credit.
        soloPlayer.Respawn();
        var captainShot = soloWorld.Spawn(new ProjectileContact(287, 150, 0, 0, 0));
        soloPlayer.HandleMessage(11, soloWorld, captainShot);
        Assert.Equal((uint)captainShot.RuntimeId, soloPlayer.SourceUnitWord);
        Assert.Equal(1, soloPlayer.HandleMessage(4, soloWorld, null));
        var credit = Assert.Single(soloCredits);
        Assert.Same(soloPlayer, credit.Victim);
        Assert.Same(captainShot, credit.Killer);
        Assert.Same(skyCaptain, credit.Credited);

        // Two-player: victim is slot 1, killer tag matches slot 0 (1 ^ 1 = 0).
        var coopWorld = new EntityWorld();
        var slots = new PlayerUnit?[2];
        var p2Credits = new List<(PlayerUnit Victim, LiveEntity Killer, LiveEntity Credited)>();
        var p1 = new PlayerUnit(12, 0, 0, 0, 100, new PlayerUnitHooks
        {
            SessionActive = () => true,
            Sharing = () => new CoOpSharing(2, true),
            PlayerEntities = slots,
        }) { SlotC1 = 0 };
        var p2 = new PlayerUnit(13, 0, 0, 0, 100, new PlayerUnitHooks
        {
            SessionActive = () => true,
            Sharing = () => new CoOpSharing(2, true),
            PlayerEntities = slots,
            KillCredit = (v, k, c) => p2Credits.Add((v, k, c)),
        }) { SlotC1 = 1 };
        slots[0] = p1;
        slots[1] = p2;
        coopWorld.AssignRuntimeId(p1);
        p1.SpawnCompanion(coopWorld);
        coopWorld.AssignRuntimeId(p2);
        p2.SpawnCompanion(coopWorld);

        var p1Shot = coopWorld.Spawn(new ProjectileContact(12, 150, 0, 0, 0, fromCompanion: true));
        p2.HandleMessage(11, coopWorld, p1Shot);
        Assert.Equal(1, p2.HandleMessage(4, coopWorld, null));
        var rivalCredit = Assert.Single(p2Credits);
        Assert.Same(p2, rivalCredit.Victim);
        Assert.Same(p1Shot, rivalCredit.Killer);
        Assert.Same(p1, rivalCredit.Credited);
    }

    private sealed class OpponentEntity : LiveEntity
    {
        private readonly int _recordId;
        public OpponentEntity(int recordId) => _recordId = recordId;
        public override int RecordId => _recordId;
        public override int DispatchType => 37;
        public override (int X, int Z) GroundPosition => (0, 0);
        public override int HandleMessage(int message, EntityWorld world, object? data) => 0;
    }

    private static LevelScene Scene(bool split)
    {
        if (split) return GaugeEdgeCueTests.CreateSplitScene(out _);
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        return scene;
    }

    /// <summary>
    /// D_800A8F90 holds one companion per player, directly before him: his message 2 appends it before he is
    /// appended himself (gSpawnQueuedEntity.c:57-59). A replaced body leaves no second one behind.
    /// </summary>
    [ConftFact]
    public void EveryPlayerHasOneCompanionDirectlyBeforeHimInTheList()
    {
        foreach (bool split in new[] { false, true })
        {
            var scene = Scene(split);
            Check(scene, split ? 2 : 1);
            if (split) continue;
            var old = scene.PlayerUnit!;
            scene.EnableMechMovement();
            Assert.NotSame(old, scene.PlayerUnit);
            Check(scene, 1);
        }

        static void Check(LevelScene scene, int players)
        {
            var list = scene.BuildCollisionList(scene.Entities!).Select(e => e.Entity).ToList();
            Assert.Equal(players, list.OfType<PlayerCompanionEntity>().Count());
            Assert.Equal(players, list.Count(e => e is PlayerUnit));
            foreach (var player in new[] { scene.PlayerUnit, scene.SecondPlayerUnit }.OfType<PlayerUnit>())
            {
                var companion = Assert.IsType<PlayerCompanionEntity>(list[list.IndexOf(player) - 1]);
                Assert.Same(player, companion.Owner);
                Assert.Equal(player.RuntimeId + 1, companion.RuntimeId);
                Assert.Equal((player.Team18, player.Group17, player.Word1A),
                    (companion.Team18, companion.Group17, companion.Word1A));
                // The CONFT records carry 0x82000, which the companion copies.
                Assert.Equal(0x40882308u, player.Flags);
                Assert.Equal(0x00AA2318u, companion.Flags);
            }
        }
    }

    /// <summary>
    /// The companion's instance as func_80057E40 poses it on the CONFT models: angle, yaw offset, pitch and
    /// roll in; the nine words of +0x2C, the position +0x50 and the box centre +0x5C out.
    /// </summary>
    [ConftFact]
    public void InstancePoseMatchesRetail()
    {
        const string table = @"
1085184 -9264 1158800 0 0 0 0 | 65536 0 0 0 65536 0 0 0 65536 1085184 -3200 1160080 1085184 -3040 1159824
1085184 -9264 1158800 683 0 0 0 | 32738 0 -56772 0 65536 0 56772 0 32738 1086288 -3200 1159424 1086064 -3040 1159296
598848 4656 1352432 3121 48 -200 0 | 9716 0 64812 19573 62476 -2935 -61786 19792 9262 597568 10720 1352512 597856 10800 1352464
598848 4656 1352432 2047 -128 400 0 | -64258 0 -12884 7418 53582 -37002 10533 -37736 -52537 598848 10720 1351152 598816 11008 1351264
598848 4656 1352432 921 0 0 -156 | 10018 -15534 -62876 2444 63668 -15343 64720 0 10312 600336 10560 1351200 600080 10720 1351120
332336 -1840 369392 9 -127 46 -36 | 64411 -3611 11530 2730 65272 5188 -11771 -4620 64302 332688 4224 370656 332736 4416 370416
332336 -1840 369392 0 0 0 128 | 64276 12786 0 -12786 64276 0 0 0 65536 331136 4112 370672 331104 4272 370416
332336 -1840 369392 3584 24 -24 240 | 45388 23568 40978 -15747 61102 -17702 -44575 2412 47983 329872 3824 368752 330000 3968 368512";
        const BindingFlags any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        var scene = Scene(split: false);
        var body = scene.Walker!;
        var aim = typeof(LevelScene).GetField("_playerAim", any)!.GetValue(scene)!;
        void SetAim(string word, int value) => typeof(PlayerAim).GetProperty(word)!.GetSetMethod(true)!.Invoke(aim, new object[] { value });
        int rows = 0;
        foreach (var row in PairMessageRetailVectors.Rows(table))
        {
            var w = row[0].Select(int.Parse).ToArray();
            (body.X, body.Y, body.Z, body.Angle, body.Lift) = (w[0], w[1], w[2], (ushort)w[3], (short)w[6]);
            MechWalker.RotationMatrix(w[3], 0, w[6], body.Basis);
            SetAim("YawOffset", w[4]);
            SetAim("Pitch", w[5]);

            var coord = ((PlayerCompanionEntity)scene.PlayerUnit!.ChildDC!).PairCoord!.Value;

            var m = coord.PartPose!.Value.Matrix;
            Assert.Equal(row[1].Select(int.Parse), m.W.Concat(new[] { m.Tx, m.Ty, m.Tz, coord.X, coord.Y, coord.Z }));
            Assert.Equal((3824, 85, 223), (coord.Radius, coord.Height, coord.Width));
            rows++;
        }
        Assert.Equal(8, rows);
    }

    /// <summary>
    /// In the respawn frame the companion's origin is at the checkpoint and its box centre still where the
    /// player died: gRespawnPlayerEntity.c:144 writes +0x50 alone and gUpdatePlayerEntity.c:234-235 returns
    /// before gSlewEntityAim. The next frame moves the centre as well.
    /// </summary>
    [ConftFact]
    public void RespawnFrameKeepsTheBoxCentreOfTheDeath()
    {
        var scene = Scene(split: false);
        var player = scene.PlayerUnit!;
        var body = scene.Walker!;
        var companion = (PlayerCompanionEntity)player.ChildDC!;
        void Frame() => scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        body.X += 0x8000;
        for (int i = 0; i < 3; i++) Frame();
        player.HandleMessage(4, scene.Entities!, null);
        Frame();
        var death = companion.PairCoord!.Value;
        for (int i = 0; i < 400 && player.Dead; i++) Frame();
        Assert.False(player.Dead);

        var respawn = companion.PairCoord!.Value;
        Assert.Equal((death.X, death.Y, death.Z), (respawn.X, respawn.Y, respawn.Z));
        Assert.True(Math.Abs(respawn.PartPose!.Value.Matrix.Tx - death.PartPose!.Value.Matrix.Tx) > 0x7000);
        Frame();
        var live = companion.PairCoord!.Value;
        Assert.True(Math.Abs(live.X - death.X) > 0x7000, $"{live.X} after {death.X}");
    }
}
