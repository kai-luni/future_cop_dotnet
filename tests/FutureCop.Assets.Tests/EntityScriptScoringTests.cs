using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// A CONFT purchase enters the scene's targetable entity list (8006125C.c:74-76, 8004D4F8.c:56-59).
/// The test runs on the production frame driver (<see cref="LevelScene.AdvanceSoloFrame"/>) since
/// todo 246: the legacy AdvanceWalker + AdvanceSkyCaptain pair runs the spawners before the map-zone
/// and timer phases and steps the player outside :183, so its func_80019668 draws were not in retail
/// order and its values could not be re-derived on the one primary stream.
/// For Csac 33 (type 9), the scene's base-handler substitute retires it on the frame after a
/// lethal hit. Retail can tumble before retirement (80032F3C.c:74-101, 800324E0.c:242-295).
/// This test checks the scene's retire script (8004D958.c:53-55) and removal (8004D598.c:46-54),
/// not retail flyer timing.
/// </summary>
public class EntityScriptScoringTests
{
    [RetailFact]
    public void SceneRetiresPurchasedHelicopterAndCreditsScoreAndTotal()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        var world = scene.Entities!;
        var pads = scene.PurchasePads!;
        var spawner = scene.CsacSpawner!;
        var score = scene.Objectives!.Score;
        var session = pads.VmState.GameSession;
        score.Score[1] = 5;
        Assert.Equal(0, session[RpnsVmState.SessionScoreP1]);
        Assert.Equal(0, session[31]);
        // session[30] is the Sky Captain's helicopter count (+0x78 of D_8009FA94), seeded by the native
        // init stock (gInitStrategicDrone.c:223-232) before any purchase.
        int helis0 = session[RpnsVmState.SessionHelisP2];

        // CONFT's P2 helipad (Cact 108) spends one point, increments session[30] and queues Csac 33.
        // Trigger the scene's pad for the P2 actor; the viewer only supports attaching a P1 walker.
        var pad = pads.FindPad(108)!;
        pads.SyncFromMatchScore(score);
        Assert.True(pads.TryTriggerPad(pad, new PlayerTarget(pad.TargetId, 0, 0, 0, 0, busy: false),
            scoreSlot: RpnsVmState.SessionScoreP2).Accepted);
        pads.SyncToMatchScore(score);
        // :210 gUpdateRegisteredSpawners of the next production frame drains the queued burst.
        scene.AdvanceSoloFrame(0, 0, 0, AnalogPad.Digital);
        Assert.Equal(4, score.Score[1]);
        Assert.Equal(helis0 + 1, session[RpnsVmState.SessionHelisP2]);

        var bought = Assert.Single(spawner.SpawnedUnits, u => u.SourceSlot.Record.Id == 33);
        var record = bought.SourceSlot.Record;
        var unit = Assert.Single(world.Units, u => u.RecordId == record.Id);
        Assert.Contains(bought, scene.ObjectRegistry.LiveObjects.Entries);
        Assert.Equal(record.Type, unit.DispatchType);
        Assert.Equal(record.Health, unit.Health);
        Assert.Equal(record.Health, unit.MaxHealth);
        Assert.Equal(record.Scripts[0], unit.DamageScript);
        Assert.Equal(record.Scripts[1], unit.RetireScript);
        Assert.Equal((record.X, record.Z), unit.GroundPosition);
        Assert.Equal(LiveEntity.SpawnedUnitFlag, unit.Flags & LiveEntity.SpawnedUnitFlag);

        var coord = Assert.IsType<CollisionCoord>(unit.Coord);
        scene.EnableMechMovement();
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (coord.X, coord.Y, coord.Z);
        scene.AdvanceSoloFrame(RetailClock.LocomotionTicks, 1, 0, AnalogPad.Digital);
        var shot = new ProjectileContact(scene.Actor.Id, (short)(record.Health + 1), 0, coord.X, coord.Z);
        LevelScene.DeliverShotContact(world, shot, coord);
        Assert.True(unit.Health < 0);
        Assert.Equal(0, score.Score[0]);
        // A native score change between scripts must survive the VM round trip.
        score.Total[1] = 3;

