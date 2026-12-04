using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Parity tests for the 16-entry pending-message table D_800A2090 of
/// <see cref="PurchasePadSystem"/>: gEnqueuePendingMessage (func_8004D9EC,
/// <c>8004D9EC.c:52-68</c>, C fixture tests/host/leaf_more_harness.c:876) and gStepPendingMessages
/// (func_8004DB74, <c>8004DB74.c</c>, C fixture tests/host/leaf_fewmore_b_harness.c:482).
/// docs/todo/74-pending-message-queue.md.
/// </summary>
public sealed class PendingMessageQueueParityTests
{
    // ---- fixtures --------------------------------------------------------------------------

    private sealed class ProbeEntity : LiveEntity
    {
        public ProbeEntity(int recordId, int type)
        {
            RecordIdValue = recordId;
            TypeValue = type;
        }

        public int RecordIdValue { get; }
        public int TypeValue { get; }
        public override int RecordId => RecordIdValue;
        public override int DispatchType => TypeValue;
        public override (int X, int Z) GroundPosition => (0, 0);
        public override int HandleMessage(int message, EntityWorld world, object? data) =>
            BaseHandler(message, this, world, data);
    }

    /// <summary>An empty pool; these tests drive the message table, not a mission script.</summary>
    private static PurchasePadSystem NewSystem(EntityWorld world) =>
        new(new RpnsPool(new byte[] { 0 }), world: world);

    /// <summary>Fills the entity's four entry slots (obj+0x0C) so a retry cannot deliver into them.</summary>
    private static void FillCommandSlots(PurchasePadSystem pads, LiveEntity entity)
    {
        for (int i = 0; i < EntityCommandQueue.SlotCount; i++)
            Assert.True(pads.SendEntityCommand(entity, 0x50, (byte)i));
    }

    /// <summary>A type-14 entity whose four entry slots are occupied.</summary>
    private static LiveEntity SpawnWithFullSlots(EntityWorld world, PurchasePadSystem pads, int recordId)
    {
        var entity = world.Spawn(new ProbeEntity(recordId, type: 14));
        FillCommandSlots(pads, entity);
        return entity;
    }

    // ---- gEnqueuePendingMessage (8004D9EC.c:52-68, leaf_more_harness.c:876) -------------------

    /// <summary>
    /// First-free-slot scan over all 16 entries: with mask 0x000b (slots 0, 1 and 3 occupied) the
    /// next message lands in slot 2 and snapshots kind, value, the target's current id and the
    /// 600-tick timer, while the occupied neighbours keep their payload (leaf_more_harness.c:877-884).
    /// </summary>
    [Fact]
    public void HoleSlotIsReusedAndOccupiedNeighboursUntouched()
    {
        var world = new EntityWorld();
        var pads = NewSystem(world);
        var blockers = new LiveEntity[4];
        for (int i = 0; i < 4; i++)
        {
            blockers[i] = SpawnWithFullSlots(world, pads, recordId: 10 + i);
            Assert.True(pads.EnqueuePendingCommand(blockers[i], (byte)(0x80 + i), (byte)i));
        }
        Assert.Equal(4, pads.PendingCommandCount);

        // Expire slot 2 with a stale id so only it frees up (mask 0x000b): the other three retry
        // into their still-full slot tables and stay pending with a re-armed 600 timer.
        blockers[2].RuntimeId += 1000;
        Assert.Equal(0, pads.StepPendingCommands(PurchasePadSystem.PendingCommandPeriod));
        Assert.Equal(3, pads.PendingCommandCount);
        Assert.Null(pads.PendingCommands[2].Target);
        Assert.Equal(600, pads.PendingCommands[3].Timer);

        var target = world.Spawn(new ProbeEntity(recordId: 99, type: 14));
        target.RuntimeId = -739; // leaf_more_harness.c:880: the fixture target carries id -739.
        Assert.True(pads.EnqueuePendingCommand(target, 0x92, 0x7f));

        var entry = pads.PendingCommands[2];
        Assert.Same(target, entry.Target);
        Assert.Equal(-739, entry.Id);
        Assert.Equal((byte)0x92, entry.Kind);
        Assert.Equal((byte)0x7f, entry.Value);
        Assert.Equal(600, entry.Timer);
        Assert.Equal(4, pads.PendingCommandCount);

        // The occupied neighbours were not overwritten.
        Assert.Same(blockers[0], pads.PendingCommands[0].Target);
        Assert.Equal((byte)0x80, pads.PendingCommands[0].Kind);
        Assert.Same(blockers[1], pads.PendingCommands[1].Target);
        Assert.Same(blockers[3], pads.PendingCommands[3].Target);
        Assert.Equal((byte)0x83, pads.PendingCommands[3].Kind);
        Assert.Equal((byte)3, pads.PendingCommands[3].Value);
    }

