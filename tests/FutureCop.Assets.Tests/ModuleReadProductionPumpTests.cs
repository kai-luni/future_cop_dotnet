using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 337: the module-read ring pump wired into the production
/// <see cref="PortraitPlayback.ServiceChunks"/> entry. The reusable-buffer submission, the read
/// start/completion of gServiceModuleReadQueues (func_80028E58) / gStartNextModuleBufferRead
/// (func_80028AB4), the completion callback (func_80028918), the recycle
/// (gRecycleModuleReadBuffer, func_800288BC) and the ring order all run through the real entry
/// over the shared D_800A0B70 reader words, with the file-slot callees behind the explicit
/// <see cref="ModuleReadHostAdapter"/> (a whole-image recording stand-in, not native hardware
/// parity). The C ring cases are <c>tests/host/leaf_queue_r8_harness.c</c> of the decompilation
/// repository; docs/todo/337-module-read-ring-scheduling.md.
/// </summary>
public sealed class ModuleReadProductionPumpTests
{
    /// <summary>CW/M2C.MIS, the mission of the delivered portrait tests.</summary>
    private const string M2C = "CW/M2C.MIS";

    /// <summary>The synthetic mission's CTRL +0x14 word (state->unk4C), the read start of stream 1.</summary>
    private const int ModuleBase = 0x1000;

