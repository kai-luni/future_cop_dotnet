using System.Buffers.Binary;

namespace FutureCop.Assets;

/// <summary>
/// One retail CVK resource node as the registration band reads it. The decompiled C files
/// declare their own node typedef per function, so the managed node carries the fields each
/// function actually reads, with the C offsets named:
///
/// - <see cref="Tag"/>: node->tag, the word at +0x18 of gRegisterCvkChunk.c's Node
///   (gRegisterCvkChunk.c:60) - 'Cvkh' 0x43766B68, 'Cvkb' 0x43766B62, 'Cshd' 0x43736864.
/// - <see cref="Id"/>: Obj.id, the word at +0x1C of gRegisterPendingCvkPair.c
///   (gRegisterPendingCvkPair.c:48) - the group id the pair match and the CSHD lookup use.
/// - <see cref="Data"/>: the word at +0x00 read as a buffer - node->data of gRegisterCvkChunk.c
///   (the Cshd first-halfword check at :70 and the header gFindCshdSoundGroup.c:58 walks) and,
///   for a Cvkh node, Obj.value of gRegisterPendingCvkPair.c:59, the bank buffer func_80021CB0
///   installs and rebases.
/// - <see cref="Value"/>: the same +0x00 word read as a plain integer - the Cvkb node's
///   source-address word the pair forwards as the upload arg1 (0x6000 in the round-8 harness,
///   leaf_queue_r8_harness.c:474).
///
/// Retail builds these nodes in the loader outside this band (gLoadQueuedAssets func_80024EC8
/// dispatches the tagged nodes to gRegisterCvkChunk at gLoadQueuedAssets.c:203-206). The port has
/// no runtime node queue: <see cref="SoundBank.CvkChunks"/> builds the nodes from the archive it
/// reads whole and the <see cref="SoundMixer"/> constructor submits them in file order.
/// </summary>
public sealed class CvkChunkNode
{
    public CvkChunkNode(uint tag, int id, byte[]? data, int value = 0)
    {
        Tag = tag;
        Id = id;
        Data = data;
        Value = value;
    }

    /// <summary>node->tag (+0x18, gRegisterCvkChunk.c:60).</summary>
    public uint Tag { get; }

    /// <summary>Obj.id (+0x1C, gRegisterPendingCvkPair.c:48).</summary>
    public int Id { get; }

    /// <summary>The +0x00 word as a buffer: node->data (gRegisterCvkChunk.c) / the Obj.value
    /// target (gRegisterPendingCvkPair.c:59) - the Cvkh bank buffer or the Cshd header payload.</summary>
    public byte[]? Data { get; }

    /// <summary>The +0x00 word as a plain integer: the Cvkb source-address word the pair
    /// forwards as arg1 (gRegisterPendingCvkPair.c:59).</summary>
    public int Value { get; }
}

/// <summary>
/// One 16-byte record of D_800A0A00 (gObjectSlots[8]) as the band's typedefs overlay it:
/// byte +0x00 the bank index (gRegisterPendingCvkPair.c's id: the -1 free marker at :50 and the
/// func_80021CB0 result at :63; gInstallCvkGroupSamples.c's value byte), byte +0x01 the group id
/// (the pair's type byte at :65, read back signed as the install id by gPollCvkBankSlots.c:65),
/// byte +0x02 the state (the pair's active at :61, gMarkCvkSlotReady.c:54's unk02, the poll's
/// state at gPollCvkBankSlots.c:59,66), word +0x04 the header node (the pair's a at :66), word
/// +0x08 the body node (the pair's b at :67, the poll's block at :60-62) and word +0x0C the
/// deadline tick (the pair's time at :62-64, the poll's time at :68). The boot state is the
/// gInitCvkStreamSubsystem init (gInitCvkStreamSubsystem.c:84-90): bytes +0x00/+0x01 at -1,
/// +0x02/+0x04/+0x08 at 0; the +0x0C word is not in that listing and boots at 0.
/// </summary>
public sealed class CvkBankSlot
{
    /// <summary>Byte +0x00: -1 marks a free slot (gRegisterPendingCvkPair.c:50); a successful
    /// registration stores the func_80021CB0 result (:63).</summary>
    public sbyte BankIndex = -1;

