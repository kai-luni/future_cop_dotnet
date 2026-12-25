using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Transfers the round-8 QEMU cases for the module-read ring band to the managed production
/// path: leaf_queue_r8_harness.c:276 (func_80028AB4 gStartNextModuleBufferRead), :311
/// (func_80028E58 gServiceModuleReadQueues) and :372 (func_800295E8 gPopCompletedModuleAsset),
/// plus the completion-callback vectors worked from the C body of func_80028918
/// (gCompleteModuleBufferRead.c:63-117), which the harness binds only as an address
/// (read_done must not run, leaf_queue_r8_harness.c:150-151). Every expectation is worked from
/// the C unit bodies and the harness fixtures, not from the port's output; the hardware callees
/// are the same recording stand-ins the harness binds (one ordered call log per callee).
/// </summary>
public class ModuleReadSchedulerTests
{
    private enum CallKind { Seek, Read, Parse }

    /// <summary>
    /// The harness fixture rig: init_stream (leaf_queue_r8_harness.c:258-272) with the recording
    /// stand-ins rec_seek/rec_read/rec_parse (:138-146,:167-173) bound to the band's adapters.
    /// The harness's raw node words (mod[i], node[i], the pool words) map to managed node
    /// objects; a raw word that is not a node - the stale link 0x1234 (:349) and the pool's old
    /// free head 0x7000 (:380) - maps to a sentinel node stand-in.
    /// </summary>
    private sealed class Rig
    {
        public readonly ModuleReadScheduler Scheduler = new();
        public readonly List<CallKind> Order = new();
        public readonly List<(int Slot, int Pos, int Mode, int Busy)> Seeks = new();
        public readonly List<(int Slot, ModuleReadBufferNode Node, int Size, Action<int, int> Callback)> Reads = new();
        public readonly List<int> Parses = new();
        public ModuleAssetNode? ParseYields;

        public readonly ModuleReadBufferNode Node0 = new();
        public readonly ModuleReadBufferNode Node1 = new();
        public readonly ModuleReadBufferNode Node2 = new();
        public readonly ModuleReadBufferNode Node3 = new();
        public readonly ModuleReadBufferNode Node4 = new();
        public readonly ModuleAssetNode Asset0 = new();
        public readonly ModuleAssetNode Asset1 = new();
        public readonly ModuleAssetNode OldFreeHead = new();   // the raw 0x7000 word (:380)
        public readonly ModuleReadBufferNode StaleLink = new(); // the raw 0x1234 word (:349)

        public Rig()
        {
            Scheduler.SeekFileSlot = (slot, pos, mode) =>
            {
                Order.Add(CallKind.Seek);
                Seeks.Add((slot, pos, mode, Scheduler.Busy ? 1 : 0)); // rec_seek records gModuleReadBusy
            };
            Scheduler.ReadFileSlot = (slot, node, size, callback) =>
            {
                Order.Add(CallKind.Read);
                Reads.Add((slot, node, size, callback));
            };
            Scheduler.ParseStreamedModuleChunks = arg =>
            {
                Order.Add(CallKind.Parse);
                Parses.Add(arg);
                if (ParseYields is not null)                            // rec_parse :172
                    Scheduler.CompletedAssetHead = ParseYields;
            };
            Reset();
        }

