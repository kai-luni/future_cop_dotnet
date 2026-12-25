using System.Buffers.Binary;

namespace FutureCop.Game;

/// <summary>
/// One reusable module-read buffer node as the ring band overlays it. The decompiled C files
/// declare their own node typedef per function, so the managed node carries the fields the
/// band actually reads, with the C offsets named:
///
/// - <see cref="Next"/>: node->next, the word at +0x00 (gServiceModuleReadQueues.c:48-53 walks
///   and clears it, gRecycleModuleReadBuffer.c:49-52 appends through it).
/// - <see cref="Position"/>: node->unk04, the word at +0x04 - the read position
///   gStartNextModuleBufferRead stamps (:65) and gCompleteModuleBufferRead compares against
///   the live position (:79-81, the 0xDEAD offset-mismatch status).
/// - <see cref="Refs"/>: node->count, the word at +0x0C - the reference count
///   gRecycleModuleReadBuffer clears (:45) before appending the node to the reusable list.
/// - <see cref="Data"/>: node->data, the read target at +0x10 (gStartNextModuleBufferRead.c:68
///   passes it to gReadFileSlot); its first word is the node->unk10 word
///   gCompleteModuleBufferRead.c:94 compares against the RVWS stream header 0x53575652.
///
/// Retail chains four of these nodes of stride 0x6014 at boot (gInitModuleStream.c:154-168,
/// D_8009F48 gChainedNodes); the port's whole-image load owns no node supply yet, so a host
/// constructs the nodes it submits.
/// </summary>
public sealed class ModuleReadBufferNode
{
    /// <summary>node->next (+0x00).</summary>
    public ModuleReadBufferNode? Next { get; set; }

    /// <summary>node->unk04 (+0x04): the stamped read position.</summary>
    public int Position { get; set; }

    /// <summary>node->count (+0x0C): the reference count the recycler clears.</summary>
    public int Refs { get; set; }

    /// <summary>node->data (+0x10): the read target buffer; its first word is the node->unk10
    /// word the completion callback's RVWS check reads.</summary>
    public byte[]? Data { get; set; }

    /// <summary>The node->unk10 word (+0x10): the first word of <see cref="Data"/>, 0 when no
    /// data was delivered.</summary>
    public uint HeaderWord => Data is { Length: >= 4 } data
        ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0, 4))
        : 0;
}

/// <summary>
/// One completed-asset node as gPopCompletedModuleAsset overlays it (gPopCompletedModuleAsset.c:
/// struct Node { struct Node *next; s32 value; }): <see cref="Next"/> at +0x00 and
/// <see cref="Value"/> at +0x04, the request block the pop returns. Retail builds these nodes in
/// the loader outside this band (the parser's SDAT arm queues them through
/// gQueueCompletedModuleAsset, func_80028DC0); a host constructs the node it pops.
/// </summary>
public sealed class ModuleAssetNode
{
    /// <summary>node->next (+0x00); also the slot's first word the pool free list links through.</summary>
    public ModuleAssetNode? Next { get; set; }

    /// <summary>node->value (+0x04): the request block the pop returns.</summary>
    public int Value { get; set; }
}

/// <summary>
/// The fixed pool behind gStreamBufferList+0x2C as gPopCompletedModuleAsset and
/// gReturnFixedPoolSlot overlay it (struct LinkState { pad[0x0C]; int count; int *link; }):
/// <see cref="Count"/> at +0x0C and <see cref="Link"/> at +0x10, the free-list head.
/// gInitModuleStream.c:185 installs the pool with func_800194DC(0x280, 8, 1); the boot-time
/// contents of that pool are outside this band's evidence, so it starts empty.
/// </summary>
public sealed class ModuleAssetPool
{
    /// <summary>LinkState.count (+0x0C): the free-slot count func_800195D0 increments.</summary>
    public int Count { get; set; }

    /// <summary>LinkState.link (+0x10): the free-list head.</summary>
    public ModuleAssetNode? Link { get; set; }

    /// <summary>
    /// func_800195D0 gReturnFixedPoolSlot (gReturnFixedPoolSlot.c:35-40): stores the old head
    /// into the slot's first word (:37), installs the slot as the new head (:38) and increments
    /// the count (:39).
    /// </summary>
    public void ReturnFixedPoolSlot(ModuleAssetNode slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        slot.Next = Link;                                               // :37 *link = state->link
        Link = slot;                                                    // :38 state->link = link
        Count = unchecked(Count + 1);                                   // :39 state->count++
    }
}