    /// <summary>Byte +0x01: the Cvkh group id stored as a byte (gRegisterPendingCvkPair.c:65);
    /// the poll passes it signed to the install callee (gPollCvkBankSlots.c:65).</summary>
    public byte GroupId = 0xFF;

    /// <summary>Byte +0x02: 0 done, 1 upload pending (gRegisterPendingCvkPair.c:61), 2 ready
    /// (gMarkCvkSlotReady.c:53-54).</summary>
    public byte State;

    /// <summary>Word +0x04: the Cvkh header node (gRegisterPendingCvkPair.c:66).</summary>
    public CvkChunkNode? HeaderNode;

    /// <summary>Word +0x08: the Cvkb body node (gRegisterPendingCvkPair.c:67); the poll frees
    /// and clears it on state 2 (gPollCvkBankSlots.c:60-62).</summary>
    public CvkChunkNode? BodyNode;

    /// <summary>Word +0x0C: the deadline tick (gRegisterPendingCvkPair.c:62-64), compared
    /// against gFrameTickCounter by the poll (gPollCvkBankSlots.c:68).</summary>
    public int Deadline;
}

/// <summary>
/// The retail CVK bank registration and polling band as a reusable audio service:
/// gRegisterSoundBank (func_80021CB0, gRegisterSoundBank.c:40-66), gRegisterPendingCvkPair
/// (func_800236FC, gRegisterPendingCvkPair.c:41-73), gPollCvkBankSlots (func_8002385C,
/// gPollCvkBankSlots.c:48-78) and gPollAudioStreamStop (func_80022654, gPollAudioStreamStop.c:44-54),
/// with the chunk producer gRegisterCvkChunk (func_80023930, gRegisterCvkChunk.c:54-96) and the
/// in-band helpers gFindCshdSoundGroup (func_80023528, gFindCshdSoundGroup.c:46-78),
/// gAdjustSoundBankSampleOffsets (func_800219EC, gAdjustSoundBankSampleOffsets.c:32-45) and
/// gMarkCvkSlotReady (func_80023500, gMarkCvkSlotReady.c:51-55) ported whole.
///
/// Modeled globals: D_800A07A8 gSoundSystem (count + items), D_8009F270/D_8009F274 the pending
/// Cvkh/Cvkb nodes, D_800A0A00 gObjectSlots[8], D_8009F640 gCshdNodeSlots[2], the D_800A0968
/// gMixerState words +0x00/+0x04/+0x08/+0x0C/+0x88/+0x8C with the software half of their writers
/// (gConfigureAudioStreaming func_80022484, gPrimeAudioStream func_80022710,
/// gStartAudioStreamChannels func_800228F4, gStopAudioStreamPlayback func_80022A64) and D_8009FA2C
/// gFrameTickCounter. D_8009F26C
/// gCvkSystemActive is shared with the bound <see cref="SoundMixer"/> through
/// <see cref="SoundMixer.CvkSystemActive"/> - one global, one model.
///
/// The callees outside this band stay explicit adapters the host binds, exactly like the
/// round-8 harness binds its recording stand-ins (leaf_queue_r8_harness.c): func_80021898
/// gUploadSoundBankToSpu (the SPU bank upload - its 64-byte rounding stays in
/// <see cref="SoundMixer.UploadCvkSpuData"/> and is not re-ported here), func_800181D4
/// gFreeBlock, func_800235D4 gInstallCvkGroupSamples (its sample-append reach func_800241D0 is
/// voice acquisition, outside this band) and func_80023478 gShutdownCvkSystem. The two stream
/// callees func_800226D8 gStopAudioStreamAndClearChannels and func_8002A23C
/// gRestartVagmStreamOnTimeout are replaceable the same way, but the first defaults to this band's
/// <see cref="StopAudioStreamPlayback"/> and <see cref="SoundMixer"/> binds the second. An unbound
/// adapter is the absent callee: the upload reads as a failed allocation (amount 0, the
/// gRegisterSoundBank.c:59 arm) and the void callees simply do not run. No native PS1 hardware
/// parity is claimed from these stand-ins.
/// </summary>
public sealed class CvkBankServices
{
    /// <summary>Retail slot count of D_800A0A00 (gRegisterPendingCvkPair.c:49,
    /// gPollCvkBankSlots.c:75).</summary>
    public const int SlotCount = 8;

