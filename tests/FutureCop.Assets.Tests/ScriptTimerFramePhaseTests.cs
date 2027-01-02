using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 257: retail steps the <c>Cfun</c> script timers at the end of the frame. gRunSoloSessionFrame.c
/// runs gUpdateRegisteredSpawners (:210), func_80026D9C (:211, the scratchpad wrapper of
/// gTickScriptTimers / func_80049564) and gSweepRetiredEntities (:212) in that order; the split frame
/// has the same three calls (gRunSessionFrame.c:318-320). Those are the only call sites of
/// func_80026D9C, so a timer action never reaches the spawners of the frame it fires in. The tests run
/// the live host (<see cref="FcMainMenu.MenuFlow"/>) into <see cref="LevelScene.AdvanceSoloFrame"/> and
/// <see cref="LevelScene.AdvanceSplitFrame"/>.
/// </summary>
public sealed class ScriptTimerFramePhaseTests
{
    /// <summary>CONFT main-base P1 tank pad (Cact 107): its script raises ScriptVars[11], which the
    /// Cfun timer T18 drains into a burst on Csac 75 (see PurchasePathTests).</summary>
    private const int TankPad = 107;
    private const int TankSpawner = 75;
    private const int TankTimer = 18;
    private const double FrameSeconds = 0.033;

    /// <summary>
    /// Acceptance 1: the shipped T18 action queues the tank burst. The registered spawners of the frame
    /// it fires in do not spawn the tank; the next frame's spawners do.
    /// </summary>
    [ConftFact]
    public void SoloFrameTimerActionReachesTheSpawnersOfTheNextFrame() =>
        AssertTimerActionSpawnsNextFrame(menuDowns: 2, split: false);

    /// <summary>The same on the split frame (gRunSessionFrame.c:318-320).</summary>
    [ConftFact]
    public void SplitFrameTimerActionReachesTheSpawnersOfTheNextFrame() =>
        AssertTimerActionSpawnsNextFrame(menuDowns: 3, split: true);

    private static void AssertTimerActionSpawnsNextFrame(int menuDowns, bool split)
    {
        var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns);
        var scene = flow.Level!;
        Assert.Equal(split, scene.SecondPlayer is not null);
        var spawner = scene.CsacSpawner!;
        // Only the tank under test may spawn, so the count below is the T18 burst alone.
        spawner.GatePredicate = (slot, _) => slot.Record.Id == TankSpawner;
        var pads = scene.PurchasePads!;
        var vars = pads.VmState.ScriptVars;
        var timer = pads.Timers[TankTimer];

        // Buy a tank through the pad's own script (the purchase the pad trigger runs).
        scene.Objectives!.Score.Score[0] = 5;
        pads.VmState.GameSession[RpnsVmState.SessionScoreP1] = 5;
        var bought = pads.TryTriggerPad(pads.FindPad(TankPad)!, new PlayerTarget(scene.Actor.Id, 0, 0, 0, 0, busy: false));
        Assert.True(bought.Accepted);
        Assert.Equal(1, vars[11]);

        int Tanks() => spawner.SpawnedUnits.Count(u => u.RecordId == TankSpawner);
        int firingFrame = -1;
        for (int f = 0; f < 200 && firingFrame < 0; f++)
        {
            int tanks = Tanks();
            flow.Advance(FrameSeconds);
            if (vars[11] != 0) continue;
            firingFrame = f;
            // The action ran in this frame (:211), after this frame's spawners (:210).
            Assert.Equal(tanks, Tanks());
            Assert.True(timer.Remaining >= 0);
        }
        Assert.True(firingFrame >= 0, "T18 never fired");

        int before = Tanks();
        flow.Advance(FrameSeconds);
        Assert.True(Tanks() > before, "the next frame's spawners did not spawn the queued tank");
    }

    /// <summary>
    /// Acceptance 2: inside one frame the timer walk runs after gUpdateRegisteredSpawners and before
    /// gSweepRetiredEntities, on the solo and on the split frame.
    /// </summary>
    [ConftFact]
    public void TimerWalkRunsBetweenSpawnersAndSweepOnBothFrameDrivers()
    {
        foreach (int menuDowns in new[] { 2, 3 })
        {
            var flow = SplitScreenFrameDriverTests.StartConftLevel(menuDowns);
            var scene = flow.Level!;
            Assert.Equal(menuDowns == 3, scene.SecondPlayer is not null);
            var phases = new List<LevelScene.FramePhase>();
            scene.FramePhaseTrace = phases.Add;
            scene.PurchasePads!.TimerWalkTrace = () => phases.Add(LevelScene.FramePhase.ScriptTimers);
            flow.Advance(FrameSeconds);
            Assert.Equal(new[]
            {
                LevelScene.FramePhase.RegisteredSpawners,
                LevelScene.FramePhase.ScriptTimers,
                LevelScene.FramePhase.SweepRetired,
            }, phases);
        }
    }
}
