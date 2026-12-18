namespace FutureCop.Assets;

/// <summary>
/// Name conversion of the front-end player-setup name widget: eight glyph cells per player and the
/// table they are indices into.
/// </summary>
/// <remarks>
/// gHandleNameEntryGrid.c:94-105 (8007ABBC) encodes the stored name into eight cells when the edit
/// session opens (gEncodeNameToGlyphs 8007A9D0) and decodes them back when it closes
/// (gDecodeGlyphsToName 8007AA9C); the cells are D_800A3928 + player * 8 and the name text is nine
/// bytes per player at D_800A6FE0. The table is D_8009B3EC, installed by gInitNameEntryAlphabet
/// (gInitNameEntryAlphabet.c:34-35) with length D_8009F87C == 0x40. The sixty-four bytes the retail
/// executable holds there (SLUS_007.39 text address 0x8009B3EC) are exactly
/// "A-Z a-z 0-9 _ space", so index 0 is 'A', 26 'a', 52 '0', 62 '_' and 63 ' '.
/// </remarks>
public static class NameEntryGlyphs
{
    /// <summary>Cells per player: gHandleNameEntryGrid.c:97,104 pass length 8 with the strides 8
    /// (cell array) and 9 (name text).</summary>
    public const int CellCount = 8;

    private const string AlphabetText = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_ ";
    private static readonly byte[] Table = AlphabetText.Select(c => (byte)c).ToArray();

    /// <summary>The 64-entry character table D_8009F878 points at (D_8009B3EC).</summary>
    public static ReadOnlySpan<byte> Alphabet => Table;

    /// <summary>
    /// gEncodeNameToGlyphs (8007A9D0, gEncodeNameToGlyphs.c:34-52): each character is searched
    /// linearly in <paramref name="table"/> and the first match wins; a miss stores index 0. Cells
    /// past the source's first NUL are the space character 0x20. Writes <paramref name="dst"/>
    /// only, so its length bounds the output.
    /// </summary>
    public static void Encode(ReadOnlySpan<byte> src, Span<byte> dst, ReadOnlySpan<byte> table)
    {
        int limit = 0;
        while (limit < src.Length && src[limit] != 0) limit++;
        for (int i = 0; i < dst.Length; i++)
        {
            byte c = i < limit ? src[i] : (byte)0x20;
            int glyph = IndexOfGlyph(c, table);
            dst[i] = (byte)(glyph < 0 ? 0 : glyph);
        }
    }

    /// <summary><see cref="Encode(ReadOnlySpan{byte}, Span{byte}, ReadOnlySpan{byte})"/> for a name
    /// string; the widget stores the name as bytes, so each char is its low byte.</summary>
    public static void Encode(string name, Span<byte> dst, ReadOnlySpan<byte> table)
    {
        Span<byte> src = stackalloc byte[name.Length];
        for (int i = 0; i < name.Length; i++) src[i] = (byte)name[i];
        Encode(src, dst, table);
    }

    /// <summary>
    /// gDecodeGlyphsToName (8007AA9C, gDecodeGlyphsToName.c:34-46): walks right to left, maps every
    /// index through <paramref name="table"/> and writes 0 instead of the space character until the
    /// first non-space cell is seen. dst[len] is the terminator; when the whole name is blank
    /// dst[0] becomes a single space. <paramref name="dst"/> must hold len + 1 bytes; nothing past
    /// that is written.
    /// </summary>
    public static void Decode(Span<byte> dst, ReadOnlySpan<byte> src, int len, ReadOnlySpan<byte> table)
    {
        bool seen = false;
        dst[len] = 0;
        for (int i = len - 1; i >= 0; i--)
        {
            byte c = table[src[i]];
            if (c != 0x20) seen = true;
            if (!seen) c = 0;
            dst[i] = c;
        }
        if (dst[0] == 0) dst[0] = 0x20;
    }

    /// <summary><see cref="Decode(Span{byte}, ReadOnlySpan{byte}, int, ReadOnlySpan{byte})"/> for the
    /// stored name string: the terminator and the trimmed cells never reach the result.</summary>
    public static string Decode(ReadOnlySpan<byte> src, ReadOnlySpan<byte> table)
    {
        Span<byte> dst = stackalloc byte[src.Length + 1];
        Decode(dst, src, src.Length, table);
        int len = dst.IndexOf((byte)0);
        Span<char> chars = stackalloc char[len];
        for (int i = 0; i < len; i++) chars[i] = (char)dst[i];
        return new string(chars);
    }

    /// <summary>Index of the first table entry equal to <paramref name="c"/>, -1 when the table does
    /// not hold it (the linear search of gEncodeNameToGlyphs.c:44-50).</summary>
    public static int IndexOfGlyph(byte c, ReadOnlySpan<byte> table)
    {
        for (int j = 0; j < table.Length; j++)
        {
            if (c == table[j]) return j;
        }
        return -1;
    }

    /// <summary>Cells up to the last one that is not the space glyph: the length the decode keeps,
    /// i.e. the first cell a typed character can fill.</summary>
    public static int UsedCells(ReadOnlySpan<byte> cells, ReadOnlySpan<byte> table)
    {
        int space = IndexOfGlyph(0x20, table);
        for (int i = cells.Length - 1; i >= 0; i--)
        {
            if (cells[i] != space) return i + 1;
        }
        return 0;
    }
}
