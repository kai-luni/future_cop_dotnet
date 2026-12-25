using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;

namespace FutureCop.View;

/// <summary>
/// gStepSynchronizedPortrait (<c>func_80029748</c>, <c>gStepSynchronizedPortrait.c:45-88</c>): the
/// timed portrait playback that resolves the streamed <c>CANM</c> frame of the current tick and queues
/// its upload. It also owns the animation half of the release queue <c>D_800A0C30</c> that
/// gParseStreamedModuleChunks.c:177-186 fills, and the four-slot upload ring
/// (<see cref="VramUploadRing"/>) the frame submission drains.
/// </summary>
/// <remarks>
/// <para>
/// The queue layout is the one the two C files disagree on only by name:
/// <c>gParseStreamedModuleChunks.c:18</c> calls byte <c>+0x11</c> <c>count</c> and byte <c>+0x12</c>
/// <c>sum</c>, while <c>gStepSynchronizedPortrait.c:4-5</c> reads <c>+0x12</c> as <c>count</c> and
/// <c>+0x13</c> as <c>current</c>. So the parser's <c>sum</c> is the frame total the step compares its
/// index against, and <c>current</c> is the byte gInitModuleStream.c:133 seeds with <c>0xFF</c>.
/// </para>
/// <para>
/// The animation bit <c>0x02</c> and the stream bit <c>0x04</c> live in the shared word
/// <c>D_8009F6B8</c> (<see cref="ScriptEventRing.Flags"/>), like <c>0x08</c>, <c>0x10</c>, <c>0x20</c>
/// and <c>0x40</c>.
/// </para>
/// <para>
/// The companion voice is ported: the level scene binds <see cref="StartVoice"/> to the mixer's
/// gAcquireTrackedSoundVoice / gStartTrackedSoundVoice (<c>:57-58</c>, sound side in SoundMixer), and
/// the <c>0x10</c> latch clears when that voice really ends - gUpdateTrackedSoundVoice
/// (<c>func_80023D78</c>) stops it once the tick passes <c>start + delay</c> and
/// gStopTrackedSoundVoice's tail runs gMarkPortraitVoiceStopped
/// (<c>gMarkPortraitVoiceStopped.c:35-37</c>). With no mixer bound the start itself takes the retail
/// no-SPU path (<c>gStartTrackedSoundVoice.c:52</c> stops and marks), so the latch never wedges the
/// request queue of gServiceStreamRequestQueue.c:81.
/// </para>
/// </remarks>
public sealed class PortraitPlayback
{
    /// <summary>Ticks per frame: <c>(gFrameTime - gPortraitStartTick) / 30</c> (<c>:66</c>).</summary>
    public const int FrameTicks = 30;

    /// <summary>Queued chunks of one portrait (<c>gParseStreamedModuleChunks.c:177</c>: <c>count &lt; 2</c>).</summary>
    public const int ChunkSlots = 2;

    /// <summary>The <c>current</c> byte before the first upload (<c>gInitModuleStream.c:133</c>).</summary>
    public const int NoFrame = 0xFF;

    private readonly ScriptEventRing _ring;
    private readonly byte[] _mission;
    private readonly ModuleReadScheduler _moduleRead = new();
    private readonly ModuleReadHostAdapter _moduleReadHost;
    private int? _streamTable;
    private readonly CanmPortraitBank?[] _frames = new CanmPortraitBank?[ChunkSlots];
    private WveVlcTable? _table;
    private CanmPortraitBank.ModuleStreamChunks _walk = CanmPortraitBank.ModuleStreamChunks.Empty;
    private int _walkId = int.MinValue;
    private bool _chunksServed;
    private readonly List<int> _parsedBuffers = new();
    private bool _portraitQueued;