        /// <summary>init_stream (leaf_queue_r8_harness.c:258-272): all rings, indices, busy and
        /// the active buffer cleared, file slot 6, read position 0x8000, read size 0x4000, and
        /// the call log reset. The harness leaves the completion write index alone because the
        /// callback never runs in its cases; the rig clears it with the rest.</summary>
        public void Reset()
        {
            var s = Scheduler;
            for (int i = 0; i < ModuleReadScheduler.RingCells; i++)
            {
                s.PendingBuffers[i] = null;
                s.CompletedBuffers[i] = null;
            }
            s.PendingReadIndex = 0;
            s.PendingWriteIndex = 0;
            s.CompleteReadIndex = 0;
            s.CompleteWriteIndex = 0;
            s.Busy = false;
            s.ActiveBuffer = null;
            s.EndCheck = 1;
            s.FileSlot = 6;
            s.EndPosition = -9;
            s.ReadPosition = 0x8000;
            s.ActiveStreamId = 0;
            s.ReusableHead = null;
            s.ParseHead = null;
            s.ReadSize = 0x4000;
            s.StopByte = false;
            s.CompletedAssetHead = null;
            s.RvwsSeen = false;
            s.StreamBase = 0;
            s.AssetPool.Count = 0;
            s.AssetPool.Link = null;
            Order.Clear();
            Seeks.Clear();
            Reads.Clear();
            Parses.Clear();
            ParseYields = null;
            Node0.Next = null; Node0.Position = 0; Node0.Refs = 0; Node0.Data = null;
            Node1.Next = null; Node1.Position = 0; Node1.Refs = 0; Node1.Data = null;
            Node2.Next = null; Node2.Position = 0; Node2.Refs = 0; Node2.Data = null;
            Node3.Next = null; Node3.Position = 0; Node3.Refs = 0; Node3.Data = null;
            Node4.Next = null; Node4.Position = 0; Node4.Refs = 0; Node4.Data = null;
            Asset0.Next = null; Asset0.Value = 0;
            Asset1.Next = null; Asset1.Value = 0;
        }
    }

    /// <summary>
    /// leaf_queue_r8_harness.c:276 test_80028AB4: the start takes the ring cell, wraps the read
    /// index at four, stamps the position at +0x04, raises busy before the seek and read, and
    /// the three guards (empty cell, stop byte, negative file slot) let nothing through while
    /// file slot 0 is valid.
    /// </summary>
    [Fact]
    public void StartNextModuleBufferReadTransfersTheRound8RingVectors()
    {
        var rig = new Rig();
        var s = rig.Scheduler;

        // :279-287 - the cell at read index 3 is taken, the index wraps at four (:62-63), the
        // position is stamped at +0x04 (:65) and busy is up before the seek (:66, rec_seek
        // records the busy byte as its fourth argument).
        s.PendingReadIndex = 3;
        s.PendingBuffers[3] = rig.Node0;
        s.StartNextModuleBufferRead();
        Assert.Equal(new[] { CallKind.Seek, CallKind.Read }, rig.Order);
        Assert.Equal((6, 0x8000, 0, 1), rig.Seeks[0]);                 // :283 expect(0, C_SEEK, 6, 0x8000, 0, 1)
        Assert.Equal(6, rig.Reads[0].Slot);                            // :284 expect(1, C_READ, 6, ...)
        Assert.Same(rig.Node0, rig.Reads[0].Node);                     // node->data at +0x10
        Assert.Equal(0x4000, rig.Reads[0].Size);                       // state->unk1c
        Assert.Equal<Action<int, int>>(s.CompleteModuleBufferRead, rig.Reads[0].Callback); // gCompleteModuleBufferRead
        Assert.Null(s.PendingBuffers[3]);                              // :285 "cell cleared"
        Assert.Equal(0, s.PendingReadIndex);                           // :286 "index wraps at four"
        Assert.Same(rig.Node0, s.ActiveBuffer);                        // :287 "active buffer published"
        Assert.Equal(0x8000, rig.Node0.Position);                      // :288 "position stamped at +4"
        Assert.True(s.Busy);                                           // :289 "busy"

        // :291-303 - the guards: an empty cell, a set stop byte and a negative file slot each
        // leave the cell, the index and busy untouched (:59-60).
        rig.Reset();
        s.StartNextModuleBufferRead();                                 // empty cell
        s.PendingBuffers[0] = rig.Node0;
        s.StopByte = true;
        s.StartNextModuleBufferRead();                                 // stop byte
        s.StopByte = false;
        s.FileSlot = -1;
        s.StartNextModuleBufferRead();                                 // negative file slot
        Assert.Empty(rig.Order);                                       // :297 "no guard lets a read through"
        Assert.Same(rig.Node0, s.PendingBuffers[0]);                   // :298 "cell kept"
        Assert.Equal(0, s.PendingReadIndex);                           // :299 "index kept"
        Assert.False(s.Busy);                                          // :300 "not busy"

        // :301-303 - file slot 0 is valid (:60 tests nonnegative, not positive).
        s.FileSlot = 0;
        s.StartNextModuleBufferRead();
        Assert.Equal(new[] { CallKind.Seek, CallKind.Read }, rig.Order); // :303 "file slot 0 is valid"
        Assert.Equal((0, 0x8000, 0, 1), rig.Seeks[0]);
    }

