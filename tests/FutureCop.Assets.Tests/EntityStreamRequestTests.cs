using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 140: the entity-tagged ring producer <c>gQueueEntityStreamRequest</c> (<c>func_80029A60</c>,
/// <c>gQueueEntityStreamRequest.c:53-97</c>) reached from the RPNS VM through opcodes 14 (normal)
/// and 15 (priority). The ring cases transfer one to one from the PS1 reference harness block
/// <c>tests/host/leaf_entity_harness.c:883-945</c> (<c>@leaf 80029A60</c>, 42 checks). The screen
/// state word <c>D_8009FA00</c>, the voice release inside the real stream stop <c>func_80029DD8</c>,
/// and the entity state hook <c>func_80041DC4</c> are observed through delegates. No shipped mission script is known to use
/// opcodes 14/15, so these tests are harness parity, not a retail-script exercise of the path.
/// </summary>
public sealed class EntityStreamRequestTests
{
    /// <summary>Running-loop screen state (<c>reset_requests</c>, <c>leaf_entity_harness.c:874</c>).</summary>
    private const uint RunningScreen = 4;

    /// <summary>Loading screen state; both modes reject at 5 or above (<c>gQueueEntityStreamRequest.c:66</c>).</summary>
    private const uint LoadingScreen = 5;

    /// <summary>
    /// Mirrors <c>reset_requests</c> (<c>leaf_entity_harness.c:868-876</c>): every slot holds a
    /// stale value, state and entity pointer (the C fills the struct with <c>0x5a</c>), then the
    /// count, head and <c>D_8009F6B8</c> flags are seeded and the call log is empty.
    /// </summary>
    private sealed class Harness
    {
        public readonly List<string> Calls = new();
        public uint Screen = RunningScreen;
        public readonly ScriptEventRing Ring;

        public Harness(int count, int head, byte flags, int voiceVolume = 0)
        {
            Ring = new ScriptEventRing(() => Screen, () => voiceVolume);
            for (int i = 0; i < ScriptEventRing.Capacity; i++)
            {
                Ring.SeedSlot(i, (short)(0x1100 + i), 0x69, new object());
            }
            Ring.Count = count;
            Ring.Head = head;
            Ring.Flags = flags;
            Ring.ReleaseTrackedVoice = () => Calls.Add("stop");
            Ring.SetType34StreamState = (_, id) => Calls.Add($"mark:{id}");
        }
    }

    private sealed record SlotImage(short[] Values, byte[] States, object?[] Entities);

    private static SlotImage Image(ScriptEventRing ring) => new(
        Enumerable.Range(0, ScriptEventRing.Capacity).Select(ring.GetValue).ToArray(),
        Enumerable.Range(0, ScriptEventRing.Capacity).Select(ring.GetState).ToArray(),
        Enumerable.Range(0, ScriptEventRing.Capacity).Select(ring.GetEntity).ToArray());

    /// <summary>
    /// The written slot carries the request value, the entity tag in the state byte and the entity
    /// pointer; every other slot still holds its stale image (<c>lk_all ... 0x5a</c> checks).
    /// </summary>
    private static void AssertOnlySlotWritten(ScriptEventRing ring, SlotImage before, int slot, int id, object entity)
    {
        for (int i = 0; i < ScriptEventRing.Capacity; i++)
        {
            if (i == slot)
            {
                Assert.Equal((short)id, ring.GetValue(i)); // slot has requested ID
                Assert.Equal((byte)1, ring.GetState(i)); // slot marked as entity request (unk02 = 1)
                Assert.Same(entity, ring.GetEntity(i)); // slot has the requesting entity
            }
            else
            {
                Assert.Equal(before.Values[i], ring.GetValue(i));
                Assert.Equal(before.States[i], ring.GetState(i));
                Assert.Same(before.Entities[i], ring.GetEntity(i));
            }
        }
    }

    private static void AssertNothingWritten(ScriptEventRing ring, SlotImage before)
    {
        for (int i = 0; i < ScriptEventRing.Capacity; i++)
        {
            Assert.Equal(before.Values[i], ring.GetValue(i));
            Assert.Equal(before.States[i], ring.GetState(i));
            Assert.Same(before.Entities[i], ring.GetEntity(i));
        }
    }

    /// <summary><c>leaf_entity_harness.c:885-895</c>: an idle ring appends at (head + 0) &amp; 7 and marks the entity first.</summary>
    [Fact]
    public void NormalRequest_OnIdleRing_AppendsAfterMarkingEntity()
    {
        var h = new Harness(0, 7, 0);
        var entity = new object();
        var before = Image(h.Ring);

        Assert.Equal(1, h.Ring.QueueEntityStreamRequest(0x1234, entity, priority: false)); // idle normal request accepted
        Assert.Equal(new[] { "mark:4660" }, h.Calls); // the entity hook sees the request value
        Assert.Equal(7, h.Ring.Head); // first request becomes head
        Assert.Equal(1, h.Ring.Count); // one new request
        AssertOnlySlotWritten(h.Ring, before, 7, 0x1234, entity);
    }

    /// <summary><c>leaf_entity_harness.c:897-900</c>: a normal request cannot displace pending work.</summary>
    [Fact]
    public void NormalRequest_WithPendingRequest_IsRejectedWithoutHooks()
    {
        var h = new Harness(1, 0, 0);
        var before = Image(h.Ring);

        Assert.Equal(0, h.Ring.QueueEntityStreamRequest(66, new object(), priority: false));
        Assert.Empty(h.Calls); // rejection does not mark entity or preempt
        Assert.Equal(1, h.Ring.Count); // pending request still queued
        Assert.Equal(0, h.Ring.Head);
        AssertNothingWritten(h.Ring, before);
    }

    /// <summary><c>leaf_entity_harness.c:902-904</c>: a normal request cannot interrupt a live stream.</summary>
    [Fact]
    public void NormalRequest_WithBusyStream_IsRejectedWithoutHooks()
    {
        var h = new Harness(0, 2, 0x40);
        var before = Image(h.Ring);

        Assert.Equal(0, h.Ring.QueueEntityStreamRequest(66, new object(), priority: false));
        Assert.Empty(h.Calls); // busy stream does not mark entity
        Assert.Equal(0, h.Ring.Count);
        AssertNothingWritten(h.Ring, before);
    }

    /// <summary><c>leaf_entity_harness.c:906-909</c>: the screen guard also binds priority requests.</summary>
    [Fact]
    public void PriorityRequest_DuringLoading_IsRejectedWithoutHooks()
    {
        var h = new Harness(1, 0, 0x40) { Screen = LoadingScreen };
        var before = Image(h.Ring);

        Assert.Equal(0, h.Ring.QueueEntityStreamRequest(66, new object(), priority: true));
        Assert.Empty(h.Calls); // guard does not preempt existing request
        Assert.Equal(1, h.Ring.Count);
        AssertNothingWritten(h.Ring, before);
    }

    /// <summary><c>leaf_entity_harness.c:911-921</c>: priority on an empty ring appends at the head and does not preempt.</summary>
    [Fact]
    public void PriorityRequest_OnEmptyRing_AppendsWithStopOrHooks()
    {
        var h = new Harness(0, 3, 0x40);
        var entity = new object();
        var before = Image(h.Ring);

        Assert.Equal(1, h.Ring.QueueEntityStreamRequest(77, entity, priority: true));
        Assert.Equal(new[] { "mark:77" }, h.Calls); // empty queue priority request does not preempt
        Assert.Equal(1, h.Ring.Count);
        Assert.Equal(3, h.Ring.Head); // empty priority request keeps head slot
        AssertOnlySlotWritten(h.Ring, before, 3, 77, entity);
    }

    /// <summary>
    /// <c>leaf_entity_harness.c:923-933</c>: priority on a partially full ring stops the stream,
    /// then marks the entity, then prepends at head - 1 (no wrap from head 1).
    /// </summary>
    [Fact]
    public void PriorityRequest_OnPartiallyFullRing_StopsThenMarksThenPrepends()
    {
        var h = new Harness(3, 1, 0x40);
        var entity = new object();
        var before = Image(h.Ring);
        string? imageAtStop = null;
        h.Ring.ReleaseTrackedVoice = () =>
        {
            h.Calls.Add("stop");
            imageAtStop = string.Join(',', Image(h.Ring).Values);
        };

        Assert.Equal(1, h.Ring.QueueEntityStreamRequest(88, entity, priority: true));
        Assert.Equal(new[] { "stop", "mark:88" }, h.Calls); // preempts before marking
        Assert.Equal(string.Join(',', before.Values), imageAtStop); // the stop sees the ring before any write
        Assert.Equal(4, h.Ring.Count);
        Assert.Equal(0, h.Ring.Head); // head 1 steps back to slot 0 without wrapping
        AssertOnlySlotWritten(h.Ring, before, 0, 88, entity);
    }

    [Fact]
    public void PriorityRequest_ReusesGuardedPortraitStopAcrossProducers()
    {
        var h = new Harness(3, 1, 0x20, voiceVolume: 1);
        h.Ring.StreamDeadline = 0x1234;
        h.Ring.Latch = 1;

        Assert.Equal(1, h.Ring.QueueEntityStreamRequest(88, new object(), priority: true));
        h.Ring.Queue(7);

        Assert.Equal(new[] { "stop", "mark:88" }, h.Calls);
        Assert.Equal((byte)1, h.Ring.RegisterGuard);
        Assert.Equal((byte)8, h.Ring.Flags);
        Assert.Equal(0, h.Ring.StreamDeadline);
        Assert.Equal(0, h.Ring.Latch);
        Assert.Equal((short)7, h.Ring.GetValue(h.Ring.Head));
    }

    /// <summary>
    /// <c>leaf_entity_harness.c:935-944</c>: priority on a full ring wraps the head to slot 7,
    /// replacing the previous tail slot, and the count stays at eight.
    /// </summary>
    [Fact]
    public void PriorityRequest_OnFullRing_WrapsHeadAndKeepsCountAtEight()
    {
        var h = new Harness(8, 0, 0x40);
        var entity = new object();
        var before = Image(h.Ring);

        Assert.Equal(1, h.Ring.QueueEntityStreamRequest(66, entity, priority: true)); // accepted even when full
        Assert.Equal(new[] { "stop", "mark:66" }, h.Calls); // stop old stream before marking new request
        Assert.Equal(8, h.Ring.Count); // capacity stays eight
        Assert.Equal(7, h.Ring.Head); // wraps to head slot seven
        AssertOnlySlotWritten(h.Ring, before, 7, 66, entity); // only the previous tail slot is replaced
    }

    /// <summary>
    /// Guards the harness block does not vary: every bit of the <c>0x70</c> mask rejects a normal
    /// request on an empty ring (<c>gQueueEntityStreamRequest.c:61-63</c>) but not a priority one
    /// (<c>:70</c>), and the screen compare is unsigned, so <c>0xFFFFFFFF</c> also rejects (<c>:66</c>).
    /// </summary>
    [Theory]
    [InlineData((byte)0x10, RunningScreen, false, 0)]
    [InlineData((byte)0x20, RunningScreen, false, 0)]
    [InlineData((byte)0x70, RunningScreen, false, 0)]
    [InlineData((byte)0x10, RunningScreen, true, 1)]
    [InlineData((byte)0x70, RunningScreen, true, 1)]
    [InlineData((byte)0x00, 0xFFFFFFFFu, false, 0)]
    [InlineData((byte)0x00, 0xFFFFFFFFu, true, 0)]
    public void Guards_FollowMaskAndUnsignedScreenCompare(byte flags, uint screen, bool priority, int expected)
    {
        var h = new Harness(0, 5, flags) { Screen = screen };
        var before = Image(h.Ring);
        var entity = new object();

        Assert.Equal(expected, h.Ring.QueueEntityStreamRequest(0x55, entity, priority));

        if (expected == 0)
        {
            Assert.Empty(h.Calls);
            Assert.Equal(0, h.Ring.Count);
            AssertNothingWritten(h.Ring, before);
        }
        else
        {
            Assert.Equal(new[] { "mark:85" }, h.Calls);
            Assert.Equal(1, h.Ring.Count);
            AssertOnlySlotWritten(h.Ring, before, 5, 0x55, entity);
        }
    }

    /// <summary>
    /// Executes each opcode through the VM with an empty ring and shows the next operation
    /// consuming the returned 1: <c>push 0x2A, op, push 5, add (op 39)</c> leaves
    /// <c>1 + 5</c> on the stack (<c>80069D68.c:355</c>, <c>b + a</c>), the request id having been
    /// replaced by the producer result. The ring holds the request tagged with the entity passed
    /// to the VM.
    /// </summary>
    [Theory]
    [InlineData(14)]
    [InlineData(15)]
    public void RpnsScriptVm_Opcode14Or15_QueuesTaggedRequestAndResultIsConsumed(int opcode)
    {
        var ring = new ScriptEventRing(() => RunningScreen, () => 0);
        var state = new RpnsVmState { EventRing = ring };
        var entity = new object();

        int result = RpnsScriptVm.Execute(new byte[] { 0xAA, (byte)opcode, 0x85, 0x27, 0x00 }, state, entity: entity);

        Assert.Equal(1 + 5, result); // 1 from the queue plus the pushed 5
        Assert.Equal(1, ring.Count);
        Assert.Equal((short)0x2A, ring.GetValue(0));
        Assert.Equal((byte)1, ring.GetState(0));
        Assert.Same(entity, ring.GetEntity(0));
    }

    /// <summary>
    /// Same script while the screen state word is 5: the producer returns 0 and the addition
    /// yields only the pushed operand, so the ring stays untouched.
    /// </summary>
    [Theory]
    [InlineData(14)]
    [InlineData(15)]
    public void RpnsScriptVm_Opcode14Or15_RejectedRequestPushesZero(int opcode)
    {
        var ring = new ScriptEventRing(() => LoadingScreen, () => 0);
        var state = new RpnsVmState { EventRing = ring };

        int result = RpnsScriptVm.Execute(new byte[] { 0xAA, (byte)opcode, 0x85, 0x27, 0x00 }, state);

        Assert.Equal(5, result); // 0 from the guard plus the pushed 5
        Assert.Equal(0, ring.Count);
    }

    /// <summary>
    /// Opcode 14 is the normal mode and opcode 15 the priority mode of the same producer
    /// (<c>80069D68.c:308-313</c>): with one request pending, op 14 is rejected while op 15 stops
    /// the stream and prepends. The VM returns the producer result as the script result.
    /// </summary>
    [Theory]
    [InlineData(14, 0, 1, 1)]
    [InlineData(15, 1, 2, 0)]
    public void RpnsScriptVm_Opcode14IsNormalAnd15IsPriority(int opcode, int expectedResult, int expectedCount, int expectedHead)
    {
        int stops = 0;
        var ring = new ScriptEventRing(() => RunningScreen, () => 0) { Count = 1, Head = 1, Flags = 0x40 };
        ring.SeedSlot(1, (short)0x0001, 0x69);
        ring.ReleaseTrackedVoice = () => stops++;
        var state = new RpnsVmState { EventRing = ring };

        int result = RpnsScriptVm.Execute(new byte[] { 0xA1, (byte)opcode, 0x00 }, state, entity: null);

        Assert.Equal(expectedResult, result);
        Assert.Equal(expectedCount, ring.Count);
        Assert.Equal(expectedHead, ring.Head);
        Assert.Equal(opcode == 15 ? 1 : 0, stops);
    }
}