    /// <param name="ring">
    /// The request ring whose <see cref="ScriptEventRing.Flags"/> is <c>D_8009F6B8</c> and whose
    /// <see cref="ScriptEventRing.StreamDeadline"/> is <c>D_8009F6C4</c>.
    /// </param>
    /// <param name="mission">
    /// The whole mission image: the port loads it whole, so <see cref="ServiceChunks"/> resolves
    /// the requested module stream in the image instead of through a streamed module read.
    /// </param>
    public PortraitPlayback(ScriptEventRing ring, byte[] mission)
    {
        ArgumentNullException.ThrowIfNull(ring);
        ArgumentNullException.ThrowIfNull(mission);
        _ring = ring;
        _mission = mission;
        // The explicit host adapter behind the ring pump: the file-slot callees over the whole
        // mission image, the slot's terminal word and the four-node boot supply.
        _moduleReadHost = new ModuleReadHostAdapter(mission, _moduleRead, CanmPortraitBank.ModuleStreamBase(mission))
        {
            ParseChunks = _ => ParseStreamedModuleChunks(),
        };
    }

    /// <summary>Active stream id <c>D_8009F6BC</c> (<c>gOutStreamId</c>); the step writes it out.</summary>
    public int OutStreamId { get; private set; } = -1;

    /// <summary>Tick the animation started at, <c>D_8009F6C8</c> (<c>gPortraitStartTick</c>).</summary>
    public int StartTick { get; private set; }

    /// <summary>
    /// The out parameter of <c>func_80029748</c>, <c>D_8009F9B4</c> (<c>gPortraitStreamId</c>):
    /// every <see cref="Step"/> call latches <see cref="OutStreamId"/> into it before the <c>0x04</c>
    /// and <c>0x08</c> gates (<c>gStepSynchronizedPortrait.c:52</c>, ahead of <c>:53-54</c>), so it
    /// follows the stream id even while the animation is inactive. <c>gUpdateFrameCloseHud.c:47</c>
    /// passes that global as the argument and keeps the return value as gFrameSwitch
    /// (<c>D_8009FAC8</c>); the word itself is BSS and outside the reset list of
    /// gInitModuleStream.c:135-147, so it starts at 0. Retail reads it back in
    /// <c>gStepPortraitScreen.c:43</c>, which compares it with the requesting kind-<c>0x22</c>
    /// entity's <c>+0xA4</c>; that handler is not ported (see todo 167), so the value is only
    /// observable here.
    /// </summary>
    public int PortraitStreamId { get; private set; }

    /// <summary>Queued chunks, <c>D_800A0C30 + 0x11</c> (<c>count</c>).</summary>
    public int ChunkCount { get; private set; }

    /// <summary>Frames of the queued chunks, <c>D_800A0C30 + 0x12</c> (the parser's <c>sum</c>, the step's <c>count</c>).</summary>
    public int FrameTotal { get; private set; }

    /// <summary>Frame index last uploaded, <c>D_800A0C30 + 0x13</c> (<c>current</c>).</summary>
    public int Current { get; private set; } = NoFrame;

    /// <summary>
    /// Voice byte count handed to gAcquireTrackedSoundVoice, <c>D_800A0C44</c>
    /// (<c>gPortraitAudioByteCount[0]</c>): the parser's VAGB byte sum at <c>D_800A0C30 + 0x14</c>,
    /// accumulated by the <c>VAGB</c> arm of <see cref="ServiceChunks"/> on each successful SPU upload
    /// (<c>gParseStreamedModuleChunks.c:161-162</c>: index 1 resets it, every block adds
    /// <c>((size + 0x27) &gt;&gt; 6) &lt;&lt; 6</c>).
    /// </summary>
    public int AudioByteCount { get; set; }

    /// <summary>
    /// The sound mixer the <c>VAGB</c> upload, the <c>VAGM</c> start and the tracked voice run
    /// through; bound by the level scene to its <c>SfxMixer</c>. Null models a scene without a sound
    /// system, which retail expresses as <c>gSpuBufferPtr == 0</c> / <c>gCvkSystemActive == 0</c>: the
    /// upload fails and the voice start takes its no-SPU stop.
    /// </summary>
    public SoundMixer? Mixer { get; set; }

    /// <summary>
    /// <c>gGameSuspended</c> (<c>D_8009FA24</c>): while set, the <c>VAGB</c> completion skips the
    /// <c>gStartVagmAudioStream(1)</c> of <c>gParseStreamedModuleChunks.c:170-172</c>. No port writer
    /// sets it (default false, the running-game value); recorded in todo 167.
    /// </summary>
    public bool GameSuspended { get; set; }