    /// <summary>
    /// A synthetic mission image on the pattern of VagmRepositionedReadTests: the CTRL header at
    /// file offset 0, a tTOS record whose entry 1 points at <see cref="ModuleBase"/>, and one
    /// delivered 0x6000-byte buffer there holding an RVWS stream header, one VAGB chunk and a
    /// FILL. With <paramref name="stopAtBoundary"/> the next buffer starts with a second RVWS
    /// header, so the read callback's stop (gCompleteModuleBufferRead.c:94-100) ends the read at
    /// the stream boundary.
    /// </summary>
    private static byte[] BuildMission(bool stopAtBoundary)
    {
        var mission = new byte[0x8000];
        BinaryPrimitives.WriteUInt32LittleEndian(mission.AsSpan(0x00), CanmPortraitBank.CtrlTag);
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(0x04), 0x18);
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(0x0C), 1);            // unk44: armed
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(0x14), ModuleBase);   // unk4C
        BinaryPrimitives.WriteUInt32LittleEndian(mission.AsSpan(0x100), CanmPortraitBank.StreamTableTag);
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(0x104), 0x24);
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(0x108), 1);
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(0x11C), 0);           // entry 1 offset
        int block = ModuleBase;
        BinaryPrimitives.WriteUInt32LittleEndian(mission.AsSpan(block), CanmPortraitBank.RvwsHeaderTag);
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(block + 0x04), 0x24);
        int vagb = block + 0x24;
        BinaryPrimitives.WriteUInt32LittleEndian(mission.AsSpan(vagb), CanmPortraitBank.VagbTag);
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(vagb + 0x04), 0x100);
        BinaryPrimitives.WriteUInt16LittleEndian(mission.AsSpan(vagb + 0x14), 1);     // total
        BinaryPrimitives.WriteUInt16LittleEndian(mission.AsSpan(vagb + 0x16), 1);     // index
        BinaryPrimitives.WriteUInt32LittleEndian(mission.AsSpan(vagb + 0x100), CanmPortraitBank.FillTag);
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(vagb + 0x100 + 0x04), 0x14);
        if (stopAtBoundary)
            BinaryPrimitives.WriteUInt32LittleEndian(mission.AsSpan(block + 0x6000), CanmPortraitBank.RvwsHeaderTag);
        return mission;
    }

    private static int CountNodes(ModuleReadBufferNode? head)
    {
        int count = 0;
        for (var node = head; node is not null; node = node.Next) count++;
        return count;
    }

    /// <summary>
    /// The boot supply and the pump through the production entry on a synthetic image: the host
    /// chains four reusable nodes (gInitModuleStream.c:154-168), ServiceChunks submits them into
    /// the pending ring, starts the reads at the request tail's position, the completion callback
    /// advances the shared read position and recycles the second RVWS-headed buffer unparsed, and
    /// the parse list retires back into the reusable list in ring order.
    /// </summary>
    [Fact]
    public void ServiceChunks_DrivesTheRingPumpOverTheSharedReaderWords()
    {
        var mission = BuildMission(stopAtBoundary: true);
        var ring = new ScriptEventRing(() => 0u, () => 0x40);
        var portrait = new PortraitPlayback(ring, mission);
        var read = portrait.ModuleRead;
        var host = portrait.ModuleReadHost;

        // The boot supply: four chained reusable-buffer nodes with read-size data buffers.
        Assert.Equal(4, CountNodes(read.ReusableHead));
        Assert.Equal(0, host.ReadCount);

        var walk = CanmPortraitBank.SelectStream(mission, 1);
        Assert.Equal(ModuleBase, walk.ReadStart);
        Assert.True(walk.StoppedAtBoundary);

        ring.Flags = 0x40;                       // gServiceStreamRequestQueue.c:115
        portrait.StartStream(1);                 // the request latch and read tail (:114-130)
        Assert.Equal(ModuleBase, portrait.ReadPosition);
        portrait.ServiceChunks();

        // Per-frame read start/completion through the production entry: two reads, the stream
        // buffer at 0x1000 and the stopping second-RVWS buffer at 0x7000, each seeked first.
        Assert.Equal(2, host.SeekCount);
        Assert.Equal(2, host.ReadCount);
        Assert.Equal(ModuleBase + 0x6000, host.LastSeekPosition);
        Assert.Equal(ModuleBase + 0x6000, host.LastReadPosition);

        // The shared reader words: the request tail's position stamped the first read, the
        // callback advanced it per transferred buffer, and the delivered walk words agree.
        Assert.Equal((int)Math.Min((long)walk.ReadEnd + CanmPortraitBank.ModuleBlockSize, mission.Length),
            portrait.ReadPosition);
        Assert.Equal(walk.StoppedAtBoundary, portrait.ReadStopped);
        Assert.Equal(1, portrait.ActiveStreamId); // the request tail's unk0C (no VAGM start: no mixer)

        // Recycle and ring order: the second RVWS-headed buffer was recycled unparsed (its node
        // keeps the 0x7000 stamp and the RVWS header word) and the parse list retired the delivered
        // buffer back into the reusable list. The stop left the two unread supply nodes in their
        // pending cells - the scheduler's own semantics (a stopped read leaves the ring as it is;
        // the next request re-stamps them at read start) - and the completion ring drained.
        var recycled = new List<ModuleReadBufferNode>();
        for (var node = read.ReusableHead; node is not null; node = node.Next) recycled.Add(node);
        Assert.Equal(2, recycled.Count);
        Assert.All(recycled, node => Assert.Equal(0, node.Refs));
        Assert.Contains(recycled, node => node.Position == ModuleBase + 0x6000
            && node.HeaderWord == ModuleReadScheduler.RvwsHeaderTag);
        Assert.All(read.CompletedBuffers, cell => Assert.Null(cell));
        Assert.Null(read.PendingBuffers[0]);
        Assert.Null(read.PendingBuffers[1]);
        Assert.NotNull(read.PendingBuffers[2]); // unread supply nodes stay in ring order
        Assert.NotNull(read.PendingBuffers[3]);
        Assert.Null(read.ParseHead);
    }

    /// <summary>
    /// Without a second RVWS header the reads run to the end of the file, whose length is the slot's
    /// terminal word (gOpenCdFileSlot.c, gInitModuleStream.c:189-195): the callback recognizes the
    /// position, sets the stop byte and still delivers the short last buffer
    /// (gCompleteModuleBufferRead.c:77-91).
    /// </summary>
    [Fact]
    public void ServiceChunks_WithoutABoundaryStop_StopsAtTheTerminalPosition()
    {
        var mission = BuildMission(stopAtBoundary: false);
        var ring = new ScriptEventRing(() => 0u, () => 0x40);
        var portrait = new PortraitPlayback(ring, mission);
        var host = portrait.ModuleReadHost;

        var walk = CanmPortraitBank.SelectStream(mission, 1);
        Assert.False(walk.StoppedAtBoundary);

        ring.Flags = 0x40;
        portrait.StartStream(1);
        portrait.ServiceChunks();

        Assert.Equal(2, host.ReadCount); // the stream buffer and the short read at the image end
        Assert.Equal(mission.Length, host.FileSize);
        Assert.Equal(mission.Length, portrait.ModuleRead.EndPosition);
        Assert.Equal(mission.Length, portrait.ReadPosition);
        Assert.True(portrait.ReadStopped);
        // The stop left the two unread supply nodes in their pending cells, as in the boundary
        // case; the two read nodes cycled back into the reusable list.
        Assert.Equal(2, CountNodes(portrait.ModuleRead.ReusableHead));
        Assert.NotNull(portrait.ModuleRead.PendingBuffers[2]);
        Assert.NotNull(portrait.ModuleRead.PendingBuffers[3]);
    }

    /// <summary>
    /// Production reach on the shipped mission: the scene's own PortraitPlayback carries the bound
    /// host adapter and the four-node supply, and one ServiceChunks call on the requested stream
    /// drives the whole read - four reads for M2C stream 3 ([0x1F8000, 0x20A000) stopped at entry
    /// 4's header) - through the real entry, leaving the rings empty and the supply recycled.
    /// </summary>
    [MissionFact(M2C)]
    public void ScenePortrait_ProductionEntryDrivesTheWholeStreamRead()
    {
        string mission = RetailMissions.Find(M2C)!;
        var bytes = File.ReadAllBytes(mission);
        var scene = new LevelScene(mission) { EnableCsacSpawner = true };
        scene.EnableObjectives();
        var portrait = scene.Portrait!;
        var ring = scene.PurchasePads!.VmState.EventRing;
        var read = portrait.ModuleRead;
        var host = portrait.ModuleReadHost;

        Assert.Equal(bytes.Length, host.Image.Length);
        Assert.Equal(4, CountNodes(read.ReusableHead));

        const int streamId = 3;
        var walk = CanmPortraitBank.SelectStream(bytes, streamId);
        Assert.True(walk.StoppedAtBoundary);
        int reads = (walk.ReadEnd - walk.ReadStart) / CanmPortraitBank.ModuleBlockSize + 1;

        ring.Flags = 0x40;
        portrait.StartStream(streamId);
        Assert.Equal(walk.ReadStart, portrait.ReadPosition);
        portrait.ServiceChunks();

        // Every buffer of the read range plus the stopping second-RVWS buffer was seeked and read
        // through the production entry, the last at the boundary header.
        Assert.Equal(reads, host.SeekCount);
        Assert.Equal(reads, host.ReadCount);
        Assert.Equal(walk.ReadEnd, host.LastReadPosition);

        // The shared words agree with the delivered walk model, and the rings drained back into
        // the reusable supply in ring order.
        Assert.Equal((int)Math.Min((long)walk.ReadEnd + CanmPortraitBank.ModuleBlockSize, bytes.Length),
            portrait.ReadPosition);
        Assert.Equal(walk.StoppedAtBoundary, portrait.ReadStopped);
        Assert.Equal(4, CountNodes(read.ReusableHead));
        Assert.All(read.CompletedBuffers, cell => Assert.Null(cell));
        Assert.All(read.PendingBuffers, cell => Assert.Null(cell));
        Assert.Null(read.ParseHead);
    }

    /// <summary>
    /// Every stream of every shipped mission, requested back to back on one playback: the read count,
    /// each read's position and the final reader words follow a plain scan of the file for the second
    /// RVWS-headed 0x6000 buffer (gCompleteModuleBufferRead.c:94-100), the four supply nodes are all
    /// accounted for after each request, and the chunks reach the arms in file order. Streams of five
    /// reads need a recycled buffer.
    /// </summary>
    [MissionFact(M2C)]
    public void EveryShippedStream_LeavesTheWordsOfItsOwnRead()
    {
        int streams = 0, longest = 0;
        foreach (string name in new[]
                 {
                     "PA/CONFT.MIS", "PA/HK.MIS", "PA/JOKE.MIS", "PA/OVMP.MIS", "PA/SLIM.MIS", "CW/LAX1.MIS",
                     "CW/LAX2.MIS", "CW/M1A1.MIS", M2C, "CW/M3A.MIS", "CW/M3B.MIS", "CW/M4A1.MIS", "CW/OV.MIS", "CW/UN.MIS",
                 })
        {
            var bytes = File.ReadAllBytes(RetailMissions.Find(name)!);
            int table = CanmPortraitBank.FindStreamTable(bytes);
            int entries = (BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(table - 8)) - 12) / 12;
            int streamBase = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(0x14));
            var ring = new ScriptEventRing(() => 0u, () => 0x40);
            var portrait = new PortraitPlayback(ring, bytes);
            var read = portrait.ModuleRead;
            Assert.Equal((streamBase, bytes.Length, true), (read.ReadPosition, read.EndPosition, read.StopByte));
            var positions = new List<int>();
            var host = read.ReadFileSlot!;
            read.ReadFileSlot = (slot, node, size, completion) =>
            {
                positions.Add(node.Position);
                host(slot, node, size, completion);
            };
            for (int id = 0; id < entries; id++)
            {
                int start = streamBase + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(table + id * 12 + 4));
                var expected = new List<int>();
                int headers = 0, at = start;
                while (at < bytes.Length && headers < 2)
                {
                    expected.Add(at);
                    if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at)) == CanmPortraitBank.RvwsHeaderTag) headers++;
                    at = Math.Min(at + 0x6000, bytes.Length);
                }
                positions.Clear();
                ring.Flags = 0x40;
                portrait.StartStream(id);
                portrait.ServiceChunks();
                Assert.True(expected.SequenceEqual(positions), $"{name} stream {id}: {string.Join(",", positions)}");
                Assert.Equal((at, true, id), (read.ReadPosition, read.StopByte, read.ActiveStreamId));
                Assert.False(read.Busy);
                Assert.Equal(4, CountNodes(read.ReusableHead) + read.PendingBuffers.Count(n => n is not null));
                Assert.Equal(Math.Min(2, CanmPortraitBank.SelectStream(bytes, id).Chunks
                    .Count(c => c.Kind == CanmPortraitBank.ModuleStreamChunkKind.Canm)), portrait.ChunkCount);
                streams++;
                longest = Math.Max(longest, positions.Count);
            }
        }
        Assert.Equal((1012, 5), (streams, longest));
    }
}
