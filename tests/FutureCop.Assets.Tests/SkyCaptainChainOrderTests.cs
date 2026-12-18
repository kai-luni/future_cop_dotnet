using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 256: retail ticks the Sky Captain at its place in the entity chain. gAllocAndLinkEntity
/// (func_8004D3FC) appends every new entity to D_8009FA40 (gAppendEntityToList.c), the cull keeps the
/// chain order in D_800A8F90 and gBroadcastEntityMessage (gBroadcastEntityMessage.c:47-53,
/// gRunSoloSessionFrame.c:180) walks it in that order. The Captain is spawned at load from its own Cact
/// request (CONFT Cact 287, func_800357C0 message 2), so the entries placed before it tick first and
/// every unit a Csac spawner creates later (gRunSoloSessionFrame.c:210) ticks after it - and reads the
/// drone state (+0x50, +0x5C) that this frame's Captain tick wrote. The tests run the production frame
/// (<see cref="LevelScene.AdvanceSoloFrame"/>) with a unit the spawner creates at run time; the order is
/// only observed, never arranged.
/// </summary>
public sealed class SkyCaptainChainOrderTests
{
    /// <summary>CONFT type-8 turret on the player's team; its slot searches class 4 value 2, the
    /// Captain's team (see <see cref="TurretSkyCaptainDamageTests"/>).</summary>
    private const int OwnTurretRecord = 26;
    private const int SkyCaptainRecord = 287;