/// <summary>
/// The retail module-read ring band as one reusable production service: the reusable-buffer rings
/// of gServiceModuleReadQueues (func_80028E58, gServiceModuleReadQueues.c:42-72), the async read
/// scheduling of gStartNextModuleBufferRead (func_80028AB4, gStartNextModuleBufferRead.c:54-70)
/// with its completion callback gCompleteModuleBufferRead (func_80028918,
/// gCompleteModuleBufferRead.c:63-117), the buffer recycler gRecycleModuleReadBuffer
/// (func_800288BC, gRecycleModuleReadBuffer.c:42-53) and the completed-asset pop
/// gPopCompletedModuleAsset (func_800295E8, gPopCompletedModuleAsset.c:51-71) with the fixed-pool
/// return func_800195D0 (gReturnFixedPoolSlot.c:35-40) ported whole on
/// <see cref="ModuleAssetPool"/>.
///
/// Modeled globals: D_800A0B70 gStreamBufferList (the state words below), the four-cell rings
/// D_800A0C20 gModuleReadPendingBuffers and D_800A0C10 gModuleReadCompletedBuffers, and the
/// D_8009F6A0..D_8009F6E8 index/busy/active words. The boot defaults are the gInitModuleStream
/// init (gInitModuleStream.c:170-211): read size 0x6000 (:170), RVWS-seen byte 1 (:171), active
/// stream id -2 (:184), end position -9 when no file slot resolves (:189-195) and end check 1
/// (:211). Retail chains four 0x6014-byte buffer nodes into the reusable list at boot
/// (:154-173); the port's whole-image load owns no node supply, so the list starts empty and a
/// host submits the nodes it wants read.
///
/// The callees outside this band stay explicit adapters the host binds, exactly like the round-8
/// harness binds its recording stand-ins (leaf_queue_r8_harness.c): func_8001D6D0 gSeekFileSlot
/// and func_8001DB60 gReadFileSlot (the host file-slot I/O - the read receives the completion
/// callback the scheduler installs) and func_8002902C gParseStreamedModuleChunks (the parser the
/// pop runs before popping). An unbound adapter is the absent callee: the seek and read simply do
/// not run and the parser pass is skipped. No native PS1 hardware parity is claimed from these
/// stand-ins.
/// </summary>
public sealed class ModuleReadScheduler
{
    /// <summary>Retail ring capacity of D_800A0C10/D_800A0C20 (gStartNextModuleBufferRead.c:63,
    /// gServiceModuleReadQueues.c:53,60, gCompleteModuleBufferRead.c:108: the indices wrap at
    /// four).</summary>
    public const int RingCells = 4;

    /// <summary>The RVWS stream-header word as the completion callback compares it
    /// (gCompleteModuleBufferRead.c:94, 0x53575652 - the little-endian word of the literal bytes
    /// "RVWS", stored unreversed unlike the chunk tags).</summary>
    public const uint RvwsHeaderTag = 0x53575652;

    /// <summary>The status gCompleteModuleBufferRead.c:81 forces on a read-position mismatch.</summary>
    public const int OffsetMismatchStatus = unchecked((int)0xDEAD);

    /// <summary>The status gCompleteModuleBufferRead.c:77 forces when the transferred amount
    /// differs from the read size.</summary>
    public const int SizeMismatchStatus = 5;

    /// <summary>D_800A0C20 gModuleReadPendingBuffers: the four-cell pending ring.</summary>
    public ModuleReadBufferNode?[] PendingBuffers { get; } = new ModuleReadBufferNode?[RingCells];

    /// <summary>D_800A0C10 gModuleReadCompletedBuffers: the four-cell completion ring.</summary>
    public ModuleReadBufferNode?[] CompletedBuffers { get; } = new ModuleReadBufferNode?[RingCells];

    /// <summary>D_8009F6B4 gModuleReadPendingIndex: the pending ring read index.</summary>
    public int PendingReadIndex { get; set; }

    /// <summary>D_8009F6A4 gModuleReadPendingWriteIndex: the pending ring write index.</summary>
    public int PendingWriteIndex { get; set; }

    /// <summary>D_8009F6A0 gModuleReadCompleteIndex: the completion ring read index.</summary>
    public int CompleteReadIndex { get; set; }

    /// <summary>D_8009F6B0 gModuleReadCompleteWriteIndex: the completion ring write index.</summary>
    public int CompleteWriteIndex { get; set; }

    /// <summary>D_8009F6A8 gModuleReadBusy: set before the seek/read of a started buffer and
    /// cleared by the completion callback.</summary>
    public bool Busy { get; set; }

