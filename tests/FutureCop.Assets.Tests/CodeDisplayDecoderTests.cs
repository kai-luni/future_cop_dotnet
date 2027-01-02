using System.Text;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Transfers the round-8 QEMU case test_8007F128 (leaf_queue_r8_harness.c:1024-1048) for
/// gDecodeCodeDisplay (func_8007F128, gDecodeCodeDisplay.c:34-98) to the managed production path
/// <see cref="CodeDisplayDecoder"/>, together with the retail-table vectors and the draw-argument
/// vectors of the two verified callers. The producer is the ten packed code bytes at D_800A3938,
/// the consumer is the func_800788F0 text-draw adapter; every expectation is worked from the C
/// unit body and the retail tables read out of SLUS_007.39 (D_8009C1AC at file 0x8C9AC,
/// D_8009C1BC at file 0x8C9BC), not from the port's output. The harness fixture is kept: the
/// synthetic alphabets "ABCDEFGHJKLMNPQR"/"01234567" the harness installs over the retail globals
/// (leaf_queue_r8_harness.c:1026-1032) are passed as the table arguments, exactly where the C
/// reads the overwritten globals.
/// </summary>
public sealed class CodeDisplayDecoderTests
{
    /// <summary>The harness alphabets (leaf_queue_r8_harness.c:1026-1027).</summary>
    private static readonly byte[] HarnessHexTable = Encoding.ASCII.GetBytes("ABCDEFGHJKLMNPQR");
    private static readonly byte[] HarnessOctTable = Encoding.ASCII.GetBytes("01234567");

    /// <summary>Ten zero bytes: lk_fill(gPackedPasswordBytes, 0, ...) (leaf_queue_r8_harness.c:1033).</summary>
    private static byte[] ZeroBytes() => new byte[CodeDisplayDecoder.PackedByteCount];

    /// <summary>Ten 0xFF bytes: lk_fill(gPackedPasswordBytes, 0xFF, ...) (leaf_queue_r8_harness.c:1045).</summary>
    private static byte[] FfBytes()
    {
        var bytes = new byte[CodeDisplayDecoder.PackedByteCount];
        bytes.AsSpan().Fill(0xFF);
        return bytes;
    }

    /// <summary>The drawn string up to its NUL, like drawn_is of the harness (:1015-1021).</summary>
    private static string TextUpToNul(byte[] captured)
    {
        int len = captured.AsSpan().IndexOf((byte)0);
        Assert.True(len >= 0, "the decoded display is NUL-terminated");
        return Encoding.ASCII.GetString(captured, 0, len);
    }

    /// <summary>Recording stand-in for the func_800788F0 adapter; not a hardware parity claim.</summary>
    private sealed class RecordingTextDraw
    {
        public readonly List<byte[]> Texts = new();
        public readonly List<int[]> Args = new();

        public void Draw(ReadOnlySpan<byte> text, int x, int y, int colour, int arg4, int alignX, int alignY, int font)
        {
            Texts.Add(text.ToArray());
            Args.Add(new[] { x, y, colour, arg4, alignX, alignY, font });
        }
    }

    // leaf_queue_r8_harness.c:1035-1044 (test_8007F128 phase 1): ten zero bytes through the
    // harness alphabets decode to "A1C3E5G7J1" - the position offset shows because (0 + i) indexes
    // the tables - and gDecodeCodeDisplay(1, 2, 3, 4, 5, 6) forwards the draw arguments in the
    // fixed order x, y, colour, constant 0, alignX, alignY, font last (gDecodeCodeDisplay.c:97).
    [Fact]
    public void Round8ZeroBytesShowThePositionOffsetAndTheFixedArgumentOrder()
    {
        var draw = new RecordingTextDraw();

        CodeDisplayDecoder.DrawCodeDisplay(ZeroBytes(), 1, 2, 3, 4, 5, 6,
            HarnessHexTable, HarnessOctTable, draw.Draw);

        Assert.Single(draw.Texts);
        Assert.Equal("A1C3E5G7J1", TextUpToNul(draw.Texts[0]));
        Assert.Equal(0, draw.Texts[0][CodeDisplayDecoder.PackedByteCount]); // the NUL at buf[10]
        Assert.Equal(new[] { 1, 2, 3, 0, 5, 6, 4 }, draw.Args[0]);
    }

