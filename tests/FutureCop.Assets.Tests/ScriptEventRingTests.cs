using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 126: the retail eight-slot script event ring <c>D_800A0BC0</c> and its two producers,
/// <c>gAppendScriptEvent</c> (<c>func_800298EC</c>) and <c>gQueueScriptEvent</c>
/// (<c>func_80029974</c>), both reached from the RPNS VM through opcodes 12 and 13. The case
/// tables transfer one to one from the PS1 reference harnesses:
/// <c>tests/host/leaf_ui_r4_harness.c:317</c> (<c>@leaf 80029974</c>) and
/// <c>tests/host/leaf_century_d_harness.c:320</c> (<c>@leaf 800298EC</c>). The screen state word
/// <c>D_8009FA00</c> and the voice volume probe <c>func_800452C8</c> are injected as delegates.
/// </summary>
public sealed class ScriptEventRingTests
{
    /// <summary>Event word pushed by the C harness (<c>leaf_ui_r4_harness.c:381</c>).</summary>
    private const int Event = unchecked((int)0x1234BEEF);

    /// <summary>The ring keeps the low halfword of <see cref="Event"/> (s16 slot value).</summary>
    private const short EventLowHalf = unchecked((short)0xBEEF);

    public enum EventPath { ScreenGuard, SilentVoice, DirectEvent, LatchEvent, StopEvent }

    /// <summary>
    /// <c>leaf_ui_r4_harness.c:453-462</c>: screen, volume, flags, count, head, path,
    /// expected count, slot (-1 = no ring write).
    /// </summary>
    public static IEnumerable<object[]> QueueCases()
    {
        // Lines 62-63: unsigned screen boundary, nonzero voice, count <= 0
        // and only mask bits 0x70 control the immediate path.
        yield return new object[] { 5u, 7, (byte)0x40, 1, 0, EventPath.ScreenGuard, 1, -1 };
        yield return new object[] { 0xFFFFFFFFu, 7, (byte)0, 0, 2, EventPath.ScreenGuard, 0, -1 };
        yield return new object[] { 4u, 0, (byte)0x40, 1, 0, EventPath.SilentVoice, 1, -1 };
        yield return new object[] { 4u, -2, (byte)0x8F, 0, 2, EventPath.DirectEvent, 0, -1 };
        yield return new object[] { 1u, 7, (byte)0, -1, 0, EventPath.DirectEvent, -1, -1 };
        // Lines 66-83: latch beats stop; head 0 wraps; 7 grows to 8,
        // while a full ring still overwrites the target slot.
        yield return new object[] { 4u, 7, (byte)0x70, 0, 0, EventPath.LatchEvent, 1, 7 };
        yield return new object[] { 1u, 7, (byte)0x10, 0, 1, EventPath.StopEvent, 1, 0 };
        yield return new object[] { 1u, 7, (byte)0x20, 0, 2, EventPath.StopEvent, 1, 1 };
        yield return new object[] { 1u, 7, (byte)0, 7, 4, EventPath.StopEvent, 8, 3 };
        yield return new object[] { 1u, 7, (byte)0, 8, 0, EventPath.StopEvent, 8, 7 };
    }

    private static string Snapshot(ScriptEventRing ring) =>
        $"{ring.Count}:{ring.Head}:{ring.Latch}:"
        + string.Join(',', Enumerable.Range(0, ScriptEventRing.Capacity).Select(ring.GetValue))
        + ":"
        + string.Join(',', Enumerable.Range(0, ScriptEventRing.Capacity).Select(ring.GetState));

