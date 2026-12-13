using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The stat-block writes of gUpdatePlayerEntity (:249-253) as the results panel reads them:
/// func_800588D4 adds the frame tick to <c>(data-&gt;unkAD &lt;&lt; 2) + 0x28</c> (results ids 17/18, and
/// the ids of their <c>a + b</c> sum at 19) and stamps <c>gFrameTime</c> into +0x24 (id 16) once the
/// player's own claim word <c>+0x84 + 4 * c1</c> is above zero, both inside its
/// <c>gGameSession-&gt;unk5C == 1</c> gate. The block is the player entity's state block
/// (<see cref="MechBody.Stats"/>), the <c>struct Player</c> of gGetPlayerResultsStat.c:2, and every
/// test below drives it through the live solo or split frame of <see cref="LevelScene"/>.
/// </summary>
public sealed class ResultsPlayerBlockWriterTests
{
    /// <summary>Frame tick of the flow: gStepGameplayFrameTime floors the delta at five ticks.</summary>
    private const int Dt = RetailClock.TicksPerFrame;

    private static string Conft => LevelSceneRetirementTests.FindMission()!;

    [RetailFact]
    public void FirstOutpostStampFillsThePlayerColumnRowOfASoloMatch()
    {
        var scene = new LevelScene(Conft) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        var vm = pads.VmState;
        var walker = Assert.IsType<MechBody>(scene.Walker);

        // CONFT.MIS Cact 12's second load script stores 1 in the session mode word (op 29), the gate
        // of gUpdatePlayerEntity.c:249; the claim word +0x84 only the helipad scripts raise.
        Assert.Equal(1, vm.GameSession[RpnsVmState.SessionGameMode]);
        Assert.Equal(0, vm.GameSession[RpnsVmState.SessionHelipadClaimsP1]);

        // Forty frames without a locomotion substep advance gFrameTime (D_8009FAA4) and still add to the
        // walker word: gUpdatePlayerEntity.c:250 adds arg1, the message 6 payload gFrameDelta of
        // gRunSoloSessionFrame.c:180, so the count is 40 frames x 5 ticks and not the substeps. The
        // stamp of :251-252 stays zero because the claim word +0x84 is still zero.
        for (int i = 0; i < 40; i++) Frame(scene, PadButtons.None, steps: 0);
        Assert.Equal(0, walker.Stats.Word32(0x12));
        Assert.Equal(40 * Dt, walker.Stats.A);
        Assert.Equal(0, walker.Stats.B);

        // The paid claim of a P1 helipad (pads 151/167/189/211 of CONFT.MIS; 152 is the claim pad of
        // ConftPlayerCaptureTests): the pad script buys the unit and its op 21 raises the player's
        // claim word, which the score word pays for. The frame that first sees the claim word stamps
        // the gFrameTime of that frame (gUpdatePlayerEntity.c:251-252).
        var claim = pads.FindPad(152)!;
        scene.Objectives!.Score.Score[0] = 100;
        (walker.X, walker.Y, walker.Z) = (claim.WorldX, claim.WorldY, claim.WorldZ);
        int stamp = 0;
        var buttons = new[] { PadButtons.None, PadButtons.L1, PadButtons.L1, PadButtons.None, PadButtons.None };
        foreach (var held in buttons)
        {
            Frame(scene, held, steps: 1);
            if (stamp == 0) stamp = walker.Stats.Word32(0x12);
        }
        Assert.Equal(1, vm.GameSession[RpnsVmState.SessionHelipadClaimsP1]);
        Assert.True(claim.IsRetired);
        Assert.NotEqual(0, stamp);
        Assert.Equal(stamp, walker.Stats.Word32(0x12));
        // The block follows the gate, not the locomotion substeps: the forty-five frames driven so far
        // added their five ticks each (:250), with or without a substep.
        Assert.True(stamp < scene.PurchaseFrameTime);
        Assert.Equal(45 * Dt, walker.Stats.A);

        // +0x24 is stamped once: the frames after it keep the first value.
        Frame(scene, PadButtons.None, steps: 0);
        Assert.Equal(stamp, walker.Stats.Word32(0x12));

        // The solo match ends the retail way and the panel draws the block of the player column.
        Assert.Equal(MatchOutcome.Victory, EnterResults(scene, vm));
        var rows = scene.ResultRows;
        Assert.Equal("First Outpost", rows[5].Label);
        string drawn = ResultsTextBlock.FormatTimeMmSs(stamp);
        Assert.NotEqual("00:00", drawn);
        Assert.Equal(drawn, rows[5].Player);
        // The no-player column reads the empty module defaults table for id 16 (:86).
        Assert.Equal("00:00", rows[5].Opponent);
    }

