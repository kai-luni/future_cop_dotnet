using System.Buffers.Binary;

namespace FutureCop.Assets;

/// <summary>
/// One glyph record of a retail font bank, as <c>gLookupFontGlyph</c> (<c>func_800489C8</c>) returns it:
/// the 11-byte record's texture rectangle (<c>U</c>/<c>V</c>/<c>Width</c>/<c>Height</c>), the signed
/// advance it returns to the string loop and the two signed pen offsets
/// <c>gEmitFontGlyphSprite</c> (<c>func_80048F98</c>) adds to the sprite position.
/// </summary>
public readonly record struct FontGlyph(
    int Width, int Height, int U, int V, int Advance, int OffsetX, int OffsetY);

/// <summary>
/// A retail HUD font bank: the <c>Cfnt</c> chunk of a mission archive, decoded the way
/// <c>gRegisterFontBank</c> (<c>func_80048A14</c>) reads its header and glyph table, and uploaded the
/// way <c>gLoadFontAsset</c> (<c>func_80048BF8</c>) places the bitmap and its colour ramp in VRAM.
/// </summary>
/// <remarks>
/// <para>
/// The chunk is a streamed archive record (the same SHOC/SHDR/SDAT envelope as <c>Cbmp</c>), so the
/// payload is reassembled first. Its header carries the glyph count at +0x0A, the offset of the glyph
/// table at +0x14 and the offset of the bitmap info block at +0x1C (gRegisterFontBank.c:98-113); the
/// info block is a format byte (0x40 = 4-bit, 0x44 = 1-bit, func_800489EC), the bitmap width and
/// height as 16-bit values at +4/+6 and the packed bitmap itself at +0x10.
/// </para>
/// <para>
/// Only the state a level start leaves behind is modelled: <c>func_80048EC4</c> (gInitTextRendererState)
/// resets the bank counter and sets <c>D_8009F76A</c> to 1, so the level's own <c>Cfnt</c> registers as
/// bank 0, lands at VRAM (0x380, 0x101) and is the texture the HUD draws through.
/// </para>
/// </remarks>
public sealed class HudFont
{
    /// <summary>Upload column of the glyph bitmap: <c>gLoadFontAsset.c:64</c> <c>rect[0].x = 0x380</c>.</summary>
    public const int BitmapX = 0x380;

    /// <summary>
    /// <c>D_8009F76A</c> (<c>gTexBankVramY</c>) after <c>func_80048EC4</c>; the bank's VRAM row is
    /// <c>BankVramY + 0x100</c> and the ramp of a bank sits at (0x380, 0x1FF).
    /// </summary>
    public const int BankVramY = 1;

    /// <summary>Palette row of the text colour ramp: <c>gLoadFontAsset.c:87-88</c> <c>rect[1].y = 0x1FF</c>.</summary>
    public const int ClutY = 0x1FF;

    /// <summary>
    /// <c>gLoadedFont</c> (<c>D_8009F768</c>) as bank 0 leaves it: the packed <c>(y &lt;&lt; 6) | (x &gt;&gt; 4)</c>
    /// CLUT word of (0x380, 0x1FF) = <c>0x7FF8</c> (gLoadFontAsset.c:92-94), which is also the CLUT every
    /// glyph sprite of bank 0 is drawn with.
    /// </summary>
    public const ushort Clut = 0x7FF8;

    /// <summary>Format byte of the 4-bit glyph bitmap (<c>0x40</c> in the shipped banks).</summary>
    public const int FourBitFormat = 0x40;

    private readonly byte[] _index;

    private HudFont(int format, int width, int height, byte[] bitmap, FontGlyph[] glyphs, byte[] index)
    {
        Format = format;
        Width = width;
        Height = height;
        Bitmap = bitmap;
        Glyphs = glyphs;
        _index = index;
        int vramY = BankVramY + 0x100;
        // gLoadFontAsset.c:84: ((y & 0x100) >> 4) | 0xE | ((y & 0x200) << 2).
        Texpage = (ushort)((((vramY & 0x100) >> 4) | 0xE | ((vramY & 0x200) << 2)) & 0xFFFF);
    }

    /// <summary>Format byte of the info block (func_800489EC: 0x40 = 4 bit, 0x44 = 1 bit).</summary>
    public int Format { get; }

    /// <summary>Bitmap width in pixels (info block +4).</summary>
    public int Width { get; }

    /// <summary>Bitmap height in pixels (info block +6).</summary>
    public int Height { get; }

    /// <summary>
    /// The packed bitmap with the nibbles of every byte swapped, i.e. the bytes
    /// <c>gLoadFontAsset.c:66-68</c> hands to the upload, in upload order (row by row).
    /// </summary>
    public byte[] Bitmap { get; }

    /// <summary>The glyph records in bank order.</summary>
    public IReadOnlyList<FontGlyph> Glyphs { get; }

    /// <summary>Texpage word of the bank, built like <c>gLoadFontAsset.c:84</c>.</summary>
    public ushort Texpage { get; }

    /// <summary>
    /// <c>gLookupFontGlyph</c> (<c>func_800489C8</c>): the glyph record of <paramref name="character"/>.
    /// A character the bank carries resolves to its registered glyph index. Characters the bank does
    /// not carry resolve to glyph 0 only as long as no earlier bank has registered into this slot:
    /// gInitTextRendererState resets only gFontBankCount, and gRegisterFontBank never clears the
    /// per-character entries of gGlyphEntryTable, so a stale index can survive from a previous
    /// registration (for example a front-end font) in retail. This port starts with a zeroed map.
    /// </summary>
    public FontGlyph Lookup(byte character) => Glyphs[_index[character]];

