using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todos 87 and 90 through the production frame path: killing the walker through message 4
/// (the call gProcessDeferredEntityUpdates / LevelEnemyFire.DeliverPlayerHit make at health &lt; 0,
/// 8004CE04.c:59-60) must spawn the retirement effect and the debris once and hide the body, and the
/// respawn after the +0x318 countdown (gUpdatePlayerEntity.c:227-236 -> gRespawnPlayerEntity) must
/// restart both walker tracks at clip 0 with the spawn motion state (gResetCompoundEntityAnimation,
/// func_80051AF8). The scene-level tests need PA/CONFT.MIS; the model-level transfers of the C
/// expectations run asset-free.
/// </summary>
public class PlayerLifecycleDeathTests
{
    private sealed class StubSurface : IGroundSurface
    {
        public int X => 1;
        public int Z => 2;
        public int Yaw() => 0;
    }

    // ---- transferred C expectations, asset-free ------------------------------------------------

    [Fact]
    public void RetireThroughMessage4FiresTheRetiredHookOnceAndCountsDownToTheRespawn()
    {
        int retired = 0, respawned = 0;
        var unit = new PlayerUnit(12, 100, 200, 300, 1000, new PlayerUnitHooks
        {
            Retired = _ => retired++,
            Respawned = _ => respawned++,
        });
        var world = new EntityWorld();

        Assert.Equal(1, unit.HandleMessage(4, world, null));        // gRetirePlayerUnit.c:96-98
        Assert.Equal(1, retired);                                   // :97-100 fires the hook once
        Assert.Equal(1, unit.DeathCount);
        Assert.True(unit.Dead);                                     // :107 flags24 |= 0xA5
        Assert.Equal(PlayerUnit.RespawnTicks, unit.RespawnTimer318); // :105 byte DE clear = 1200
        Assert.Equal(0, unit.HandleMessage(4, world, null));        // :101-103 already retired
        Assert.Equal(1, retired);

        unit.Tick(PlayerUnit.RespawnTicks - 1);                     // gUpdatePlayerEntity.c:227-231
        Assert.Equal(1, unit.RespawnTimer318);
        Assert.True(unit.Dead);
        Assert.Equal(0, respawned);
        unit.Tick(1);                                               // :232-236 clears 0xA6, respawns
        Assert.Equal(1, respawned);                                 // gRespawnPlayerEntity:169-177
        Assert.False(unit.Dead);
        Assert.Equal(0, unit.RespawnTimer318);
        Assert.Equal(1000, unit.Health);                            // :166 full health
        Assert.Equal(0, unit.GaugeCharge);
        Assert.Equal(100, unit.WorldX);                             // :138 checkpoint Vec3
        Assert.Equal(200, unit.WorldY);
        Assert.Equal(300, unit.WorldZ);

        // gRetirePlayerUnit.c:93-105 reads and clears info+0xDE, not the death count.
        Assert.Equal(1, unit.HandleMessage(4, world, null));
        Assert.Equal(2, retired);
        Assert.Equal(PlayerUnit.RespawnTicks, unit.RespawnTimer318);
    }

    // ---- scene-level production path (needs PA/CONFT.MIS) --------------------------------------