    [RetailFact]
    public void FormTimeAccumulatorsFillTheWalkerHoverAndTotalRows()
    {
        var scene = new LevelScene(Conft);
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        var vm = pads.VmState;
        var walker = Assert.IsType<MechBody>(scene.Walker);
        Assert.Equal(0, walker.Form);

        // Sixty walker frames of one locomotion substep: +0x28 collects five ticks per frame, the
        // frame's own delta (gUpdatePlayerEntity.c:250 adds arg1 = gFrameDelta), not the eight ticks of
        // the substep.
        for (int i = 0; i < 60; i++) Frame(scene, PadButtons.None, steps: 1);
        Assert.Equal(60 * Dt, walker.Stats.A);
        Assert.Equal(0, walker.Stats.B);

        // The L1 + R1 chord starts the form change. The stat write of :249-253 precedes the form step
        // of :259, so this frame still adds to the walker word and flips the form afterwards.
        Frame(scene, PadButtons.L1 | PadButtons.R1, steps: 1);
        Assert.Equal(1, walker.Form);
        Assert.Equal(61 * Dt, walker.Stats.A);
        Assert.Equal(0, walker.Stats.B);

        // The hover frames that follow collect into +0x2C instead.
        for (int i = 0; i < 20; i++) Frame(scene, PadButtons.None, steps: 1);
        Assert.Equal(61 * Dt, walker.Stats.A);
        Assert.Equal(20 * Dt, walker.Stats.B);

        Assert.Equal(MatchOutcome.Victory, EnterResults(scene, vm));
        var rows = scene.ResultRows;
        Assert.Equal(new[] { "Total Time", "First Death", "First Outpost", "Time as Walker", "Time as Hovercraft" },
            rows.Skip(3).Select(row => row.Label).ToArray());
        Assert.Equal(ResultsTextBlock.FormatTimeMmSs(walker.Stats.A + walker.Stats.B), rows[3].Player);
        Assert.Equal(ResultsTextBlock.FormatTimeMmSs(walker.Stats.A), rows[6].Player);
        Assert.Equal(ResultsTextBlock.FormatTimeMmSs(walker.Stats.B), rows[7].Player);
        // The 300-tick time conversion of gDrawResultsTextBlock.c:96-98, seconds = (ticks + 0x96) / 300:
        // the walker word holds the 61 frames x 5 = 305 ticks, the hover word the 20 hover frames x 5 =
        // 100 plus the 1 tick of the results frame (its form is already hover at the write of :250), so
        // 305 and 101 are 00:01 and 00:00 and their 406 sum is 00:01.
        Assert.Equal("00:01", rows[6].Player);
        Assert.Equal("00:00", rows[7].Player);
        Assert.Equal("00:01", rows[3].Player);
        // The no-player column answers 0 for 17/18 (:70-71) and substitutes the active player for the
        // id 19 sum (:89).
        Assert.Equal("00:00", rows[6].Opponent);
        Assert.Equal("00:00", rows[7].Opponent);
        Assert.Equal("00:01", rows[3].Opponent);
    }

