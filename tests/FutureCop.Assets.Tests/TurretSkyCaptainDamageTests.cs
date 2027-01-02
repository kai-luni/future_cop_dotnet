using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The Sky Captain damage regression: a linked type-8 gun turret's type-2 direct shot that reaches the Sky
/// Captain drone damages it through the production frame. Retail's region pass offers every
/// D_800A8F90 member to a projectile's pair (func_800623FC -> func_800620D8:99-100); the drone is
/// a normal member of that table, so the contact reaches func_800357C0's message 11, falls to
/// func_80032F3C and gEntityBaseHandler, and gApplyEntityBaseDamage subtracts the projectile's
/// +0x1A from +0x1C (8002AA1C.c:95-103). The port keeps the drone's target block outside
/// <see cref="EntityWorld.Active"/> in <see cref="EntityWorld.ExtraRadialRecipients"/>, and
/// <see cref="LevelEnemyFire"/> must offer those entries to its shots like the radial walk does.
/// The tests only arrange positions and run <see cref="LevelScene.AdvanceSoloFrame"/>; the hit is
/// never injected.
/// </summary>
public sealed class TurretSkyCaptainDamageTests
{
    /// <summary>CONFT type-8 record on the player's team (1); its slot (key 3, type-2 direct shot,
    /// damage 100) searches class 4 value 2: the enemy team, which the Sky Captain drone
    /// (type 0x25, record 287, team 2, 750 health) belongs to.</summary>
    private const int OwnTurretRecord = 26;

    private const int SkyCaptainRecord = 287;