    /// <summary>
    /// leaf_queue_r8_harness.c:311 test_80028E58: the reusable list drains into the four-cell
    /// pending ring across the seam and the first buffer starts reading; the busy gate queues
    /// without starting; the stop byte leaves the reusable list alone while completions still
    /// arrive; three completions across the seam join behind the existing parse list in ring
    /// order with stale links cleared; the argument is a byte, so 0x100 does not collect.
    /// </summary>
    [Fact]
    public void ServiceModuleReadQueuesTransfersTheRound8RingVectors()
    {
        var rig = new Rig();
        var s = rig.Scheduler;

        // :315-324 - two reusable buffers around the ring seam; the first starts reading.
        rig.Node0.Next = rig.Node1;
        s.ReusableHead = rig.Node0;
        s.PendingWriteIndex = 3;
        s.PendingReadIndex = 3;
        Assert.Null(s.ServiceModuleReadQueues(0));                     // :320 "parse list still empty"
        Assert.Null(s.ReusableHead);                                   // :321 "reusable list drained"
        Assert.Equal(1, s.PendingWriteIndex);                          // :322 "write index wrapped"
        Assert.Same(rig.Node1, s.PendingBuffers[0]);                   // :323 "second buffer waits in cell 0"
        Assert.Null(rig.Node0.Next);                                   // :324 "link cleared on the way"
        Assert.Same(rig.Node0, s.ActiveBuffer);                        // :325 "first buffer is reading"
        Assert.Null(s.PendingBuffers[3]);                              // the start cleared its cell
        Assert.Equal(new[] { CallKind.Seek, CallKind.Read }, rig.Order); // :326 "one read started"

        // :328-332 - busy: the buffer is queued but no second read starts (:55).
        rig.Reset();
        s.Busy = true;
        s.ReusableHead = rig.Node0;
        s.ServiceModuleReadQueues(0);
        Assert.Empty(rig.Order);                                       // :331 "loader busy"
        Assert.Same(rig.Node0, s.PendingBuffers[0]);                   // :332 "buffer queued while busy"

        // :334-339 - stop byte: the reusable list is left alone, completions still arrive.
        rig.Reset();
        s.StopByte = true;
        s.ReusableHead = rig.Node0;
        s.CompletedBuffers[0] = rig.Node1;
        Assert.Same(rig.Node1, s.ServiceModuleReadQueues(1));          // :338 "completion becomes the head"
        Assert.Same(rig.Node0, s.ReusableHead);                        // :339 "stopped: nothing submitted"
        Assert.Empty(rig.Order);                                       // :340 "stopped: no read"

        // :342-353 - three completions across the seam join behind the existing list.
        rig.Reset();
        s.ParseHead = rig.Node0;
        rig.Node0.Next = rig.Node1;
        s.CompleteReadIndex = 2;
        s.CompletedBuffers[2] = rig.Node2;
        s.CompletedBuffers[3] = rig.Node3;
        s.CompletedBuffers[0] = rig.Node4;
        rig.Node4.Next = rig.StaleLink;                                // :349 raw 0x1234 stale link
        Assert.Same(rig.Node0, s.ServiceModuleReadQueues(1));          // :351 "head unchanged"
        Assert.Same(rig.Node2, rig.Node1.Next);                        // :352 "appended behind the old tail"
        Assert.Same(rig.Node3, rig.Node2.Next);                        // :353 "in ring order"
        Assert.Same(rig.Node4, rig.Node3.Next);                        // :354 "across the seam"
        Assert.Null(rig.Node4.Next);                                   // :355 "stale link cleared"
        Assert.Equal(1, s.CompleteReadIndex);                          // :356 "completion index wrapped"
        Assert.Null(s.CompletedBuffers[0]);                            // :357-358 "cells cleared"
        Assert.Null(s.CompletedBuffers[2]);
        Assert.Null(s.CompletedBuffers[3]);

        // :360-363 - the argument is a byte: 0x100 does not collect.
        rig.Reset();
        s.CompletedBuffers[0] = rig.Node0;
        Assert.Null(s.ServiceModuleReadQueues(0x100));                 // :362 "low byte 0 does not collect"
        Assert.Same(rig.Node0, s.CompletedBuffers[0]);                 // :363 "completion stays in the ring"
    }

