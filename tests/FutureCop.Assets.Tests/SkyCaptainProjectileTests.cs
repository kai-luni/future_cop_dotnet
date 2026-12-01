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

    [ConftFact]
    public void MinigunBurstDealsTheSumOfItsFrameContacts()
    {
        var scene = LoadScene();
        var target = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target);
        var weapons = scene.Weapons!;
        Assert.Equal(0x0A, weapons.RecordOf(WeaponSlots.PrimarySlot)!.HalfA.Action);

        int before = target.Health;
        int damage = 0;
        for (int i = 0; i < 12; i++)
        {
            // AdvanceSoloFrame resolves the previous frame's beams before firing the next one.
            var beams = weapons.Beams.ToArray();
            AimAndAdvance(scene, target, WeaponInput.PrimaryMask);
            var coord = target.Coord!.Value;
            foreach (var beam in beams)
            {
                // The walker faces +X in this fixture; the nearest point is along that axis.
                int x = Math.Clamp(coord.X, beam.X, beam.End.X);
                var hitPoint = new CollisionCoord(x, beam.Y, beam.Z, 0, 0, 0);
                if (EntityPairCollision.ReachesPartTest(coord, hitPoint))
                    damage += (short)beam.Definition.ObjWord00;
            }
            Assert.Empty(weapons.Shots);
        }

        Assert.True(damage > 0);
        Assert.Equal(before - damage, target.Health);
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
