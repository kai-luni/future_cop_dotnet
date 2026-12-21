using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The weapon-ray start point of func_8005F6E8 (Sky Captain damage residual). Both gTraceMapRay sites of the
/// fire dispatcher - the type-12 tracer clip at <c>8005F6E8.c:328</c> and the clear-line-of-sight
/// veto of the direct-shot branch at <c>:398</c> - are called as
/// <c>gTraceMapRay(pos, (u8 *)s1 + 0x5C, ..., 1)</c>, where <c>pos</c> is the muzzle written by
/// <c>gTransformPartVertex((u8 *)a1 + 0x28, a0-&gt;unk23, pos)</c> at <c>:191</c>. The port used to
/// start the same ray at the actor's <c>Vec5C</c> (its body/pair point), which moves the clear-LOS
/// decision and the tracer hit point by the barrel offset. These tests drive real frames only; the
/// scene's own bindings stay in place and the observation wrapper only records the arguments and
/// the verdict the production binding returned.
/// </summary>
public sealed class EnemyWeaponRayMuzzleTests
{
    /// <summary>One recorded func_800684AC call: the muzzle start, the actor's +0x5C and the target's +0x5C end.</summary>
    private sealed class RayTrace
    {
        public (int X, int Y, int Z) From { get; init; }
        public (int X, int Y, int Z) Body { get; init; }
        public (int X, int Y, int Z) To { get; init; }
        public int Result { get; init; }
    }

    /// <summary>
    /// Observes the map ray of the attack world: both ends as the C call receives them, plus the
    /// verdict of the untouched scene binding (MechCollision against the retail map).
    /// </summary>
    private static List<RayTrace> SpyOnTraceMapRay(EnemyWorld world)
    {
        var inner = world.OnTraceMapRay
            ?? throw new InvalidOperationException("the scene did not bind EnemyWorld.OnTraceMapRay");
        var traces = new List<RayTrace>();
        world.OnTraceMapRay = (actor, target, from) =>
        {
            int result = inner(actor, target, from);
            traces.Add(new RayTrace
            {
                From = from,
                Body = (actor.Vec5CX, actor.Vec5CY, actor.Vec5CZ),
                To = (target.Vec5CX, target.Vec5CY, target.Vec5CZ),
                Result = result,
            });
            return result;
        };
        return traces;
    }

    private static int RayResult(LevelMap map, (int X, int Y, int Z) from, (int X, int Y, int Z) to) =>
        MechCollision.Ray(map, new Vec3(from.X, from.Y, from.Z), new Vec3(to.X, to.Y, to.Z),
            floors: true, callerS1: unchecked((int)0x80000000)).Result;

