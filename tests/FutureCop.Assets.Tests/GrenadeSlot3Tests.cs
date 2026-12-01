using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 114: weapon slot 3 of the boot loadout (registry id 0x20, tACT 0x49 half a, action 4) is
/// retail's kind-7 lob shot - gWeaponFireDispatch.c:248-254 routes actions 4/0x14 to gSpawnLobShot
/// (func_8005E9E4), which queues a kind-7 entity (gSpawnLobShot.c:91, handler D_80036E6C =
/// func_80036E6C). The launch vector comes from gSolveLobVector(def + 0x12 &lt;&lt; 4, out, pos,
/// posB, def + 0x16 &lt;&lt; 4) (gSpawnLobShot.c:97-98,:113), and the launch position itself is lifted
/// by <c>(*p)-&gt;unk34-&gt;unk14 &lt;&lt; 4</c> before both the solver and the request see it
/// (:110-111): <c>*p</c> is the record's first resource (the projectile model), its +0x34 is the
/// frame table and the s16 at +0x14 is frame 0's collision radius - the same word func_80013AF0
/// reads as <c>lh +0x14 &lt;&lt; 4</c> into the instance radius. The flight runs
/// gStepBurstProjectileMotion (gravity at :136-138, step arg1 * 218 at :143, floor-testing ray that
/// keeps the pre-step position on a hit at :144-149), and the shot retires past the 0x58000 planar
/// leash from the firer (gHandleProjectileMsg.c:158-160, func_8001A750). Its damage is the message-6
/// tick: gRunSoloSessionFrame:180 broadcasts message 6 once per frame, the kind-7 handler forwards it
/// to gUpdateLinkedDamageSource, which with a positive radius word calls
/// gApplyRadialContactDamage(position, +0x1A, +0xB0, +0xC0) (gUpdateLinkedDamageSource.c:62-64),
/// where +0x1A = def + 0x0C and +0xB0 = def + 0x0E &lt;&lt; 4 (gSpawnLobShot.c:93/:97 -&gt;
/// gInitLinkedProjectile.c:132/:134). Message 6 arrives before the world tick that moves the entity
/// (gRunSoloSessionFrame:180 vs :183), so the blast runs on the frame the shot still holds the
/// previous position, including the launch point, and never at the retirement point. These tests
/// drive the production fire path (pad -&gt; LevelScene.AdvanceSoloFrame -&gt; LevelWeapons) and assert
/// the retail lift, range and blast cadence.
/// </summary>
public sealed class GrenadeSlot3Tests
{
    private const uint FireSlot3 = WeaponInput.WeaponMask; // slot index 2 fires while Circle is held

    /// <summary>The 0x58000 planar leash of the kind-7 handler (gHandleProjectileMsg.c:158-160).</summary>
    private const int LobShotLeash = 0x58000;

