using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class RpnsEventStackPreservationTests
{
    // The same scripts run through unchanged func_80069D68 in check_event_stack_preservation()
    // (tests/host/rpns-purchase/harness.c). Ops 12/13 consume one stack word each and push
    // neither result (80069D68.c:314-319), so the sentinel below them survives to the return
    // at 80069D68.c:414-415; pushing the event id instead would hand it to the next expression.

    private static RpnsVmState LiveRingState(List<string> trace)
    {
        var state = new RpnsVmState { EventRing = new ScriptEventRing(() => 4u, () => 1) };
        state.OnAppendEvent = id => trace.Add($"append:{id}");
        state.OnQueueEvent = id => trace.Add($"queue:{id}");
        return state;
    }

    [Fact]
    public void AppendThenQueueFireOnceEachAndReturnTheSentinel()
    {
        var trace = new List<string>();
        var state = LiveRingState(trace);
        var ring = state.EventRing;

        // 97 91 0C A2 0D 00: push 23, push 0x11, op 12, push 0x22, op 13, end.
        int result = RpnsScriptVm.Execute(Convert.FromHexString("97910CA20D00"), state);

        Assert.Equal(23, result);
        Assert.Equal(new[] { "append:17", "queue:34" }, trace);
        // The two-slot ring assertions stay intact: op 12 appends 0x11 at slot 0
        // (gAppendScriptEvent.c:56-59), op 13 then inserts 0x22 at head - 1 = 7
        // (gQueueScriptEvent.c:65,70-79).
        Assert.Equal(2, ring.Count);
        Assert.Equal(7, ring.Head);
        Assert.Equal((short)0x11, ring.GetValue(0));
        Assert.Equal((short)0x22, ring.GetValue(7));
        Assert.All(Enumerable.Range(0, ScriptEventRing.Capacity),
            i => Assert.Equal((byte)0, ring.GetState(i)));
    }

    // Each instruction alone above a distinct sentinel on a fresh ring: the lone event id must
    // not replace the sentinel as the return value.
    [Theory]
    [InlineData("B1910C00", 0x31, "append:17")]
    [InlineData("B2A20D00", 0x32, "queue:34")]
    public void LoneEventInstructionKeepsItsSentinel(string code, int sentinel, string expectedTrace)
    {
        var trace = new List<string>();
        var state = LiveRingState(trace);

        Assert.Equal(sentinel, RpnsScriptVm.Execute(Convert.FromHexString(code), state));
        Assert.Equal(new[] { expectedTrace }, trace);
    }
}