    [Theory]
    [MemberData(nameof(QueueCases))]
    public void Queue_FollowsLeafUiR4CaseTable(
        uint screen, int volume, byte flags, int count, int head, EventPath path, int expectedCount, int slot)
    {
        int volumeCalls = 0, stopCalls = 0;
        string? ringAtStop = null;
        var ring = new ScriptEventRing(() => screen, () =>
        {
            volumeCalls++;
            return volume;
        })
        {
            Flags = flags,
            Latch = 0xA5,
            Count = count,
            Head = head,
        };
        for (int i = 0; i < ScriptEventRing.Capacity; i++)
            ring.SeedSlot(i, (short)(0x1100 + i), 0x69);
        // The C harness stubs func_80029DD8; here the ring runs the real guarded transition and the
        // hook is only its inner voice release (func_80023E84), observed before any ring write.
        ring.ReleaseTrackedVoice = () =>
        {
            stopCalls++;
            ringAtStop = Snapshot(ring);
        };
        string before = Snapshot(ring);

        ring.Queue(Event);

        // Lines 62-69: screen guard short-circuits the probe; zero volume does nothing. The
        // direct path re-enters gAppendScriptEvent, which probes the volume a second time.
        // Only the non-latch enqueue path calls stop, before any writes to the ring.
        int expectedVolumeCalls = path switch
        {
            EventPath.ScreenGuard => 0,
            EventPath.DirectEvent => 2,
            _ => 1,
        };
        Assert.Equal(expectedVolumeCalls, volumeCalls);
        Assert.Equal(path == EventPath.StopEvent ? 1 : 0, stopCalls);
        if (path == EventPath.StopEvent)
            Assert.Equal(before, ringAtStop); // stop precedes ring writes and sees the original latch

        var expectedValues = Enumerable.Range(0, ScriptEventRing.Capacity).Select(i => (short)(0x1100 + i)).ToArray();
        var expectedStates = Enumerable.Repeat((byte)0x69, ScriptEventRing.Capacity).ToArray();
        int expectedHead = head, expectedCountAfter = count;
        if (path == EventPath.DirectEvent)
        {
            // The real gAppendScriptEvent appends at (head + count) & 7 and leaves the head alone.
            int appendSlot = (head + count) & 7;
            expectedValues[appendSlot] = EventLowHalf; // immediate event keeps the low halfword
            expectedStates[appendSlot] = 0;
            expectedCountAfter = count + 1;
        }
        else if (slot >= 0)
        {
            // Lines 67,72-83: the target slot gets the low 16 bits and a cleared use byte.
            expectedValues[slot] = EventLowHalf;
            expectedStates[slot] = 0;
            expectedHead = slot;
            expectedCountAfter = expectedCount;
            Assert.Equal(slot, ring.Head); // head moves back and wraps
            Assert.Equal(expectedCount, ring.Count); // count saturates at eight
            Assert.Equal(EventLowHalf, ring.GetValue(slot));
            Assert.Equal((byte)0, ring.GetState(slot));
        }

        Assert.Equal(expectedCountAfter, ring.Count);
        Assert.Equal(expectedHead, ring.Head);
        Assert.Equal(expectedValues, Enumerable.Range(0, ScriptEventRing.Capacity).Select(ring.GetValue).ToArray());
        Assert.Equal(expectedStates, Enumerable.Range(0, ScriptEventRing.Capacity).Select(ring.GetState).ToArray());
        // Only the latch path writes the latch in the C table, which stubs func_80029DD8. The real
        // stop (leaf_vsound_r5_harness.c:282-284) clears it and rewrites the flags (0xDF mask, 0x08 set);
        // its release call also runs the gMarkPortraitVoiceStopped tail (gStopTrackedSoundVoice.c:68)
        // that clears bit 0x10, which that harness stubs away.
        Assert.Equal(path switch
        {
            EventPath.LatchEvent => (byte)1,
            EventPath.StopEvent => (byte)0,
            _ => (byte)0xA5,
        }, ring.Latch);
        Assert.Equal(path == EventPath.StopEvent ? (byte)((flags & 0xCF) | 0x8) : flags, ring.Flags);
        Assert.Equal(path == EventPath.StopEvent ? (byte)1 : (byte)0, ring.RegisterGuard);
    }

    /// <summary><c>leaf_century_d_harness.c:320-340</c> (<c>@leaf 800298EC</c>).</summary>
    [Fact]
    public void Append_FollowsLeafCenturyDCases()
    {
        uint screen = 0;
        int volume = 1;
        var ring = new ScriptEventRing(() => screen, () => volume);

        ring.Append(0x1234);
        Assert.Equal(1, ring.Count); // length grows by one
        Assert.Equal((short)0x1234, ring.GetValue(0)); // value stored at slot (base+0)&7
        Assert.Equal((byte)0, ring.GetState(0)); // fresh slot marked unprocessed

        ring.Head = 2;
        ring.Append(0x4321);
        Assert.Equal(2, ring.Count); // second append grows length again
        Assert.Equal((short)0x4321, ring.GetValue(3)); // slot chosen as (baseIndex+length)&7

        // A processed slot (state != 0) is cleared by the append that reuses it.
        ring.SeedSlot(4, (short)0x5555, (byte)0x69);
        ring.Append(0x2468);
        Assert.Equal(3, ring.Count);
        Assert.Equal((short)0x2468, ring.GetValue(4));
        Assert.Equal((byte)0, ring.GetState(4));

        // Guards: screen >= 5 blocks, voice 0 blocks.
        screen = 5;
        ring.Append(0x9999);
        Assert.Equal(3, ring.Count); // screen state 5 or higher blocks the append
        screen = 0;
        volume = 0;
        ring.Append(0x9999);
        Assert.Equal(3, ring.Count); // zero voice volume blocks the append

        // Full ring drops silently.
        volume = 1;
        ring.Count = 8;
        ring.Append(0x7777);
        Assert.Equal(8, ring.Count); // full ring drops the value without overflow
        Assert.All(Enumerable.Range(0, ScriptEventRing.Capacity), i => Assert.NotEqual((short)0x7777, ring.GetValue(i)));
    }