    /// <summary>The pending-pair deadline length (gRegisterPendingCvkPair.c:62).</summary>
    public const int PendingDeadlineTicks = 1500;

    // gRegisterCvkChunk.c:61,65,69 - the same values ChunkReader.TagValue("Cvkh"/"Cvkb"/"Cshd")
    // produces; consts so the dispatch can switch on them like the C.
    internal const uint CvkhTag = 0x43766B68;
    internal const uint CvkbTag = 0x43766B62;
    internal const uint CshdTag = 0x43736864;

    private readonly SoundMixer _mixer;

    public CvkBankServices(SoundMixer mixer)
    {
        ArgumentNullException.ThrowIfNull(mixer);
        _mixer = mixer;
        Slots = new CvkBankSlot[SlotCount];
        for (int i = 0; i < Slots.Length; i++)
            Slots[i] = new CvkBankSlot();
        CshdSlots = new CvkChunkNode?[2];
        BankItems = new byte[]?[BankSlotCount + 1];
        StopAudioStreamAndClearChannels = StopAudioStreamPlayback;
    }

    /// <summary>D_8009F26C gCvkSystemActive, shared with the bound mixer: read by the chunk
    /// producer (gRegisterCvkChunk.c:59) and the slot poll (gPollCvkBankSlots.c:55).</summary>
    public bool CvkSystemActive
    {
        get => _mixer.CvkSystemActive;
        set => _mixer.CvkSystemActive = value;
    }

    /// <summary>D_800A07A8 gSoundSystem.count: the inclusive bank-slot search limit
    /// (gRegisterSoundBank.c:49-50). Retail configures 8 through key 4 of the
    /// gInitCvkStreamSubsystem.c:81 call (func_80021C20 -> gInitSoundStorage,
    /// gInitSoundStorage.c:52-56).</summary>
    public int BankSlotCount { get; set; } = 8;

    /// <summary>D_800A07A8 gSoundSystem.items: the installed bank buffers. The retail storage
    /// is gResourceGroupTableA (gInitCvkStreamSubsystem.c:81); its extent is outside this
    /// band's evidence, so the table defaults to count + 1 cells - the inclusive limit of
    /// gRegisterSoundBank.c:49-50 makes the cell at index count usable.</summary>
    public byte[]?[] BankItems { get; set; }

    /// <summary>D_800A0A00 gObjectSlots[8].</summary>
    public CvkBankSlot[] Slots { get; }

    /// <summary>D_8009F640 gCshdNodeSlots[2]: the accepted Cshd nodes (gRegisterCvkChunk.c:77-82).</summary>
    public CvkChunkNode?[] CshdSlots { get; }

    /// <summary>D_8009F270 gPendingCvkhNode (gRegisterPendingCvkPair.c:47).</summary>
    public CvkChunkNode? PendingCvkhNode { get; set; }

    /// <summary>D_8009F274 gPendingCvkbNode (gRegisterPendingCvkPair.c:47).</summary>
    public CvkChunkNode? PendingCvkbNode { get; set; }

    /// <summary>D_8009FA2C gFrameTickCounter, read by the pair deadline
    /// (gRegisterPendingCvkPair.c:62), the slot poll (gPollCvkBankSlots.c:68) and the stream
    /// deadline (gPollAudioStreamStop.c:49). The owning <see cref="SoundMixer"/> advances it on every
    /// sound update, before the stream poll reads it.</summary>
    public int FrameTickCounter { get; set; }

    /// <summary>D_800A0968 gMixerState +0x00: the configured byte gIsAudioStreamConfigured
    /// (func_800226C8) returns.</summary>
    public bool StreamConfigured { get; private set; }

    /// <summary>D_800A0968 gMixerState +0x04: the active-stream gate of gPollAudioStreamStop.c:46.</summary>
    public int StreamActive { get; set; }