    /// <summary>
    /// leaf_queue_r8_harness.c:372 test_800295E8: the pop tests the low byte of its argument
    /// before running the parser, pops the head asset, returns its node to the real fixed pool
    /// (func_800195D0 linked for real, leaf_queue_r8_harness.c:7) and leaves the pool alone on
    /// an empty list.
    /// </summary>
    [Fact]
    public void PopCompletedModuleAssetTransfersTheRound8RingVectors()
    {
        var rig = new Rig();
        var s = rig.Scheduler;

        // :374-388 - the fixture: pool count 7 with the old free head 0x7000 (a raw word, mapped
        // to the OldFreeHead sentinel), two asset nodes (0x1111 -> 0x2222) and the list head.
        s.AssetPool.Count = 7;
        s.AssetPool.Link = rig.OldFreeHead;
        rig.Asset0.Next = rig.Asset1;
        rig.Asset0.Value = 0x1111;
        rig.Asset1.Value = 0x2222;
        s.CompletedAssetHead = rig.Asset0;

        // :388-393 - 0x300 has a zero low byte: no parser pass, and the pop recycles the node
        // through the real func_800195D0 (old head linked behind it, count incremented).
        Assert.Equal(0x1111, s.PopCompletedModuleAsset(0x300));        // :388 "first asset"
        Assert.Empty(rig.Parses);                                      // :389 "low byte 0: no parser pass"
        Assert.Same(rig.Asset1, s.CompletedAssetHead);                 // :390 "head advanced"
        Assert.Same(rig.Asset0, s.AssetPool.Link);                     // :391 "node back on the free list"
        Assert.Same(rig.OldFreeHead, rig.Asset0.Next);                 // :392 "old free head linked behind it"
        Assert.Equal(8, s.AssetPool.Count);                            // :393 "free count incremented"

        // :396-399 - the parser runs before the list is looked at, so the asset it delivers is
        // popped in the same call.
        s.CompletedAssetHead = null;
        rig.ParseYields = rig.Asset1;
        Assert.Equal(0x2222, s.PopCompletedModuleAsset(2));            // :398 "asset delivered by the parser"
        Assert.Equal(new[] { 2 }, rig.Parses);                         // :399 expect(0, C_PARSE, 2, 0, 0, 0)
        Assert.Equal(9, s.AssetPool.Count);                            // the second node returned

        // :400-402 - empty list: the parser still runs, the pop returns 0 and the pool is left
        // alone.
        rig.ParseYields = null;
        Assert.Equal(0, s.PopCompletedModuleAsset(1));                 // :401 "empty list"
        Assert.Equal(new[] { 2, 1 }, rig.Parses);
        Assert.Equal(9, s.AssetPool.Count);                            // :402 "empty list leaves the pool alone"
    }

