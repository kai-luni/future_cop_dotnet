using System.Buffers.Binary;

namespace FutureCop.Game;

/// <summary>
/// Port of the retail profile-name glyph encoder pair. <see cref="EncodeCardTitleGlyph"/> is
/// gEncodeCardTitleGlyph (func_800210D0, gEncodeCardTitleGlyph.c:33-79): it classifies one ASCII
/// byte, looks the glyph code up in the D_8009AB0C char ranges or the D_8009AB18 punctuation table
/// and returns it byte-swapped. <see cref="EncodeProfileNameGlyphs"/> is gEncodeProfileNameGlyphs
/// (func_800822CC, gEncodeProfileNameGlyphs.c:32-47), the name-upload step of the profile image
/// builder func_80080B70: it clears the 0x40-byte glyph field at save-image +4 (gSaveProfileImage,
/// D_8009F92C) and writes one mapped s16 glyph per source byte. This is distinct from
/// <see cref="FutureCop.Assets.NameEntryGlyphs"/>, which indexes the 64-entry name-entry alphabet instead of mapping
/// characters to Shift-JIS font glyph codes.
/// </summary>
public static class ProfileNameGlyphEncoder
{
    /// <summary>Byte offset of the glyph field inside the save profile image (gSaveProfileImage + 4, gEncodeProfileNameGlyphs.c:38).</summary>
    public const int GlyphFieldOffset = 4;

    /// <summary>Size in bytes of the cleared glyph field (0x40, gEncodeProfileNameGlyphs.c:38).</summary>
    public const int GlyphFieldBytes = 0x40;

    /// <summary>Glyph cells the 0x40-byte field holds: one s16 per source byte, so 32.</summary>
    public const int GlyphCellCount = GlyphFieldBytes / 2;

    /// <summary>
    /// D_8009AB0C gCharRangeTable bases (asm/us/main.s:161481-161484; SLUS_007.39 file 0x8B30C):
    /// full-width digits 0x824F, capitals 0x8260, small letters 0x8281.
    /// </summary>
    internal static readonly ushort[] CharRangeBases = { 0x824F, 0x8260, 0x8281 };

    /// <summary>D_8009AB0C gCharRangeTable start characters: '0', 'A', 'a' (SLUS_007.39 file 0x8B30C).</summary>
    internal static readonly ushort[] CharRangeStarts = { 0x30, 0x41, 0x61 };

    /// <summary>
    /// D_8009AB18 gPunctuationTable, 34 u16 entries (asm/us/main.s:161488-161504; SLUS_007.39 file
    /// 0x8B318): the full-width punctuation glyph codes the offset classes index into.
    /// </summary>
    internal static readonly ushort[] PunctuationTable =
    {
        0x8140, 0x8149, 0x8168, 0x8194, 0x8190, 0x8193, 0x8195, 0x8166,
        0x8169, 0x816A, 0x8196, 0x817B, 0x8143, 0x817C, 0x8144, 0x815E,
        0x8146, 0x8147, 0x8171, 0x8181, 0x8172, 0x8148, 0x8197, 0x816D,
        0x818F, 0x816E, 0x814F, 0x8151, 0x8165, 0x816F, 0x8162, 0x8170,
        0x8150, 0x0000,
    };

    /// <summary>
    /// gEncodeCardTitleGlyph (func_800210D0, gEncodeCardTitleGlyph.c:33-79): classifies the byte
    /// with unsigned byte comparisons (0x20-0x2F punctuation offset 1, 0x30-0x39 digits through
    /// char range 0, 0x3A-0x40 offset 0xB, 0x41-0x5A range 1, 0x5B-0x60 offset 0x25, 0x61-0x7A
    /// range 2, 0x7B-0x7E offset 0x3F, anything else returns 0), takes the punctuation halfword at
    /// c - (offset + 0x1F) or the range arithmetic base + c - start, then swaps the two bytes of
    /// the result (gEncodeCardTitleGlyph.c:66-76) so the little-endian s16 store writes the
    /// Shift-JIS byte pair in natural order. Unsupported input returns 0.
    /// </summary>
    public static ushort EncodeCardTitleGlyph(byte c)
    {
        int group = 0;
        int offset = 0;
        if ((byte)(c - 0x20) < 0x10) offset = 1;
        else if ((byte)(c - 0x30) < 0xA) { }
        else if ((byte)(c - 0x3A) < 7) offset = 0xB;
        else if ((byte)(c - 0x41) < 0x1A) group = 1;
        else if ((byte)(c - 0x5B) < 6) offset = 0x25;
        else if ((byte)(c - 0x61) < 0x1A) group = 2;
        else if ((byte)(c - 0x7B) < 4) offset = 0x3F;
        else return 0;

        uint raw;
        if (offset != 0)
        {
            raw = PunctuationTable[c - (offset + 0x1F)];
        }
        else
        {
            raw = (uint)(CharRangeBases[group] + c - CharRangeStarts[group]);
        }
        return (ushort)((raw << 8) | (raw >> 8));
    }

    /// <summary>
    /// gEncodeProfileNameGlyphs (func_800822CC, gEncodeProfileNameGlyphs.c:32-47): clears exactly
    /// 0x40 bytes at <paramref name="saveImage"/> + 4 (gFillMemory func_8001E4C0), measures the
    /// name with the BIOS strlen (func_8008CCC0, bytes up to the first NUL) and writes one s16
    /// glyph per source byte through <see cref="EncodeCardTitleGlyph"/> at +4 + i*2, little-endian
    /// like the retail sh store. Nothing outside [4, 4 + 0x40) is touched and no terminator is
    /// written behind the field.
    /// </summary>
    /// <remarks>
    /// The retail loop (asm func_800822CC at 0x80082318) has no bound against the 32 cells the
    /// field holds: a name longer than 32 bytes keeps writing s16 glyphs past the field into the
    /// neighbouring save-image data. The managed port escalates that unsafe overlong input with an
    /// <see cref="InvalidOperationException"/> before touching the image instead of reproducing the
    /// overflow; names of 32 bytes or fewer keep the exact C extent behaviour.
    /// </remarks>
    /// <param name="saveImage">The buffer gSaveProfileImage (D_8009F92C) points at; must hold at
    /// least 0x44 bytes so the +4 glyph field fits.</param>
    /// <param name="name">The name bytes; the strlen stops at the first NUL.</param>
    public static void EncodeProfileNameGlyphs(Span<byte> saveImage, ReadOnlySpan<byte> name)
    {
        if (saveImage.Length < GlyphFieldOffset + GlyphFieldBytes)
            throw new ArgumentException(
                $"The save profile image must hold at least {GlyphFieldOffset + GlyphFieldBytes} bytes for the +4 glyph field.",
                nameof(saveImage));

        int count = name.IndexOf((byte)0);
        if (count < 0) count = name.Length;
        if (count > GlyphCellCount)
            throw new InvalidOperationException(
                $"gEncodeProfileNameGlyphs (func_800822CC) received a {count}-byte name: the retail loop writes one s16 glyph per byte past the 0x40-byte field at save-image +4, which the managed port refuses to reproduce.");

        Span<byte> field = saveImage.Slice(GlyphFieldOffset, GlyphFieldBytes);
        field.Clear();
        for (int i = 0; i < count; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(field.Slice(i * 2, 2), EncodeCardTitleGlyph(name[i]));
    }
}