    /// <summary>D_800A0968 gMixerState +0x08: the availability word gPrimeAudioStream.c:72 sets and
    /// gStartAudioStreamChannels.c:87 requires.</summary>
    public int StreamAvailable { get; private set; }

    /// <summary>D_800A0968 gMixerState +0x0C: the stop request of gPollAudioStreamStop.c:47.</summary>
    public int StreamStopRequest { get; set; }

    /// <summary>D_800A0968 gMixerState +0x88: the stream deadline of gPollAudioStreamStop.c:49-50.</summary>
    public int StreamDeadline { get; set; }

    /// <summary>D_800A0968 gMixerState +0x8C: the stream timeout in ticks
    /// (gConfigureAudioStreaming.c:104,117).</summary>
    public uint StreamTimeoutInterval { get; private set; }

    /// <summary>func_80021898 gUploadSoundBankToSpu (gUploadSoundBankToSpu.c:46-72), called by
    /// func_80021CB0 as (entry, arg1, arg3, arg4) (gRegisterSoundBank.c:58): the bank upload
    /// returning the SPU allocation handle, -1 on allocation failure or 0 on timeout. Unbound,
    /// the registration reads the handle as 0 and takes the -3 arm.</summary>
    public Func<byte[], int, Action<int>?, int, int>? BankUpload { get; set; }

    /// <summary>func_800181D4 gFreeBlock, the node free of gRegisterPendingCvkPair.c:56-57,
    /// gPollCvkBankSlots.c:61 and gRegisterCvkChunk.c:71,84,89,94.</summary>
    public Action<CvkChunkNode>? FreeBlock { get; set; }

    /// <summary>func_800235D4 gInstallCvkGroupSamples, dispatched by the slot poll with the
    /// slot's signed group byte (gPollCvkBankSlots.c:65).</summary>
    public Action<int>? InstallCvkGroupSamples { get; set; }

    /// <summary>func_80023478 gShutdownCvkSystem, run on an expired pending slot
    /// (gPollCvkBankSlots.c:70).</summary>
    public Action? ShutdownCvkSystem { get; set; }

    /// <summary>func_800226D8 gStopAudioStreamAndClearChannels, dispatched on a stop request
    /// (gPollAudioStreamStop.c:48) and by the VAGM initialize and shutdown. Defaults to
    /// <see cref="StopAudioStreamPlayback"/>; the second callee, gClearAudioStreamSpuBuffers
    /// (func_80022C68), only clears SPU buffer addresses the port does not model.</summary>
    public Action? StopAudioStreamAndClearChannels { get; set; }

    /// <summary>func_8002A23C gRestartVagmStreamOnTimeout, run after the expired deadline is
    /// cleared to -1 (gPollAudioStreamStop.c:50-51).</summary>
    public Action? RestartVagmStreamOnTimeout { get; set; }

