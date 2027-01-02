using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 150: the guarded portrait stop <c>gStopPortraitStreamAndVoice</c> (<c>func_80029DD8</c>,
/// <c>gStopPortraitStreamAndVoice.c:35-46</c>) reached through the production script event ring.
/// <c>gQueueScriptEvent</c> (<c>gQueueScriptEvent.c:66-69</c>) latches on the <c>0x40</c> (loading)
/// branch and runs the stop on the other non-empty branch; the stop latches <c>D_8009F69C</c>,
/// releases the tracked voice, clears deadline and latch, then rewrites the flags; the consumer
/// clears the guard when it starts the next request (<c>gServiceStreamRequestQueue.c:121</c>).
/// Vectors follow <c>tests/host/leaf_vsound_r5_harness.c:269-316</c> (<c>@leaf 80029DD8</c>). The
/// ring globals are seeded the way that harness seeds them; every state change under test is made
/// by the ring's producer or by the scene's <c>func_80027D9C</c> port on the frame path, never by the
/// test or by the voice hook.
/// </summary>
public sealed class PortraitPreemptionTests
{
    private const int Deadline = 0x1234;

    private static string State(ScriptEventRing ring) =>
        $"{ring.RegisterGuard}:{ring.Flags:X2}:{ring.Latch}:{ring.StreamDeadline}:{ring.Count}:{ring.Head}";

    /// <summary>Ring seeded like <c>leaf_vsound_r5_harness.c:273-276</c>, plus one pending entry so
    /// op 13 cannot take the direct append (<c>gQueueScriptEvent.c:63</c>).</summary>
    private static ScriptEventRing SeededRing(byte guard, byte flags, byte latch) => new(() => 4u, () => 1)
    {
        RegisterGuard = guard,
        Flags = flags,
        Latch = latch,
        StreamDeadline = Deadline,
        Count = 1,
        Head = 1,
    };

    /// <summary>
    /// Guard-0 branch through the VM producer (op 13 = <c>gQueueScriptEvent</c>): guard latched
    /// before the release, release sees the old flags/latch/deadline and the unwritten ring, then
    /// deadline and latch clear before the flag rewrite. The release is <c>func_80023E84</c>, whose
    /// last statement is <c>gMarkPortraitVoiceStopped</c> (<c>gStopTrackedSoundVoice.c:68</c>), so the
    /// rewrite of <c>gStopPortraitStreamAndVoice.c:45</c> reads <c>0x35 &amp; 0xEF = 0x25</c> and yields
    /// <c>(0x25 &amp; 0xDF) | 0x08 = 0x0D</c>. The ring stays unwritten until the entry is inserted.
    /// </summary>
    [Fact]
    public void Op13_NonLoadingPreemption_RunsGuardedStopInOriginalOrder()
    {
        var ring = SeededRing(0, 0x35, 0x7f);
        var state = new RpnsVmState { EventRing = ring };
        var seenAtRelease = new List<string>();
        ring.ReleaseTrackedVoice = () => seenAtRelease.Add(State(ring));
        // push 0x21, op 13, end
        RpnsScriptVm.Execute(new byte[] { 0xA1, 0x0D, 0x00 }, state);

        Assert.Equal(new[] { "1:35:127:4660:1:1" }, seenAtRelease);
        Assert.Equal("1:0D:0:0:2:0", State(ring)); // guard, (0x25 & 0xDF) | 0x08, latch, deadline, count, head
        Assert.Equal((short)0x21, ring.GetValue(0)); // the entry is inserted after the stop (head - 1 = 0)
        Assert.Equal((byte)0, ring.GetState(0));
    }

    /// <summary>
    /// Set-guard branch: the body is skipped entirely, but <c>gQueueScriptEvent</c> still inserts the
    /// entry. Reached twice: with the guard the first stop left (a second preemption before the
    /// consumer re-arms) and with the harness's guard value 2.
    /// </summary>
    [Fact]
    public void Op13_SetGuard_SkipsStopBody_ButStillInserts()
    {
        var ring = SeededRing(0, 0x35, 0x7f);
        var state = new RpnsVmState { EventRing = ring };
        int releases = 0;
        ring.ReleaseTrackedVoice = () => releases++;

        RpnsScriptVm.Execute(new byte[] { 0xA1, 0x0D, 0x00 }, state); // stop runs: guard 0 -> 1
        string afterStop = State(ring);
        RpnsScriptVm.Execute(new byte[] { 0xA2, 0x0D, 0x00 }, state); // guard 1: body skipped

        Assert.Equal(1, releases);
        Assert.Equal("1:0D:0:0:3:7", State(ring)); // same stop state, count 3, head 1 - 1 - 1 = 7
        Assert.Equal((short)0x22, ring.GetValue(7));

        var harness = SeededRing(2, 0xAA, 6); // leaf_vsound_r5_harness.c:296-300
        harness.StreamDeadline = 5;
        harness.ReleaseTrackedVoice = () => releases++;
        var harnessState = new RpnsVmState { EventRing = harness };

        RpnsScriptVm.Execute(new byte[] { 0xA3, 0x0D, 0x00 }, harnessState);

        Assert.Equal(1, releases);
        Assert.Equal("2:AA:6:5:2:0", State(harness));
        Assert.Equal((short)0x23, harness.GetValue(0));
        Assert.Equal(afterStop, "1:0D:0:0:2:0");
    }

    /// <summary>
    /// Flag rewrite through op 13 for gate bits without <c>0x40</c> (<c>0x20 &rarr; 0x08</c> of
    /// <c>leaf_vsound_r5_harness.c:283,315-316</c>). The harness stubs <c>func_80023E84</c>, so its
    /// <c>0x35 &rarr; 0x1D</c> and <c>0x10 &rarr; 0x18</c> keep bit <c>0x10</c>; the port runs that call's
    /// <c>gMarkPortraitVoiceStopped</c> tail (<c>gStopTrackedSoundVoice.c:68</c>), so the bit clears and
    /// the rewrite reads <c>flags &amp; 0xEF</c>. <c>0xFF</c> carries the <c>0x40</c> bit, so the
    /// producer latches instead; the harness reaches it by calling the function itself.
    /// </summary>
    [Theory]
    [InlineData((byte)0x20, (byte)0x08)]
    [InlineData((byte)0x35, (byte)0x0D)]
    [InlineData((byte)0x10, (byte)0x08)]
    public void Op13_FlagRewrite_MatchesLeafVsoundR5(byte flags, byte expected)
    {
        var ring = SeededRing(0, flags, 0x7f);
        var state = new RpnsVmState { EventRing = ring };

        RpnsScriptVm.Execute(new byte[] { 0xA1, 0x0D, 0x00 }, state);

        Assert.Equal(expected, ring.Flags);
        Assert.Equal(0, ring.StreamDeadline);
        Assert.Equal((byte)0, ring.Latch);
        Assert.Equal((byte)1, ring.RegisterGuard);
    }

    /// <summary><c>leaf_vsound_r5_harness.c:308-311</c>: bit <c>0x20</c> clears and <c>0x08</c> sets even
    /// when both are already present. The <c>gMarkPortraitVoiceStopped</c> tail of the release also
    /// clears <c>0x10</c> (<c>gMarkPortraitVoiceStopped.c:35</c>), which the harness stub leaves set.</summary>
    [Fact]
    public void StopPortraitStreamAndVoice_BitfieldFF_MapsToCF()
    {
        var ring = SeededRing(0, 0xFF, 0);

        ring.StopPortraitStreamAndVoice();

        Assert.Equal((byte)0xCF, ring.Flags);
        Assert.Equal((byte)1, ring.RegisterGuard);
        Assert.Equal(0, ring.StreamDeadline);
    }

    /// <summary>
    /// Loading branch (<c>gQueueScriptEvent.c:66-67</c>): the <c>0x40</c> bit latches without
    /// requesting a stop; guard, deadline and flags stay as they were.
    /// </summary>
    [Theory]
    [InlineData((byte)0x40)]
    [InlineData((byte)0x70)]
    public void Op13_LoadingBranch_LatchesWithoutRequestingStop(byte flags)
    {
        var ring = SeededRing(0, flags, 0);
        var state = new RpnsVmState { EventRing = ring };
        int releases = 0;
        ring.ReleaseTrackedVoice = () => releases++;

        RpnsScriptVm.Execute(new byte[] { 0xA1, 0x0D, 0x00 }, state);

        Assert.Equal(0, releases);
        Assert.Equal($"0:{flags:X2}:1:{Deadline}:2:0", State(ring));
    }

    /// <summary>
    /// The production path: RPNS opcodes on the scene's VM state, the scene's ring gates and its
    /// frame close (<c>gServiceStreamRequestQueue</c>). A non-loading preemption before the first
    /// frame runs the guarded stop; a second one is suppressed by the guard; the frame close starts
    /// the head entry and re-arms the stop (<c>:121</c>) after the stream start (<c>:120</c>); an
    /// op 13 during the load only latches; once the ring has drained, the next preemption releases
    /// the voice again.
    /// </summary>
    [ConftFact]
    public void LevelScene_PreemptionReleasesOnce_PerStreamStart()
    {
        string? path = LevelSceneRetirementTests.FindMission();
        Assert.True(path != null, "retail mission PA/CONFT.MIS is absent (FC_REQUIRE_RETAIL=1)");
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var pads = scene.PurchasePads ?? throw new InvalidOperationException("CONFT has no purchase pool");
        var ring = pads.VmState.EventRing;
        var seen = new List<short>();
        var guardAtStart = new List<byte>();
        scene.OnScriptEvent = v =>
        {
            seen.Add(v);
            guardAtStart.Add(ring.RegisterGuard);
        };
        int releases = 0;
        var stateAtRelease = new List<string>();
        ring.ReleaseTrackedVoice = () =>
        {
            releases++;
            stateAtRelease.Add(State(ring));
        };
        void Op13(int id) => RpnsScriptVm.Execute(new byte[] { (byte)(0x80 | id), 0x0D, 0x00 }, pads.VmState);
        void Op12(int id) => RpnsScriptVm.Execute(new byte[] { (byte)(0x80 | id), 0x0C, 0x00 }, pads.VmState);

        // Op 12 appends 0x11 on the empty ring (count 1, no flags). Op 13 then meets a non-empty
        // ring without the 0x40 bit: the non-loading preemption.
        Op12(0x11);
        Assert.Equal("0:00:0:0:1:0", State(ring));
        Op13(0x22);
        // Guard latched first; ring, flags, latch and deadline as before.
        Assert.Equal(new[] { "1:00:0:0:1:0" }, stateAtRelease);
        Assert.Equal("1:08:0:0:2:7", State(ring));
        Assert.Empty(seen);

        // A second preemption before the stream start is suppressed by the guard; the entry is still
        // inserted at head - 1.
        Op13(0x33);
        Assert.Equal(1, releases);
        Assert.Equal("1:08:0:0:3:6", State(ring));

        // Frame close: the head entry (0x33) starts its stream; func_80029520 (OnScriptEvent) runs
        // before the guard is cleared, so the start still sees the guard set.
        scene.AdvanceSoloFrame(1, 0, 0, default);
        Assert.Equal(new short[] { 0x33 }, seen);
        Assert.Equal(new byte[] { 1 }, guardAtStart);
        Assert.Equal(1 + 0xBB8, ring.StreamDeadline);
        Assert.Equal("0:40:0:" + (1 + 0xBB8) + ":2:7", State(ring)); // re-armed

        // Op 13 while the stream loads: latch only, no stop request.
        Op13(0x44);
        Assert.Equal(1, releases);
        Assert.Equal("0:40:1:" + (1 + 0xBB8) + ":3:6", State(ring));

        // Let the retail streams run out (0xBB8 ticks each) until the ring is empty and idle. Each
        // frame close takes at most one entry, and CONFT's own scripts may append behind ours. Every
        // one of these streams is chunkless, so each ends through the deadline expiry of
        // gUpdatePortraitStream.c:44-46 and its guarded stop releases the voice once.
        int frames;
        for (frames = 0; frames < 60000 && (ring.Count != 0 || ring.Flags != 0); frames++)
            scene.AdvanceSoloFrame(1, 0, 0, default);
        Assert.True(frames < 60000, $"ring did not drain: {State(ring)} after {seen.Count} streams");
        Assert.True(seen.Count >= 3, $"the drain started only {seen.Count} streams");
        // The pre-loop preemption released once, and every stream started after it ended through the
        // expiry stop, which the start of the following stream cleared again (:121).
        Assert.Equal(seen.Count + 1, releases);
        // The first start ran while the stop's guard was latched and cleared it at :121; each later
        // start follows the expiry stop of the stream before it, which latched the guard again.
        Assert.All(guardAtStart, g => Assert.Equal((byte)1, g));

        // The drain ends with the guard of the last expiry stop latched, so a preemption right after
        // it is a no-op (gStopPortraitStreamAndVoice.c:39) until a stream start re-arms the stop
        // (:121). The consumer has moved the head, so the drained head is the base of head - 1.
        int head = ring.Head;
        int drained = releases;
        Op12(0x55);
        Op13(0x66);
        Assert.Equal(drained, releases);
        // The expiry zeroed the whole bit field (:48), so the suppressed stop leaves 0x00.
        Assert.Equal($"1:00:0:0:2:{(head + 7) & 7}", State(ring));

        // The frame close starts the head entry (0x66) and clears the guard again.
        scene.AdvanceSoloFrame(1, 0, 0, default);
        Assert.Equal((byte)0, ring.RegisterGuard);
        Assert.Equal((byte)0x40, ring.Flags);

        // Its chunkless stream then runs out its deadline like every stream before it: the expiry
        // stop releases the voice once and sees the loading flags with the deadline already cleared.
        int released = 0;
        for (; released < 60000 && releases == drained; released++)
            scene.AdvanceSoloFrame(1, 0, 0, default);
        Assert.Equal(drained + 1, releases);
        Assert.Equal(0xBB8 + 1, released); // the same hold as the streams above
        Assert.StartsWith("1:40:0:0:", stateAtRelease[^1]); // guard, load bit, latch, deadline
    }
}
