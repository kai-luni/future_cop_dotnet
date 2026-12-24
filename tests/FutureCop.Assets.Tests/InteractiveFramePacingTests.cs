using FcMainMenu;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Transfers the round-8 QEMU cases for the interactive-loop pacing function
/// gWaitForInteractiveFrameTicks (func_80027E68, gWaitForInteractiveFrameTicks.c:37-55) to the
/// managed production path: test_80027E68 (leaf_queue_r8_harness.c:985-1012) with its sub-five
/// polling, the exactly-five single poll and the 0x12C/0x12D delta-cap boundary. Every case is
/// driven through the same MenuFlow host calls the desktop loop uses (UseInteractiveFramePacing +
/// WaitForInteractiveFrameTicks, tools/FcMainMenu/Program.cs) and through the TV host's timer tick
/// (TvLevelControl.Tick -> PollInteractiveFrameTick, tools/FcMainMenu.Tizen/TvLevelControl.cs),
/// not through the component in isolation. The harness fixture is kept: the mapped-pad poll
/// rec_pad (leaf_queue_r8_harness.c:222) advances gGameClock by clock_step on every poll.
/// Expectations are worked from the C unit body and the harness, not from the port's output.
/// </summary>
public class InteractiveFramePacingTests
{
    /// <summary>Clock in Stopwatch ticks at a known frequency, advanced by the test like the NUI timer.</summary>
    private sealed class FakeClock
    {
        public const long Frequency = 1_000_000;
        public long Now = 5_000_000;
        public void Ms(double ms) => Now += (long)Math.Round(ms * Frequency / 1000.0);
    }

    /// <summary>
    /// The harness rig: gGameClock (D_8009FA60) plus clock_step per rec_pad poll, wired into the
    /// flow through the desktop host's own calls. FrameTimeAtRead records the gFrameTime each
    /// clock read observes, i.e. what the previous poll published (gWaitForInteractiveFrameTicks.c:46).
    /// </summary>
    private sealed class Rig
    {
        public readonly MenuFlow Flow = new("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);
        public readonly List<int> FrameTimeAtRead = new();
        public int GameClock;
        public int ClockStep;
        public int Polls;

        public Rig(int frameTickBase)
        {
            Flow.UseInteractiveFramePacing(ReadClock, RecPad);
            Flow.FramePacing!.FrameTickBase = frameTickBase;
        }

        /// <summary>rec_pad (func_80057864 stand-in, leaf_queue_r8_harness.c:222): one pad poll and gGameClock += clock_step.</summary>
        private void RecPad()
        {
            Polls++;
            GameClock += ClockStep;
        }

        /// <summary>The gGameClock read (D_8009FA60).</summary>
        private int ReadClock()
        {
            FrameTimeAtRead.Add(Flow.FramePacing!.FrameTime);
            return GameClock;
        }
    }

    // leaf_queue_r8_harness.c:988-1000 (test_80027E68 phases 1-2): from gGameClock 100 and
    // gFrameTickBase 100 with clock_step 2 the wait polls until the difference reached 6 (three
    // polls, delta 6, base and frame time 106); clock_step 5 on the state the first wait left
    // (clock 106, base 106) needs exactly one poll and stores the minimum delta 5.
    [Fact]
    public void WaitPollsUntilFiveTicksPass()
    {
        var rig = new Rig(frameTickBase: 100) { GameClock = 100, ClockStep = 2 };
        int delta = rig.Flow.WaitForInteractiveFrameTicks();
        Assert.Equal(3, rig.Polls);
        Assert.Equal(3, rig.Flow.FramePacing!.LastPollCount);
        Assert.Equal(6, delta);
        Assert.Equal(6, rig.Flow.FramePacing!.FrameDelta);
        Assert.Equal(106, rig.Flow.FramePacing!.FrameTickBase);
        Assert.Equal(106, rig.Flow.FramePacing!.FrameTime);

        rig.ClockStep = 5;
        rig.Polls = 0;
        delta = rig.Flow.WaitForInteractiveFrameTicks();
        Assert.Equal(1, rig.Polls);
        Assert.Equal(1, rig.Flow.FramePacing!.LastPollCount);
        Assert.Equal(5, delta);
        Assert.Equal(5, rig.Flow.FramePacing!.FrameDelta);
        Assert.Equal(111, rig.Flow.FramePacing!.FrameTickBase);
        Assert.Equal(111, rig.Flow.FramePacing!.FrameTime);
    }

    // leaf_queue_r8_harness.c:1002-1011 (test_80027E68 phases 3-4): from base 0 and clock 0 with
    // clock_step 300 the delta 300 passes (below the 0x12D trigger); clock_step 301 stores the
    // capped delta 0x12C while the base takes the full current tick 601.
    [Fact]
    public void DeltaCapsAt300ButBaseTakesTheFullTick()
    {
        var rig = new Rig(frameTickBase: 0) { GameClock = 0, ClockStep = 300 };
        int delta = rig.Flow.WaitForInteractiveFrameTicks();
        Assert.Equal(300, delta);
        Assert.Equal(300, rig.Flow.FramePacing!.FrameDelta);
        Assert.Equal(300, rig.Flow.FramePacing!.FrameTickBase);

        rig.ClockStep = 301;
        delta = rig.Flow.WaitForInteractiveFrameTicks();
        Assert.Equal(300, delta);
        Assert.Equal(300, rig.Flow.FramePacing!.FrameDelta);
        Assert.Equal(601, rig.Flow.FramePacing!.FrameTickBase);
        Assert.Equal(601, rig.Flow.FramePacing!.FrameTime);
    }