    /// <summary>
    /// The module-read ring scheduler (<see cref="ModuleReadScheduler"/>) holding the shared
    /// <c>D_800A0B70</c> reader words this playback models: <see cref="ReadPosition"/>
    /// (<c>state-&gt;unk08</c>), <see cref="ReadStopped"/> (<c>state-&gt;unk20</c>) and
    /// <see cref="ActiveStreamId"/> (<c>state-&gt;unk0C</c>). The request tail of
    /// <c>gServiceStreamRequestQueue.c:126-129</c> writes them through it and
    /// <see cref="ServiceChunks"/> runs the reads from them: the completed-asset pop calls the
    /// parser, which services the rings, and the read start and completion callback advance the
    /// position and set the stop byte themselves over <see cref="ModuleReadHostAdapter"/>.
    /// </summary>
    public ModuleReadScheduler ModuleRead => _moduleRead;

    /// <summary>
    /// The explicit host adapter binding the ring pump's file-slot callees to the whole mission
    /// image (<see cref="ModuleReadHostAdapter"/>): the seek/read stand-ins, the resolved-slot
    /// words and the four-node reusable-buffer supply. A recording stand-in over the whole image,
    /// not native PS1 hardware parity.
    /// </summary>
    public ModuleReadHostAdapter ModuleReadHost => _moduleReadHost;

    /// <summary>
    /// The module read position <c>state-&gt;unk08</c> of <c>D_800A0B70</c>, held by
    /// <see cref="ModuleRead"/>: the request tail of
    /// <c>gServiceStreamRequestQueue.c:125-130</c> sets it to the stream's read start,
    /// the completion callback advances it by each transferred buffer and the VAGM start
    /// repositions it (<c>gStartVagmAudioStream.c:69</c>).
    /// </summary>
    public int ReadPosition
    {
        get => _moduleRead.ReadPosition;
        private set => _moduleRead.ReadPosition = value;
    }

    /// <summary>
    /// The module read's stop byte <c>state-&gt;unk20</c> of <c>D_800A0B70</c>, held by
    /// <see cref="ModuleRead"/>: clear while a read runs, set when the read callback stops it
    /// (<c>gCompleteModuleBufferRead.c</c> - terminal position or the second
    /// <c>RVWS</c>-headed buffer). Cleared again by the request tail and by the VAGM start.
    /// </summary>
    public bool ReadStopped
    {
        get => _moduleRead.StopByte;
        private set => _moduleRead.StopByte = value;
    }

    /// <summary>
    /// The active stream word <c>state-&gt;unk0C</c> of <c>D_800A0B70</c>, held by
    /// <see cref="ModuleRead"/> (boot value -2, <c>gInitModuleStream.c:184</c>): -2 from
    /// <c>gInitModuleStream.c</c>, the requested id from the request tail, -1 from the VAGM start
    /// (<c>gStartVagmAudioStream.c:67</c>), which is what disables the read callback's
    /// <c>RVWS</c> stop check.
    /// </summary>
    public int ActiveStreamId
    {
        get => _moduleRead.ActiveStreamId;
        private set => _moduleRead.ActiveStreamId = value;
    }

    /// <summary>
    /// <c>state-&gt;playing</c> of the parser state: set by the <c>VAGB</c> completion
    /// (<c>gParseStreamedModuleChunks.c:171</c>) and cleared when the last <c>VAGM</c> block queues
    /// (<c>:154-155</c>).
    /// </summary>
    public bool Playing { get; private set; }

    /// <summary>
    /// The stream-armed word <c>state-&gt;unk44</c>: the mission <c>CTRL</c> chunk's <c>+0x0C</c>
    /// word, which the parser's <c>CTRL</c> arm stores (<c>gParseStreamedModuleChunks.c:126-131</c>)
    /// and <c>gStartVagmAudioStream.c:58</c> requires nonzero.
    /// </summary>
    private bool StreamArmed => ReadCtrlWord(0x0C) != 0;

    /// <summary>
    /// The VAGM base word <c>state-&gt;unk48</c>: the mission <c>CTRL</c> chunk's <c>+0x10</c> word
    /// (<c>gParseStreamedModuleChunks.c:130</c>), added to the module base in the VAGM reposition.
    /// </summary>
    private int VagmBaseOffset => ReadCtrlWord(0x10);

