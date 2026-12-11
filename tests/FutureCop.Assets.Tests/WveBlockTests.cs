using System.Buffers.Binary;
using System.Globalization;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The block decoder is checked against the decomp repo's harness, which links the
/// unmodified func_80089A88 and func_80089BBC. Both sides read the same vector file:
/// one VLC0 symbol table and one complete block stream per case.
/// </summary>
public class WveBlockTests
{
    private static string FixturePath() => Path.Combine(AppContext.BaseDirectory, "golden", "wve-block.vectors");

    private sealed record Row(string Id, ushort[] Input, int Words, long Sum, ushort[] Head);

    private static (ushort[] Symbols, List<Row> Rows) Load()
    {
        ushort[] symbols = Array.Empty<ushort>();
        var rows = new List<Row>();
        foreach (string raw in File.ReadAllLines(FixturePath()))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts[0] == "SYMBOLS")
            {
                symbols = ToWords(parts[1]);
                continue;
            }

            if (parts[0] != "CASE" || parts.Length < 6) throw new InvalidDataException("bad row: " + line);
            rows.Add(new Row(
                parts[1],
                ToWords(parts[2]),
                int.Parse(parts[3], CultureInfo.InvariantCulture),
                long.Parse(parts[4], CultureInfo.InvariantCulture),
                ToWords(parts[5])));
        }

        Assert.Equal(WveVlcTable.SymbolCount, symbols.Length);
        Assert.NotEmpty(rows);
        return (symbols, rows);
    }

    private static ushort[] ToWords(string hex)
    {
        byte[] bytes = Convert.FromHexString(hex);
        var words = new ushort[bytes.Length / 2];
        for (int i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i * 2, 2));
        return words;
    }

    [Fact]
    public void SymbolTableCarriesTheExpectedSymbols()
    {
        var (symbols, _) = Load();
        Assert.Equal(0xFE00, symbols[2]); // End of block as the VLC0 chunk encodes it.
        Assert.Contains((ushort)0x7C1F, symbols); // Literal escape.
    }

    [Fact]
    public void DecodedStreamsMatchTheRetailSequence()
    {
        var (symbols, rows) = Load();
        WveVlcTable table = WveVlcTable.Build(symbols);
        foreach (Row row in rows)
        {
            ushort[] output = WveBlockDecoder.Decode(table, row.Input);
            long sum = 0;
            foreach (ushort word in output) sum += word;
            Assert.Equal(row.Words, output.Length);
            Assert.Equal(row.Sum, sum);
            Assert.Equal(row.Head, output.Take(row.Head.Length).ToArray());
        }
    }

    [Fact]
    public void TrailerIsAlwaysSixtyFourEndOfBlockWords()
    {
        var (symbols, rows) = Load();
        WveVlcTable table = WveVlcTable.Build(symbols);
        ushort[] output = WveBlockDecoder.Decode(table, rows[0].Input);
        for (int i = 0; i < WveBlockDecoder.TrailerWords; i++)
        {
            Assert.Equal(WveBlockDecoder.EndOfBlock, output[output.Length - 1 - i]);
        }
    }

    /// <summary>
    /// func_80089BBC reads both tables through gMovieVlcTableA/gMovieVlcTableB, so
    /// the decomp harness (test_80089BBC) points them at its own tables and seeds
    /// three entries. This builds that state in a fresh instance: a zero symbol
    /// list keeps retail data out, and every slot the vectors do not configure
    /// holds a fixed non-escape filler, so an index read from the wrong bit
    /// position consumes bits and ends as a read past the stream.
    /// </summary>
    private static WveVlcTable SyntheticTable()
    {
        WveVlcTable table = WveVlcTable.Build(new ushort[WveVlcTable.SymbolCount]);
        Array.Fill(table.LengthsA, (byte)13);
        Array.Fill(table.ValuesA, (ushort)0);
        Array.Fill(table.LengthsB, (byte)9);
        Array.Fill(table.ValuesB, (ushort)0);
        table.LengthsA[5122] = 3;
        table.ValuesA[5122] = 0x2468;
        table.LengthsB[329] = 2;
        table.ValuesB[329] = WveBlockDecoder.Literal;
        table.LengthsA[7166] = 2;
        table.ValuesA[7166] = WveBlockDecoder.EndOfBlock;
        return table;
    }

    private static void AssertCompactStream(ushort[] stream, params ushort[] decoded)
    {
        ushort[] original = (ushort[])stream.Clone();
        ushort[] expected = decoded
            .Concat(Enumerable.Repeat(WveBlockDecoder.EndOfBlock, WveBlockDecoder.TrailerWords))
            .ToArray();
        Assert.Equal(expected, WveBlockDecoder.Decode(SyntheticTable(), stream));
        Assert.Equal(original, stream);
    }

    [Fact]
    public void ImmediateTerminatorEmitsTheHeaderAndPadding()
    {
        // test_80089BBC end[12]: words 0/1 are copied, word 2 (7) is the DC prefix,
        // word 3 (0xBAD0) is reserved and skipped, and the reservoir 0x7FC0,0x0000
        // already starts with 0111111111, the 0x1FF terminator. No block is
        // emitted, so the prefix never reaches the output.
        ushort[] stream = { 0xACE1, 0x0087, 7, 0xBAD0, 0x7FC0, 0, 0, 0, 0, 0, 0, 0 };

        AssertCompactStream(stream, 0xACE1, 0x0087);
    }

    [Fact]
    public void CompactStreamDecodesAcrossTheLiteralEscapeRefill()
    {
        // test_80089BBC stream[12]: the reservoir 0x5568,0x0524 holds
        // 0101010101 | 101 | 00000000 10 | 1001001000110100 | 11 | 0111111111
        // — block code 0x155, primary entry 5122 (0x2468, three bits), a secondary
        // escape (index 329 = 0x7C1F) whose literal word 0x9234 is the reservoir's
        // last nine bits plus the first seven of the refilled 0x69BF, then primary
        // entry 7166 (end of block) and the 0x1FF terminator. The secondary
        // escape's eight-bit shift is what makes the reservoir cross into 0x69BF,
        // and 0xE000 is refilled after the literal.
        ushort[] stream = { 0x1234, 0xFEDC, 5, 0xBEEF, 0x5568, 0x0524, 0x69BF, 0xE000, 0, 0, 0, 0 };

        AssertCompactStream(stream, 0x1234, 0xFEDC, 0x1555, 0x2468, 0x9234, 0xFE00);
    }

    [Fact]
    public void TruncatedStreamIsRejected()
    {
        var (symbols, rows) = Load();
        WveVlcTable table = WveVlcTable.Build(symbols);
        ushort[] truncated = rows[0].Input.Take(rows[0].Input.Length / 2).ToArray();
        Assert.Throws<InvalidDataException>(() => WveBlockDecoder.Decode(table, truncated));
    }

    [Fact]
    public void BuildRejectsIncompleteSymbolLists()
    {
        Assert.Throws<ArgumentException>(() => WveVlcTable.Build(new ushort[16]));
        Assert.Throws<ArgumentException>(() => WveVlcTable.ReadSymbols(new byte[16]));
    }
}