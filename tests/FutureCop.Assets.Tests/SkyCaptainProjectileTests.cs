using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class SkyCaptainProjectileTests
{
    [ConftFact]
    public void RetailCaptainInitializesAllThreeAttackSlots()
    {
        var scene = LoadScene();
        var drone = Assert.IsType<StrategicDrone>(scene.SkyCaptain!.Drone);
        Assert.Equal(7, Assert.IsType<AttackDefinition>(drone.BodySlot.Definition).Key);
        Assert.Equal(8, Assert.IsType<AttackDefinition>(drone.Slot0.Definition).Key);
        Assert.Equal(9, Assert.IsType<AttackDefinition>(drone.Slot1.Definition).Key);
    }

    /// <summary>
    /// Production-path proof that the Sky Captain actually fires on retail PA/CONFT.MIS: the
    /// type-0x25 slots acquire the player through the attack scheduler's own search
    /// (func_800600E8 -> func_8004E80C over the D_800A8F90 view that
    /// <see cref="LevelScene.AdvanceSoloFrame"/> syncs from D_8009FA58 each frame) and emit shots
    /// through func_8005F6E8 within a bounded number of frames - the +0x58 slot (definition key 8,
    /// type 3) spawns a func_8005E47C direct shot, the body +0xA0 slot (key 7, type 0x0C) a
    /// tracer beam, the +0x68 slot (key 9, type 4) a lob shot. No slot register is poked; every
    /// step runs through AdvanceSoloFrame's message-6 phase (800271A4.c:180 -> 800357C0 ->
    /// 8003532C.c:230-233 -> 80060238.c:285-286).
    /// </summary>
    [ConftFact]
    public void ProductionPath_CaptainAcquiresPlayerAndFiresWithinBoundedFrames()
    {
        var scene = LoadScene();
        var sky = scene.SkyCaptain!;
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        var fire = scene.EnemyFire!;
        // The scene wired the fire sinks of func_8005F6E8 (muzzle :191, shot :414-416, sound :452).
        Assert.NotNull(sky.AttackEnv.OnSpawnDirectShot);
        Assert.NotNull(sky.AttackEnv.TransformPartVertex);
        Assert.NotNull(sky.AttackEnv.OnPlaySound);

        // Park the walker inside the Captain's slot range (record +0x30 -> slot +0x0A,
        // 0x1800 &lt;&lt; 4 = 0x18000) in the live front cone of its basis row +0x44, re-parking
        // every frame. Todo 312 closed the recorded deviation: gInitStrategicDrone.c:141-147
        // now rewrites the body and slot-0 descriptor bits to |6 at round word 0 (refuse side
        // and back targets) and TickWorld.StepSlot feeds the owner's +0x44 facing, so the gate
        // of 8005F6E8.c:302-320 refuses a target parked at a fixed world direction unless it
        // lies in the front cone - the old fixed +X parking only fired because the owner's
        // facing word was zero (every target classified "side", which the record's own flags
        // allowed). Re-attach so ChaseCamera and ViewGroundAnchorTable[0] initialize at the
        // parked walker before frame 0: target acquisition uses the drone's own candidate
        // range (func_8004E5F0), while the muzzle gSpawnTypeAtOwner tail checks
        // gGetViewGroundAnchor against 0x1FFFF.
        var walker = scene.Walker!;
        walker.AxisX = walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
        ParkInFrontCone();
        scene.AttachWalker(walker);

        int shotFrame = -1;
        for (int f = 0; f < 120; f++)
        {
            ParkInFrontCone();
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            if (fire.ShotCount > 0)
            {
                shotFrame = f;
                break;
            }
        }

        void ParkInFrontCone()
        {
            // Entity +0x44 = the third basis row (800324E0.c:17), 16.16 scale.
            var facing = drone.Body.BasisRows[2];
            walker.X = drone.Body.Pos[0] + (int)((long)facing[0] * 0x8000 >> 16);
            walker.Y = drone.Body.Pos[1];
            walker.Z = drone.Body.Pos[2] + (int)((long)facing[2] * 0x8000 >> 16);
        }

        Assert.True(shotFrame >= 0, "the Sky Captain never emitted a direct shot within 120 frames");
        // The target was picked by the scheduler itself: the player view the frame sync
        // published into the Captain's D_800A8F90 view (UpdatePlayerTargets -> 8004E80C.c:113).
        var playerView = Assert.Single(sky.AttackEnv.Entities, e => e.Id == scene.Actor.Id);
        Assert.Same(playerView, drone.Slot0.Target18);
        Assert.Same(playerView, drone.BodySlot.Target18);

        // The request became a live shot: the key-8 definition's own bolt model (+0x20 aRSL word,
        // 8005F6E8.c:414-415), leaving the Captain's part-vertex muzzle (8005F6E8.c:191) towards
        // the player parked in the front cone.
        var definition = Assert.IsType<AttackDefinition>(drone.Slot0.Definition);
        Assert.Equal(8, definition.Key);
        var shot = Assert.Single(fire.ShotViews, v => v.ModelId == definition.ResolvedW20);
        long aimDot = (long)shot.DirX * (walker.X - shot.X) + (long)shot.DirZ * (walker.Z - shot.Z);
        Assert.True(aimDot > 0, $"the shot does not fly at the parked player (dir {shot.DirX},{shot.DirZ}).");
        // The muzzle is a vertex of the Captain's own model, added to the body position; PS1 model
        // vertices are s16, so the offset stays inside 0x8000.
        var body = drone.Body;
        Assert.InRange(shot.X, body.Pos[0] - 0x8000, body.Pos[0] + 0x8000);
        Assert.InRange(shot.Z, body.Pos[2] - 0x8000, body.Pos[2] + 0x8000);
        // The body slot's tracer (key 7, type 0x0C, 8005F6E8.c:323-344) and the +0x68 slot's lob
        // (key 9, type 4, :259-267), plus the gSpawnTypeAtOwner fire tail (:432-448) which the
        // frame drained into the level's muzzle effects.
        Assert.NotEmpty(sky.AttackEnv.TracerBeams);
        Assert.NotEmpty(sky.AttackEnv.LobShots);
        Assert.NotEmpty(fire.MuzzleEffects);
        Assert.NotEmpty(sky.AttackEnv.SoundsPlayed);
    }

    [ConftFact]
    public void LockedMinigunBurstDealsOneCallbackPerRound()
    {
        var scene = LoadScene();
        var target = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target);
        var weapons = scene.Weapons!;
        var definition = weapons.RecordOf(WeaponSlots.PrimarySlot)!.HalfA;
        Assert.Equal(0x0A, definition.Action);
        Assert.True(definition.ObjWord00 > 0);

        int before = target.Health;
        int ammo = weapons.Slots.Ammo[WeaponSlots.PrimarySlot];
        for (int i = 0; i < 12; i++)
        {
            AimAndAdvance(scene, target, WeaponInput.PrimaryMask);
            Assert.NotNull(scene.HudLockedTarget);
            Assert.Empty(weapons.Shots);
            Assert.All(weapons.Beams, beam =>
            {
                Assert.Same(target, beam.LockedTarget);
                Assert.False(beam.ClippedToGround);
            });
        }
        // Drain the last queued callback and let the existing visual tail expire without firing.
        for (int i = 0; i < Beam.LifeFrames; i++) AimAndAdvance(scene, target, 0);
        Assert.Empty(weapons.Beams);

        int spent = ammo - weapons.Slots.Ammo[WeaponSlots.PrimarySlot];
        Assert.True(spent > 1);
        Assert.Equal(before - spent * definition.ObjWord00, target.Health);
        Assert.Equal(target.Health, scene.SkyCaptain.Drone!.Body.F1C);
    }

    [ConftFact]
    public void PlayerProjectilesAloneDamageTheLiveCaptainAndShortenItsGauge()
    {
        var scene = LoadScene();
        var target = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target);
        var weapons = scene.Weapons!;
        scene.EnableFiring();
        Assert.Same(target, Assert.Single(weapons.ExtraHitTargets));
        int before = target.Health;
        int beforeFill = RenderGauge(scene);
        int ammo = weapons.Slots.Ammo[WeaponSlots.SecondarySlot];

        // CONFT's minigun uses action 0x0A (beam/part update), not a spawned bullet.
        // The secondary slot's action 3 spawns direct projectiles through the contact pass instead.
        var definition = weapons.RecordOf(WeaponSlots.SecondarySlot)!.HalfA;
        Assert.Equal(3, definition.Action);
        Assert.Equal(0, definition.DamageWord); // No blast: only projectile/body contact can hurt it.
        for (int i = 0; i < 40; i++)
        {
            // The smaller 3DBB part sits above the earlier coarse-only aim line.
            AimAndAdvance(scene, target, WeaponInput.SecondaryMask, muzzleHeight: 0x1C00);
            Assert.Empty(weapons.Beams);
        }

        Assert.True(weapons.Slots.Ammo[WeaponSlots.SecondarySlot] < ammo);
        Assert.True(target.Health < before, $"Projectile-only burst left health at {target.Health} (started at {before}).");
        Assert.Equal(target.Health, scene.SkyCaptain.Drone!.Body.F1C);
        int afterFill = RenderGauge(scene);
        Assert.True(afterFill < beforeFill, $"Captain's rendered gauge: {beforeFill} → {afterFill} pixels.");
    }

    private static LevelScene LoadScene()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        return scene;
    }

    private static void AimAndAdvance(LevelScene scene, SkyCaptainTarget target, uint trigger, int muzzleHeight = 0x2400)
    {
        // Keep the walker at flight height just behind the Captain's moving collision center so the
        // case exercises flight and contact, independently of terrain navigation or aim assist.
        var coord = target.Coord!.Value;
        var walker = scene.Walker!;
        walker.X = coord.X - 0xE000;
        walker.Y = coord.Y - muzzleHeight; // The arm muzzles sit above the walker's origin.
        walker.Z = coord.Z;
        walker.Angle = 0x400; // +X, approaching from inside the map's walker bounds.
        walker.AxisY = walker.AxisZ = walker.VelocityY = 0;
        walker.AxisX = 0x10000;
        scene.HeldPadWord = trigger;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
    }

    private static int RenderGauge(LevelScene scene)
    {
        byte[] rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
        var player = new HudGameBlock { Health = 100, MaxHealth = 100, Player = new() };
        InGameHud.Paint(rgb, player, new HudSession { Mode = 1 }, scene.HudGlobals(new HudGlobals()));
        // Count the lit fill down the outside column of the gauge, away from the white ticks.
        var plate = InGameHud.PlateColour;
        int fill = 0;
        for (int y = 158; y < 206; y++)
        {
            int at = (y * LevelScene.Width + 295) * 3;
            // The translucent plate is blended over the black buffer at half intensity.
            if (rgb[at] != plate.R / 2 || rgb[at + 1] != plate.G / 2 || rgb[at + 2] != plate.B / 2)
                fill++;
        }
        return fill;
    }
}
