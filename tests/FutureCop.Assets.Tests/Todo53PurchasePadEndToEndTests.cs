using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;
using Xunit.Abstractions;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 53: the two real CONFT base buyers — <c>Cact</c> type 14, ids 47 and 51 — driven end to
/// end over <c>PA/CONFT.MIS</c> through the production per-frame path
/// (<see cref="LevelScene.AdvanceSoloFrame"/>): load the mission, place the pads, put the player
/// target at each pad's tACT record position, advance one frame per pad, and assert the bought
/// unit appears (Csac 7 spawns actor type 28, Csac 8 spawns actor type 9) and
/// <c>gGameSession[25]</c> is debited by exactly 50. The pad world poses are asserted against
/// their record values, and the pads are enabled by the retail <c>Cfun</c> timer T30 action
/// (tEXT 0x342: op 56 cmd 0x7A arg 1 on tags 47/51), not by a synthesised pad.
/// </summary>
public sealed class Todo53PurchasePadEndToEndTests
{
    private readonly ITestOutputHelper _output;

    public Todo53PurchasePadEndToEndTests(ITestOutputHelper output) => _output = output;

    [RetailFact]
    public void ConftBasePads47And51ChargeFiftyAndSpawnCsac7Type28AndCsac8Type9PerFrame()
    {
        string path = LevelSceneRetirementTests.FindMission()!;
        byte[] bytes = File.ReadAllBytes(path);
        var records = MissionEntities.Parse(bytes);
        var rec47 = Assert.Single(records,
            r => r.Container == EntityContainer.Cact && r.Id == 47 && r.Type == 14);
        var rec51 = Assert.Single(records,
            r => r.Container == EntityContainer.Cact && r.Id == 51 && r.Type == 14);
        var csac7 = Assert.Single(records, r => r.Container == EntityContainer.Csac && r.Id == 7);
        var csac8 = Assert.Single(records, r => r.Container == EntityContainer.Csac && r.Id == 8);
        Assert.Equal(28, csac7.Type);   // dreadnought rail mover
        Assert.Equal(9, csac8.Type);    // flyer

        var scene = new LevelScene(path) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        var pads = scene.PurchasePads!;
        var pad47 = pads.FindPad(47)!;
        var pad51 = pads.FindPad(51)!;

        // World pose equals the tACT record: the type-14 loader copies +0x08/+0x0C/+0x10
        // verbatim, and the surface snap at these two spots is 0, so Y equals the record word.
        Assert.Equal((rec47.X, rec47.Y, rec47.Z), (pad47.WorldX, pad47.WorldY, pad47.WorldZ));
        Assert.Equal((rec51.X, rec51.Y, rec51.Z), (pad51.WorldX, pad51.WorldY, pad51.WorldZ));
        // Slot-0 trigger scripts come from the Cact header word +0x24: 0x63F / 0x65F.
        Assert.Equal((0x63F, 0x65F), (pad47.Script0Offset, pad51.Script0Offset));
        Assert.Equal(rec47.Scripts[0], pad47.Script0Offset);
        Assert.Equal(rec51.Scripts[0], pad51.Script0Offset);
        // Both pads start disabled (tACT +0x28 bit 0x10) and gate on walker mode (bit 0x04).
        Assert.False(pad47.IsEnabled);
        Assert.False(pad51.IsEnabled);
        Assert.True(pad47.RequiresWalkerMode);
        Assert.True(pad51.RequiresWalkerMode);

        // Cfun T30's action (tEXT 0x342) enables both pads via op 56 cmd 0x7A arg 1 on tags
        // 47/51; force the timer due so the first frame runs that real retail bytecode.
        var t30 = pads.Timers[30];
        Assert.Equal(0x342, t30.ActionOffset);
        t30.Remaining = 0;

        // Player target at the 14/47 record position, walker form (busy == false).
        scene.Objectives!.Score.Score[0] = 50;
        var body = new MechBody { X = rec47.X, Y = rec47.Y, Z = rec47.Z, Form = 0 };
        // The retail bind state: gInitEntityBase.c:143 binds the body instance through func_80013BD8,
        // which copies gIdentityMatrix (0x10000 diagonal) into obj+0x2C
        // (gBindModelInstanceWithMatrix.c:55-64; MechSpawn.cs:47-48 does the same), so the pair
        // scan's obj+0x5C coord and its gTestPartPairHit narrow phase see a real basis.
        body.Basis[0] = body.Basis[4] = body.Basis[8] = 0x10000;
        scene.AttachWalker(body);
        var player = Assert.Single(scene.PlayerTargets);
        Assert.Equal(scene.Actor.Id, player.RecordId);
        Assert.Equal((rec47.X, rec47.Y, rec47.Z), (player.X, player.Y, player.Z));
        // The production type-14 gate itself (LevelScene.Type14PadPairGate, the predicate
        // AdvancePurchasePads runs): the collision-grid pair test with its gTestPartPairHit narrow
        // phase accepts the walker standing on the pad (800620D8.c:45-95).
        Assert.True(scene.Type14PadPairGate(pad47, player));

        // T30's action runs in the frame that fires it and only stores cmd 0x7A in the pads' +0x0C
        // slots (8004DA84.c:57-63); the pads open on the next frame's message 6
        // (gProcessTriggerEntityCommands.c:52-84). That frame is the one that fires pad 47: script
        // 0x63F debits gGameSession[25] by 50, latches ScriptVars[18] and queues a burst on Csac 7,
        // and the :210 spawner drain spawns the unit in the same frame.
        int scoreBefore = scene.Objectives.Score.Score[0];
        // The type-14 pad gates on the L1 special phase (8002F8B8.c:122 via 8003151C's flag-0x04
        // arg): decode the translated L1 word through the walker so the pad scan inside the next
        // frame sees the press edge. AdvanceSoloFrame scans pads before it decodes the word
        // (800271A4.c:181 before :183), so the edge must be decoded one step ahead.
        scene.AdvanceWalker(0, 0x02000000, AnalogPad.Digital);
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.False(pad47.IsEnabled, "cmd 0x7A was applied in the frame that sent it");
        Assert.Equal(scoreBefore, scene.Objectives.Score.Score[0]);
        // Fresh L1 press edge for the opened pad, then the frame that buys.
        scene.AdvanceWalker(0, 0x02000000, AnalogPad.Digital);
        var frame1 = scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.True(pad47.IsEnabled);
        Assert.True(frame1.Spawned >= 1);
        Assert.Equal(1, pads.VmState.ScriptVars[18]);
        int gs25After47 = pads.VmState.GameSession[RpnsVmState.SessionScoreP1];
        Assert.Equal(scoreBefore - 50, gs25After47);
        Assert.Equal(scoreBefore - 50, scene.Objectives.Score.Score[0]); // SyncToMatchScore wrote it back
        var unit7 = Assert.Single(scene.CsacSpawner!.SpawnedUnits, u => u.SourceSlot.Record.Id == 7);
        Assert.Equal(28, unit7.EntityType);
        _output.WriteLine($"pad Cact 14/47 at ({pad47.WorldX},{pad47.WorldY},{pad47.WorldZ}), script 0x{pad47.Script0Offset:X}: " +
            $"spawner id {unit7.SourceSlot.Record.Id}, actor type {unit7.EntityType}, " +
            $"charged {scoreBefore - gs25After47} (gs[25] {scoreBefore} -> {gs25After47})");

        // Second frame of the same session: walker moved to the 14/51 record position -> the
        // 0x65F script debits 50 again and queues Csac 8, whose record is actor type 9.
        scene.Objectives.Score.Score[0] = 50;
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (rec51.X, rec51.Y, rec51.Z);
        int scoreBefore2 = scene.Objectives.Score.Score[0];
        // Fresh L1 press edge for the second pad: the first frame's decode left the phase on
        // held/idle, so re-decode L1 through the walker before the firing frame.
        scene.AdvanceWalker(0, 0x02000000, AnalogPad.Digital);
        var frame2 = scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.True(frame2.Spawned >= 1);
        Assert.Equal(1, pads.VmState.ScriptVars[20]);
        int gs25After51 = pads.VmState.GameSession[RpnsVmState.SessionScoreP1];
        Assert.Equal(scoreBefore2 - 50, gs25After51);
        Assert.Equal(scoreBefore2 - 50, scene.Objectives.Score.Score[0]);
        var unit8 = Assert.Single(scene.CsacSpawner!.SpawnedUnits, u => u.SourceSlot.Record.Id == 8);
        Assert.Equal(9, unit8.EntityType);
        _output.WriteLine($"pad Cact 14/51 at ({pad51.WorldX},{pad51.WorldY},{pad51.WorldZ}), script 0x{pad51.Script0Offset:X}: " +
            $"spawner id {unit8.SourceSlot.Record.Id}, actor type {unit8.EntityType}, " +
            $"charged {scoreBefore2 - gs25After51} (gs[25] {scoreBefore2} -> {gs25After51})");
    }
}
