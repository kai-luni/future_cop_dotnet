using System.Buffers.Binary;
using System.Globalization;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 60: the coarse collision centre of a moving CSAC target (obj+0x5C) is the live matrix
/// applied to the selected 3DBB frame centre, refreshed where the retail mover writes it
/// (gUpdateHoverEnemy.c:383-384, gUpdateFallMotion.c:121-122, gStepPathMover.c:254-255), while the
/// model-part pose keeps the world origin obj+0x50 as its translation.
/// </summary>
public sealed class MovingCollisionCenterTests
{
    // The retail CONFT model of the type-9 flyer (Csac 6): its first 3DBB frame centre is nonzero,
    // which is what the coarse pass reads before the model-part test.
    private const int FlyerModelId = 42;

    [ConftFact]
    public void CsacHoverCenterMatchesTheRetailGteAtSpawnAndAfterEveryTick()
    {
        var expected = ReadVectors();
        var models = ReadModels();
        var model = models[FlyerModelId];

        // The C run feeds the same first 3DBB record, so this pins the frame the centre comes from.
        Assert.Equal(expected["mcenter_frame42"], model.FrameBounds[0].Select(v => (int)v));

        var registry = new MapObjectRegistry { GroundHeight = _ => 0x8000 };
        registry.InitMissionSpawnState();
        registry.LiveObjects.Allocate();
        var spawner = new CsacUnitSpawner(registry, new RetailRandom(0x457)) { ResolveModel = id => models[id] };
        var rec = MakeFlyerRecord(6, team: 2, modelId: FlyerModelId, 0x127E00, 0, 0xD03FE,
            speedRaw: 2457, turnRate: 0x1400, lowBand: 0x333, midBand: 0x399, highBand: 0x400,
            state: 1, flags: 0x00, spreadX: 0x7000, spreadZ: 0x7800);
        var slot = spawner.Register(rec, new CsacSpawnerParameters(-10, 4, 1, 4))!;
        var unit = spawner.TrySpawn(slot, 1)!;

        // gInitHoverEnemy writes nothing at obj+0x5C (the C run prints the zero it leaves there), so
        // the first hover tick owns the store; the port holds the same transform from spawn on.
        // mcenter_flyer6_spawn_transform is that store: gGteLoadMatrix on the live basis, then
        // gGteTransformVerticesWide of the selected 3DBB record into obj+0x5C.
        AssertRow(expected, "mcenter_flyer6_spawn", unit.X, unit.Y, unit.Z);
        var spawnCentre = AssertCentreRow(expected, "mcenter_flyer6_spawn_transform", unit);
        Assert.Equal((unit.X, unit.Y, unit.Z),
            (spawnCentre.PartPose!.Value.Matrix.Tx, spawnCentre.PartPose.Value.Matrix.Ty, spawnCentre.PartPose.Value.Matrix.Tz));
        Assert.Equal(0, spawnCentre.PartPose.Value.Frame);
        Assert.NotEqual((unit.X, unit.Y, unit.Z), (spawnCentre.X, spawnCentre.Y, spawnCentre.Z));

        for (int t = 1; t <= 6; t++)
        {
            registry.BroadcastMessage6(8);
            if (t is not (1 or 6)) continue;
            string key = t == 1 ? "mcenter_flyer6_t1" : "mcenter_flyer6_t6";
            AssertRow(expected, key, unit.X, unit.Y, unit.Z);
            var centre = AssertCentreRow(expected, key, unit);
            Assert.Equal((unit.X, unit.Y, unit.Z),
                (centre.PartPose!.Value.Matrix.Tx, centre.PartPose.Value.Matrix.Ty, centre.PartPose.Value.Matrix.Tz));
        }
    }

