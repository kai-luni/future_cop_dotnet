using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace FutureCop.View;

/// <summary>One line <c>gDrawResultsTextBlock</c> drew: text, screen position and colour word.</summary>
public readonly record struct ResultsTextLine(string Text, int X, int Y, int Colour);

/// <summary>
/// The results stat cache behind <c>gScratchBlockPtr</c> (D_8009F68C): the 0xC8-byte block
/// <c>gDrawPlayerResultsScreen</c> allocates on its first draw (gDrawPlayerResultsScreen.c:108-111).
/// </summary>
/// <remarks>
/// Word 0 is the reuse flag (the screen sets it after a completed frame,
/// gDrawPlayerResultsScreen.c:201, and the block decoder reads it, gDrawResultsTextBlock.c:79), word 1
/// is the raw-word cursor the caller resets to 3 on every frame (gDrawPlayerResultsScreen.c:121) and
/// from word 3 on the block holds the raw stat words of the current frame
/// (gDrawResultsTextBlock.c:81-85).
/// </remarks>
public sealed class ResultsTextBlockScratch
{
    /// <summary>The <c>gAllocMemory(0xC8, 3)</c> allocation of gDrawPlayerResultsScreen.c:109 in words.</summary>
    public const int WordCount = 0xC8 / 4;

    private readonly int[] _words = new int[WordCount];

    /// <summary>Word 0: nonzero reuses the cached raw words instead of querying the player.</summary>
    public bool Reuse
    {
        get => _words[0] != 0;
        set => _words[0] = value ? 1 : 0;
    }

    /// <summary>Word 1: the word index the next raw stat is stored at or read from.</summary>
    public int Cursor
    {
        get => _words[1];
        set => _words[1] = value;
    }

    /// <summary>One raw word of the block, i.e. <c>((s32 *)gScratchBlockPtr)[word]</c>.</summary>
    public int this[int word]
    {
        get => _words[word];
        set => _words[word] = value;
    }
}

/// <summary>
/// <c>gDrawResultsTextBlock</c> (func_80027F80, gDrawResultsTextBlock.c:67-106): the results screen's
/// control-coded text block decoder.
/// </summary>
/// <remarks>
/// <para>
/// The first line sits at y = 0x21 and every input byte advances nine pixels. 0x19 draws nothing,
/// 0x1A pulls the line up by four pixels first, 0x1B ends the block (and is never drawn). Bytes below
/// 0x40 index the label table; bytes from 0x40 on subtract 0x40 to form a stat id, fetch the raw word
/// (or reuse the cached one), advance the cursor and format it - ids from 15 on as a 300-tick time,
/// the rest as a decimal. Each drawn line is centred by a quarter of its measured width.
/// </para>
/// </remarks>
public static class ResultsTextBlock
{
    /// <summary>The y of the first line (gDrawResultsTextBlock.c:67).</summary>
    public const int FirstLineY = 0x21;
    /// <summary>The line pitch every input byte adds (gDrawResultsTextBlock.c:105).</summary>
    public const int LinePitch = 9;
    /// <summary>The tightening of code 0x1A (gDrawResultsTextBlock.c:75).</summary>
    public const int TightenStep = 4;
    /// <summary>0x19 skips a line, 0x1A tightens one, 0x1B terminates the block.</summary>
    public const byte SkipLineCode = 0x19, TightenLineCode = 0x1A, EndCode = 0x1B;
    /// <summary>Bytes from here on are stat codes (id = code - 0x40), below it label indices.</summary>
    public const byte FirstStatCode = 0x40;
    /// <summary>Stat ids from here on are 300-tick times, the rest decimals (gDrawResultsTextBlock.c:86).</summary>
    public const int FirstTimeStatId = 0xF;
    /// <summary>The tick bias of the time conversion (gDrawResultsTextBlock.c:87).</summary>
    public const int TimeTickBias = 0x96;
    /// <summary>The tick divisor of the time conversion (gDrawResultsTextBlock.c:88).</summary>
    public const int TimeTicksPerSecond = 300;

