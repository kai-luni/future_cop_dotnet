using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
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
/// <para>
/// The inside/outside regression drives a real gameplay impact instead of sending message 4 by
/// hand: <see cref="DriveRealImpact"/> flies a retail registry projectile through
/// <see cref="LevelScene.AdvanceSoloFrame"/>, whose shot update, pair-collision pass, message 11 and
/// deferred-update message 4 run the same chain retail runs (800271A4.c:182-200).
/// </para>
/// </summary>
public sealed class SkyCaptainRadialDamageTests
{
    private const int Strength = 1024;      // the projectile's +0x1A, the blast's arg1
    private const short RadiusWord = 0x80;  // +0xD0: the blast radius is RadiusWord << 8 = 0x8000
    private const int Radius = RadiusWord << 8;
    // 0x7000 from the drone: inside the 0x8000 blast, outside the direct-contact volume
    // (coord radius 10736 + the 0x4000 pair slack of 800620D8.c:59 needs >= 0x6A30).
    private const int InsideDistance = 0x7000;

    // The retail projectile the gameplay impact fires: CONFT registry slot 0x22, half B. Its def
    // +0x0E (DamageWord) 4096 makes the message-4 blast radius (4096 << 4) = 0x10000, its def +0x0C
    // (ObjWord00) 1000 is the +0x1A strength, and its arc word 4096 gives a 0x10000 leash, so the
    // shot is still alive on the frame its single 0x10000 retail tick lands on the impact point.
    private const byte GameplaySlotId = 0x22;
    private const int GameplayStrength = 1000; // def + 0x0C -> projectile +0x1A
    private const int GameplayRadius = 0x10000; // def + 0x0E << 4 -> blast radius
    // StepWord of the registry copy: def + 0x12 of 0x22 half b is 4096 in the file and 4096 / 300 = 13 in
    // the copy (gScaleDefinitionSubrecordFields.c:33 via gRegistryLoad.c:85-86), and def + 0x14 is zero,
    // so one retail tick of the mover is 13 << 4 = 208 units (func_80035B7C:441-450).
    private const int FlightStep = 208;
    private const int LeashRange = 0x10000;   // StepWord was also the leash before the load rule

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
    private static ProjectileContact ProjectileAt(EntityWorld world, int shooterRecordId, int x, int z,
        LiveEntity? source = null)
    {
        var projectile = new ProjectileContact(shooterRecordId, Strength, 0, x, z, 0,
            new ProjectileBlast(RadiusWord, 0, false, 0, 0, 0),
            blastSource: source, blastSourceId: source?.RuntimeId ?? 0);
        world.Spawn(projectile);
        return projectile;
    }

    /// <summary>What one real gameplay impact produced: the spawned projectile, the decoy it hit, the shot and the blast distance to the drone.</summary>
    private sealed record GameplayImpact(ProjectileContact Projectile, BlastProbe Decoy, Shot Shot, int Distance);

    /// <summary>
    /// The retail blasting projectile of the CONFT registry (slot 0x22, half B) and its model, with
    /// the definition words the flight relies on pinned so a mission change fails loudly.
    /// </summary>
    private static (ShotDefinition Definition, Model Model) BlastWeapon(LevelScene scene)
    {
        var definition = scene.Weapons!.Registry[GameplaySlotId].HalfB!;
        Assert.Equal(GameplayRadius >> 4, definition.DamageWord); // def + 0x0E: (4096 << 4) >> 8 = 0x100
        Assert.Equal(GameplayStrength, definition.ObjWord00);     // def + 0x0C -> +0x1A
        Assert.Equal(LeashRange, definition.Range);                // arc 4096 -> leash 0x10000
        Assert.Equal(FlightStep, definition.StepWord);             // speed 4096 -> 13, no alternate word
        Assert.Equal(0, definition.AltSpeed);                     // constant speed: the tick lands exactly
        Assert.Equal(1, definition.Flags);                        // bit 0 of +0xE4 clear: no distance scaling
        var model = new MisFile(LevelSceneRetirementTests.FindMission()!).Models.First(m => m.Id == definition.ModelId);
        return (definition, model);
    }