    [Fact]
    public void RpnsScriptVm_Op12_AppendsEventToRing()
    {
        // Push 0x34 (0x80 | 0x34), op 12 (0x0C), end: the VM must reach gAppendScriptEvent.
        var ring = new ScriptEventRing(() => 4u, () => 1);
        var state = new RpnsVmState { EventRing = ring };

        RpnsScriptVm.Execute(new byte[] { 0xB4, 0x0C, 0x00 }, state);

        Assert.Equal(1, ring.Count);
        Assert.Equal(0, ring.Head);
        Assert.Equal((short)0x34, ring.GetValue(0));
        Assert.Equal((byte)0, ring.GetState(0));
    }

    [Fact]
    public void RpnsScriptVm_Op13_QueuesEventThroughLatchPath()
    {
        // Push 0x21 (0x80 | 0x21), op 13 (0x0D), end: a non-empty ring with the 0x40 flag takes
        // the latch path and inserts at head - 1 instead of appending.
        var ring = new ScriptEventRing(() => 4u, () => 1) { Flags = 0x40, Count = 1, Head = 1 };
        ring.SeedSlot(0, (short)0x0001, (byte)0x69);
        var state = new RpnsVmState { EventRing = ring };

        RpnsScriptVm.Execute(new byte[] { 0xA1, 0x0D, 0x00 }, state);

        Assert.Equal((byte)1, ring.Latch);
        Assert.Equal(2, ring.Count);
        Assert.Equal(0, ring.Head);
        Assert.Equal((short)0x21, ring.GetValue(0));
        Assert.Equal((byte)0, ring.GetState(0));
    }