    /// <summary>D_8009F6AC gModuleReadActiveBuffer: the node whose read is in flight.</summary>
    public ModuleReadBufferNode? ActiveBuffer { get; set; }

    /// <summary>D_8009F6E8 gModuleReadEndCheck: the end-check arm of
    /// gCompleteModuleBufferRead.c:89-91 (boot value 1, gInitModuleStream.c:211).</summary>
    public int EndCheck { get; set; } = 1;

    // ---- D_800A0B70 gStreamBufferList state words (offsets per gInitModuleStream.c's State) ----

    /// <summary>state->unk00 (+0x00): the file slot the seek/read run on; negative clears busy in
    /// the completion callback (:72-74) and gates the read start
    /// (gStartNextModuleBufferRead.c:60).</summary>
    public int FileSlot { get; set; }

    /// <summary>state->unk04 (+0x04): the terminal position the completion callback recognizes
    /// (gCompleteModuleBufferRead.c:82-85); boot value -9 when no file slot resolves
    /// (gInitModuleStream.c:189-195).</summary>
    public int EndPosition { get; set; } = -9;

    /// <summary>state->unk08 (+0x08): the module read position.</summary>
    public int ReadPosition { get; set; }

    /// <summary>state->unk0C (+0x0C): the active stream id; -1 disables the completion
    /// callback's RVWS stop check (gCompleteModuleBufferRead.c:94), boot value -2
    /// (gInitModuleStream.c:184).</summary>
    public int ActiveStreamId { get; set; } = -2;

    /// <summary>state->unk10 (+0x10): the reusable-buffer list head the service drains into the
    /// pending ring (gServiceModuleReadQueues.c:48) and the recycler appends to
    /// (gRecycleModuleReadBuffer.c:46-52).</summary>
    public ModuleReadBufferNode? ReusableHead { get; set; }

    /// <summary>state->unk14 (+0x14): the parse list head the service appends completed buffers
    /// to (gServiceModuleReadQueues.c:63-69) and returns (:71).</summary>
    public ModuleReadBufferNode? ParseHead { get; set; }

    /// <summary>state->unk1C (+0x1C): the read size (boot 0x6000, gInitModuleStream.c:170).</summary>
    public int ReadSize { get; set; } = 0x6000;

    /// <summary>state->unk20 (+0x20): the stop byte - gates the reusable-list drain
    /// (gServiceModuleReadQueues.c:47) and the read start (gStartNextModuleBufferRead.c:60), set
    /// by the completion callback on the terminal position (:83), the end check (:91) and the
    /// second RVWS buffer (:98).</summary>
    public bool StopByte { get; set; }

    /// <summary>state->unk2C (+0x2C): the completed-asset node pool (gInitModuleStream.c:185).</summary>
    public ModuleAssetPool AssetPool { get; } = new();

    /// <summary>state->unk30 (+0x30): the completed-asset list head gPopCompletedModuleAsset pops
    /// (gPopCompletedModuleAsset.c:61).</summary>
    public ModuleAssetNode? CompletedAssetHead { get; set; }

    /// <summary>state->unk3C (+0x3C): the RVWS-seen byte - boot 1 (gInitModuleStream.c:171),
    /// cleared by the request tail (gServiceStreamRequestQueue.c:126), set on the first RVWS
    /// buffer (gCompleteModuleBufferRead.c:102); the second RVWS buffer stops and recycles
    /// (:95-100).</summary>
    public bool RvwsSeen { get; set; } = true;

    /// <summary>state->unk4C (+0x4C): the module stream base word the end check compares the
    /// advanced position against (gCompleteModuleBufferRead.c:89).</summary>
    public int StreamBase { get; set; }

    // ---- adapters for the callees outside this band ----

    /// <summary>func_8001D6D0 gSeekFileSlot, called by the read start with (slot, position, 0)
    /// (gStartNextModuleBufferRead.c:67) after the busy byte is set (:66).</summary>
    public Action<int, int, int>? SeekFileSlot { get; set; }

    /// <summary>func_8001DB60 gReadFileSlot, called by the read start with (slot, node, read
    /// size, completion callback) (gStartNextModuleBufferRead.c:68); the managed node stands for
    /// the C node whose node->data region at +0x10 the read fills. The host invokes the received
    /// callback - <see cref="CompleteModuleBufferRead"/> - with the transferred amount and the
    /// status when the read finishes.</summary>
    public Action<int, ModuleReadBufferNode, int, Action<int, int>>? ReadFileSlot { get; set; }