    /// <summary>The mission <c>CTRL</c> header word at <paramref name="offset"/> (chunk at file 0).</summary>
    private int ReadCtrlWord(int offset) =>
        _mission.Length >= offset + 4 && BinaryPrimitives.ReadUInt32LittleEndian(_mission.AsSpan(0)) == CanmPortraitBank.CtrlTag
            ? BinaryPrimitives.ReadInt32LittleEndian(_mission.AsSpan(offset))
            : 0;

    /// <summary>The upload ring <c>D_800A0660</c> the step queues into.</summary>
    public VramUploadRing Uploads { get; } = new();

    /// <summary>
    /// gAcquireTrackedSoundVoice + gStartTrackedSoundVoice of <c>:57-58</c>, called with the stream id
    /// and <see cref="AudioByteCount"/> once per portrait. The level scene binds it to the mixer's
    /// tracked voice (with the scene's frame tick for the start deadline); with no mixer it performs
    /// the retail no-SPU stop, whose tail is gMarkPortraitVoiceStopped.
    /// </summary>
    public Action<int, int>? StartVoice { get; set; }

    /// <summary>Queued chunk <paramref name="slot"/> (<c>state-&gt;frames[slot]</c>).</summary>
    public CanmPortraitBank? QueuedChunk(int slot) => _frames[slot];

    /// <summary>
    /// gInitModuleStream.c:130-133: the queue bytes <c>0x10..0x13</c> take 0, 0, 0, <c>0xFF</c> and
    /// gOutStreamId takes -1 (<c>:141</c>). The frame slots keep their pointers, as in retail.
    /// </summary>
    public void Reset()
    {
        ChunkCount = 0;
        FrameTotal = 0;
        Current = NoFrame;
        OutStreamId = -1;
    }

    /// <summary>
    /// The id reset of the load-deadline expiry, <c>gUpdatePortraitStream.c:49</c>:
    /// <c>gOutStreamId = -1</c> on its own, with bit <c>0x40</c> of <c>gBitFieldState</c> still set
    /// after the guarded stop of <c>:46</c>. The queue bytes stay as they are, as in the C: only
    /// <see cref="Reset"/> (gInitModuleStream.c:130-133) and <see cref="StartStream"/> (the flush of
    /// <c>func_80029520</c>) write those.
    /// </summary>
    public void ClearOutStreamId() => OutStreamId = -1;

    /// <summary>
    /// Starts the portrait of <paramref name="streamId"/>: the id latch (<c>gOutStreamId = value</c>,
    /// gServiceStreamRequestQueue.c:114), whose caller has already written <c>Flags = 0x40</c> (:115)
    /// and the load deadline (:117), followed by the queue flush of func_80029520 (:118).
    /// </summary>
    /// <remarks>
    /// func_80029520 is gFlushDeferredAssetReleases, which releases the deferred references and then
    /// writes the queue bytes <c>+0x11</c>, <c>+0x12</c> and <c>+0x13</c>
    /// (<c>gFlushDeferredAssetReleases.c:57-59</c>): the chunk count and the frame sum drop to zero and
    /// <c>current</c> becomes <c>0xFF</c>. Without it the second portrait of a mission keeps the chunk
    /// count of the first, so gParseStreamedModuleChunks.c:177 refuses the new chunks and the old ones
    /// replay. The frame slots keep their pointers, as in retail (see <see cref="Reset"/>); the port
    /// has no deferred reference queue, so only the three queue bytes are written.
    /// </remarks>
    public void StartStream(int streamId)
    {
        OutStreamId = streamId;
        ChunkCount = 0;
        FrameTotal = 0;
        Current = NoFrame;
        // gServiceStreamRequestQueue.c tail (:126-129): the request re-arms the module read at the
        // stream's tTOS offset - the RVWS-seen byte and the stop byte clear, unk0C = the id and
        // unk08 = the stream base plus the table entry - written through the scheduler's shared
        // D_800A0B70 words.
        ModuleRead.RvwsSeen = false;                               // :126 state->unk3C = 0
        ReadStopped = false;                                        // :127 state->unk20 = 0
        ActiveStreamId = streamId;                                  // :128 state->unk0C = value
        ReadPosition = CanmPortraitBank.StreamReadStart(_mission, streamId); // :129 state->unk08
        _chunksServed = false;
    }

