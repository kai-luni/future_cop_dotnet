using System.Buffers.Binary;
using FutureCop.Assets;

namespace FutureCop.View;

/// <summary>
/// D_8009F77C, the animated sprite descriptor table that gDrawMapCellNode reads for nodes with a
/// negative slot marker (gDrawMapCellNode.c:190-193,279-282). Ported from the level's Cpyr atlas
/// loader gLoadTextureChunksToVram (func_8005A414, gLoadTextureChunksToVram.c:100-159), which also
/// uploads the atlas CLUT rows and its 4-bit pixel block into VRAM, and from
/// gBuildSpriteDescTable (func_8005A2BC, gBuildSpriteDescTable.c:68-113), which builds the 12-byte
/// records and stamps each 8-byte frame record in place.
/// </summary>
/// <remarks>
/// Every shipped level MIS carries exactly one Cpyr record (SHOC header at offset 0x50A40, record
/// tag at 0x50A58); CW/FE.MIS carries none. A record is (count byte +0, shift byte +1, frame
/// pointer +8); the shift is gCountTrailingZeros (func_800195F0, gCountTrailingZeros.c:35-64) of
/// the block's byte 3. Each frame record is (u0, v0, b2, b3, width, height, texture id + 0x80,
/// (col &lt;&lt; 6) | row of its CLUT line), the last two bytes as gBuildSpriteDescTable.c:89-108
/// stamps them.
/// </remarks>
public sealed class SpriteDescriptorTable
{
    /// <summary>One 12-byte D_8009F77C record (gBuildSpriteDescTable.c:4-14,84-88).</summary>
    /// <param name="Count">+0: the frame count (block byte 2).</param>
    /// <param name="Shift">+1: gCountTrailingZeros of block byte 3.</param>
    /// <param name="Frames">+8: the stamped 8-byte frame records, Count * 8 bytes.</param>
    public sealed record Record(byte Count, byte Shift, byte[] Frames)
    {
        /// <summary>The heap bytes around the block, as <see cref="FromPayload"/> lays them out.</summary>
        internal byte[]? Heap { get; init; }

        /// <summary>The offset of the +8 frame pointer in <see cref="Heap"/>.</summary>
        internal int FrameBase { get; init; }

        /// <summary>
        /// The byte at the +8 frame pointer plus <paramref name="offset"/>. gDrawMapCellNode.c:192,281
        /// takes the truncating remainder of a signed quotient, so a negative period on a record with
        /// several frames selects frame -(Count - 1)..0 and reads in front of the frame records: the
        /// block's own 8-byte head at frame -1, then the preceding allocations.
        /// </summary>
        /// <remarks>
        /// Bytes the disc does not determine read 0: head bytes 6/7, which no code writes, the pointer
        /// words of the D_8009F7D8 table, and anything before that table.
        /// </remarks>
        internal byte FrameByte(int offset)
        {
            if (Heap is not { } heap)
                return (uint)offset < (uint)Frames.Length ? Frames[offset] : (byte)0;
            int at = FrameBase + offset;
            return (uint)at < (uint)heap.Length ? heap[at] : (byte)0;
        }
    }

    /// <summary>The VRAM column the atlas pixels and CLUT rows start at (gLoadTextureChunksToVram.c:129-148).</summary>
    public const int VramX = 0x140;
    /// <summary>The VRAM row of the first atlas CLUT line (gLoadTextureChunksToVram.c:130).</summary>
    public const int ClutRow = 0x1E0;

    private readonly Record[] _records;

    /// <summary>A table over already-built records (record i at D_8009F77C + 4 + i * 12).</summary>
    public SpriteDescriptorTable(IReadOnlyList<Record> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        _records = records.ToArray();
    }

    /// <summary>The record count (the header word at +0 of the allocation, gBuildSpriteDescTable.c:81).</summary>
    public int Count => _records.Length;

    /// <summary>Record <paramref name="index"/>, i.e. D_8009F77C + 4 + index * 12.</summary>
    public Record this[int index] => _records[index];

