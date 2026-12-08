using System.Buffers.Binary;

namespace FutureCop.Assets;

/// <summary>
/// One <c>ScTA</c> map tile animation record (<c>struct AnimEntry</c> in
/// <c>src/game/gpu-2d-hud/gStepMapTileAnimations.c</c> and <c>struct Entry</c> in
/// <c>src/game/memory-resources/gParseMapSectionChunks.c</c>).
/// </summary>
public sealed class ScTaAnimationEntry
{
    public ScTaAnimationEntry(
        byte max,
        byte cur,
        byte type,
        byte flags,
        short rate,
        short timer,
        byte[] sourceData,
        int sourceOffset,
        byte[] destinationData,
        int destinationOffset)
    {
        ArgumentNullException.ThrowIfNull(sourceData);
        ArgumentNullException.ThrowIfNull(destinationData);
        Max = max;
        Cur = cur;
        Type = type;
        Flags = flags;
        Rate = rate;
        Timer = timer;
        SourceData = sourceData;
        SourceOffset = sourceOffset;
        DestinationData = destinationData;
        DestinationOffset = destinationOffset;
    }

    /// <summary>Frame count (<c>e-&gt;max</c>, entry +0x00).</summary>
    public byte Max { get; }

    /// <summary>Current frame index (<c>e-&gt;cur</c>, entry +0x01).</summary>
    public byte Cur { get; set; }

    /// <summary>Animation mode (<c>e-&gt;type</c> / <c>kind</c>, entry +0x02): 0..3 timer modes, &gt;= 16 trig modes.</summary>
    public byte Type { get; }

    /// <summary>Entry flags (<c>e-&gt;flags</c>, entry +0x03): bit 0 = 4 halfwords, bit 1 = reverse, bit 2 = frozen.</summary>
    public byte Flags { get; set; }

    /// <summary>Tick rate or trig phase step (<c>e-&gt;rate</c> / <c>value</c>, entry +0x04).</summary>
    public short Rate { get; }

    /// <summary>Countdown timer or trig phase angle (<c>e-&gt;timer</c>, entry +0x06).</summary>
    public short Timer { get; set; }

    /// <summary>Buffer holding the relocated source frames.</summary>
    public byte[] SourceData { get; }

    /// <summary>Relocated byte offset of frame 0 in <see cref="SourceData"/> (<c>base + p</c>).</summary>
    public int SourceOffset { get; }

    /// <summary>Buffer holding the relocated destination UV words.</summary>
    public byte[] DestinationData { get; }

    /// <summary>Relocated byte offset in <see cref="DestinationData"/> (<c>section-&gt;c + q</c>).</summary>
    public int DestinationOffset { get; }

    /// <summary>Reads 16-bit halfword <paramref name="wordIndex"/> from the relocated destination.</summary>
    public ushort DestinationWord(int wordIndex) =>
        BinaryPrimitives.ReadUInt16LittleEndian(DestinationData.AsSpan(DestinationOffset + wordIndex * 2));

    /// <summary>Reads 16-bit halfword <paramref name="wordIndex"/> from source frame <paramref name="frame"/>.</summary>
    public ushort SourceFrameWord(int frame, int wordIndex)
    {
        int stride = (Flags & 1) != 0 ? 8 : 6;
        return BinaryPrimitives.ReadUInt16LittleEndian(SourceData.AsSpan(SourceOffset + frame * stride + wordIndex * 2));
    }

    /// <summary>Advances one <c>AnimEntry</c> by <paramref name="dt"/> ticks (<c>gStepMapTileAnimations.c:68-153</c>).</summary>
    public void Step(int dt, Func<uint> nextRandom)
    {
        ArgumentNullException.ThrowIfNull(nextRandom);
        byte flags = Flags;
        if ((flags & 4) != 0) return;

        bool changed = false;
        if (Type < 16)
        {
            // gStepMapTileAnimations.c:75-80: reads timer and rate as u16 before arithmetic, stores s16.
            int t = (ushort)Timer - dt;
            Timer = (short)t;
            if ((short)t <= 0)
            {
                changed = true;
                int r = (ushort)Rate;
                Timer = (short)(t + r);
                switch (Type)
                {
                    case 0:
                        Cur = unchecked((byte)(Cur + 1));
                        if (Cur == Max) Cur = 0;
                        break;
                    case 1:
                        if (Cur == 0) Cur = Max;
                        Cur = unchecked((byte)(Cur - 1));
                        break;
                    case 2:
                        if ((flags & 2) != 0)
                        {
                            if (Cur == 0)
                            {
                                Cur = unchecked((byte)(Cur + 1));
                                Flags = (byte)(flags ^ 2);
                            }
                            else
                            {
                                Cur = unchecked((byte)(Cur - 1));
                            }
                        }
                        else
                        {
                            Cur = unchecked((byte)(Cur + 1));
                            if (Cur == Max)
                            {
                                Cur = unchecked((byte)(Max - 2));
                                Flags = (byte)(flags ^ 2);
                            }
                        }
                        break;
                    case 3:
                        if (Max > 0)
                            Cur = (byte)(nextRandom() % Max);
                        break;
                }
            }
        }
        else
        {
            // gStepMapTileAnimations.c:116-136: phase += (dt * rate) >> 3, wrapped to 0x7FFF.
            int m = (dt * Rate) >> 3;
            int angle = (Timer + m) & 0x7FFF;
            Timer = (short)angle;
            int val = Type == 0x11
                ? RetailAngles.SinCos(angle >> 3).Sin
                : RetailAngles.SinCos((angle & 0x3FFF) >> 3).Cos;
            val += 0x10000;
            val = (val * Max) >> 17;
            if (val >= Max) val = Max - 1;
            if (val != Cur)
            {
                Cur = (byte)val;
                changed = true;
            }
        }

        if (!changed) return;

        // gStepMapTileAnimations.c:139-152: bit 0 selects 8-byte (4 u16) vs 6-byte (3 u16) frames.
        int off = (flags & 1) != 0 ? Cur << 3 : Cur * 6;
        int words = (flags & 1) != 0 ? 4 : 3;
        Buffer.BlockCopy(SourceData, SourceOffset + off, DestinationData, DestinationOffset, words * 2);
    }
}