    /// <summary>
    /// The scan reaches slot 15: with mask 0x7fff the 16th message takes the last entry and fills
    /// the table (leaf_more_harness.c:885-886).
    /// </summary>
    [Fact]
    public void LastSlotIsUsedWhenOnlyBit15IsFree()
    {
        var world = new EntityWorld();
        var pads = NewSystem(world);
        var targets = new LiveEntity[PurchasePadSystem.PendingCommandSlots];
        for (int i = 0; i < 15; i++)
        {
            targets[i] = world.Spawn(new ProbeEntity(recordId: 20 + i, type: 14));
            Assert.True(pads.EnqueuePendingCommand(targets[i], 1, (byte)(i + 2)));
        }
        Assert.Equal(15, pads.PendingCommandCount);

        targets[15] = world.Spawn(new ProbeEntity(recordId: 36, type: 14));
        Assert.True(pads.EnqueuePendingCommand(targets[15], 1, 2));

        var entry = pads.PendingCommands[15];
        Assert.Same(targets[15], entry.Target);
        Assert.Equal(targets[15].RuntimeId, entry.Id);
        Assert.Equal((byte)1, entry.Kind);
        Assert.Equal((byte)2, entry.Value);
        Assert.Equal(600, entry.Timer);
        Assert.Equal(PurchasePadSystem.PendingCommandSlots, pads.PendingCommandCount);
        // Slots 0..14 untouched.
        Assert.Same(targets[14], pads.PendingCommands[14].Target);
        Assert.Equal((byte)16, pads.PendingCommands[14].Value); // i + 2 at i = 14
    }

    /// <summary>
    /// A full table (mask 0xffff) rejects the message before dereferencing the target and leaves
    /// the table unchanged (leaf_more_harness.c:887-890; the C fixture passes a null target).
    /// </summary>
    [Fact]
    public void FullQueueRejectsWithoutTouchingTargetOrTable()
    {
        var world = new EntityWorld();
        var pads = NewSystem(world);
        for (int i = 0; i < 15; i++)
            Assert.True(pads.EnqueuePendingCommand(
                world.Spawn(new ProbeEntity(recordId: 41 + i, type: 14)), 7, (byte)i));
        var last = world.Spawn(new ProbeEntity(recordId: 40, type: 14));
        Assert.True(pads.EnqueuePendingCommand(last, 1, 2)); // slot 15, mask 0xffff
        Assert.Equal(16, pads.PendingCommandCount);

        // Null target like gEnqueuePendingMessage(0, 99, 99): a dereference would throw.
        Assert.False(pads.EnqueuePendingCommand(null!, 99, 99));

        Assert.Equal(16, pads.PendingCommandCount);
        Assert.Same(last, pads.PendingCommands[15].Target);
        Assert.Equal((byte)1, pads.PendingCommands[15].Kind);
        Assert.Equal((byte)2, pads.PendingCommands[15].Value);
        Assert.Equal(600, pads.PendingCommands[15].Timer);
        Assert.Equal((byte)7, pads.PendingCommands[2].Kind); // earlier entries unchanged
    }

    // ---- gStepPendingMessages (8004DB74.c, leaf_fewmore_b_harness.c:482) ----------------------

    /// <summary>
    /// The walk decrements each occupied timer by the elapsed ticks (599 leaves 1, still pending)
    /// and an exact expiration (timer &lt;= 0) re-arms to 600 and retries with retry disabled; a
    /// still-full slot table keeps the entry pending (leaf_fewmore_b_harness.c:485-491).
    /// </summary>
    [Fact]
    public void TimerDecrementsAndExactExpirationRearmsTo600()
    {
        var world = new EntityWorld();
        var pads = NewSystem(world);
        var entity = SpawnWithFullSlots(world, pads, recordId: 50);
        int id = entity.RuntimeId;
        Assert.True(pads.EnqueuePendingCommand(entity, 0x3D, 0x71));

        Assert.Equal(0, pads.StepPendingCommands(599));
        var entry = pads.PendingCommands[0];
        Assert.Equal(1, entry.Timer);
        Assert.Same(entity, entry.Target);
        Assert.Equal(1, pads.PendingCommandCount);
        Assert.Equal(EntityCommandQueue.SlotCount, pads.QueuedCommandCount(entity)); // no delivery

        // The timer hits exactly 0: re-arm to 600, retry fails into the full slot table, stays pending.
        Assert.Equal(0, pads.StepPendingCommands(1));
        entry = pads.PendingCommands[0];
        Assert.Equal(600, entry.Timer);
        Assert.Same(entity, entry.Target);
        Assert.Equal(id, entry.Id);
        Assert.Equal(1, pads.PendingCommandCount);
        Assert.Equal(EntityCommandQueue.SlotCount, pads.QueuedCommandCount(entity));
    }

