namespace FutureCop.Game;

/// <summary>
/// Port of the save-code/profile display decoder <c>gDecodeCodeDisplay</c> (<c>func_8007F128</c>,
/// gDecodeCodeDisplay.c:34-98). The retail routine reads the ten packed code bytes at
/// <c>D_800A3938</c> (<c>gPackedPasswordBytes</c>, gDecodeCodeDisplay.c:57), maps each through the
/// position-dependent symbol tables and draws the resulting NUL-terminated string with
/// <c>func_800788F0</c> (gDecodeCodeDisplay.c:97). The port splits the routine into the pure
/// reusable transform <see cref="DecodeCodeDisplay"/> and the thin production text-draw adapter
/// <see cref="DrawCodeDisplay"/>, which keeps the hardware callee an explicit adapter.
/// </summary>
/// <remarks>
/// <para>
/// Position/table masks (gDecodeCodeDisplay.c:58-95): for position <c>i</c> the sum
/// <c>(*src + i)</c> - a u8 plus a u32 in C, at most 0xFF + 9, so the addition itself never
/// overflows and the mask does the wrapping - indexes the 16-entry table <c>D_8009C1AC</c> with
/// <c>&amp; 0xF</c> at even positions (:61-62) and the 8-entry table <c>D_8009C1BC</c> with
/// <c>&amp; 7</c> at odd positions (:59-60). The same byte therefore shows different glyphs in
/// even and odd cells. The loop is a do-while that runs exactly ten iterations and
/// <c>buf[i] = 0</c> (:96) writes the NUL at index 10 of the 12-byte stack buffer
/// <c>u8 buf[12]</c> (:36); index 11 is never written.
/// </para>
/// <para>
/// Draw arguments (gDecodeCodeDisplay.c:97): <c>gDrawAlignedMultilineText(buf, a0, a1, a2, 0,
/// arg5, arg6, a3)</c> forwards x, y and colour, the constant 0, alignX/alignY and the font
/// argument last. The verified callers are the code-entry screen <c>func_8007F1F8</c>, whose
/// command-0 draw (source label <c>state_5</c>; the retail table <c>jtbl_800121A4</c> maps command 0
/// to it) calls <c>func_8007F128(0xA0, 0xAD, 0xF, 2, 4, 8)</c> (gUpdatePasswordScreen.c:193), and the
/// profile detail screen <c>func_80080038</c>, which calls
/// <c>func_8007F128(0xA0, 0x25, 0xF, 2, 4, 8)</c> when <c>gSaveProfileImage-&gt;st944 != 0</c>
/// (gDrawProfileDetailScreen.c:378). The first is ported as
/// <see cref="FutureCop.Assets.PrecinctAssaultFrontEnd.DrawPasswordScreen"/>; the profile screen
/// needs the unported card transfer. No password unlock or checksum behaviour is inferred here -
/// whether the <c>+i</c> rotation is obfuscation or part of the code checksum is Unknown in the
/// source (gDecodeCodeDisplay.c:86-87).
/// </para>
/// </remarks>
public static class CodeDisplayDecoder
{
    /// <summary>Stored code bytes the decoder reads at <c>D_800A3938</c> (gDecodeCodeDisplay.c:57,58-95).</summary>
    public const int PackedByteCount = 10;

    /// <summary>
    /// Size of the retail stack buffer <c>u8 buf[12]</c> (gDecodeCodeDisplay.c:36). The decoder
    /// writes indices 0-9 and the NUL at index 10 (:96); index 11 is never written.
    /// </summary>
    public const int DisplayBufferBytes = 12;

    /// <summary>Retail address of <c>gHexDigitTable</c>, the 16-entry even-position table.</summary>
    public const uint HexDigitTableAddress = 0x8009C1ACu;

    /// <summary>File offset of <c>D_8009C1AC</c> in SLUS_007.39 (<c>0x8009C1AC - 0x80010000 + 0x800</c>).</summary>
    public const int HexDigitTableFileOffset = 0x8C9AC;

    /// <summary>Retail address of <c>gOctalDigitTable</c>, the 8-entry odd-position table.</summary>
    public const uint OctalDigitTableAddress = 0x8009C1BCu;

    /// <summary>File offset of <c>D_8009C1BC</c> in SLUS_007.39 (<c>0x8009C1BC - 0x80010000 + 0x800</c>).</summary>
    public const int OctalDigitTableFileOffset = 0x8C9BC;