    private static LevelScene CreateScene()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        // Keep the ambient CONFT spawn wave out of the scenario: only the turret under test spawns.
        var spawner = scene.CsacSpawner!;
        spawner.GatePredicate = (slot, _) => slot.Record.Id == OwnTurretRecord;
        return scene;
    }

    private static void Frame(LevelScene scene) => scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

    /// <summary>Shots the turret's slot fired so far, from the fire-tail ammo gate (8005F6E8.c:427-429).</summary>
    private static int FiredCount(LinkedTurretPlacement linked) =>
        unchecked((short)linked.Slot.Definition!.W02) - linked.Slot.AmmoGate20;

    /// <summary>Pins the drone body a short way ahead of the live muzzle along the turret's forward
    /// row, optionally offset <paramref name="lateral"/> units sideways in the ground plane.</summary>
    private static void PinDroneAheadOfMuzzle(LevelScene scene, LinkedTurretPlacement linked, int distance, int lateral = 0)
    {
        var drone = scene.SkyCaptain!.Drone!;
        var muzzle = linked.ReferenceVertex;
        int fx = linked.TurretPose.W[6], fz = linked.TurretPose.W[8];
        int lx = fz, lz = -fx;
        drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = muzzle.X + (fx * distance >> 16) + (lx * lateral >> 16);
        drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = muzzle.Y;
        drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = muzzle.Z + (fz * distance >> 16) + (lz * lateral >> 16);
    }

    /// <summary>
    /// The two pair gates LevelEnemyFire.DeliverContacts runs for the bolt in flight against the
    /// drone's live pair coordinate: the coarse gate (<see cref="EntityPairCollision.ReachesPartTest"/>)
    /// and, with the bolt's own model box at its current position, the part mask
    /// (<see cref="EntityPairCollision.PartHitMask"/>). False when no single bolt is in flight.
    /// </summary>
    private static bool ShotGates(LevelScene scene, SkyCaptainTarget target, out bool coarse, out uint mask)
    {
        var fire = scene.EnemyFire!;
        if (fire.ShotCount != 1)
        {
            coarse = false;
            mask = 0;
            return false;
        }
        var bolt = fire.ShotViews[0];
        var boltCoord = CollisionCoord.FromModel(bolt.X, bolt.Y, bolt.Z, scene.ModelById(bolt.ModelId)!,
            basis: ShotMotion.FlightBasis(new[] { bolt.DirX, bolt.DirY, bolt.DirZ }));
        var pair = target.PairCoord!.Value;
        coarse = EntityPairCollision.ReachesPartTest(pair, boltCoord);
        mask = coarse ? EntityPairCollision.PartHitMask(pair, boltCoord) : 0;
        return true;
    }

    /// <summary>
    /// The coarse-gate-only frame and the first contact frame of the direct-shot trajectory below.
    /// The matched original run (QEMU, unchanged PS1 units at 76bbd148, inputs
    /// regenerated from this test's loop; todo 183) covered the trajectory of the Captain's former own
    /// generator: coarse gate with mask 0 at frame 175, first contact at 176 (mask 0x80004000,
    /// 750 -> 650). Todo 246 moved the Captain's patrol draws onto the level's one primary stream, so
    /// the drone moves differently between the pins and the turret fires earlier: on this trajectory
    /// the ported pair code (gTestEntityPairCollision.c:91-100) passes the coarse gate with mask 0 at
    /// frames 74-76 and 98-99 and first accepts at 100. Both frames were re-run in QEMU (todo 260,
    /// <c>obj/todo260-qemu</c>, inputs regenerated from this test's loop, unchanged PS1 units at
    /// 76bbd148, ALL_CASES_PASS): case F at frame 99 gives coarse=1 with partMask 0 and no message 11
    /// (hp stays 750), and case U at the frame-100 sample gives bolt mask 0x80004000 with hp
    /// 750 -> 650, so the original agrees with both pins.
    /// </summary>
    private const int CoarseOnlyFrame = 99, ContactFrame = 100;

    [ConftFact]
    public void OwnTurretDirectShotDamagesTheSkyCaptainItTargets()
    {
        var scene = CreateScene();
        var sky = scene.SkyCaptain!;
        var target = sky.Target!;
        var drone = sky.Drone!;
        Assert.Equal(SkyCaptainRecord, sky.Record!.Id);
        Assert.Equal(SkyCaptainSystem.SkyCaptainType, sky.Record.Type);
        Assert.NotEqual(scene.Objectives!.Score.PlayerTeams[0], sky.Team);

        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(OwnTurretRecord, CsacUnitSpawner.CommandQueueBurst, 1));
        Frame(scene);
        var turret = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == OwnTurretRecord));
        var linked = Assert.IsType<LinkedTurretPlacement>(turret.LinkedTurret);
        Assert.Equal(scene.Objectives.Score.PlayerTeams[0], turret.Team);
        var definition = linked.Slot.Definition!;
        Assert.Equal(2, definition.Type);
        Assert.Equal(100, definition.W0C);

        short start = target.Health;
        // Round word 0 of a fresh session (gGameMain.c:207): record health 1000 - ((7 - 0) >> 1) * (1000 >> 2)
        // (gInitStrategicDrone.c:184-187); 750 at the former fixed strategy level 4.
        Assert.Equal(250, start);
        int firedAtStart = FiredCount(linked);
        bool targetAcquired = false;

        // The turret acquires the drone through its scheduler, turns, and fires; the bolt has to
        // fly from the muzzle to the drone's pair volume on its own (0x8000 ahead of the muzzle,
        // beyond the volume's reach at the spawn frame).
        bool boltInFlight = false;
        int contactFrame = -1;
        bool coarseOnlyFrameCoarse = false;
        uint coarseOnlyFrameMask = 1;
        for (int frame = 0; frame < 900 && target.Health == start; frame++)
        {
            PinDroneAheadOfMuzzle(scene, linked, 0x8000);
            Frame(scene);
            boltInFlight |= scene.EnemyFire!.ShotCount > 0 && target.Health == start;
            targetAcquired |= linked.TargetId == sky.Record.Id;
            if (target.Health != start) contactFrame = frame;
            else if (frame == CoarseOnlyFrame) ShotGates(scene, target, out coarseOnlyFrameCoarse, out coarseOnlyFrameMask);
        }

        Assert.True(targetAcquired, "the turret never acquired the Sky Captain");
        Assert.True(FiredCount(linked) > firedAtStart, "the turret never fired at the Sky Captain");
        Assert.True(boltInFlight, "no bolt was ever in flight before the contact");
        // One contact of the key-3 shot: the weapon's +0x0C damage (100) leaves +0x1C.
        Assert.Equal(start - 100, target.Health);
        // The pair code passes the coarse gate at the bolt's position of the frame before the contact
        // with part mask 0 and exchanges no message 11 there; the next frame is the first position it
        // accepts. The port's first contact must be that frame, not the coarse gate's frame.
        Assert.True(coarseOnlyFrameCoarse, $"the bolt's frame-{CoarseOnlyFrame} position no longer passes the coarse gate; re-run the probe");
        Assert.Equal(0u, coarseOnlyFrameMask);
        Assert.Equal(ContactFrame, contactFrame);
        Assert.Equal(target.Health, (short)drone.Body.F1C);
        Assert.True((target.Flags & LiveEntity.DamagedFlag) != 0, "the base damage flag 0x02000000 was not set");
    }

    /// <summary>Distance of <paramref name="p"/> from the ray through <paramref name="o"/> along <paramref name="d"/>.</summary>
    private static double LineDistance((int X, int Y, int Z) o, (int X, int Y, int Z) d, (int X, int Y, int Z) p)
    {
        double n = Math.Sqrt((double)d.X * d.X + (double)d.Y * d.Y + (double)d.Z * d.Z);
        double ux = d.X / n, uy = d.Y / n, uz = d.Z / n;
        double vx = p.X - o.X, vy = p.Y - o.Y, vz = p.Z - o.Z;
        double t = vx * ux + vy * uy + vz * uz;
        double ex = vx - t * ux, ey = vy - t * uy, ez = vz - t * uz;
        return Math.Sqrt(ex * ex + ey * ey + ez * ez);
    }

    /// <summary>
    /// The type-2 fire path aims at the target's obj+0x5C (gFireEntityWeapon.c:254-256,
    /// gSolveLeadDirection on <c>s1 + 0x5C</c>), and the drone's +0x5C is the basis-transformed 3DBB
    /// frame centre every drone tick stores last (gUpdateStrategicDrone.c:233 ->
    /// gUpdateHoverEnemy.c:381-384), not the body position +0x50. Aiming at +0x50 put the bolt
    /// about 2900 units above the pair centre at closest approach, a trajectory the matched original
    /// pair code (gTestEntityPairCollision.c:94) rejects. The candidate the turret searches must
    /// therefore carry the pair centre, and the bolt fired through the production frame must fly at it.
    /// </summary>
    [ConftFact]
    public void OwnTurretAimsItsDirectShotAtTheSkyCaptainPairCentre()
    {
        var scene = CreateScene();
        var sky = scene.SkyCaptain!;
        var target = sky.Target!;
        var drone = sky.Drone!;
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(OwnTurretRecord, CsacUnitSpawner.CommandQueueBurst, 1));
        Frame(scene);
        var turret = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == OwnTurretRecord));
        var linked = Assert.IsType<LinkedTurretPlacement>(turret.LinkedTurret);
        var fire = scene.EnemyFire!;
        int firedAtStart = FiredCount(linked);

        int frame;
        for (frame = 0; frame < 900 && fire.ShotCount == 0; frame++)
        {
            PinDroneAheadOfMuzzle(scene, linked, 0x8000);
            Frame(scene);
        }
        Assert.True(FiredCount(linked) > firedAtStart, "the turret never fired");
        Assert.Equal(SkyCaptainRecord, linked.TargetId);
        var bolt = Assert.Single(fire.ShotViews);

        // The searched candidate: +0x50 stays the body position, +0x5C is the live pair centre.
        var centre = target.PairCoord!.Value;
        var candidate = Assert.Single(scene.ArmyAttackWorld!.Entities.Where(e => e.Id == SkyCaptainRecord));
        Assert.Equal((drone.Body.Pos[0], drone.Body.Pos[1], drone.Body.Pos[2]),
            (candidate.PositionX, candidate.PositionY, candidate.PositionZ));
        Assert.Equal((centre.X, centre.Y, centre.Z), (candidate.Vec5CX, candidate.Vec5CY, candidate.Vec5CZ));

        // The fired bolt's line passes the pair centre, not the body origin it used to aim at.
        var origin = (bolt.X, bolt.Y, bolt.Z);
        var dir = (bolt.DirX, bolt.DirY, bolt.DirZ);
        double toCentre = LineDistance(origin, dir, (centre.X, centre.Y, centre.Z));
        double toBody = LineDistance(origin, dir, (drone.Body.Pos[0], drone.Body.Pos[1], drone.Body.Pos[2]));
        Assert.True(toCentre < 1024, $"bolt line misses the +0x5C pair centre by {toCentre:F0}");
        Assert.True(toCentre < toBody, $"bolt line is nearer the +0x50 body ({toBody:F0}) than the centre ({toCentre:F0})");
    }

    [ConftFact]
    public void OwnTurretShotInFlightDoesNotDamageAGroundedCorpse()
    {
        var scene = CreateScene();
        var sky = scene.SkyCaptain!;
        var target = sky.Target!;
        var drone = sky.Drone!;
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(OwnTurretRecord, CsacUnitSpawner.CommandQueueBurst, 1));
        Frame(scene);
        var turret = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == OwnTurretRecord));
        var linked = Assert.IsType<LinkedTurretPlacement>(turret.LinkedTurret);
        var fire = scene.EnemyFire!;

        short start = target.Health;
        int firedAtStart = FiredCount(linked);

        // Phase 1: the drone holds 0x8000 ahead of the muzzle, far enough that a fired bolt is
        // still in flight at the end of its spawn frame.
        int frame;
        for (frame = 0; frame < 900 && fire.ShotCount == 0; frame++)
        {
            PinDroneAheadOfMuzzle(scene, linked, 0x8000);
            Frame(scene);
        }
        Assert.True(FiredCount(linked) > firedAtStart, "the turret never fired");
        Assert.True(fire.ShotCount > 0, "no bolt was in flight after the firing frame");
        Assert.Equal(start, target.Health);

        // Phase 2: the drone is a grounded corpse (+0xFA == 5) before the bolt arrives. Retail's
        // corpse carries flag 4 and never enters the pair pass (80062C3C.c / 80062874.c); the
        // port answers with a null pair coordinate (SkyCaptainTarget.PairCoord).
        drone.Body.FA = 5;
        short corpseHealth = target.Health;
        for (; frame < 1200; frame++)
        {
            PinDroneAheadOfMuzzle(scene, linked, 0x8000);
            Frame(scene);
        }

        Assert.False(sky.Visible);
        Assert.Null(target.PairCoord);
        Assert.Equal(corpseHealth, target.Health);
        Assert.Equal(0u, target.Flags & LiveEntity.DamagedFlag);
    }

    /// <summary>Lateral drone offset of the between-parts rejection control below.</summary>
    private const int BetweenPartsLateral = 1000;

    /// <summary>
    /// Todo 183 rejection control: gTestEntityPairCollision only exchanges message 11 when
    /// gTestPartPairHit returns a non-zero mask after the coarse gate (gTestEntityPairCollision.c:91-100;
    /// QEMU case F, frames 185-190 of the unadjusted scan). The drone pinned beside the turret's
    /// forward row puts the bolt on a course that passes the coarse gate between the drone's parts;
    /// the contact pass must leave the drone untouched for the whole flight.
    /// </summary>
    /// <remarks>
    /// Scenario input moved twice. Todo 256: the offset was 3000, the course QEMU case F checked. The
    /// turret then aimed at the Captain's previous-frame +0x5C because the Captain ticked after the
    /// whole registry walk. Retail ticks the Captain at its D_8009FA40 chain position, before every
    /// unit spawned later (gAppendEntityToList.c, gBroadcastEntityMessage.c:47-53), so the turret's
    /// gUpdatePropTick aim reads this frame's centre, and at 3000 the bolt made a real contact
    /// (750 -> 650); 3500 restored a between-parts course. Todo 246 then moved the Captain's patrol
    /// draws onto the level's one primary stream: from 1750 to 5000 and at every negative offset down
    /// to -3500 the bolt no longer reaches the coarse gate, at 750 and 1250 it hits, and at 1000 it
    /// passes the coarse gate on six frames, all with mask 0. Those part masks come from the matched
    /// pair code (gTestEntityPairCollision.c:91-100), not a new QEMU run.
    /// </remarks>
    [ConftFact]
    public void OwnTurretShotThatPassesTheCoarseGateBetweenTheDronePartsDoesNotDamageIt()
    {
        var scene = CreateScene();
        var target = scene.SkyCaptain!.Target!;
        var spawner = scene.CsacSpawner!;
        Assert.True(spawner.ApplyCommandById(OwnTurretRecord, CsacUnitSpawner.CommandQueueBurst, 1));
        Frame(scene);
        var turret = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == OwnTurretRecord));
        var linked = Assert.IsType<LinkedTurretPlacement>(turret.LinkedTurret);
        var fire = scene.EnemyFire!;

        short start = target.Health;
        int frame;
        for (frame = 0; frame < 900 && fire.ShotCount == 0; frame++)
        {
            PinDroneAheadOfMuzzle(scene, linked, 0x8000, BetweenPartsLateral);
            Frame(scene);
        }
        Assert.True(FiredCount(linked) > 0, "the turret never fired");
        Assert.True(fire.ShotCount > 0, "no bolt was in flight after the firing frame");

        int coarseFrames = 0;
        for (; frame < 1200 && fire.ShotCount > 0; frame++)
        {
            PinDroneAheadOfMuzzle(scene, linked, 0x8000, BetweenPartsLateral);
            Frame(scene);
            if (!ShotGates(scene, target, out bool coarse, out uint mask)) continue;
            if (!coarse) continue;
            coarseFrames++;
            Assert.Equal(0u, mask);
        }

        Assert.True(coarseFrames > 0, "the bolt never reached the part test; the control proves nothing");
        Assert.Equal(0, fire.ShotCount);
        Assert.Equal(start, target.Health);
        Assert.Equal(0u, target.Flags & LiveEntity.DamagedFlag);
    }
}
