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
/// posB, def + 0x16 &lt;&lt; 4) (gSpawnLobShot.c:97-98,:113), where def + 0x12 is the registry word
/// gRegistryLoad already divided by 300 (gRegistryLoad.c:85-86 -> gScaleDefinitionSubrecordFields.c:33:
/// the shipped 4096 is solved as 13), and the launch position itself is lifted
/// by <c>(*p)-&gt;unk34-&gt;unk14 &lt;&lt; 4</c> before both the solver and the request see it
/// (:110-111): <c>*p</c> is the record's first resource (the projectile model), its +0x34 is the
/// frame table and the s16 at +0x14 is frame 0's collision radius - the same word func_80013AF0
/// reads as <c>lh +0x14 &lt;&lt; 4</c> into the instance radius. The flight runs
/// gStepBurstProjectileMotion (gravity at :136-138, step arg1 * 218 at :143, floor-testing ray that
/// keeps the pre-step position on a hit at :144-149), and the shot retires past the 0x58000 planar
/// leash from the firer (gHandleProjectileMsg.c:158-160, func_8001A750). The assembly jump table
/// jtbl_80011380 maps message 6 to motion and message 4 to gUpdateLinkedDamageSource; its positive
/// radius calls gApplyRadialContactDamage (gUpdateLinkedDamageSource.c:62-64). The floor ray keeps
/// the pre-step position on impact. These tests drive the production fire path (pad -&gt;
/// LevelScene.AdvanceSoloFrame -&gt; LevelWeapons) and assert lift, flight and blast timing.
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
    /// holds each pre-step position followed by the retirement position.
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
    public void Slot3GrenadeDoesNotBlastOrKillShooterDuringFlight()
    {
        // jtbl_80011380: message 6 moves the kind-7 projectile; message 4 carries its blast.
        var scene = NewScene(out var weapons, out _);
        var player = scene.PlayerUnit!;
        int health = player.Health, deaths = player.DeathCount;
        scene.HeldPadWord = FireSlot3;
        for (int frame = 0; frame < 10 && weapons.Shots.Count == 0; frame++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        var shot = Assert.Single(weapons.Shots);
        scene.HeldPadWord = 0;
        for (int frame = 0; frame < 10; frame++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            Assert.Contains(shot, weapons.Shots);
            Assert.Equal(health, player.Health);
            Assert.Equal(deaths, player.DeathCount);
        }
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
        // The file word is 4096; gRegistryLoad.c:85-86 -> gScaleDefinitionSubrecordFields.c:33 stores
        // 4096 / 300 = 13 back into def + 0x12, the word gSpawnLobShot.c:113 reads (lh +0x06 << 4).
        // WeaponRegistryScalingTests pins the file word of the same record next to this sum.
        Assert.Equal(13, half.SpeedWord);
        Assert.Equal(0xC00, half.ArcWord); // def + 0x16 is not rescaled at load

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
        // gWeaponFireDispatch.c:146-150 built from the unlifted muzzle plus the owner axis. With the
        // registry word 13 the reciprocal chain keeps s0 positive, so none of the seven guarded
        // `divu`s sees a zero divisor; LobAndBeamTests pins this very call against the retail machine
        // code (velocity 28821, 55344, -354 for the muzzle of this scene).
        Assert.True(kind15);
        var origin = new[] { shot.Muzzle.X, shot.Muzzle.Y, shot.Muzzle.Z };
        var aim = new[] { weapons.LastMuzzle.X + walker.AxisX, weapons.LastMuzzle.Y + walker.AxisY,
            weapons.LastMuzzle.Z + walker.AxisZ };
        var velocity = LobMotion.Solve(half.SpeedWord << 4, origin, aim, half.ArcWord << 4);
        var expected = velocity.ToArray();
        MechMath.Normalize(expected);
        Assert.Equal(expected, spawnDirection);
        // A steep mortar lob: the vertical word dominates the planar one (|cos| * s1 vs sin * s1 of
        // func_8005E624, elevation from the "1 + sqrt" root), and the planar part points along +x,
        // the facing axis.
        Assert.True(velocity[1] > velocity[0] && velocity[0] > 0,
            $"not a steep lob along the facing axis: ({velocity[0]}, {velocity[1]}, {velocity[2]})");

        // Flight: gStepBurstProjectileMotion.c:136-138 bends the rise into a fall, the shot never
        // leaves the 0x58000 leash of gHandleProjectileMsg.c:158-160, and it ends on the floor-testing
        // ray of :144-149, which keeps the pre-step position - so the retirement position equals the
        // last position it held, unlike a leash retirement that happens after a step outward.
        Assert.True(positions.Count >= 3, "the shot retired before flying: " + positions.Count + " steps");
        Assert.True(positions[1].Y > positions[0].Y, "the shot does not rise on its first step");
        int apex = positions.Max(p => p.Y);
        Assert.True(apex > positions[0].Y && positions[^1].Y < apex, "the flight has no apex");
        foreach (var p in positions)
            Assert.True(EnemyMath.ApproxDistanceXz(new[] { p.X, p.Y, p.Z }, new[] { firer.X, firer.Y, firer.Z })
                <= LobShotLeash, $"shot left the leash at ({p.X:X}, {p.Z:X})");
        Assert.Equal(positions[^2], positions[^1]);
        Assert.DoesNotContain(shot, weapons.Shots);
    }

    [ConftFact]
    public void Slot3LobClearsStaleCompanionBeforeImpact()
    {
        var control = NewScene(out var controlWeapons, out var controlWalker);
        FireSlot3AndFly(control, controlWeapons, controlWalker, out _, out _, out _, out var flight);
        var impact = flight[^1];
        var scene = NewScene(out var weapons, out _);
        scene.HeldPadWord = FireSlot3;
        for (int i = 0; i < 10 && weapons.Shots.Count == 0; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        var shot = Assert.Single(weapons.Shots);
        scene.HeldPadWord = 0;
        var oldCompanion = scene.PlayerUnit!.ChildDC!;
        int oldId = oldCompanion.RuntimeId;
        scene.Entities!.AssignRuntimeId(oldCompanion); // simulate a recycled link: 80036BD4:131-133
        Assert.NotEqual(oldId, oldCompanion.RuntimeId);
        var probe = new BlastProbe(0x3FE0, impact.X, impact.Z, y: impact.Y);
        scene.Entities.ExtraRadialRecipients.Add(probe);
        for (int i = 0; i < 400 && weapons.Shots.Contains(shot); i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.DoesNotContain(shot, weapons.Shots);
        var area = Assert.Single(probe.AreaHits);
        Assert.Null(area.Source);
        Assert.Equal(0u, area.SourceWord);
    }

    [ConftFact]
    public void Slot3LobLeashExitDoesNotBlast()
    {
        var scene = NewScene(out var weapons, out _);
        scene.HeldPadWord = FireSlot3;
        for (int i = 0; i < 10 && weapons.Shots.Count == 0; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        var shot = Assert.Single(weapons.Shots);
        scene.HeldPadWord = 0;
        // 0x80036F58 directly retires beyond 0x58000, even when the flight step has a map hit.
        shot.Position[0] += LobShotLeash + 0x10000;
        var probe = new BlastProbe(0x3FE0, shot.X, shot.Z, y: shot.Y);
        scene.Entities!.ExtraRadialRecipients.Add(probe);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.DoesNotContain(shot, weapons.Shots);
        Assert.Empty(probe.AreaHits);
    }

    [ConftFact]
    public void Slot3LobShotBlastsOnceAtMapImpactNotDuringFlight()
    {
        // jtbl_80011380 maps message 6 to motion, message 4 to func_80036AB4.
        var probe = NewScene(out var probeWeapons, out var probeWalker);
        var probeShot = FireSlot3AndFly(probe, probeWeapons, probeWalker, out _, out _, out _, out var positions);
        Assert.DoesNotContain(probeShot, probeWeapons.Shots);
        Assert.Equal(positions[^2], positions[^1]); // floor ray keeps the pre-step position
        var launch = positions[0];
        var impact = positions[^1];
        int radius = probeShot.Definition.DamageWord << 4;
        Assert.True(EnemyMath.ApproxDistanceXz(new[] { launch.X, launch.Y, launch.Z },
            new[] { impact.X, impact.Y, impact.Z }) > radius);
        var scene = NewScene(out var weapons, out var walker);
        var atLaunch = new GrenadeTargetEntity(9101, launch.X, launch.Y, launch.Z);
        var atImpact = new GrenadeTargetEntity(9102, impact.X, impact.Y, impact.Z);
        var inside = new GrenadeTargetEntity(9103, impact.X + 0x1000, impact.Y, impact.Z);
        var beyond = new GrenadeTargetEntity(9104, impact.X + radius + 0x2000, impact.Y, impact.Z);
        foreach (var target in new[] { atLaunch, atImpact, inside, beyond })
            scene.Entities!.ExtraRadialRecipients.Add(target);
        var shot = FireSlot3AndFly(scene, weapons, walker, out _, out _, out _, out var flight);
        Assert.DoesNotContain(shot, weapons.Shots);
        Assert.Equal(positions, flight);
        Assert.Empty(atLaunch.Hits);
        var hit = Assert.Single(atImpact.Hits);
        var inner = Assert.Single(inside.Hits);
        Assert.Empty(beyond.Hits);
        Assert.True(inner.Amount > 0 && inner.Amount < hit.Amount);
        Assert.Same(scene.PlayerUnit!.ChildDC, hit.Source);
        Assert.Equal((uint)scene.PlayerUnit.RecordId, hit.SourceWord);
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