    /// <summary>
    /// The func_80028918 completion-callback vectors worked from the C body
    /// (gCompleteModuleBufferRead.c:63-117) - the harness binds the callback only as an address
    /// (read_done, leaf_queue_r8_harness.c:150-151): a full read advances the position by the
    /// transferred amount (:88), joins the completion ring at the write index (:106-108) and
    /// starts the next pending read (:116); a short read forces status 5 (:77) and recycles the
    /// node without advancing (:111).
    /// </summary>
    [Fact]
    public void CompleteModuleBufferReadAdvancesQueuesAndRecyclesLikeFunc80028918()
    {
        var rig = new Rig();
        var s = rig.Scheduler;
        s.ActiveStreamId = -1;                  // RVWS stop check disabled (:94)
        s.EndCheck = 0;                         // end-check arm not under test here (:89)
        rig.Node0.Next = rig.Node1;
        s.ReusableHead = rig.Node0;
        s.ServiceModuleReadQueues(0);           // drains both, starts node0's read
        Assert.Same(rig.Node0, s.ActiveBuffer);
        Assert.Equal(0x8000, rig.Node0.Position);
        Assert.Equal(2, rig.Order.Count);

        // :87-108 - full read, status 0: advance by the transferred amount, queue at the write
        // index, then start the next pending read (:116).
        s.CompleteModuleBufferRead(0x4000, 0);
        Assert.Equal(0xC000, s.ReadPosition);                    // :88 unk08 += arg0
        Assert.Same(rig.Node0, s.CompletedBuffers[0]);          // :106
        Assert.Equal(1, s.CompleteWriteIndex);                  // :107
        Assert.Same(rig.Node1, s.ActiveBuffer);                 // :116 -> gStartNextModuleBufferRead
        Assert.Equal(0xC000, rig.Node1.Position);               // :65 stamp of the new position
        Assert.True(s.Busy);
        Assert.Equal(new[] { CallKind.Seek, CallKind.Read, CallKind.Seek, CallKind.Read }, rig.Order);
        Assert.Equal((6, 0xC000, 0, 1), rig.Seeks[1]);

        // :77,:111 - short read: the transferred amount differs from the read size, status is
        // forced to 5, the node is recycled and the position does NOT advance.
        s.CompleteModuleBufferRead(0x2000, 0);
        Assert.Equal(0xC000, s.ReadPosition);                   // no :88 advance on the error arm
        Assert.Same(rig.Node1, s.ReusableHead);                 // :111 -> gRecycleModuleReadBuffer
        Assert.Equal(0, rig.Node1.Refs);                        // :45 count cleared
        Assert.Null(s.CompletedBuffers[1]);                     // not queued
        Assert.Null(s.ActiveBuffer);                            // :114
        Assert.False(s.Busy);                                   // :115
        Assert.Equal(4, rig.Order.Count);                       // no further read (:116 found the ring empty)
    }

    /// <summary>
    /// The RVWS stop of func_80028918 worked from the C body (gCompleteModuleBufferRead.c:94-102):
    /// the first RVWS-headed buffer sets the seen byte and is queued, the second sets the stop
    /// byte, is recycled unparsed and ends the read chain - with the position advanced over it
    /// (:88 runs ahead of the recycle), which is the advance todo 337 attributes to the read
    /// callback.
    /// </summary>
    [Fact]
    public void CompleteModuleBufferReadStopsAtTheSecondRvwsBufferLikeFunc80028918()
    {
        var rig = new Rig();
        var s = rig.Scheduler;
        s.ReadPosition = 0x1000;
        s.ReadSize = 0x6000;
        s.ActiveStreamId = 39;                  // != -1, the RVWS check runs (:94)
        s.EndCheck = 0;
        rig.Node0.Data = new byte[0x6000];
        rig.Node1.Data = new byte[0x6000];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(rig.Node0.Data, ModuleReadScheduler.RvwsHeaderTag);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(rig.Node1.Data, ModuleReadScheduler.RvwsHeaderTag);
        rig.Node0.Next = rig.Node1;
        s.ReusableHead = rig.Node0;
        s.ServiceModuleReadQueues(0);
        Assert.Same(rig.Node0, s.ActiveBuffer);

        // First RVWS buffer: seen byte set (:102), queued (:106), read chain continues (:116).
        s.CompleteModuleBufferRead(0x6000, 0);
        Assert.Equal(0x7000, s.ReadPosition);
        Assert.True(s.RvwsSeen);
        Assert.False(s.StopByte);
        Assert.Same(rig.Node0, s.CompletedBuffers[0]);
        Assert.Same(rig.Node1, s.ActiveBuffer);
        Assert.Equal(0x7000, rig.Node1.Position);

        // Second RVWS buffer: stop byte set (:98), recycled unparsed (:100), not queued, and the
        // position has advanced over it (:88) - no further read starts (:116).
        s.CompleteModuleBufferRead(0x6000, 0);
        Assert.Equal(0xD000, s.ReadPosition);                   // advanced over the recycled buffer
        Assert.True(s.StopByte);
        Assert.Same(rig.Node1, s.ReusableHead);                 // recycled to the reusable list
        Assert.Null(s.CompletedBuffers[1]);                     // not queued
        Assert.Null(s.ActiveBuffer);
        Assert.False(s.Busy);
        Assert.Equal(4, rig.Order.Count);                       // two seeks + two reads, no third

        // The service drain delivers the queued buffer in FIFO order and not the recycled one.
        Assert.Same(rig.Node0, s.ServiceModuleReadQueues(1));
        Assert.Same(rig.Node0, s.ParseHead);
        Assert.Null(rig.Node0.Next);
    }

