using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Conditional return of the retail RPNS VM (<see cref="RpnsScriptVm.Execute"/>): op 46 returns the
/// upper operand <c>a</c> when the lower operand <c>b</c> is zero and otherwise consumes both
/// (<c>gInterpretEntityScript.c:184-189,367-371</c>). <c>gTickScriptTimers</c>
/// (<c>gTickScriptTimers.c:55-56</c>) gates the action on that result, so a port that tested
/// <c>a</c> instead of <c>b</c> would let the rest of a trigger run when the VM should have
/// returned immediately.
/// </summary>
/// <remarks>
/// The same hex rows are replayed through the unchanged C by
/// <c>tests/host/rpns-purchase/run.sh</c> from <c>tests/golden/rpns-extra-283.vectors</c>. The
/// constants are synthetic: nothing here claims that they occur on disc.
/// </remarks>
public sealed class RpnsConditionalReturnTests
{
    // Default arguments throughout: arg1 = 0, arg2 = -1 (no initial push), entity null. `80` pushes
    // the 7-bit literal 0 and `81`/`87` push 1 and 7, so the two words before `2e` are b (pushed
    // first, the branch condition) and a (pushed second, the proposed return).
    [Theory]
    [InlineData("80872e8900", 7)]
    [InlineData("80802e8900", 0)]
    public void Op46ReturnsUpperOperandWhenLowerOperandIsZero(string hex, int expected)
    {
        var state = new RpnsVmState();

        int result = RpnsScriptVm.Execute(Convert.FromHexString(hex), state);

        Assert.Equal(expected, result);
    }

    // b != 0 keeps the script running: op 46 consumes both operands without returning, so the
    // trailing `89 00` (push 9, end) is the word that reaches the caller instead of a = 7. The
    // second row makes a = 0, which pins the branch on b rather than on the returned word.
    [Theory]
    [InlineData("81872e8900", 9)]
    [InlineData("81802e8900", 9)]
    public void Op46ConsumesBothOperandsWhenLowerOperandIsNotZero(string hex, int expected)
    {
        var state = new RpnsVmState();

        int result = RpnsScriptVm.Execute(Convert.FromHexString(hex), state);

        Assert.Equal(expected, result);
    }

    // Synthetic Cfun timers built with the shared mission fixture: T0's trigger is the zero-return
    // variant of the pair above with the trailing nine kept, T1's trigger is the nine-return probe,
    // and both actions run the same `80 18 00` (ScriptVars[0]++), so ScriptVars[0] counts the
    // actions that actually ran. Periods scale as raw * 5 (80049420.c:85-92): -20 -> 100 and
    // -40 -> 200, which lets each timer be advanced on its own.
    [Fact]
    public void CfunTimerSuppressesZeroReturnTriggerAndFiresNineReturnTriggerOnce()
    {
        byte[] mission = PurchasePathTests.BuildSyntheticCfunMission(
            new[] { (count: -1, period: -20, rawRem: 0, trig: 0, act: 10),
                    (count: -1, period: -40, rawRem: 0, trig: 5, act: 10) },
            new byte[] { 0x80, 0x80, 0x2E, 0x89, 0x00,
                         0x81, 0x87, 0x2E, 0x89, 0x00,
                         0x80, 0x18, 0x00 });

        var sys = PurchasePadSystem.LoadFromMission(mission)!;
        Assert.Equal(2, sys.Timers.Count);
        Assert.Equal(100, sys.Timers[0].Period);
        Assert.Equal(200, sys.Timers[1].Period);

        // T0: 100 ticks reach Remaining == 0, which is still non-negative and does not fire
        // (gTickScriptTimers.c:51).
        for (int i = 0; i < 100; i++)
            Assert.Equal(0, sys.TickTimers(1));
        Assert.Equal(0, sys.Timers[0].Remaining);
        Assert.Equal(100, sys.Timers[1].Remaining);
        // The 101st tick takes T0 to -1: the trigger returns 0, so the action is suppressed and
        // the trailing nine of the trigger script is never reached.
        Assert.Equal(0, sys.TickTimers(1));
        Assert.Equal(99, sys.Timers[0].Remaining);
        Assert.Equal(0, sys.VmState.ScriptVars[0]);

        // T1 reaches Remaining == 0 after 99 more ticks, with T0 back at 0 alongside it.
        for (int i = 0; i < 99; i++)
            Assert.Equal(0, sys.TickTimers(1));
        Assert.Equal(0, sys.Timers[1].Remaining);
        // The next tick takes both to -1: T0 is suppressed again, while T1's trigger returns 9 and
        // runs the action exactly once.
        Assert.Equal(1, sys.TickTimers(1));
        Assert.Equal(1, sys.VmState.ScriptVars[0]);
        Assert.Equal(99, sys.Timers[0].Remaining);
        Assert.Equal(199, sys.Timers[1].Remaining);
    }
}
