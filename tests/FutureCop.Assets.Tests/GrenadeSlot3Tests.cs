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
/// posB, def + 0x16 &lt;&lt; 4) (gSpawnLobShot.c:97-98,:113), the flight runs gStepBurstProjectileMotion
/// (gravity at :136-138, step arg1 * 218 at :143, floor-testing ray that keeps the pre-step position
/// on a hit at :144-149), and the shot retires past the 0x58000 planar leash from the firer
/// (gHandleProjectileMsg.c:158-160, func_8001A750) - its blast is message 6 running
/// gUpdateLinkedDamageSource, which with a positive radius word calls
/// gApplyRadialContactDamage(position, +0x1A, +0xB0, +0xC0) (gUpdateLinkedDamageSource.c:62-64), where
/// +0x1A = def + 0x0C and +0xB0 = def + 0x0E &lt;&lt; 4 (gSpawnLobShot.c:93/:97 ->
/// gInitLinkedProjectile.c:132/:134). These tests drive the production fire path (pad ->
/// LevelScene.AdvanceSoloFrame -> LevelWeapons) and assert the retail range and the impact damage.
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
        // Stand south of outpost 113 facing +z, like the playtest shot: a clear lane along the map.
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        walker.X = outpost.X;
        walker.Z = outpost.Z - 0xE000;
        walker.Y = outpost.Y;
        walker.Angle = 0;
        walker.AxisX = 0;
        walker.AxisY = 0;
        walker.AxisZ = 0x10000;
        scene.AdvanceWalker(1, 0, AnalogPad.Digital);
        // No lock: posB = posA + owner->axis (gWeaponFireDispatch.c:146-150).
        weapons.LockedTarget = () => null;
        return scene;
    }

    private static Shot FireSlot3AndFly(LevelScene scene, LevelWeapons weapons, MechBody walker,
        out (int X, int Y, int Z) firer, out bool kind15AtSpawn, out int[] directionAtSpawn)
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
        for (int frame = 0; frame < 400 && weapons.Shots.Contains(shot); frame++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        return shot;
    }

    [ConftFact]
    public void Slot3LobShotLaunchesFromTheLobSolverAndLandsInsideTheRetailLeash()
    {
        var scene = NewScene(out var weapons, out var walker);
        var record = weapons.RecordOf(WeaponSlots.TertiarySlot)!;
        Assert.Equal(0x20, record.Id);
        var half = record.HalfA;
        Assert.Equal(4, half.Action); // gWeaponFireDispatch.c:248-249: action 4 -> gSpawnLobShot
        Assert.True(half.DamageWord > 0); // def + 0x0E, the blast radius word << 4

        var shot = FireSlot3AndFly(scene, weapons, walker, out var firer, out bool kind15, out var spawnDirection);

        // The shot is a kind-15/lob mover, not a direct one, and its launch direction is exactly
        // gSolveLobVector(def + 0x12 << 4, muzzle, muzzle + axis, def + 0x16 << 4) normalized
        // (gSpawnLobShot.c:113 with posB = posA + axis).
        Assert.True(kind15);
        var muzzle = shot.Muzzle;
        var expected = LobMotion.Solve(half.SpeedWord << 4,
            new[] { muzzle.X, muzzle.Y, muzzle.Z },
            new[] { muzzle.X + walker.AxisX, muzzle.Y + walker.AxisY, muzzle.Z + walker.AxisZ },
            half.ArcWord << 4);
        MechMath.Normalize(expected);
        Assert.Equal(expected, spawnDirection);

        // Retail retires the lob shot on the map ray or past the 0x58000 leash; this one must be
        // retired (not still flying) by a terrain hit strictly inside the leash.
        Assert.DoesNotContain(shot, weapons.Shots);
        int dFirer = EnemyMath.ApproxDistanceXz(new[] { shot.X, shot.Y, shot.Z },
            new[] { firer.X, firer.Y, firer.Z });
        int dMuzzle = EnemyMath.ApproxDistanceXz(new[] { shot.X, shot.Y, shot.Z },
            new[] { muzzle.X, muzzle.Y, muzzle.Z });
        Assert.True(dMuzzle > 0x10000, $"the shot flew only {dMuzzle:X} from the muzzle");
        Assert.True(dFirer < LobShotLeash,
            $"impact {dFirer:X} from the firer is past the retail leash 0x{LobShotLeash:X}");
    }

    [ConftFact]
    public void Slot3LobShotAppliesItsRadialBlastAtTheImpactPoint()
    {
        // Pass 1: fly the production shot once and read where it lands.
        var probe = NewScene(out var probeWeapons, out var probeWalker);
        var probeHalf = probeWeapons.RecordOf(WeaponSlots.TertiarySlot)!.HalfA;
        var probeShot = FireSlot3AndFly(probe, probeWeapons, probeWalker, out var firer, out _, out _);
        Assert.DoesNotContain(probeShot, probeWeapons.Shots);
        // gStepBurstProjectileMotion.c:143-149: terrain contact retires the shot before
        // gHandleProjectileMsg.c:158-160 can retire it at the planar leash.
        int distance = EnemyMath.ApproxDistanceXz(new[] { probeShot.X, probeShot.Y, probeShot.Z },
            new[] { firer.X, firer.Y, firer.Z });
        Assert.True(distance < LobShotLeash, $"shot retired at leash: {distance:X}");
        var impact = (probeShot.X, probeShot.Y, probeShot.Z);

        // Pass 2: same deterministic flight, with recipients on the world's radial list (the same
        // list the scene puts the Sky Captain target on) at, inside and beyond the blast radius.
        int radius = probeHalf.DamageWord << 4; // def + 0x0E << 4 -> +0xB0 (gSpawnLobShot.c:97)
        var scene = NewScene(out var weapons, out var walker);
        var world = scene.Entities!;
        var atImpact = new GrenadeTargetEntity(9101, impact.X, impact.Y, impact.Z);
        var inside = new GrenadeTargetEntity(9102, impact.X + 0x1000, impact.Y, impact.Z);
        var beyond = new GrenadeTargetEntity(9103, impact.X + radius + 0x2000, impact.Y, impact.Z);
        world.ExtraRadialRecipients.Add(atImpact);
        world.ExtraRadialRecipients.Add(inside);
        world.ExtraRadialRecipients.Add(beyond);

        var shot = FireSlot3AndFly(scene, weapons, walker, out _, out _, out _);
        Assert.DoesNotContain(shot, weapons.Shots);
        Assert.Equal(impact, (shot.X, shot.Y, shot.Z)); // same flight, same impact point

        // The retirement blast (message 6 -> gUpdateLinkedDamageSource.c:62-64) delivered message 9
        // to the entities inside the radius, with the firer's source word, and linear falloff.
        var hit = Assert.Single(atImpact.Hits);
        Assert.True(hit.Amount > 0);
        Assert.Equal(unchecked((short)(atImpact.MaxHealth - hit.Amount)), atImpact.Health);
        Assert.Equal(weapons.BeamSourceWord & 0xFFFFu, hit.SourceWord);
        var innerHit = Assert.Single(inside.Hits);
        Assert.True(innerHit.Amount > 0 && innerHit.Amount < hit.Amount,
            $"falloff broken: d=0 -> {hit.Amount}, d=0x1000 -> {innerHit.Amount}");
        Assert.Empty(beyond.Hits); // past def + 0x0E << 4 nothing is hit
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