    /// <summary>
    /// Fires the registry's blasting projectile at a decoy entity through the scene's own frame
    /// pipeline - no message is sent by hand. <see cref="LevelScene.AdvanceSoloFrame"/> moves the
    /// shot (<c>AdvanceShots</c>), its pair-collision pass turns the contact into a spawned
    /// <see cref="ProjectileContact"/> and delivers message 11 (health -1), and the next frame's
    /// deferred-update pass (<c>gProcessDeferredEntityUpdates</c>) sends that projectile message 4,
    /// whose blast (func_80036624:164-174) walks the radial recipients. The impact point is
    /// <paramref name="impactX"/>/<paramref name="impactZ"/>, one 0x10000 flight step behind the
    /// shot's start along <paramref name="direction"/>.
    /// </summary>
    private static GameplayImpact DriveRealImpact(LevelScene scene, EntityWorld world, SkyCaptainTarget captain,
        int impactX, int impactZ, int[] direction)
    {
        var (definition, model) = BlastWeapon(scene);
        int y = captain.Coord!.Value.Y;
        // The decoy stands in for whatever the projectile hits in real play (the port's shot pass
        // only converts shots that touch an entity). It sits at the impact point and records the
        // message 9 records of the blast, so the test can prove the blast ran.
        var decoy = new BlastProbe(999, impactX, impactZ, y, 0x2000, LiveEntity.AlwaysActiveFlag, health: 5000);
        world.Spawn(decoy);
        // Pin the drone: the hover mover's speed word +0xF4 drives the per-frame position step
        // (800324E0 SteerTail), zero freezes the body so the impact geometry stays exact.
        scene.SkyCaptain!.Drone!.Body.F4 = 0;

        // One frame advances five retail ticks (RetailClock.TicksPerFrame), each adding
        // (direction * StepWord) >> 16, so the launch sits exactly five steps before the impact point
        // and the shot lands on it on the frame the pair pass runs.
        int stepX = (direction[0] * FlightStep) >> 16;
        int stepZ = (direction[2] * FlightStep) >> 16;
        var shot = new Shot(definition, model, impactX - 5 * stepX, y, impactZ - 5 * stepZ, 1.0, 90.0,
            direction: direction, positionDivisor: 1);
        scene.Weapons!.Shots.Add(shot);

        ProjectileContact? projectile = null;
        short contactHealth = 0;
        for (int frame = 0; frame < 12 && projectile is null; frame++)
        {
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            if (world.Units.OfType<ProjectileContact>().FirstOrDefault() is { } found)
            {
                projectile = found;
                contactHealth = found.Health;
            }
        }
        // The impact happened: the pair pass spawned the projectile and message 11 landed on it.
        Assert.NotNull(projectile);
        ProjectileContact impact = projectile;
        Assert.Equal(-1, contactHealth);
        Assert.Empty(scene.Weapons.Shots);                          // the contact consumed the shot
        Assert.Equal((impactX, impactZ), (impact.Position.X, impact.Position.Z));

        // The next frame's deferred-update pass sends the projectile message 4: blast, then retire.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.DoesNotContain(impact, world.Units);                 // message 4 retired it, the sweep freed it

        int distance = EnemyMath.ApproxDistanceXz(
            new[] { impact.Position.X, impact.Position.Y, impact.Position.Z },
            new[] { captain.GroundPosition.X, 0, captain.GroundPosition.Z });
        return new GameplayImpact(impact, decoy, shot, distance);
    }

    /// <summary>The pair-pass coordinate of a shot at the impact point, as <c>DeliverShotContacts</c> builds it.</summary>
    private static CollisionCoord ShotCoordAt(GameplayImpact impact)
    {
        var p = impact.Projectile.Position;
        return CollisionCoord.FromModel(p.X, p.Y, p.Z, impact.Shot.Model,
            basis: ShotMotion.FlightBasis(impact.Shot.Direction));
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
        // First, no direct contact: the pair pass of DeliverShotContact must reject this impact
        // geometry, so only the radial pass of the message-4 blast can reach the drone.
        var (_, model) = BlastWeapon(scene);
        var plannedCoord = CollisionCoord.FromModel(x, captain.Coord!.Value.Y, z, model,
            basis: ShotMotion.FlightBasis(new[] { 0x10000, 0, 0 }));
        Assert.False(EntityPairCollision.ReachesPartTest(captain.Coord!.Value, plannedCoord));

        int before = captain.Health;
        // The real gameplay impact: the scene's own update and collision cause message 4.
        var impact = DriveRealImpact(scene, world, captain, x, z, new[] { 0x10000, 0, 0 });

        // The impact occurred where aimed, still outside the direct-contact volume, and the
        // message-4 blast ran (the decoy at the impact point took its own message 9).
        Assert.False(EntityPairCollision.ReachesPartTest(captain.Coord!.Value, ShotCoordAt(impact)));
        Assert.Single(impact.Decoy.AreaHits);

        int expected = Falloff(GameplayStrength, GameplayRadius, impact.Distance);
        Assert.True(expected > 0);
        Assert.Equal(1, nines());                                   // exactly one message 9
        Assert.Equal(before - expected, captain.Health);            // ... of the PS1 falloff amount
        Assert.Equal(captain.Health, scene.SkyCaptain!.Drone!.Body.F1C);
    }