/// <summary>
/// One <c>ScTA</c> chunk node linked onto <c>gMapTileAnimList</c> (<c>D_8009FA04</c>).
/// </summary>
public sealed class ScTaAnimationChunk
{
    public ScTaAnimationChunk(int sectionId, int chunkOffset, int chunkSize, IReadOnlyList<ScTaAnimationEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        SectionId = sectionId;
        ChunkOffset = chunkOffset;
        ChunkSize = chunkSize;
        Entries = entries;
    }

    public int SectionId { get; }
    public int ChunkOffset { get; }
    public int ChunkSize { get; }
    public int Count => Entries.Count;
    public IReadOnlyList<ScTaAnimationEntry> Entries { get; }
    public ScTaAnimationChunk? Next { get; internal set; }
}

/// <summary>
/// Retail <c>gMapTileAnimList</c> (<c>D_8009FA04</c>): singly-linked list of <c>ScTA</c> chunks
/// prepended in load order by <c>gParseMapSectionChunks</c> (<c>func_800639D4</c>) and walked
/// head-to-tail by <c>gStepMapTileAnimations</c> (<c>func_80063568</c>).
/// </summary>
public sealed class ScTaMapTileAnimationList
{
    public ScTaAnimationChunk? Head { get; private set; }
    public int ChunkCount { get; private set; }
    public int EntryCount { get; private set; }

    public IEnumerable<ScTaAnimationChunk> Chunks
    {
        get
        {
            for (var node = Head; node != null; node = node.Next)
                yield return node;
        }
    }

    public IReadOnlyList<ScTaAnimationEntry> EntriesForSection(int sectionId)
    {
        var list = new List<ScTaAnimationEntry>();
        for (var node = Head; node != null; node = node.Next)
        {
            if (node.SectionId == sectionId)
                list.AddRange(node.Entries);
        }
        return list;
    }

    public void Prepend(ScTaAnimationChunk chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        chunk.Next = Head;
        Head = chunk;
        ChunkCount++;
        EntryCount += chunk.Count;
    }

    public ScTaAnimationChunk ParseAndPrepend(int sectionId, byte[] data, int chunkOffset, int chunkSize, int sectionUvOffset)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (chunkOffset < 0 || chunkOffset + 12 > data.Length)
            throw new InvalidDataException($"Ctil {sectionId}: ScTA chunk header at 0x{chunkOffset:X} is truncated");
        if (chunkSize < 12 || chunkOffset + chunkSize > data.Length)
            throw new InvalidDataException($"Ctil {sectionId}: ScTA chunk size {chunkSize} at 0x{chunkOffset:X} is out of bounds");

        int rawCount = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(chunkOffset + 8));
        int count = rawCount > 0 ? rawCount : 0;
        long entriesEnd = chunkOffset + 12L + count * 16L;
        if (entriesEnd > chunkOffset + chunkSize)
            throw new InvalidDataException($"Ctil {sectionId}: ScTA entry count {count} exceeds chunk size {chunkSize}");

        int baseOffset = (int)entriesEnd;
        var entries = count == 0 ? Array.Empty<ScTaAnimationEntry>() : new ScTaAnimationEntry[count];
        for (int i = 0; i < count; i++)
        {
            int eo = chunkOffset + 12 + i * 16;
            byte max = data[eo + 0];
            byte cur = data[eo + 1];
            byte kind = data[eo + 2];
            byte flags = data[eo + 3];
            short rate = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(eo + 4));
            short timer = BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(eo + 6));
            uint rawP = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(eo + 8));
            uint rawQ = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(eo + 12));

            int srcOffset = checked((int)(baseOffset + (long)rawP));
            int dstOffset = checked((int)(sectionUvOffset + (long)rawQ));
            if (kind >= 16)
            {
                int denom = rate * max;
                if (denom == 0)
                    throw new InvalidDataException($"Ctil {sectionId}: ScTA entry {i} has zero period (rate={rate}, max={max})");
                rate = unchecked((short)(0x20000 / denom));
            }
            entries[i] = new ScTaAnimationEntry(max, cur, kind, flags, rate, timer, data, srcOffset, data, dstOffset);
        }

        var chunk = new ScTaAnimationChunk(sectionId, chunkOffset, chunkSize, entries);
        Prepend(chunk);
        return chunk;
    }

    public void Step(int dt, Func<uint> nextRandom)
    {
        ArgumentNullException.ThrowIfNull(nextRandom);
        for (var node = Head; node != null; node = node.Next)
        {
            var entries = node.Entries;
            for (int i = 0; i < entries.Count; i++)
                entries[i].Step(dt, nextRandom);
        }
    }
}