    /// <summary>
    /// The requested module's chunks: the parser arms of gParseStreamedModuleChunks over the read
    /// range the original read callback delivers - the <c>CANM</c> arm (<c>:177-186</c>), the
    /// <c>VAGB</c> arm with its SPU byte-count accounting and load completion (<c>:158-176</c>) and
    /// the <c>VAGM</c> arm (<c>:134-157</c>).
    /// </summary>
    /// <remarks>
    /// Retail reads the module over the frames that follow the request and parses each of its chunks as
    /// it lands, so the port delivers the whole read range at the frame close after the request, while
    /// the <c>0x40</c> load bit of gServiceStreamRequestQueue.c:115 is still set (the async arrival
    /// frames remain unported, todo 167). The read start is the request's stream id through the
    /// mission's <c>tTOS</c> table (<c>gServiceStreamRequestQueue.c:125-130</c>: <c>state-&gt;unk4C +
    /// table[value].unk04</c>, where <c>unk4C</c> is the mission header's <c>CTRL</c> base,
    /// <c>gParseStreamedModuleChunks.c:126-131</c>, rate 0xFFFF from <c>gInitModuleStream.c:172</c>),
    /// and the range ends where the read callback (<c>gCompleteModuleBufferRead</c>,
    /// <c>func_80028918</c>) stops it: at the second 0x6000-byte buffer whose first word is the
    /// <c>RVWS</c> stream header - the first is the stream's own header and is parsed, the second
    /// belongs to the next stream and is recycled unparsed - or at the terminal position, the length
    /// of the file (<c>:82-85</c>). That stop is what attributes each chunk to its own stream id: on
    /// CW/M2C.MIS the request id 39 reads only <c>[0x342000, 0x348000)</c> (one
    /// <c>VAGB</c> block, no <c>CANM</c>), while the <c>CANM</c> pair at <c>0x3C0024</c>/<c>0x3C6000</c>
    /// belongs to the id 55 read (<c>[0x3C0000, 0x3D2000)</c>). Each buffer is parsed once
    /// (<c>gRetireParsedModuleBuffer.c</c> retires it), so the port serves the range once per request
    /// start. The <c>VAGB</c> upload runs through <see cref="Mixer"/> (<c>gUploadCvkSpuDataAndWait</c>,
    /// <c>func_80023CA4</c>): with no mixer the upload fails and the arm performs none of its writes,
    /// exactly like retail without an SPU base. A mission with no stream table delivers nothing and
    /// leaves the ring state as it is.
    /// </remarks>
    /// <returns>True when a portrait chunk was queued.</returns>
    public bool ServiceChunks()
    {
        if ((_ring.Flags & 0x40) == 0) return false;
        if (_chunksServed) return false;
        // The mission bytes never change, so the table search (a scan of the whole mission when it
        // has no table, as in every Precinct Assault mission) and the walk run once per stream id.
        _streamTable ??= CanmPortraitBank.FindStreamTable(_mission);
        if (_streamTable < 0) return false;
        if (_walkId != OutStreamId)
        {
            _walk = CanmPortraitBank.SelectStream(_mission, OutStreamId);
            _walkId = OutStreamId;
        }
        if (_walk.ReadStart < 0) return false;
        _chunksServed = true;
        _portraitQueued = false;
        // gLoadQueuedAssets.c:117 opens each frame's asset drain with gPopCompletedModuleAsset(1),
        // whose nonzero argument runs the parser before the asset list is looked at
        // (gPopCompletedModuleAsset.c:58-61). The parser queues no asset for a stream read (its SHOC
        // arm is not part of the port's stream walk), so the pop itself finds an empty list.
        _moduleRead.PopCompletedModuleAsset(1);
        return _portraitQueued;
    }

