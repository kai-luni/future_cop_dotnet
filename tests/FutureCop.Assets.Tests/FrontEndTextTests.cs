using System.Buffers.Binary;
using System.Text;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

public class FrontEndTextTests
{
    [Fact]
    public void ReadsOffsetsRelativeToEntriesBase()
    {
        var data = new byte[24];
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4), 100);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(6), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(8), 200);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(10), 14);
        Encoding.ASCII.GetBytes("READY\0START\0").CopyTo(data, 12);
        var table = FrontEndText.Parse(data);
        Assert.Equal("READY", table.Lookup(100));
        Assert.Equal("START", table.Lookup(200));
        Assert.Null(table.Lookup(150));
    }

    [Fact]
    public void ReadsRetailFrontEndStringsWhenPresent()
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../build/disc/files/CW/FE.MIS"));
        if (!File.Exists(path)) return;
        var table = FrontEndText.FromMisFile(path);
        Assert.Equal("Precinct Assault", table.Lookup(0x438));
        Assert.Equal("Urban Jungle", table.Lookup(0x0d48));
    }

    [Fact]
    public void RejectsAnOutOfBoundsOffset()
    {
        var data = new byte[] { 1, 0, 1, 0, 100, 0, 255, 255 };
        Assert.Throws<InvalidDataException>(() => FrontEndText.Parse(data));
    }

    // gLookupTextString.c:4-12,65-89 reads u16 offsets from the entries base;
    // gSetupTitleScreenPlayerNames.c:52-68 resolves IDs 0xC8 (200) and 0xD2 (210) into the title
    // player name slots, falling back to "Play 1"/"Play 2" when missing.
    [Fact]
    public void ParsesUnsignedOffsetsAcross0x8000BoundaryIntoTitlePlayerNames()
    {
        const int entriesBase = 4;
        const ushort id1 = 200; // 0xC8
        const ushort id2 = 210; // 0xD2
        const ushort offset1 = 0x7FFC; // 32764
        const ushort offset2 = 0x8000; // 32768
        byte[] first = Encoding.ASCII.GetBytes("RED\0");
        byte[] second = Encoding.ASCII.GetBytes("BLUE\0");

        var payload = new byte[entriesBase + offset2 + second.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(4), id1);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(6), offset1);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(8), id2);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(10), offset2);
        first.CopyTo(payload, entriesBase + offset1);
        second.CopyTo(payload, entriesBase + offset2);

        var table = FrontEndText.Parse(payload);
        Assert.Equal("RED", table.Lookup(id1));
        Assert.Equal("BLUE", table.Lookup(id2));
        Assert.Null(table.Lookup(205));

        var frontEnd = new PrecinctAssaultFrontEnd();
        Assert.Equal(PrecinctAssaultFrontEnd.DefaultPlayer1Name, frontEnd.PlayerName(0));
        Assert.Equal(PrecinctAssaultFrontEnd.DefaultPlayer2Name, frontEnd.PlayerName(1));

        frontEnd.SetupTitleScreenPlayerNames(table.Lookup);
        Assert.Equal("RED", frontEnd.PlayerName(0));
        Assert.Equal("BLUE", frontEnd.PlayerName(1));
        Assert.NotEqual(PrecinctAssaultFrontEnd.DefaultPlayer1Name, frontEnd.PlayerName(0));
        Assert.NotEqual(PrecinctAssaultFrontEnd.DefaultPlayer2Name, frontEnd.PlayerName(1));

        // Truly invalid offsets (into the entry table or past the payload end) stay rejected.
        var insideEntries = (byte[])payload.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(insideEntries.AsSpan(10), 4);
        Assert.Throws<InvalidDataException>(() => FrontEndText.Parse(insideEntries));

        var pastPayloadEnd = (byte[])payload.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(pastPayloadEnd.AsSpan(10), (ushort)(offset2 + second.Length));
        Assert.Throws<InvalidDataException>(() => FrontEndText.Parse(pastPayloadEnd));
    }

    // gInitNameEntryAlphabet.c:34-35 installs the 64 bytes at D_8009B3EC; SLUS_007.39 holds
    // "A-Z a-z 0-9 _ space" there, in that order.
    [Fact]
    public void NameAlphabetIsTheRetailCharacterTable()
    {
        var alphabet = NameEntryGlyphs.Alphabet;
        Assert.Equal(64, alphabet.Length);
        Assert.Equal((byte)'A', alphabet[0]);
        Assert.Equal((byte)'Z', alphabet[25]);
        Assert.Equal((byte)'a', alphabet[26]);
        Assert.Equal((byte)'z', alphabet[51]);
        Assert.Equal((byte)'0', alphabet[52]);
        Assert.Equal((byte)'9', alphabet[61]);
        Assert.Equal((byte)'_', alphabet[62]);
        Assert.Equal((byte)' ', alphabet[63]);
    }

    // gEncodeNameToGlyphs 8007A9D0 (gEncodeNameToGlyphs.c:34-52; @leaf host case in
    // tests/host/leaf_fewmore_a_harness.c:273-288): first match wins, unknown maps to 0, cells past
    // the source NUL are the space character, and the output stops at the requested length.
    [Fact]
    public void EncodeNameToGlyphsTakesTheFirstMatchAndPadsWithSpace()
    {
        var table = new byte[] { (byte)'#', (byte)'X', (byte)' ', (byte)'X' };
        var src = new byte[] { (byte)'X', (byte)'?', 0, (byte)'X' };
        var glyphs = new byte[6];
        Array.Fill(glyphs, (byte)0xA5);

        NameEntryGlyphs.Encode(src, glyphs.AsSpan(1, 4), table);

        Assert.Equal(1, glyphs[1]);
        Assert.Equal(0, glyphs[2]);
        Assert.Equal(2, glyphs[3]);
        Assert.Equal(2, glyphs[4]);
        Assert.Equal(0xA5, glyphs[0]);
        Assert.Equal(0xA5, glyphs[5]);

        NameEntryGlyphs.Encode(src, glyphs.AsSpan(0, 1), ReadOnlySpan<byte>.Empty);
        Assert.Equal(0, glyphs[0]);
        Assert.Equal(1, glyphs[1]);

        NameEntryGlyphs.Encode(src, glyphs.AsSpan(5, 0), table);
        Assert.Equal(0xA5, glyphs[5]);
    }

    // gDecodeGlyphsToName 8007AA9C (gDecodeGlyphsToName.c:34-46; @leaf host case in
    // tests/host/leaf_a1_harness.c:517-536): trailing space cells become NUL, an inner space stays,
    // an all-blank name becomes one space, and dst[len] is the terminator.
    [Fact]
    public void DecodeGlyphsToNameTrimsTrailingSpacesAndKeepsOneBlank()
    {
        var table = new byte[256];
        for (int i = 0; i < table.Length; i++) table[i] = (byte)i;
        table[1] = (byte)'X';
        var src = new byte[8];
        var dst = new byte[8];

        src[0] = (byte)'A'; src[1] = (byte)'B'; src[2] = (byte)' '; src[3] = (byte)' ';
        Array.Fill(dst, (byte)0xEE);
        NameEntryGlyphs.Decode(dst, src, 4, table);
        Assert.Equal(new byte[] { (byte)'A', (byte)'B', 0, 0, 0, 0xEE, 0xEE, 0xEE }, dst);

        src[0] = (byte)'A'; src[1] = (byte)' '; src[2] = 1; src[3] = (byte)' ';
        NameEntryGlyphs.Decode(dst, src, 4, table);
        Assert.Equal(new byte[] { (byte)'A', (byte)' ', (byte)'X', 0, 0, 0xEE, 0xEE, 0xEE }, dst);

        src[0] = (byte)' '; src[1] = (byte)' '; src[2] = (byte)' ';
        Array.Fill(dst, (byte)0xEE);
        NameEntryGlyphs.Decode(dst, src, 3, table);
        Assert.Equal(new byte[] { (byte)' ', 0, 0, 0, 0xEE, 0xEE, 0xEE, 0xEE }, dst);

        Array.Fill(dst, (byte)0xEE);
        NameEntryGlyphs.Decode(dst, src, 0, table);
        Assert.Equal((byte)' ', dst[0]);
        Assert.Equal((byte)0xEE, dst[1]);
    }

    // Round trip at the widget's own length: gHandleNameEntryGrid.c:97,104 use eight cells, so the
    // decode of an encoded name drops the padding spaces it added.
    [Fact]
    public void EightCellNameRoundTripsThroughTheRetailCodec()
    {
        var cells = new byte[NameEntryGlyphs.CellCount];
        NameEntryGlyphs.Encode("AB CD", cells, NameEntryGlyphs.Alphabet);
        Assert.Equal(8, cells.Length);
        Assert.Equal(
            new byte[] { 0, 1, 63, 2, 3, 63, 63, 63 }, cells);
        Assert.Equal("AB CD", NameEntryGlyphs.Decode(cells, NameEntryGlyphs.Alphabet));

        NameEntryGlyphs.Encode("", cells, NameEntryGlyphs.Alphabet);
        Assert.Equal(" ", NameEntryGlyphs.Decode(cells, NameEntryGlyphs.Alphabet));
    }
}
