using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 59: retail's radial pass (func_800410BC) walks D_800A8F98, the list gCullActiveEntitiesSolo
/// fills from D_8009FA40 - the type-0x25 Sky Captain is a normal member there, so a projectile blast
/// (func_80036624:164-174) or beam spread (func_8006B23C:356) that misses the drone's direct-contact
/// volume still sends it message 9 with the linear falloff strength. The port keeps the drone's
/// target block outside <see cref="EntityWorld.Units"/>, so it joins the same walk through
/// <see cref="EntityWorld.ExtraRadialRecipients"/> (wired once by <c>LevelScene</c> when the drone
/// joins the world), and the drone's message-9 arm of 800357C0.c:163-170 latches the player source
/// onto gGameSession +0xE0 = 5.
/// </summary>
public sealed class SkyCaptainRadialDamageTests
{
    private const int Strength = 1024;      // the projectile's +0x1A, the blast's arg1
    private const short RadiusWord = 0x80;  // +0xD0: the blast radius is RadiusWord << 8 = 0x8000
    private const int Radius = RadiusWord << 8;
    // 0x7000 from the drone: inside the 0x8000 blast, outside the direct-contact volume
    // (coord radius 10736 + the 0x4000 pair slack of 800620D8.c:59 needs >= 0x6A30).
    private const int InsideDistance = 0x7000;
    private const int CutoffDistance = Radius; // :168 skips at and beyond the radius

