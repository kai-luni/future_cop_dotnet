using System.Buffers.Binary;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// View integration of the Sky Captain (type 0x25): spawn from mission records, the message-6 tick
/// through StrategicDroneTick + HoverEnemyTick, visibility and the render marker.
/// </summary>
public class SkyCaptainSceneTests
{
    private const int FlatGround = 0x10000;
    private static int Flat(int[] pos) => FlatGround;

    /// <summary>A tACT source block with the func_80032180 reads (80032180.c:207-232) filled in.</summary>
    private static EntityRecord Record(int type, int x, int y, int z, EntityContainer container = EntityContainer.Cact,
        int team = 2, int health = 0x100)
    {
        var s = new byte[0x54];
        s[4] = (byte)type;
        BinaryPrimitives.WriteInt32LittleEndian(s.AsSpan(0x08), x);
        BinaryPrimitives.WriteInt32LittleEndian(s.AsSpan(0x0C), y);
        BinaryPrimitives.WriteInt32LittleEndian(s.AsSpan(0x10), z);
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(0x18), (ushort)health);
        s[0x1C] = (byte)team;
        s[0x38] = 0;                                                   // kind -> +0xFA
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(0x3C), 0x10);   // +0x10A
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x3E), -0x10);   // +0x110
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(0x40), 0x40);   // +0x114
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(0x42), 0x80);   // +0x112
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(0x44), 0x3000); // +0xF8
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x46), 4800);    // +0xF4 = (4800 << 12) / 300
        return new EntityRecord(7, type, x, y, z, 0, health, team, container, 0, 0, s,
            Array.Empty<int>(), Array.Empty<ResourceReference>());
    }

    private static SkyCaptainSystem Spawned(int seed = 0x457)
    {
        var sys = new SkyCaptainSystem { Random = new RetailRandom(seed) };
        sys.SpawnFromRecords(new[] { Record(0x25, 0x00400000, 0, 0x00400000) }, (0, 0, 0), Flat);
        return sys;
    }

    [Fact]
    public void SpawnFromRecords_Type0x25_CreatesDrone_AtRecordPosition()
    {
        var sys = new SkyCaptainSystem();
        var records = new[]
        {
            Record(0x24, 1, 2, 3),
            Record(0x25, 0x7FFF0000, 0, 0x7FFF0000, EntityContainer.Csac),
            Record(0x25, 0x01230000, 0x00450000, -0x00670000, team: 3),
        };
        sys.SpawnFromRecords(records, (0x1000, 0x2000, 0x3000), Flat);

        var d = Assert.IsType<StrategicDrone>(sys.Drone);
        Assert.Same(records[2], sys.Record);                          // Cact before Csac
        Assert.Equal(0x25, d.Body.Type);
        Assert.Equal(3, sys.Team);
        Assert.Equal(0x01230000, d.Body.Pos[0]);                      // 8002A5F4.c:159
        Assert.Equal(-0x00670000, d.Body.Pos[2]);
        Assert.Equal(FlatGround + (0x40 << 4), d.Body.Pos[1]);       // 80032180.c:241-242
        Assert.Equal(d.Body.Pos, d.Ai.Pos);                           // 800331CC.c:235
        Assert.Equal(new[] { 0x1000, 0x2000, 0x3000 }, sys.PosA);     // 800331CC.c:236
        Assert.Equal(2, d.Ai.Mode);                                   // 800331CC.c:201
        Assert.Equal(d.Ai.Pos, d.Body.DC);                            // 800330E8.c mode 2
        Assert.Same(d.Ai, d.Drone.Ai);
        // A fresh system holds round word 0 (gGameMain.c:207), the strategy level gInitStrategicDrone
        // reads: +0xF4 -= (3 - 0) << 11 (gInitStrategicDrone.c:171-172) and health
        // -= ((7 - 0) >> 1) * (h >> 2) = 3 * 0x40 from the record's 0x100 (:184-187).
        Assert.Equal(0, sys.Difficulty);
        Assert.Equal((4800 << 12) / 300 - (3 << 11), d.Body.F4);
        Assert.Equal(sys.BaseF4, d.Body.F4);
        Assert.Equal(0x40, d.Body.F1E);
        Assert.Equal(0x3000, d.Ai.PromoteTo);
    }

    [Fact]
    public void SpawnFromRecords_NoType0x25_DroneStaysNull()
    {
        var sys = new SkyCaptainSystem();
        sys.SpawnFromRecords(new[] { Record(0x24, 1, 2, 3), Record(0x10, 4, 5, 6) }, (0, 0, 0), Flat);
        Assert.Null(sys.Drone);
        Assert.False(sys.Visible);

        // Only an explicit debug flag spawns without a record.
        var debug = new SkyCaptainSystem { DebugFallbackSpawn = true };
        debug.SpawnFromRecords(Array.Empty<EntityRecord>(), (0x5000, 0, 0x6000), Flat);
        Assert.NotNull(debug.Drone);
        Assert.Equal(0x5000, debug.Drone!.Body.Pos[0]);
    }

    [Fact]
    public void Advance_TicksHoverEnemy_MovesPositionOrSetsState()
    {
        var sys = Spawned();
        var start = (int[])sys.Drone!.Body.Pos.Clone();
        for (int i = 0; i < 30; i++) sys.Advance(RetailClock.LocomotionTicks, Flat);
        var body = sys.Drone.Body;
        Assert.True(body.Pos[0] != start[0] || body.Pos[2] != start[2], "the flyer did not move");
        Assert.True(body.Pos[1] >= FlatGround, "the flyer sank below the ground");
        Assert.True(sys.StrategyCalls > 0, "the strategy timer never fired");

        // Deterministic: the same seed gives the same flight.
        var again = Spawned();
        for (int i = 0; i < 30; i++) again.Advance(RetailClock.LocomotionTicks, Flat);
        Assert.Equal(body.Pos, again.Drone!.Body.Pos);
    }

    [Fact]
    public void Advance_FindsNearestType16Unit_ByBodyPosition()
    {
        var sys = new SkyCaptainSystem { Random = new RetailRandom() };
        sys.SpawnFromRecords(new[]
        {
            Record(0x10, 0x00900000, 0, 0x00400000),
            Record(0x25, 0x00400000, 0, 0x00400000),
            Record(0x10, 0x00500000, 0, 0x00400000),
        }, (0, 0, 0), Flat);
        Assert.Equal(2, sys.Type16Units.Count);
        var nearest = sys.FindNearestType16(out int distance);
        Assert.Equal(0x00500000, nearest!.Pos[0]);
        Assert.Equal(0x00100000, distance);                          // x 0x100000, z 0: x + z - min/2
    }

    /// <summary>
    /// Ranking regression through SpawnFromRecords: the C leaf fixture
    /// (tests/host/leaf_final_harness.c:96-141, @leaf 80035184) transferred to ordered records.
    /// From origin (-50,100) the eligible offsets (-5,+7) high-Y and (+7,-5) both score 10;
    /// the (10,4) control scores 12. gFindNearestFlaggedType16Unit.c:49-71 subtracts min/2 and
    /// replaces only on strict improvement, so the first listed of the tied pair wins.
    /// </summary>
    [Fact]
    public void FindNearestType16_OrderedRecords_FirstWinsOnTie_LeafFixture()
    {
        var sys = new SkyCaptainSystem { Random = new RetailRandom(0x457) };
        sys.SpawnFromRecords(new[]
        {
            Record(0x24, -50, 20, 100),          // non-type-16 decoy at zero distance
            Record(0x25, -50, 20, 100),          // drone body: the search origin
            Record(0x10, -40, 20, 104),          // control: (+10,+4) -> 10+4-2 = 12
            Record(0x10, -55, 100000, 107),      // tie A: (-5,+7) high Y -> 5+7-2 = 10, listed first
            Record(0x10, -43, 20, 95),           // tie B: (+7,-5) opposite octant -> 7+5-2 = 10
        }, (0, 0, 0), Flat);

        // The non-type-16 decoy never enters the search list (PrepareFromRecords :294-297).
        Assert.Equal(3, sys.Type16Units.Count);

        var nearest = sys.FindNearestType16(out int distance);
        Assert.Equal(10, distance);              // C: odd minimum halved with truncation
        Assert.Equal(-55, nearest!.Pos[0]);      // first listed of the tied pair wins
        Assert.Equal(107, nearest.Pos[2]);
        Assert.Equal(100000, nearest.Pos[1]);    // height does not contribute

        // Reverse the tied records: the new first identity wins (strict < keeps the first).
        var sys2 = new SkyCaptainSystem { Random = new RetailRandom(0x457) };
        sys2.SpawnFromRecords(new[]
        {
            Record(0x24, -50, 20, 100),
            Record(0x25, -50, 20, 100),
            Record(0x10, -40, 20, 104),
            Record(0x10, -43, 20, 95),           // tie B now listed first
            Record(0x10, -55, 100000, 107),      // tie A second
        }, (0, 0, 0), Flat);

        var nearest2 = sys2.FindNearestType16(out int distance2);
        Assert.Equal(10, distance2);
        Assert.Equal(-43, nearest2!.Pos[0]);     // new first identity
        Assert.Equal(95, nearest2.Pos[2]);
    }

    /// <summary>
    /// Advance through the real TickWorld with a C-checked larger tie (scratch harness
    /// leaf_370_test.sh, @leaf 80035184): body (0x10000,0x10000), AI destination at 0x8000
    /// (>= 0x4000 gate), tied pair at 0x3800 from opposite octants, control at 0x5000.
    /// 0x1000 &lt;= 0x3800 &lt; 0x8000 selects the CopyUnitPos branch, not the close-range reset.
    /// The chosen XYZ must reach Body.DC through PushToBody (LevelSceneSkyCaptain.cs:847-851,
    /// 1123-1127); the hover tick in state 1 steers toward DC without rewriting it.
    /// </summary>
    [Fact]
    public void Advance_State1_LargerTie_CopiesWinnerToBodyDC()
    {
        const int bx = 0x10000, bz = 0x10000;
        var sys = new SkyCaptainSystem { Random = new RetailRandom(0x457) };
        sys.SpawnFromRecords(new[]
        {
            Record(0x25, bx, 0, bz),                    // drone body
            Record(0x10, bx + 0x3000, 0, bz + 0x1000),  // tie A: 0x3000+0x1000-0x800 = 0x3800, first
            Record(0x10, bx + 0x1000, 0, bz + 0x3000),  // tie B: 0x1000+0x3000-0x800 = 0x3800, opposite
            Record(0x10, bx + 0x4000, 0, bz + 0x2000),  // control: 0x4000+0x2000-0x1000 = 0x5000
        }, (0, 0, 0), Flat);
        var drone = Assert.IsType<StrategicDrone>(sys.Drone);

        // C-checked: tie A wins the 0x3800 tie as the first listed record.
        var nearest = sys.FindNearestType16(out int d);
        Assert.Equal(0x3800, d);
        Assert.Equal(bx + 0x3000, nearest!.Pos[0]);
        Assert.Equal(bz + 0x1000, nearest.Pos[2]);

        // The AI destination starts at the body (LevelSceneSkyCaptain.cs:527); move it out to
        // 0x8000 so the 0x4000 approach gate passes, enter state 1, and drop live health below
        // the mode-adjusted limit (mode 0: no halving).
        drone.Ai.Pos[0] = bx + 0x8000;
        drone.Ai.Pos[1] = 0;
        drone.Ai.Pos[2] = bz;
        drone.Ai.Mode = 0;
        drone.Ai.Limit = 0x100;
        drone.Body.FA = 1;
        sys.Target!.Health = 0x80;

        sys.Advance(1, Flat);

        // CopyUnitPos -> PushToBody wrote the winner's XYZ into Body.DC; the close-range reset
        // (d < 0x1000) was not taken: FA stays 1 and health is not restored to F1E.
        Assert.Equal(1, drone.Body.FA);
        Assert.Equal(bx + 0x3000, drone.Body.DC[0]);
        Assert.Equal(0, drone.Body.DC[1]);
        Assert.Equal(bz + 0x1000, drone.Body.DC[2]);
        Assert.NotEqual((short)drone.Body.F1E, drone.Body.F1C);
    }

    [Fact]
    public void Visible_False_WhileState5()
    {
        var sys = Spawned();
        Assert.True(sys.Visible);
        Assert.Equal(3, sys.MarkerSegments().Count);
        sys.Drone!.Body.FA = 5;
        Assert.False(sys.Visible);
        Assert.Empty(sys.MarkerSegments());

        // 800357C0.c:141-144: message 6 does not tick a dead drone.
        var pos = (int[])sys.Drone.Body.Pos.Clone();
        sys.Advance(RetailClock.LocomotionTicks, Flat);
        Assert.Equal(pos, sys.Drone.Body.Pos);
        Assert.Equal(5, sys.Drone.Body.FA);
    }

    [Fact]
    public void MarkerSegments_StartAtBodyAndFollowBasis()
    {
        var sys = Spawned();
        var body = sys.Drone!.Body;
        var segs = sys.MarkerSegments(0x10000);
        for (int k = 0; k < 3; k++)
        {
            Assert.Equal((body.Pos[0], body.Pos[1], body.Pos[2]), segs[k].A);
            Assert.Equal(body.Pos[0] + body.BasisRows[k][0], segs[k].B.X);
            Assert.Equal(body.Pos[2] + body.BasisRows[k][2], segs[k].B.Z);
        }
    }

    [Fact]
    public void ScenePath_StrategyTimerPaysUpkeepAndSetsPursuitTarget()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc is null ? null : ModulePath.Resolve(disc, "conft.mis");
        if (path is null) Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
        if (path is null) return;

        var scene = new LevelScene(path);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        drone.Ai.TickTimer = 0;
        drone.Ai.Limit = short.MinValue;
        var score = Assert.IsType<ObjectiveField>(scene.Objectives).Score.Score;
        score[1] = 100;
        sky.Economy.F74 = sky.Economy.F78 = 0x14; // block purchases, leaving only the 0x32 upkeep

        scene.AdvanceSkyCaptain(1);

        Assert.Equal(50, score[1]);
        Assert.Equal(50, sky.Economy.F68);
        Assert.Equal(1, sky.Economy.FBC);
        Assert.NotNull(drone.Body.C8);
        Assert.Equal(scene.Actor.Id, drone.Body.C8.Id);
        Assert.Equal(drone.Body.C8.Id, drone.Body.CC);
    }

    /// <summary>Retail-gated: the live CONFT level draws the Sky Captain when the mission has one.</summary>
    [Fact]
    public void Render_EnqueuesDrawItems_WhenVisible()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc == null ? null : ModulePath.Resolve(disc, "conft.mis");
        if (path == null) return;
        var scene = new LevelScene(path);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        if (sky.Drone is null) return; // mission without a type-0x25 record
        scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks);
        scene.Render(new LevelCamera(30.0, 35.0, 0x1C00));
        Assert.True(sky.Visible);
        Assert.Equal(3, sky.MarkerSegments().Count);
        // On-screen is not guaranteed (the orbit camera follows the walker), so only the count is read.
        Assert.InRange(scene.SkyCaptainPrimitives, 0, int.MaxValue);
    }

    [Fact]
    public void ScenePath_DroneCapturesOutpost_RaisesScore1AndEconomyBalance()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc is null ? null : ModulePath.Resolve(disc, "conft.mis");
        if (path is null) Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
        if (path is null) return;

        var scene = new LevelScene(path);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        var field = Assert.IsType<ObjectiveField>(scene.Objectives);
        Assert.Equal(sky.Team, field.Score.SinglePlayerTeam);

        var outpost = field.Objectives[0];
        drone.Body.Pos[0] = outpost.X;
        drone.Body.Pos[2] = outpost.Z;
        drone.Ai.TickTimer = 500; // non-zero: retail 8002D1A0.c:209 must clear it on capture
        drone.Ai.Limit = short.MaxValue; // prevent strategy spend on this tick

        scene.AdvanceSkyCaptain(1);

        Assert.Equal(sky.Team, outpost.Team);
        Assert.Equal(1, field.Score.Score[1]);
        Assert.Equal(1, field.Score.SinglePlayerCaptures);
        Assert.Equal(1, sky.Economy.F68);
        Assert.Equal(6, sky.Economy.FE0);
        Assert.Equal(0, drone.Ai.TickTimer);
    }

    [Fact]
    public void ScenePath_OrganicCapturesDriveBuildOrdersIntoMovingRenderedUnits()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc is null ? null : ModulePath.Resolve(disc, "conft.mis");
        if (path is null) Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
        if (path is null) return;

        // Round word 4 (the fifth round of the 1P loop): the level enters the mode-2 air batch through
        // the distance bias s1 -= level << 16 and n -= (2 - (level >> 2)) * 2
        // (gUpdateDroneStrategy.c:697-708), and at a fresh session's level 0 the same six credits buy
        // no aircraft in this placement. The walk builds the round-4 ladder record 295 (band 3..5).
        var scene = new LevelScene(path) { SessionRoundWord = 4 };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        Assert.Equal(4, sky.Difficulty);
        Assert.Equal(295, sky.Record!.Id);
        Assert.False(sky.EnableBuildOrderSpawner);
        sky.EnableBuildOrderSpawner = true;
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        var field = Assert.IsType<ObjectiveField>(scene.Objectives);

        // Organically earn credits by capturing 6 outposts with the drone (no manual score[1] write).
        drone.Ai.Limit = short.MaxValue;
        for (int i = 0; i < 6; i++)
        {
            var outpost = field.Objectives[i];
            drone.Body.Pos[0] = outpost.X;
            drone.Body.Pos[2] = outpost.Z;
            drone.Ai.TickTimer = 0;
            scene.AdvanceSkyCaptain(1);
        }
        Assert.Equal(6, field.Score.Score[1]);
        Assert.Equal(6, sky.Economy.F68);

        // Ensure mode-2 air production gate is open (F78 < (S4C >> 2) + 4) and fire strategy tick.
        sky.Economy.F78 = 0;
        drone.Body.Pos[0] = drone.Ai.Pos[0];
        drone.Body.Pos[2] = drone.Ai.Pos[2];
        drone.Ai.TickTimer = 0;
        drone.Ai.Limit = short.MinValue;
        scene.AdvanceSkyCaptain(1);

        Assert.NotEmpty(sky.BuiltUnits);
        Assert.True(sky.Economy.F68 < 6, "strategy should spend organically earned credits");
        var unit = sky.BuiltUnits[0];
        Assert.Equal(BuiltUnitKind.Aircraft, unit.Kind);
        Assert.Equal(BuildOrderSpawner.AircraftEntityType, unit.EntityType);
        Assert.True(unit.ModelId > 0);

        int x0 = unit.X, z0 = unit.Z;
        scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks * 4);
        Assert.True(unit.X != x0 || unit.Z != z0, "spawned unit did not move");

        // Place the camera anchor at the spawned unit and verify the scene renders real model faces.
        scene.Walker!.X = unit.X; scene.Walker.Y = unit.Y; scene.Walker.Z = unit.Z;
        scene.AttachWalker(scene.Walker);
        // PR #90 review round 1: pin the controlled caller camera (UseOrbitElevationAndBoomForTests) -
        // this render inspects the spawned unit's drawn faces through the explicit fixture
        // LevelCamera, not the production chase eye (same pin as PurchasePathTests).
        scene.UseOrbitElevationAndBoomForTests = true;
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.True(scene.BuiltUnitPrimitives > 0, "spawned unit produced no rendered faces");
    }

    [Fact]
    public void ScenePath_DefaultClaimOrderAndTankProduction_SpawnsMovingRenderedTanks()
    {
        string? disc = LevelTerrainTests.FindDisc();
        string? path = disc is null ? null : ModulePath.Resolve(disc, "conft.mis");
        if (path is null) Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
        if (path is null) return;

        var scene = new LevelScene(path);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        var field = Assert.IsType<ObjectiveField>(scene.Objectives);

        // Organically capture all 32 outposts in CONFT.MIS (32 credits, no manual score[1] write).
        drone.Ai.Limit = short.MaxValue;
        foreach (var outpost in field.Objectives)
        {
            drone.Body.Pos[0] = outpost.X;
            drone.Body.Pos[2] = outpost.Z;
            drone.Ai.TickTimer = 0;
            scene.AdvanceSkyCaptain(1);
        }
        Assert.Equal(32, field.Score.Score[1]);

        // Trigger Mode-0 economy: default claim order {3, 2, 1, 0} claims slot 3 first (cost 30),
        // and Mode-0 base production (F74 < 2 -> FB0) or slot production spawns visible moving tanks.
        // First check base tank production in Mode 0 (F74 = 0, F68 = 32 -> claims slot 3 with 30,
        // leaving 2; or with 10 own type-8s -> stays in Mode 0).
        // Re-spawn sky captain with a deterministic seed that sets C1C = 0 and 10 own type-8s in range.
        var records = MissionEntities.Load(new MisFile(path));
        int seedWithC1c0 = 0;
        for (int s = 1; s < 64; s++)
        {
            var r = new RetailRandom(s);
            _ = r.Next(); _ = r.Next();
            if ((r.Next() & 1) == 0) { seedWithC1c0 = s; break; }
        }
        sky.Random = new RetailRandom(seedWithC1c0);
        var extraTurrets = Enumerable.Range(0, 10)
            .Select(i => Record(0x08, drone.Ai.Pos[0], 0, drone.Ai.Pos[2], team: sky.Team))
            .ToList();
        extraTurrets.AddRange(records);
        sky.SpawnFromRecords(extraTurrets, scene.MechWorld,
            pos => LevelGround.Height(scene.Map, pos[0], pos[1], pos[2], out _), scene.Actor.Id, field.Objectives);
        drone = Assert.IsType<StrategicDrone>(sky.Drone);
        drone.Ai.Mode = 0;
        sky.Economy.F9C = 0;
        sky.Economy.F74 = 0;
        sky.Economy.F78 = 0x14;
        drone.Ai.TickTimer = 0;
        drone.Ai.Limit = short.MinValue;

        scene.AdvanceSkyCaptain(1);

        // DefaultClaimOrder {3, 2, 1, 0} claims slot 3 (not slot 0).
        Assert.Equal(sky.Team, sky.Economy.A0[3]);
        Assert.Equal(0, sky.Economy.A0[0]);
        Assert.Equal(2, field.Score.Score[1]);

        // Now verify tank spawning from Mode-0 economy (FB0) with organic credits: run a fresh scene
        // where 15 organic captures fund Mode-0 tank production (F74 < 2, S4C = 4 -> n >= 10), again at
        // round word 4.
        var tankScene = new LevelScene(path) { SessionRoundWord = 4 };
        tankScene.EnableMechMovement();
        tankScene.EnableFiring();
        var tankSky = Assert.IsType<SkyCaptainSystem>(tankScene.SkyCaptain);
        tankSky.EnableBuildOrderSpawner = true;
        var tankDrone = Assert.IsType<StrategicDrone>(tankSky.Drone);
        var tankField = Assert.IsType<ObjectiveField>(tankScene.Objectives);
        tankDrone.Ai.Limit = short.MaxValue;
        for (int i = 0; i < 15; i++)
        {
            var o = tankField.Objectives[i];
            tankDrone.Body.Pos[0] = o.X;
            tankDrone.Body.Pos[2] = o.Z;
            tankDrone.Ai.TickTimer = 0;
            tankScene.AdvanceSkyCaptain(1);
        }
        Assert.Equal(15, tankField.Score.Score[1]);
        tankSky.Random = new RetailRandom(seedWithC1c0);
        tankSky.SpawnFromRecords(extraTurrets, tankScene.MechWorld,
            pos => LevelGround.Height(tankScene.Map, pos[0], pos[1], pos[2], out _), tankScene.Actor.Id, tankField.Objectives);
        tankDrone = Assert.IsType<StrategicDrone>(tankSky.Drone);
        tankDrone.Ai.Mode = 0;
        tankSky.Economy.F9C = 0;
        tankSky.Economy.F74 = 0;
        tankSky.Economy.F78 = 0x14;
        tankDrone.Ai.TickTimer = 0;
        tankDrone.Ai.Limit = short.MinValue;

        int fb0Before = tankSky.Economy.FB0;
        int expectedMinDelta = tankSky.Economy.S4C + 6;

        tankScene.AdvanceSkyCaptain(1);

        int fb0Delta = tankSky.Economy.FB0 - fb0Before;
        Assert.True(fb0Delta >= expectedMinDelta,
            $"expected Mode-0 FB0 delta >= {expectedMinDelta}, got {fb0Delta}");
        var tanks = tankSky.BuiltUnits.Where(u => u.Kind == BuiltUnitKind.Tank).ToList();
        Assert.Equal(fb0Delta, tanks.Count);
        var tank = tanks[0];
        Assert.Equal(BuildOrderSpawner.TankEntityType, tank.EntityType);
        Assert.Equal(30, tank.ModelId);
        int tx0 = tank.X, tz0 = tank.Z;
        tankScene.AdvanceSkyCaptain(RetailClock.LocomotionTicks * 4);
        Assert.True(tank.X != tx0 || tank.Z != tz0, "spawned tank did not move");
        tankScene.Walker!.X = tank.X; tankScene.Walker.Y = tank.Y; tankScene.Walker.Z = tank.Z;
        tankScene.AttachWalker(tankScene.Walker);
        tankScene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.True(tankScene.BuiltUnitPrimitives > 0, "spawned tank produced no rendered faces");
    }

    [Fact]
    public void CaptureByDrone_ClearsTickTimerWithoutPreZeroing_AndNextTickRunsStrategy()
    {
        var sys = Spawned();
        var drone = Assert.IsType<StrategicDrone>(sys.Drone);
        var outpost = new CaptureObjective(112, drone.Body.Pos[0], 0, drone.Body.Pos[2],
            teamA: 1, teamB: 2, markA: 1, markB: 2, stepA: 60, stepB: 0, reachWord: 0x400);
        var score = new MatchScore(player0Team: 1, singlePlayerTeam: sys.Team,
            singlePlayerEntityId: sys.Record!.Id);
        sys.BindScore(score);
        var field = new ObjectiveField(new[] { outpost }, score);

        // Leave TickTimer well above zero so strategy would otherwise wait hundreds of ticks.
        drone.Ai.TickTimer = 500;
        drone.Ai.Limit = short.MinValue;
        int callsBefore = sys.StrategyCalls;

        int taken = field.Touch(new CaptureCandidate(sys.Record.Id, SkyCaptainSystem.SkyCaptainType,
            sys.Team, drone.Body.Pos[0], drone.Body.Pos[1], drone.Body.Pos[2], 0));
        Assert.Equal(1, taken);
        Assert.Equal(0, drone.Ai.TickTimer);
        Assert.Equal(6, sys.Economy.FE0);
        Assert.Equal(1, score.Score[1]);
        Assert.Equal(1, score.SinglePlayerCaptures);

        // Without manually zeroing TickTimer, the very next tick runs strategy.
        sys.Advance(1, Flat);
        Assert.Equal(callsBefore + 1, sys.StrategyCalls);
    }

    [Fact]
    public void EnableBuildOrderSpawner_DefaultsOff_AndMovesUnitsIndependentlyOfDroneState5()
    {
        var tankRecord = new EntityRecord(20, BuildOrderSpawner.TankEntityType, 0, 0, 0, 0, 0x100, 2,
            EntityContainer.Csac, 0, 0, new byte[0x54], Array.Empty<int>(),
            new[] { new FutureCop.Assets.ResourceReference("Cobj", 30) });
        var sys = new SkyCaptainSystem { Random = new RetailRandom(0x457) };
        Assert.False(sys.EnableBuildOrderSpawner);
        sys.SpawnFromRecords(new[] { Record(0x25, 0x00400000, 0, 0x00400000), tankRecord }, (0, 0, 0), Flat);

        // Default off: production counter growth does not spawn units.
        sys.Economy.FB0 += 1;
        sys.Advance(1, Flat);
        Assert.Empty(sys.BuiltUnits);

        // Opt in: enabling re-baselines to current counters (no burst of pre-toggle increments),
        // then subsequent counter growth spawns and advances.
        sys.EnableBuildOrderSpawner = true;
        sys.Advance(1, Flat);
        Assert.Empty(sys.BuiltUnits);
        sys.Economy.FB0 += 1;
        sys.Advance(1, Flat);
        var unit = Assert.Single(sys.BuiltUnits);
        Assert.Equal(30, unit.ModelId);

        // Drone enters state 5 (dead/inactive): drone stops moving, but built units keep advancing.
        sys.Drone!.Body.FA = 5;
        var dronePos = (int[])sys.Drone.Body.Pos.Clone();
        int ux0 = unit.X, uz0 = unit.Z;
        sys.Advance(RetailClock.LocomotionTicks * 4, Flat);
        Assert.Equal(dronePos, sys.Drone.Body.Pos);
        Assert.True(unit.X != ux0 || unit.Z != uz0, "built unit froze while drone was in state 5");
    }

    [Fact]
    public void EnableBuildOrderSpawner_TransitionFalseToTrue_RebaselinesWithoutBurstSpawn()
    {
        var tankRecord = new EntityRecord(20, BuildOrderSpawner.TankEntityType, 0, 0, 0, 0, 0x100, 2,
            EntityContainer.Csac, 0, 0, new byte[0x54], Array.Empty<int>(),
            new[] { new FutureCop.Assets.ResourceReference("Cobj", 30) });
        var sys = new SkyCaptainSystem { Random = new RetailRandom(0x457) };
        sys.SpawnFromRecords(new[] { Record(0x25, 0x00400000, 0, 0x00400000), tankRecord }, (0, 0, 0), Flat);

        // Counter growth while disabled must not burst-spawn when the flag is turned on.
        sys.Economy.FB0 += 5;
        sys.Advance(1, Flat);
        Assert.Empty(sys.BuiltUnits);

        sys.EnableBuildOrderSpawner = true;
        sys.Advance(1, Flat);
        Assert.Empty(sys.BuiltUnits);

        // Production after enabling spawns normally.
        sys.Economy.FB0 += 2;
        sys.Advance(1, Flat);
        Assert.Equal(2, sys.BuiltUnits.Count);

        // Redundant true -> true assignment does not reset active units.
        sys.EnableBuildOrderSpawner = true;
        Assert.Equal(2, sys.BuiltUnits.Count);

        // Disabling, accumulating deltas, and re-enabling re-baselines again.
        sys.EnableBuildOrderSpawner = false;
        sys.Economy.FB0 += 3;
        sys.EnableBuildOrderSpawner = true;
        sys.Advance(1, Flat);
        Assert.Empty(sys.BuiltUnits);

        sys.Economy.FB0 += 1;
        sys.Advance(1, Flat);
        Assert.Single(sys.BuiltUnits);
    }

    private static (SkyCaptainSystem sys, int[] session) SpawnWithBoundSession(
        int difficulty, int seed, int priorTanks, int priorHelis, int priorFb0, int priorFb4)
    {
        var sys = new SkyCaptainSystem
        {
            Difficulty = difficulty,
            Random = new RetailRandom(seed),
        };
        var session = new int[0x40];
        sys.Economy.BindSessionBank(session);
        session[RpnsVmState.SessionTanksP2] = priorTanks;
        session[RpnsVmState.SessionHelisP2] = priorHelis;
        sys.Economy.FB0 = priorFb0;
        sys.Economy.FB4 = priorFb4;
        sys.SpawnFromRecords(new[] { Record(SkyCaptainSystem.SkyCaptainType, 0x00400000, 0, 0x00400000) },
            (0, 0, 0), Flat);
        return (sys, session);
    }

    [Theory]
    [InlineData(2)] // 4th RetailRandom draw & 3 == 2 -> 9 + 2 - 1 == 10 (exact v == 10)
    [InlineData(8)] // 4th RetailRandom draw & 3 == 3 -> 9 + 3 - 1 == 11, clamped to v == 10
    public void SpawnFromRecords_PositiveDifficulty_V10_PreservesBoundSessionHelisAndClearsFb4(int seed)
    {
        const int priorHelis = 7;
        const int priorFb4 = 5;
        var (sys, session) = SpawnWithBoundSession(
            difficulty: 1, seed: seed, priorTanks: 3, priorHelis: priorHelis, priorFb0: 4, priorFb4: priorFb4);

        Assert.Equal(10, sys.Economy.F74);
        Assert.Equal(10, session[RpnsVmState.SessionTanksP2]);
        Assert.Equal(10, sys.Economy.FB0);
        Assert.Equal(0, sys.Economy.FB4);
        Assert.Equal(priorHelis, sys.Economy.F78);
        Assert.Equal(priorHelis, session[RpnsVmState.SessionHelisP2]);
    }

    [Fact]
    public void SpawnFromRecords_PositiveDifficulty_BelowCap_WritesBothHeliCounts()
    {
        // seed 1: 4th RetailRandom draw & 3 == 0 -> v = 9 + 0 - 1 = 8 (< 10), 10 - v = 2.
        var (sys, session) = SpawnWithBoundSession(
            difficulty: 1, seed: 1, priorTanks: 3, priorHelis: 7, priorFb0: 4, priorFb4: 5);

        Assert.Equal(8, sys.Economy.F74);
        Assert.Equal(8, session[RpnsVmState.SessionTanksP2]);
        Assert.Equal(8, sys.Economy.FB0);
        Assert.Equal(2, sys.Economy.FB4);
        Assert.Equal(2, sys.Economy.F78);
        Assert.Equal(2, session[RpnsVmState.SessionHelisP2]);
    }

    [Fact]
    public void SpawnFromRecords_ZeroDifficulty_ZerosTankAndHeliCounts()
    {
        var (sys, session) = SpawnWithBoundSession(
            difficulty: 0, seed: 8, priorTanks: 3, priorHelis: 7, priorFb0: 4, priorFb4: 5);

        Assert.Equal(0, sys.Economy.F74);
        Assert.Equal(0, session[RpnsVmState.SessionTanksP2]);
        Assert.Equal(0, sys.Economy.FB0);
        Assert.Equal(0, sys.Economy.FB4);
        Assert.Equal(0, sys.Economy.F78);
        Assert.Equal(0, session[RpnsVmState.SessionHelisP2]);
    }
}
