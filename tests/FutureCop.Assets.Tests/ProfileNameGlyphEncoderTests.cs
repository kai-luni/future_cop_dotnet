using System.Buffers.Binary;
using System.Text;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Transfers the round-8 QEMU case test_800822CC (leaf_queue_r8_harness.c:919-947) for
/// gEncodeProfileNameGlyphs (func_800822CC, gEncodeProfileNameGlyphs.c:32-47) to the managed
/// production path <see cref="ProfileNameGlyphEncoder"/>, together with the gEncodeCardTitleGlyph
/// encoder (func_800210D0, gEncodeCardTitleGlyph.c:33-79) the harness links for real
/// (leaf_queue_r8_harness.c:16). The producer is the name byte string, the consumer is the
/// save-image glyph field at D_8009F92C + 4; every expectation is worked from the C unit bodies
/// and the retail tables read out of SLUS_007.39 (D_8009AB0C at file 0x8B30C, D_8009AB18 at file
/// 0x8B318), not from the port's output. The harness fixture is kept: a 0x50-byte image filled
/// with 0xCC that gSaveProfileImage points at (leaf_queue_r8_harness.c:921-923).
/// </summary>
public sealed class ProfileNameGlyphEncoderTests
{
    /// <summary>The harness image fixture: 0x50 bytes filled with 0xCC (leaf_queue_r8_harness.c:921,931).</summary>
    private static byte[] NewImage()
    {
        var image = new byte[0x50];
        image.AsSpan().Fill(0xCC);
        return image;
    }

