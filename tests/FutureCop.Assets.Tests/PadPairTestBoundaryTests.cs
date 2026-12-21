using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 311: the type-14 purchase-pad position gate is the collision-grid pair test
/// (<c>gProcessCellCollisionPairs.c:49-52</c> -> <c>gTestEntityPairCollision.c:45-100</c>), not the
/// per-axis radius + extent box the port used before. The pair test takes the approximate radial
/// horizontal distance (<c>800620D8.c:45-57</c>) against <c>((w_pad + w_walker) &lt;&lt; 4)</c>
/// (<c>:92</c>) and <c>|dy|</c> against <c>((h_pad + h_walker) &lt;&lt; 4)</c> (<c>:94</c>), behind the
/// radius-sum broad phase (<c>:58-59</c>, the shifted obj+0x68 words), all strict; the contact it
/// delivers is message 11 (<c>:98-100</c>), which runs the pad's slot-0 script at obj+0x94.
///
/// The bounds come from the shipped CONFT records read off the disc, not from literals: pad 47's
/// raw trigger word (tACT +0x24, the obj+0x6C/+0x6E words of <c>80030DE0.c:112</c>) and the live
/// walker model's frame-0 record words (radius <c>b[6] &lt;&lt; 4</c>, height <c>b[4]</c>, width
/// <c>b[7]</c>, <c>EntityLifecycle.cs</c> <c>FromFrameBounds</c>). For the shipped records that is
/// <c>(409 + 211) &lt;&lt; 4 = 9920</c> horizontal, <c>(409 + 189) &lt;&lt; 4 = 9568</c> vertical and
/// <c>6544 + 4528 = 11072</c> for the radius sum, against the old box's 11072 on every axis.
///
/// Every arm drives the production frame (<see cref="LevelScene.AdvanceSoloFrame"/>) with the pad
/// opened by the retail <c>Cfun</c> timer T30 action (tEXT 0x342, op 56 cmd 0x7A on tags 47/51) and
/// the buy gated on the decoded L1 press edge, the way
/// <see cref="Todo53PurchasePadEndToEndTests"/> drives it; no pad flag, gate or timer field is
/// written to force a fire. RED arm: restoring the old per-axis box at the scan
/// (<c>PurchasePadSystem.IsInsidePad</c>) turns the 10000-east and 10000-up reject arms red, because
/// the old box accepts both (10000 &lt; 11072 on every axis).
/// </summary>
public sealed class PadPairTestBoundaryTests
{
    /// <summary>
    /// Decodes the L1 press edge through the walker one step ahead of the frame, then advances the
    /// frame whose pad scan sees it (<c>800271A4.c:181</c> scans before :183 decodes), the
    /// <see cref="Todo53PurchasePadEndToEndTests"/> recipe.
    /// </summary>
    private static void AdvanceEdgeFrame(LevelScene scene)
    {
        scene.AdvanceWalker(0, 0x02000000, AnalogPad.Digital); // L1 = 0x02000000 (gMapPadButtons.c:71)
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
    }

