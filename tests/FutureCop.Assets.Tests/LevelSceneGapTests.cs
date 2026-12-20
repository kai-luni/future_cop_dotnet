using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Scene-level checks for four LevelScene wirings a mutation run left uncovered (docs/todo 08-11):
/// shot delivery and its removal, the player radius of the capture test, the release of a one-shot
/// MapZone and the HUD unit counters. All of them drive the real CONFT.MIS scene.
/// </summary>
public class LevelSceneGapTests
{
    private const uint FirePad = 0x00400000;

    /// <summary>
    /// todo 08, kills mutant M13 (the removal dropped from <see cref="LevelScene"/>'s shot delivery;
    /// the suite stayed green). A shot that touches an entity leaves <see cref="LevelWeapons.Shots"/>
    /// in the frame of the contact - retail retires it through its own message 11 and the mover's
    /// unk1C = -1 (80036624.c:155-156) - so a shot damages exactly once.
    /// </summary>
    /// <remarks>
    /// The trigger fires along model -Z from the walker's stand and the shot steps 0x14000 a frame,
    /// far more than the 8912 reach of an outpost, so a natural hit would depend on the terrain
    /// height under the muzzle (CONFT starts the walker ~0x6000 above the pad) and on where a step
    /// happens to land. The test therefore drives the same flight deterministically: it fires one
    /// shot, pushes it step by step onto the outpost's contact point and calls the frame's delivery
    /// exactly as <see cref="LevelScene.AdvanceWalker"/> does. A second delivery of the same shot must
    /// not happen, which is what the removal buys: the damage is one contact word, and the shot list
    /// is empty afterwards. With the removal gone the shot stays listed and is delivered again.
    /// </remarks>
    [ConftFact]
    public void ShotThatHitsAnOutpostLeavesTheShotListAndDamagesOnlyOnce()
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableFiring();
        scene.EnableObjectives();
        var shots = scene.Weapons!.Shots;
        var outpost = scene.Objectives!.Objectives.Single(o => o.Id == 61);
        Assert.Equal(500, outpost.Health);

        // Stand on the outpost's own line, 0x6000 short of it. The trigger fires along the walker's
        // facing axis, so this puts the muzzle on that line instead of the CONFT spawn pad.
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (outpost.X, outpost.Y, outpost.Z + 0x6000);
        scene.AdvanceWalker(0, 0, AnalogPad.Digital);

        scene.HeldPadWord = FirePad;
        scene.AdvanceWalker(1, 0, AnalogPad.Digital);
        scene.HeldPadWord = 0;
        var shot = Assert.Single(shots);
        int perHit = shot.Definition.ObjWord00;
        Assert.Equal(25, perHit);

        // Sample the existing projectile inside the main model's box, on the far Z side
        // of the linked child box. The old sample only entered the coarse radius.
        var outpostCoord = outpost.Coord!.Value;
        var box = scene.ModelById(outpost.ModelId)!.FrameBounds[0];
        shot.Position[0] = outpost.X + (box[0] << 4);
        shot.Position[1] = outpost.Y + (box[1] << 4);
        shot.Position[2] = outpost.Z + ((box[2] + box[5] / 2) << 4);
        var shotCoord = CollisionCoord.FromModel(shot.X, shot.Y, shot.Z, shot.Model,
            basis: ShotMotion.FlightBasis(shot.Direction));
        Assert.True(EntityPairCollision.ReachesPartTest(outpostCoord, shotCoord),
            $"Expected model boxes to reach narrow phase: {outpostCoord} vs {shotCoord}.");

        // AdvanceWalker is the only path that runs DeliverShotContacts: cull (:178), pair loop (:191),
        // then the removal under test. The contact frame drains the list and lands one contact word;
        // further frames must neither edge the list nor the health again.
        int contactFrames = 0, healthAfterContact = -1;
        for (int frame = 0; frame < 4; frame++)
        {
            int before = outpost.Health;
            scene.AdvanceWalker(1, 0, AnalogPad.Digital);
            if (outpost.Health != before) contactFrames++;
            if (frame == 0)
            {
                healthAfterContact = outpost.Health;
                Assert.Empty(shots);
            }
            Assert.Equal(healthAfterContact, outpost.Health);
        }