    /// <summary>
    /// The split frame writes each player's own state block: <see cref="LevelScene.AdvanceSplitFrame"/>
    /// runs P2's func_800588D4 after P1's (gRunEntityWorldTick:183), and P2's control +0xC1 is 1, so
    /// its stamp tests the second claim word +0x88. The results panel then draws those very blocks:
    /// retail passes p2 = gPlayerEntity2[0]-&gt;unkAC whenever gSinglePlayerEntity is not set
    /// (gDrawPlayerResultsScreen.c:125-130), and only a one-player match publishes that AI entity
    /// (gInitStrategicDrone.c:243), so the second column of a split match is player 2's.
    /// </summary>
    [RetailFact]
    public void SplitMatchStampsEachPlayersOwnBlockAndDrawsBothColumns()
    {
        var scene = new LevelScene(Conft);
        scene.EnableMechMovement();
        scene.EnableObjectives();
        scene.EnableSecondPlayer();
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        var vm = pads.VmState;
        var p1 = Assert.IsType<MechBody>(scene.Walker);
        var p2 = Assert.IsType<MechBody>(scene.SecondPlayer);
        Assert.Equal((0, 1), (p1.Port, p2.Port));

        // Forty split frames without a locomotion substep: gFrameTime (D_8009FAA4) moves on, the two
        // blocks stay zero, so the stamps below are a nonzero time and no form tick is involved.
        for (int i = 0; i < 40; i++) StepSplit(scene, flags: 0, secondFlags: 0, steps: 0);
        Assert.Equal(0, p1.Stats.Word32(0x12));
        Assert.Equal(0, p2.Stats.Word32(0x12));

        // Both claim words above zero, as a helipad script of each side leaves them (op 21 of
        // 80069D68.c:243-245; SkyCaptainSystem.Economy.F84/F88 is the source
        // PurchasePadSystem.SyncFromEconomy copies into +0x84/+0x88 every frame). P2's own capture and
        // purchase paths are not ported, so its word is seeded instead of claimed.
        scene.SkyCaptain!.Economy.F84 = 1;
        scene.SkyCaptain!.Economy.F88 = 1;
        StepSplit(scene, flags: 0, secondFlags: 0, steps: 0);
        Assert.Equal(1, vm.GameSession[RpnsVmState.SessionHelipadClaimsP1]);
        Assert.Equal(1, vm.GameSession[RpnsVmState.SessionHelipadClaimsP1 + 1]);
        int stamp = p1.Stats.Word32(0x12);
        Assert.NotEqual(0, stamp);
        Assert.Equal(scene.PurchaseFrameTime, stamp);
        Assert.Equal(stamp, p2.Stats.Word32(0x12));

        // Each body adds the frame's own delta to its form word (gUpdatePlayerEntity.c:250 adds arg1 =
        // gFrameDelta), so the forty-three split frames driven so far leave 43 x 5 ticks, whatever
        // locomotion they carried.
        for (int i = 0; i < 2; i++) StepSplit(scene, flags: 0, secondFlags: 0, steps: 1);
        Assert.Equal(43 * Dt, p1.Stats.A);
        Assert.Equal(43 * Dt, p2.Stats.A);
        Assert.Equal(0, p1.Stats.B);
        Assert.Equal(0, p2.Stats.B);

        // The split match ends the retail way and both columns print the block of their own player.
        vm.SessionPointerBank[2] = 1;
        vm.GameSession[0x40 / 4] = 0;
        scene.AdvanceSplitFrame(1, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
        Assert.Equal(MatchOutcome.Victory, scene.MatchResult);
        var rows = scene.ResultRows;
        string drawn = ResultsTextBlock.FormatTimeMmSs(stamp);
        Assert.NotEqual("00:00", drawn);
        Assert.Equal(("First Outpost", drawn, drawn), (rows[5].Label, rows[5].Player, rows[5].Opponent));
        // The form rows of both sides are the 43 frames x 5 = 215 ticks of the split frames plus the 1
        // tick of this end frame, 216 walker ticks each, which the bias of the 300-tick conversion
        // (gDrawResultsTextBlock.c:96-98, seconds = (ticks + 0x96) / 300) already renders as 00:01; the
        // hover words are still zero.
        Assert.Equal(("00:01", "00:01"), (rows[6].Player, rows[6].Opponent));
        Assert.Equal(("00:00", "00:00"), (rows[7].Player, rows[7].Opponent));
    }

    /// <summary>
    /// func_800588D4:250 adds arg1, the payload of the frame's message 6, i.e. gFrameDelta
    /// (gRunSoloSessionFrame.c:180 broadcasts it and gHandlePlayerEntityMsg.c:95 hands it on), so a solo
    /// frame without a locomotion substep still moves the walker word by the frame delta, and a frame
    /// with substeps moves it by the same delta: the substeps of the port's locomotion driver never
    /// reach that store.
    /// </summary>
    [RetailFact]
    public void SoloFrameStatStoreCountsTheFrameDeltaWhateverTheSubsteps()
    {
        var scene = new LevelScene(Conft);
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var vm = Assert.IsType<PurchasePadSystem>(scene.PurchasePads).VmState;
        var walker = Assert.IsType<MechBody>(scene.Walker);
        // The gate of :249 is the session mode word CONFT.MIS stores (op 29 of its Cact 12 load script).
        Assert.Equal(1, vm.GameSession[RpnsVmState.SessionGameMode]);
        Assert.Equal(0, walker.Form);

        // Zero substeps: the frame adds its five ticks, not the zero locomotion ticks.
        scene.AdvanceSoloFrame(Dt, 0, 0, AnalogPad.Digital);
        Assert.Equal(Dt, walker.Stats.A);

        // Two substeps are sixteen locomotion ticks; the store still counts the frame's five.
        scene.AdvanceSoloFrame(Dt, 2, 0, AnalogPad.Digital);
        Assert.Equal(2 * Dt, walker.Stats.A);
        Assert.Equal(0, walker.Stats.B);
    }

    /// <summary>
    /// The split frame hands the same delta to the second player's own store
    /// (gRunSessionFrame.c:228 -&gt; gHandlePlayerEntityMsg.c:95 -&gt; gUpdatePlayerEntity.c:250 on P2's
    /// block), so both bodies move by the frame's ticks, with or without locomotion substeps.
    /// </summary>
    [RetailFact]
    public void SplitFrameStatStoreCountsEachPlayersFrameDelta()
    {
        var scene = new LevelScene(Conft);
        scene.EnableMechMovement();
        scene.EnableObjectives();
        scene.EnableSecondPlayer();
        var vm = Assert.IsType<PurchasePadSystem>(scene.PurchasePads).VmState;
        var p1 = Assert.IsType<MechBody>(scene.Walker);
        var p2 = Assert.IsType<MechBody>(scene.SecondPlayer);
        Assert.Equal(1, vm.GameSession[RpnsVmState.SessionGameMode]);
        Assert.Equal((0, 0), (p1.Form, p2.Form));

        // Zero substeps: both blocks take the frame's five ticks.
        StepSplit(scene, flags: 0, secondFlags: 0, steps: 0);
        Assert.Equal((Dt, Dt), (p1.Stats.A, p2.Stats.A));

        // Two substeps are sixteen locomotion ticks per body; the stores count the frame's five.
        StepSplit(scene, flags: 0, secondFlags: 0, steps: 2);
        Assert.Equal((2 * Dt, 2 * Dt), (p1.Stats.A, p2.Stats.A));
        Assert.Equal((0, 0), (p1.Stats.B, p2.Stats.B));
    }

    /// <summary>
    /// The retail countdown of the match end (gAdvanceGameplayScreenCountdown writes -1 and the port
    /// enters results on it) with the winning goal word of gDrawPlayerResultsScreen.c:142-143.
    /// </summary>
    private static MatchOutcome EnterResults(LevelScene scene, RpnsVmState vm)
    {
        vm.SessionPointerBank[2] = 1;
        vm.GameSession[0x40 / 4] = 0;
        scene.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);
        return Assert.IsType<MatchOutcome>(scene.MatchResult);
    }

    private static void Frame(LevelScene scene, PadButtons buttons, int steps)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, buttons, PadMapping.Default);
        uint translated = MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
        scene.HeldButtons = buttons;
        scene.HeldPadWord = translated;
        scene.AdvanceSoloFrame(Dt, steps, translated, AnalogPad.Digital);
    }

    private static void StepSplit(LevelScene scene, uint flags, uint secondFlags, int steps) =>
        scene.AdvanceSplitFrame(Dt, steps, flags, AnalogPad.Digital, secondFlags, AnalogPad.Digital);

    private static void PlacePlayer(LevelScene scene, CaptureObjective objective)
    {
        var walker = scene.Walker!;
        (walker.X, walker.Y, walker.Z) = (objective.X, objective.Y, objective.Z);
    }
}
