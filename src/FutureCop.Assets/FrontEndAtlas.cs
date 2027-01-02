using System.Buffers.Binary;

namespace FutureCop.Assets;

/// <summary>
/// The 2D sprite atlas of the front end: the <c>Ctin</c> table <c>D_8009F45C</c>
/// (<c>gValidateAtlasSpriteId</c>, <c>func_800825AC</c>) and the VRAM blocks of the <c>Ctdt</c> record
/// (<c>gLoadCtdtImages</c>, <c>func_800824CC</c>), both streamed in <c>CW/FE.MIS</c>.
/// </summary>
public sealed class FrontEndAtlas
{
    private const uint Magic = 0x35BFBC73;
    private const int HeaderBytes = 8, EntryBytes = 12, BlockBytes = 8;

    /// <summary>One table entry (gDrawAtlasSprite.c:4-20).</summary>
    public readonly record struct Entry(ushort Texpage, byte U, byte V, int Width, int Height, ushort Clut);

    private FrontEndAtlas(Entry[] entries, Vram vram)
    {
        Entries = entries;
        Vram = vram;
    }

    public IReadOnlyList<Entry> Entries { get; }

    /// <summary>A VRAM of its own: only the blocks of the <c>Ctdt</c> record are uploaded.</summary>
    public Vram Vram { get; }

    /// <summary>Null when either record is missing or fails the type 2 and magic check of both loaders
    /// (gValidateAtlasSpriteId.c:62, gLoadCtdtImages.c:78).</summary>
    public static FrontEndAtlas? TryLoad(byte[] archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        if (FrontEndBackdrop.ReadStreamedResource(archive, "Ctin", 1) is not { } table || Count(table) is not { } entryCount ||
            FrontEndBackdrop.ReadStreamedResource(archive, "Ctdt", 1) is not { } image || Count(image) is not { } blockCount ||
            table.Length < HeaderBytes + entryCount * EntryBytes || image.Length < HeaderBytes + blockCount * BlockBytes)
            return null;

        var entries = new Entry[entryCount];
        for (int i = 0; i < entryCount; i++)
        {
            var e = table.AsSpan(HeaderBytes + i * EntryBytes, EntryBytes);
            entries[i] = new Entry(BinaryPrimitives.ReadUInt16LittleEndian(e), e[2], e[4],
                BinaryPrimitives.ReadUInt16LittleEndian(e[6..]), BinaryPrimitives.ReadUInt16LittleEndian(e[8..]),
                BinaryPrimitives.ReadUInt16LittleEndian(e[10..]));
        }

        // gLoadCtdtImages.c:78-96: the pixels follow the rectangle table back to back.
        var vram = new Vram();
        int pixels = HeaderBytes + blockCount * BlockBytes;
        for (int i = 0; i < blockCount; i++)
        {
            var r = image.AsSpan(HeaderBytes + i * BlockBytes, BlockBytes);
            int w = BinaryPrimitives.ReadInt16LittleEndian(r[4..]), h = BinaryPrimitives.ReadInt16LittleEndian(r[6..]);
            int bytes = w * h * 2;
            if (w < 0 || h < 0 || bytes > image.Length - pixels) return null;
            vram.LoadRect(BinaryPrimitives.ReadInt16LittleEndian(r), BinaryPrimitives.ReadInt16LittleEndian(r[2..]),
                w, h, image.AsSpan(pixels, bytes));
            pixels += bytes;
        }
        return new FrontEndAtlas(entries, vram);
    }

    private static int? Count(byte[] record) =>
        record.Length >= HeaderBytes && BinaryPrimitives.ReadUInt16LittleEndian(record) == 2 &&
        BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(4)) == Magic
            ? BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(2))
            : null;
}
