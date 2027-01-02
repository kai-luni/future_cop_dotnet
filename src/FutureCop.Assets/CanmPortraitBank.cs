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

    /// <summary><c>VAGB</c> SPU-upload chunk tag as stored (ASCII reversed on disc).</summary>
    public static readonly uint VagbTag = ChunkReader.TagValue("VAGB");

    /// <summary><c>VAGM</c> streamed-audio chunk tag as stored (ASCII reversed on disc).</summary>
    public static readonly uint VagmTag = ChunkReader.TagValue("VAGM");

    /// <summary>
    /// The <c>RVWS</c> stream-header word as the read callback compares it
    /// (<c>gCompleteModuleBufferRead.c</c>, <c>func_80028918</c>: <c>0x53575652</c>). Unlike the chunk
    /// tags the header stores its ASCII unreversed, so this is the little-endian word of the literal
    /// bytes <c>RVWS</c>, not <see cref="ChunkReader.TagValue"/> of the name.
    /// </summary>
    public const uint RvwsHeaderTag = 0x53575652;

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
    /// One chunk the module parser meets in a requested stream's read range, in file order.
    /// </summary>
    /// <param name="Kind">The parser arm the chunk takes (<c>gParseStreamedModuleChunks.c</c>).</param>
    /// <param name="Offset">File offset of the chunk tag.</param>
    /// <param name="Size">The chunk's size word (<c>+0x04</c>).</param>
    /// <param name="Index">The block index word (<c>+0x16</c>) of a <c>VAGB</c>/<c>VAGM</c> chunk.</param>
    /// <param name="Total">The block total word (<c>+0x14</c>) of a <c>VAGB</c>/<c>VAGM</c> chunk.</param>
    /// <param name="Portrait">The decoded bank for a <c>CANM</c> chunk, null otherwise.</param>
    public readonly record struct ModuleStreamChunk(
        ModuleStreamChunkKind Kind, int Offset, int Size, int Index, int Total, CanmPortraitBank? Portrait);

    /// <summary>The parser arms of <c>gParseStreamedModuleChunks.c</c> the walk can meet.</summary>
    public enum ModuleStreamChunkKind
    {
        /// <summary><c>CANM</c> portrait animation chunk (<c>:177-186</c>).</summary>
        Canm,
        /// <summary><c>VAGB</c> SPU-upload audio chunk (<c>:158-173</c>).</summary>
        Vagb,
        /// <summary><c>VAGM</c> streamed-audio chunk (<c>:134-155</c>).</summary>
        Vagm,
    }

    /// <summary>
    /// The chunks of one requested module stream: the read range the original read callback delivers
    /// (<c>gCompleteModuleBufferRead</c>, <c>func_80028918</c>) and the chunks the parser meets in it,
    /// in file order.
    /// </summary>
    public sealed class ModuleStreamChunks
    {
        internal ModuleStreamChunks(int readStart, int readEnd, bool stoppedAtBoundary,
            IReadOnlyList<ModuleStreamChunk> chunks)
        {
            ReadStart = readStart;
            ReadEnd = readEnd;
            StoppedAtBoundary = stoppedAtBoundary;
            Chunks = chunks;
        }

        /// <summary>No stream table or no such entry: <see cref="ReadStart"/> is -1.</summary>
        public static readonly ModuleStreamChunks Empty = new(-1, -1, false, Array.Empty<ModuleStreamChunk>());

        /// <summary>File offset the request's read starts at, or -1 when the stream does not resolve.</summary>
        public int ReadStart { get; }

        /// <summary>First file offset after the last delivered 0x6000-byte buffer.</summary>
        public int ReadEnd { get; }

        /// <summary>
        /// True when the read callback's <c>RVWS</c> stop ended the read at a stream boundary: the
        /// first buffer whose first word is the <c>RVWS</c> header is the stream's own and is parsed,
        /// the next one stops the read and is recycled unparsed (<c>gCompleteModuleBufferRead.c</c>;
        /// the request tail of <c>gServiceStreamRequestQueue.c</c> clears the seen byte
        /// <c>state-&gt;unk3C</c> and sets <c>state-&gt;unk0C</c> to the id, so the stop check runs).
        /// </summary>
        public bool StoppedAtBoundary { get; }

        /// <summary>The chunks the parser meets in the delivered buffers, in file order.</summary>
        public IReadOnlyList<ModuleStreamChunk> Chunks { get; }
    }

    /// <summary>
    /// The read start of a requested stream id: <c>state-&gt;unk4C + table[id].unk04</c>
    /// (<c>gServiceStreamRequestQueue.c:125-130</c>), or -1 when the mission has no stream table or
    /// the id does not resolve.
    /// </summary>
    public static int StreamReadStart(byte[] mission, int streamId)
    {
        ArgumentNullException.ThrowIfNull(mission);
        int table = FindStreamTable(mission);
        if (table < 0 || streamId < 0) return -1;
        int entry = table + streamId * 12;
        if (entry + 12 > mission.Length) return -1;
        int start = ModuleStreamBase(mission) + BinaryPrimitives.ReadInt32LittleEndian(mission.AsSpan(entry + 4));
        return start < 0 || start >= mission.Length ? -1 : start;
    }

    /// <summary>
    /// The requested module stream's read range and chunks. The read starts at
    /// <see cref="StreamReadStart"/> and advances one <see cref="ModuleBlockSize"/> buffer at a time
    /// (<c>gInitModuleStream.c</c>: <c>state-&gt;unk1C = 0x6000</c>); the read callback
    /// (<c>gCompleteModuleBufferRead</c>, <c>func_80028918</c>) stops it at the second buffer whose
    /// first word is the <c>RVWS</c> header - the first is the stream's own header and is parsed, the
    /// second belongs to the next stream and is recycled unparsed. Each delivered buffer is parsed
    /// from offset 0 (<c>gRetireParsedModuleBuffer.c</c> clears the node's parse position): chunks
    /// advance by their size word (<c>gParseStreamedModuleChunks.c:193</c>), a <c>FILL</c> chunk ends
    /// the buffer (<c>:188-190</c>, <c>file-&gt;pos = state-&gt;limit</c>) and unrecognized tags -
    /// including the <c>RVWS</c> header itself - are skipped by their size.
    /// </summary>
    public static ModuleStreamChunks SelectStream(byte[] mission, int streamId)
    {
        ArgumentNullException.ThrowIfNull(mission);
        int start = StreamReadStart(mission, streamId);
        if (start < 0) return ModuleStreamChunks.Empty;
        var chunks = new List<ModuleStreamChunk>();
        int block = start;
        int end = start;
        bool seenHeader = false;
        bool stopped = false;
        while (block + 4 <= mission.Length)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(mission.AsSpan(block)) == RvwsHeaderTag)
            {
                if (seenHeader) { stopped = true; break; }
                seenHeader = true;
            }
            end = Math.Min(block + ModuleBlockSize, mission.Length);
            for (int pos = block; pos + 0x14 <= end;)
            {
                uint tag = BinaryPrimitives.ReadUInt32LittleEndian(mission.AsSpan(pos));
                int size = BinaryPrimitives.ReadInt32LittleEndian(mission.AsSpan(pos + 4));
                if (size < 0x14 || pos + size > end) break;
                if (tag == FillTag) break;                          // :188-190 state->limit
                if (tag == Tag)
                {
                    int count = mission[pos + 0x16];
                    int stride = BinaryPrimitives.ReadUInt16LittleEndian(mission.AsSpan(pos + 0x1A));
                    if (count != 0 && stride >= 4 && size == FrameDataOffset + count * stride
                        && size <= mission.Length - pos)
                        chunks.Add(new ModuleStreamChunk(ModuleStreamChunkKind.Canm, pos, size, 0, 0,
                            new CanmPortraitBank(mission, pos, count, stride)));
                }
                else if (tag == VagbTag || tag == VagmTag)
                {
                    chunks.Add(new ModuleStreamChunk(
                        tag == VagbTag ? ModuleStreamChunkKind.Vagb : ModuleStreamChunkKind.Vagm,
                        pos, size,
                        BinaryPrimitives.ReadUInt16LittleEndian(mission.AsSpan(pos + 0x16)),
                        BinaryPrimitives.ReadUInt16LittleEndian(mission.AsSpan(pos + 0x14)),
                        null));
                }
                pos += size;                                        // :193 file->pos += size
            }
            block += ModuleBlockSize;
        }
        return new ModuleStreamChunks(start, end, stopped, chunks);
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
