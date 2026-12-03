using FutureCop.Game;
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
        ring.StopPortraitStreamAndVoice = () =>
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
        Assert.Equal(path == EventPath.LatchEvent ? (byte)1 : (byte)0xA5, ring.Latch); // only the latch path writes the latch
        Assert.Equal(flags, ring.Flags);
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
}