    /// <summary>func_8002902C gParseStreamedModuleChunks, run by the completed-asset pop before
    /// the list is looked at (gPopCompletedModuleAsset.c:58-59) with the low byte of the pop
    /// argument.</summary>
    public Action<int>? ParseStreamedModuleChunks { get; set; }

    /// <summary>
    /// func_80028AB4 gStartNextModuleBufferRead (gStartNextModuleBufferRead.c:54-70): dequeues
    /// the pending ring cell at the read index when it is occupied, the stop byte is clear and
    /// the file slot is nonnegative (:59-60); clears the cell, wraps the read index at four
    /// (:61-63), publishes the node as the active buffer, stamps the live read position into its
    /// +0x04 word (:64-65), sets busy (:66) and calls the seek (:67) and read (:68) adapters with
    /// the completion callback. An empty cell, a set stop byte or a negative file slot leaves
    /// everything untouched.
    /// </summary>
    public void StartNextModuleBufferRead()
    {
        ModuleReadBufferNode? node = PendingBuffers[PendingReadIndex];   // :58
        if (node is not null && !StopByte && FileSlot >= 0)              // :59-60
        {
            PendingBuffers[PendingReadIndex] = null;                     // :61
            PendingReadIndex++;                                          // :62
            if (PendingReadIndex == RingCells) PendingReadIndex = 0;     // :63
            ActiveBuffer = node;                                         // :64
            node.Position = ReadPosition;                                // :65 unk04 = state->unk08
            Busy = true;                                                 // :66
            SeekFileSlot?.Invoke(FileSlot, ReadPosition, 0);             // :67
            ReadFileSlot?.Invoke(FileSlot, node, ReadSize, CompleteModuleBufferRead); // :68
        }
    }

    /// <summary>
    /// func_80028E58 gServiceModuleReadQueues (gServiceModuleReadQueues.c:42-72): with the stop
    /// byte clear (:47), drains the reusable list into the four-cell pending ring, clearing each
    /// node's link on the way (:48-53) and wrapping the write index at four (:52-53), then starts
    /// a read when the cell at the read index is occupied and the loader is idle (:55). A nonzero
    /// low byte of <paramref name="arg"/> drains the completion ring into the tail of the parse
    /// list in ring order (:57-69), wrapping the read index at four (:60-61) and clearing each
    /// cell and link; the argument is a byte, so 0x100 does not collect. Returns the parse list
    /// head (:71).
    /// </summary>
    public ModuleReadBufferNode? ServiceModuleReadQueues(int arg)
    {
        if (!StopByte)                                                   // :47
        {
            while (ReusableHead is { } node)                             // :48
            {
                ReusableHead = node.Next;                                // :49
                node.Next = null;                                        // :50
                PendingBuffers[PendingWriteIndex] = node;                // :51
                PendingWriteIndex++;                                     // :52
                if (PendingWriteIndex == RingCells) PendingWriteIndex = 0; // :53
            }
            if (PendingBuffers[PendingReadIndex] is not null && !Busy)   // :55
                StartNextModuleBufferRead();
        }
        if (unchecked((byte)arg) != 0)                                   // :57 (u8 parameter)
        {
            while (CompletedBuffers[CompleteReadIndex] is { } node)      // :58
            {
                CompletedBuffers[CompleteReadIndex] = null;              // :59
                CompleteReadIndex++;                                     // :60
                if (CompleteReadIndex == RingCells) CompleteReadIndex = 0; // :61
                node.Next = null;                                        // :62
                if (ParseHead is null)                                   // :63-64
                    ParseHead = node;
                else
                {
                    ModuleReadBufferNode p = ParseHead;                   // :65
                    while (p.Next is not null) p = p.Next;               // :66
                    p.Next = node;                                       // :67
                }
            }
        }
        return ParseHead;                                                // :71
    }