    /// <summary>
    /// Decodes one control-coded block and appends the lines it draws.
    /// </summary>
    /// <param name="labels">The label table (<c>gResultsTextTable-&gt;text</c>), indexed by codes below 0x40.</param>
    /// <param name="text">The control-coded stream; ends at its 0x1B byte.</param>
    /// <param name="x">The centre column of the block.</param>
    /// <param name="colour">The text colour; only its low halfword reaches the draw call.</param>
    /// <param name="stat">
    /// The stat reader (<c>gGetPlayerResultsStat</c>, func_80059E9C). A null answer means the caller
    /// has no word for that id: the line keeps its nine-pixel pitch and the raw-word cursor still
    /// steps like gDrawResultsTextBlock.c:85, but the line itself draws nothing (deviation - retail
    /// always answers, so the row would print a value).
    /// </param>
    /// <param name="textWidth">The width measurer (<c>gMeasureTextWidthPx</c>, func_80049340).</param>
    /// <param name="scratch">The <c>gScratchBlockPtr</c> block of the current frame.</param>
    /// <param name="lines">Receives one entry per drawn line, in draw order.</param>
    public static void Draw(IReadOnlyList<string> labels, ReadOnlySpan<byte> text, int x, int colour,
        Func<int, int?> stat, Func<string, int> textWidth, ResultsTextBlockScratch scratch,
        List<ResultsTextLine> lines)
    {
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(stat);
        ArgumentNullException.ThrowIfNull(textWidth);
        ArgumentNullException.ThrowIfNull(scratch);
        ArgumentNullException.ThrowIfNull(lines);

        // gDrawResultsTextBlock.c:70-72: a block that opens with the terminator draws nothing.
        if (text.IsEmpty) return;
        int y = FirstLineY;
        int i = 0;
        int c = text[0];
        if (c == EndCode) return;
        while (true)
        {
            if (c == TightenLineCode) y -= TightenStep;
            else if (c != SkipLineCode) DrawLine(labels, c, x, y, colour, stat, textWidth, scratch, lines);
            // gDrawResultsTextBlock.c:103-106: the cursor steps, the next byte is read, the line moves.
            i++;
            c = i < text.Length ? text[i] : EndCode;
            y += LinePitch;
            if (c == EndCode) break;
        }
    }

    /// <summary>
    /// The (ticks + 150) / 300 conversion of gDrawResultsTextBlock.c:87-88, printed with
    /// <c>gTimeMmSsFormat</c> (D_80010DCC, "%02ld:%02ld"): minutes and seconds of the 300-tick clock.
    /// The PS1 division truncates toward zero, like the C# operators.
    /// </summary>
    public static string FormatTimeMmSs(int ticks)
    {
        int seconds = (ticks + TimeTickBias) / TimeTicksPerSecond;
        return Zeros2(seconds / 60) + ":" + Zeros2(seconds % 60);
    }

    /// <summary>printf "%02ld": two digits, a negative value keeps only its own sign.</summary>
    private static string Zeros2(int value) => value >= 0 && value < 10
        ? "0" + value.ToString(CultureInfo.InvariantCulture)
        : value.ToString(CultureInfo.InvariantCulture);

    /// <summary>One label or stat line of gDrawResultsTextBlock.c:80-101.</summary>
    private static void DrawLine(IReadOnlyList<string> labels, int c, int x, int y, int colour,
        Func<int, int?> stat, Func<string, int> textWidth, ResultsTextBlockScratch scratch,
        List<ResultsTextLine> lines)
    {
        string str;
        if (c >= FirstStatCode)
        {
            int id = c - FirstStatCode;
            int value;
            if (!scratch.Reuse)
            {
                // gDrawResultsTextBlock.c:80-83 fetches and stores; the cursor steps once per stat
                // code whatever the reader answered (:85), so an id the port cannot resolve must not
                // leave the words of the ids behind it shifted.
                // Deviation: such an id draws no line here (retail always has a word to print).
                if (stat(id) is not int fetched)
                {
                    scratch.Cursor = scratch.Cursor + 1;
                    return;
                }
                scratch[scratch.Cursor] = fetched;
                value = fetched;
            }
            else value = scratch[scratch.Cursor];
            scratch.Cursor = scratch.Cursor + 1;
            str = id >= FirstTimeStatId
                ? FormatTimeMmSs(value)
                : value.ToString(CultureInfo.InvariantCulture);
        }
        else str = c < labels.Count ? labels[c] : string.Empty;

        int width = textWidth(str);
        if (width < 0) width += 3;
        lines.Add(new ResultsTextLine(str, x - (width >> 2), y, colour & 0xFFFF));
    }
}

/// <summary>
/// The retail results text table and the control-coded streams it feeds: the label pointer table
/// behind <c>gResultsTextTable</c> (D_8009F2C0), the centre label stream (D_8009ABF0), the centre
/// stat stream (D_8009AC2C) and the two formats (D_8009F2FC, D_80010DCC).
/// </summary>
/// <remarks>
/// gDrawResultsTextBlock.c:14-18 and gDrawPlayerResultsScreen.c:39-52 read these as RAM objects, so the
/// port loads them from the retail executable at run time and never stores the bytes
/// (gDrawResultsTextBlock.c:52-57).
/// </remarks>
public sealed class ResultsTextBlockData
{
    /// <summary>D_8009F2C0: the pointer to the 0x40-entry label pointer table.</summary>
    public const uint LabelTableAddress = 0x8009F2C0;
    /// <summary>D_8009ABF0: <c>gResultsCenterLabelCodes</c>, the centre column's label stream.</summary>
    public const uint CenterLabelCodesAddress = 0x8009ABF0;
    /// <summary>D_8009AC2C: <c>gResultsMiddleStatCodes</c>, the value stream of both player sides.</summary>
    public const uint MiddleStatCodesAddress = 0x8009AC2C;
    /// <summary>D_8009F2FC: <c>gResultsDecimalFormat</c>.</summary>
    public const uint DecimalFormatAddress = 0x8009F2FC;
    /// <summary>D_80010DCC: <c>gTimeMmSsFormat</c>.</summary>
    public const uint TimeMmSsFormatAddress = 0x80010DCC;
    /// <summary><c>struct MenuText27F80 { u8 *text[0x40]; }</c> (gDrawResultsTextBlock.c:10-12).</summary>
    public const int LabelCount = 0x40;
    /// <summary>The executable the table is read from.</summary>
    public const string ExecutableName = "SLUS_007.39";

