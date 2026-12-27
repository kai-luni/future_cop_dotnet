using System.Reflection;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// TODOs 357 and 358 production-path regressions:
/// - Enemy fire and player-weapon fire against companion-only, player-only, and both-hull overlaps
///   with exact source, receiver, LIFO callback order (player before companion, projectile msg 11
///   before target msg 11), and health before/after.
/// - Player message-10 veto leaving the shot unconsumed (D3).
/// - Deferred message 4 in <see cref="LevelScene"/>'s deferred pass for both enemy fire and
///   player-weapon fire, carrying <c>+0x8C</c> to retail kill-credit counters (Sky Captain in solo,
///   rival player in 2P, D1/D4).
/// - Real RPNS VM op-47 tag query order (companion before player, including pre-sweep vs post-sweep),
///   2P Crime War co-op damage mirroring, real <see cref="PickupItems"/> healing, and session vs
///   non-session retirement/respawn masks (D5/D6).
/// </summary>
public sealed class PlayerCompanionShotContactTests
{
    private const string Conft = "PA/CONFT.MIS";
    private const string M2c = "CW/M2C.MIS";

    private static LevelScene CreateSoloConft()
    {
        var scene = new LevelScene(RetailMissions.Find(Conft)!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        return scene;
    }

    private static LevelScene CreateSplitConft()
    {
        var frontEnd = new PrecinctAssaultFrontEnd();
        frontEnd.SelectPrecinctAssault2P(3);
        Assert.Equal(1, frontEnd.Session.Split);
        var scene = new LevelScene(RetailMissions.Find(Conft)!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring(frontEnd.Session);
        scene.EnableSecondPlayer();
        return scene;
    }

    private static LevelScene CreateCrimeWar2P()
    {
        var frontEnd = new PrecinctAssaultFrontEnd();
        frontEnd.SelectCrimeWar2P(3);
        var scene = new LevelScene(RetailMissions.Find(M2c)!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring(frontEnd.Session);
        scene.EnableSecondPlayer();
        return scene;
    }

    private static int ReadResultsDefaultsWord(LevelScene scene, int index)
    {
        var field = typeof(LevelScene).GetField("_resultsDefaults",
            BindingFlags.NonPublic | BindingFlags.Instance)!;
        var defaults = Assert.IsType<PlayerStatWords>(field.GetValue(scene));
        return defaults[index];
    }

    /// <summary>
    /// Executes real RPNS bytecode for op 47 (<c>gSendMessageByTag</c>, <c>gInterpretEntityScript.c:372-378</c>):
    /// pushes <paramref name="tag"/> via op 5 (<c>arg1</c>), pushes <paramref name="selector"/>,
    /// runs op 47 (<c>0x2F</c>), stores into <c>ScriptVars[60]</c>, and returns that word.
    /// </summary>
    private static int ExecuteVmOp47(RpnsVmState vm, int tag, int selector)
    {
        byte[] bytecode =
        {
            0x05,                             // op 5: push caller arg1 = tag
            (byte)(0x80 | (selector & 0x0F)), // push small literal selector (0..15)
            0x2F,                             // op 47: gSendMessageByTag(tag, selector)
            0xBC, 0x20,                       // op 32: gScriptVmVars[60] = answer
            0x00,                             // stop
        };
        RpnsScriptVm.Execute(bytecode, vm, arg1: tag);
        return vm.ScriptVars[60];
    }

    private static SpawnedCsacUnit SpawnConftTank(LevelScene scene, int? team = null)
    {
        string path = RetailMissions.Find(Conft)!;
        var record = MissionEntities.Parse(File.ReadAllBytes(path)).First(r =>
            r.Type == 5 && r.Container == EntityContainer.Csac && r.U8(0x24) == 6);
        if (team.HasValue) record = record with { Team = team.Value };
        var spawner = scene.CsacSpawner!;
        return Assert.IsType<SpawnedCsacUnit>(spawner.TrySpawn(spawner.Register(record)!, 1));
    }

    /// <summary>
    /// Computes the exact real Y coordinates on CONFT's unmodified walker hull and companion turret
    /// for companion-only, player-only, and both-hull overlaps against a shot model.
    /// </summary>
    private static (CollisionCoord PlayerCoord, CollisionCoord CompanionCoord, int BoltModelId, Model BoltModel)
        RealCoords(LevelScene scene)
    {
        var walker = scene.Walker!;
        var player = scene.PlayerUnit!;
        var companion = Assert.IsType<PlayerCompanionEntity>(player.ChildDC);
        var playerCoord = CollisionCoord.FromModel(walker.X, walker.Y, walker.Z,
            scene.Parts[0].Model, walker.InstanceFrame, walker.Basis);
        var companionCoord = companion.PairCoord!.Value;
        // Key 6 attack definition's real bolt model (+0x20 aRSL entry).
        var table = scene.ArmyAttackWorld!.Table!;
        var def = table.Entries[EnemyAttackScheduler.FindEffectKeyIndex(table, 6)];
        var boltModel = scene.ModelById(def.ResolvedW20)!;
        return (playerCoord, companionCoord, def.ResolvedW20, boltModel);
    }

    private static bool Overlaps(CollisionCoord target, Model boltModel, int x, int y, int z)
    {
        var shotCoord = CollisionCoord.FromModel(x, y, z, boltModel,
            basis: ShotMotion.FlightBasis(new[] { 0x10000, 0, 0 }));
        return EntityPairCollision.ReachesPartTest(target, shotCoord)
            && EntityPairCollision.PartHitMask(target, shotCoord) != 0;
    }

    private static int FindY(CollisionCoord playerCoord, CollisionCoord companionCoord, Model boltModel,
        int x, int z, bool wantPlayer, bool wantCompanion)
    {
        int low = Math.Min(playerCoord.Y, companionCoord.Y) - 0x4000;
        int high = Math.Max(playerCoord.Y, companionCoord.Y) + 0x4000;
        for (int y = low; y <= high; y += 0x100)
        {
            if (Overlaps(playerCoord, boltModel, x, y, z) == wantPlayer
                && Overlaps(companionCoord, boltModel, x, y, z) == wantCompanion)
                return y;
        }
        throw new InvalidOperationException(
            $"No real Y found for wantPlayer={wantPlayer}, wantCompanion={wantCompanion} " +
            $"(playerY={playerCoord.Y}, companionY={companionCoord.Y}).");
    }

    // ---- TODO 357: Enemy-fire companion-only, player-only, both-hull (LIFO order) --------------

    [ConftFact]
    public void EnemyFire_CompanionOnly_PlayerOnly_AndBothHulls_FollowLifoOrderAndMirrorHealth()
    {
        // 1. Companion-only overlap with unmodified CompanionPairCoord through real AdvanceSoloFrame.
        {
            var scene = CreateSoloConft();
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            var player = scene.PlayerUnit!;
            var companion = Assert.IsType<PlayerCompanionEntity>(player.ChildDC);
            var shooter = SpawnConftTank(scene);
            var (playerCoord, companionCoord, boltModelId, boltModel) = RealCoords(scene);
            int yCompOnly = FindY(playerCoord, companionCoord, boltModel, companionCoord.X, companionCoord.Z,
                wantPlayer: false, wantCompanion: true);
            short before = player.Health;

            // Queue at gSpawnDirectShot boundary with the real attack def (damage 50, speed 0x100 -> 0x1000/tick).
            var def = new AttackDefinition { Type = 2, W0C = 50, W12 = 0x100, ResolvedW20 = boltModelId };
            int step = 0x1000 * RetailClock.LocomotionTicks;
            scene.ArmyAttackWorld!.DirectShots.Add(new DirectSpawnArgs(shooter.AttackSlot!, def,
                companionCoord.X - step, yCompOnly, companionCoord.Z, 0x10000, 0, 0, 0, 2, 0, 0, 0, 0, null)
            {
                ShooterRecordId = shooter.RecordId,
                Kind = (byte)shooter.Team,
            });

            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

            Assert.Equal(before - 50, player.Health);
            Assert.Equal(before - 50, companion.Health);
            Assert.Equal(1, scene.EnemyFire!.HitsDelivered);
            var contact = Assert.Single(scene.Entities!.Units.OfType<ProjectileContact>());
            Assert.Equal((shooter.RecordId | 0x8000) & 0xFFFF, contact.RecordId);
            Assert.Equal(-1, contact.Health);
            Assert.Equal(0, scene.EnemyFire.ShotCount);
        }

        // 2. Player-only overlap with unmodified poses through real AdvanceSoloFrame.
        {
            var scene = CreateSoloConft();
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            var player = scene.PlayerUnit!;
            var companion = Assert.IsType<PlayerCompanionEntity>(player.ChildDC);
            var shooter = SpawnConftTank(scene);
            var (playerCoord, companionCoord, boltModelId, boltModel) = RealCoords(scene);
            int yPlayerOnly = FindY(playerCoord, companionCoord, boltModel, playerCoord.X, playerCoord.Z,
                wantPlayer: true, wantCompanion: false);
            short before = player.Health;

            var def = new AttackDefinition { Type = 2, W0C = 50, W12 = 0x100, ResolvedW20 = boltModelId };
            int step = 0x1000 * RetailClock.LocomotionTicks;
            scene.ArmyAttackWorld!.DirectShots.Add(new DirectSpawnArgs(shooter.AttackSlot!, def,
                playerCoord.X - step, yPlayerOnly, playerCoord.Z, 0x10000, 0, 0, 0, 2, 0, 0, 0, 0, null)
            {
                ShooterRecordId = shooter.RecordId,
                Kind = (byte)shooter.Team,
            });

            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

            Assert.Equal(before - 50, player.Health);
            Assert.Equal(before - 50, companion.Health);
            Assert.Equal(1, scene.EnemyFire!.HitsDelivered);
            var contact = Assert.Single(scene.Entities!.Units.OfType<ProjectileContact>());
            Assert.Equal((shooter.RecordId | 0x8000) & 0xFFFF, contact.RecordId);
            Assert.Equal(-1, contact.Health);
        }

        // 3. Both-hull overlap: proves exact LIFO callback order (player BEFORE companion, and
        //    projectile msg 11 BEFORE target msg 11) and two owner hits from one single bolt.
        {
            var scene = CreateSoloConft();
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            var player = scene.PlayerUnit!;
            var companion = Assert.IsType<PlayerCompanionEntity>(player.ChildDC);
            var shooter = SpawnConftTank(scene);
            var (playerCoord, companionCoord, boltModelId, boltModel) = RealCoords(scene);
            int yBoth = FindY(playerCoord, companionCoord, boltModel, playerCoord.X, playerCoord.Z,
                wantPlayer: true, wantCompanion: true);
            short before = player.Health;

            // Wrap the existing production InstanceCoord delegate (forwarding unchanged to
            // CompanionPairCoord) to observe state at the exact instant companion is offered.
            var origCoord = companion.InstanceCoord!;
            short? healthWhenCompanionOffered = null;
            int? hitsWhenCompanionOffered = null;
            short? contactHealthWhenCompanionOffered = null;
            companion.InstanceCoord = () =>
            {
                var c = origCoord();
                if (scene.EnemyFire!.ShotCount > 0 && healthWhenCompanionOffered is null)
                {
                    healthWhenCompanionOffered = player.Health;
                    hitsWhenCompanionOffered = scene.EnemyFire.HitsDelivered;
                    contactHealthWhenCompanionOffered = scene.Entities!.Units
                        .OfType<ProjectileContact>().FirstOrDefault()?.Health;
                }
                return c;
            };

            var def = new AttackDefinition { Type = 2, W0C = 50, W12 = 0x100, ResolvedW20 = boltModelId };
            int step = 0x1000 * RetailClock.LocomotionTicks;
            scene.ArmyAttackWorld!.DirectShots.Add(new DirectSpawnArgs(shooter.AttackSlot!, def,
                playerCoord.X - step, yBoth, playerCoord.Z, 0x10000, 0, 0, 0, 2, 0, 0, 0, 0, null)
            {
                ShooterRecordId = shooter.RecordId,
                Kind = (byte)shooter.Team,
            });

            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

            // At the moment companion was offered, player had ALREADY taken hit #1 and projectile
            // had ALREADY received msg 11 (val1c = -1), proving LIFO order player -> companion.
            Assert.Equal((short)(before - 50), healthWhenCompanionOffered);
            Assert.Equal(1, hitsWhenCompanionOffered);
            Assert.Equal((short)-1, contactHealthWhenCompanionOffered);

            // Then companion forwarded hit #2 to player: total 2 hits (100 damage) from one bolt.
            Assert.Equal(before - 100, player.Health);
            Assert.Equal(before - 100, companion.Health);
            Assert.Equal(2, scene.EnemyFire!.HitsDelivered);
            var contact = Assert.Single(scene.Entities!.Units.OfType<ProjectileContact>());
            Assert.Equal((shooter.RecordId | 0x8000) & 0xFFFF, contact.RecordId);
            Assert.Equal(-1, contact.Health);
            Assert.Equal(0, scene.EnemyFire.ShotCount);
        }
    }

    /// <summary>
    /// Real scheduler-fired enemy shot (no <c>DirectShots.Add</c> injection): a spawned CONFT tank
    /// fires through <c>EnemyAttackScheduler</c> -> <c>EnemyWeaponFire</c> -> <c>LevelEnemyFire</c>
    /// at the walker's elevated companion turret and hits the companion without touching the hull.
    /// </summary>
    [ConftFact]
    public void EnemyFire_RealSchedulerShot_HitsCompanionOnly()
    {
        var scene = CreateSoloConft();
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        var player = scene.PlayerUnit!;
        var companion = Assert.IsType<PlayerCompanionEntity>(player.ChildDC);
        var walker = scene.Walker!;
        var shooter = SpawnConftTank(scene, team: 3 - scene.Objectives!.Score.PlayerTeams[0]);
        var (playerCoord, companionCoord, _, boltModel) = RealCoords(scene);
        int yCompOnly = FindY(playerCoord, companionCoord, boltModel, companionCoord.X, companionCoord.Z,
            wantPlayer: false, wantCompanion: true);
        short before = player.Health;

        // Place the tank elevated so its real horizontal shot travels at yCompOnly through the
        // companion turret and above the walker hull.
        int hitFrame = -1;
        for (int frame = 0; frame < 400 && hitFrame < 0; frame++)
        {
            shooter.X = walker.X;
            shooter.Y = yCompOnly - LevelEnemyFire.AimHeight;
            shooter.Z = walker.Z + 0x4000;
            shooter.DirX = 0;
            shooter.DirZ = -0x10000;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            if (player.Health < before) hitFrame = frame;
        }

        Assert.True(hitFrame >= 0, "scheduler-fired enemy shot never reached companion");
        Assert.Equal(before - 50, player.Health);
        Assert.Equal(before - 50, companion.Health);
        Assert.Equal(1, scene.EnemyFire!.HitsDelivered);
    }

    /// <summary>
    /// D3: when a player's message-10 callback vetoes a pair (here a non-session retired player
    /// whose handler became <c>gHandleRetiredPlayerMsg</c>, which returns 0 to message 10 while
    /// keeping flag 4 clear and <c>RuntimeId &gt; 0</c>), <see cref="LevelEnemyFire"/> must neither
    /// consume the shot nor increment <see cref="LevelEnemyFire.HitsDelivered"/>.
    /// </summary>
    [ConftFact]
    public void EnemyFire_PlayerMessage10Veto_DoesNotConsumeShotOrMarkHit()
    {
        var scene = CreateSoloConft();
        // Flip session mode to non-session (0) and retire player so both player and companion carry
        // RetiredHandlerActive (msg 10 returns 0, flag 4 stays 0, RuntimeId > 0).
        scene.PurchasePads!.VmState.GameSession[RpnsVmState.SessionGameMode] = 0;
        var player = scene.PlayerUnit!;
        var companion = Assert.IsType<PlayerCompanionEntity>(player.ChildDC);
        Assert.Equal(1, player.HandleMessage(4, scene.Entities!, null));
        Assert.True(player.RetiredHandlerActive);
        Assert.True(companion.RetiredHandlerActive);
        Assert.Equal(0u, player.Flags & 4u);
        Assert.True(player.RuntimeId > 0);
        Assert.Equal(0, player.HandleMessage(10, scene.Entities!, companion));

        var shooter = SpawnConftTank(scene);
        var (playerCoord, _, boltModelId, _) = RealCoords(scene);
        var def = new AttackDefinition { Type = 2, W0C = 50, W12 = 0x100, W16 = 0x1000, ResolvedW20 = boltModelId };
        scene.ArmyAttackWorld!.DirectShots.Add(new DirectSpawnArgs(shooter.AttackSlot!, def,
            playerCoord.X - 0x1000, playerCoord.Y, playerCoord.Z, 0x10000, 0, 0, 0, 2, 0, 0, 0, 0, null)
        {
            ShooterRecordId = shooter.RecordId,
            Kind = (byte)shooter.Team,
        });

        scene.EnemyFire!.Sync(scene.CsacSpawner!.SpawnedUnits, playerCoord.X, playerCoord.Y, playerCoord.Z, player.Team);
        scene.EnemyFire.Tick(1, player, playerCoord, scene.Entities!);

        Assert.Equal(0, scene.EnemyFire.HitsDelivered);
        Assert.Equal(1, scene.EnemyFire.ShotCount);
        Assert.Empty(scene.Entities!.Units.OfType<ProjectileContact>());
    }

    // ---- TODO 357: Player-weapon fire in 2P split-screen (companion-only, player-only, both) ---

    [ConftFact]
    public void PlayerWeaponFire_CompanionOnly_PlayerOnly_AndBothHulls_FollowLifoOrderAndVetoSelf()
    {
        static Shot FireRealP1Shot(LevelScene scene)
        {
            var weapons = scene.Weapons!;
            weapons.Equip(WeaponSlots.DefaultSlotIds);
            for (int i = 0; i < 10 && weapons.Shots.Count == 0; i++)
                scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, WeaponInput.SecondaryMask, AnalogPad.Digital, 0, AnalogPad.Digital);
            Assert.NotEmpty(weapons.Shots);
            return weapons.Shots[0];
        }

        // Helper: run one split-screen scenario with P1's real fired shot placed to hit P2's
        // companion only, P2's hull only, or both hulls, and verify P1's own companion is never hit.
        foreach (var mode in new[] { (Player: false, Comp: true), (Player: true, Comp: false), (Player: true, Comp: true) })
        {
            var scene = CreateSplitConft();
            var p1 = scene.PlayerUnit!;
            var p2 = scene.SecondPlayerUnit!;
            var p2Body = scene.SecondPlayer!;
            var p2Comp = Assert.IsType<PlayerCompanionEntity>(p2.ChildDC);
            short p1Start = p1.Health;
            short p2Start = p2.Health;

            // Place P2 on solid ground within P1's shot leash range (0x6000 east of P1), so P2 takes
            // zero fall damage and P1's real weapon shot reaches P2 within its retail leash.
            p2Body.X = scene.Walker!.X + 0x6000;
            p2Body.Z = scene.Walker.Z;
            p2Body.Y = LevelGround.Height(scene.Map, p2Body.X, 0, p2Body.Z, out _);
            (p2.WorldX, p2.WorldY, p2.WorldZ) = (p2Body.X, p2Body.Y, p2Body.Z);
            scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
            p1Start = p1.Health;
            p2Start = p2.Health;

            var shot = FireRealP1Shot(scene);
            int damage = unchecked((short)shot.Definition.ObjWord00);
            Assert.True(damage > 0);
            // P1's own hull and companion were never hit by P1's own shot (14-bit owner-id veto).
            Assert.Equal(p1Start, p1.Health);
            Assert.Equal(p1Start, p1.ChildDC!.Health);

            var p2HullCoord = CollisionCoord.FromModel(p2Body.X, p2Body.Y, p2Body.Z,
                scene.Parts[0].Model, p2Body.InstanceFrame, p2Body.Basis);
            var p2CompCoord = p2Comp.PairCoord!.Value;
            int targetY = FindY(p2HullCoord, p2CompCoord, shot.Model, p2Body.X, p2Body.Z, mode.Player, mode.Comp);

            // Aim the fired shot horizontally into P2's unmodified ground pose, one frame away.
            shot.Direction[0] = 0x10000;
            shot.Direction[1] = 0;
            shot.Direction[2] = 0;
            int nextSpeed = ShotMotion.AdvanceSpeed(shot.SpeedScale, shot.SpeedWord << 4, shot.Definition.AltSpeed, RetailClock.TicksPerFrame);
            int step = nextSpeed * RetailClock.TicksPerFrame;
            shot.Position[0] = p2Body.X - step;
            shot.Position[1] = targetY;
            shot.Position[2] = p2Body.Z;

            // Wrap P2 companion's existing InstanceCoord delegate to prove LIFO order on both-hull overlap.
            var origCoord = p2Comp.InstanceCoord!;
            short? p2HealthWhenCompVisited = null;
            short? projectileHealthWhenCompVisited = null;
            p2Comp.InstanceCoord = () =>
            {
                var c = origCoord();
                if (mode.Player && mode.Comp && p2HealthWhenCompVisited is null
                    && scene.Entities!.Units.OfType<ProjectileContact>().Any())
                {
                    p2HealthWhenCompVisited = p2.Health;
                    projectileHealthWhenCompVisited = scene.Entities.Units.OfType<ProjectileContact>().Last().Health;
                }
                return c;
            };

            scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

            int expectedHits = (mode.Player ? 1 : 0) + (mode.Comp ? 1 : 0);
            Assert.Equal(p2Start - expectedHits * damage, p2.Health);
            Assert.Equal(p2Start - expectedHits * damage, p2Comp.Health);
            Assert.Equal(p1Start, p1.Health);

            var contact = Assert.Single(scene.Entities!.Units.OfType<ProjectileContact>());
            Assert.Equal((p1.RecordId | 0x8000) & 0xFFFF, contact.RecordId);
            Assert.Equal(p1.RecordId & 0x3FFF, contact.RecordId & 0x3FFF);
            Assert.Equal(-1, contact.Health);

            if (mode.Player && mode.Comp)
            {
                // Player hull was hit BEFORE companion, and projectile msg 11 ran BEFORE target msg 11.
                Assert.Equal((short)(p2Start - damage), p2HealthWhenCompVisited);
                Assert.Equal((short)-1, projectileHealthWhenCompVisited);
            }
        }
    }

    // ---- TODO 357 Acceptance 2: Source +0x8C, Kill Credit, and Deferred Message 4 --------------

    /// <summary>
    /// Solo Precinct Assault: a lethal Sky Captain shot through the companion records <c>+0x8C</c>,
    /// defers message 4 to the next frame's <c>RunDeferredUpdates</c>, increments the victim's
    /// death count (<c>Stats[11]</c>) and First Death stamp (<c>Word32(0x10)</c>), and credits
    /// Sky Captain (<c>_resultsDefaults[10]</c> = <c>D_8009F9EC-&gt;unk134 + 0x3C</c>). A lethal tank
    /// shot does NOT credit Sky Captain.
    /// </summary>
    [ConftFact]
    public void SoloEnemyFireKill_DefersMessage4AndCreditsSkyCaptainOnly()
    {
        var scene = CreateSoloConft();
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        var player = scene.PlayerUnit!;
        var companion = Assert.IsType<PlayerCompanionEntity>(player.ChildDC);
        var skyTarget = Assert.IsType<SkyCaptainTarget>(scene.SkyCaptain!.Target);
        var tank = SpawnConftTank(scene);
        var (playerCoord, companionCoord, boltModelId, boltModel) = RealCoords(scene);
        int yCompOnly = FindY(playerCoord, companionCoord, boltModel, companionCoord.X, companionCoord.Z,
            wantPlayer: false, wantCompanion: true);

        // First: lethal shot from Sky Captain (D_8009F9EC) hitting companion only.
        player.Health = 20;
        companion.Health = 20;
        Assert.Equal(0, ReadResultsDefaultsWord(scene, 10));
        Assert.Equal(0, scene.Walker!.Stats[11]);
        Assert.Equal(0, scene.Walker.Stats.Word32(0x10));

        var def = new AttackDefinition { Type = 2, W0C = 50, W12 = 0x100, ResolvedW20 = boltModelId };
        int step = 0x1000 * RetailClock.LocomotionTicks;
        scene.ArmyAttackWorld!.DirectShots.Add(new DirectSpawnArgs(tank.AttackSlot!, def,
            companionCoord.X - step, yCompOnly, companionCoord.Z, 0x10000, 0, 0, 0, 2, 0, 0, 0, 0, null)
        {
            ShooterRecordId = skyTarget.RecordId,
            Kind = (byte)skyTarget.Team18,
        });

        // Frame N (contact frame): health < 0, +0x8C set, message 4 NOT delivered yet!
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Equal(-30, player.Health);
        Assert.Equal(-30, companion.Health);
        Assert.False(player.Dead);
        Assert.Equal(0, player.DeathCount);
        Assert.NotEqual(0u, player.SourceUnitWord);
        var killer = Assert.IsType<ProjectileContact>(
            scene.Entities!.FindUnitById(unchecked((int)(player.SourceUnitWord & 0x3FFFFFFF))));
        Assert.Equal(skyTarget.RecordId & 0x3FFF, killer.RecordId & 0x3FFF);
        Assert.Equal(0, ReadResultsDefaultsWord(scene, 10));
        Assert.Equal(0, scene.Walker.Stats[11]);

        // Frame N+1 (deferred pass): RunDeferredUpdates sends message 4 before retiring the projectile.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.True(player.Dead);
        Assert.Equal(1, player.DeathCount);
        Assert.Equal(1, ReadResultsDefaultsWord(scene, 10));
        Assert.Equal(1, scene.Walker.Stats[11]);
        Assert.True(scene.Walker.Stats.Word32(0x10) > 0);
        Assert.Empty(scene.Entities.Units.OfType<ProjectileContact>());

        // Wait for respawn, then kill with an ordinary tank (NOT Sky Captain): Sky Captain credit stays 1.
        for (int i = 0; i < 400 && player.Dead; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.False(player.Dead);
        player.Health = 20;
        companion.Health = 20;
        (playerCoord, companionCoord, _, _) = RealCoords(scene);
        scene.ArmyAttackWorld.DirectShots.Add(new DirectSpawnArgs(tank.AttackSlot!, def,
            companionCoord.X - step, yCompOnly, companionCoord.Z, 0x10000, 0, 0, 0, 2, 0, 0, 0, 0, null)
        {
            ShooterRecordId = tank.RecordId,
            Kind = (byte)tank.Team,
        });
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.False(player.Dead);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.True(player.Dead);
        Assert.Equal(2, player.DeathCount);
        Assert.Equal(1, ReadResultsDefaultsWord(scene, 10));
        Assert.Equal(2, scene.Walker.Stats[11]);
    }

    /// <summary>
    /// 2P Precinct Assault (D4 + D1): P1's real weapon shot kills P2 through P2's companion.
    /// Message 4 is NOT sent on the contact frame; the next frame's <c>RunDeferredUpdates</c>
    /// retires P2 while the lethal <see cref="ProjectileContact"/> still has its runtime id,
    /// crediting P1's <c>Stats[10]</c> (<c>info + 0x14</c>) and P2's <c>Stats[11]</c> / First Death.
    /// </summary>
    [ConftFact]
    public void TwoPlayerWeaponKill_ViaCompanion_DefersMessage4AndCreditsRival()
    {
        var scene = CreateSplitConft();
        var p1 = scene.PlayerUnit!;
        var p2 = scene.SecondPlayerUnit!;
        var p2Body = scene.SecondPlayer!;
        var p2Comp = Assert.IsType<PlayerCompanionEntity>(p2.ChildDC);

        // Place P2 on solid ground within P1's shot leash range, then fire P1's real weapon.
        p2Body.X = scene.Walker!.X + 0x6000;
        p2Body.Z = scene.Walker.Z;
        p2Body.Y = LevelGround.Height(scene.Map, p2Body.X, 0, p2Body.Z, out _);
        (p2.WorldX, p2.WorldY, p2.WorldZ) = (p2Body.X, p2Body.Y, p2Body.Z);
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

        var weapons = scene.Weapons!;
        weapons.Equip(WeaponSlots.DefaultSlotIds);
        for (int i = 0; i < 10 && weapons.Shots.Count == 0; i++)
            scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, WeaponInput.SecondaryMask, AnalogPad.Digital, 0, AnalogPad.Digital);
        var shot = weapons.Shots[0];
        int damage = unchecked((short)shot.Definition.ObjWord00);

        var p2HullCoord = CollisionCoord.FromModel(p2Body.X, p2Body.Y, p2Body.Z,
            scene.Parts[0].Model, p2Body.InstanceFrame, p2Body.Basis);
        var p2CompCoord = p2Comp.PairCoord!.Value;
        int yCompOnly = FindY(p2HullCoord, p2CompCoord, shot.Model, p2Body.X, p2Body.Z,
            wantPlayer: false, wantCompanion: true);

        shot.Direction[0] = 0x10000;
        shot.Direction[1] = 0;
        shot.Direction[2] = 0;
        int nextSpeed = ShotMotion.AdvanceSpeed(shot.SpeedScale, shot.SpeedWord << 4, shot.Definition.AltSpeed, RetailClock.TicksPerFrame);
        int step = nextSpeed * RetailClock.TicksPerFrame;
        shot.Position[0] = p2Body.X - step;
        shot.Position[1] = yCompOnly;
        shot.Position[2] = p2Body.Z;

        // Leave P2 with less than one hit's health.
        p2.Health = (short)(damage - 5);
        p2Comp.Health = p2.Health;
        Assert.Equal(0, scene.Walker!.Stats[10]);
        Assert.Equal(0, p2Body.Stats[11]);

        // Frame N (contact frame): P2 health goes to -5, +0x8C records P1's projectile, still alive!
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Equal(-5, p2.Health);
        Assert.Equal(-5, p2Comp.Health);
        Assert.False(p2.Dead);
        Assert.Equal(0, p2.DeathCount);
        var killer = Assert.IsType<ProjectileContact>(
            scene.Entities!.FindUnitById(unchecked((int)(p2.SourceUnitWord & 0x3FFFFFFF))));
        Assert.Equal(p1.RecordId & 0x3FFF, killer.RecordId & 0x3FFF);
        Assert.Equal(0, scene.Walker.Stats[10]);

        // Frame N+1 (deferred pass): RunDeferredUpdates retires P2 and credits P1's Stats[10].
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.True(p2.Dead);
        Assert.Equal(1, p2.DeathCount);
        Assert.Equal(1, scene.Walker.Stats[10]);
        Assert.Equal(1, p2Body.Stats[11]);
        Assert.True(p2Body.Stats.Word32(0x10) > 0);
        Assert.Empty(scene.Entities.Units.OfType<ProjectileContact>());
    }

    // ---- TODO 358: Real VM op-47 tag query, 2P Crime War co-op damage, healing, retire/respawn -

    [ConftFact]
    public void RealVmOp47TagQuery_ReachesCompanionFirstAndReflectsMirroredDamage()
    {
        var scene = CreateSoloConft();
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        var vm = scene.PurchasePads!.VmState;
        var player = scene.PlayerUnit!;
        var companion = Assert.IsType<PlayerCompanionEntity>(player.ChildDC);
        int tag = player.RecordId;

        // Real RPNS VM op 47 returns companion's words (specifically elevated model-point-0 Y != player Y).
        Assert.Equal(companion.Health, ExecuteVmOp47(vm, tag, 0));
        Assert.Equal(companion.Word50, ExecuteVmOp47(vm, tag, 1));
        Assert.Equal(companion.Word54, ExecuteVmOp47(vm, tag, 2));
        Assert.NotEqual(player.Word54, ExecuteVmOp47(vm, tag, 2));
        Assert.Equal(companion.Word58, ExecuteVmOp47(vm, tag, 3));
        Assert.Equal(companion.Word84, ExecuteVmOp47(vm, tag, 4));
        Assert.Equal(companion.Group17, ExecuteVmOp47(vm, tag, 7));
        Assert.Equal(companion.Team18, ExecuteVmOp47(vm, tag, 8));

        // Damage through real enemy fire updates both player and companion; op 47 selector 0 sees it.
        var shooter = SpawnConftTank(scene);
        var (playerCoord, _, boltModelId, _) = RealCoords(scene);
        short before = player.Health;
        var def = new AttackDefinition { Type = 2, W0C = 50, W12 = 0x100, ResolvedW20 = boltModelId };
        int step = 0x1000 * RetailClock.LocomotionTicks;
        scene.ArmyAttackWorld!.DirectShots.Add(new DirectSpawnArgs(shooter.AttackSlot!, def,
            playerCoord.X - step, playerCoord.Y, playerCoord.Z, 0x10000, 0, 0, 0, 2, 0, 0, 0, 0, null)
        {
            ShooterRecordId = shooter.RecordId,
            Kind = (byte)shooter.Team,
        });
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.Equal(before - 50, player.Health);
        Assert.Equal(before - 50, companion.Health);
        Assert.Equal(before - 50, ExecuteVmOp47(vm, tag, 0));
    }

    /// <summary>
    /// Real 2P Crime War (<c>SelectCrimeWar2P</c>, <c>gGameSession-&gt;unk5C == 0</c>) on CW/M2C.MIS:
    /// a real enemy-fire hit on P1 mirrors health to BOTH players AND BOTH companions, and real VM
    /// op-47 tag queries on BOTH player tags return the updated health. Also verifies pre-sweep vs
    /// post-sweep companion tag resolution (D7.3) and non-session deferred retirement handlers.
    /// </summary>
    [MissionFact(M2c)]
    public void CrimeWar2P_CoOpDamageMirrorsBothPlayersAndCompanions_AndNonSessionRetiresCleanly()
    {
        var scene = CreateCrimeWar2P();
        var vm = scene.PurchasePads!.VmState;
        Assert.Equal(0, vm.GameSession[RpnsVmState.SessionGameMode]);
        var p1 = scene.PlayerUnit!;
        var p2 = scene.SecondPlayerUnit!;
        var c1 = Assert.IsType<PlayerCompanionEntity>(p1.ChildDC);
        var c2 = Assert.IsType<PlayerCompanionEntity>(p2.ChildDC);
        short p1Before = p1.Health;
        short p2Before = p2.Health;

        // Advance one frame so positions and targets are synced.
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        var p1Coord = CollisionCoord.FromModel(scene.Walker!.X, scene.Walker.Y, scene.Walker.Z,
            scene.Parts[0].Model, scene.Walker.InstanceFrame, scene.Walker.Basis);

        // Deliver a real enemy shot to P1 through EnemyFire.
        var def = new AttackDefinition { Type = 2, W0C = 40, W12 = 0x100 };
        var slot = new AttackSlot { Definition = def };
        int step = 0x1000 * RetailClock.LocomotionTicks;
        scene.ArmyAttackWorld!.DirectShots.Add(new DirectSpawnArgs(slot, def,
            p1Coord.X - step, p1Coord.Y, p1Coord.Z, 0x10000, 0, 0, 0, 2, 0, 0, 0, 0, null)
        {
            ShooterRecordId = 0x1999,
            Kind = 2,
        });
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);

        // Co-op shared damage (gApplyPlayerHitDamage.c:99-109 -> gApplyPlayerHealthDamage.c:101-102):
        // both players AND both companions drop by 40, and VM op 47 sees it on both tags.
        Assert.Equal(p1Before - 40, p1.Health);
        Assert.Equal(p1Before - 40, c1.Health);
        Assert.Equal(p2Before - 40, p2.Health);
        Assert.Equal(p2Before - 40, c2.Health);
        Assert.Equal(p1Before - 40, ExecuteVmOp47(vm, p1.RecordId, 0));
        Assert.Equal(p2Before - 40, ExecuteVmOp47(vm, p2.RecordId, 0));

        // D7.3: in non-session mode, companion message 4 clears RuntimeId to 0; BEFORE sweep it
        // still answers tag queries (gSendMessageByTag.c:44-49), and AFTER sweep the player answers.
        Assert.Equal(1, c2.HandleMessage(4, scene.Entities!, null));
        Assert.Equal(0, c2.RuntimeId);
        Assert.Equal(c2.Word54, ExecuteVmOp47(vm, p2.RecordId, 2)); // still companion pre-sweep
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.True(c2.SweptFromList);
        Assert.Equal(p2.Word54, ExecuteVmOp47(vm, p2.RecordId, 2)); // falls through to player post-sweep

        // Non-session lethal damage on P1 through real enemy fire retires P1 in the next frame's
        // deferred pass with retired handlers active (gRetirePlayerUnit.c:132-137) and op 47 answering 0.
        int p1IdBefore = p1.RuntimeId;
        p1.Health = 10;
        c1.Health = 10;
        p1Coord = CollisionCoord.FromModel(scene.Walker!.X, scene.Walker.Y, scene.Walker.Z,
            scene.Parts[0].Model, scene.Walker.InstanceFrame, scene.Walker.Basis);
        scene.ArmyAttackWorld.DirectShots.Add(new DirectSpawnArgs(slot, def,
            p1Coord.X - step, p1Coord.Y, p1Coord.Z, 0x10000, 0, 0, 0, 2, 0, 0, 0, 0, null)
        {
            ShooterRecordId = 0x1999,
            Kind = 2,
        });
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.True(p1.Health < 0);
        Assert.False(p1.RetiredHandlerActive);
        scene.AdvanceSplitFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.True(p1.RetiredHandlerActive);
        Assert.True(c1.RetiredHandlerActive);
        Assert.Equal(p1IdBefore | PlayerUnit.DeadIdBit, p1.RuntimeId);
        Assert.Equal(0, p1.RespawnTimer318);
        Assert.Equal(0, ExecuteVmOp47(vm, p1.RecordId, 0));
    }

    /// <summary>
    /// Real <see cref="LevelScene"/> healing through <see cref="PickupItems"/> (<c>gApplyPlayerResupply.c:163</c>):
    /// collecting a real health pickup raises <c>player.Health</c> alone while keeping
    /// <c>companion.Health</c> untouched, and a subsequent hit mirrors the new player health to the companion.
    /// Also verifies active-session retirement/respawn masks (<c>PairGateFlag</c> preserved on
    /// <c>Flags</c>, <c>DeadIdBit</c> toggled on <c>RuntimeId</c>) on the live scene.
    /// </summary>
    [ConftFact]
    public void RealSceneHealing_KeepsCompanionHealthUntouched_AndRespawnPreservesPairGateFlag()
    {
        var scene = CreateSoloConft();
        var player = scene.PlayerUnit!;
        var companion = Assert.IsType<PlayerCompanionEntity>(player.ChildDC);
        var walker = scene.Walker!;
        var pickups = Assert.IsType<PickupItems>(scene.Pickups);

        // Find a real health pickup (bit 0x20000 in payload) on CONFT.MIS.
        var healthItem = pickups.Items.First(item => (item.Payload & WeaponPickups.Health) != 0 && !item.Collected);
        short start = player.Health;
        player.ApplyHit(200, 0);
        Assert.Equal(start - 200, player.Health);
        Assert.Equal(start - 200, companion.Health);

        // Move the walker onto the real health pickup and advance one solo frame so PickupItems.Update runs.
        walker.X = healthItem.X;
        walker.Y = healthItem.Y;
        walker.Z = healthItem.Z;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);

        Assert.True(healthItem.Collected, "real health pickup was not collected by PickupItems.Update");
        Assert.True(player.Health > start - 200, $"expected heal above {start - 200}, got {player.Health}");
        // gApplyPlayerResupply.c:163 writes obj->unk1C alone; companion keeps pre-heal health.
        Assert.Equal(start - 200, companion.Health);
        short healedHealth = player.Health;

        // A later hit mirrors the healed player's new health to the companion (gApplyPlayerHealthDamage.c:102).
        player.ApplyHit(15, 0);
        Assert.Equal(healedHealth - 15, player.Health);
        Assert.Equal(healedHealth - 15, companion.Health);

        // Active-session retirement + respawn via real enemy fire through AdvanceSoloFrame preserves
        // PairGateFlag on Flags and toggles DeadIdBit (0x800000) on RuntimeId (gRetirePlayerUnit.c:102-103,
        // gRespawnPlayerEntity.c:129-132).
        int pId = player.RuntimeId;
        int cId = companion.RuntimeId;
        Assert.NotEqual(0u, player.Flags & LiveEntity.PairGateFlag);
        player.Health = 10;
        companion.Health = 10;
        var tank = SpawnConftTank(scene);
        var (pCoord, _, boltModelId, _) = RealCoords(scene);
        var killDef = new AttackDefinition { Type = 2, W0C = 50, W12 = 0x100, ResolvedW20 = boltModelId };
        int killStep = 0x1000 * RetailClock.LocomotionTicks;
        scene.ArmyAttackWorld!.DirectShots.Add(new DirectSpawnArgs(tank.AttackSlot!, killDef,
            pCoord.X - killStep, pCoord.Y, pCoord.Z, 0x10000, 0, 0, 0, 2, 0, 0, 0, 0, null)
        {
            ShooterRecordId = tank.RecordId,
            Kind = (byte)tank.Team,
        });
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.True(player.Health < 0);
        Assert.False(player.Dead);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.True(player.Dead);
        Assert.Equal(pId | PlayerUnit.DeadIdBit, player.RuntimeId);
        Assert.Equal(cId | PlayerUnit.DeadIdBit, companion.RuntimeId);
        Assert.NotEqual(0u, player.Flags & LiveEntity.PairGateFlag);

        for (int i = 0; i < 400 && player.Dead; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
        Assert.False(player.Dead);
        Assert.Equal(pId, player.RuntimeId);
        Assert.Equal(cId, companion.RuntimeId);
        Assert.NotEqual(0u, player.Flags & LiveEntity.PairGateFlag);
        Assert.Equal(0u, player.Flags & PlayerUnit.DeadFlags);
        Assert.Equal(player.MaxHealth, player.Health);
    }
}
