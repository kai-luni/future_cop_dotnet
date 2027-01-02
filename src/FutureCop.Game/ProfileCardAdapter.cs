using System.Buffers.Binary;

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

/// <summary>The transfer queue of the card manager, as the file layer uses it.</summary>
public interface IProfileCardQueue : IProfileCardDevice
{
    /// <summary>func_8001F37C gGetMcPendingFlag.</summary>
    int PendingFlag { get; }

    /// <summary>func_8001F1B8 gQueueMcOpMode2.</summary>
    void QueueRead(int sector, int sectorCount, byte[] buffer, int offset);

    /// <summary>func_8001F24C gQueueMcOpMode3.</summary>
    void QueueWrite(int sector, int sectorCount, byte[] buffer, int offset);

    /// <summary>func_8001F2E0 gQueueMcOpMode6.</summary>
    void QueueCreate(int sector, int sectorCount, byte[] buffer, int offset);
}

/// <summary>
/// Save/card boundary: the profile title encoder, the directory lookup and allocation, and the named
/// file read and write that queue transfers. Card I/O and status stay behind the device.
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

    private IProfileCardQueue Queue => _device as IProfileCardQueue
        ?? throw new InvalidOperationException("This card device has no transfer queue.");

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

    /// <summary>func_80020DF8 gReadCardSlotState (gReadCardSlotState.c:40-49).</summary>
    public int ReadCardSlotState(int slot)
    {
        if ((uint)slot >= 16) return -1;
        if (_state[slot] == 0) ParseCardDirectory();
        return _state[slot];
    }

    /// <summary>func_80020E68 gFindFreeCardBlockRun (gFindFreeCardBlockRun.c:42-74): first run of free
    /// slots (state 2) that holds <paramref name="size"/> bytes in 0x2000-byte blocks, or 0.</summary>
    public int FindFreeCardBlockRun(int size)
    {
        ParseCardDirectory();
        int blocks = (size + 0x1FFF) >> 13;
        for (int first = 0; first <= 16 - blocks; first++)
        {
            int slot = first;
            while (slot < first + blocks && ReadCardSlotState(slot) == 2) slot++;
            if (slot == first + blocks) return first;
        }
        return 0;
    }

    /// <summary>func_80020F34 gBuildCardFileDirectoryFrame (gBuildCardFileDirectoryFrame.c:33-47): a
    /// single-block file entry in the buffered frame of <paramref name="slot"/>.</summary>
    public void BuildCardFileDirectoryFrame(ReadOnlySpan<byte> filename, int slot)
    {
        Span<byte> frame = _device.DirectoryFrames.Span.Slice((slot - 1) * 0x80, 0x80);
        frame.Clear();
        frame[0] = 0x51;
        BinaryPrimitives.WriteInt32LittleEndian(frame[4..], 0x2000);
        BinaryPrimitives.WriteUInt16LittleEndian(frame[8..], 0xFFFF);
        int length = filename.IndexOf((byte)0);
        (length < 0 ? filename : filename[..length]).CopyTo(frame[10..]);
        frame[0x7F] = MemoryCardManager.FrameChecksum(frame);
    }

    /// <summary>func_80020D3C gQueueCardFileRead (gQueueCardFileRead.c:41-61): sectors queued, or 0.</summary>
    public int QueueCardFileRead(ReadOnlySpan<byte> filename, byte[] buffer, int offset, int length)
    {
        if (length == 0) return 0;
        int slot = FindCardFileSlot(filename);
        if (slot == 0) return 0;
        int sectors = (length + 0x7F) >> 7;
        Queue.QueueRead(slot << 6, sectors, buffer, offset);
        return Queue.PendingFlag == 0 ? sectors : 0;
    }

    /// <summary>
    /// func_80020FDC gQueueCardFileWrite (gQueueCardFileWrite.c:63-100): rewrites the named file, or
    /// allocates a slot and builds its directory frame first. Returns 0x2000 when the transfer was
    /// queued, 0 when there is no slot or the queue refused it. The device path retail formats into a
    /// stack buffer is never read.
    /// </summary>
    public int QueueCardFileWrite(ReadOnlySpan<byte> filename, byte[] buffer, int offset, int length)
    {
        int sectors = (length + 0x7F) >> 7;
        int slot = FindCardFileSlot(filename);
        if (slot != 0) Queue.QueueWrite(slot << 6, sectors, buffer, offset);
        else
        {
            slot = FindFreeCardBlockRun(length);
            if (slot == 0) return 0;
            BuildCardFileDirectoryFrame(filename, slot);
            Queue.QueueCreate(slot << 6, sectors, buffer, offset);
        }
        return Queue.PendingFlag == 0 ? 0x2000 : 0;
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