    /// <summary>
    /// func_80028918 gCompleteModuleBufferRead (gCompleteModuleBufferRead.c:63-117), the
    /// completion callback the read start installs: a negative file slot clears busy and returns
    /// immediately (:72-74). Otherwise a transferred amount different from the read size forces
    /// status 5 (:77), a read-position mismatch with the node's stamped +0x04 word forces status
    /// 0xDEAD (:79-81) and a transfer landing exactly on the terminal position forces status 0,
    /// sets the stop byte and clears the end check (:82-85). Status 0 advances the position by
    /// the transferred amount (:88), runs the end check against the stream base word (:89-91)
    /// and then the RVWS check (:94-102): the first RVWS-headed buffer sets the seen byte and is
    /// queued, the second sets the stop byte and is recycled unparsed (:95-100); every other
    /// successful buffer joins the completion ring at the write index, wrapping at four
    /// (:106-108). Any other status recycles the node (:111). The tail clears the active buffer
    /// and busy (:114-115) and starts the next read unless the stop byte is set (:116).
    /// </summary>
    /// <param name="arg0">The transferred amount the file slot reports.</param>
    /// <param name="arg1">The reported status, subject to the overrides above.</param>
    public void CompleteModuleBufferRead(int arg0, int arg1)
    {
        if (FileSlot < 0)                                               // :72
        {
            Busy = false;                                                // :73
            return;                                                      // :74
        }
        ModuleReadBufferNode active = ActiveBuffer
            ?? throw new InvalidOperationException(
                "gCompleteModuleBufferRead runs only with an active buffer (gCompleteModuleBufferRead.c:78).");
        if (arg0 != ReadSize) arg1 = SizeMismatchStatus;                 // :77
        int pos = ReadPosition;                                          // :78
        if (pos != active.Position)                                      // :79-80
        {
            arg1 = OffsetMismatchStatus;                                 // :81
        }
        else if (unchecked(arg0 + pos) == EndPosition)                   // :82
        {
            arg1 = 0;                                                    // :83
            StopByte = true;                                             // :84
            EndCheck = 0;                                                // :85
        }
        if (arg1 == 0)                                                   // :87
        {
            ReadPosition = unchecked(ReadPosition + arg0);               // :88
            if (EndCheck != 0 && ReadPosition == StreamBase)             // :89
            {
                EndCheck = 0;                                            // :90
                StopByte = true;                                         // :91
            }
            bool recycled = false;                                       // :93
            if (active.HeaderWord == RvwsHeaderTag && ActiveStreamId != -1) // :94
            {
                if (RvwsSeen)                                            // :95
                {
                    recycled = true;                                     // :96
                    StopByte = true;                                     // :98 unk20 = 1
                    RecycleModuleReadBuffer(active);                     // :100
                }
                else
                {
                    RvwsSeen = true;                                     // :102
                }
            }
            if (!recycled)                                               // :104
            {
                CompletedBuffers[CompleteWriteIndex] = active;           // :106
                CompleteWriteIndex++;                                    // :107
                if (CompleteWriteIndex == RingCells) CompleteWriteIndex = 0; // :108
            }
        }
        else
        {
            RecycleModuleReadBuffer(active);                             // :111
        }
        bool stopped = StopByte;                                         // :113
        ActiveBuffer = null;                                             // :114
        Busy = false;                                                    // :115
        if (!stopped) StartNextModuleBufferRead();                       // :116
    }

    /// <summary>
    /// func_800288BC gRecycleModuleReadBuffer (gRecycleModuleReadBuffer.c:42-53): clears the
    /// node's reference count (:45) and appends it to the tail of the reusable list (:46-52).
    /// The node's own link is not cleared - the caller supplies a detached node (:Unknown).
    /// </summary>
    public void RecycleModuleReadBuffer(ModuleReadBufferNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        node.Refs = 0;                                                   // :45
        if (ReusableHead is null)                                        // :46
        {
            ReusableHead = node;                                         // :47
        }
        else
        {
            ModuleReadBufferNode cur = ReusableHead;                     // :49
            while (cur.Next is not null) cur = cur.Next;                 // :50
            cur.Next = node;                                             // :52
        }
    }

    /// <summary>
    /// func_800295E8 gPopCompletedModuleAsset (gPopCompletedModuleAsset.c:51-71): a nonzero low
    /// byte of <paramref name="arg"/> runs the parser adapter first (:58-59), so an asset the
    /// parser delivers is popped in the same call; the argument is a byte, so 0x300 does not
    /// run it. An empty completed-asset list returns 0 and leaves the pool alone (:61-63).
    /// Otherwise the head's +0x04 value is saved, the head advances (:64-67), the removed node
    /// returns to the fixed pool through the real func_800195D0 (:69) and the value is
    /// returned (:70).
    /// </summary>
    public int PopCompletedModuleAsset(int arg)
    {
        if (unchecked((byte)arg) != 0)                                   // :58 (u8 parameter)
            ParseStreamedModuleChunks?.Invoke(unchecked((byte)arg));     // :59
        ModuleAssetNode? node = CompletedAssetHead;                      // :61
        if (node is null)                                                // :62
            return 0;                                                    // :63
        int value = node.Value;                                          // :64
        CompletedAssetHead = node.Next;                                  // :66-67
        AssetPool.ReturnFixedPoolSlot(node);                             // :69 func_800195D0
        return value;                                                    // :70
    }
}