    private const uint LoadAddress = 0x80010000;
    private const int ExecutableHeaderSize = 0x800;

    private ResultsTextBlockData(IReadOnlyList<string> labels, byte[] centerLabelCodes,
        byte[] middleStatCodes, string decimalFormat, string timeMmSsFormat)
    {
        Labels = labels;
        CenterLabelCodes = centerLabelCodes;
        MiddleStatCodes = middleStatCodes;
        DecimalFormat = decimalFormat;
        TimeMmSsFormat = timeMmSsFormat;
    }

    /// <summary>The 0x40 label strings, indexed by a code below 0x40.</summary>
    public IReadOnlyList<string> Labels { get; }
    /// <summary>The centre column's label stream, up to and including its 0x1B terminator.</summary>
    public byte[] CenterLabelCodes { get; }
    /// <summary>The value stream of a player side, up to and including its 0x1B terminator.</summary>
    public byte[] MiddleStatCodes { get; }
    /// <summary><c>gResultsDecimalFormat</c>: "%ld".</summary>
    public string DecimalFormat { get; }
    /// <summary><c>gTimeMmSsFormat</c>: "%02ld:%02ld".</summary>
    public string TimeMmSsFormat { get; }

    /// <summary>
    /// Reads the table out of a retail executable image. Throws when the image does not carry the
    /// formats <see cref="ResultsTextBlock"/> renders, so a mismatching disc cannot pass silently.
    /// </summary>
    public static ResultsTextBlockData LoadFromExecutable(ReadOnlyMemory<byte> executable)
    {
        var exe = executable.Span;
        uint table = ReadWord(exe, LabelTableAddress);
        var labels = new string[LabelCount];
        for (int i = 0; i < LabelCount; i++) labels[i] = ReadString(exe, ReadWord(exe, table + (uint)i * 4));
        string decimalFormat = ReadString(exe, DecimalFormatAddress);
        string timeMmSsFormat = ReadString(exe, TimeMmSsFormatAddress);
        if (decimalFormat != "%ld" || timeMmSsFormat != "%02ld:%02ld")
            throw new InvalidDataException(
                $"The results formats of {ExecutableName} are \"{decimalFormat}\"/\"{timeMmSsFormat}\", "
                + $"not the \"%ld\"/\"%02ld:%02ld\" that func_80027F80 renders.");
        return new ResultsTextBlockData(labels, ReadStream(exe, CenterLabelCodesAddress),
            ReadStream(exe, MiddleStatCodesAddress), decimalFormat, timeMmSsFormat);
    }

    /// <summary>
    /// The table of the disc image that holds <paramref name="missionPath"/>: the mission lives in the
    /// map directory (PA/) next to the executable, so the mission directory and its parent are searched.
    /// Null when that image is not there, e.g. in an asset-free checkout.
    /// </summary>
    public static ResultsTextBlockData? LoadForMission(string missionPath)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(missionPath));
        for (int up = 0; up < 2 && dir is not null; up++, dir = Path.GetDirectoryName(dir))
        {
            string path = Path.Combine(dir, ExecutableName);
            if (File.Exists(path)) return LoadFromExecutable(File.ReadAllBytes(path));
        }
        return null;
    }

    /// <summary>Offset of a RAM address in the executable image (load address 0x80010000, 0x800 header).</summary>
    private static int Offset(ReadOnlySpan<byte> exe, uint address)
    {
        long offset = address - LoadAddress + ExecutableHeaderSize;
        if (offset < 0 || offset >= exe.Length) return -1;
        return (int)offset;
    }

    private static uint ReadWord(ReadOnlySpan<byte> exe, uint address)
    {
        int offset = Offset(exe, address);
        if (offset < 0 || offset + 4 > exe.Length) return 0;
        return BinaryPrimitives.ReadUInt32LittleEndian(exe[offset..]);
    }

    /// <summary>The NUL-terminated string at a RAM address; empty for a pointer outside the image.</summary>
    private static string ReadString(ReadOnlySpan<byte> exe, uint address)
    {
        int offset = Offset(exe, address);
        if (offset < 0) return string.Empty;
        var rest = exe[offset..];
        int end = rest.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? rest : rest[..end]);
    }

    /// <summary>One control-coded stream: its bytes up to and including the 0x1B terminator.</summary>
    private static byte[] ReadStream(ReadOnlySpan<byte> exe, uint address)
    {
        int offset = Offset(exe, address);
        int end = offset < 0 ? -1 : exe[offset..].IndexOf(ResultsTextBlock.EndCode);
        if (end < 0)
            throw new InvalidDataException($"The results stream at 0x{address:X8} has no 0x1B terminator.");
        return exe.Slice(offset, end + 1).ToArray();
    }
}
