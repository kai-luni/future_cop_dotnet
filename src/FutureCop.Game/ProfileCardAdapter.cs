namespace FutureCop.Game;

/// <summary>The externally supplied buffered card state and card-result check.</summary>
public interface IProfileCardDevice
{
    /// <summary>gIsCardResultUsable (func_80020A9C); the lookup passes 1.</summary>
    int IsCardResultUsable(int argument);

    /// <summary>Fifteen writable 0x80-byte buffered directory frames, in card order.</summary>
    Memory<byte> DirectoryFrames { get; }

    /// <summary>The six-byte runtime label D_8009F260 used for free slots.</summary>
    ReadOnlyMemory<byte> EmptySlotLabel { get; }
}

/// <summary>
/// Save/card boundary for the profile title encoder and directory lookup. Card I/O and status
/// remain external; this class does not implement the profile-save UI or card transfers.
/// </summary>
public sealed class ProfileCardAdapter
{
    private static readonly byte[] SlotZeroLabel = System.Text.Encoding.ASCII.GetBytes("UNKNOWNA\0");
    private static readonly byte[] FileSecondaryLabel = System.Text.Encoding.ASCII.GetBytes("UNKNOWNB\0");
    private static readonly byte[] OtherSlotLabel = System.Text.Encoding.ASCII.GetBytes("UNKNOWNC\0");
    private readonly IProfileCardDevice _device;
    private readonly int[] _state = new int[16];
    private readonly byte[][] _primary = new byte[16][];
    private readonly byte[][] _secondary = new byte[16][];

    public ProfileCardAdapter(IProfileCardDevice device)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        for (int i = 0; i < 16; i++)
        {
            // gInitMcState.c initializes primary and secondary pointers 0x40 bytes apart.
            _primary[i] = new byte[0x40];
            _secondary[i] = new byte[0x40];
        }
    }

    /// <summary>Calls the already-ported func_800822CC at the profile image boundary.</summary>
    public void EncodeProfileTitle(Span<byte> image, ReadOnlySpan<byte> title) =>
        ProfileNameGlyphEncoder.EncodeProfileNameGlyphs(image, title);

    /// <summary>
    /// func_80020C90: check status, rebuild directory, scan state-1 names in slot order.
    /// Both a slot-zero match and a miss return zero (gFindCardFileSlot.c:45-67).
    /// </summary>
    public int FindCardFileSlot(ReadOnlySpan<byte> filename)
    {
        if (_device.IsCardResultUsable(1) == 0)
            return 0;
        ParseCardDirectory();
        for (int i = 0; i < 16; i++)
        {
            if (_state[i] == 1 && NamesEqual(filename, _primary[i]))
                return i;
        }
        return 0;
    }

    private static bool NamesEqual(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
    {
        int leftEnd = left.IndexOf((byte)0);
        int rightEnd = right.IndexOf((byte)0);
        // The input span end represents its terminating NUL; slot buffers have a fixed extent.
        if (leftEnd < 0) leftEnd = left.Length;
        if (rightEnd < 0)
            throw new InvalidOperationException("Card directory name has no terminator in its slot buffer.");
        return left.Slice(0, leftEnd).SequenceEqual(right.Slice(0, rightEnd));
    }

    // gParseCardDirectory.c:63-115. Labels A/B/C are the nine disc bytes at D_80010AE8,
    // D_80010AF4 and D_80010B00. Preserve the other bytes in each persistent label buffer.
    private void ParseCardDirectory()
    {
        Span<byte> frames = _device.DirectoryFrames.Span;
        ReadOnlySpan<byte> empty = _device.EmptySlotLabel.Span;
        if (frames.Length < 15 * 0x80 || empty.Length < 6)
            throw new ArgumentException("Card directory requires fifteen frames and a six-byte empty label.");
        _state[0] = 1;
        SlotZeroLabel.AsSpan().CopyTo(_primary[0]);
        SlotZeroLabel.AsSpan().CopyTo(_secondary[0]);
        for (int slot = 1; slot < 16; slot++)
        {
            Span<byte> frame = frames.Slice((slot - 1) * 0x80, 0x80);
            byte checksum = 0;
            for (int j = 0; j < 0x7f; j++) checksum ^= frame[j];
            if (checksum != frame[0x7f]) frame[0] = 0x53;
            switch (frame[0])
            {
                case 0xa0:
                case 0xa1:
                case 0xa3:
                    _state[slot] = 2;
                    empty.Slice(0, 6).CopyTo(_primary[slot]);
                    empty.Slice(0, 6).CopyTo(_secondary[slot]);
                    break;
                case 0x51:
                    _state[slot] = 1;
                    frame.Slice(10, 20).CopyTo(_primary[slot]);
                    FileSecondaryLabel.AsSpan().CopyTo(_secondary[slot]);
                    break;
                default:
                    _state[slot] = 1;
                    OtherSlotLabel.AsSpan().CopyTo(_primary[slot]);
                    OtherSlotLabel.AsSpan().CopyTo(_secondary[slot]);
                    break;
            }
        }
    }
}
