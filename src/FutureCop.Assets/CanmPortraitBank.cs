using System.Buffers.Binary;

namespace FutureCop.Assets;

/// <summary>
/// One streamed portrait animation bank: a <c>CANM</c> chunk of a mission file. Retail queues up
/// to two of them per portrait (gParseStreamedModuleChunks.c:177-186), and
/// gStepSynchronizedPortrait (<c>func_80029748</c>) uploads frame <c>index</c> from
/// <c>chunk + stride * index + 0x28</c> to VRAM <c>(0x3C0, 0x1CC)</c> through gQueueVramUpload
/// (<c>func_8001BBEC</c>), where gDecodeMdecFrameToVram (<c>func_800861E4</c>) decodes it.
/// </summary>
/// <remarks>
/// Layout, offsets from the chunk tag: <c>+0x16</c> u8 frame count (the <c>length</c> byte
/// func_80029748 and the parser's frame sum read), <c>+0x1A</c> u16 frame stride, frames from
/// <c>+0x28</c>. Each frame is func_800861E4's input: u16 width, u16 height, then the compressed
/// block stream for gMovieDecodeVlcStream (<c>func_80089BBC</c>). On the retail disc only the Crime
/// War missions carry CANM chunks; their frames are 64x48, the HUD panel's size.
/// </remarks>
public sealed class CanmPortraitBank
{
    /// <summary>The chunk tag as it is stored (ASCII reversed on disc).</summary>
    public static readonly uint Tag = ChunkReader.TagValue("CANM");

    /// <summary>Offset of frame 0 from the chunk tag (func_80029748: <c>stride * index + 0x28</c>).</summary>
    public const int FrameDataOffset = 0x28;

    private readonly byte[] _data;

    private CanmPortraitBank(byte[] data, int offset, int frameCount, int stride)
    {
        _data = data;
        Offset = offset;
        FrameCount = frameCount;
        Stride = stride;
    }

    /// <summary>File offset of the chunk tag.</summary>
    public int Offset { get; }

    /// <summary>Frames in this bank (chunk <c>+0x16</c>).</summary>
    public int FrameCount { get; }

    /// <summary>Bytes from one frame to the next (chunk <c>+0x1A</c>).</summary>
    public int Stride { get; }

    /// <summary>The module-stream block size (<c>gParseStreamedModuleChunks.c:71</c> 0x6000-byte frames).</summary>
    public const int ModuleBlockSize = 0x6000;

    /// <summary><c>CTRL</c> top-level stream header (0x4354524C).</summary>
    public static readonly uint CtrlTag = ChunkReader.TagValue("CTRL");

    /// <summary><c>FILL</c> block padding record (0x46494C4C).</summary>
    public static readonly uint FillTag = ChunkReader.TagValue("FILL");

    /// <summary><c>tTOS</c> stream-offset table record (0x74544F53).</summary>
    public static readonly uint StreamTableTag = ChunkReader.TagValue("tTOS");

    /// <summary>
    /// Base offset of the mission's module stream, <c>gParseStreamedModuleChunks</c> state byte
    /// <c>+0x4C</c> (<c>:126-131</c>): the <c>CTRL</c> chunk at file offset 0 writes
    /// <c>*(u32 *)(chunk + 0x14)</c> into it when the initial rate is <c>0xFFFF</c>
    /// (<c>gInitModuleStream.c:172</c>). <c>gServiceStreamRequestQueue.c:125-130</c> then adds a
    /// table entry to that value.
    /// </summary>
    public static int ModuleStreamBase(byte[] mission)
    {
        ArgumentNullException.ThrowIfNull(mission);
        if (mission.Length < 0x18 || BinaryPrimitives.ReadUInt32LittleEndian(mission) != CtrlTag)
            return 0;
        return BinaryPrimitives.ReadInt32LittleEndian(mission.AsSpan(0x14));
    }

