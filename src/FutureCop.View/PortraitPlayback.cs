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
/// Not ported: the companion voice. Retail starts it with gAcquireTrackedSoundVoice /
/// gStartTrackedSoundVoice (<c>:57-58</c>) and the port has no tracked voice table, so the flag latch
/// runs and <see cref="StartVoice"/> carries the call for a host that ever gets one. The release side
/// matters even without a voice: only gMarkPortraitVoiceStopped
/// (<c>gMarkPortraitVoiceStopped.c:35-37</c>) clears the <c>0x10</c> latch, and <c>0x70</c> of that
/// byte is what closes the request queue of gServiceStreamRequestQueue.c:81, so <see cref="Step"/>
/// performs the release itself while <see cref="StartVoice"/> is unbound.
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
    private int? _streamTable;
    private readonly CanmPortraitBank?[] _frames = new CanmPortraitBank?[ChunkSlots];
    private WveVlcTable? _table;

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
    /// (<c>gPortraitAudioByteCount[0]</c>): the parser's VAGB byte sum at <c>D_800A0C30 + 0x14</c>.
    /// </summary>
    public int AudioByteCount { get; set; }

    /// <summary>The upload ring <c>D_800A0660</c> the step queues into.</summary>
    public VramUploadRing Uploads { get; } = new();

    /// <summary>
    /// gAcquireTrackedSoundVoice + gStartTrackedSoundVoice of <c>:57-58</c>, called with the stream id
    /// and <see cref="AudioByteCount"/> once per portrait. Unbound: the port has no tracked voices.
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
    }

    /// <summary>
    /// The requested module's chunks: the <c>CANM</c> arm of gParseStreamedModuleChunks
    /// (<c>:177-186</c>) and, with the last block, the completion of <c>:163-166</c>.
    /// </summary>
    /// <remarks>
    /// Retail reads the module over the frames that follow the request and parses each of its chunks as
    /// it lands, so the port delivers them at the frame close after the request, while the <c>0x40</c>
    /// load bit of gServiceStreamRequestQueue.c:115 is still set. The read start is the request's
    /// stream id through the mission's <c>tTOS</c> table (<c>gServiceStreamRequestQueue.c:125-130</c>:
    /// <c>state-&gt;unk4C + table[value].unk04</c>, where <c>unk4C</c> is the mission header's <c>CTRL</c>
    /// base, <c>gParseStreamedModuleChunks.c:126-131</c>, rate 0xFFFF from <c>gInitModuleStream.c:172</c>): <see cref="CanmPortraitBank.SelectStream"/>
    /// walks the 0x6000-byte blocks from that offset and keeps at most the two <c>CANM</c> chunks the
    /// <c>:177-186</c> arm accepts, stopping a block at <c>FILL</c> (<c>:188-195</c>). It has neither a
    /// module streamer nor an SPU upload, so the block completion of <c>:163-173</c> follows the
    /// delivery instead of the return of gUploadCvkSpuDataAndWait. A mission with no stream table (every
    /// Precinct Assault mission) delivers nothing and leaves the ring state as it is.
    /// </remarks>
    /// <returns>True when a portrait chunk was queued.</returns>
    public bool ServiceChunks()
    {
        if ((_ring.Flags & 0x40) == 0) return false;
        // The mission bytes never change, so the table search (a scan of the whole mission when it
        // has no table, as in every Precinct Assault mission) runs once.
        _streamTable ??= CanmPortraitBank.FindStreamTable(_mission);
        if (_streamTable < 0) return false;
        var chunks = CanmPortraitBank.SelectStream(_mission, OutStreamId);
        if (chunks.Count == 0) return false;
        foreach (var chunk in chunks)
        {
            if (ChunkCount >= ChunkSlots) break;
            EnqueueChunk(chunk);                                     // :177
        }
        // gParseStreamedModuleChunks.c:164-169: the last block clears the load deadline, sets bit
        // 0x04, and turns a latched preemption into bit 0x08.
        _ring.StreamDeadline = 0;
        _ring.Flags = (byte)((_ring.Flags | 4) & 0xBF);
        if (_ring.Latch != 0)
        {
            _ring.Flags |= 8;
            _ring.Latch = 0;
        }
        return chunks.Count > 0;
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
            // The voice of :57-58 ends here in the port: nothing else clears the 0x10 latch of :56,
            // and while it stays set the queue service of gServiceStreamRequestQueue.c:81
            // (Flags & 0x70) refuses every later request - the second portrait of a mission would
            // never play. Retail clears it from gMarkPortraitVoiceStopped (func_80029720,
            // ScriptEventRing.MarkPortraitVoiceStopped) when the tracked voice ends; a host that
            // binds StartVoice owns that call itself.
            if (StartVoice is null) _ring.MarkPortraitVoiceStopped();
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
