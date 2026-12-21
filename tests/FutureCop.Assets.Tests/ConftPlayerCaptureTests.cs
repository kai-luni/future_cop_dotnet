using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class ConftPlayerCaptureTests
{
    [ConftFact]
    public void OutpostRequiresFreshSpecialPressWhileInRange()
    {
        var scene = StartScene();
        var field = scene.Objectives!;
        var outpost = field.Objectives.Single(o => o.Id == 113);

        PlacePlayer(scene, outpost);
        Frame(scene, PadButtons.None);
        Assert.Equal(0, outpost.CaptureMode);
        Assert.Equal(0, field.Score.Score[0]);

        // Press outside, on a frame with no locomotion step; entering on the next frame
        // must not turn that held button into a fresh press.
        PlacePlayer(scene, outpost, 0x40000);
        Frame(scene, PadButtons.L1, steps: 0);
        Assert.Equal(0, field.Score.Score[0]);
        PlacePlayer(scene, outpost);
        Frame(scene, PadButtons.L1);
        Assert.Equal(0, outpost.CaptureMode);
        Assert.Equal(0, field.Score.Score[0]);

        // After a hold the first up frame is Released, not Idle. A press directly out
        // of Released becomes Held, so even that re-press cannot claim the outpost.
        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.L1);
        Assert.Equal(0, outpost.CaptureMode);
        Assert.Equal(0, field.Score.Score[0]);
        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.None);

        Frame(scene, PadButtons.L1, steps: 0);
        Assert.Equal(1, outpost.CaptureMode);
        Assert.Equal(1, outpost.Team);
        Assert.Equal(1, field.Score.Score[0]);
        Assert.Equal(1, field.Score.Total[0]);
        Assert.Equal(1, field.Score.Captures[0]);

        Frame(scene, PadButtons.L1);
        Assert.Equal(1, field.Score.Score[0]);
        Assert.Equal(1, field.Score.Total[0]);
        Assert.Equal(1, field.Score.Captures[0]);
    }

    [ConftFact]
    public void SpecialPressRunsTheRetailOutpostScriptOnceAfterScoring()
    {
        var scene = StartScene();
        var field = scene.Objectives!;
        var outpost = field.Objectives.Single(o => o.Id == 113);
        var vm = scene.PurchasePads!.VmState;
        var calls = new List<(int Outpost, int Claimant, int Score, int ScriptValue)>();
        scene.OnPostCaptureScript = (objective, claimant) =>
            calls.Add((objective.Id, claimant, field.Score.Score[0], vm.SessionPointerBank[3]));
        Assert.Equal(1595, outpost.Script);
        Assert.Equal(0, vm.SessionPointerBank[3]);

        PlacePlayer(scene, outpost);
        Frame(scene, PadButtons.None);
        Assert.Empty(calls);
        Assert.Equal(0, vm.SessionPointerBank[3]);

        Frame(scene, PadButtons.L1);
        Assert.Equal(1, outpost.CaptureMode);
        Assert.Equal((113, scene.Actor.Id, 1, 63), Assert.Single(calls));

        Frame(scene, PadButtons.L1);
        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.L1);
        Assert.Single(calls);
        Assert.Equal(1, field.Score.Score[0]);
    }

    [ConftFact]
    public void PaidClaimStillPurchasesWithoutSpecialPress()
    {
        var scene = StartScene();
        var pads = scene.PurchasePads!;
        var claim = pads.FindPad(152)!;
        var tank = pads.FindPad(150)!;
        var heli = pads.FindPad(151)!;
        var score = scene.Objectives!.Score;
        score.Score[0] = 100;
        Assert.False(tank.IsEnabled);
        Assert.False(heli.IsEnabled);

        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (claim.WorldX, claim.WorldY, claim.WorldZ);
        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.L1);
        Frame(scene, PadButtons.L1);
        // The claim script queues its retire command while it runs; gDispatchQueuedEntityCommands
        // only acts on it at the top of the next frame, so one more frame is needed before
        // IsRetired flips. L1 is released here, so the held phase blocks any second purchase.
        // The pads the claim enables only take cmd 0x7A on the following frame
        // (gProcessTriggerEntityCommands.c:52-84), which is why the retire needs one frame past that.
        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.None);

        var hud = scene.ScoreSession(new HudSession());
        Assert.Equal((70, 1, 0), (hud.Score0, hud.Total1, hud.Total2));
        Assert.True(claim.IsRetired);
        Assert.True(tank.IsEnabled);
        Assert.True(heli.IsEnabled);
    }

    [ConftTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void SpecialPhaseDoesNotAdvanceWhileControlsAreLocked(bool enableFiring)
    {
        var scene = StartScene(enableFiring);
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        PlacePlayer(scene, outpost);

        var walker = scene.Walker!;
        walker.Frozen = 1;
        Frame(scene, PadButtons.L1);
        Assert.Equal(0, outpost.CaptureMode);

        // Polling a locked frame would consume this press; retail leaves the phase idle.
        walker.Frozen = 0;
        Frame(scene, PadButtons.L1);
        Assert.Equal(1, outpost.CaptureMode);
    }

    [ConftFact]
    public void CaptureDecodesTheMaskedPadWordRatherThanRawButtons()
    {
        var scene = StartScene();
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        PlacePlayer(scene, outpost);

        var walker = scene.Walker!;
        walker.ControlBlock = 1;
        Frame(scene, PadButtons.L1, steps: 0);
        Assert.Equal(0, outpost.CaptureMode);

        // The input didn't reach the decoder while masked, so now it is a press.
        walker.ControlBlock = 0;
        Frame(scene, PadButtons.L1);
        Assert.Equal(1, outpost.CaptureMode);
    }

    [ConftTheory]
    [InlineData(77, 0x1800, 2, 2, 0, 1, 0, 1, 0, 1)]
    [InlineData(75, 0x1800, 1, 1, 1, 0, 1, 0, 1, 0)]
    public void AiUnitStandingOnAnOutpostCapturesWithoutSpecialPress(
        int recordId, int spawnId, int team, int mode, int score0, int score1, int total0, int total1,
        int playerCaptures, int singlePlayerCaptures)
    {
        // Retail: the pair sweep offers every actor to a touching outpost (message 10) and
        // 8002D1A0.c:150 accepts type 5 without the special-press gate of :140-149. Team 2 is the
        // strategic drone's team in CONFT, so its capture takes the gSinglePlayerEntity branch of
        // RecordCapture (8002D1A0.c:204-210; vector 1p_capturer_id_mismatch); team 1 is the human
        // player's, so it takes the player loop (:211-224; vector 1p_human_capture).
        var scene = StartScene();
        var field = scene.Objectives!;
        var outpost = field.Objectives.Single(o => o.Id == 113);
        var record = MissionEntities.Parse(File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!))
            .Single(r => r.Id == recordId && r.Container == EntityContainer.Csac);
        Assert.Equal(5, record.Type);
        var unit = Assert.IsType<SpawnedCsacUnit>(scene.CsacSpawner!.TrySpawn(
            scene.CsacSpawner.Register(record with { Id = spawnId })!, 1));
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        drone.Ai.Limit = short.MaxValue; // no strategy spend on this tick
        drone.Ai.TickTimer = 500;

        // Off the outpost: the frame must book nothing.
        (unit.X, unit.Y, unit.Z) = (outpost.X, outpost.Y, outpost.Z + 0x80000);
        Frame(scene, PadButtons.None);
        Assert.Equal(0, outpost.CaptureMode);
        Assert.Equal(0, field.Score.Score[0] + field.Score.Score[1]);

        (unit.X, unit.Y, unit.Z) = (outpost.X, outpost.Y, outpost.Z);
        var offered = Assert.Single(scene.NonPlayerCaptureCandidates());
        Assert.Equal((unit.Id, 5, team, unit.PairCoord!.Value.X, unit.PairCoord.Value.Z),
            (offered.Id, offered.Type, offered.Team, offered.X, offered.Z));
        Frame(scene, PadButtons.None);

        Assert.Equal(mode, outpost.CaptureMode);
        Assert.Equal(team, outpost.Team);
        Assert.Equal(4, outpost.StateA6);
        Assert.Equal(4, outpost.StateDE);
        Assert.Equal(team, outpost.ChildPart!.Team);
        Assert.Equal((score0, score1), (field.Score.Score[0], field.Score.Score[1]));
        Assert.Equal((total0, total1), (field.Score.Total[0], field.Score.Total[1]));
        Assert.Equal((playerCaptures, singlePlayerCaptures),
            (field.Score.Captures[0], field.Score.SinglePlayerCaptures));
        // e->unk134->unk18 = 0 (:221) through OnSinglePlayerCapture; the message-6 tick keeps counting otherwise.
        Assert.True(singlePlayerCaptures == 0 ? drone.Ai.TickTimer > 0 : drone.Ai.TickTimer == 0);

        // Latched: a second frame books nothing more, and the next drone tick mirrors score[1].
        Frame(scene, PadButtons.None);
        Assert.Equal((score0, score1), (field.Score.Score[0], field.Score.Score[1]));
        Assert.Equal(score1, sky.Economy.F68);
    }

    [ConftFact]
    public void NonPlayerCaptureCandidates_OmitTypesRetailRejects()
    {
        // 8002D1A0.c:150-152: only types 5 and 0x25 pass; the type-9 flyer is not offered.
        var scene = StartScene();
        var flyer = MissionEntities.Parse(File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!))
            .First(r => r.Type == 9 && r.Container == EntityContainer.Csac);
        Assert.IsType<SpawnedCsacUnit>(scene.CsacSpawner!.TrySpawn(scene.CsacSpawner.Register(flyer)!, 1));
        Assert.Empty(scene.NonPlayerCaptureCandidates());
    }

    [ConftFact]
    public void DroneOnAnOutpostCapturesThroughTheSoloFrame_BooksTheSinglePlayerBranch()
    {
        // The strategic drone is gSinglePlayerEntity (func_800331CC:243); its capture runs the
        // 1P branch of MatchScore.RecordCapture (8002D1A0.c:204-210; vector 1p_drone_capture).
        var scene = StartScene();
        var field = scene.Objectives!;
        var outpost = field.Objectives.Single(o => o.Id == 113);
        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        Assert.Equal(sky.Team, field.Score.SinglePlayerTeam);
        drone.Body.Pos[0] = outpost.X;
        drone.Body.Pos[2] = outpost.Z;
        drone.Ai.TickTimer = 500;
        drone.Ai.Limit = short.MaxValue;

        Frame(scene, PadButtons.None);

        Assert.Equal(2, outpost.CaptureMode);
        Assert.Equal(sky.Team, outpost.Team);
        Assert.Equal((0, 1), (field.Score.Score[0], field.Score.Score[1]));
        Assert.Equal((0, 1), (field.Score.Total[0], field.Score.Total[1]));
        Assert.Equal(1, field.Score.SinglePlayerCaptures);
        Assert.Equal(0, field.Score.Captures[0]);
        Assert.Equal(1, sky.Economy.F68);
        Assert.Equal(6, sky.Economy.FE0);
        Assert.Equal(0, drone.Ai.TickTimer);
    }

    /// <summary>
    /// Todo 273 (neutral half): an uncaptured type-0x24 outpost stays inert on the production
    /// message-6 path, because the shipped tACT +0x24 descriptor searches class 4 for value 0x0A
    /// (team 10) and no entity of the mission has team 10 (CONFT holds teams 0, 1 and 2 only).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Retail installs the obj+0xA0 slot from the 16-byte tACT block at +0x24 unconditionally
    /// (8002C584.c:393 -&gt; func_80060668) and steps it with fire flag 1 from the message-6 prop
    /// tick (gUpdatePropTick.c:172 -&gt; func_80060238). While uncaptured, class 4 compares the
    /// candidate team byte against 10 (8004E80C.c:130-132), so the search returns null and the
    /// neutral outpost never turns or shoots.
    /// </para>
    /// </remarks>
    [ConftFact]
    public void NeutralOutpostStaysInert_ItsShippedClassFourFilterNamesTeamTen()
    {
        byte[] data = File.ReadAllBytes(LevelSceneRetirementTests.FindMission()!);
        var records = MissionEntities.Parse(data);
        var outposts = records.Where(r => r.Type == CaptureObjective.EntityType).ToList();

        // A. Census of the shipped records: one descriptor for the whole family (ids 13, 40, 41,
        // 42, 44, 46, 61, 112, 113, 118, 119, 148, 165, 181, 209, 216, 265..280).
        Assert.Equal(32, outposts.Count);
        foreach (var record in outposts)
        {
            Assert.Equal(3, record.U16(0x24));         // key 3: definition 4, type 2, gate 0x4E20
            Assert.Equal(0x0206, record.U16(0x26));    // no 0x20/0x4000/0x8000 flag
            Assert.Equal(3, record.U8(0x28));          // search mode 3
            Assert.Equal(4, record.U8(0x29));          // class 4: compare candidate +0x18
            Assert.Equal(10, record.U16(0x2A));        // value 10: no team of this mission
            Assert.Equal(0x1000, record.U16(0x2C));    // both half-angles...
            Assert.Equal(0x1000, record.U16(0x2E));    // ...are >= 0x800, so 0xFFFF0000: no cone
            Assert.Equal(0x1800, record.U16(0x30));    // range word -> 0x1800 << 4
            Assert.Equal(0x20, record.U16(0x32));      // rate word -> +0x14 = 601
        }
        // The families that do shoot ship the team they fight in the same field.
        foreach (var record in records.Where(r => r.Type is 5 or 8 or 9 or 0x1C or 0x25))
        {
            Assert.Equal(4, record.U8(0x29));
            Assert.Contains(record.U16(0x2A), new[] { 1, 2 });
        }
        Assert.DoesNotContain(records, r => r.U8(0x1C) == 10);

        // B. Production scheduler path with that descriptor: func_80060668 install, then
        // func_80060238 with the fire flag of the prop tick (gUpdatePropTick.c:172).
        var table = AttackDefinitionLoader.LoadFromMission(data);
        var outpostRecord = outposts.Single(r => r.Id == 113);
        var env = new EnemyWorld(0, 100) { Table = table, Random = () => 0u };
        int shots = 0;
        env.OnSpawnDirectShot = _ => { shots++; return 1; };
        env.TransformPartVertex = (_, _) => (0, 0, 0);
        env.OnPlaySound = (_, _, _, _) => { };
        env.OnTraceMapRay = (_, _, _) => 0;
        var owner = env.NewOwner();
        owner.Team14 = 1;
        owner.Type18 = 1;
        (owner.PositionX, owner.PositionY, owner.PositionZ) = (outpostRecord.X, outpostRecord.Y, outpostRecord.Z);
        (owner.Vec5CX, owner.Vec5CY, owner.Vec5CZ) = (outpostRecord.X, outpostRecord.Y, outpostRecord.Z);
        owner.LineOfSightProbe = (_, _) => true;
        var enemy = env.NewOwner();
        enemy.Team14 = 2;
        enemy.Type18 = 2;
        (enemy.PositionX, enemy.PositionY, enemy.PositionZ) =
            (outpostRecord.X + 0x8000, outpostRecord.Y, outpostRecord.Z);
        (enemy.Vec5CX, enemy.Vec5CY, enemy.Vec5CZ) = (enemy.PositionX, enemy.PositionY, enemy.PositionZ);

        var slot = new AttackSlot();
        EnemyAttackScheduler.InitSlot(slot, LinkedTurretPlacement.ReadDescriptor(outpostRecord), table);
        Assert.Equal(3, slot.Definition!.Key);
        Assert.Equal(0x0206, slot.Flags);
        Assert.Equal(4, slot.TargetClass06);
        Assert.Equal(3, slot.Mode07);
        Assert.Equal(10, slot.Value08);
        Assert.Equal(0x1800, slot.Range0A);
        Assert.Equal(601, (int)slot.RetryReload14);
        Assert.Equal(0x4E20, (ushort)slot.AmmoGate20);

        for (int tick = 0; tick < 800; tick++)
            Assert.Equal(0, EnemyAttackScheduler.Step(slot, 1, owner, null, 1, env));
        Assert.Equal(0, shots);
        Assert.Null(slot.Target18);
        Assert.Equal(1, slot.Playing22);

        // C. The value is the discriminator, not the search: with the 2 that the firing families
        // ship (or that gTryCaptureObjective writes to obj+0xA8 on mode-1 capture), the identical
        // production call acquires the team-2 candidate.
        slot.Value08 = 2;
        slot.Retry16 = 0;
        Assert.Equal(1, EnemyAttackScheduler.Acquire(slot, 1, owner, env));
        Assert.Same(enemy, slot.Target18);

        // D. Running scene with uncaptured outpost 113: message-6 prop tick steps the obj+0xA0 slot
        // past the 601-tick retry reload while team 1 (player) and team 2 (drone) stand in range,
        // yet the uncaptured outpost stays inert (Value08 == 10, no target, no yaw turn, no shot).
        var scene = StartScene();
        scene.CsacSpawner!.GatePredicate = (_, _) => false;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        Assert.True(outpost.IsAttackArmed);
        Assert.Equal(3, outpost.Slot.Definition!.Key);
        Assert.Equal(10, outpost.Slot.Value08);
        // Keep the player out of the drone's range so the drone itself does not fire; outpost 113
        // carries AlwaysActiveFlag (0x08 in 0x110148) so it still ticks every frame.
        PlacePlayer(scene, outpost, -0x40000);

        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        var captain = Assert.IsType<SkyCaptainTarget>(sky.Target);
        // Round word 0 of a fresh session (gGameMain.c:207): record health 1000 - ((7 - 0) >> 1) * (1000 >> 2)
        // (gInitStrategicDrone.c:184-187); 750 at the former fixed strategy level 4.
        Assert.Equal(250, captain.Health);
        for (int frame = 0; frame < 150; frame++)
        {
            // Inside attack range (0x1800 << 4 = 0x18000) but outside capture reach (0x8000 + radius).
            drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = outpost.X + 0x12000;
            drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = outpost.Y;
            drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = outpost.Z;
            drone.Ai.Limit = short.MaxValue;
            drone.Ai.TickTimer = 500;
            Frame(scene, PadButtons.None);
        }
        Assert.Equal(0, outpost.CaptureMode);
        Assert.Equal(150, outpost.Message6Count);
        Assert.Equal(1, outpost.Slot.Playing22);
        Assert.Equal(10, outpost.Slot.Value08);
        Assert.Null(outpost.Slot.Target18);
        Assert.Equal(outpost.Heading, outpost.Yaw);
        Assert.Equal(0, scene.EnemyFire!.ShotCount);
        // Round word 0 of a fresh session (gGameMain.c:207): record health 1000 - ((7 - 0) >> 1) * (1000 >> 2)
        // (gInitStrategicDrone.c:184-187); 750 at the former fixed strategy level 4.
        Assert.Equal(250, captain.Health);
    }

    /// <summary>
    /// Todo 273 (captured half): <c>gTryCaptureObjective</c> (<c>8002D1A0.c:202-206</c>,
    /// <c>asm 0x8002D40C..0x8002D440</c>) writes <c>self-&gt;unkA6 = 4</c> (<c>Slot.TargetClass06</c>)
    /// and <c>self-&gt;unkA8 = opposingTeam</c> (<c>Slot.Value08</c>) inside the <c>obj+0xA0</c>
    /// attack slot, plus <c>self-&gt;unkDE = 4</c> and <c>self-&gt;unkDC = opposingTeam</c>. On the
    /// subsequent message-6 <c>gUpdatePropTick</c> (<c>8002CC30.c:172-292</c>), the captured
    /// CONFT outpost acquires an opposing-team target in range once the 601-tick retry reloads,
    /// turns toward it at <c>dt * 11</c>, and fires key-3 direct bolts that damage the target.
    /// </summary>
    [ConftFact]
    public void CapturedOutpost_OverwritesSlotFilterToOpposingTeam_SteersAndFiresThroughMessage6()
    {
        var scene = StartScene();
        scene.CsacSpawner!.GatePredicate = (_, _) => false;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        int initialHeading = outpost.Heading;
        Assert.Equal(0x0800, initialHeading);
        Assert.Equal(10, outpost.Slot.Value08);

        PlacePlayer(scene, outpost);
        Frame(scene, PadButtons.None);
        Frame(scene, PadButtons.L1, steps: 0);
        Assert.Equal(1, outpost.CaptureMode);
        Assert.Equal(1, outpost.Team);
        Assert.Equal(2, outpost.OpposingTeam);
        // 8002D1A0.c:202-206: capture wrote obj+0xA6 (slot+0x06) and obj+0xA8 (slot+0x08).
        Assert.Equal(4, outpost.Slot.TargetClass06);
        Assert.Equal(2, outpost.Slot.Value08);
        Assert.Equal(4, outpost.Mode);
        Assert.Equal(2, outpost.Kind);
        PlacePlayer(scene, outpost, 0x40000);

        var sky = Assert.IsType<SkyCaptainSystem>(scene.SkyCaptain);
        var drone = Assert.IsType<StrategicDrone>(sky.Drone);
        var captain = Assert.IsType<SkyCaptainTarget>(sky.Target);
        // Round word 0 of a fresh session (gGameMain.c:207): record health 1000 - ((7 - 0) >> 1) * (1000 >> 2)
        // (gInitStrategicDrone.c:184-187); 750 at the former fixed strategy level 4.
        Assert.Equal(250, captain.Health);

        bool acquired = false;
        bool turned = false;
        bool fired = false;
        for (int frame = 0; frame < 220; frame++)
        {
            drone.Body.Pos[0] = drone.Body.DC[0] = drone.Drone.Pos[0] = outpost.X + 0x8000;
            drone.Body.Pos[1] = drone.Body.DC[1] = drone.Drone.Pos[1] = outpost.Y;
            drone.Body.Pos[2] = drone.Body.DC[2] = drone.Drone.Pos[2] = outpost.Z;
            drone.Ai.Limit = short.MaxValue;
            drone.Ai.TickTimer = 500;
            Frame(scene, PadButtons.None);
            if (outpost.Slot.Target18 is not null) acquired = true;
            if (outpost.Yaw != initialHeading) turned = true;
            if (scene.EnemyFire!.ShotCount > 0) fired = true;
            if (captain.Health < 250) break;
        }

        Assert.True(acquired, "Captured outpost should acquire the team-2 drone after Retry16 expires");
        Assert.True(turned, "gUpdatePropTick steering should rotate the captured outpost toward +X");
        Assert.True(fired, "gStepAttackScheduler + EnemyWeaponFire should spawn a key-3 shot once aimed");
        Assert.True(captain.Health < 250, $"Fired bolt should damage the team-2 drone (health={captain.Health})");
    }

    private static LevelScene StartScene(bool enableFiring = true)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        if (enableFiring) scene.EnableFiring();
        else scene.EnableObjectives();
        return scene;
    }

    private static void PlacePlayer(LevelScene scene, CaptureObjective objective, int offsetX = 0)
    {
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (objective.X + offsetX, objective.Y, objective.Z);
    }

    private static void Frame(LevelScene scene, PadButtons buttons, int steps = 1)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
        uint translated = MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
        scene.HeldButtons = buttons;
        scene.HeldPadWord = translated;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, steps, translated, AnalogPad.Digital);
    }
}