    private static void Frame(LevelScene scene) =>
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);

    /// <summary>Shots the linked turret's slot fired so far, from the fire-tail ammo gate (8005F6E8.c:427-429).</summary>
    private static int FiredCount(LinkedTurretPlacement linked) =>
        unchecked((short)linked.Slot.Definition!.W02) - linked.Slot.AmmoGate20;

    /// <summary>Pins the drone body a fixed distance ahead of the turret's live muzzle (Sky Captain damage arrangement).</summary>
    private static void PinDroneAheadOfMuzzle(LevelScene scene, LinkedTurretPlacement linked, int distance)
    {
        var drone = scene.SkyCaptain!.Drone!;
        var muzzle = linked.ReferenceVertex;
        int fx = linked.TurretPose.W[6], fz = linked.TurretPose.W[8];
        drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = muzzle.X + (fx * distance >> 16);
        drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = muzzle.Y;
        drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = muzzle.Z + (fz * distance >> 16);
    }

    /// <summary>
    /// The turret-versus-drone scenario on retail PA/CONFT.MIS: CONFT type-8 record 26 (team 1, attack key 3,
    /// type 2) acquires the Sky Captain drone (record 287) and fires through
    /// <see cref="LevelScene.AdvanceSoloFrame"/>. On the frame the shot is requested, the map ray of
    /// <see cref="LevelScene"/>'s army world starts at the same muzzle <c>pos</c> that the
    /// func_8005E47C request carries (8005F6E8.c:191 -&gt; :398, :414) and ends at the candidate's
    /// +0x5C word published from the drone's live pair centre (8004E80C.c:113-134). The turret's own
    /// +0x5C (its gun frame vertex) is 2646 units away from that muzzle, so the old body-start ray
    /// traced a different segment.
    /// </summary>
    [ConftFact]
    public void Turret26FireRay_StartsAtTheMuzzleAndEndsAtTheDronePairCentre()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var spawner = scene.CsacSpawner!;
        spawner.GatePredicate = (slot, _) => slot.Record.Id == 26;
        var traces = SpyOnTraceMapRay(Assert.IsType<EnemyWorld>(scene.ArmyAttackWorld));
        Assert.True(spawner.ApplyCommandById(26, CsacUnitSpawner.CommandQueueBurst, 1));
        Frame(scene);
        var unit = Assert.Single(spawner.SpawnedUnits.Where(u => u.RecordId == 26));
        var linked = Assert.IsType<LinkedTurretPlacement>(unit.LinkedTurret);
        Assert.Equal(2, linked.Slot.Definition!.Type);
        var fire = scene.EnemyFire!;
        var sky = scene.SkyCaptain!;
        var target = sky.Target!;
        int firedAtStart = FiredCount(linked);

        RayTrace? firingRay = null;
        (int X, int Y, int Z) shotMuzzle = default;
        for (int frame = 0; frame < 600 && firingRay is null; frame++)
        {
            PinDroneAheadOfMuzzle(scene, linked, 0x8000);
            int shotsBefore = fire.Shots.Count;
            Frame(scene);
            if (fire.Shots.Count <= shotsBefore) continue;
            // The trace runs inside the same gFireEntityWeapon call that requests the shot, so the
            // last recorded ray of this frame is the clear-LOS test of the delivered shot.
            Assert.NotEmpty(traces);
            firingRay = traces[^1];
            var shot = fire.Shots[^1];
            shotMuzzle = (shot.MuzzleX, shot.MuzzleY, shot.MuzzleZ);
        }

        Assert.NotNull(firingRay);
        Assert.True(FiredCount(linked) > firedAtStart, "the turret never fired at the Sky Captain");
        // The start is the muzzle pos of :191 - the same triple the shot request carries - not the
        // actor's +0x5C body point.
        Assert.Equal(shotMuzzle, firingRay!.From);
        Assert.NotEqual(firingRay.Body, firingRay.From);
        // The far end is the target's +0x5C (the drone's pair centre), not the shooter's own word.
        Assert.Equal((target.PairCoord!.Value.X, target.PairCoord.Value.Y, target.PairCoord.Value.Z),
            firingRay.To);
        var candidate = Assert.Single(scene.ArmyAttackWorld!.Entities.Where(e => e.Id == sky.Record!.Id));
        Assert.Equal((candidate.Vec5CX, candidate.Vec5CY, candidate.Vec5CZ), firingRay.To);
        Assert.NotEqual(firingRay.Body, firingRay.To);
        // Clear line of sight from the barrel end: the production verdict let the shot through.
        Assert.Equal(0, firingRay.Result);
        // The far end is really the target's +0x5C: the production verdict equals the independent
        // muzzle -> +0x5C trace. The turret stands in the open here, so the same start traced toward
        // its own +0x5C is clear too and this arrangement cannot separate the two far ends; the wall
        // arrangement of ScenePath_FireRayStartsAtTheMuzzle_AndTheVerdictFollowsIt does.
        Assert.Equal(RayResult(scene.Map, firingRay.From, firingRay.To), firingRay.Result);
        Assert.True(FiredCount(linked) > firedAtStart);
    }

    /// <summary>
    /// A wall cell of retail PA/CONFT.MIS whose +Z face blocks a body-height ray while the -Z side is
    /// clear: the arrangement below pins the shooter's body 2048 units in front of that face.
    /// </summary>
    private static (Vec3 Origin, (int X, int Y, int Z) Face) FindZWall(LevelMap map)
    {
        const int span = 0x4000;
        int maxCellX = (map.Header.Height - 1) * 16 - 4;
        int maxCellZ = (map.Header.Width - 1) * 16 - 4;
        for (int cz = 8; cz < maxCellZ; cz += 2)
        {
            for (int cx = 8; cx < maxCellX; cx += 2)
            {
                int x = (cx << 13) + 0x1000;
                int z = (cz << 13) + 0x1000;
                int ground = LevelGround.Height(map, x, 0x100000, z, out _);
                int y = ground + 0x800;
                var origin = new Vec3(x, y, z);
                var blocked = new Vec3(x, y, z + span);
                if (MechCollision.Ray(map, origin, blocked, true, unchecked((int)0x80000000)) is not { Result: not 0, Hit: { } hit })
                    continue;
                if (MechCollision.Ray(map, origin, new Vec3(x, y, z - span), true, unchecked((int)0x80000000)).Result != 0)
                    continue;
                var face = (hit.X, hit.Y, hit.Z);
                return (origin, face);
            }
        }

        throw new InvalidOperationException("no +Z wall found on the retail map");
    }

    /// <summary>
    /// Retail CONFT drone 287's initialized body slot (key 7, type 12) acquires the real player
    /// and fires through the solo-frame scheduler. The fire-owner facing (+0x44) is the live third
    /// body-basis row (gInitHoverEnemy.c:267, read at 8005F6E8.c:238 and dotted at :303), so the
    /// walker is parked along the Captain's spawn heading (gInitHoverEnemy.c:262-267, -X/+Z on this
    /// seed) beyond the retail plateau cliff whose +Z face sits at z=532480 on CONFT.MIS, so the
    /// live basis row already points down the fire cone at it on the first frame and the production
    /// hover tick (800324E0.c:300-356) keeps it there, holding the aim inside the round-0 front cone (gInitStrategicDrone.c:141-147,
    /// 8005F6E8.c:309-319). The drone body is pinned in front of that face on each frame and the
    /// walker is held at its park point (it would otherwise fall to the plateau top, 13056, and
    /// leave the cone); the model-vertex muzzle (func_80017668) swings with the live basis and the
    /// model animation, so the first fire's muzzle ray clears the face to the target's +0x5C while
    /// the body-start ray is blocked by the face, and the next fire's muzzle ray is blocked.
    /// TargetMessage is recorded by EnemyWorld, but the scene's current target-message callback is
    /// a no-op, so this does not claim player damage.
    /// </summary>
    [ConftFact]
    public void CaptainType12_UsesMuzzleVerdictForTargetMessage()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var sky = scene.SkyCaptain!;
        var drone = sky.Drone!;
        var env = sky.AttackEnv;
        var slot = drone.BodySlot;
        Assert.Equal(287, sky.Record!.Id);
        Assert.Equal(7, slot.Definition!.Key);
        Assert.Equal(12, slot.Definition.Type);

        // Body pinned 2976 units in front of the plateau cliff face (z=532480) over the low plain;
        // walker held along the spawn heading, beyond the face and above the plateau top (13056).
        const int bodyX = 538624, bodyY = 12000, bodyZ = 529504;
        const int walkerX = 526336, walkerY = 14500, walkerZ = 538720;
        var walker = scene.Walker!;
        walker.X = walkerX; walker.Y = walkerY; walker.Z = walkerZ;
        walker.AxisX = walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
        scene.AttachWalker(walker);

        // Observe the unchanged production transform and map binding; neither result is substituted.
        var transform = env.TransformPartVertex!;
        AttackSlot? lastSlot = null;
        (int X, int Y, int Z) muzzle = default;
        env.TransformPartVertex = (s, a) =>
        {
            lastSlot = s;
            return muzzle = transform(s, a);
        };
        var traces = SpyOnTraceMapRay(env);
        var trace = env.OnTraceMapRay!;
        var samples = new List<(RayTrace Ray, (int X, int Y, int Z) Muzzle, EnemyEntity Target)>();
        env.OnTraceMapRay = (a, t, from) =>
        {
            int result = trace(a, t, from);
            if (ReferenceEquals(lastSlot, slot)) samples.Add((traces[^1], muzzle, t));
            return result;
        };

        for (int frame = 0; frame < 100 && samples.Count == 0; frame++)
        {
            drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = bodyX;
            drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = bodyY;
            drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = bodyZ;
            drone.Body.FA = 0;
            walker.X = walkerX; walker.Y = walkerY; walker.Z = walkerZ;
            walker.AxisX = walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
            Frame(scene);
        }

        var first = Assert.Single(samples);
        Assert.Single(env.TracerBeams);
        Assert.Equal(scene.Actor.Id, first.Target.Id);
        Assert.Same(first.Target, slot.Target18);
        Assert.Same(first.Target, Assert.Single(env.TargetMessages));
        Assert.Equal(first.Muzzle, first.Ray.From);
        Assert.NotEqual(first.Ray.Body, first.Ray.From);
        Assert.Equal(0, first.Ray.Result);
        Assert.Equal(0, RayResult(scene.Map, first.Muzzle, first.Ray.To));
        Assert.NotEqual(0, RayResult(scene.Map, first.Ray.Body, first.Ray.To));

        // Continue with the same unaltered production slot and bindings. When the next tracer is
        // blocked, it must not deliver another message to the player.
        for (int frame = 0; frame < 100 && samples.Count < 2; frame++)
        {
            drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = bodyX;
            drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = bodyY;
            drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = bodyZ;
            drone.Body.FA = 0;
            walker.X = walkerX; walker.Y = walkerY; walker.Z = walkerZ;
            walker.AxisX = walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
            Frame(scene);
        }
        Assert.Equal(2, samples.Count);
        Assert.Equal(2, env.TracerBeams.Count);
        var blocked = samples[1];
        Assert.Same(first.Target, blocked.Target);
        Assert.Equal(blocked.Muzzle, blocked.Ray.From);
        Assert.NotEqual(0, blocked.Ray.Result);
        Assert.Equal(blocked.Ray.Result, RayResult(scene.Map, blocked.Muzzle, blocked.Ray.To));
        Assert.Single(env.TargetMessages);
    }

    /// <summary>
    /// The clear-line-of-sight veto of 8005F6E8.c:397-401 on the scene's own bindings: the Sky
    /// Captain's slot fires only when the segment from the muzzle to the target's +0x5C is clear.
    /// The arrangement pins the drone's body 2048 units in front of a modeled wall face, so its
    /// model-vertex muzzle (func_80017668, the scene binding of LevelScene.EnableFiring) pokes out on
    /// the far side: the muzzle-to-target segment is clear and the shot is delivered, while the same
    /// target traced from the body - and the same muzzle traced to the body instead of the target's
    /// +0x5C - are both blocked by that face. Moving the ray back to the body, or ending it at the
    /// actor, therefore suppresses a shot retail delivers.
    /// </summary>
    [ConftFact]
    public void ScenePath_FireRayStartsAtTheMuzzle_AndTheVerdictFollowsIt()
    {
        string? misPath = LevelTerrainTests.FindDisc() is { } disc ? ModulePath.Resolve(disc, "conft.mis") : null;
        if (misPath is null) Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
        if (misPath is null) return;

        var scene = new LevelScene(misPath);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        var map = scene.Map;
        var drone = sky.Drone!;
        var env = sky.AttackEnv;
        var slot = drone.Slot0;
        var traces = SpyOnTraceMapRay(env);

        var (origin, face) = FindZWall(map);
        // The shooter's body sits in front of the face; the target's +0x5C lies beyond both.
        var body = new Vec3(origin.X, origin.Y, face.Z - 0x800);
        var aim = (X: body.X, Y: body.Y, Z: body.Z + 0x2000);

        // The slot shape of the scene-path tests of EnemyLineOfSightSceneTests: type 1 (the direct
        // shot branch with the :398 veto), auto-acquire, no angle gate, fixed ammo gate.
        slot.Definition = new AttackDefinition { Key = 1, Type = 1, W02 = 10, W06 = 1, W08 = 0, W0A = 0 };
        slot.Flags = 0x4000;
        slot.TargetClass06 = 1;
        slot.Value08 = 1;
        slot.Mode07 = 1;
        slot.Range0A = 0x4000;
        slot.HalfAngle0C = unchecked((int)0xFFFF0000);
        slot.HalfAngle10 = unchecked((int)0xFFFF0000);
        slot.AmmoGate20 = 10;
        slot.Playing22 = 1;
        slot.Target18 = null;
        slot.Target18Value = 0;
        env.Entities.Clear();
        env.Entities.Add(new EnemyEntity
        {
            Id = 101,
            Mode16 = 1,
            PositionX = aim.X, PositionY = aim.Y, PositionZ = aim.Z,
            Vec5CX = aim.X, Vec5CY = aim.Y, Vec5CZ = aim.Z,
        });
        env.DirectShots.Clear();

        // The start values the arrangement relies on: the body is behind the face, the aim beyond it.
        Assert.True(RayResult(map, (body.X, body.Y, body.Z), aim) != 0,
            "the pinned body does not see the target through the wall face");

        for (int frame = 0; frame < 40 && env.DirectShots.Count == 0; frame++)
        {
            drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = body.X;
            drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = body.Y;
            drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = body.Z;
            drone.Body.FA = 0;
            scene.AdvanceSkyCaptain(1);
        }

        var firing = Assert.Single(traces, t => t.Result == 0);
        // The shot really left the gun: the same call requested it through func_8005E47C.
        var request = Assert.Single(env.DirectShots);
        Assert.Equal((request.MuzzleX, request.MuzzleY, request.MuzzleZ), firing.From);
        Assert.Equal(aim, firing.To);
        // The production verdict is the muzzle -> target's +0x5C trace, recomputed here.
        Assert.Equal(RayResult(map, firing.From, firing.To), firing.Result);
        // The muzzle is a model vertex under the body basis (func_80017668): it differs from the
        // body's +0x5C and lies on the far side of the wall face the body is stuck behind.
        Assert.NotEqual(firing.Body, firing.From);
        Assert.True(firing.Body.Z < face.Z, "the body is not in front of the wall face");
        Assert.True(firing.From.Z > face.Z, "the muzzle did not reach past the wall face");
        // The verdict follows the muzzle: the same call traced from the body, or traced back to the
        // actor's own +0x5C instead of the target's, is vetoed by 8005F6E8.c:397-401.
        Assert.NotEqual(0, RayResult(map, firing.Body, firing.To));
        Assert.NotEqual(0, RayResult(map, firing.From, firing.Body));
    }
}