    /// <summary>
    /// func_80021CB0 gRegisterSoundBank (gRegisterSoundBank.c:40-66): a negative
    /// <paramref name="arg2"/> searches the bank table from slot 0 for the first null cell,
    /// failing with -1 once the index passes <see cref="BankSlotCount"/> (:46-52 - the limit is
    /// inclusive, the cell at index count is usable); a nonnegative arg2 requests that slot
    /// (:53-54), which the C reads without a bounds check. An occupied cell returns -2 without
    /// uploading (:55-57). The upload func_80021898 receives (entry, arg1, arg3, arg4) in that
    /// order (:58); a non-positive handle returns -3 (:59). On success the handle is stored at
    /// entry +0x08 (:60), the sample offsets are rebased by the real func_800219EC (:61) and
    /// the entry is installed at the selected cell (:62), returning the slot index.
    /// </summary>
    /// <param name="entry">The bank buffer (the C's Entry*): the upload descriptor, the +0x08
    /// handle word and the sample-offset table func_800219EC rebases.</param>
    /// <param name="arg1">Forwarded to the upload as its arg (the Cvkb source-address word in
    /// the pair path, gRegisterPendingCvkPair.c:59).</param>
    /// <param name="arg2">Slot index, or a negative value to search for a free slot.</param>
    /// <param name="arg3">The upload's completion-callback word - gMarkCvkSlotReady in the pair
    /// path (:59); the round-8 harness passes the raw word 33 here
    /// (leaf_queue_r8_harness.c:432), which the managed signature types as the callback.</param>
    /// <param name="arg4">Forwarded to the upload as its context (the slot index in the pair
    /// path, :59).</param>
    public int RegisterSoundBank(byte[] entry, int arg1, int arg2, Action<int>? arg3, int arg4)
    {
        ArgumentNullException.ThrowIfNull(entry);
        int index = 0;
        if (arg2 < 0)
        {
            // :46-52 while (*cursor++) { index++; if (index > count) return -1; }
            while (index < BankItems.Length && BankItems[index] != null)
            {
                index++;
                if (index > BankSlotCount)
                    return -1;
            }
            // The C keeps scanning past the caller-provided table when no cell within it is
            // null (an out-of-bounds read); the managed table reports full instead.
            if (index >= BankItems.Length)
                return -1;
        }
        else
        {
            index = arg2;                                                   // :53-54
        }
        if (BankItems[index] != null)                                       // :55-57
            return -2;
        int amount = BankUpload?.Invoke(entry, arg1, arg3, arg4) ?? 0;      // :58 func_80021898
        if (amount <= 0)                                                    // :59
            return -3;
        BinaryPrimitives.WriteInt32LittleEndian(entry.AsSpan(8, 4), amount); // :60 entry->value
        AdjustSoundBankSampleOffsets(entry, amount);                        // :61 func_800219EC
        BankItems[index] = entry;                                           // :62
        return index;
    }

    /// <summary>
    /// func_800236FC gRegisterPendingCvkPair (gRegisterPendingCvkPair.c:41-73): with both
    /// pending pointers set (:47), matching ids at +0x1C and a CSHD group hit (:48) search the
    /// eight slots for the -1 bank marker (:49-52); no free slot, an id mismatch or an unknown
    /// group frees both nodes (:55-57). Otherwise the pair registers through the real
    /// func_80021CB0 with (cvkh value, cvkb value, -1, gMarkCvkSlotReady, slot) (:59); a
    /// nonnegative result fills the slot - state 1 (:61), deadline tick + 1500 (:62-64), the
    /// bank index (:63), the group id as a byte (:65) and both node pointers (:66-67) - while a
    /// failed upload leaves the slot untouched and frees nothing. Both pending pointers clear
    /// whenever the pair ran (:70-71); with only one half pending nothing runs at all.
    /// </summary>
    public void RegisterPendingCvkPair()
    {
        int i = 0;
        bool failed = false;
        if (PendingCvkhNode is { } cvkh && PendingCvkbNode is { } cvkb)     // :47
        {
            if (cvkh.Id == cvkb.Id && FindCshdSoundGroup(cvkh.Id, out _) != null) // :48
            {
                while (i < SlotCount)                                       // :49-52
                {
                    if (Slots[i].BankIndex == -1) break;
                    i++;
                }
                if (i >= SlotCount) failed = true;                          // :53
            }
            else failed = true;                                             // :54
            if (failed)
            {
                FreeBlock?.Invoke(cvkh);                                    // :56
                FreeBlock?.Invoke(cvkb);                                    // :57
            }
            else
            {
                // :59 - the Cvkh +0x00 word is the bank buffer, the Cvkb +0x00 word the arg.
                int result = RegisterSoundBank(cvkh.Data!, cvkb.Value, -1, MarkCvkSlotReady, i);
                if (result >= 0)                                            // :60
                {
                    Slots[i].State = 1;                                     // :61
                    int time = unchecked(FrameTickCounter + PendingDeadlineTicks); // :62
                    Slots[i].BankIndex = (sbyte)result;                     // :63
                    Slots[i].Deadline = time;                               // :64
                    Slots[i].GroupId = (byte)cvkh.Id;                       // :65
                    Slots[i].HeaderNode = cvkh;                             // :66
                    Slots[i].BodyNode = cvkb;                               // :67
                }
            }
            PendingCvkbNode = null;                                         // :70
            PendingCvkhNode = null;                                         // :71
        }
    }