    private static LevelScene NewScene(out LevelWeapons weapons, out MechBody walker)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        weapons = scene.Weapons!;
        walker = scene.Walker!;
        // Stand south of outpost 113 and face +x, like the playtest shot: the lane east of the
        // outpost is free for two steps, so the leash and not the terrain retires the shot.
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        walker.X = outpost.X;
        walker.Z = outpost.Z - 0xE000;
        walker.Y = outpost.Y;
        walker.Angle = 0x400;
        walker.AxisX = 0x10000;
        walker.AxisY = 0;
        walker.AxisZ = 0;
        scene.AdvanceWalker(1, 0, AnalogPad.Digital);
        // No lock: posB = posA + owner->axis (gWeaponFireDispatch.c:146-150).
        weapons.LockedTarget = () => null;
        return scene;
    }

    /// <summary>
    /// Fires slot 3 through the pad path and flies the shot to retirement. <paramref name="positions"/>
    /// holds the position the shot occupies at the start of every advance call - the position retail's
    /// message 6 blasts from - followed by the position it retires at, which message 6 never reaches.
    /// </summary>
    private static Shot FireSlot3AndFly(LevelScene scene, LevelWeapons weapons, MechBody walker,
        out (int X, int Y, int Z) firer, out bool kind15AtSpawn, out int[] directionAtSpawn,
        out List<(int X, int Y, int Z)> positions)
    {
        scene.HeldPadWord = FireSlot3;
        Shot? shot = null;
        for (int i = 0; i < 10 && shot is null; i++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            shot = weapons.Shots.FirstOrDefault();
        }
        scene.HeldPadWord = 0;
        Assert.NotNull(shot);
        firer = (walker.X, walker.Y, walker.Z); // the leash home stamped at spawn
        kind15AtSpawn = weapons.IsKind15(shot);
        directionAtSpawn = shot.Direction.ToArray();
        positions = new List<(int X, int Y, int Z)>();
        while (weapons.Shots.Contains(shot) && positions.Count < 400)
        {
            positions.Add((shot.X, shot.Y, shot.Z));
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        }
        positions.Add((shot.X, shot.Y, shot.Z));
        return shot;
    }

    [ConftFact]
    public void Slot3LobShotLiftsItsLaunchByTheModelRadiusAndLandsInsideTheRetailLeash()
    {
        var scene = NewScene(out var weapons, out var walker);
        var record = weapons.RecordOf(WeaponSlots.TertiarySlot)!;
        Assert.Equal(0x20, record.Id);
        var half = record.HalfA;
        Assert.Equal(4, half.Action); // gWeaponFireDispatch.c:248-249: action 4 -> gSpawnLobShot
        Assert.True(half.DamageWord > 0); // def + 0x0E, the blast radius word << 4

        // gSpawnLobShot.c:110 lifts the launch by (*p)->unk34->unk14 << 4: the projectile model's
        // frame-0 radius word (func_80013AF0 reads model + 0x34, lh +0x14 << 4, into the instance
        // radius +0x40). The shipped model carries a 3DBB record, so the lift is not zero.
        var projectileModel = scene.ModelById(half.ModelId)!;
        Assert.NotEmpty(projectileModel.FrameBounds);
        int lift = LevelWeapons.LaunchLift(projectileModel);
        Assert.Equal(projectileModel.FrameBounds[0][6] << 4, lift);
        Assert.True(lift > 0, "model 0x" + half.ModelId.ToString("X") + " carries no frame-0 radius");

        var shot = FireSlot3AndFly(scene, weapons, walker, out var firer, out bool kind15,
            out var spawnDirection, out var positions);

        // The shot starts exactly one lift above the arm muzzle of the frame that fired, and the
        // horizontal words are untouched (only pos->y is written at :110).
        Assert.Equal(weapons.LastMuzzle.X, shot.Muzzle.X);
        Assert.Equal(weapons.LastMuzzle.Y + lift, shot.Muzzle.Y);
        Assert.Equal(weapons.LastMuzzle.Z, shot.Muzzle.Z);

        // The shot is a kind-15/lob mover, and its launch direction is exactly
        // gSolveLobVector(def + 0x12 << 4, pos, posB, def + 0x16 << 4) normalized: the solver starts
        // at the *lifted* position (:110 precedes :113) and aims at posB, which
        // gWeaponFireDispatch.c:146-150 built from the unlifted muzzle plus the owner axis.
        //
        // Port-level characterisation, not retail parity: with the shipped speed word 4096 (s1 =
        // 0x12C0000) the reciprocal d = MULU16(0xC000, 0x80000000 / q) truncates to 1, so s0 = 0 and
        // the a0 rescale divides by zero at 0x8005E8F8 - a `divu` that retail guards with `bnez` and
        // `break 7` (0x8005E8FC / 0x8005E904). Divu's 0xFFFFFFFF there collapses the elevation to
        // phi = 0, which is where this flat launch comes from. What retail does with that break is
        // unresolved (docs/todo/114), so this pins the port's current behaviour only.
        Assert.True(kind15);
        var expected = LobMotion.Solve(half.SpeedWord << 4,
            new[] { shot.Muzzle.X, shot.Muzzle.Y, shot.Muzzle.Z },
            new[] { weapons.LastMuzzle.X + walker.AxisX, weapons.LastMuzzle.Y + walker.AxisY,
                weapons.LastMuzzle.Z + walker.AxisZ },
            half.ArcWord << 4);
        MechMath.Normalize(expected);
        Assert.Equal(expected, spawnDirection);

        // The shot flies more than one step and is retired by the 0x58000 planar leash of
        // gHandleProjectileMsg.c:158-160, not while still inside it: the last position it holds before
        // the retiring step is inside the leash, the retirement position is outside it.
        Assert.True(positions.Count >= 3, "the shot retired before flying: " + positions.Count + " steps");
        int before = EnemyMath.ApproxDistanceXz(new[] { positions[^2].X, positions[^2].Y, positions[^2].Z },
            new[] { firer.X, firer.Y, firer.Z });
        int after = EnemyMath.ApproxDistanceXz(new[] { positions[^1].X, positions[^1].Y, positions[^1].Z },
            new[] { firer.X, firer.Y, firer.Z });
        Assert.True(before <= LobShotLeash, $"shot stepped past the leash already at {before:X}");
        Assert.True(after > LobShotLeash, $"shot retired inside the leash at {after:X}");
        Assert.DoesNotContain(shot, weapons.Shots);
    }

    [ConftFact]
    public void Slot3LobShotBlastsOnEveryFlightFrameAndNeverAtTheRetirementPoint()
    {
        // Pass 1: fly the production shot once and record the position of every frame plus the
        // retirement position (FireSlot3AndFly).
        var probe = NewScene(out var probeWeapons, out var probeWalker);
        var probeHalf = probeWeapons.RecordOf(WeaponSlots.TertiarySlot)!.HalfA;
        var probeShot = FireSlot3AndFly(probe, probeWeapons, probeWalker, out _, out _, out _,
            out var positions);
        Assert.DoesNotContain(probeShot, probeWeapons.Shots);
        Assert.True(positions.Count >= 3, "one blast cannot show a cadence: " + positions.Count);
        var launch = positions[0];
        var second = positions[1];
        var retirement = positions[^1];
        Assert.NotEqual(launch, second); // the shot really moves between the two blasts

        // Pass 2: same deterministic flight, with recipients on the world's radial list (the same
        // list the scene puts the Sky Captain target on) at the launch point, one step later, at the
        // retirement point and at the two falloff probes around the launch point.
        int radius = probeHalf.DamageWord << 4; // def + 0x0E << 4 -> +0xB0 (gSpawnLobShot.c:97)
        Assert.True(0x1000 < radius, "falloff probe inside the blast radius: " + radius);
        var scene = NewScene(out var weapons, out var walker);
        var world = scene.Entities!;
        var atLaunch = new GrenadeTargetEntity(9101, launch.X, launch.Y, launch.Z);
        var atSecond = new GrenadeTargetEntity(9102, second.X, second.Y, second.Z);
        var atRetirement = new GrenadeTargetEntity(9103, retirement.X, retirement.Y, retirement.Z);
        var inside = new GrenadeTargetEntity(9104, launch.X + 0x1000, launch.Y, launch.Z);
        var beyond = new GrenadeTargetEntity(9105, launch.X + radius + 0x2000, launch.Y, launch.Z);
        foreach (var target in new[] { atLaunch, atSecond, atRetirement, inside, beyond })
            world.ExtraRadialRecipients.Add(target);

        var shot = FireSlot3AndFly(scene, weapons, walker, out _, out _, out _, out var flight);
        Assert.DoesNotContain(shot, weapons.Shots);
        Assert.Equal(positions, flight); // same deterministic flight
        // The blast centres are the positions message 6 sees: every frame position, not the
        // retirement position the shot is swept at.
        var blastCentres = flight.Take(flight.Count - 1).ToArray();

        // Message 9 goes to everything inside the radius of each of those centres, once per frame
        // (gUpdateLinkedDamageSource.c:62-64), which is what makes the launch frame a blast frame.
        AssertBlasts(atLaunch);
        AssertBlasts(atSecond);
        AssertBlasts(atRetirement);
        AssertBlasts(inside);
        AssertBlasts(beyond);
        // The sharp pair: the launch point is blasted on the frame the shot still sits there, and
        // the retirement point never is, because message 6 runs before the step that retires it.
        Assert.Single(atLaunch.Hits);
        Assert.Single(atSecond.Hits);
        Assert.Empty(atRetirement.Hits);
        Assert.Single(inside.Hits);
        Assert.Empty(beyond.Hits);

        // Linear falloff of func_800410BC at the same frame: 0x1000 off the centre is weaker.
        var hit = Assert.Single(atLaunch.Hits);
        var innerHit = Assert.Single(inside.Hits);
        Assert.True(hit.Amount > 0);
        Assert.Equal(unchecked((short)(atLaunch.MaxHealth - hit.Amount)), atLaunch.Health);
        Assert.Equal(weapons.BeamSourceWord & 0xFFFFu, hit.SourceWord);
        Assert.True(innerHit.Amount > 0 && innerHit.Amount < hit.Amount,
            $"falloff broken: d=0 -> {hit.Amount}, d=0x1000 -> {innerHit.Amount}");

        // func_800410BC:167-168 skips every recipient at or beyond the radius of the frame centre.
        void AssertBlasts(GrenadeTargetEntity target)
        {
            int modelled = blastCentres.Count(p => EnemyMath.ApproxDistanceXz(
                new[] { p.X, p.Y, p.Z }, new[] { target.X, 0, target.Z }) < radius);
            Assert.Equal(modelled, target.Hits.Count);
        }
    }

    private sealed class GrenadeTargetEntity : LiveEntity
    {
        private readonly int _recordId;
        private readonly int _x, _y, _z;

        public List<AreaHit> Hits { get; } = new();

        public GrenadeTargetEntity(int recordId, int x, int y, int z)
        {
            _recordId = recordId;
            _x = x;
            _y = y;
            _z = z;
            Health = 1000;
            MaxHealth = 1000;
            Coord = new CollisionCoord(x, y, z, 0x800, 0x400, 0x400);
        }

        public int X => _x;
        public int Y => _y;
        public int Z => _z;

        public override int RecordId => _recordId;
        public override int DispatchType => 5;
        public override (int X, int Z) GroundPosition => (_x, _z);

        public override int HandleMessage(int message, EntityWorld world, object? data)
        {
            if (message == 9 && data is AreaHit area) Hits.Add(area);
            return BaseHandler(message, this, world, data);
        }
    }
}