    [ConftFact]
    public void ProjectileBlastBeyondTheCutoffDealsNoDamage()
    {
        var (scene, world, captain, nines) = LoadScene();
        Assert.Same(captain, Assert.Single(world.ExtraRadialRecipients));

        var (dx, dz) = captain.GroundPosition;
        // At and beyond the blast radius the radial walk skips the drone (:168). The impact point
        // is one flight step further out, approached along +Z so the shot does not start on the
        // drone itself.
        int x = dx + GameplayRadius, z = dz;
        int before = captain.Health;
        int fe0 = scene.SkyCaptain!.Economy.FE0;

        var impact = DriveRealImpact(scene, world, captain, x, z, new[] { 0, 0, 0x10000 });

        // The impact still occurred and the blast still ran - only the drone is out of reach.
        Assert.True(impact.Distance >= GameplayRadius);
        Assert.False(EntityPairCollision.ReachesPartTest(captain.Coord!.Value, ShotCoordAt(impact)));
        Assert.Single(impact.Decoy.AreaHits);

        Assert.Equal(0, nines());
        Assert.Equal(before, captain.Health);
        Assert.Equal(fe0, scene.SkyCaptain!.Economy.FE0);           // no message 9, no player latch
    }

    [ConftFact]
    public void OmittingTheRadialRegistrationStarvesTheDroneOfTheSameRealImpact()
    {
        var (scene, world, captain, nines) = LoadScene();
        var (dx, dz) = captain.GroundPosition;
        int before = captain.Health;
        int fe0 = scene.SkyCaptain!.Economy.FE0;

        // The intentional omission: without the world's extras the radial walk of the message-4
        // blast never reaches the drone, so the same real impact must leave it untouched.
        world.ExtraRadialRecipients.Clear();
        var impact = DriveRealImpact(scene, world, captain, dx + InsideDistance, dz, new[] { 0x10000, 0, 0 });

        Assert.Single(impact.Decoy.AreaHits);                        // the impact and the blast ran
        Assert.Equal(0, nines());                                    // ... but the drone got nothing
        Assert.Equal(before, captain.Health);
        Assert.Equal(fe0, scene.SkyCaptain!.Economy.FE0);
    }

    [ConftFact]
    public void PlayerSourcedRadialHitSetsTheStrategicReactionTo5()
    {
        var (scene, world, captain, nines) = LoadScene();
        Assert.Equal(0, scene.SkyCaptain!.Economy.FE0);
        var (dx, dz) = captain.GroundPosition;

        var companion = Assert.IsType<PlayerCompanionEntity>(scene.PlayerUnit!.ChildDC);
        Assert.Equal(scene.Actor.Id, companion.RecordId);
        var projectile = ProjectileAt(world, scene.Actor.Id, dx + InsideDistance, dz, companion);
        projectile.HandleMessage(4, world, null);

        // func_80036624:173 forwards the saved companion; gHandleStrategicDroneMessage:163-170
        // compares that entity's +0x14 to the local player.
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

        var source = new BlastSource(scene.Actor.Id + 1);
        Assert.NotEqual(scene.Actor.Id, source.RecordId);
        var projectile = ProjectileAt(world, scene.Actor.Id + 1, dx + InsideDistance, dz, source);
        projectile.HandleMessage(4, world, null);

        Assert.Equal(1, nines());
        Assert.Equal(before, scene.SkyCaptain.Economy.FE0);         // latch is player-only
        Assert.True(captain.Health < captain.MaxHealth);            // ... but the damage is not
    }

    [ConftFact]
    public void NullSourcedRadialHitDoesNotSetTheStrategicReaction()
    {
        var (scene, world, captain, nines) = LoadScene();
        Assert.Equal(0, scene.SkyCaptain!.Economy.FE0);
        var (dx, dz) = captain.GroundPosition;

        // The projectile record still matches the player, but C checks the radial source pointer,
        // not the projectile tag (gHandleStrategicDroneMessage.c:163-170).
        var projectile = ProjectileAt(world, scene.Actor.Id, dx + InsideDistance, dz);
        projectile.HandleMessage(4, world, null);

        Assert.Equal(1, nines());
        Assert.Equal(0, scene.SkyCaptain.Economy.FE0);
        Assert.True(captain.Health < captain.MaxHealth);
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