    /// <summary>
    /// func_8002385C gPollCvkBankSlots (gPollCvkBankSlots.c:48-78): while
    /// <see cref="CvkSystemActive"/> is clear the scan never runs and the result is 1 (:54-55).
    /// Otherwise the eight slots are scanned in order (:56-75): state 2 frees the +0x08 body
    /// node when present, clears it, clears the state and dispatches the install callee with
    /// the slot's signed group byte (:59-65); state 1 reports 0 (:67) until its deadline tick
    /// is strictly below <see cref="FrameTickCounter"/>, when the result returns to 1, the
    /// shutdown callee runs and the scan stops (:68-72) - slots behind the expiry are not
    /// served. Any other state leaves the result alone.
    /// </summary>
    public int PollCvkBankSlots()
    {
        int ret = 1;                                                        // :54
        if (CvkSystemActive)                                                // :55
        {
            int i = 0;
            do
            {
                CvkBankSlot slot = Slots[i];
                if (slot.State == 2)                                        // :59
                {
                    if (slot.BodyNode != null)                              // :60
                    {
                        FreeBlock?.Invoke(slot.BodyNode);                   // :61
                        slot.BodyNode = null;                               // :62
                    }
                    slot.State = 0;                                         // :64
                    InstallCvkGroupSamples?.Invoke(unchecked((sbyte)slot.GroupId)); // :65
                }
                else if (slot.State == 1)                                   // :66
                {
                    ret = 0;                                                // :67
                    if (slot.Deadline < FrameTickCounter)                   // :68
                    {
                        ret = 1;                                            // :69
                        ShutdownCvkSystem?.Invoke();                        // :70
                        break;                                              // :71
                    }
                }
                i++;
            } while (i < SlotCount);                                        // :74-75
        }
        return ret;
    }

    /// <summary>
    /// func_80022654 gPollAudioStreamStop (gPollAudioStreamStop.c:44-54): only with the
    /// gMixerState +0x04 word nonzero (:46) does anything run - a nonzero +0x0C stop request
    /// dispatches the stream stop and leaves the deadline untouched (:47-48); otherwise a +0x88
    /// deadline strictly below <see cref="FrameTickCounter"/> is cleared to -1 before the
    /// restart callee runs (:49-51), so the callee observes the cleared word.
    /// </summary>
    public void PollAudioStreamStop()
    {
        if (StreamActive != 0)                                              // :46
        {
            if (StreamStopRequest != 0)                                     // :47
            {
                StopAudioStreamAndClearChannels?.Invoke();                  // :48
            }
            else if (StreamDeadline < FrameTickCounter)                     // :49
            {
                StreamDeadline = -1;                                        // :50
                RestartVagmStreamOnTimeout?.Invoke();                       // :51
            }
        }
    }

    /// <summary>func_8002441C gServiceAudioStreamStop (gServiceAudioStreamStop.c:29-31): the
    /// wrapper func_800462D0 calls at gUpdateSoundVoiceAssignments.c:213; it adds no decisions
    /// of its own. <see cref="SoundMixer"/> dispatches through this when a band is bound.</summary>
    public void ServiceAudioStreamStop() => PollAudioStreamStop();

    /// <summary>
    /// func_80022484 gConfigureAudioStreaming (gConfigureAudioStreaming.c:66-130): clears the 0x98
    /// bytes of gMixerState (:91), derives the timeout interval from the block size and the rate in
    /// unsigned arithmetic (:104,117) and sets the configured byte (:128). The C returns the result
    /// of gAssignAudioStreamSpuBuffers, which is negative only without the SPU base D_8009F27C. That
    /// word is set together with gCvkSystemActive (gInitCvkStreamSubsystem.c:101-105) and cleared
    /// before it (gShutdownCvkSystem.c:59-73), and the only caller checks gCvkSystemActive first
    /// (gInitializeVagmAudioStream.c:56), so the failure has no counterpart here.
    /// </summary>
    internal void ConfigureAudioStreaming(uint rate, uint blockBytes)
    {
        ResetAudioStreamController();
        StreamTimeoutInterval = unchecked(((blockBytes * 3 + (blockBytes >> 1)) * 300 / rate + 10) * 3);
        StreamConfigured = true;                                            // :128
    }

