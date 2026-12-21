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
/// radius-sum broad phase (<c>:58-59</c>, the shifted obj+0x68 words), all strict, and then requires
/// the narrow phase <c>gTestPartPairHit</c> to return non-zero (<c>:95</c>) before the sweep delivers
/// message 11 (<c>:98-100</c>), which runs the pad's slot-0 script at obj+0x94.
///
/// The walker side of the pair is its obj+0x28 model instance, not the body origin: retail refreshes
/// obj+0x5C every frame as the obj+0x2C basis transform of the frame record of obj+0x70
/// (<c>gUpdatePlayerEntity.c:281-286</c>), and <c>gTestPartPairHit</c> (func_80061CAC) transforms the
/// pad centre through the walker's inverse view matrix and tests the walker's 3DBB part boxes against
/// it with the pad's obj+0x68 radius (func_800618CC: per axis
/// <c>|v - (centre &lt;&lt; 4)| &lt; (extent &lt;&lt; 4) + radius</c>, strict, element 0 skipped when
/// the count is 2 or more). The pad carries no Cobj model, so the mode word is the walker's
/// model+0xC bit 27 alone and the case-1/2 verdict is the same whichever side the cell order puts
/// first.
///
/// The bounds come from the shipped CONFT records read off the disc, not from literals: pad 47's raw
/// trigger word (tACT +0x24, the obj+0x6C/+0x6E words of <c>80030DE0.c:112</c>) and the live walker
/// model's frame-0 3DBB record — centre words 0-2, box extent words 3-5, radius word 6 &lt;&lt; 4,
/// height word 4, width word 7. For the shipped records the broad sums are
/// <c>(409 + 211) &lt;&lt; 4 = 9920</c> horizontal, <c>(409 + 189) &lt;&lt; 4 = 9568</c> vertical and
/// <c>6544 + 4528 = 11072</c> radius, and the narrow phase binds first due east: the walker model
/// carries exactly one part (3DBB count 1, so func_800618CC tests element 0), whose frame-0 box
/// extent x word 132 gives <c>|dx| &lt; (132 &lt;&lt; 4) + 6544 = 8656</c>.
///
/// The walker fixture binds the retail identity basis (<c>gInitEntityBase.c:143</c> -> func_80013BD8
/// copies gIdentityMatrix into obj+0x2C, <c>gBindModelInstanceWithMatrix.c:55-64</c>;
/// <see cref="MechSpawn.CreateWalker"/> does the same): a zero basis is no retail state and would
/// degenerate both the obj+0x5C transform and the part test. Every arm drives the production frame
/// (<see cref="LevelScene.AdvanceSoloFrame"/>) with the pad opened by the retail <c>Cfun</c> timer T30
/// action (tEXT 0x342, op 56 cmd 0x7A on tags 47/51) and the buy gated on the decoded L1 press edge,
/// the way <see cref="Todo53PurchasePadEndToEndTests"/> drives it; no pad flag, gate or timer field is
/// written to force a fire. RED arm: dropping the narrow phase from the production gate
/// (<see cref="LevelScene.Type14PadPairGate"/> without the <c>PartHitMask</c> term) turns the
/// exactly-8656-east reject arm red, because the broad phase alone accepts 8656 east (octagonal
/// distance 8715 &lt; 9920).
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
    public void ConftPad47PairTestBoundaryRejectsOutsideTheRetailGateAndFiresInside()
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
        var body = new MechBody { X = pad47.WorldX, Y = pad47.WorldY, Z = pad47.WorldZ, Form = 0 };
        // The retail bind state: gInitEntityBase.c:143 binds the body instance through func_80013BD8,
        // which copies gIdentityMatrix (0x10000 diagonal) into obj+0x2C
        // (gBindModelInstanceWithMatrix.c:55-64; MechSpawn.cs:47-48 does the same). AttachWalker takes
        // caller-supplied verified initialization, and a zero basis is no retail state — it would
        // degenerate the obj+0x5C transform (gUpdatePlayerEntity.c:281-286) and the part test.
        body.Basis[0] = body.Basis[4] = body.Basis[8] = 0x10000;
        scene.AttachWalker(body);
        var player = Assert.Single(scene.PlayerTargets);
        int rawPadWord = rec47.U16(0x24);
        Assert.Equal(rawPadWord, rec51.U16(0x24));
        Assert.Equal(pad47.ExtentX, rawPadWord << 4); // obj+0x68 = def->unk24 << 4 (80030DE0.c:111)
        Assert.Equal(pad47.PairTestWord, rawPadWord);
        var model = scene.Parts[0].Model!;
        var frame0 = model.FrameBounds[0];
        int walkerRadius = frame0[6] << 4, walkerHeight = frame0[4], walkerWidth = frame0[7];
        Assert.Equal(walkerRadius, player.Radius); // the +0x68 word UpdatePlayerTarget publishes
        int widthSum = (rawPadWord + walkerWidth) << 4;   // 800620D8.c:92
        int heightSum = (rawPadWord + walkerHeight) << 4; // 800620D8.c:94
        int radiusSum = pad47.ExtentX + walkerRadius;      // 800620D8.c:58, the shifted +0x68 words
        Assert.Equal((9920, 9568, 11072), (widthSum, heightSum, radiusSum));
        // The narrow phase (800620D8.c:95 -> func_80061CAC case 1/2 -> func_800618CC): the walker
        // model carries one collision part (3DBB count 1, so element 0 is tested), and its frame-0
        // box — centre words 0-2, extent words 3-5 — is tested against the pad centre with the pad's
        // +0x68 radius. Due east the binding bound is the box x test: |dx| < (extentX << 4) + radius.
        Assert.Equal(1, model.CollisionPartCount);
        Assert.True(model.UsesCollisionParts); // model+0xC bit 27 (flags 0x8A010173)
        int narrowEastBound = (frame0[3] << 4) + pad47.ExtentX; // (132 << 4) + 6544
        Assert.Equal(8656, narrowEastBound);
        Assert.Equal((0, 189, 16), (frame0[0], frame0[1], frame0[2])); // box centre words
        Assert.Equal((132, 189, 164), (frame0[3], frame0[4], frame0[5])); // box extent words

        // Open both pads through the retail timer: T30's action (tEXT 0x342) sends op 56 cmd 0x7A
        // arg 1 to tags 47/51 once the score word is above 49; the command opens the pads on the
        // next frame's message 6 (gProcessTriggerEntityCommands.c:65-79).
        scene.Objectives!.Score.Score[0] = 50;
        var t30 = pads.Timers[30];
        Assert.Equal(0x342, t30.ActionOffset);
        t30.Remaining = 0;
        var walker = scene.Walker!;

        // Arm A (the entry's worked example): 10000 units east of pad 47's centre. Outside the broad
        // width sum (octagonal distance 10059 >= 9920) and outside the narrow bound, so the pair test
        // rejects the pair and the pad must not fire. This frame also opens the pads.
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

        // Arm B: a pure-Y offset of 10000 likewise breaks the height sum (obj+0x5C sits 3024 above
        // the body origin at the identity basis, so the coord dy is 13024 >= 9568).
        Assert.True(10000 >= heightSum);
        (walker.X, walker.Y, walker.Z) = (pad47.WorldX, pad47.WorldY + 10000, pad47.WorldZ);
        AdvanceEdgeFrame(scene);
        Assert.Null(pad47.LastFire);
        Assert.Equal(50, scene.Objectives.Score.Score[0]);

        // Arm C: exactly on the narrow-phase east bound. The broad phase alone accepts 8656 east
        // (octagonal distance 8715 < 9920, 3D distance 9424 < 11072, |dy| 3024 < 9568); only the
        // func_800618CC box test rejects, and its comparison is strict (|v - centre<<4| <
        // (extent<<4) + radius), so equality rejects. This is the arm the narrow phase owns; the
        // narrow bound binds first due east.
        Assert.True(narrowEastBound < widthSum);
        (walker.X, walker.Y, walker.Z) = (pad47.WorldX + narrowEastBound, pad47.WorldY, pad47.WorldZ);
        AdvanceEdgeFrame(scene);
        Assert.Null(pad47.LastFire);
        Assert.Equal(50, scene.Objectives.Score.Score[0]);

        // Arm D: one unit inside the narrow east bound still fires through the production scan: the
        // slot-0 script (obj+0x94, header +0x24 = 0x63F) runs, debits the player 50 and queues Csac 7.
        (walker.X, walker.Y, walker.Z) = (pad47.WorldX + narrowEastBound - 1, pad47.WorldY, pad47.WorldZ);
        AdvanceEdgeFrame(scene);
        var fire47 = pad47.LastFire ?? throw new InvalidOperationException("pad 47 did not fire inside the narrow bound");
        Assert.True(fire47.Triggered);
        Assert.True(fire47.Accepted);
        Assert.Equal(RpnsVmState.SfxPurchaseAccepted, fire47.SfxId);
        Assert.Equal((50, 0), (fire47.ScoreBefore, fire47.ScoreAfter));
        Assert.Equal(0, pads.VmState.GameSession[RpnsVmState.SessionScoreP1]);
        Assert.Equal(0, scene.Objectives.Score.Score[0]); // SyncToMatchScore wrote the debit back
        Assert.Equal(1, pads.VmState.ScriptVars[18]);
        var unit7 = Assert.Single(scene.CsacSpawner.SpawnedUnits, u => u.SourceSlot.Record.Id == 7);
        Assert.Equal(0x1C, unit7.EntityType);

        // Arm E: the vertical bound on pad 51 (same raw word, own latch word 20 and own spawner
        // Csac 8). obj+0x5C quantizes to 16-unit words through the GTE transform
        // (func_80010750/func_80010234), so the body-term top of the height sum lands on a word
        // boundary: the coord dy is 9552 (one word inside 9568) at body +6528 and exactly 9568 at
        // body +6529, where the strict height sum (800620D8.c:94) rejects.
        scene.Objectives.Score.Score[0] = 50;
        (walker.X, walker.Y, walker.Z) = (pad51.WorldX, pad51.WorldY + 6529, pad51.WorldZ);
        AdvanceEdgeFrame(scene);
        Assert.Null(pad51.LastFire);
        Assert.Equal(50, scene.Objectives.Score.Score[0]);
        (walker.X, walker.Y, walker.Z) = (pad51.WorldX, pad51.WorldY + 6528, pad51.WorldZ);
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