    /// <summary>
    /// An expired entry whose retry succeeds is cleared and the pair lands in the freed entry slot
    /// of the target (leaf_fewmore_b_harness.c:496-498: the retry delivers 0x3D/0x71 into the slot
    /// the target freed since the enqueue).
    /// </summary>
    [Fact]
    public void ExpiredEntryRetriesDeliveryIntoTheFreedSlot()
    {
        var world = new EntityWorld();
        var pads = NewSystem(world);
        var entity = SpawnWithFullSlots(world, pads, recordId: 60);
        Assert.True(pads.EnqueuePendingCommand(entity, 0x3D, 0x71));

        pads.CommandQueueOf(entity).RemoveAt(3); // free the last entry slot of obj+0x0C
        Assert.Equal(1, pads.StepPendingCommands(PurchasePadSystem.PendingCommandPeriod));

        var queue = pads.CommandQueueOf(entity);
        Assert.Equal(EntityCommandQueue.SlotCount, queue.Count);
        Assert.Equal(((byte)0x3D, (byte)0x71), queue[3]);
        Assert.Equal(0, pads.PendingCommandCount);
        Assert.Null(pads.PendingCommands[0].Target);
        // 8004DB74.c:44 clears only the mask bit; the re-armed timer byte stays readable.
        Assert.Equal(600, pads.PendingCommands[0].Timer);
    }

    /// <summary>
    /// Overshoot is preserved, never re-clamped: stepping 605 over timers 1 and 600 leaves -4 and
    /// 595 in the cleared entries. The matching-id entry retries into the target's freed slot, the
    /// stale-id entry is cleared without delivery, and the mask-hole slot is never touched
    /// (leaf_fewmore_b_harness.c:492-501).
    /// </summary>
    [Fact]
    public void OvershootStaleAndHoleSlotsOnThe605Step()
    {
        var world = new EntityWorld();
        var pads = NewSystem(world);
        var stale = world.Spawn(new ProbeEntity(recordId: 70, type: 14)); // entry slots left free
        Assert.True(pads.EnqueuePendingCommand(stale, 0x11, 0x22));      // slot 0, timer 600
        Assert.Equal(0, pads.StepPendingCommands(599));                  // slot 0 timer 600-599 = 1
        Assert.Equal(1, pads.PendingCommands[0].Timer);

        var live = SpawnWithFullSlots(world, pads, recordId: 71);
        Assert.True(pads.EnqueuePendingCommand(live, 0x3D, 0x71));       // slot 1, timer 600

        stale.RuntimeId = 18; // reused target with a different live id (leaf_fewmore_b_harness.c:494)
        pads.CommandQueueOf(live).RemoveAt(3); // free a slot for the retry

        Assert.Equal(1, pads.StepPendingCommands(605));

        // Slot 0: 1-605 = -604, re-arm +600 = -4; the stale id clears the entry without delivering.
        Assert.Null(pads.PendingCommands[0].Target);
        Assert.Equal(-4, pads.PendingCommands[0].Timer);
        Assert.Equal(0, pads.QueuedCommandCount(stale)); // nothing delivered to the stale target

        // Slot 1: 600-605 = -5, re-arm +600 = 595; the retry delivers into the freed slot.
        Assert.Null(pads.PendingCommands[1].Target);
        Assert.Equal(595, pads.PendingCommands[1].Timer);
        var queue = pads.CommandQueueOf(live);
        Assert.Equal(EntityCommandQueue.SlotCount, queue.Count);
        Assert.Equal(((byte)0x3D, (byte)0x71), queue[3]);

        // Slot 2 was a mask hole: never inspected or written.
        Assert.Null(pads.PendingCommands[2].Target);
        Assert.Equal(0, pads.PendingCommands[2].Timer);
        Assert.Equal(0, pads.PendingCommandCount);

        // An empty mask afterwards is a no-op that leaves the stored timer bytes intact
        // (leaf_fewmore_b_harness.c:502-503).
        Assert.Equal(0, pads.StepPendingCommands(19));
        Assert.Equal(-4, pads.PendingCommands[0].Timer);
        Assert.Equal(595, pads.PendingCommands[1].Timer);
        Assert.Equal(0, pads.PendingCommandCount);
    }

    /// <summary>An empty table is a no-op (8004DB74.c:33-35: mask 0 returns immediately).</summary>
    [Fact]
    public void EmptyQueueStepIsANoOp()
    {
        var world = new EntityWorld();
        var pads = NewSystem(world);
        Assert.Equal(0, pads.StepPendingCommands(605));
        Assert.Equal(0, pads.PendingCommandCount);
        foreach (var entry in pads.PendingCommands)
            Assert.Null(entry.Target);
    }
}