    /// <summary>func_80022CA8 gResetAudioStreamController (gResetAudioStreamController.c:65-88), the
    /// modeled words; the timeout interval +0x8C survives it.</summary>
    private void ResetAudioStreamController()
    {
        StreamConfigured = false;                                           // :71
        StreamActive = 0;                                                   // :72
        StreamDeadline = 0;                                                 // :73
        StreamAvailable = 0;                                                // :74
        StreamStopRequest = 0;                                              // :75
    }

    /// <summary>
    /// func_80022710 gPrimeAudioStream (gPrimeAudioStream.c:45-75): resets the controller, sets the
    /// configured byte again, submits the first SPU transfer and polls for its completion with a
    /// 0xFFFF budget. The availability word is set whenever the counter is nonzero afterwards
    /// (:71-73), and the poll's post-decrement leaves -1 on a timeout (:67-69; retail
    /// 80022774-80022798, with the decrement in the branch delay slot). The word is therefore set
    /// both when the transfer completes and when it never does; only a completion on the very last
    /// poll misses it. No transfer completion is assumed here.
    /// </summary>
    internal void PrimeAudioStream()
    {
        ResetAudioStreamController();                                       // :53
        StreamConfigured = true;                                            // :55
        StreamAvailable = 1;                                                // :71-73
    }

    /// <summary>
    /// func_800228F4 gStartAudioStreamChannels (gStartAudioStreamChannels.c:79-116): only with the
    /// availability word set (:87) does the stream become active (:88) and take the deadline
    /// tick + interval (:111); otherwise the result is -1 (:113). The SPU interrupt (:90-91) and the
    /// two channel voices (:94-110) are hardware the port does not have.
    /// </summary>
    internal int StartAudioStreamChannels()
    {
        if (StreamAvailable == 0) return -1;                                // :87,113
        StreamActive = 1;                                                   // :88
        StreamDeadline = unchecked(FrameTickCounter + (int)StreamTimeoutInterval); // :111
        return 0;
    }

    /// <summary>
    /// func_80022A64 gStopAudioStreamPlayback (gStopAudioStreamPlayback.c:57-78): does nothing
    /// without an active stream (:61-63); otherwise clears the configured byte, the active word and
    /// the availability word (:67-69). The stop request and the deadline keep their values.
    /// </summary>
    private void StopAudioStreamPlayback()
    {
        if (StreamActive == 0) return;                                      // :61
        StreamConfigured = false;                                           // :67
        StreamActive = 0;                                                   // :68
        StreamAvailable = 0;                                                // :69
    }

    /// <summary>
    /// func_80023930 gRegisterCvkChunk (gRegisterCvkChunk.c:54-96), the chunk producer entry:
    /// with the CVK system active a 'Cvkh' node becomes the pending header (:61-63), a 'Cvkb'
    /// node the pending body (:65-67) and a 'Cshd' node whose data opens with the halfword 4
    /// takes the first free of the two CSHD slots (:69-86); anything else, a third Cshd, a Cshd
    /// failing the halfword check or an inactive system frees the node (:70-71, :83-85, :88-90,
    /// :93-94). The pending-pair registration runs after every enabled dispatch (:92).
    /// </summary>
    public void RegisterCvkChunk(CvkChunkNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (CvkSystemActive)                                                // :59
        {
            switch (node.Tag)                                               // :60
            {
                case CvkhTag:
                    PendingCvkhNode = node;                                 // :62
                    break;
                case CvkbTag:
                    PendingCvkbNode = node;                                 // :66
                    break;
                case CshdTag:
                    // :70 *node->data != 4 - the halfword the retail Cshd payload opens with.
                    if (node.Data == null || node.Data.Length < 2 ||
                        BinaryPrimitives.ReadUInt16LittleEndian(node.Data.AsSpan(0, 2)) != 4)
                    {
                        FreeBlock?.Invoke(node);                            // :71
                        break;
                    }
                    int i = 0;                                              // :75-82
                    for (; i < 2; i++)
                    {
                        if (CshdSlots[i] == null)
                        {
                            CshdSlots[i] = node;                            // :79
                            break;
                        }
                    }
                    if (i == 2)
                        FreeBlock?.Invoke(node);                            // :83-85
                    break;
                default:
                    FreeBlock?.Invoke(node);                                // :89
                    break;
            }
            RegisterPendingCvkPair();                                       // :92 func_800236FC
        }
        else
        {
            FreeBlock?.Invoke(node);                                        // :94
        }
    }

