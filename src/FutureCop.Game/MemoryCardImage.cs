namespace FutureCop.Game;

/// <summary>
/// Host stand-in for the card in slot 1: a raw 128 KiB image, 0x400 sectors of 0x80 bytes in card
/// order, with no header. The game itself writes the format, directory and save data through it. A
/// null path is an empty slot. A missing file reads as a blank, i.e. unformatted, card and is created
/// by the first sector write.
/// Not verified against hardware: every operation finishes on the next vblank, a host I/O error is
/// reported as a card error (0x8000), and the BIOS bad-sector remapping is not modelled.
/// </summary>
public sealed class MemoryCardImage : IMemoryCardBios
{
    public const int SizeBytes = 0x20000;
    private enum Operation { None, Info, Load, Read, Write }

    private readonly string? _path;
    private bool _newCard;
    private bool _allowNewCard;
    private Operation _operation;
    private int _sector;
    private Memory<byte> _readBuffer;
    private ReadOnlyMemory<byte> _writeBuffer;

    /// <exception cref="InvalidDataException">The file exists but is not a raw 128 KiB image; it is left alone.</exception>
    public MemoryCardImage(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        var file = new FileInfo(path);
        if (file.Exists && file.Length != SizeBytes)
            throw new InvalidDataException($"{path} is {file.Length} bytes, not a raw {SizeBytes}-byte memory card image.");
        _path = file.FullName;
        _newCard = true;
    }

    /// <summary>Opens the image, or reports why it is unusable and leaves the slot empty.</summary>
    public static MemoryCardImage Open(string? path, TextWriter error)
    {
        try { return new MemoryCardImage(path); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            error.WriteLine($"Memory card unavailable: {ex.Message}");
            return new MemoryCardImage(null);
        }
    }

    public bool CardInfo(int channel) => Start(Operation.Info, 0);
    public bool CardLoad(int channel) => Start(Operation.Load, 0);

    public bool ReadSector(int channel, int sector, Memory<byte> buffer)
    {
        if (!Start(Operation.Read, sector)) return false;
        _readBuffer = buffer;
        return true;
    }

    public bool WriteSector(int channel, int sector, ReadOnlyMemory<byte> buffer)
    {
        if (!Start(Operation.Write, sector)) return false;
        _writeBuffer = buffer;
        return true;
    }

    public void AllowNewCard() => _allowNewCard = true;

    private bool Start(Operation operation, int sector)
    {
        if (_operation != Operation.None) return false;
        _operation = operation;
        _sector = sector;
        return true;
    }

    public (int Software, int Hardware) CompleteOperation()
    {
        Operation operation = _operation;
        _operation = Operation.None;
        if (operation == Operation.None) return (0, 0);
        bool service = operation is Operation.Info or Operation.Load;
        if (_path is null) return (service ? 0x100 : 0, 0x100);

        bool allow = _allowNewCard;
        _allowNewCard = false;
        if (_newCard && !allow) return (service ? 0x2000 : 0, 0x2000);
        try
        {
            switch (operation)
            {
                case Operation.Load:
                    Span<byte> magic = stackalloc byte[2];
                    Transfer(0, magic);
                    // The sector read succeeds either way; only the service reports "unformatted".
                    return (magic[0] == 'M' && magic[1] == 'C' ? 4 : 0x2000, 4);
                case Operation.Read:
                    Transfer(_sector, _readBuffer.Span);
                    break;
                case Operation.Write:
                    _newCard = false;
                    if (_writeBuffer.IsEmpty) break;
                    Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                    using (var file = new FileStream(_path, FileMode.OpenOrCreate, FileAccess.Write))
                    {
                        if (file.Length == 0) file.SetLength(SizeBytes);
                        file.Position = _sector * MemoryCardManager.SectorBytes;
                        file.Write(_writeBuffer.Span);
                    }
                    break;
            }
            return (service ? 4 : 0, 4);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (service ? 0x8000 : 0, 0x8000);
        }
    }

    private void Transfer(int sector, Span<byte> buffer)
    {
        if (!File.Exists(_path))
        {
            buffer.Clear();
            return;
        }
        using var file = new FileStream(_path, FileMode.Open, FileAccess.Read);
        file.Position = sector * MemoryCardManager.SectorBytes;
        file.ReadExactly(buffer);
    }
}