        // gHandleTumblingFlyer message 4 (80032F3C.c:74-101): the 10/16 roll of :84 decides whether a
        // shot type-9 flyer breaks off into the tumble (state 3, dive, retire at the ground impact) or
        // falls through to the base handler and retires at once. Play the retail frame - walker stage
        // plus the solo stage that ticks the unit - until the body is gone either way.
        // Word 30 is shared with the Sky Captain's build order (+0x78, f78 += n), so measure the retire
        // script's own decrement in the frame that sweeps the body, with no purchase in that frame.
        int retireDelta = 0, creditsSpentInRetireFrame = 0;
        for (int i = 0; i < 600 && world.Units.Contains(unit); i++)
        {
            int w30 = session[RpnsVmState.SessionHelisP2], credits = scene.SkyCaptain.Economy.F68;
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, 0, AnalogPad.Digital);
            if (!world.Units.Contains(unit))
                (retireDelta, creditsSpentInRetireFrame) =
                    (session[RpnsVmState.SessionHelisP2] - w30, credits - scene.SkyCaptain.Economy.F68);
        }
        Assert.Equal(0, creditsSpentInRetireFrame);
        Assert.Equal(-1, retireDelta);
        Assert.DoesNotContain(unit, world.Units);
        Assert.DoesNotContain(bought, scene.ObjectRegistry.LiveObjects.Entries);
        // The swept body stops counting against its slot: gRecordSpawnedUnitRetirement (80061020,
        // 8004D598.c:51-52) drops the live counter of every slot with a matching record id. The sweep
        // (gRunSoloSessionFrame.c:212) follows that frame's spawners (:210), so after the frame that
        // sweeps the body the slot counts no live body. (The legacy pair drained the spawners after its
        // own sweep, where this slot's periodic 1500-tick timer happened to refill it in the same call.)
        Assert.Equal(0, bought.SourceSlot.TotalSpawned);
        Assert.Equal(0, world.Units.Count(u => u.RecordId == record.Id));

        // CONFT pool 0x4A2: 99 15 9F 15 9E 19 00 (80069D68.c:178-186,243-257) - session[25]++,
        // session[31]++, session[30]--. The P2 score word (+0x68) is not touched by it.
        // The kill credit is the only P1 score so far. Cfun T26 writes GameSession[25] = 10 once its
        // 250-tick period runs out (Cact 12's load action zeroed countdown 4, CONFT.MIS+0x181FB9,
        // `80 84 1f`; gCreateModuleAssetFromHeader.c:77-83; trigger `84 12 80 21`, action `8a 99 1d` at
        // tEXT+0x2A7), but on the one primary stream (todo 246) the 10/16 roll of 80032F3C.c:84 takes
        // the direct-retire branch, so the body is swept in the first frame after the hit, while T26
        // still has 87 ticks to go. (On the legacy pair with separate generators the flyer tumbled for
        // more than 250 ticks and the word read 10 + 1.)
        Assert.Equal(1, pads.Timers[26].Count);
        Assert.Equal(1, score.Score[0]);
        Assert.Equal(3, score.Total[1]);
        Assert.Equal(1, session[RpnsVmState.SessionScoreP1]);
        Assert.Equal(1, session[31]);
        // Fixed expectation: +0x68 is the second score word the in-game HUD draws
        // (gDrawInGameHud.c:138-139, D_8009FA94 +0x64 is a two-word score array) and the strategic
        // drone reads the same word as its credit balance (gUpdateDroneStrategy.c:257). Killing a
        // linked prop feeds it (gHandleLinkedPropEntity.c:192) and the mode-2 expansion payment
        // spends it (gUpdateDroneStrategy.c:702-712), but only while f78 < (s4C >> 2) + 4 = 5. With the
        // Captain's spawn draws on the level's one primary stream (todo 246), gInitStrategicDrone.c:217-226
        // stocks f78 = 5 (r = 9), the helipad purchase raises it to 6 and the retire script takes it back
        // to 5, so no expansion is paid and the P2 word keeps 5 - 1 for the pad. (With the Captain's former
        // own generator the stock was lower and a 2-credit expansion left 2.)
        Assert.Equal(4, score.Score[1]);
    }
}