    /// <summary>
    /// Byte-exact 16-byte copy of <c>D_8009C1AC</c> (<c>gHexDigitTable</c>) from SLUS_007.39 at
    /// file offset 0x8C9AC (asm/us/main.s:163257-163261): "STCFGMBHRJDKLNQP".
    /// </summary>
    public static readonly byte[] HexDigitTableBytes = Convert.FromHexString("53544346474D4248524A444B4C4E5150");

    /// <summary>
    /// Byte-exact 8-byte copy of <c>D_8009C1BC</c> (<c>gOctalDigitTable</c>) from SLUS_007.39 at
    /// file offset 0x8C9BC (asm/us/main.s:163265-163267): "EIARUYOL".
    /// </summary>
    public static readonly byte[] OctalDigitTableBytes = Convert.FromHexString("4549415255594F4C");

    /// <summary>The 16-entry even-position table <c>D_8009C1AC</c> the retail globals hold.</summary>
    public static ReadOnlySpan<byte> HexDigitTable => HexDigitTableBytes;

    /// <summary>The 8-entry odd-position table <c>D_8009C1BC</c> the retail globals hold.</summary>
    public static ReadOnlySpan<byte> OctalDigitTable => OctalDigitTableBytes;

    /// <summary>
    /// The pure decode transform of <c>gDecodeCodeDisplay</c> (gDecodeCodeDisplay.c:58-96): for
    /// each of the ten <paramref name="packedBytes"/> the sum <c>(byte + i)</c> indexes
    /// <paramref name="hexDigitTable"/> with <c>&amp; 0xF</c> at even positions and
    /// <paramref name="octalDigitTable"/> with <c>&amp; 7</c> at odd positions, and the NUL is
    /// written at <paramref name="display"/>[10]. Only indices 0-10 of
    /// <paramref name="display"/> are written, so index 11 of the retail 12-byte buffer stays
    /// untouched. The tables are parameters because the round-8 harness overwrites the retail
    /// globals with synthetic alphabets (leaf_queue_r8_harness.c:1031-1032); production passes
    /// <see cref="HexDigitTable"/> and <see cref="OctalDigitTable"/>.
    /// </summary>
    /// <param name="packedBytes">The ten stored code bytes at <c>D_800A3938</c>; only the first
    /// ten bytes are read.</param>
    /// <param name="display">The output buffer; must hold at least 11 bytes.</param>
    /// <param name="hexDigitTable">The 16-entry even-position table (<c>D_8009C1AC</c>).</param>
    /// <param name="octalDigitTable">The 8-entry odd-position table (<c>D_8009C1BC</c>).</param>
    public static void DecodeCodeDisplay(ReadOnlySpan<byte> packedBytes, Span<byte> display,
        ReadOnlySpan<byte> hexDigitTable, ReadOnlySpan<byte> octalDigitTable)
    {
        if (packedBytes.Length < PackedByteCount)
            throw new ArgumentException(
                $"gDecodeCodeDisplay reads {PackedByteCount} packed code bytes at D_800A3938.", nameof(packedBytes));
        if (display.Length < PackedByteCount + 1)
            throw new ArgumentException(
                $"gDecodeCodeDisplay writes ten characters and the NUL at index {PackedByteCount} of its buf[12].",
                nameof(display));
        if (hexDigitTable.Length < 16)
            throw new ArgumentException("The even-position table D_8009C1AC holds 16 entries.", nameof(hexDigitTable));
        if (octalDigitTable.Length < 8)
            throw new ArgumentException("The odd-position table D_8009C1BC holds 8 entries.", nameof(octalDigitTable));

        for (int i = 0; i < PackedByteCount; i++)
        {
            // (*src + i): u8 + u32 in C, at most 0xFF + 9; the mask wraps the sum inside the table.
            int sum = packedBytes[i] + i;
            display[i] = (i & 1) != 0
                ? octalDigitTable[sum & 7]    // gDecodeCodeDisplay.c:59-60
                : hexDigitTable[sum & 0xF];   // gDecodeCodeDisplay.c:61-62
        }
        display[PackedByteCount] = 0;         // buf[i] = 0 with i == 10, gDecodeCodeDisplay.c:96
    }