    private static LevelScene CreateScene()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        return scene;
    }

    [ConftFact]
    public void SinkingStateSelectsQuickTimerAndSuppressesSessionDeathEffects()
    {
        var scene = CreateScene();
        var walker = scene.Walker!;
        // This is a transferred unit-level C case, not evidence that CONFT produces the state.
        // The actual shipped surface writer is separately exercised in RetirementHornTests.
        MechWalker.ApplySurfaceAttribute(walker, scene.WalkerWorld!, 1);
        Assert.Equal(1, walker.Grab);
        var player = scene.PlayerUnit!;
        Assert.Equal(1, player.HandleMessage(4, scene.Entities!, null));
        Assert.Equal(PlayerUnit.QuickRespawnTicks, player.RespawnTimer318); // gRetirePlayerUnit.c:93-105
        Assert.Equal(0, walker.Grab);
        Assert.Empty(scene.DeathEffects);
        Assert.Empty(scene.ArmyAttackWorld!.TypeAtOwnerSpawns);
    }

    [Fact]
    public void RadialMessageFlagsCompanionBeforePlayerDamageGate()
    {
        var world = new EntityWorld();
        PlayerCompanionEntity? companion = null;
        bool flaggedAtDamageGate = false;
        var player = new PlayerUnit(12, 100, 200, 300, 1000, new PlayerUnitHooks
        {
            Invulnerable = _ =>
            {
                flaggedAtDamageGate = (companion!.Flags & LiveEntity.DamagedFlag) != 0;
                return true;
            },
        });
        companion = player.SpawnCompanion(world);
        // gHandlePlayerEntityMsg.c:113 flags the companion before gApplyPlayerHitDamage at :115.
        // gStepEntityBaseCountdown.c:80-83 returns zero without side effects; the radial
        // producer normally suppresses zero amounts at gApplyRadialContactDamage.c:202.
        player.HandleMessage(9, world, new AreaHit(0, null, 0));
        Assert.False(flaggedAtDamageGate);
        Assert.Equal(0u, companion.Flags & LiveEntity.DamagedFlag);
        player.HandleMessage(9, world, new AreaHit(0, null, 116));
        Assert.True(flaggedAtDamageGate);
    }

    [ConftFact]
    public void RadialMessage9RunsBaseCountdownButVetoesThePlayerAsItsOwnSource()
    {
        var scene = CreateScene();
        var player = scene.PlayerUnit!;
        var world = scene.Entities!;
        var companion = Assert.IsType<PlayerCompanionEntity>(player.ChildDC);
        var source = world.Units.First(e => e.RuntimeId > 0 && !ReferenceEquals(e, player));
        short start = player.Health;
        uint playerFlags = player.Flags, companionFlags = companion.Flags;
        int scripts = 0;
        player.DamageScript = 1;
        world.OnScript = (entity, _, _, _) => { if (ReferenceEquals(entity, player)) scripts++; };

        // Transfer gHandlePlayerEntityMsg.c:105-115 and gStepEntityBaseCountdown.c:80-103.
        player.HandleMessage(9, world, new AreaHit(0, player, 116));
        Assert.Equal(start, player.Health);
        Assert.Equal(playerFlags, player.Flags);
        Assert.Equal(companionFlags, companion.Flags);
        Assert.Equal(0, scripts);

        player.Invulnerability326 = 1;
        player.HandleMessage(9, world, new AreaHit((uint)source.RecordId, source, 116));
        Assert.Equal(start, player.Health); // ordinary hit is invulnerable, after base subtract/restore
        Assert.Equal(1, scripts);           // but the base countdown still runs its script
        Assert.NotEqual(0u, player.Flags & LiveEntity.DamagedFlag);
        Assert.NotEqual(0u, companion.Flags & LiveEntity.DamagedFlag);
    }

    [ConftFact]
    public void KillingTheWalkerThroughMessage4SpawnsEffectAndDebrisOnceAndHidesTheBodyUntilRespawn()
    {
        var scene = CreateScene();
        var player = scene.PlayerUnit!;
        var walker = scene.Walker!;
        var camera = new LevelCamera(30.0, 35.0, 0x1C00);

        scene.Render(camera);
        Assert.True(scene.MechFaces > 50, "the living walker is drawn");

        // The death position is the synced model coordinate of the unit.
        var (dx, dy, dz) = (player.WorldX, player.WorldY, player.WorldZ);
        Assert.Equal(walker.X, dx);
        Assert.Equal(walker.Y, dy);
        Assert.Equal(walker.Z, dz);

        // Message 4 of the player handler (8004CE04.c:59-60 sends it at health < 0).
        Assert.Equal(1, player.HandleMessage(4, new EntityWorld(), null));
        Assert.True(player.Dead);
        Assert.Equal(PlayerUnit.RespawnTicks, player.RespawnTimer318);

        // gRetirePlayerUnit.c:97: one kind-7 effect at the child's +0x5C aim point (position + 0x400).
        var effect = Assert.Single(scene.DeathEffects);
        Assert.Equal(LevelScene.RetirementEffectKind, effect.Kind);
        Assert.Equal(dx, effect.X);
        Assert.Equal(dy + LevelEnemyFire.AimHeight, effect.Y);
        Assert.Equal(dz, effect.Z);
        Assert.Equal(0, effect.Age);

        // gRetirePlayerUnit.c:98-99: debris columns 3 and 9 of the player spawn bank (row 1),
        // recorded once through the shared gSpawnTypeAtOwner path at the death position.
        var spawns = scene.ArmyAttackWorld!.TypeAtOwnerSpawns;
        Assert.Equal(2, spawns.Count);
        Assert.Equal(LevelScene.RetireDebrisColumnOwner, spawns[0].Column);
        Assert.Equal(LevelScene.RetireDebrisColumnChild, spawns[1].Column);
        byte[] mission = File.ReadAllBytes(scene.MissionPath);
        foreach (var spawn in spawns)
        {
            Assert.Equal(0, spawn.OwnerRet);
            Assert.Equal(new[] { dx, dy, dz }, spawn.Position);
            Assert.Equal(EnemySpawnTable.Resolve(mission, 1, (byte)spawn.Column)?.Kind ?? 0, spawn.Kind);
        }
        // The retire guard of :101-103: a second message 4 adds nothing.
        Assert.Equal(0, player.HandleMessage(4, new EntityWorld(), null));
        Assert.Single(scene.DeathEffects);
        Assert.Equal(2, spawns.Count);

        // The body is hidden while dead (retail's 0x800000 flag hides the corpse), the host's
        // DrawMech flag itself stays untouched, and the effect is drawn on top.
        scene.Render(camera);
        Assert.True(scene.DrawMech);
        Assert.Equal(0, scene.MechFaces);
        Assert.Equal(4, scene.DeathEffectLines);

        // One production frame drains the debris into the fire view's effect markers.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Empty(scene.ArmyAttackWorld!.TypeAtOwnerSpawns);
        var muzzles = scene.EnemyFire!.MuzzleEffects;
        Assert.Contains(muzzles, m => m.Column == LevelScene.RetireDebrisColumnOwner && m.X == dx && m.Y == dy && m.Z == dz);
        Assert.Contains(muzzles, m => m.Column == LevelScene.RetireDebrisColumnChild && m.X == dx && m.Y == dy && m.Z == dz);
        Assert.Single(scene.DeathEffects);

        // The respawn countdown (1200 ticks, 8 per frame) ends in the respawn; the body comes back
        // through the same frame path. The kind-7 effect does not expire with it: retail retires it by
        // the 0x58000 horizontal distance rule of gHandleProjectileMsg.c:158-160, and the derived
        // window (LevelScene.DeathEffectLifetime = 1515 ticks) outlives the countdown.
        int frames = 0;
        while (player.Dead && frames++ < 400) scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.False(player.Dead, $"respawn timer={player.RespawnTimer318} after {frames} frames");
        Assert.Equal(player.MaxHealth, player.Health);
        Assert.True(Assert.Single(scene.DeathEffects).Age >= PlayerUnit.RespawnTicks,
            "the effect outlives the respawn countdown");
        scene.Render(camera);
        Assert.True(scene.MechFaces > 50, "the respawned walker is drawn again");
        Assert.Equal(4, scene.DeathEffectLines);
    }

    [ConftFact]
    public void RetirementEffectIsRetiredAtTheDistanceDerivedFrame()
    {
        var scene = CreateScene();
        var player = scene.PlayerUnit!;

        // gRetirePlayerUnit.c:97 spawns the kind-7 effect; its handler gHandleProjectileMsg
        // (func_80036E6C) has no frame counter and retires it only when
        // gApproximateDistanceXzHalfMin(position, spawnSnapshot) > 0x58000
        // (gHandleProjectileMsg.c:158-160). The shortest legal life is an axis-aligned flight at the
        // fastest launch speed of the (rand & 0xF) | 0xE0 band: 0xEF * 300 * 218 >> 16 = 238 position
        // units per tick, so 0x58000 / 238 = 1515 ticks (LevelScene.DeathEffectLifetime).
        Assert.Equal(238, LevelScene.DeathEffectFastestStepPerTick);
        Assert.Equal(1515, LevelScene.DeathEffectLifetime);
        Assert.Equal(8, RetailClock.LocomotionTicks);      // one solo step ages the effect by 8 ticks

        Assert.Equal(1, player.HandleMessage(4, new EntityWorld(), null));
        Assert.Single(scene.DeathEffects);

        // 189 frames * 8 ticks = 1512 ticks still fit the window (1512 + 8 > 1515 only on the next
        // frame), so the effect is alive through frame 189 and gone on frame 190.
        for (int frame = 1; frame <= 189; frame++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            Assert.Single(scene.DeathEffects);
        }
        Assert.Equal(1512, scene.DeathEffects[0].Age);

        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Empty(scene.DeathEffects);
    }

    [ConftFact]
    public void RespawnRestartsBothTracksAtClipZeroAndClearsMotionStateAndFlags()
    {
        var scene = CreateScene();
        var player = scene.PlayerUnit!;
        var walker = scene.Walker!;

        // Sync the unit coordinate with the walker, then move the walker off the checkpoint and
        // dirty the animation/motion state the way a death mid-fall or mid-action leaves it.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Equal((walker.X, walker.Y, walker.Z), (player.WorldX, player.WorldY, player.WorldZ));
        var (homeX, homeY, homeZ) = player.Checkpoint;
        walker.X = homeX + 0x800;
        walker.Y = homeY - 0x400;
        walker.Z = homeZ + 0x800;
        MechAnimation.Play(walker.Track, 5, 1, 0);
        MechAnimation.Play(walker.CompanionTrack, 2, 1, 0);
        walker.State = 9;
        walker.Bits = 0x85;
        walker.Clip = 5;
        walker.Wall = 0xFF;
        walker.Timer = 9;
        walker.Idle = 9;
        walker.Lift = 5;
        walker.LiftHeight = 6;
        walker.VelocityX = 44;
        walker.Speed = 55;
        walker.Platform = new StubSurface();
        walker.Form = 1;
        walker.Request = 1;
        walker.Lock = 1;
        walker.Progress = 0x8000;
        walker.Bank = 0x123;
        walker.Throttle = 0x456;
        walker.ShiftX = 77;
        walker.Grab = 1;
        walker.Hazard = 1;
        walker.Slow = 2;
        walker.ImpulseY = 66;
        walker.MotionX = 111;
        walker.MotionY = -22;
        walker.MotionZ = 33;
        walker.NormalX = 1;
        walker.NormalY = 0;
        walker.NormalZ = 1;

        Assert.Equal(1, player.HandleMessage(4, new EntityWorld(), null));
        int frames = 0;
        while (player.Dead && frames++ < 400) scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.False(player.Dead, $"respawn timer={player.RespawnTimer318} after {frames} frames");

        // gRespawnPlayerEntity:138: the checkpoint position comes back.
        Assert.Equal((homeX, homeY, homeZ), (walker.X, walker.Y, walker.Z));

        // func_80051AF8 (walker branch, unkAD == 0): both tracks restart at clip 0.
        var bodyClip = walker.Track.Clips![0];
        Assert.Equal(0, walker.Track.ClipIndex);
        Assert.Equal(0, walker.Track.Index);
        Assert.Equal(0, walker.Track.Elapsed);
        Assert.Equal(bodyClip.Start, walker.Track.Frame);
        Assert.Equal(walker.Track.Frame, walker.InstanceFrame);
        if (walker.CompanionTrack.Clips is not null)
        {
            Assert.Equal(0, walker.CompanionTrack.ClipIndex);
            Assert.Equal(walker.CompanionTrack.Clips[0].Start, walker.CompanionTrack.Frame);
        }
        // func_800518A8 at t = 0 rebuilt the footprint of the rest frame.
        Assert.Equal(174, walker.Footprint[1]);

        // The motion, state and flag words are back at the gInitPlayerUnit spawn values.
        Assert.Equal(0, walker.Clip);
        Assert.Equal(0, walker.Wall);
        Assert.Equal(1, walker.Bits);
        Assert.Equal(0, walker.State);
        Assert.Equal(0, walker.Timer);
        Assert.Equal(0, walker.Idle);
        Assert.Equal(0, walker.Lift);
        Assert.Equal(0, walker.LiftHeight);
        Assert.Equal(0, walker.VelocityX);
        Assert.Equal(0, walker.VelocityY);
        Assert.Equal(0, walker.VelocityZ);
        Assert.Equal(0, walker.Speed);
        Assert.Null(walker.Platform);
        Assert.Equal(0, walker.Form);
        Assert.Equal(0, walker.Request);
        Assert.Equal(0, walker.Lock);
        Assert.Equal(0, walker.Progress);
        Assert.Equal(0, walker.Bank);
        Assert.Equal(0, walker.Throttle);
        Assert.Equal(0, walker.ShiftX);
        Assert.Equal(0, walker.ShiftY);
        Assert.Equal(0, walker.ShiftZ);
        Assert.Equal(0, walker.Grab);
        Assert.Equal(0, walker.Hazard);
        Assert.Equal(0, walker.Slow);
        Assert.Equal(0, walker.ImpulseX);
        Assert.Equal(0, walker.ImpulseY);
        Assert.Equal(0, walker.ImpulseZ);
        Assert.Equal(0, walker.MotionX);
        Assert.Equal(0, walker.MotionY);
        Assert.Equal(0, walker.MotionZ);
        Assert.Equal(0, walker.NormalX);
        Assert.Equal(0x10000, walker.NormalY);
        Assert.Equal(0, walker.NormalZ);

        // The first movement input continues from the reset: forward (0x40000000, MechWalker's
        // move = 3 branch) leaves the idle state or moves the body within a few frames.
        bool moved = false;
        for (int i = 0; i < 30 && !moved; i++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0x40000000, AnalogPad.Digital);
            moved = walker.State != 0 || walker.X != homeX || walker.Y != homeY || walker.Z != homeZ;
        }
        Assert.True(moved, "no movement input was accepted after the respawn reset");
    }
}