    /// <summary>
    /// func_80023500 gMarkCvkSlotReady (gMarkCvkSlotReady.c:51-55): an unsigned index below
    /// eight sets that slot's state byte to 2 - the completion callback the pair hands to the
    /// bank upload (gRegisterPendingCvkPair.c:59). The C parameter is u32, so a negative int
    /// arrives huge and fails the check.
    /// </summary>
    public void MarkCvkSlotReady(int arg0)
    {
        if (unchecked((uint)arg0) < SlotCount)                              // :53
            Slots[arg0].State = 2;                                          // :54
    }

    /// <summary>
    /// func_80023528 gFindCshdSoundGroup (gFindCshdSoundGroup.c:46-78): walks the two CSHD
    /// slots, reads each node's data as the header (u16 count at +0x02, six-byte entries from
    /// +0x04 whose first halfword is the group id, :58-60) and returns the first header
    /// containing <paramref name="id"/> with the matching entry index; null when no slot
    /// matches (:74-75). The C trusts the header's count word (:59) and leaves the out index
    /// untouched on a miss (:70-73); the managed read stops at the buffer end instead of
    /// reading past it.
    /// </summary>
    private byte[]? FindCshdSoundGroup(int id, out int index)
    {
        index = 0;
        for (int i = 0; i < 2; i++)                                         // :55
        {
            byte[]? header = CshdSlots[i]?.Data;                            // :56-58
            if (header == null) continue;
            int count = header.Length >= 4
                ? BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(2, 2)) : 0; // :59
            for (int j = 0; j < count; j++)
            {
                int entry = 4 + j * 6;
                if (entry + 2 > header.Length) break;                       // managed bound
                if (id == BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(entry, 2))) // :60
                {
                    index = j;                                              // :72
                    return header;
                }
            }
        }
        return null;                                                        // :75
    }

    /// <summary>
    /// func_800219EC gAdjustSoundBankSampleOffsets (gAdjustSoundBankSampleOffsets.c:32-45), run
    /// by func_80021CB0 after the upload (gRegisterSoundBank.c:61): for each of the bank's
    /// count byte at +0x04 groups (:37), the offset word at +0x10 + 4*i (:36,38) that is
    /// nonzero points at a record group whose byte 0 is the record count; every record's word
    /// at +0x14 gains the SPU amount, striding 0x14 bytes per record (:42). The C reads the
    /// bank trustingly; the managed port stops at the buffer end instead of reading or writing
    /// past it.
    /// </summary>
    private static void AdjustSoundBankSampleOffsets(byte[] bank, int amount)
    {
        int groups = bank.Length > 4 ? bank[4] : 0;                         // :37 data->count
        for (int i = 0; i < groups; i++)
        {
            int offsetPos = 0x10 + i * 4;                                   // :36,38 offsets[i]
            if (offsetPos + 4 > bank.Length) break;
            int offset = BinaryPrimitives.ReadInt32LittleEndian(bank.AsSpan(offsetPos, 4));
            if (offset == 0) continue;                                      // :39
            int entry = offset;                                             // :40 arg0 + offset
            if (entry < 0 || entry >= bank.Length) continue;
            int records = bank[entry];                                      // :42 *entry
            int p = entry;
            for (int j = 0; j < records; j++)
            {
                int word = p + 0x14;                                        // :42 p[5]
                if (word + 4 > bank.Length) break;
                BinaryPrimitives.WriteInt32LittleEndian(bank.AsSpan(word, 4),
                    unchecked(BinaryPrimitives.ReadInt32LittleEndian(bank.AsSpan(word, 4)) + amount));
                p += 0x14;                                                  // :42 p += 5 words
            }
        }
    }
}