        Assert.Equal(1, contactFrames);
        Assert.Equal(500 - perHit, healthAfterContact);
        Assert.Empty(shots);
        Assert.False(outpost.Freed);
    }

    /// <summary>
    /// todo 09, kills mutant M14 (the capture test passing radius 0 instead of the player model's;
    /// the suite stayed green). Message 10 of func_8002D664 hands the player to gTryCaptureObjective,
    /// whose limit is (obj+0xFC &lt;&lt; 4) + other+0x68 + 0x4000 (8002D1A0.c:157, :169-170), other+0x68
    /// being the model instance radius (80013AF0.c:83). A player at exactly Limit(0) is inside the
    /// real limit and must capture; the last inside distance captures, the real limit itself not.
    /// </summary>
    /// <remarks>
    /// The radius widens the tolerance by 4528. With a fresh special press, Limit(radius) - 1
    /// captures, whereas Limit(radius) and Limit(radius) + 1 are rejected (dist - limit &gt;= 0, :170).
    /// </remarks>
    [ConftTheory]
    [InlineData(-1, true)]        // Limit(radius) - 1: inside
    [InlineData(0, false)]        // Limit(radius): 8002D1A0.c:170 rejects dist - limit >= 0
    [InlineData(1, false)]        // Limit(radius) + 1: outside, yet inside Limit(0)
    public void SceneCaptureUsesThePlayerModelRadius(int offsetFromLimit, bool captures)
    {
        var scene = new LevelScene(LevelSceneRetirementTests.FindMission()!);
        scene.EnableMechMovement();
        scene.EnableObjectives();
        int radius = CollisionCoord.FromFrameBounds(0, 0, 0, scene.Parts[0].Model.FrameBounds).Radius;
        Assert.Equal(4528, radius);
        var target = scene.Objectives!.Objectives.Single(o => o.Id == 112);
        Assert.Equal(32768, target.Limit(0));
        Assert.Equal(32768 + 4528, target.Limit(radius));
        int distance = target.Limit(radius) + offsetFromLimit;

        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (target.X + distance, target.Y, target.Z);
        scene.AdvanceWalker(0, WeaponInput.SpecialMask, AnalogPad.Digital);
        // A zero-step update must not move the walker, or the distance above is not the tested one.
        Assert.Equal(target.X + distance, walker.X);
        Assert.Equal(target.Z, walker.Z);

        Assert.Equal(captures ? 1 : 0, target.CaptureMode);
        Assert.Equal(captures ? 1 : 0, scene.ScoreSession(new HudSession()).Score0);

        // Check a fresh press one unit outside the limit at outpost 113 on its own terrain.
        var other = scene.Objectives!.Objectives.Single(o => o.Id == 113);
        Assert.Equal(32768, other.Limit(0));
        Assert.Equal(32768 + 4528, other.Limit(radius));
        scene.AdvanceWalker(0, 0, AnalogPad.Digital); // Pressed -> Idle without a Held frame.
        var edge = scene.Walker!;
        (edge.X, edge.Y, edge.Z) = (other.X, other.Y, other.Z + other.Limit(radius) + 1);
        scene.AdvanceWalker(0, WeaponInput.SpecialMask, AnalogPad.Digital);
        Assert.Equal(other.Z + other.Limit(radius) + 1, edge.Z);
        Assert.Equal(0, other.CaptureMode);
    }

    /// <summary>
    /// todo 10. 80031C74.c:115 returns <c>(flags &amp; 2) == 0</c>; a non-zero return makes
    /// func_80031DE8 unlink and free the node (80031DE8.c:172-184), so a one-shot MapZone fires once.
    /// A node with flag 2 returns 0, stays linked and is tested again next frame. CONFT has no one-shot
    /// zone aimed at the player (its flag-0 zones 235-244, 5 and 9 target Csac ids), so the test
    /// clears flag 2 on the player's helipad 106 (flags 0x06) and compares with the untouched node:
    /// both buy a helicopter on every fire, and only the one-shot node is freed after its first hit.
    /// Cact 106's slot 0 is the raw RPNS offset 0, which is a real script: the loader rebases every
    /// queued request by the pool base before the zone loader copies it into <c>node-&gt;script</c>
    /// (gLoadQueuedAssets.c:145, gRegisterResourceWithBias.c:29, gLoadMapZone.c:115), so pool byte 0
    /// (the P1 helipad purchase script) runs here.
    /// </summary>
    [ConftTheory]
    [InlineData(true, 4, 1)]      // one-shot: bought once (5 -> 4, 1 heli), then the node is gone
    [InlineData(false, 2, 3)]     // stay: buys on each of the three frames (5 -> 2, 3 helis)
    public void OneShotMapZoneFiresOnceAndStayZoneKeepsFiring(bool oneShot, int scoreAfter, int helis)
    {
        string path = LevelSceneRetirementTests.FindMission()!;
        var scene = new LevelScene(path) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        var pads = scene.PurchasePads!;
        var pad = pads.FindPad(106)!;
        Assert.Equal(PurchasePadKind.MapZone, pad.Kind);
        Assert.Equal(0x06, pad.Flags);
        if (oneShot) pad.Flags &= unchecked((byte)~2);
        scene.AttachWalker(new MechBody { X = pad.WorldX, Y = pad.WorldY, Z = pad.WorldZ, Form = 0 });
        scene.Objectives!.Score.Score[0] = 5;

        // func_80031DE8 never tests the player: the node selects its own target out of D_800A8F90
        // (80031DE8.c:119-144) and this node's id is 12, i.e. the record id of the P1 player entity.
        // The old test relied on the walker standing on the zone; the player now enters the scan as
        // the candidate func_80031DE8 would list, standing in the zone centre (octile distance 0).
        scene.AddMapZoneCandidate(new PlayerTarget(12, pad.WorldX, pad.WorldY, pad.WorldZ));
        Assert.Equal(12, scene.MapZoneTargetOf(pad)?.RecordId);

        // The loader timer of the node is a random byte (800319D4.c:142); the box test runs every
        // frame the cached target exists (:159-168), so the three fired frames need no rescan. Cact
        // 106's slot 0 is the raw offset 0, which gTestMapZoneTrigger.c:106 never treats as missing
        // once rebased (gLoadQueuedAssets.c:145), so each fire runs the pool's helipad script and
        // buys one helicopter for one point; only the flag-2 outcome (linked vs freed) differs.
        for (int frame = 0; frame < 3; frame++)
        {
            scene.AdvanceSkyCaptain(RetailClock.TicksPerFrame);
            Assert.True(pad.LastFire is { Triggered: true }, $"frame {frame}: the node did not fire");
            Assert.True(pad.LastFire!.Value.Accepted, $"frame {frame}: the helipad script did not buy");
            Assert.Equal(63, pad.LastFire!.Value.SfxId);
        }

        Assert.Equal(scoreAfter, scene.ScoreSession(new HudSession()).Score0);
        Assert.Equal(helis, pads.VmState.GameSession[RpnsVmState.SessionHelisP1]);
        Assert.Equal(oneShot, scene.IsMapZoneReleased(pad));             // :115 / :176-184
    }

    /// <summary>
    /// todo 11. The HUD prints session +0x6C/+0x70 and +0x74/+0x78 as two "aa/bb" lines
    /// (gDrawInGameHud, HudDraw.cs:268/279) and adds +0x84/+0x88 for the score flash. ScoreSession
    /// copies them from the RPNS session bank words 27..30 and 33/34; distinct values in every word
    /// pin each counter to its own slot.
    /// The real node walk of CONFT cannot buy here: <c>Cact</c> 106's slot 0 is 0 (800319D4.c:137) and
    /// 80031C74.c:106-108 runs no script, and no other type-95 body of the pool counts
    /// <c>gGameSession[28]</c> - only the hand-built pad of
    /// <see cref="PurchasePathTests.SceneWalkerPurchaseSpawnsHelicopterInTheSameTick"/> drives
    /// <c>TryTriggerPad</c> into the helipad script. So this test asserts the measured no-script walk
    /// (100 helis set by hand stay 100, the HUD still reads them into Count2) instead of a purchase
    /// the retail data does not have here.
    /// </summary>
    [ConftFact]
    public void ScoreSessionCarriesTheUnitCountersOfTheSessionBank()
    {
        string path = LevelSceneRetirementTests.FindMission()!;
        // Round word 4 (the fifth round of the 1P loop, gGameMain.c:274-276 / gHandleProfileListItem.c:173-180):
        // a fresh session's word 0 seeds no Captain stock (gInitStrategicDrone.c:228-233), so this
        // test starts where gInitStrategicDrone.c:216-227 seeds it.
        var scene = new LevelScene(path) { EnableCsacSpawner = true, SessionRoundWord = 4 };
        scene.EnableObjectives();
        var pads = scene.PurchasePads!;
        var pad = pads.FindPad(106)!;
        scene.AttachWalker(new MechBody { X = pad.WorldX, Y = pad.WorldY, Z = pad.WorldZ, Form = 0 });
        scene.Objectives!.Score.Score[0] = 5;

        var start = scene.ScoreSession(new HudSession());
        // +0x74/+0x78 (Count3/Count4) carry the Sky Captain's native init stock
        // (gInitStrategicDrone.c:223-232): D_8009FA94 is both the session bank and the strategy glob.
        var stock = (scene.SkyCaptain.Economy.F74, scene.SkyCaptain.Economy.F78);
        Assert.True(stock.F74 > 0 && stock.F78 > 0, $"no native stock {stock}");
        Assert.Equal((0, 0, stock.F74, stock.F78), (start.Count1, start.Count2, start.Count3, start.Count4));

        // Node 106 selects a D_800A8F90 candidate of its own node id 12 (80031DE8.c:121-140); the P1
        // player entity is such a candidate and stands in the zone centre. The box test of
        // 80031C74.c:84-100 accepts it, and :104-115 returns 1 without entering the VM (no script).
        var words0 = pads.VmState.GameSession;
        words0[RpnsVmState.SessionHelisP1] = 100;
        scene.AddMapZoneCandidate(new PlayerTarget(12, pad.WorldX, pad.WorldY, pad.WorldZ));
        scene.AdvanceSkyCaptain(RetailClock.TicksPerFrame);
        Assert.True(pad.LastFire is { Triggered: true }, "the node did not fire");
        Assert.Equal(100, words0[RpnsVmState.SessionHelisP1]);
        var bought = scene.ScoreSession(new HudSession());
        Assert.Equal((0, 100, stock.F74, stock.F78), (bought.Count1, bought.Count2, bought.Count3, bought.Count4));
        // The score slot and the score session word are the untouched observable of this walk: the
        // value of 5 set above passes SyncFromMatchScore (LevelScene:386) into word 25 and back out
        // (:413) without the script (there is none, 80031C74.c:106-108) changing it.
        Assert.Equal(5, pads.VmState.GameSession[RpnsVmState.SessionScoreP1]);
        Assert.Equal(5, bought.Score0);

        var words = scene.PurchasePads.VmState.GameSession;
        words[RpnsVmState.SessionTanksP1] = 19;                         // the < 20 cap edge
        words[RpnsVmState.SessionHelisP1] = 3;
        words[RpnsVmState.SessionTanksP2] = 7;
        words[RpnsVmState.SessionHelisP2] = 11;
        words[33] = 2;
        words[34] = 5;
        var session = scene.ScoreSession(new HudSession { Stage = 4 });
        Assert.Equal((19, 3, 7, 11), (session.Count1, session.Count2, session.Count3, session.Count4));
        Assert.Equal((2, 5, 7), (session.Total1, session.Total2, session.TotalSum));
        Assert.Equal((4, 1), (session.Stage, session.Mode));
    }
}

/// <summary>Theory counterpart of <see cref="ConftFactAttribute"/>: skips when CONFT.MIS is absent.</summary>
public sealed class ConftTheoryAttribute : TheoryAttribute
{
    public ConftTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL") != "1" &&
            LevelSceneRetirementTests.FindMission() is null)
            Skip = "Retail mission PA/CONFT.MIS is absent.";
    }
}