    /// <summary>Payload offset of the portrait stream table, or -1 when the mission has none.</summary>
    public static int FindStreamTable(byte[] mission)
    {
        ArgumentNullException.ThrowIfNull(mission);
        for (int p = 0; p + 12 <= mission.Length; p += 4)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(mission.AsSpan(p)) != StreamTableTag) continue;
            int size = BinaryPrimitives.ReadInt32LittleEndian(mission.AsSpan(p + 4));
            int id = BinaryPrimitives.ReadInt32LittleEndian(mission.AsSpan(p + 8));
            if (id == 0 || size < 24 || p + size > mission.Length) continue;
            return p + 12;                                              // func_80019C38: p + 0xC
        }
        return -1;
    }

    /// <summary>
    /// Selects the <c>CANM</c> chunks of the requested module stream id: the read start of
    /// <c>gServiceStreamRequestQueue.c:125-130</c> (<c>state-&gt;unk4C + table[id].unk04</c>) followed by
    /// the block/chunk walk of <c>gParseStreamedModuleChunks.c</c> that queues at most two <c>CANM</c>
    /// chunks (<c>:177-186</c>) and stops a block at <c>FILL</c> (<c>:188-190</c>).
    /// </summary>
    public static IReadOnlyList<CanmPortraitBank> SelectStream(byte[] mission, int streamId)
    {
        ArgumentNullException.ThrowIfNull(mission);
        int table = FindStreamTable(mission);
        if (table < 0 || streamId < 0) return Array.Empty<CanmPortraitBank>();
        int entry = table + streamId * 12;
        if (entry + 12 > mission.Length) return Array.Empty<CanmPortraitBank>();
        int start = ModuleStreamBase(mission) + BinaryPrimitives.ReadInt32LittleEndian(mission.AsSpan(entry + 4));
        if (start < 0 || start >= mission.Length) return Array.Empty<CanmPortraitBank>();
        var banks = new List<CanmPortraitBank>(2);
        for (int block = start; block < mission.Length && banks.Count < 2; block += ModuleBlockSize)
        {
            int blockEnd = Math.Min(block + ModuleBlockSize, mission.Length);
            for (int pos = 0; block + pos + 0x14 <= blockEnd && banks.Count < 2;)
            {
                int p = block + pos;
                uint tag = BinaryPrimitives.ReadUInt32LittleEndian(mission.AsSpan(p));
                int size = BinaryPrimitives.ReadInt32LittleEndian(mission.AsSpan(p + 4));
                if (size < 0x14 || p + size > blockEnd) break;
                if (tag == FillTag) break;                          // :188-190 state->limit
                if (tag == Tag)
                {
                    int count = mission[p + 0x16];
                    int stride = BinaryPrimitives.ReadUInt16LittleEndian(mission.AsSpan(p + 0x1A));
                    if (count != 0 && stride >= 4 && size == FrameDataOffset + count * stride
                        && size <= mission.Length - p)
                        banks.Add(new CanmPortraitBank(mission, p, count, stride));
                }
                pos += size;                                        // :193 file->pos += size
            }
        }
        return banks;
    }

    /// <summary>Finds every CANM chunk of a mission image, in file order.</summary>
    public static IReadOnlyList<CanmPortraitBank> FindAll(byte[] mission)
    {
        ArgumentNullException.ThrowIfNull(mission);
        var banks = new List<CanmPortraitBank>();
        for (int p = 0; p + FrameDataOffset + 4 <= mission.Length; p += 4)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(mission.AsSpan(p)) != Tag) continue;
            int length = BinaryPrimitives.ReadInt32LittleEndian(mission.AsSpan(p + 4));
            int count = mission[p + 0x16];
            int stride = BinaryPrimitives.ReadUInt16LittleEndian(mission.AsSpan(p + 0x1A));
            if (count == 0 || stride < 4 || length != FrameDataOffset + count * stride || length > mission.Length - p)
                continue;
            banks.Add(new CanmPortraitBank(mission, p, count, stride));
        }
        return banks;
    }

    /// <summary>The raw func_800861E4 input of frame <paramref name="index"/> (width, height, stream).</summary>
    public ReadOnlySpan<byte> FrameBytes(int index)
    {
        if ((uint)index >= (uint)FrameCount) throw new ArgumentOutOfRangeException(nameof(index));
        return _data.AsSpan(Offset + FrameDataOffset + Stride * index, Stride);
    }

    /// <summary>
    /// Decodes frame <paramref name="index"/> the way func_800861E4 does on its static-buffer path:
    /// the default VLC tables (func_80089A88 with D_8009C560), the block stream decode and the MDEC
    /// reconstruction.
    /// </summary>
    public MdecFrame DecodeFrame(int index, WveVlcTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var frame = FrameBytes(index);
        int width = BinaryPrimitives.ReadUInt16LittleEndian(frame);
        int height = BinaryPrimitives.ReadUInt16LittleEndian(frame[2..]);
        // The bit reservoir refills one word ahead (WveVideoFrame.ReadAheadBytes); the next frame or
        // the following chunk supplies those bytes in retail, zeros stand in for them here.
        var words = new ushort[(frame.Length - 4) / 2 + WveVideoFrame.ReadAheadBytes / 2];
        for (int i = 0; i < (frame.Length - 4) / 2; i++)
            words[i] = BinaryPrimitives.ReadUInt16LittleEndian(frame[(4 + i * 2)..]);
        return MdecFrameDecoder.DecodeDecoderOutput(WveBlockDecoder.Decode(table, words), width, height);
    }

    /// <summary>VRAM destination of every portrait frame (func_80029748: gQueueVramUpload(.., 0x3C0, 0x1CC, 0)).</summary>
    public const int VramX = 0x3C0;

    /// <summary>VRAM destination row; tpage <c>0x11F</c> at <c>v = 0xCC</c> addresses it.</summary>
    public const int VramY = 0x1CC;

    /// <summary>
    /// Decodes frame <paramref name="index"/> and loads it at <see cref="VramX"/>, <see cref="VramY"/>,
    /// the upload the drained ring entry performs (func_8001B4A8 -> func_800861E4 with mode 0).
    /// </summary>
    /// <remarks>
    /// Mode 0 selects gMovieSetScaleMode(0), so gStripScaleEnable = 2 reaches gMdecStartDecode
    /// (func_80095FF4): bit 0 clear sets command bit 27 (15-bit output) and bit 1 sets command bit 25,
    /// the mask bit, on every pixel. The texels are therefore never the transparent 0x0000. The
    /// 5-bit components are the top bits of the port's MDEC model output.
    /// </remarks>
    public void UploadFrame(Vram vram, int index, WveVlcTable table) =>
        UploadFrame(vram, index, table, VramX, VramY);

    /// <summary>
    /// The same upload at the destination rectangle the drained ring entry carries
    /// (gSubmitRenderFrame hands the entry's <c>unkC</c>/<c>unk10</c> to func_800861E4).
    /// </summary>
    public void UploadFrame(Vram vram, int index, WveVlcTable table, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(vram);
        var frame = DecodeFrame(index, table);
        var cells = new byte[frame.Width * frame.Height * 2];
        for (int i = 0; i < frame.Width * frame.Height; i++)
        {
            int argb = frame.Argb[i];
            int r = (argb >> 16) & 0xFF, g = (argb >> 8) & 0xFF, b = argb & 0xFF;
            ushort texel = (ushort)(0x8000 | ((b >> 3) << 10) | ((g >> 3) << 5) | (r >> 3));
            BinaryPrimitives.WriteUInt16LittleEndian(cells.AsSpan(i * 2), texel);
        }
        vram.LoadRect(x, y, frame.Width, frame.Height, cells);
    }
}
