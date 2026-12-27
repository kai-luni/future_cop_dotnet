using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 97, family 0x05/0x09: the kind-0xF proximity blast of gStepProjectileMotion.c:166-208, driven
/// from the two shipped actions that spawn a kind-0xF entity - id 0x22 (action 0x05, static lob,
/// gWeaponFireDispatch.c:256 -&gt; gSpawnStaticProjectile) and id 0x24 (action 0x09, jitter lob,
/// gWeaponFireDispatch.c:241-246 -&gt; gSpawnJitterProjectile). The radius word +0xD2 that gates the
/// test is the spawner's args.unk4A (gInitKind15Projectile.c:133): gSpawnStaticProjectile.c:142 takes
/// it from obj+0x04 (def + 0x10 of the firing half) while gSpawnJitterProjectile.c:173 writes zero,
/// so the jitter lob has no proximity stage at all. Everything below runs the production frame
/// (pad -&gt; LevelScene.AdvanceSoloFrame -&gt; LevelWeapons.AdvanceKind15); the targets are the fixture.
/// </summary>
public sealed class Kind15ProximityTests
{
    /// <summary>
    /// The scene of <see cref="GrenadeSlot3Tests"/>: the lane east of outpost 113, walker facing +x.
    /// The static lob of id 0x22 spawns at the muzzle with a zero velocity and gInitKind15Projectile's
    /// default +z heading and falls straight down (the probe flight below), so the whole contact
    /// happens in one column.
    /// </summary>
    private static LevelScene NewScene(out LevelWeapons weapons, out MechBody walker)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        weapons = scene.Weapons!;
        walker = scene.Walker!;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        walker.X = outpost.X;
        walker.Z = outpost.Z - 0xE000;
        walker.Y = outpost.Y;
        walker.Angle = 0x400;
        walker.AxisX = 0x10000;
        walker.AxisY = 0;
        walker.AxisZ = 0;
        scene.AdvanceWalker(1, 0, AnalogPad.Digital);
        weapons.LockedTarget = () => null;
        return scene;
    }

    /// <summary>
    /// Fires <paramref name="id"/> through the pad path and flies the shot to retirement, returning
    /// the position it holds at the start of every frame plus the position it retires at.
    /// </summary>
    private static List<(int X, int Y, int Z)> FireAndFly(LevelScene scene, LevelWeapons weapons, byte id) =>
        FireAndFly(scene, weapons, id, null).Flight;

    /// <summary>
    /// <see cref="FireAndFly(LevelScene, LevelWeapons, byte)"/> with the frame-by-frame blast count of
    /// <paramref name="target"/>: entry <c>i</c> is the number of message-9 blasts it has taken after
    /// the frame that started at <c>Flight[i]</c>, so a test can tell the frame a blast landed on.
    /// </summary>
    private static (List<(int X, int Y, int Z)> Flight, List<int> Blasts) FireAndFly(
        LevelScene scene, LevelWeapons weapons, byte id, ProximityTarget? target)
    {
        weapons.Equip(new byte[] { id, 1, 0 });
        Shot? shot = null;
        for (int i = 0; i < 6 && shot is null; i++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
            shot = weapons.Shots.FirstOrDefault();
        }
        Assert.NotNull(shot);
        var positions = new List<(int X, int Y, int Z)>();
        var blasts = new List<int>();
        while (weapons.Shots.Contains(shot) && positions.Count < 400)
        {
            positions.Add((shot.X, shot.Y, shot.Z));
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            blasts.Add(target?.Hits.Count ?? 0);
        }
        positions.Add((shot.X, shot.Y, shot.Z));
        return (positions, blasts);
    }

    private static (int X, int Y, int Z) SpawnPoint()
    {
        var probe = NewScene(out var weapons, out _);
        return FireAndFly(probe, weapons, 0x22)[0];
    }

    /// <summary>
    /// Where the fixtures put their candidate: 0x4E20 above the launch point. The mover's
    /// comparison of :190-195 counts in units of 1024 per axis - <c>(d &gt;&gt; 4)^2 &gt;&gt; 12</c> -
    /// so 0x4E20 is 381 and inside the 1024 of a 0x400 + 0x400 pair, while the vertical slab of the
    /// region-pass pair test (gTestEntityPairCollision.c:62-73) rejects the same offset. That keeps
    /// the region pass away from the shot so only the proximity stage can take it.
    /// </summary>
    private static (int X, int Y, int Z) CandidateOf((int X, int Y, int Z) spawn) =>
        (spawn.X, spawn.Y - 0x4E20, spawn.Z);

    /// <summary>
    /// gStepProjectileMotion.c:168-207 against the shipped static lob: a candidate inside the two
    /// radii takes the contact writes of :196-203 - lifetime 0x12C, velocity (0, -0x8000, 0), the
    /// radius word cleared, gravity 0x8000, the spin angle cleared and the control word
    /// <c>(unkD0 &amp; 0xFE) | 2</c> - and the shot then keeps falling. Bit 0 of the control word is
    /// <em>cleared</em> by that write, so the motion gate of :208 stays open, the gravity of :242-245
    /// and the ray of :247-261 keep running, and the shot only retires on the 0x12C lifetime
    /// (:267-268). The single message-4 blast of gHandleProjectileMessage.c:89-90 (the port's stand-in
    /// for the unported gSpawnEntityPrimaryType impact path) therefore lands at the retirement
    /// position, from the ship's own source word.
    /// </summary>
    [ConftFact]
    public void StaticLobContactKeepsTheShotFallingAndBlastsAtRetirement()
    {
        var probe = NewScene(out var probeWeapons, out _);
        var free = FireAndFly(probe, probeWeapons, 0x22);
        // Without a candidate the shot falls every frame and retires on the ground.
        Assert.True(free.Count > 4, "the probe shot retired after " + free.Count + " frames");
        Assert.True(free[^1].Y < free[0].Y, "the probe shot did not fall");

        var spawn = free[0];
        var scene = NewScene(out var weapons, out _);
        var target = new ProximityTarget(9201, CandidateOf(spawn));
        scene.Entities!.Spawn(target);

        var (flight, blasts) = FireAndFly(scene, weapons, 0x22, target);
        // The candidate sits 0x4E20 below the launch point, so the contact of :195 happens on the
        // first motion frame, with the shot still at the launch point.
        Assert.Equal(spawn, flight[0]);
        // :197 velocity.y = -0x8000 with the 0x8000 gravity of :201: one frame of the flick at
        // 5 ticks steps the shot down by 555 units, not up and not by a shorter word.
        Assert.Equal(-555, flight[1].Y - flight[0].Y);
        // The motion block keeps running after the contact: the shot descends frame after frame.
        for (int i = 2; i <= 5; i++)
            Assert.True(flight[i].Y < flight[i - 1].Y,
                "frame " + i + " did not descend: " + string.Join(",", flight.Take(i + 1).Select(p => p.Y - spawn.Y)));
        // :196 lifetime 0x12C at 5 ticks per frame: 60 steps and the retirement position.
        Assert.Equal(61, flight.Count);
        Assert.Empty(weapons.Shots);
        // It landed on the way (:219-246 bounces it) and retired 62 units above the launch point, so
        // the retirement position is not the contact position.
        Assert.NotEqual(flight[0], flight[^1]);

        // One message-9 blast, on the frame the shot retired - not on the contact frame, and not at
        // the contact point: gHandleProjectileMessage.c:89-90 runs where the shot ends up.
        Assert.All(blasts.Take(blasts.Count - 1), count => Assert.Equal(0, count));
        Assert.Equal(1, blasts[^1]);
        var hit = Assert.Single(target.Hits);
        Assert.True(hit.Amount > 0);
        // gWeaponFireDispatch.c:256-258 passes the companion; gHandleProjectileMessage.c:89-90
        // passes that saved entity, not the current player, to the retirement blast.
        Assert.Same(scene.PlayerUnit!.ChildDC, hit.Source);
        Assert.Equal((uint)scene.PlayerUnit.ChildDC!.RecordId, hit.SourceWord);
    }

    [ConftFact]
    public void StaticLobClearsRecycledCompanionBeforeRetirement()
    {
        // gInitKind15Projectile.c:131-140 saves +0xC8/+0xCC, then
        // gStepProjectileMotion.c:165-167 clears the source when its id changes.
        var spawn = SpawnPoint();
        var scene = NewScene(out var weapons, out _);
        var target = new ProximityTarget(9202, CandidateOf(spawn));
        scene.Entities!.Spawn(target);
        weapons.Equip(new byte[] { 0x22, 1, 0 });
        for (int i = 0; i < 6 && weapons.Shots.Count == 0; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, WeaponInput.PrimaryMask, AnalogPad.Digital);
        var shot = Assert.Single(weapons.Shots);
        var companion = scene.PlayerUnit!.ChildDC!;
        scene.Entities.AssignRuntimeId(companion);
        for (int i = 0; i < 400 && weapons.Shots.Contains(shot); i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.DoesNotContain(shot, weapons.Shots);
        var hit = Assert.Single(target.Hits);
        Assert.Null(hit.Source);
        Assert.Equal(0u, hit.SourceWord);
    }

    /// <summary>
    /// The combined radius of :190-195 pins both sides of the comparison. The count of a delta is
    /// <c>(d &gt;&gt; 4)^2 &gt;&gt; 12</c> per axis and the threshold is <c>(h * h) &gt;&gt; 12</c> plus
    /// <c>((r + 2h) * r) &gt;&gt; 12</c>, 1024 for this shipped pair. A candidate at 0x7800 counts 900
    /// and is taken on the first frame; one at 0x9C40 counts 1525 and is left alone. Halving either
    /// shift moves one of the two across the threshold.
    /// </summary>
    [ConftFact]
    public void ProximityContactBoundaryMatchesTheCombinedRadius()
    {
        var probe = NewScene(out var probeWeapons, out _);
        var free = FireAndFly(probe, probeWeapons, 0x22);
        var spawn = free[0];

        // 0x7800 below the launch point: 900, inside the 1024 of :195.
        var inside = NewScene(out var insideWeapons, out _);
        var near = new ProximityTarget(9207, (spawn.X, spawn.Y - 0x7800, spawn.Z));
        inside.Entities!.Spawn(near);
        var contact = FireAndFly(inside, insideWeapons, 0x22);
        Assert.Equal(spawn, contact[0]);
        Assert.Equal(-555, contact[1].Y - contact[0].Y);      // the contact of :196-203, first frame
        Assert.Equal(61, contact.Count);

        // 0xE000 below: 3136, outside it - the shot keeps the probe flight. The fixture sits at
        // 0xE000 rather than the 0x9C40 of the raw-word flight: the load-scaled lifetime of
        // def + 0x18 (1503 ticks, gScaleDefinitionSubrecordFields.c:37) lets the lob fall 10635
        // units before the ground takes it, and the count of :190-195 is d * d / 0x100000, so a
        // 0x9C40 fixture (1525 at the launch point) drops under the 1024 threshold once the shot is
        // 7915 units down. At 0xE000 the closest approach counts 2080 and the whole flight stays the
        // probe flight.
        var outside = NewScene(out var outsideWeapons, out _);
        var far = new ProximityTarget(9208, (spawn.X, spawn.Y - 0xE000, spawn.Z));
        outside.Entities!.Spawn(far);
        Assert.Equal(free, FireAndFly(outside, outsideWeapons, 0x22));
    }

    /// <summary>
    /// Family 0x09 is inert for proximity, and the port says so: gSpawnJitterProjectile.c:173 writes
    /// args.unk4A = 0, so gInitKind15Projectile.c:133 leaves +0xD2 clear and the :169 branch never
    /// runs. The shipped jitter lob flies straight through the same candidate.
    /// </summary>
    [ConftFact]
    public void JitterLobHasNoProximityStage()
    {
        var spawn = SpawnPoint();
        var scene = NewScene(out var weapons, out _);
        var target = new ProximityTarget(9202, CandidateOf(spawn));
        scene.Entities!.Spawn(target);

        var flight = FireAndFly(scene, weapons, 0x24);
        Assert.True(flight.Count <= 400);
        // Unlike the static lob it leaves the contact point on its first step. gWeaponFireDispatch.c:242
        // solves the launch with the registry copy of def + 0x12, 4096 / 300 = 13, so the mover steps
        // 13 << 4 = 208 position units per tick - 1040 in five ticks along the solved vector, i.e. 768
        // on the x and 678 on the y axis of this lane. The raw file word 4096 would step 0x10000.
        Assert.NotEqual(flight[0], flight[1]);
        Assert.Equal(768, flight[1].X - flight[0].X);
        Assert.Equal(678, flight[1].Y - flight[0].Y);
        Assert.Empty(target.Hits);
    }

    /// <summary>
    /// The four rejections of the walk: kind byte 0xB (:181), flag bit 0 (:183), the 0xFFFF delta
    /// bound of :187-189 and the combined-radius comparison of :190-195. Each excluded candidate
    /// leaves the shot to the untouched probe flight.
    /// </summary>
    [ConftFact]
    public void ProximitySkipsExcludedCandidates()
    {
        var probe = NewScene(out var probeWeapons, out _);
        var free = FireAndFly(probe, probeWeapons, 0x22);
        var spawn = free[0];

        var candidate = CandidateOf(spawn);
        // :181 - a kind-0x0B candidate never takes the blast.
        AssertUntouched(new ProximityTarget(9203, candidate, dispatchType: 0x0B), free);
        // :183 - bit 0 of the flag word.
        AssertUntouched(new ProximityTarget(9204, candidate) { Flags = 1 }, free);
        // :187-189 - an axis delta beyond 0xFFFF.
        AssertUntouched(new ProximityTarget(9205, (spawn.X, spawn.Y - 0x10000, spawn.Z)), free);
        // :190-195 - inside the 0xFFFF delta bound but outside the combined radii (dy = 0xE000
        // counts 3136, see the boundary test for why the fixture is not the raw-word 0x9C40).
        AssertUntouched(new ProximityTarget(9206, (spawn.X, spawn.Y - 0xE000, spawn.Z)), free);

        void AssertUntouched(ProximityTarget target, List<(int X, int Y, int Z)> expected)
        {
            var scene = NewScene(out var weapons, out _);
            scene.Entities!.Spawn(target);
            Assert.Equal(expected, FireAndFly(scene, weapons, 0x22));
        }
    }

    /// <summary>
    /// :182 - a candidate whose team byte +0x18 equals the cached owner's is skipped. The fixture
    /// gives the outpost a radius-only coordinate so the region-pass pair test cannot take the shot
    /// first (gTestEntityPairCollision.c:92/94 reject a zero width and height); the proximity test
    /// reads the radius word +0x6E alone. The other team byte takes the contact of :196-203, which
    /// does not stop the shot (see <see cref="StaticLobContactKeepsTheShotFallingAndBlastsAtRetirement"/>).
    /// </summary>
    [ConftFact]
    public void ProximitySkipsTheFiringTeam()
    {
        var spawn = SpawnPoint();
        var scene = NewScene(out var weapons, out _);
        int ownerTeam = weapons.OwnerTeam;
        Assert.NotEqual(0xFF, ownerTeam);   // the scene wired the player's own +0x18 here

        // Same team as the firing player: the mover keeps flying (:182), so the flight is the one
        // of the untouched probe. The retirement blast of that flight still lands on the column,
        // which is why the flight - not the outpost's health - is the discriminator here.
        var friendly = Objective(9301, CandidateOf(spawn), ownerTeam);
        scene.Entities!.Spawn(friendly);
        var free = FireAndFly(NewScene(out var probeWeapons, out _), probeWeapons, 0x22);
        Assert.Equal(free, FireAndFly(scene, weapons, 0x22));

        // Any other team byte is a candidate: the contact writes of :196-203 land on the first motion
        // frame, at the launch point, and the shot keeps flying until its 0x12C lifetime runs out.
        var hostile = NewScene(out var hostileWeapons, out _);
        var other = Objective(9302, CandidateOf(spawn), ownerTeam ^ 0x7F);
        hostile.Entities!.Spawn(other);
        var contact = FireAndFly(hostile, hostileWeapons, 0x22);
        Assert.Equal(spawn, contact[0]);
        Assert.NotEqual(contact[0], contact[1]);   // the contact does not stop the shot
        Assert.Equal(61, contact.Count);
        Assert.True(other.Health < 500);      // and the retirement blast reached it (`health` 500)
    }

    /// <summary>
    /// A type-0x24 outpost as the candidate: it carries the team byte +0x18 the mover reads (:182)
    /// and a radius-only coordinate. Its +0x24 bit 0 - the "not targetable" bit gInitActorFromSpawn
    /// sets from the record's +0xE8 word (:236-241) - is cleared, because the mover's :183 skips
    /// bit-0 entities and the mission's own outpost records all carry it.
    /// </summary>
    private static CaptureObjective Objective(int id, (int X, int Y, int Z) at, int team)
    {
        var objective = new CaptureObjective(id, at.X, at.Y, at.Z, 0x7E, 0x7D, 0, 0, 0, 0, 0,
            team: team, flags: 1, health: 500)
        {
            Coord = new CollisionCoord(at.X, at.Y, at.Z, 0x400, 0, 0),
        };
        objective.Flags &= ~1u;
        return objective;
    }

    /// <summary>
    /// A live candidate of the entity list with the words the proximity walk reads: a positive
    /// runtime id (from <see cref="EntityWorld.Spawn"/>), the kind byte +0x16, the flag word +0x24
    /// and the +0x5C centre with the +0x6E radius. The zero width and height keep the region-pass
    /// pair test of gTestEntityPairCollision.c:92/94 away, so only the proximity stage can take the
    /// shot.
    /// </summary>
    private sealed class ProximityTarget : LiveEntity
    {
        private readonly int _recordId;
        private readonly int _dispatchType;
        private readonly int _x, _y, _z;

        internal List<AreaHit> Hits { get; } = new();

        internal ProximityTarget(int recordId, (int X, int Y, int Z) at, int radius = 0x400, int dispatchType = 5)
        {
            _recordId = recordId;
            _dispatchType = dispatchType;
            (_x, _y, _z) = at;
            Health = 1000;
            MaxHealth = 1000;
            Coord = new CollisionCoord(at.X, at.Y, at.Z, radius, 0, 0);
        }

        public override int RecordId => _recordId;
        public override int DispatchType => _dispatchType;
        public override (int X, int Z) GroundPosition => (_x, _z);

        public override int HandleMessage(int message, EntityWorld world, object? data)
        {
            if (message == 9 && data is AreaHit area) Hits.Add(area);
            return BaseHandler(message, this, world, data);
        }
    }
}