    [RetailFact]
    public void ConftPad47PairTestBoundaryRejectsOutsideTheRetailSumsAndFiresInside()
    {
        string path = LevelSceneRetirementTests.FindMission()!;
        byte[] bytes = File.ReadAllBytes(path);
        var records = MissionEntities.Parse(bytes);
        var rec47 = Assert.Single(records, r => r.Container == EntityContainer.Cact && r.Id == 47 && r.Type == 14);
        var rec51 = Assert.Single(records, r => r.Container == EntityContainer.Cact && r.Id == 51 && r.Type == 14);

        var scene = new LevelScene(path) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        var pads = scene.PurchasePads!;
        var pad47 = pads.FindPad(47)!;
        var pad51 = pads.FindPad(51)!;
        Assert.Equal((rec47.X, rec47.Y, rec47.Z), (pad47.WorldX, pad47.WorldY, pad47.WorldZ));
        Assert.Equal((rec51.X, rec51.Y, rec51.Z), (pad51.WorldX, pad51.WorldY, pad51.WorldZ));

        // The retail sums from the shipped words: the pad's raw tACT +0x24 word (obj+0x6C/+0x6E,
        // 80030DE0.c:112) and the live walker model's frame-0 record (obj+0x68/+0x6C/+0x6E words).
        scene.AttachWalker(new MechBody { X = pad47.WorldX, Y = pad47.WorldY, Z = pad47.WorldZ, Form = 0 });
        var player = Assert.Single(scene.PlayerTargets);
        int rawPadWord = rec47.U16(0x24);
        Assert.Equal(rawPadWord, rec51.U16(0x24));
        Assert.Equal(pad47.ExtentX, rawPadWord << 4); // obj+0x68 = def->unk24 << 4 (80030DE0.c:111)
        Assert.Equal(pad47.PairTestWord, rawPadWord);
        var frame0 = scene.Parts[0].Model!.FrameBounds[0];
        int walkerRadius = frame0[6] << 4, walkerHeight = frame0[4], walkerWidth = frame0[7];
        Assert.Equal(walkerRadius, player.Radius); // the +0x68 word UpdatePlayerTarget publishes
        int widthSum = (rawPadWord + walkerWidth) << 4;   // 800620D8.c:92
        int heightSum = (rawPadWord + walkerHeight) << 4; // 800620D8.c:94
        int radiusSum = pad47.ExtentX + walkerRadius;      // 800620D8.c:58, the shifted +0x68 words
        Assert.Equal((9920, 9568, 11072), (widthSum, heightSum, radiusSum));

        // Open both pads through the retail timer: T30's action (tEXT 0x342) sends op 56 cmd 0x7A
        // arg 1 to tags 47/51 once the score word is above 49; the command opens the pads on the
        // next frame's message 6 (gProcessTriggerEntityCommands.c:65-79).
        scene.Objectives!.Score.Score[0] = 50;
        var t30 = pads.Timers[30];
        Assert.Equal(0x342, t30.ActionOffset);
        t30.Remaining = 0;
        var walker = scene.Walker!;

        // Arm A (the entry's worked example): 10000 units east of pad 47's centre. Inside the old
        // per-axis box (10000 < 11072 on every axis) but outside the retail width sum, so the pair
        // test rejects the pair and the pad must not fire. This frame also opens the pads.
        Assert.True(10000 >= widthSum && 10000 < radiusSum);
        (walker.X, walker.Y, walker.Z) = (pad47.WorldX + 10000, pad47.WorldY, pad47.WorldZ);
        AdvanceEdgeFrame(scene); // frame 1: T30 queues cmd 0x7A; the pads stay closed
        Assert.False(pad47.IsEnabled);
        AdvanceEdgeFrame(scene); // frame 2: message 6 opens the pads; the scan rejects the pair
        Assert.True(pad47.IsEnabled);
        Assert.True(pad51.IsEnabled);
        Assert.Null(pad47.LastFire);
        Assert.Equal(50, scene.Objectives.Score.Score[0]);
        Assert.DoesNotContain(scene.CsacSpawner!.SpawnedUnits, u => u.SourceSlot.Record.Id == 7);

        // Arm B: a pure-Y offset of 10000 likewise breaks the height sum (10000 >= 9568) while the
        // old box accepted it (10000 - 4528 - 6544 < 0).
        Assert.True(10000 >= heightSum && 10000 - walkerRadius - pad47.ExtentY < 0);
        (walker.X, walker.Y, walker.Z) = (pad47.WorldX, pad47.WorldY + 10000, pad47.WorldZ);
        AdvanceEdgeFrame(scene);
        Assert.Null(pad47.LastFire);
        Assert.Equal(50, scene.Objectives.Score.Score[0]);

        // Arm C: exactly on the width sum. The comparison is strict (800620D8.c:92, test < 0), so
        // equality rejects; a <= reading would fire here.
        (walker.X, walker.Y, walker.Z) = (pad47.WorldX + widthSum, pad47.WorldY, pad47.WorldZ);
        AdvanceEdgeFrame(scene);
        Assert.Null(pad47.LastFire);
        Assert.Equal(50, scene.Objectives.Score.Score[0]);

        // Arm D: one unit inside the width sum still fires through the production scan: the slot-0
        // script (obj+0x94, header +0x24 = 0x63F) runs, debits the player 50 and queues Csac 7.
        (walker.X, walker.Y, walker.Z) = (pad47.WorldX + widthSum - 1, pad47.WorldY, pad47.WorldZ);
        AdvanceEdgeFrame(scene);
        var fire47 = pad47.LastFire ?? throw new InvalidOperationException("pad 47 did not fire inside the width sum");
        Assert.True(fire47.Triggered);
        Assert.True(fire47.Accepted);
        Assert.Equal(RpnsVmState.SfxPurchaseAccepted, fire47.SfxId);
        Assert.Equal((50, 0), (fire47.ScoreBefore, fire47.ScoreAfter));
        Assert.Equal(0, pads.VmState.GameSession[RpnsVmState.SessionScoreP1]);
        Assert.Equal(0, scene.Objectives.Score.Score[0]); // SyncToMatchScore wrote the debit back
        Assert.Equal(1, pads.VmState.ScriptVars[18]);
        var unit7 = Assert.Single(scene.CsacSpawner.SpawnedUnits, u => u.SourceSlot.Record.Id == 7);
        Assert.Equal(0x1C, unit7.EntityType);

        // Arm E: one unit inside the height sum fires too, on pad 51 (same raw word, own latch word
        // 20 and own spawner Csac 8), with the score re-pinned the way the running session holds it.
        scene.Objectives.Score.Score[0] = 50;
        (walker.X, walker.Y, walker.Z) = (pad51.WorldX, pad51.WorldY + heightSum - 1, pad51.WorldZ);
        AdvanceEdgeFrame(scene);
        var fire51 = pad51.LastFire ?? throw new InvalidOperationException("pad 51 did not fire inside the height sum");
        Assert.True(fire51.Triggered);
        Assert.True(fire51.Accepted);
        Assert.Equal(RpnsVmState.SfxPurchaseAccepted, fire51.SfxId);
        Assert.Equal((50, 0), (fire51.ScoreBefore, fire51.ScoreAfter));
        Assert.Equal(0, scene.Objectives.Score.Score[0]);
        Assert.Equal(1, pads.VmState.ScriptVars[20]);
        var unit8 = Assert.Single(scene.CsacSpawner.SpawnedUnits, u => u.SourceSlot.Record.Id == 8);
        Assert.Equal(0x09, unit8.EntityType);
    }
}