    private static (LevelScene Scene, EntityWorld World, SkyCaptainTarget Captain, Func<int> Nines) LoadScene()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        var world = scene.Weapons!.BeamHitWorld!;
        var captain = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target);
        // The captain's damage script is set (CONFT record 287, script 1807), so every message 9 the
        // base handler steps through runs world.OnScript - counting those calls counts the messages.
        Assert.NotEqual(0, captain.DamageScript);
        int nines = 0;
        world.OnScript = (entity, _, _, _) => { if (ReferenceEquals(entity, captain)) nines++; };
        return (scene, world, captain, () => nines);
    }

    /// <summary>A production projectile (func_80036624) whose message 4 runs its blast.</summary>
    private static ProjectileContact ProjectileAt(EntityWorld world, int shooterRecordId, int x, int z)
    {
        var projectile = new ProjectileContact(shooterRecordId, Strength, 0, x, z, 0,
            new ProjectileBlast(RadiusWord, 0, false, 0, 0, 0));
        world.Spawn(projectile);
        return projectile;
    }

    /// <summary>
    /// The message-9 strength of gApplyRadialContactDamage.c:194-205, straight from the C macros:
    /// MULU16 for the factor, MUL16 then &gt;&gt; 16 for the remaining distance.
    /// </summary>
    private static int Falloff(int strength, int radius, int d)
    {
        unchecked
        {
            int a0 = strength << 16;
            int half = radius >> 1;
            uint r = (uint)(((ulong)(uint)(a0 < 0 ? -a0 : a0) * (0x80000000u / (uint)half)) >> 16); // MULU16
            int s0 = radius - d;
            s0 = (int)(((long)s0 * (int)r) >> 16);                                                // MUL16
            return s0 >> 16;
        }
    }

    [ConftFact]
    public void FalloffHelperMatchesTheKnownCResult()
    {
        // tests/host/radial-blast harness row and ProjectileRadialBlastTests: strength 40,
        // radius 0x2000, distance 0x400 -> 35.
        Assert.Equal(35, Falloff(40, 0x2000, 0x400));
    }

    [ConftFact]
    public void ProjectileBlastOutsideDirectContactDeliversExactlyOneMessage9WithTheFalloff()
    {
        var (scene, world, captain, nines) = LoadScene();
        // Registered once, outside the entity list: retail's cull keeps the drone in D_800A8F98,
        // the port walks its target block through the world's extras.
        Assert.Same(captain, Assert.Single(world.ExtraRadialRecipients));
        Assert.DoesNotContain(captain, world.Units);

        var (dx, dz) = captain.GroundPosition;
        int x = dx + InsideDistance, z = dz;
        // Outside the drone's direct-contact volume: the pair pass of DeliverShotContact must
        // reject this geometry, so only the radial pass can reach the drone.
        var shotCoord = new CollisionCoord(x, 0, z, 0, 0, 0);
        Assert.False(EntityPairCollision.ReachesPartTest(captain.Coord!.Value, shotCoord));

        int before = captain.Health;
        var projectile = ProjectileAt(world, scene.Actor.Id, x, z);

        int result = projectile.HandleMessage(4, world, null); // func_80036624 case 4: blast, then retire

        int expected = Falloff(Strength, Radius, InsideDistance);
        Assert.True(expected > 0);
        Assert.Equal(1, result);
        Assert.Equal(1, nines());                                   // exactly one message 9
        Assert.Equal(before - expected, captain.Health);            // ... of the PS1 falloff amount
        Assert.Equal(captain.Health, scene.SkyCaptain!.Drone!.Body.F1C);
    }

    [ConftFact]
    public void ProjectileBlastBeyondTheCutoffDealsNoDamage()
    {
        var (scene, world, captain, nines) = LoadScene();
        var (dx, dz) = captain.GroundPosition;
        int x = dx + CutoffDistance, z = dz;                        // d == radius: :168 skips

        int before = captain.Health;
        var projectile = ProjectileAt(world, scene.Actor.Id, x, z);
        projectile.HandleMessage(4, world, null);

        Assert.Equal(0, nines());
        Assert.Equal(before, captain.Health);
        Assert.Equal(0, scene.SkyCaptain!.Economy.FE0);             // no message 9, no player latch
    }

    [ConftFact]
    public void PlayerSourcedRadialHitSetsTheStrategicReactionTo5()
    {
        var (scene, world, captain, nines) = LoadScene();
        Assert.Equal(0, scene.SkyCaptain!.Economy.FE0);
        var (dx, dz) = captain.GroundPosition;

        var projectile = ProjectileAt(world, scene.Actor.Id, dx + InsideDistance, dz);
        projectile.HandleMessage(4, world, null);

        // The projectile's source word is the shooter id | 0x8000 (8005E47C.c:73); the drone's
        // message-9 latch strips it and matches the local player (800357C0.c:163-170).
        Assert.Equal(1, nines());
        Assert.Equal(5, scene.SkyCaptain.Economy.FE0);              // gGameSession +0xE0 = 5
        Assert.True(captain.Health < captain.MaxHealth);            // the damage still lands
    }

    [ConftFact]
    public void NonPlayerSourcedRadialHitDoesNotSetTheStrategicReaction()
    {
        var (scene, world, captain, nines) = LoadScene();
        int before = scene.SkyCaptain!.Economy.FE0;
        var (dx, dz) = captain.GroundPosition;

        var projectile = ProjectileAt(world, scene.Actor.Id + 1, dx + InsideDistance, dz);
        projectile.HandleMessage(4, world, null);

        Assert.Equal(1, nines());
        Assert.Equal(before, scene.SkyCaptain.Economy.FE0);         // latch is player-only
        Assert.True(captain.Health < captain.MaxHealth);            // ... but the damage is not
    }

    [ConftFact]
    public void DirectProjectileContactStillDamagesTheDrone()
    {
        var (scene, world, captain, _) = LoadScene();
        int before = captain.Health;
        // The pair pass of DeliverShotContact delivers message 11 with the projectile as payload.
        var projectile = ProjectileAt(world, scene.Actor.Id, captain.GroundPosition.X, captain.GroundPosition.Z);
        projectile.Word1A = 100;

        captain.HandleMessage(11, world, projectile);

        Assert.Equal(before - 100, captain.Health);
        Assert.Equal(captain.Health, scene.SkyCaptain!.Drone!.Body.F1C);
    }

    [ConftFact]
    public void RearmAddsNoDuplicateRecipientAndTheNextBlastIsStillSingle()
    {
        var (scene, world, captain, nines) = LoadScene();
        var drone = scene.SkyCaptain!.Drone!;

        // Kill the drone and let the frame's message 4 count the corpse down into the rearm
        // (800357C0.c:148-161 -> gRearmDroneWander), through the scene's own Advance path.
        drone.Body.FA = 5;
        drone.Body.F100 = 1;
        captain.Health = -1;
        scene.SkyCaptain.Advance(4, pos => 0x100000);

        Assert.Equal(captain.MaxHealth, captain.Health);            // re-armed to the spawn health
        Assert.Same(captain, Assert.Single(world.ExtraRadialRecipients)); // no duplicate recipient

        var (dx, dz) = captain.GroundPosition;
        var projectile = ProjectileAt(world, scene.Actor.Id, dx + InsideDistance, dz);
        int before = captain.Health;
        projectile.HandleMessage(4, world, null);

        Assert.Equal(1, nines());                                   // still exactly one message 9
        Assert.Equal(before - Falloff(Strength, Radius, InsideDistance), captain.Health);
    }
}