    [ConftFact]
    public void RetailMovingTargetBoundaryShotDecidesOnTheTransformedCenter()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!)
        {
            EnableCsacSpawner = true,
        };
        scene.EnableMechMovement();
        scene.EnableFiring();
        Assert.True(scene.CsacSpawner!.ApplyCommandById(6, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSkyCaptain(0);
        var unit = Assert.Single(scene.CsacSpawner.SpawnedUnits.Where(u => u.SourceSlot.Record.Id == 6));
        // Production scene: after spawn the coarse centre is the live matrix applied to the retail
        // frame centre (gUpdateHoverEnemy.c:383-384), while the model-part pose keeps obj+0x50.
        AssertCentreIsTheTransformedFrameCentre(scene, unit);
        var coord = unit.Coord!.Value;
        // The pre-#60 port value: the same shot must miss it, so the pair asserts below fail
        // whenever the centre goes back to the origin.
        var originOnly = coord with { X = unit.X, Y = unit.Y, Z = unit.Z };

        var shot = FireShot(scene, coord);
        short health = unit.Health;
        // Park the shot one unit inside the coarse height box of the transformed centre, on the side
        // where substituting the world origin pushes it out of the box.
        var shotCoord = PlaceShot(shot, coord, originOnly);
        Assert.True(EntityPairCollision.ReachesPartTest(coord, shotCoord),
            $"transformed centre {Describe(coord)} misses the shot {Describe(shotCoord)}");
        Assert.False(EntityPairCollision.ReachesPartTest(originOnly, shotCoord),
            $"origin-only centre {Describe(originOnly)} reaches the same shot {Describe(shotCoord)}");
        Assert.NotEqual(0u, EntityPairCollision.PartHitMask(coord, shotCoord));

        scene.AdvanceSoloFrame(0, 0, 0, Game.Mech.AnalogPad.Digital);
        Assert.True(unit.Health < health, $"the pair pass left health at {unit.Health} (started at {health}).");

        // The hover tick refreshes the same pair while the unit moves and turns.
        scene.AdvanceSkyCaptain(RetailClock.LocomotionTicks);
        AssertCentreIsTheTransformedFrameCentre(scene, unit);
    }

    [ConftFact]
    public void RetailMovingTargetCoarsePassPartMissLeavesHealthAndShotIntact()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!)
        {
            EnableCsacSpawner = true,
        };
        scene.EnableMechMovement();
        scene.EnableFiring();
        Assert.True(scene.CsacSpawner!.ApplyCommandById(6, CsacUnitSpawner.CommandQueueBurst, 1));
        scene.AdvanceSkyCaptain(0);
        var unit = Assert.Single(scene.CsacSpawner.SpawnedUnits.Where(u => u.SourceSlot.Record.Id == 6));
        var coord = unit.Coord!.Value;

        var shot = FireShot(scene, coord);
        short health = unit.Health;
        // Inside the coarse Width but outside the X/Z part extents: the same centre passes the pair
        // test and still fails the model-part test, so the outcome above is not a coarse-only hit.
        var box = scene.ModelById(unit.ModelId)!.FrameBounds[0];
        shot.Position[0] = coord.X + ((box[3] + 20) << 4);
        shot.Position[1] = coord.Y - (box[1] << 4);
        shot.Position[2] = coord.Z - (box[2] << 4);
        var shotCoord = ShotCoord(shot);
        Assert.True(EntityPairCollision.ReachesPartTest(coord, shotCoord),
            $"coarse pass expected for {Describe(coord)} and {Describe(shotCoord)}");
        Assert.Equal(0u, EntityPairCollision.PartHitMask(coord, shotCoord));

        scene.AdvanceSoloFrame(0, 0, 0, Game.Mech.AnalogPad.Digital);
        Assert.Equal(health, unit.Health);
        Assert.Contains(shot, scene.Weapons!.Shots);
    }

    /// <summary>
    /// Asserts the live coarse centre of <paramref name="unit"/> against the GTE pair the C run of
    /// <c>gUpdateHoverEnemy</c> (800324E0.c:382-384) executes with its own basis and frame, and that
    /// the model-part pose translation stays the world origin obj+0x50.
    /// </summary>
    private static void AssertCentreIsTheTransformedFrameCentre(LevelScene scene, SpawnedCsacUnit unit)
    {
        var coord = unit.CollisionCoordOf();
        Assert.Equal((unit.X, unit.Y, unit.Z),
            (coord.PartPose!.Value.Matrix.Tx, coord.PartPose.Value.Matrix.Ty, coord.PartPose.Value.Matrix.Tz));
        var basis = new int[9];
        unit.FillBasis(basis);
        var frame = scene.ModelById(unit.ModelId)!.FrameBounds[unit.Animation?.Frame ?? 0];
        var (cx, cy, cz) = Gte.TransformWorld(
            Gte.Load(new Gte.Mat(basis, unit.X, unit.Y, unit.Z)), frame[0], frame[1], frame[2]);
        Assert.Equal((cx, cy, cz), (coord.X, coord.Y, coord.Z));
        Assert.NotEqual((unit.X, unit.Y, unit.Z), (cx, cy, cz));
    }

    /// <summary>Fires the pad's primary weapon and returns the live shot the scene's pair pass reads.</summary>
    private static Shot FireShot(LevelScene scene, CollisionCoord coord)
    {
        var walker = scene.Walker!;
        walker.X = coord.X - 0xE000;
        walker.Y = coord.Y;
        walker.Z = coord.Z;
        walker.Angle = 0x400; // +X, from inside the map's walker bounds
        walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
        walker.AxisX = 0x10000;
        scene.AdvanceWalker(0, 0, Game.Mech.AnalogPad.Digital);
        scene.HeldPadWord = 0x00400000u;
        scene.AdvanceWalker(1, 0, Game.Mech.AnalogPad.Digital);
        scene.HeldPadWord = 0;
        return Assert.Single(scene.Weapons!.Shots);
    }

    /// <summary>
    /// Places <paramref name="shot"/> on the coarse height boundary of <paramref name="centre"/> and
    /// returns the coordinate the scene's pair pass builds for it.
    /// </summary>
    private static CollisionCoord PlaceShot(Shot shot, CollisionCoord centre, CollisionCoord originOnly)
    {
        // The shot's own frame centre offsets its coarse coordinate, so measure that offset once and
        // park the transformed shot point exactly one unit inside the shared height box of
        // <paramref name="centre"/>, on the side the world origin is not on.
        var own = ShotCoord(shot);
        int sign = Math.Sign(centre.Y - originOnly.Y);
        int edge = ((centre.Height + own.Height) << 4) - 1;
        // The GTE load shifts the translation right by four, so the coarse coordinate snaps to the
        // model grid; correct the position by the residual until the pair point lands on it.
        int targetX = centre.X, targetY = centre.Y + (sign * edge), targetZ = centre.Z;
        for (int i = 0; i < 4; i++)
        {
            var got = ShotCoord(shot);
            if (got.X == targetX && got.Y == targetY && got.Z == targetZ) break;
            shot.Position[0] += targetX - got.X;
            shot.Position[1] += targetY - got.Y;
            shot.Position[2] += targetZ - got.Z;
        }
        // The snapped coordinate can land on the far side of the box by one grid step; walk back
        // towards the centre until the pair point is inside it again.
        for (int i = 0; i < 64 && !EntityPairCollision.ReachesPartTest(centre, ShotCoord(shot)); i++)
            shot.Position[1] -= sign;
        return ShotCoord(shot);
    }

    /// <summary>The coordinate the scene's pair pass builds for a live shot (LevelScene.cs:1985).</summary>
    private static CollisionCoord ShotCoord(Shot shot) =>
        CollisionCoord.FromModel(shot.X, shot.Y, shot.Z, shot.Model,
            basis: ShotMotion.FlightBasis(shot.Direction));

    private static string Describe(CollisionCoord c) =>
        $"({c.X},{c.Y},{c.Z} r{c.Radius} h{c.Height} w{c.Width})";

    private static void AssertRow(Dictionary<string, int[]> expected, string key, int x, int y, int z) =>
        Assert.Equal(expected[key][1..4], new[] { x, y, z });

    private static CollisionCoord AssertCentreRow(Dictionary<string, int[]> expected, string key, SpawnedCsacUnit unit)
    {
        var coord = unit.CollisionCoordOf();
        Assert.Equal(expected[key][1..4], new[] { unit.X, unit.Y, unit.Z });
        Assert.Equal(expected[key][4..7], new[] { coord.X, coord.Y, coord.Z });
        return coord;
    }

    private static Dictionary<int, Model> ReadModels()
    {
        var file = new MisFile(LevelSceneRetirementTests.FindMission()!);
        return file.Models.ToDictionary(m => m.Id);
    }

    private static Dictionary<string, int[]> ReadVectors()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "golden", "unit-movers.vectors");
        return File.ReadLines(path)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .ToDictionary(f => f[0], f => f[1..].Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray());
    }

    private static EntityRecord MakeFlyerRecord(
        int id, int team, int modelId, int x, int y, int z,
        short speedRaw, ushort turnRate, short lowBand, short midBand, short highBand,
        byte state = 1, byte flags = 0, short spreadX = 0x2000, short spreadZ = 0x2000)
    {
        var s = new byte[0x54];
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(0x00), (ushort)id);
        s[0x04] = BuildOrderSpawner.AircraftEntityType;
        BinaryPrimitives.WriteInt32LittleEndian(s.AsSpan(0x08), x);
        BinaryPrimitives.WriteInt32LittleEndian(s.AsSpan(0x0C), y);
        BinaryPrimitives.WriteInt32LittleEndian(s.AsSpan(0x10), z);
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(0x18), 0x100);
        s[0x1C] = (byte)team;
        s[0x38] = state;
        s[0x39] = flags;
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(0x3C), 0x200);
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x3E), lowBand);
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x40), midBand);
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x42), highBand);
        BinaryPrimitives.WriteUInt16LittleEndian(s.AsSpan(0x44), turnRate);
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x46), speedRaw);
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x48), spreadZ);
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x4A), spreadX);
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x4C), 5120);
        BinaryPrimitives.WriteInt16LittleEndian(s.AsSpan(0x4E), 1280);
        return new EntityRecord(id, BuildOrderSpawner.AircraftEntityType, x, y, z, 0, 0x100, team,
            EntityContainer.Csac, 0, 0, s, new[] { 0, 0, 0 },
            new[] { new ResourceReference("Cobj", modelId) });
    }
}
