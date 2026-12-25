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
/// The port loads the mission image whole, so "file slot 0" is the image itself: the seek records
/// the position the retail CD layer would seek to, and the read copies the scheduler's read size
/// from that position into the node's data buffer and invokes the completion callback the read
/// start installed - synchronously, where retail's DMA completes asynchronously over the following
/// frames. This is a recording stand-in over the whole image, not native PS1 hardware parity: no
/// CD controller, no DMA timing, no short-transfer error model beyond the image end.
/// </para>
/// <para>
/// The adapter also models the resolved-slot state words the boot init leaves when a file slot
/// resolves (gInitModuleStream.c:189-195): <see cref="ModuleReadScheduler.FileSlot"/> takes slot 0
/// (nonnegative, so the read start's gate passes) and
/// <see cref="ModuleReadScheduler.EndPosition"/> takes the image length, the terminal position
/// the completion callback recognizes (gCompleteModuleBufferRead.c:82-85).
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
    private readonly byte[] _image;
    private readonly ModuleReadScheduler _scheduler;

    /// <summary>
    /// Binds the host to <paramref name="scheduler"/> over <paramref name="image"/>: installs the
    /// seek/read adapters, resolves slot 0 to the whole image, sets the terminal position to the
    /// image length and chains the four reusable buffer nodes of the boot supply
    /// (gInitModuleStream.c:154-168, four nodes of stride 0x6014) into the scheduler's reusable
    /// list, each with a data buffer of the scheduler's read size.
    /// </summary>
    public ModuleReadHostAdapter(byte[] image, ModuleReadScheduler scheduler)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(scheduler);
        _image = image;
        _scheduler = scheduler;

        // The resolved-slot state words (gInitModuleStream.c:189-195 with a slot resolved).
        scheduler.FileSlot = 0;                                 // slot 0 = the whole image
        scheduler.EndPosition = image.Length;                   // the terminal position

        scheduler.SeekFileSlot = SeekFileSlot;
        scheduler.ReadFileSlot = ReadFileSlot;

        // The boot supply: four chained nodes (gInitModuleStream.c:154-168). Retail owns the node
        // memory; the port's whole-image load owns no supply, so the host constructs the nodes it
        // submits, each carrying a read-size data buffer (+0x10).
        ModuleReadBufferNode? head = null;
        for (int i = 0; i < ModuleReadScheduler.RingCells; i++)
        {
            var node = new ModuleReadBufferNode { Data = new byte[scheduler.ReadSize] };
            if (head is null)
                head = node;
            else
            {
                ModuleReadBufferNode cur = head;
                while (cur.Next is not null) cur = cur.Next;
                cur.Next = node;
            }
        }
        // Append the supply behind whatever the reusable list already holds (the recycler's nodes
        // keep their places, as retail's list does across requests).
        if (scheduler.ReusableHead is null)
            scheduler.ReusableHead = head;
        else
        {
            ModuleReadBufferNode cur = scheduler.ReusableHead;
            while (cur.Next is not null) cur = cur.Next;
            cur.Next = head;
        }
    }

    /// <summary>The mission image slot 0 resolves to.</summary>
    public byte[] Image => _image;

    /// <summary>The scheduler this host is bound to.</summary>
    public ModuleReadScheduler Scheduler => _scheduler;

    /// <summary>
    /// The parser callee func_8002902C gParseStreamedModuleChunks, invoked by the completed-asset
    /// pop with the low byte of its argument (gPopCompletedModuleAsset.c:58-59). Null leaves the
    /// scheduler's parser adapter unbound - the absent callee, whose pass the pop skips.
    /// </summary>
    public Action<int>? ParseChunks
    {
        get => _parseChunks;
        set
        {
            _parseChunks = value;
            _scheduler.ParseStreamedModuleChunks = value is null ? null : arg => value(arg);
        }
    }

    private Action<int>? _parseChunks;

    /// <summary>Number of seek calls the host has served (test observation of the read starts).</summary>
    public int SeekCount { get; private set; }

    /// <summary>Number of read calls the host has served (test observation of the read starts).</summary>
    public int ReadCount { get; private set; }

    /// <summary>The position of the last seek (func_8001D6D0's position argument).</summary>
    public int LastSeekPosition { get; private set; } = -1;

    /// <summary>The position of the last read (the node's stamped +0x04 word).</summary>
    public int LastReadPosition { get; private set; } = -1;

    /// <summary>
    /// func_8001D6D0 gSeekFileSlot as the whole-image host serves it
    /// (gStartNextModuleBufferRead.c:67): records the position the read start asked for. The image
    /// needs no seek, so nothing else happens.
    /// </summary>
    private void SeekFileSlot(int slot, int position, int mode)
    {
        SeekCount++;
        LastSeekPosition = position;
    }

    /// <summary>
    /// func_8001DB60 gReadFileSlot as the whole-image host serves it
    /// (gStartNextModuleBufferRead.c:68): copies up to the scheduler's read size from the node's
    /// stamped position (+0x04) into the node's data buffer (+0x10) and invokes the completion
    /// callback the read start installed with the transferred amount and status 0. A read that
    /// reaches past the image end transfers only the remaining bytes - the completion callback
    /// then recognizes the terminal position (gCompleteModuleBufferRead.c:82-85) or forces the
    /// size-mismatch status (:77), exactly as the scheduler models it.
    /// </summary>
    private void ReadFileSlot(int slot, ModuleReadBufferNode node, int readSize,
        Action<int, int> completion)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(completion);
        ReadCount++;
        int position = node.Position;
        LastReadPosition = position;
        int transferred = 0;
        if (position >= 0 && position < _image.Length)
        {
            transferred = Math.Min(readSize, _image.Length - position);
            node.Data ??= new byte[readSize];
            Array.Copy(_image, position, node.Data, 0, transferred);
        }
        completion(transferred, 0);
    }
}