    private static LevelScene CreateScene()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        // Only the turret under test spawns; the ambient CONFT wave stays out of the scenario.
        scene.CsacSpawner!.GatePredicate = (slot, _) => slot.Record.Id == OwnTurretRecord;
        return scene;
    }

    private static void Frame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

    private static SpawnedCsacUnit SpawnTurret(LevelScene scene)
    {
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(OwnTurretRecord, CsacUnitSpawner.CommandQueueBurst, 1));
        Frame(scene);
        return Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == OwnTurretRecord));
    }

    /// <summary>Holds the drone a short way ahead of the turret muzzle, inside its search range.</summary>
    private static void PinDroneAheadOfMuzzle(LevelScene scene, LinkedTurretPlacement linked)
    {
        var drone = scene.SkyCaptain!.Drone!;
        var muzzle = linked.ReferenceVertex;
        int fx = linked.TurretPose.W[6], fz = linked.TurretPose.W[8];
        drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = muzzle.X + (fx * 0x8000 >> 16);
        drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = muzzle.Y;
        drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = muzzle.Z + (fz * 0x8000 >> 16);
    }

    /// <summary>
    /// Acceptance 1: in frames where the Captain moves, the runtime-spawned turret's message 6 reads
    /// the Captain position (+0x50) and frame centre (+0x5C) written by that frame's Captain tick, not
    /// the previous frame's.
    /// </summary>
    [ConftFact]
    public void RuntimeSpawnedUnitReadsTheCaptainStateOfThisFramesTick()
    {
        var scene = CreateScene();
        var sky = scene.SkyCaptain!;
        Assert.Equal(SkyCaptainRecord, sky.Record!.Id);
        var drone = sky.Drone!;
        var turret = SpawnTurret(scene);
        var linked = Assert.IsType<LinkedTurretPlacement>(turret.LinkedTurret);
        var candidate = Assert.Single(scene.ArmyAttackWorld!.Entities.Where(e => e.Id == SkyCaptainRecord));

        // What the turret's message 6 sees: the Captain candidate at the moment the walk reaches it.
        (int X, int Y, int Z, int CX, int CY, int CZ)? seen = null;
        scene.ObjectRegistry.LiveObjects.DeliveryTrace = entry =>
        {
            if (ReferenceEquals(entry, turret))
                seen = (candidate.PositionX, candidate.PositionY, candidate.PositionZ,
                    candidate.Vec5CX, candidate.Vec5CY, candidate.Vec5CZ);
        };

        int movedFrames = 0, targetedFrames = 0;
        for (int frame = 0; frame < 400 && movedFrames < 20; frame++)
        {
            PinDroneAheadOfMuzzle(scene, linked);
            var before = (drone.Body.Pos[0], drone.Body.Pos[1], drone.Body.Pos[2]);
            seen = null;
            Frame(scene);
            var after = (drone.Body.Pos[0], drone.Body.Pos[1], drone.Body.Pos[2]);
            Assert.NotNull(seen);
            if (ReferenceEquals(linked.Slot.Target18, candidate)) targetedFrames++;
            if (after == before) continue;
            movedFrames++;
            // Nothing after message 6 moves the drone, so its end-of-frame state is what its tick wrote.
            var centre = sky.Target!.PairCoord!.Value;
            Assert.Equal((after.Item1, after.Item2, after.Item3, centre.X, centre.Y, centre.Z), seen!.Value);
        }

        Assert.True(movedFrames >= 20, $"the Captain moved in only {movedFrames} frames");
        Assert.True(targetedFrames > 0, "the turret never held the Captain as its target");
    }

    /// <summary>
    /// Acceptance 2: inside one message 6 the load-placed registry entries tick first, then the Captain,
    /// then the unit the spawner created at run time.
    /// </summary>
    [ConftFact]
    public void Message6TicksLoadPlacedEntriesThenTheCaptainThenRuntimeUnits()
    {
        var scene = CreateScene();
        var sky = scene.SkyCaptain!;
        Assert.Equal(SkyCaptainRecord, sky.Record!.Id);
        var registry = scene.ObjectRegistry.LiveObjects;
        var loadPlaced = registry.Entries.Where(e => e.Id > 0).ToList();
        Assert.NotEmpty(loadPlaced); // CONFT: the type-10 lifts and placed props of the Cact walk
        var turret = SpawnTurret(scene);

        var order = new List<object>();
        registry.DeliveryTrace = order.Add;
        scene.SkyCaptainTickTrace = order.Add;
        Frame(scene);

        int captain = order.IndexOf(sky);
        Assert.True(captain >= 0, "the Captain did not tick in message 6");
        Assert.Equal(1, order.Count(o => ReferenceEquals(o, sky)));
        foreach (var entry in loadPlaced)
        {
            int at = order.IndexOf(entry);
            Assert.True(at >= 0 && at < captain, $"load-placed entry {entry.Id} ticked at {at}, the Captain at {captain}");
        }
        int unit = order.IndexOf(turret);
        Assert.True(unit > captain, $"runtime unit ticked at {unit}, the Captain at {captain}");
    }

    /// <summary>
    /// The split frame (gRunSessionFrame.c, message 6 in the same phase) keeps the same chain order:
    /// the host's 2 PLAYER COMPETITIVE entry drives <see cref="LevelScene.AdvanceSplitFrame"/>.
    /// </summary>
    [ConftFact]
    public void SplitFrameMessage6KeepsTheCaptainAtItsChainPosition()
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns: 3);
        var scene = flow.Level!;
        Assert.NotNull(scene.SecondPlayer);
        var sky = scene.SkyCaptain!;
        Assert.Equal(SkyCaptainRecord, sky.Record!.Id);
        var registry = scene.ObjectRegistry.LiveObjects;
        var loadPlaced = registry.Entries.Where(e => e.Id > 0).ToList();
        Assert.NotEmpty(loadPlaced);
        var spawner = scene.CsacSpawner!;
        spawner.GatePredicate = (slot, _) => slot.Record.Id == OwnTurretRecord;
        Assert.True(spawner.ApplyCommandById(OwnTurretRecord, CsacUnitSpawner.CommandQueueBurst, 1));
        SpawnedCsacUnit? turret = null;
        for (int f = 0; f < 10 && turret is null; f++)
        {
            flow.Advance(0.033);
            turret = spawner.SpawnedUnits.FirstOrDefault(u => u.RecordId == OwnTurretRecord);
        }
        Assert.NotNull(turret);

        var order = new List<object>();
        registry.DeliveryTrace = order.Add;
        scene.SkyCaptainTickTrace = order.Add;
        flow.Advance(0.033);

        int captain = order.IndexOf(sky);
        Assert.True(captain >= 0, "the Captain did not tick in the split frame's message 6");
        foreach (var entry in loadPlaced)
        {
            int at = order.IndexOf(entry);
            Assert.True(at >= 0 && at < captain, $"load-placed entry {entry.Id} ticked at {at}, the Captain at {captain}");
        }
        Assert.True(order.IndexOf(turret!) > captain, "the runtime unit ticked before the Captain");
    }
}