    /// <summary>
    /// func_8002902C gParseStreamedModuleChunks over the requested stream: the reads run through
    /// <see cref="PumpModuleReads"/>, then the chunk arms run over the buffers it delivered, in
    /// delivery order.
    /// </summary>
    /// <remarks>
    /// Retail interleaves the arms with the reads of the following frames. The port's reads complete
    /// at once, so the arms run after the read has stopped - the state in which the <c>VAGB</c>
    /// completion's gStartVagmAudioStream call arms (<c>gStartVagmAudioStream.c:58</c>, unk20 != 0).
    /// The words that start writes stay as they are: the frames of the repositioned <c>VAGM</c> read
    /// are not ported (todo 167).
    /// </remarks>
    private void ParseStreamedModuleChunks()
    {
        PumpModuleReads();
        foreach (int buffer in _parsedBuffers)
            foreach (var chunk in _walk.Chunks)
                if (chunk.Offset >= buffer && chunk.Offset - buffer < _moduleRead.ReadSize)
                    DispatchChunk(chunk);
    }

    /// <summary>The tag dispatch of gParseStreamedModuleChunks (<c>:88-187</c>) for one stream chunk.</summary>
    private void DispatchChunk(CanmPortraitBank.ModuleStreamChunk chunk)
    {
        switch (chunk.Kind)
        {
            case CanmPortraitBank.ModuleStreamChunkKind.Canm:
                if (ChunkCount < ChunkSlots)
                {
                    EnqueueChunk(chunk.Portrait!);                   // :177-186
                    _portraitQueued = true;
                }
                break;
            case CanmPortraitBank.ModuleStreamChunkKind.Vagb:
                VagbArm(chunk);
                break;
            case CanmPortraitBank.ModuleStreamChunkKind.Vagm:
                VagmArm(chunk);
                break;
        }
    }

    /// <summary>
    /// The buffer loop of gParseStreamedModuleChunks: service the rings and collect the completions
    /// (<c>gServiceModuleReadQueues(1)</c>), take each parse-list head, retire it
    /// (gRetireParsedModuleBuffer, func_80028D28) and service the rings again
    /// (<c>gServiceModuleReadQueues(0)</c>), in the C's order. The outer loop stands for the parser's
    /// calls of the following frames, collapsed because the host completes each read inside its start
    /// (todo 167): its next pass also resubmits recycled buffers, which the 27 shipped streams of five
    /// reads need beyond the supply of four. It ends when a call collects nothing, i.e. once the
    /// callback has stopped the read at the second <c>RVWS</c> buffer or at the terminal position.
    /// </summary>
    /// <remarks>
    /// The port's chunk arms decode from the mission image, so no buffer is retained for chunk
    /// references: the node's reference count stays 0 and every parsed node is recycled. Cells the
    /// stop left unread stay in the pending ring, as in retail.
    /// </remarks>
    private void PumpModuleReads()
    {
        var read = _moduleRead;
        _parsedBuffers.Clear();
        while (read.ServiceModuleReadQueues(1) is not null)
        {
            while (read.ParseHead is { } node)
            {
                _parsedBuffers.Add(node.Position);
                read.ParseHead = node.Next;                          // func_80028D28
                node.Next = null;
                read.RecycleModuleReadBuffer(node);
                read.ServiceModuleReadQueues(0);
            }
        }
    }

    /// <summary>
    /// The <c>VAGB</c> arm of gParseStreamedModuleChunks (<c>:158-176</c>): sets flag bit
    /// <c>0x01</c>, uploads the block's payload through <see cref="Mixer"/>
    /// (<c>gUploadCvkSpuDataAndWait</c>, <c>func_80023CA4</c>, payload <c>size - 0x18</c>, mode = the
    /// block index) and, only on a successful upload, resets <see cref="AudioByteCount"/> for index 1,
    /// adds the rounded upload count - <c>((size + 0x27) &gt;&gt; 6) &lt;&lt; 6</c> of <c>:162</c>,
    /// the same rounding <c>gUploadCvkSpuDataAndWait.c:44</c> applies to <c>size - 0x18</c> - and, on
    /// the last block (index == total), completes the load: the deadline clears, flag <c>0x04</c> sets
    /// and <c>0x40</c> clears, a latched preemption becomes flag <c>0x08</c>, and unless the game is
    /// suspended the VAGM stream starts.
    /// </summary>
    private void VagbArm(CanmPortraitBank.ModuleStreamChunk chunk)
    {
        _ring.Flags |= 1;                                            // :159
        int uploaded = Mixer?.UploadCvkSpuData(chunk.Size - 0x18, chunk.Index) ?? 0;
        if (uploaded == 0) return;                                   // :160 failed upload: no writes
        if (chunk.Index == 1) AudioByteCount = 0;                    // :161
        AudioByteCount += uploaded;                                  // :162 ((size + 0x27) >> 6) << 6
        if (chunk.Index != chunk.Total) return;                      // :163
        _ring.StreamDeadline = 0;                                    // :164
        _ring.Flags = (byte)((_ring.Flags | 4) & 0xBF);              // :165
        if (_ring.Latch != 0)                                        // :166-169
        {
            _ring.Flags |= 8;
            _ring.Latch = 0;
        }
        if (!GameSuspended)                                          // :170
        {
            Playing = true;                                          // :171 state->playing = 1
            StartVagmAudioStream(1);                                 // :172 func_8002A16C
        }
    }