    /// <summary>
    /// Retail sequence for a script pushing 0x11 through op 12 then 0x22 through op 13 on an empty
    /// ring with no pad flags: op 12 appends at slot 0 (gAppendScriptEvent.c:56-59). Op 13 then
    /// sees one pending entry, so the direct path (<c>count &lt;= 0</c>) is closed and it inserts at
    /// <c>head - 1 = 7</c>, moving the head there (gQueueScriptEvent.c:65,70-79).
    /// </summary>
    [Fact]
    public void RpnsScriptVm_Op12AndOp13_MatchRetailSequence()
    {
        var ring = new ScriptEventRing(() => 4u, () => 1);
        var state = new RpnsVmState { EventRing = ring };

        // push 0x11, op 12, push 0x22, op 13, end
        RpnsScriptVm.Execute(new byte[] { 0x91, 0x0C, 0xA2, 0x0D, 0x00 }, state);

        Assert.Equal(2, ring.Count);
        Assert.Equal(7, ring.Head);
        Assert.Equal(new short[] { 0x11, 0, 0, 0, 0, 0, 0, 0x22 },
            Enumerable.Range(0, ScriptEventRing.Capacity).Select(ring.GetValue).ToArray());
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0 },
            Enumerable.Range(0, ScriptEventRing.Capacity).Select(ring.GetState).ToArray());
    }

    /// <summary>
    /// Saturation at eight (gAppendScriptEvent.c:55): the ninth append is dropped and the ring
    /// keeps its first eight values in order. The consumer then drains head-first and wraps the
    /// head index (gServiceStreamRequestQueue.c:122-123).
    /// </summary>
    [Fact]
    public void Append_SaturatesAtEight_AndDrainWrapsTheHead()
    {
        var ring = new ScriptEventRing(() => 4u, () => 1) { Head = 6 };
        var state = new RpnsVmState { EventRing = ring };

        for (int i = 0; i < 9; i++)
        {
            int id = 0x30 + i;
            RpnsScriptVm.Execute(new byte[] { (byte)(0x80 | id), 0x0C, 0x00 }, state);
        }

        Assert.Equal(8, ring.Count);
        Assert.Equal(6, ring.Head);
        for (int i = 0; i < 8; i++)
            Assert.Equal((short)(0x30 + i), ring.GetValue((6 + i) & 7));
        Assert.All(Enumerable.Range(0, ScriptEventRing.Capacity), i => Assert.NotEqual((short)0x38, ring.GetValue(i)));

        var drained = new List<short?>();
        for (int i = 0; i < 9; i++)
            drained.Add(ring.TakeNext());
        Assert.Equal(
            new short?[] { 0x30, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, null },
            drained.ToArray());
        Assert.Equal(0, ring.Count);
        Assert.Equal(6, ring.Head); // eight advances wrap the head back to where it started
    }

    /// <summary>
    /// The scene consumer (<c>gServiceStreamRequestQueue</c>, <c>func_80029C34</c>) on the production VM
    /// state, observed on the ring itself. A frame close takes at most one entry and latches the stream
    /// busy bit (<c>gServiceStreamRequestQueue.c:121</c>); the next frame closes return behind the
    /// <c>Flags &amp; 0x70</c> gate (<c>:80-82</c>). A second event arriving meanwhile meets a busy,
    /// non-empty ring in <c>gQueueScriptEvent</c>, so it takes the head - 1 insert (<c>:72-78</c>) instead
    /// of the direct apply (<c>:63</c>). Once the stream deadline passes, <c>gUpdatePortraitStream</c>
    /// clears the bit (<c>gUpdatePortraitStream.c:44-50</c>) and that frame's consumer pass services the next entry.
    /// </summary>
    [ConftFact]
    public void LevelScene_ServicesOneScriptEventPerFrame_BehindTheBusyGate()
    {
        string? path = LevelSceneRetirementTests.FindMission();
        Assert.True(path != null, "retail mission PA/CONFT.MIS is absent (FC_REQUIRE_RETAIL=1)");
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var pads = scene.PurchasePads ?? throw new InvalidOperationException("CONFT has no purchase pool");
        var ring = pads.VmState.EventRing;
        var seen = new List<short>();
        scene.OnScriptEvent = seen.Add;

        // Op 12 appends 0x11 at slot 0 on the empty ring (the direct path, gQueueScriptEvent.c:63).
        RpnsScriptVm.Execute(new byte[] { 0x91, 0x0C, 0x00 }, pads.VmState);
        Assert.Equal(1, ring.Count);

        // Frame close: the head entry starts its stream and the ring latches busy.
        scene.AdvanceSoloFrame(1, 0, 0, default);
        Assert.Equal(new short[] { 0x11 }, seen);
        Assert.Equal(0, ring.Count);
        Assert.Equal(1, ring.Head); // (0 + 1) & 7
        Assert.Equal((byte)0x40, ring.Flags);
        Assert.NotEqual(0, ring.StreamDeadline);

        // Op 13 with 0x22 while that stream is busy: gQueueScriptEvent.c:65 takes the latch path and
        // inserts at head - 1 = 0 (count 1, head 0). The event is queued, not applied.
        RpnsScriptVm.Execute(new byte[] { 0xA2, 0x0D, 0x00 }, pads.VmState);
        Assert.Equal((byte)1, ring.Latch);
        Assert.Equal(1, ring.Count);
        Assert.Equal(0, ring.Head);
        Assert.Equal((short)0x22, ring.GetValue(0));
        Assert.Equal(new short[] { 0x11 }, seen);

        // Frame closes while the stream runs: the 0x70 gate returns before any entry is taken, for
        // the 0x40 bit and for the other gate bits alike.
        scene.AdvanceSoloFrame(1, 0, 0, default);
        scene.AdvanceSoloFrame(1, 0, 0, default);
        Assert.Equal(new short[] { 0x11 }, seen);
        Assert.Equal(1, ring.Count);
        Assert.Equal(0, ring.Head);
        // The delivery ran on the second of these closes: the VAGB arm of
        // gParseStreamedModuleChunks.c:159 sets flag bit 0x01 before the upload check, and without a
        // mixer the upload itself fails, so the load holds at 0x41 instead of 0x40.
        Assert.Equal((byte)0x41, ring.Flags);
        ring.Flags = 0x10;
        scene.AdvanceSoloFrame(1, 0, 0, default);
        Assert.Equal(1, ring.Count);
        Assert.Equal((byte)0x10, ring.Flags);
        ring.Flags = 0x40;

        // The deadline is set to the retail frame tick counter + 0xBB8 (gServiceStreamRequestQueue.c:122).
        // That counter is wall-clock time - gFrameCallback (func_8001EFF8) adds 5 per VSync
        // (gFrameCallback.c:60) - and the scene accumulates it from the dt of each AdvanceSoloFrame,
        // never from the frame count. The stream started on tick 1 with a deadline of tick 3001.
        // gUpdatePortraitStream ends the stream only once the counter is strictly past the deadline
        // (gUpdatePortraitStream.c:44), so the hold runs through tick 3001 and ends on tick 3002.
        int ticksDone = 4;
        Assert.Equal(1 + 0xBB8, ring.StreamDeadline);
        // The gate-bit experiment above rewrote Flags by hand (0x10, then back to 0x40), which wiped
        // the VAGB arm's 0x01 bit the delivery set; the once-per-start delivery guard keeps it cleared.
        for (; ticksDone < 0xBB8 + 1; ticksDone++)
        {
            scene.AdvanceSoloFrame(1, 0, 0, default);
            Assert.Equal(1, seen.Count); // gated: no entry is serviced while the stream runs
            Assert.Equal((byte)0x40, ring.Flags);
        }
        // CONFT's own scripts append to the ring during these frames (op 12, behind the head), so
        // only the queued entry's place is asserted, not the count.
        Assert.Equal((short)0x22, ring.GetValue(ring.Head));
        Assert.Equal(0, ring.Head);
        Assert.Equal(1 + 0xBB8, ring.StreamDeadline);
        Assert.Equal(0xBB8 + 1, ticksDone); // the clock stands on the deadline tick, not past it

        // Tick 3002: gUpdatePortraitStream clears the busy bit and the same frame close starts the
        // stream of the queued entry (head 0), which latches busy again.
        scene.AdvanceSoloFrame(1, 0, 0, default);
        Assert.Equal(new short[] { 0x11, 0x22 }, seen); // exactly one entry, even with others pending
        Assert.Equal(1, ring.Head); // (0 + 1) & 7
        Assert.Equal((byte)0x40, ring.Flags);
        Assert.Equal((byte)0, ring.Latch);
        Assert.Equal(0xBB8 + 2 + 0xBB8, ring.StreamDeadline); // a new stream, started on this tick
    }

    /// <summary>
    /// The stream deadline clock must be retail's wall-clock tick counter (gFrameTickCounter, fed by
    /// the VSync callback gFrameCallback.c:60), which the scene accumulates from the frame's dt. The
    /// hold is therefore a fixed number of ticks (0xBB8 = 3000), not a fixed number of frames: the
    /// same 3000-tick hold ends five times sooner in frames when each frame advances the clock by
    /// dt = 5 instead of dt = 1. A frame-count clock (5 per frame regardless of dt) would hold for
    /// the same 601 frames in both runs and fails this contrast.
    /// </summary>
    [ConftFact]
    public void LevelScene_StreamDeadlineFollowsAccumulatedTicks_NotFrameCount()
    {
        string? path = LevelSceneRetirementTests.FindMission();
        Assert.True(path != null, "retail mission PA/CONFT.MIS is absent (FC_REQUIRE_RETAIL=1)");
        const int slowDt = 1, fastDt = 5;
        var slow = new LevelScene(path);
        var fast = new LevelScene(path);
        slow.EnableObjectives();
        fast.EnableObjectives();
        var slowRing = slow.PurchasePads!.VmState.EventRing;
        var fastRing = fast.PurchasePads!.VmState.EventRing;
        var slowSeen = new List<short>();
        var fastSeen = new List<short>();
        slow.OnScriptEvent = slowSeen.Add;
        fast.OnScriptEvent = fastSeen.Add;
        int CountFramesToRelease(LevelScene scene, ScriptEventRing ring, List<short> seen, int dt)
        {
            // Queue one event on the empty ring; the next frame close starts its stream.
            RpnsScriptVm.Execute(new byte[] { 0x91, 0x0C, 0x00 }, scene.PurchasePads!.VmState);
            scene.AdvanceSoloFrame(dt, 0, 0, default);
            Assert.Equal(new short[] { 0x11 }, seen);
            Assert.Equal((byte)0x40, ring.Flags);
            int deadline = ring.StreamDeadline;
            int frames = 1;
            // Then queue a second event; it must wait at the head of the ring until the hold ends.
            RpnsScriptVm.Execute(new byte[] { 0xA2, 0x0D, 0x00 }, scene.PurchasePads!.VmState);
            Assert.Equal((short)0x22, ring.GetValue(ring.Head));
            for (; frames < 10000; frames++)
            {
                scene.AdvanceSoloFrame(dt, 0, 0, default);
                if (seen.Count == 2)
                    break;
                Assert.Equal((byte)0x41, ring.Flags); // gated: 0x40 load bit + VAGB arm 0x01 (:159)
                Assert.Equal((short)0x22, ring.GetValue(ring.Head)); // the queued entry stays at the head
            }
            return frames;
        }

        int slowFrames = CountFramesToRelease(slow, slowRing, slowSeen, slowDt);
        int fastFrames = CountFramesToRelease(fast, fastRing, fastSeen, fastDt);

        // gUpdatePortraitStream releases the gate once the counter is strictly past the deadline
        // (gUpdatePortraitStream.c:44), so the hold is 0xBB8 ticks plus one tick of strict compare:
        // 3001 frames at dt = 1 and 601 at dt = 5 (3000 / 5, then the frame that reaches 3005).
        Assert.Equal(0xBB8 + 1, slowFrames); // 3000 ticks of hold at one tick per frame
        Assert.Equal(0xBB8 / 5 + 1, fastFrames); // the same 3000 ticks at five ticks per frame
        Assert.Equal(new short[] { 0x11, 0x22 }, slowSeen);
        Assert.Equal(new short[] { 0x11, 0x22 }, fastSeen);
        Assert.Equal((byte)0x40, slowRing.Flags);
        Assert.Equal((byte)0x40, fastRing.Flags);
    }

    /// <summary>
    /// Todo 139: the two constant-delta runs above cannot tell an accumulated clock from a
    /// per-frame recomputation, because with one fixed dt per run <c>_scriptEventTick</c> and
    /// <c>_frameIndex * dt</c> are numerically identical. Varying dt <b>inside</b> one hold
    /// separates them: the clock must advance by the sum of the frame deltas (1 + 7 + 1 + 7 ...),
    /// so the 3001-tick hold ends after exactly 750 frames here. A clock recomputed from the frame
    /// index and the current dt (429 frames) or from a fixed 5 ticks per frame (601 frames) ends
    /// earlier and fails this case, while the constant-delta assertions above stay unchanged.
    /// </summary>
    [ConftFact]
    public void LevelScene_StreamDeadlineFollowsTheSumOfVaryingFrameDeltas()
    {
        string? path = LevelSceneRetirementTests.FindMission();
        Assert.True(path != null, "retail mission PA/CONFT.MIS is absent (FC_REQUIRE_RETAIL=1)");
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var ring = scene.PurchasePads!.VmState.EventRing;
        var seen = new List<short>();
        scene.OnScriptEvent = seen.Add;

        // Start the stream with a one-tick frame so the deadline is exactly 1 + 0xBB8.
        RpnsScriptVm.Execute(new byte[] { 0x91, 0x0C, 0x00 }, scene.PurchasePads!.VmState);
        scene.AdvanceSoloFrame(1, 0, 0, default);
        Assert.Equal(new short[] { 0x11 }, seen);
        int deadline = ring.StreamDeadline;
        Assert.Equal(1 + 0xBB8, deadline);
        // The second event waits at the head until the hold ends.
        RpnsScriptVm.Execute(new byte[] { 0xA2, 0x0D, 0x00 }, scene.PurchasePads!.VmState);
        Assert.Equal((short)0x22, ring.GetValue(ring.Head));

        // Alternate 1 and 7 ticks per frame: 8 ticks per pair, so 3000 remaining ticks are 375
        // pairs. The clock stands at 1 after the start frame and must pass 3001 to release.
        int ticks = 1, frames = 1;
        for (; frames < 10000; frames++)
        {
            int dt = (frames & 1) == 1 ? 1 : 7;
            scene.AdvanceSoloFrame(dt, 0, 0, default);
            ticks += dt;
            if (seen.Count == 2)
                break;
            Assert.Equal((byte)0x41, ring.Flags); // still gated: 0x40 load bit + VAGB arm 0x01 (:159)
            Assert.Equal((short)0x22, ring.GetValue(ring.Head));
        }

        Assert.Equal(new short[] { 0x11, 0x22 }, seen);
        // 375 pairs of (1 + 7) ticks carry the clock from 1 to 3001; the next frame adds 1 and
        // passes the deadline, so the release frame is number 751.
        Assert.Equal(751, frames);
        Assert.Equal(3002, ticks);
    }
}