    /// <summary>
    /// The guard arms of func_80028918 worked from the C body (gCompleteModuleBufferRead.c:72-91):
    /// a negative file slot clears busy and returns immediately (:72-74), a position mismatch
    /// forces status 0xDEAD and recycles (:79-81,:111), the terminal position forces status 0
    /// with the stop byte set (:82-85) - overriding even a short read - and the end check stops
    /// at the stream base word (:89-91).
    /// </summary>
    [Fact]
    public void CompleteModuleBufferReadGuardsLikeFunc80028918()
    {
        var rig = new Rig();
        var s = rig.Scheduler;

        // :72-74 - negative file slot: busy clears, nothing else moves (the active buffer stays).
        s.FileSlot = -1;
        s.Busy = true;
        s.ActiveBuffer = rig.Node0;
        s.CompleteModuleBufferRead(0x4000, 0);
        Assert.False(s.Busy);
        Assert.Same(rig.Node0, s.ActiveBuffer);
        Assert.Equal(0x8000, s.ReadPosition);
        Assert.Null(s.ReusableHead);
        Assert.Empty(rig.Order);

        // :79-81,:111 - position mismatch with the stamped +0x04 word: status 0xDEAD, recycled,
        // position not advanced.
        rig.Reset();
        s.ActiveBuffer = rig.Node0;
        rig.Node0.Position = 0x9000;
        s.Busy = true;
        s.CompleteModuleBufferRead(0x4000, 0);
        Assert.Equal(0x8000, s.ReadPosition);
        Assert.Same(rig.Node0, s.ReusableHead);
        Assert.Null(s.ActiveBuffer);
        Assert.False(s.Busy);

        // :82-85 - terminal position: status forced to 0, stop byte set, end check cleared, and
        // the position advances by the transferred amount - here overriding the :77 short-read
        // status, because the terminal check runs after it.
        rig.Reset();
        s.EndPosition = 0xA000;
        s.ActiveBuffer = rig.Node0;
        rig.Node0.Position = 0x8000;
        s.Busy = true;
        s.CompleteModuleBufferRead(0x2000, 0);                  // short of the 0x4000 read size
        Assert.Equal(0xA000, s.ReadPosition);                   // advanced by the transferred 0x2000
        Assert.True(s.StopByte);
        Assert.Equal(0, s.EndCheck);
        Assert.Same(rig.Node0, s.CompletedBuffers[0]);          // status 0 -> queued (:106)
        Assert.Null(s.ActiveBuffer);
        Assert.False(s.Busy);
        Assert.Empty(rig.Order);                                // stop byte set: no :116 restart

        // :89-91 - end check: the advanced position landing on the stream base word stops the
        // read and clears the check.
        rig.Reset();
        s.EndCheck = 1;
        s.StreamBase = 0xC000;
        s.ActiveStreamId = -1;
        s.ActiveBuffer = rig.Node0;
        rig.Node0.Position = 0x8000;
        s.Busy = true;
        s.CompleteModuleBufferRead(0x4000, 0);
        Assert.Equal(0xC000, s.ReadPosition);
        Assert.Equal(0, s.EndCheck);
        Assert.True(s.StopByte);
        Assert.Same(rig.Node0, s.CompletedBuffers[0]);
        Assert.Empty(rig.Order);
    }
}