    /// <summary>
    /// The <c>VAGM</c> arm of gParseStreamedModuleChunks (<c>:134-157</c>): queues the block into the
    /// mixer's <c>gVagmRing</c> (prime counting and the initialize trigger live there) and, when the
    /// queued block is the last of its set while a playback runs, clears <see cref="Playing"/> and
    /// repositions the read to <c>state-&gt;c + state-&gt;b</c> (<c>:152-155</c>). No shipped stream
    /// read range contains a <c>VAGM</c> block (census of the nine Crime War missions, todo 167) - the
    /// <c>VAGM</c> blocks live in the region only the post-completion repositioned read reaches; the start
    /// now writes that position (<c>gStartVagmAudioStream.c:69</c>, through the mixer) but no ported read
    /// walks from it - so this arm is unreachable from shipped data for now.
    /// </summary>
    private void VagmArm(CanmPortraitBank.ModuleStreamChunk chunk)
    {
        bool queued = Mixer?.QueueVagmBlock() ?? false;
        if (queued && Mixer!.VagmCallGate != 0 && chunk.Index + 1 == chunk.Total && Playing)
        {
            Playing = false;                                         // :153
            ReadPosition = CanmPortraitBank.ModuleStreamBase(_mission) + VagmBaseOffset; // :154
        }
    }

    /// <summary>
    /// <c>func_8002A16C</c> <c>gStartVagmAudioStream</c> (<c>gStartVagmAudioStream.c:46-71</c>): the start
    /// itself is ported whole in <see cref="Mixer"/> (<see cref="SoundMixer.StartVagmAudioStream"/>, including
    /// the reader-word writes of :67-69); this production call passes the live reader words the C function
    /// reads - <c>unk44</c>, <c>unk20</c>, <c>unk4C</c> and <c>unk48</c> - and, when the start arms, applies
    /// the writes the mixer recorded back to the live words of <c>D_800A0B70</c> held here:
    /// <c>unk0C = -1</c> (:67), which disables the read callback's <c>RVWS</c> stop
    /// (<c>gCompleteModuleBufferRead.c:94</c>), <c>unk20 = 0</c> (:68) and
    /// <c>unk08 = unk4C + unk48 + gVagmNextChunkIndex * 0x6000</c> (:69).
    /// </summary>
    private void StartVagmAudioStream(int arg0)
    {
        if (Mixer?.StartVagmAudioStream(arg0, StreamArmed, ReadStopped, (_ring.Flags & 0x40) != 0,
                CanmPortraitBank.ModuleStreamBase(_mission), VagmBaseOffset) != true)
            return;
        ActiveStreamId = Mixer.VagmStartActiveStreamId;              // :67
        ReadStopped = Mixer.VagmStartReadStopped;                    // :68
        ReadPosition = Mixer.VagmStartReadPosition;                  // :69
    }