    /// <summary>
    /// Uploads the bank (<c>gLoadFontAsset</c>, <c>func_80048BF8</c>): the bitmap goes to
    /// (0x380, 0x101) as <c>width / 4</c> 16-bit cells by <c>height</c> rows (the retail rectangle is
    /// passed in those units), then the bank-0 colour ramp goes to (0x380, 0x1FF) as 16 cells.
    /// </summary>
    public void Upload(Vram vram)
    {
        ArgumentNullException.ThrowIfNull(vram);
        int rows = Width / 4;
        if (rows <= 0 || Height <= 0 || rows * Height * 2 > Bitmap.Length) return;   // :59-63 guard
        vram.LoadRect(BitmapX, BankVramY + 0x100, rows, Height, Bitmap);
        vram.LoadRect(BitmapX, ClutY, 16, 1, ToBytes(ColorRamp(0x1F, 0x1F, 0x1F)));
    }

    /// <summary>
    /// One row of the 20-row text colour ramp <c>D_800A1E10</c> (<c>gBuildColorRampRow</c>,
    /// <c>func_800488A4</c>): entry 0 is the transparent texel, entries 1..15 scale the given colour and
    /// entries 1..6 keep bit 15 (the semi-transparency flag the ramp always sets). The HUD's text
    /// renderer registers entry 0 as white (<c>func_80048978(0x1F, 0x1F, 0x1F)</c> at
    /// gInitTextRendererState.c:37), which is the only row bank 0 uploads.
    /// </summary>
    public static ushort[] ColorRamp(byte blue, byte green, byte red)
    {
        var row = new ushort[16];
        row[0] = 0;
        int b = blue * 2, g = green * 2, r = red * 2;
        for (int i = 2; i < 0x11; i++)
        {
            int mask = i < 8 ? 0x8000 : 0;
            row[i - 1] = (ushort)(mask | ((b >> 4) << 10) | ((g >> 4) << 5) | (r >> 4));
            r += red & 0xFF;
            g += green & 0xFF;
            b += blue & 0xFF;
        }
        return row;
    }

    /// <summary>Loads the font bank of a .MIS archive from disk; null when it carries none.</summary>
    public static HudFont? FromMisFile(string path) => FromBytes(File.ReadAllBytes(path));

    /// <summary>
    /// Loads the first <c>Cfnt</c> record of a .MIS archive, i.e. the bank the level registers first
    /// and therefore draws the in-game HUD with. Null when the archive carries no readable font.
    /// </summary>
    public static HudFont? FromBytes(byte[] misData) => AllFromBytes(misData).FirstOrDefault();

    /// <summary>Loads readable streamed font records in delivery order.</summary>
    public static IReadOnlyList<HudFont> AllFromBytes(byte[] misData)
    {
        ArgumentNullException.ThrowIfNull(misData);
        var fonts = new List<HudFont>();
        uint cfntTag = ChunkReader.TagValue("Cfnt");
        uint shocTag = ChunkReader.TagValue("SHOC");
        uint shdrTag = ChunkReader.TagValue("SHDR");

        for (int p = 24; p + 12 <= misData.Length; p += 4)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(misData.AsSpan(p)) != cfntTag)
                continue;
            if (BinaryPrimitives.ReadUInt32LittleEndian(misData.AsSpan(p - 24)) != shocTag ||
                BinaryPrimitives.ReadUInt32LittleEndian(misData.AsSpan(p - 8)) != shdrTag)
                continue;
            int payloadSize = BinaryPrimitives.ReadInt32LittleEndian(misData.AsSpan(p + 8));
            var payload = MisFile.ReassembleStreamedPayload(misData, p - 24, payloadSize);
            if (payload == null)
                continue;
            var font = Parse(payload);
            if (font != null)
                fonts.Add(font);
        }
        return fonts;
    }

    /// <summary>Decodes one reassembled <c>Cfnt</c> payload; null when its header does not add up.</summary>
    public static HudFont? Parse(byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (payload.Length < 0x20) return null;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(0x0A));      // src->count
        int glyphTable = BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(0x14));  // src->off14
        int info = BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(0x1C));        // src->off1C
        if (count <= 0 || glyphTable < 0 || info < 0 || info + 0x10 > payload.Length ||
            glyphTable + count * 11 > payload.Length)
            return null;

        int format = payload[info];
        int width = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(info + 4));
        int height = BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(info + 6));
        int bitmapBytes = (width * height) / 2;
        if (info + 0x10 + bitmapBytes > payload.Length) return null;

        var glyphs = new FontGlyph[count];
        var index = new byte[256];
        for (int i = 0; i < count; i++)
        {
            var record = payload.AsSpan(glyphTable + i * 11, 11);
            index[record[0]] = (byte)i;                       // gRegisterFontBank.c:117
            glyphs[i] = new FontGlyph(
                Width: record[2],
                Height: record[3],
                U: record[4],
                V: record[6],
                Advance: unchecked((sbyte)record[8]),
                OffsetX: unchecked((sbyte)record[9]),
                OffsetY: unchecked((sbyte)record[10]));
        }

        var bitmap = payload.AsSpan(info + 0x10, bitmapBytes).ToArray();
        for (int i = 0; i < bitmap.Length; i++)
            bitmap[i] = (byte)(((bitmap[i] & 0xF) << 4) | (bitmap[i] >> 4));   // gLoadFontAsset.c:66-68

        return new HudFont(format, width, height, bitmap, glyphs, index);
    }

    private static byte[] ToBytes(ushort[] cells)
    {
        var bytes = new byte[cells.Length * 2];
        for (int i = 0; i < cells.Length; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * 2), cells[i]);
        return bytes;
    }
}