    /// <summary>
    /// Finds the level's Cpyr record (a streamed SHOC/SHDR record like the Cbmp ones), uploads it
    /// into <paramref name="vram"/> and returns the table, or null when the archive has no Cpyr
    /// record or the record has no entries (gLoadTextureChunksToVram.c:103-105,155-156 frees and leaves
    /// D_8009F77C untouched).
    /// </summary>
    public static SpriteDescriptorTable? Load(byte[] mis, Vram vram)
    {
        ArgumentNullException.ThrowIfNull(mis);
        ArgumentNullException.ThrowIfNull(vram);
        uint cpyrTag = ChunkReader.TagValue("Cpyr");
        uint shocTag = ChunkReader.TagValue("SHOC");
        uint shdrTag = ChunkReader.TagValue("SHDR");
        for (int p = 24; p + 12 <= mis.Length; p += 4)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(mis.AsSpan(p)) != cpyrTag)
                continue;
            if (BinaryPrimitives.ReadUInt32LittleEndian(mis.AsSpan(p - 24)) != shocTag ||
                BinaryPrimitives.ReadUInt32LittleEndian(mis.AsSpan(p - 8)) != shdrTag)
                continue;
            int payloadSize = BinaryPrimitives.ReadInt32LittleEndian(mis.AsSpan(p + 8));
            var payload = MisFile.ReassembleStreamedPayload(mis, p - 24, payloadSize);
            if (payload is null)
                continue;
            return FromPayload(payload, vram);
        }
        return null;
    }

    /// <summary>
    /// gLoadTextureChunksToVram (gLoadTextureChunksToVram.c:100-159) followed by
    /// gBuildSpriteDescTable (gBuildSpriteDescTable.c:68-113) on one reassembled Cpyr payload.
    /// </summary>
    public static SpriteDescriptorTable? FromPayload(byte[] payload, Vram vram)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(vram);
        // :100-105: header->count at +8; an empty atlas frees everything and keeps the old table.
        int count = BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(8));
        if (count <= 0)
            return null;

        // :109-120: each block = 4 head bytes copied from p, then p[2] * 8 frame bytes from p + 4;
        // p advances by size + 4. Block bytes 4/5 are written below, 6/7 stay unset (never read).
        var blocks = new byte[count][];
        int p = 0xC;
        for (int i = 0; i < count; i++)
        {
            int size = payload[p + 2] * 8;
            var block = new byte[size + 8];
            payload.AsSpan(p, 4).CopyTo(block);
            payload.AsSpan(p + 4, size).CopyTo(block.AsSpan(8));
            blocks[i] = block;
            p += size + 4;
        }

        // :122-142: skip the next chunk header, then upload one 16 x 1 CLUT line (0x20 bytes) per
        // frame into a 0x40-wide field at (0x140, 0x1E0), storing each block's start cursor.
        p += 8;
        int x = 0, y = 0;
        for (int i = 0; i < count; i++)
        {
            blocks[i][4] = (byte)x;
            blocks[i][5] = (byte)y;
            for (int j = 0; j < blocks[i][2]; j++)
            {
                vram.LoadRect(x + VramX, y + ClutRow, 0x10, 1, payload.AsSpan(p, 0x20));
                x += 0x10;
                p += 0x20;
                if (x == 0x40)
                {
                    x = 0;
                    y++;
                }
            }
        }

        // :144-149: the 0x40 x 0x1E0 pixel block at (0x140, 0), read from p + 8.
        vram.LoadRect(VramX, 0, 0x40, 0x1E0, payload.AsSpan(p + 8, 0x40 * 0x1E0 * 2));

        // gAllocMemory.c:132-146 (tag 2) serves the pointer table (:108) and then the blocks (:116)
        // upwards from one free range, each behind its size word ((size + 7) & ~3).
        int heapSize = HeapBlockSize(count * 4);
        for (int i = 0; i < count; i++)
            heapSize += HeapBlockSize(blocks[i].Length);
        var heap = new byte[heapSize];
        BinaryPrimitives.WriteInt32LittleEndian(heap, HeapBlockSize(count * 4));
        int heapAt = HeapBlockSize(count * 4);

        // gBuildSpriteDescTable.c:81-110: one record per block, stamping the frame records.
        var records = new Record[count];
        for (int i = 0; i < count; i++)
        {
            byte[] block = blocks[i];
            byte frameCount = block[2];
            byte shift = (byte)CountTrailingZeros(block[3]);
            int row = block[5];
            int col = block[4] >> 4;
            var frames = new byte[frameCount * 8];
            block.AsSpan(8, frames.Length).CopyTo(frames);
            for (int j = 0; j < frameCount; j++)
            {
                frames[j * 8 + 6] = unchecked((byte)(frames[j * 8 + 6] + 0x80)); // bytes[0xE] += 0x80
                frames[j * 8 + 7] = unchecked((byte)((col << 6) | row));         // bytes[0xF]
                col++;
                if (col == 4)
                {
                    col = 0;
                    row++;
                }
            }
            int blockSize = HeapBlockSize(block.Length);
            BinaryPrimitives.WriteInt32LittleEndian(heap.AsSpan(heapAt), blockSize);
            block.AsSpan(0, 8).CopyTo(heap.AsSpan(heapAt + 4));
            frames.CopyTo(heap.AsSpan(heapAt + 12));
            records[i] = new Record(frameCount, shift, frames) { Heap = heap, FrameBase = heapAt + 12 };
            heapAt += blockSize;
        }
        return new SpriteDescriptorTable(records);
    }

    // gAllocMemory.c:133-134,144: the bytes one tag-2 allocation takes, its leading size word included.
    private static int HeapBlockSize(int size) => (size + 7) & ~3;

    /// <summary>gCountTrailingZeros (func_800195F0, gCountTrailingZeros.c:35-64); 32 for zero.</summary>
    public static int CountTrailingZeros(uint value)
    {
        int count = 32;
        if ((value << 16) != 0) { value <<= 16; count = 16; }
        if ((value << 8) != 0) { value <<= 8; count -= 8; }
        if ((value << 4) != 0) { value <<= 4; count -= 4; }
        if ((value << 2) != 0) { value <<= 2; count -= 2; }
        if ((value << 1) != 0) { value <<= 1; count -= 1; }
        if (value != 0) count -= 1;
        return count;
    }
}