    /// <summary>
    /// The <c>func_800788F0</c> (<c>gDrawAlignedMultilineText</c>) adapter
    /// <see cref="DrawCodeDisplay"/> forwards the decoded string to, with the retail argument
    /// order (text, x, y, colour, arg4, alignX, alignY, font). The text span is the retail
    /// <c>buf[12]</c>; like the C callee it reads the NUL-terminated string, which ends at
    /// index 10. Recording stand-ins must not be claimed as native PS1 hardware parity.
    /// </summary>
    public delegate void AlignedMultilineTextDraw(ReadOnlySpan<byte> text, int x, int y, int colour,
        int arg4, int alignX, int alignY, int font);

    /// <summary>
    /// The thin production text-draw adapter of <c>gDecodeCodeDisplay</c>
    /// (gDecodeCodeDisplay.c:97): decodes the ten packed bytes into the 12-byte buffer and
    /// forwards <c>(buf, x, y, colour, 0, alignX, alignY, font)</c> to
    /// <paramref name="draw"/> - x, y, colour, the constant 0, alignX/alignY and the font
    /// argument last, exactly the retail call. The parameters keep the C signature order
    /// <c>gDecodeCodeDisplay(input0, input1, input2, input3, arg5, arg6)</c> =
    /// (x, y, colour, font, alignX, alignY).
    /// </summary>
    /// <param name="packedBytes">The ten stored code bytes at <c>D_800A3938</c>.</param>
    /// <param name="x">input0, forwarded as the draw x.</param>
    /// <param name="y">input1, forwarded as the draw y.</param>
    /// <param name="colour">input2, forwarded as the draw colour.</param>
    /// <param name="font">input3, forwarded as the last draw argument.</param>
    /// <param name="alignX">arg5, forwarded as the draw alignX.</param>
    /// <param name="alignY">arg6, forwarded as the draw alignY.</param>
    /// <param name="hexDigitTable">The 16-entry even-position table (<c>D_8009C1AC</c>).</param>
    /// <param name="octalDigitTable">The 8-entry odd-position table (<c>D_8009C1BC</c>).</param>
    /// <param name="draw">The explicit <c>func_800788F0</c> adapter.</param>
    public static void DrawCodeDisplay(ReadOnlySpan<byte> packedBytes, int x, int y, int colour,
        int font, int alignX, int alignY, ReadOnlySpan<byte> hexDigitTable,
        ReadOnlySpan<byte> octalDigitTable, AlignedMultilineTextDraw draw)
    {
        Span<byte> buf = stackalloc byte[DisplayBufferBytes];
        DecodeCodeDisplay(packedBytes, buf, hexDigitTable, octalDigitTable);
        draw(buf, x, y, colour, 0, alignX, alignY, font);
    }
}

/// <summary>
/// <c>gPackInputRecord</c> (<c>func_8007E8D8</c>, gPackInputRecord.c:36-132), the only writer of the
/// ten packed code bytes <c>D_800A3938</c>.
/// </summary>
public static class ProgressPasswordPacker
{
    /// <summary>
    /// Packs the thirteen inputs in C argument order. Both sums run over the unadjusted inputs; the
    /// all-ten case then folds <paramref name="l"/> into <paramref name="f"/> and <paramref name="g"/>.
    /// Bytes 0, 2 and 8 only combine two 2-bit fields, so they never exceed 0x0F.
    /// </summary>
    public static void PackInputRecord(Span<byte> output, uint a, uint b, uint c, uint d, uint e, uint f,
        uint g, uint h, uint i, uint j, uint k, uint l, uint m)
    {
        unchecked
        {
            uint sum = e + f + g + h + i + l;                                // :74-78
            uint total = sum + a + b + c + j + k + m + d;                    // :81-87
            uint check = total & 3;
            if ((f & 255) == 10 && (g & 255) == 10 && (h & 255) == 10 && (i & 255) == 10)
            {
                uint fold = l & 255;                                         // :97-108
                f += fold >= 6 ? 5 : fold;
                g += fold >= 6 ? fold - 5 : 0;
            }
            output[0] = (byte)((sum & 3) | ((i & 3) << 2));
            output[1] = (byte)((e & 3) | (a << 2));
            output[2] = (byte)(check | ((f & 3) << 2));
            output[3] = (byte)(((e >> 2) & 3) | (d << 2));
            output[4] = (byte)g;
            output[5] = (byte)(b | ((i >> 1) & 6));
            output[6] = (byte)h;
            output[7] = (byte)(j | (k << 1) | (c << 2));
            output[8] = (byte)(((f >> 2) & 3) | (((total & 15) >> 2) << 2));
            output[9] = (byte)(m | (check << 1));
        }
    }
}