    // leaf_queue_r8_harness.c:1045-1047 (test_8007F128 phase 2): ten 0xFF bytes decode to
    // "R0B2D4F6H0" - (0xFF + i) wraps inside each table through the & 0xF / & 7 masks
    // (gDecodeCodeDisplay.c:59-62) - with all draw arguments zero.
    [Fact]
    public void Round8FfBytesWrapInsideEachTable()
    {
        var draw = new RecordingTextDraw();

        CodeDisplayDecoder.DrawCodeDisplay(FfBytes(), 0, 0, 0, 0, 0, 0,
            HarnessHexTable, HarnessOctTable, draw.Draw);

        Assert.Single(draw.Texts);
        Assert.Equal("R0B2D4F6H0", TextUpToNul(draw.Texts[0]));
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0, 0 }, draw.Args[0]);
    }

    // Retail-table vectors, worked from the C masks (gDecodeCodeDisplay.c:59-62) and the disc
    // tables D_8009C1AC "STCFGMBHRJDKLNQP" / D_8009C1BC "EIARUYOL" (SLUS_007.39 file 0x8C9AC /
    // 0x8C9BC), not from the port output.
    [Theory]
    [InlineData("00000000000000000000", "SICRGYBLRI")]       // (0 + i): even & 0xF, odd & 7
    [InlineData("FFFFFFFFFFFFFFFFFFFF", "PETAFUMOHE")]       // (0xFF + i) wraps in both tables
    [InlineData("00010203040506070809", "SAGORALOSA")]       // i = 8: sum 16 wraps to cell 0 of the 16-entry table
    public void RetailTablesDecodeThePositionDependentAlphabet(string packedHex, string expected)
    {
        var draw = new RecordingTextDraw();

        CodeDisplayDecoder.DrawCodeDisplay(Convert.FromHexString(packedHex), 0, 0, 0, 0, 0, 0,
            CodeDisplayDecoder.HexDigitTable, CodeDisplayDecoder.OctalDigitTable, draw.Draw);

        Assert.Single(draw.Texts);
        Assert.Equal(expected, TextUpToNul(draw.Texts[0]));
    }

    // gDecodeCodeDisplay.c:36,96: the retail buf is u8 buf[12]; the loop writes indices 0-9 and
    // buf[i] = 0 writes the NUL at index 10, so index 11 is never written. Only the first ten
    // packed bytes are read (the do-while runs exactly ten iterations, :58-95).
    [Fact]
    public void DecodeWritesOnlyIndicesZeroThroughTenAndReadsOnlyTenBytes()
    {
        var display = new byte[CodeDisplayDecoder.DisplayBufferBytes];
        display.AsSpan().Fill(0xCC);
        var packed = new byte[CodeDisplayDecoder.DisplayBufferBytes];
        packed.AsSpan().Fill(0xEE); // sentinels past the ten bytes the C loop reads
        packed.AsSpan(0, CodeDisplayDecoder.PackedByteCount).Clear();

        CodeDisplayDecoder.DecodeCodeDisplay(packed, display,
            CodeDisplayDecoder.HexDigitTable, CodeDisplayDecoder.OctalDigitTable);

        Assert.Equal("SICRGYBLRI", Encoding.ASCII.GetString(display, 0, CodeDisplayDecoder.PackedByteCount));
        Assert.Equal(0, display[CodeDisplayDecoder.PackedByteCount]);        // the NUL at buf[10]
        Assert.Equal(0xCC, display[CodeDisplayDecoder.DisplayBufferBytes - 1]); // buf[11] untouched
    }

    // The verified code-entry caller: the command-0 draw of func_8007F1F8 calls
    // func_8007F128(0xA0, 0xAD, 0xF, 2, 4, 8) (gUpdatePasswordScreen.c:193), which forwards
    // (buf, 0xA0, 0xAD, 0xF, 0, 4, 8, 2) to func_800788F0 (gDecodeCodeDisplay.c:97).
    [Fact]
    public void CodeEntryScreenCallerDrawArguments()
    {
        var draw = new RecordingTextDraw();

        CodeDisplayDecoder.DrawCodeDisplay(ZeroBytes(), 0xA0, 0xAD, 0xF, 2, 4, 8,
            CodeDisplayDecoder.HexDigitTable, CodeDisplayDecoder.OctalDigitTable, draw.Draw);

        Assert.Single(draw.Texts);
        Assert.Equal("SICRGYBLRI", TextUpToNul(draw.Texts[0]));
        Assert.Equal(new[] { 0xA0, 0xAD, 0xF, 0, 4, 8, 2 }, draw.Args[0]);
    }

    // The verified profile caller: func_80080038 draws the decoded code with
    // func_8007F128(0xA0, 0x25, 0xF, 2, 4, 8) when gSaveProfileImage->st944 != 0
    // (gDrawProfileDetailScreen.c:376-378).
    [Fact]
    public void ProfileDetailScreenCallerDrawArguments()
    {
        var draw = new RecordingTextDraw();

        CodeDisplayDecoder.DrawCodeDisplay(ZeroBytes(), 0xA0, 0x25, 0xF, 2, 4, 8,
            CodeDisplayDecoder.HexDigitTable, CodeDisplayDecoder.OctalDigitTable, draw.Draw);

        Assert.Single(draw.Texts);
        Assert.Equal("SICRGYBLRI", TextUpToNul(draw.Texts[0]));
        Assert.Equal(new[] { 0xA0, 0x25, 0xF, 0, 4, 8, 2 }, draw.Args[0]);
    }

    /// <summary>SLUS_007.39 via FUTURECOP_SLUS, with the reference-checkout fallback.</summary>
    private static byte[]? LoadSlus()
    {
        var candidates = new[]
        {
            Environment.GetEnvironmentVariable("FUTURECOP_SLUS"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "git", "future-cop-lapd-ps1", "baseroms", "us", "SLUS_007.39"),
        };
        foreach (var c in candidates)
            if (!string.IsNullOrEmpty(c) && File.Exists(c)) return File.ReadAllBytes(c);
        return null;
    }

    // Pins the retail tables byte-for-byte against the disc image: D_8009C1AC (16 bytes) at file
    // offset 0x8C9AC and D_8009C1BC (8 bytes) at 0x8C9BC, with the address-to-offset formula
    // address - 0x80010000 + 0x800 (asm/us/main.s:163257-163267 lists the same words).
    [Fact]
    public void RetailTablesMatchTheDiscImage()
    {
        Assert.Equal(CodeDisplayDecoder.HexDigitTableFileOffset, (int)(CodeDisplayDecoder.HexDigitTableAddress - 0x80010000u + 0x800u));
        Assert.Equal(CodeDisplayDecoder.OctalDigitTableFileOffset, (int)(CodeDisplayDecoder.OctalDigitTableAddress - 0x80010000u + 0x800u));
        Assert.Equal(16, CodeDisplayDecoder.HexDigitTableBytes.Length);
        Assert.Equal(8, CodeDisplayDecoder.OctalDigitTableBytes.Length);

        var exe = LoadSlus();
        if (exe is null)
        {
            Assert.NotEqual("1", Environment.GetEnvironmentVariable("FC_REQUIRE_RETAIL"));
            return;
        }

        Assert.Equal("PS-X EXE", Encoding.ASCII.GetString(exe, 0, 8));
        Assert.Equal(exe.AsSpan(CodeDisplayDecoder.HexDigitTableFileOffset, 16).ToArray(),
            CodeDisplayDecoder.HexDigitTableBytes);
        Assert.Equal(exe.AsSpan(CodeDisplayDecoder.OctalDigitTableFileOffset, 8).ToArray(),
            CodeDisplayDecoder.OctalDigitTableBytes);
    }
}