    /// <summary>
    /// The <c>canm</c> arm of gParseStreamedModuleChunks (<c>:177-186</c>): a chunk is kept while fewer
    /// than two are queued, sets the animation bit <c>0x02</c>, resets the frame sum for the first one
    /// and adds this chunk's frame count (<c>+0x16</c>) to it.
    /// </summary>
    public void EnqueueChunk(CanmPortraitBank chunk)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        if (ChunkCount >= ChunkSlots) return;                        // :177
        _frames[ChunkCount++] = chunk;                               // :180
        _ring.Flags |= 2;                                            // :182
        if (ChunkCount == 1) FrameTotal = 0;                         // :183-184
        FrameTotal += chunk.FrameCount;                              // :185
    }

    /// <summary>
    /// func_80029748 (<c>gStepSynchronizedPortrait.c:45-88</c>): starts the timed playback once the
    /// stream and animation bits are set, resolves the frame of <paramref name="frameTime"/>
    /// (<c>D_8009FAA4</c>) and queues its upload to VRAM (<c>0x3C0</c>, <c>0x1CC</c>).
    /// </summary>
    /// <returns>The frame switch <c>D_8009FAC8</c>: 1 while a frame plays, 0 when the bank is spent.</returns>
    public int Step(int frameTime)
    {
        PortraitStreamId = OutStreamId;                              // :52
        if ((_ring.Flags & 4) == 0) return 0;                        // :53
        if ((_ring.Flags & 8) != 0) return 0;                        // :54
        if ((_ring.Flags & 0x30) == 0)                               // :55-61
        {
            _ring.Flags |= 0x30;
            StartVoice?.Invoke(OutStreamId, AudioByteCount);
            if ((_ring.Flags & 2) != 0)
                StartTick = unchecked(frameTime - FrameTicks);        // :59
            else
                _ring.Flags &= 0xDF;                                 // :60
        }
        if ((_ring.Flags & 2) == 0) return 0;                        // :62
        int index = unchecked((frameTime - StartTick) / FrameTicks - 1); // :66-67
        if (index >= FrameTotal)                                     // :68
        {
            _ring.Flags &= 0xDF;                                     // :69
            if ((_ring.Flags & 0x10) == 0) _ring.Flags |= 8;          // :70
            // The 0x10 latch of :56 is cleared by the tracked voice itself, not here: retail ends the
            // voice in gUpdateTrackedSoundVoice (func_80023D78) once the tick passes start + delay,
            // and gStopTrackedSoundVoice's tail runs gMarkPortraitVoiceStopped (func_80029720,
            // ScriptEventRing.MarkPortraitVoiceStopped) - wired through StartVoice and the scene's
            // sound update. While it stays set the queue service of gServiceStreamRequestQueue.c:81
            // (Flags & 0x70) refuses every later request.
            return 0;
        }
        if (index == Current) return 1;                              // :73
        Current = index;                                             // :74
        if (!Resolve(index, out var chunk, out int local)) return 1;
        Uploads.Queue(0, chunk, local, CanmPortraitBank.VramX, CanmPortraitBank.VramY, 0); // :83-84
        return 1;
    }

    /// <summary>
    /// The chunk walk of <c>:75-82</c>: subtract the current chunk's length and step to the next one
    /// while the index still exceeds the first chunk's length, which the C reads once into
    /// <c>length</c>. Every chunk of a portrait carries the same frame count in the retail data, which
    /// is what that single length assumes.
    /// </summary>
    /// <remarks>
    /// Two out-of-contract cases of the C are guarded instead of reproduced, because retail would read
    /// memory the port does not have: a negative index (only reachable when the frame clock is reset
    /// while a playback runs) reads below the chunk tag, and an index past the shorter first chunk of
    /// an unequal pair walks off <c>state-&gt;frames</c>.
    /// </remarks>
    private bool Resolve(int index, out CanmPortraitBank chunk, out int local)
    {
        int slot = 0;
        while (_frames[slot] is null) slot++;
        int length = _frames[slot]!.FrameCount;
        local = index;
        if (local >= length)
        {
            do
            {
                local -= _frames[slot]!.FrameCount;
                slot++;
            } while (local >= length && slot + 1 < ChunkSlots && _frames[slot + 1] is not null);
        }
        chunk = _frames[slot]!;
        return (uint)local < (uint)chunk.FrameCount;
    }

    /// <summary>
    /// The MDEC arm of the frame submission (<see cref="VramUploadRing.Submit"/>): drains the queued
    /// uploads into <paramref name="vram"/> with the default VLC tables (func_80089A88 with
    /// D_8009C560) gDecodeMdecFrameToVram uses.
    /// </summary>
    /// <returns>Number of frames decoded into VRAM.</returns>
    public int Submit(Vram vram) => Uploads.Submit(vram, _table ??= WveVlcTable.BuildDefault());
}