    // gWaitForInteractiveFrameTicks.c:46 publishes gFrameTime = current inside the poll loop, so
    // the sub-five polls publish too: with clock_step 2 from (clock 100, base 100) the clock reads
    // observe the frame time the previous poll published (0 initially, then 102, 104) and the wait
    // ends holding the full current tick 106.
    [Fact]
    public void FrameTimePublishesOnEveryPoll()
    {
        var rig = new Rig(frameTickBase: 100) { GameClock = 100, ClockStep = 2 };
        rig.Flow.WaitForInteractiveFrameTicks();
        Assert.Equal(new[] { 0, 102, 104 }, rig.FrameTimeAtRead);
        Assert.Equal(106, rig.Flow.FramePacing!.FrameTime);
    }

    // gWaitForInteractiveFrameTicks.c:45,47: diff = current - gFrameTickBase is a signed s32 and
    // the loop condition is diff < 5, so a clock behind the base keeps polling instead of wrapping
    // the comparison: from base 100 and clock 90 with clock_step 2 the diff runs -8, -6, -4, -2,
    // 0, 2, 4 and only the eighth poll (clock 106, diff 6) ends the wait.
    [Fact]
    public void ClockBehindBaseKeepsPollingSigned()
    {
        var rig = new Rig(frameTickBase: 100) { GameClock = 90, ClockStep = 2 };
        int delta = rig.Flow.WaitForInteractiveFrameTicks();
        Assert.Equal(8, rig.Polls);
        Assert.Equal(6, delta);
        Assert.Equal(106, rig.Flow.FramePacing!.FrameTickBase);
        Assert.Equal(106, rig.Flow.FramePacing!.FrameTime);
    }

    [Fact]
    public void DesktopHostWaitsForInteractiveFrameTicksInItsFrameLoop()
    {
        // Program.cs is not compiled into this test project. Check its host wiring separately from
        // the MenuFlow timing tests above, which call the wait directly and cannot detect its removal.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? program = null;
        for (; dir != null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "tools", "FcMainMenu", "Program.cs");
            if (File.Exists(candidate)) { program = candidate; break; }
        }
        Assert.NotNull(program);
        string source = File.ReadAllText(program!).Replace("\r\n", "\n");
        int start = source.IndexOf("while (true) {", StringComparison.Ordinal);
        Assert.True(start >= 0, "Desktop host frame loop not found.");
        int end = source.IndexOf("\n}\nframeLog?.Flush();", start, StringComparison.Ordinal);
        Assert.True(end > start, "Desktop host frame loop end not found.");
        string loop = source.Substring(start, end - start);
        Assert.Matches(@"(?m)^\s*flow\.WaitForInteractiveFrameTicks\(\);\s*$", loop);
    }

    // The TV host boundary: TvLevelControl wires the pacing boundary in its constructor and Tick
    // runs one poll iteration per front-end timer tick, the NUI timer repeating the poll that
    // retail's do-while repeats internally. The fake clock advances like the NUI timer; 10 ms per
    // tick is 3 retail ticks (300 ticks/s), so two ticks reproduce the harness's sub-five shape
    // (leaf_queue_r8_harness.c:988-995): the first poll sees diff 3 and only publishes the frame
    // time, the second sees diff 6 and stores delta 6 with the base at the full current tick.
    [Fact]
    public void TvTimerTickPollsTheBoundaryOncePerTick()
    {
        var clock = new FakeClock();
        var flow = new MenuFlow("/nonexistent/CW/FE.MIS", SceneKind.Level, TextWriter.Null, TextWriter.Null);
        var tv = new TvLevelControl(flow, () => clock.Now, FakeClock.Frequency);
        var pacing = flow.FramePacing!;
        Assert.NotNull(pacing);

        clock.Ms(10);
        Assert.False(tv.Tick());
        Assert.Equal(1, pacing.PollCount);
        Assert.Equal(3, pacing.FrameTime);
        Assert.Equal(0, pacing.FrameDelta);
        Assert.Equal(0, pacing.FrameTickBase);

        clock.Ms(10);
        Assert.False(tv.Tick());
        Assert.Equal(2, pacing.PollCount);
        Assert.Equal(6, pacing.FrameDelta);
        Assert.Equal(6, pacing.FrameTickBase);
        Assert.Equal(6, pacing.FrameTime);

        // The 0x12C/0x12D boundary through the host tick (leaf_queue_r8_harness.c:1008-1011): one
        // tick advancing the clock by 301 retail ticks (to 307 since the epoch) stores the capped
        // delta 300 while the base takes the full 307.
        clock.Ms(1003.334);
        Assert.False(tv.Tick());
        Assert.Equal(3, pacing.PollCount);
        Assert.Equal(300, pacing.FrameDelta);
        Assert.Equal(307, pacing.FrameTickBase);
        Assert.Equal(307, pacing.FrameTime);
    }
}