    /// <summary>H(p, o) of the harness: the little-endian halfword at byte offset o.</summary>
    private static ushort Half(byte[] image, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(image.AsSpan(offset, 2));

    // leaf_queue_r8_harness.c:924-940 (test_800822CC phase 1): the name "Ab 1\x01Z" clears exactly
    // 0x40 bytes at +4 and writes one byte-swapped Shift-JIS glyph per character through the real
    // encoder - 'A' 0x8260, 'b' 0x8282, space 0x8140, '1' 0x8250, the control byte 0x01 maps to an
    // empty cell, 'Z' 0x8279 - while the bytes before +4 and behind the field stay 0xCC.
    [Fact]
    public void EncodesOneMappedGlyphPerSourceByteInsideTheClearedField()
    {
        byte[] image = NewImage();
        byte[] name = { 0x41, 0x62, 0x20, 0x31, 0x01, 0x5A, 0x00 }; // "Ab 1\x01Z"

        ProfileNameGlyphEncoder.EncodeProfileNameGlyphs(image, name);

        Assert.Equal(0x6082, Half(image, 4));   // 'A' = 82 60
        Assert.Equal(0x8282, Half(image, 6));   // 'b' = 82 82
        Assert.Equal(0x4081, Half(image, 8));   // space = 81 40
        Assert.Equal(0x5082, Half(image, 10));  // '1' = 82 50
        Assert.Equal(0, Half(image, 12));       // control character leaves an empty cell
        Assert.Equal(0x7982, Half(image, 14));  // 'Z' = 82 79
        Assert.All(image.AsSpan(16, 0x44 - 16).ToArray(), b => Assert.Equal(0, b)); // rest of the 0x40-byte field cleared
        Assert.All(image.AsSpan(0, 4).ToArray(), b => Assert.Equal(0xCC, b));        // neighbours untouched
        Assert.All(image.AsSpan(0x44, 0x50 - 0x44).ToArray(), b => Assert.Equal(0xCC, b));
    }

    // leaf_queue_r8_harness.c:942-946 (test_800822CC phase 2): 32 characters fill the field; no
    // terminator is written behind it.
    [Fact]
    public void ThirtyTwoCharactersFillTheFieldWithoutATerminator()
    {
        byte[] image = NewImage();
        byte[] full = new byte[33]; // 31 'A' + 'Z' + NUL, strlen 32
        full.AsSpan().Fill((byte)'A');
        full[31] = (byte)'Z';
        full[32] = 0;

        ProfileNameGlyphEncoder.EncodeProfileNameGlyphs(image, full);

        Assert.Equal(0x6082, Half(image, 4));    // first cell 'A'
        Assert.Equal(0x7982, Half(image, 0x42)); // last cell used: 'Z'
        Assert.All(image.AsSpan(0x44, 0x50 - 0x44).ToArray(), b => Assert.Equal(0xCC, b)); // no terminator behind the field
    }

    // gEncodeCardTitleGlyph.c:36-52 classification branches, expectations computed from the retail
    // tables in SLUS_007.39 (D_8009AB0C ranges and D_8009AB18 punctuation) with the byte swap of
    // gEncodeCardTitleGlyph.c:66-76 applied.
    [Theory]
    [InlineData((byte)0x20, 0x4081)] // space: punctuation[0] 0x8140
    [InlineData((byte)0x21, 0x4981)] // '!': punctuation[1] 0x8149
    [InlineData((byte)0x2F, 0x5E81)] // '/': punctuation[15] 0x815E
    [InlineData((byte)0x30, 0x4F82)] // '0': range 0 base 0x824F
    [InlineData((byte)0x39, 0x5882)] // '9': 0x824F + 9
    [InlineData((byte)0x3A, 0x4681)] // ':': punctuation[16] 0x8146
    [InlineData((byte)0x40, 0x9781)] // '@': punctuation[22] 0x8197
    [InlineData((byte)0x41, 0x6082)] // 'A': range 1 base 0x8260
    [InlineData((byte)0x5A, 0x7982)] // 'Z': 0x8260 + 0x19
    [InlineData((byte)0x5B, 0x6D81)] // '[': punctuation[23] 0x816D
    [InlineData((byte)0x60, 0x6581)] // '`': punctuation[28] 0x8165
    [InlineData((byte)0x61, 0x8182)] // 'a': range 2 base 0x8281
    [InlineData((byte)0x7A, 0x9A82)] // 'z': 0x8281 + 0x19
    [InlineData((byte)0x7B, 0x6F81)] // '{': punctuation[29] 0x816F
    [InlineData((byte)0x7E, 0x5081)] // '~': punctuation[32] 0x8150
    [InlineData((byte)0x7F, 0x0000)] // unsupported: returns 0
    [InlineData((byte)0x01, 0x0000)] // control byte: returns 0
    [InlineData((byte)0x80, 0x0000)] // high byte: returns 0
    public void EncoderMapsEachClassificationBranch(byte c, int expected)
    {
        Assert.Equal((ushort)expected, ProfileNameGlyphEncoder.EncodeCardTitleGlyph(c));
    }

    // The BIOS strlen (func_8008CCC0) stops at the first NUL, so a long buffer with an early
    // terminator encodes only the bytes before it (gEncodeProfileNameGlyphs.c:40-46).
    [Fact]
    public void StrlenStopsAtTheFirstNul()
    {
        byte[] image = NewImage();
        byte[] name = new byte[40];
        name.AsSpan().Fill((byte)'A');
        name[5] = 0;

        ProfileNameGlyphEncoder.EncodeProfileNameGlyphs(image, name);

        Assert.Equal(0x6082, Half(image, 4));
        Assert.Equal(0x6082, Half(image, 12)); // fifth cell, last before the NUL
        Assert.Equal(0, Half(image, 14));       // cells past the terminator stay cleared
    }

    // The retail loop has no bound against the 32 cells (asm func_800822CC at 0x80082318): a name
    // longer than 32 bytes writes s16 glyphs past the 0x40-byte field. The managed port escalates
    // that unsafe overlong input before touching the image instead of reproducing the overflow.
    [Fact]
    public void OverlongNameEscalatesInsteadOfOverflowingTheField()
    {
        byte[] image = NewImage();
        byte[] overlong = new byte[33]; // 33 bytes, no NUL: strlen 33 > 32 cells
        overlong.AsSpan().Fill((byte)'A');

        Assert.Throws<InvalidOperationException>(
            () => ProfileNameGlyphEncoder.EncodeProfileNameGlyphs(image, overlong));
        Assert.All(image, b => Assert.Equal(0xCC, b)); // escalated before any write

        // A 32-byte name without a terminator still fits the field exactly.
        byte[] exact = new byte[32];
        exact.AsSpan().Fill((byte)'A');
        ProfileNameGlyphEncoder.EncodeProfileNameGlyphs(image, exact);
        Assert.Equal(0x6082, Half(image, 0x42));

        // The image must hold the +4 glyph field (0x44 bytes) for the clear to stay in extent.
        Assert.Throws<ArgumentException>(
            () => ProfileNameGlyphEncoder.EncodeProfileNameGlyphs(new byte[0x40], exact));
    }

    /// <summary>The retail executable from FUTURECOP_SLUS, the disc copy, or the decomp checkout.</summary>
    private static byte[]? LoadSlus()
    {
        var candidates = new[]
        {
            Environment.GetEnvironmentVariable("FUTURECOP_SLUS"),
            Path.Combine(Environment.GetEnvironmentVariable("FC_RETAIL_DISC") ?? "build/disc/files",
                "SLUS_007.39"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "git", "future-cop-lapd-ps1", "baseroms", "us", "SLUS_007.39"),
        };
        foreach (var candidate in candidates)
            if (!string.IsNullOrEmpty(candidate) && File.Exists(candidate))
                return File.ReadAllBytes(candidate);
        return null;
    }

    // Pins the ported tables against the disc bytes the port was read from: D_8009AB0C (three
    // {base, start} ranges, SLUS_007.39 file 0x8B30C) and D_8009AB18 (34 punctuation halfwords,
    // file 0x8B318), asm/us/main.s:161481-161504.
    [Fact]
    public void RetailTablesMatchTheDiscExecutable()
    {
        byte[]? exe = LoadSlus();
        if (exe == null)
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
            return;
        }
        Assert.Equal("PS-X EXE", Encoding.ASCII.GetString(exe, 0, 8));

        const int rangesOffset = 0x8B30C; // 0x8009AB0C - 0x80010000 + 0x800
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(ProfileNameGlyphEncoder.CharRangeBases[i],
                BinaryPrimitives.ReadUInt16LittleEndian(exe.AsSpan(rangesOffset + i * 4, 2)));
            Assert.Equal(ProfileNameGlyphEncoder.CharRangeStarts[i],
                BinaryPrimitives.ReadUInt16LittleEndian(exe.AsSpan(rangesOffset + i * 4 + 2, 2)));
        }

        const int punctOffset = 0x8B318; // 0x8009AB18 - 0x80010000 + 0x800
        for (int i = 0; i < ProfileNameGlyphEncoder.PunctuationTable.Length; i++)
            Assert.Equal(ProfileNameGlyphEncoder.PunctuationTable[i],
                BinaryPrimitives.ReadUInt16LittleEndian(exe.AsSpan(punctOffset + i * 2, 2)));
    }
}
