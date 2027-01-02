namespace FutureCop.Game;

/// <summary>
/// The explicit host adapter behind the module-read ring band of <see cref="ModuleReadScheduler"/>:
/// the file-slot callees the scheduler keeps outside its own mechanics - func_8001D6D0
/// gSeekFileSlot and func_8001DB60 gReadFileSlot (gStartNextModuleBufferRead.c:67-68) - bound to
/// the port's whole mission image, plus the boot-time reusable-buffer supply retail chains at
/// gInitModuleStream.c:154-168.
/// </summary>
/// <remarks>
/// <para>
/// The port loads the mission image whole, so "file slot 0" is the image itself: the seek moves the
/// slot's cursor and the read copies from it into the node's data buffer and invokes the completion
/// callback the read start installed - synchronously, where retail's DMA completes asynchronously
/// over the following frames. This is a recording stand-in over the whole image, not native PS1
/// hardware parity: no CD controller, no DMA timing, no media errors.
/// </para>
/// <para>
/// The slot's terminal word <c>gFileSlotTable[i].unk08</c> is the file's byte length:
/// gOpenCdFileSlot (func_8001D424) fills the slot from the <c>CdlFILE</c> that gCdSearchFile
/// returned, and <c>value = gFileTable[0].value</c> is its <c>size</c> word - the ISO9660 directory
/// record's data length. Both slot callees use it as the length: gSeekFileSlot clamps the relative
/// offset to it and gReadFileSlotAsync (func_8001D90C) cuts the transfer at it. The directory
/// length of every shipped mission equals the length of the image the port loads, so
/// <see cref="FileSize"/> is that word, and gInitModuleStream.c:189-195 copies it into
/// <see cref="ModuleReadScheduler.EndPosition"/>, the terminal position the completion callback
/// recognizes (gCompleteModuleBufferRead.c:82-85).
/// </para>
/// <para>
/// The adapter hands the scheduler over as the mission load left it, because the port does not
/// stream that load: the load reads from position 0 until the position reaches the stream base word
/// the <c>CTRL</c> chunk stored (gParseStreamedModuleChunks.c:126-131), or the terminal position
/// when there is none; either stop sets the stop byte and consumes the end check
/// (gCompleteModuleBufferRead.c:82-91).
/// </para>
/// <para>
/// The parser callee func_8002902C gParseStreamedModuleChunks stays a bindable delegate:
/// <see cref="ParseChunks"/> is invoked through the scheduler's
/// <see cref="ModuleReadScheduler.ParseStreamedModuleChunks"/> adapter by the completed-asset pop
/// (gPopCompletedModuleAsset.c:58-59). Null models the absent callee - the parser pass is skipped,
/// exactly like an unbound adapter in the scheduler.
/// </para>
/// </remarks>
public sealed class ModuleReadHostAdapter
{
    /// <summary>gFileSlotTable[i].f00 flag: the slot stands at the end of the file.</summary>
    private const int EndOfFile = 0x100;

    private readonly byte[] _image;
    private readonly ModuleReadScheduler _scheduler;
    private int _slotState = 1;         // gFileSlotTable[0].f00: 1 = open and idle
    private int _cursor;                // gFileSlotTable[0].f0C - f04

    /// <summary>
    /// Binds the host to <paramref name="scheduler"/> over <paramref name="image"/>: installs the
    /// seek/read adapters, resolves slot 0 to the whole image, sets the terminal position to
    /// <see cref="FileSize"/>, leaves the reader words as the mission load does and chains the four
    /// reusable buffer nodes of the boot supply (gInitModuleStream.c:154-168, four nodes of stride
    /// 0x6014) into the scheduler's reusable list, each with a data buffer of the read size.
    /// </summary>
    /// <param name="image">The mission image, exactly as long as the file on the disc.</param>
    /// <param name="scheduler">The scheduler whose callees and words the host provides.</param>
    /// <param name="streamBase">The mission's <c>CTRL</c> stream base word (<c>state-&gt;unk4C</c>), 0 without one.</param>
    public ModuleReadHostAdapter(byte[] image, ModuleReadScheduler scheduler, int streamBase = 0)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(scheduler);
        _image = image;
        _scheduler = scheduler;

        // The resolved-slot state words (gInitModuleStream.c:189-195 with a slot resolved).
        scheduler.FileSlot = 0;                                 // slot 0 = the whole image
        scheduler.EndPosition = FileSize;                       // unk04 = gFileSlotTable[0].unk08

        // The words the finished mission load leaves (gCompleteModuleBufferRead.c:82-91).
        scheduler.StreamBase = streamBase;                      // unk4C
        scheduler.ReadPosition = streamBase != 0 ? streamBase : FileSize;
        scheduler.StopByte = true;
        scheduler.EndCheck = 0;

        scheduler.SeekFileSlot = SeekFileSlot;
        scheduler.ReadFileSlot = ReadFileSlot;

        // The boot supply: four chained nodes (gInitModuleStream.c:154-168), appended behind
        // whatever the reusable list already holds.
        for (int i = 0; i < ModuleReadScheduler.RingCells; i++)
            scheduler.RecycleModuleReadBuffer(new ModuleReadBufferNode { Data = new byte[scheduler.ReadSize] });
    }

    /// <summary>The mission image slot 0 resolves to.</summary>
    public byte[] Image => _image;

    /// <summary>
    /// gFileSlotTable[0].unk08: the file's byte length, the terminal position of its reads (see the
    /// class remarks for the producer).
    /// </summary>
    public int FileSize => _image.Length;

    /// <summary>The scheduler this host is bound to.</summary>
    public ModuleReadScheduler Scheduler => _scheduler;

    /// <summary>
    /// The parser callee func_8002902C gParseStreamedModuleChunks, invoked by the completed-asset
    /// pop with the low byte of its argument (gPopCompletedModuleAsset.c:58-59). Null leaves the
    /// scheduler's parser adapter unbound - the absent callee, whose pass the pop skips.
    /// </summary>
    public Action<int>? ParseChunks
    {
        get => _scheduler.ParseStreamedModuleChunks;
        set => _scheduler.ParseStreamedModuleChunks = value;
    }

    /// <summary>Number of seek calls the host has served (test observation of the read starts).</summary>
    public int SeekCount { get; private set; }

    /// <summary>Number of read calls the host has served (test observation of the read starts).</summary>
    public int ReadCount { get; private set; }

    /// <summary>The position of the last seek (func_8001D6D0's position argument).</summary>
    public int LastSeekPosition { get; private set; } = -1;

    /// <summary>The position of the last read (the node's stamped +0x04 word).</summary>
    public int LastReadPosition { get; private set; } = -1;

    /// <summary>
    /// func_8001D6D0 gSeekFileSlot as the whole-image host serves it (whence 0, the only one the
    /// read start passes, gStartNextModuleBufferRead.c:67): the relative offset clamps to
    /// <c>[0, f08]</c> and a cursor at the length marks the slot end-of-file.
    /// </summary>
    private void SeekFileSlot(int slot, int position, int mode)
    {
        SeekCount++;
        LastSeekPosition = position;
        _cursor = Math.Clamp(position, 0, FileSize);
        _slotState = _cursor >= FileSize ? 1 | EndOfFile : 1;
    }

    /// <summary>
    /// func_8001DB60 gReadFileSlot over func_8001D90C gReadFileSlotAsync as the whole-image host
    /// serves it (gStartNextModuleBufferRead.c:68). A slot at the end of the file refuses the read
    /// with -14 and never runs the callback, so the loader stays busy. Otherwise the transfer is cut
    /// at the length and the callback receives the transferred amount with status 0: the completion
    /// callback recognizes the terminal position (gCompleteModuleBufferRead.c:82-85), which also
    /// overrides the size mismatch of a short last read (:77).
    /// </summary>
    private void ReadFileSlot(int slot, ModuleReadBufferNode node, int readSize,
        Action<int, int> completion)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(completion);
        ReadCount++;
        LastReadPosition = node.Position;
        if ((_slotState & EndOfFile) != 0) return;              // -14
        int transferred = Math.Min(readSize, FileSize - _cursor);
        node.Data ??= new byte[readSize];
        Array.Copy(_image, _cursor, node.Data, 0, transferred);
        _cursor += transferred;
        if (_cursor >= FileSize) _slotState = 1 | EndOfFile;
        completion(transferred, 0);
    }
}
