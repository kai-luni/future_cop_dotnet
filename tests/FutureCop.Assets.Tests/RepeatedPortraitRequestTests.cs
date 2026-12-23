using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 211: the same-stream shortcut of <c>gServiceStreamRequestQueue</c> (<c>func_80029C34</c>). A
/// request whose id equals <c>gOutStreamId</c> only clears bit <c>0x08</c> and falls through to the
/// queue tail (<c>gServiceStreamRequestQueue.c:94-97</c>), so the start block of <c>:114-118</c> - the
/// <c>0x40</c> load bit, the latch, the <c>0xBB8</c> deadline and the deferred-release flush - is
/// skipped and the portrait already loaded for that id replays. Every frame below is driven through
/// <see cref="LevelScene.AdvanceSoloFrame"/>: the request enters the ring through RPNS op 12
/// (<c>gAppendScriptEvent</c>, the producer the mission scripts use) and the scene's
/// <c>func_80027D9C</c> port on the frame path is the consumer.
/// </summary>
public sealed class RepeatedPortraitRequestTests
{
    /// <summary>
    /// The radio message id the board entry measures. Under the read callback's <c>RVWS</c> stop
    /// (<c>gCompleteModuleBufferRead</c>, <c>func_80028918</c>) tTOS entry 3 owns the first CANM pair
    /// (read <c>[0x1F8000, 0x20A000)</c>); the earlier entry-1 attribution crossed stream boundaries.
    /// </summary>
    private const short Message = 0x03;

    /// <summary>A second id (tTOS entry 11 -> the second CANM pair, read <c>[0x23A000, 0x24C000)</c>),
    /// so a request that is not the current stream still starts its own.</summary>
    private const short OtherMessage = 0x0B;

    /// <summary>First <c>CANM</c> chunk of CW/M2C.MIS, the portrait of the first message.</summary>
    private const int FirstChunk = 2064420;

    /// <summary>The chunk pair after it: what a restart of the first message loads instead.</summary>
    private const int SecondChunk = 2334756;

    /// <summary>Frames one portrait needs at most (its 30 frames of 30 ticks, one frame each).</summary>
    private const int PlayOutCap = 600;

    /// <summary>CW/M2C.MIS: the mission whose <c>CANM</c> portraits the board entry measured.</summary>
    private static string? FindMission()
    {
        string? disc = LevelTerrainTests.FindDisc();
        if (disc is null) return null;
        string candidate = Path.Combine(disc, "CW", "M2C.MIS");
        return File.Exists(candidate) ? candidate : null;
    }

    /// <summary>One frame of the level, i.e. one consumer pass of the script event ring.</summary>
    private static void Frame(LevelScene scene, int dt = RetailClock.TicksPerFrame) =>
        scene.AdvanceSoloFrame(dt, 0, 0, default);

    /// <summary>
    /// RPNS op 12 of the mission VM: <c>gAppendScriptEvent</c> pushes <paramref name="id"/> onto the
    /// scene's ring.
    /// </summary>
    private static void Request(PurchasePadSystem pads, short id) =>
        RpnsScriptVm.Execute(new byte[] { (byte)(0x80 | id), 0x0C, 0x00 }, pads.VmState);

    /// <summary>
    /// Advances frames while the ring is busy (<c>Flags &amp; 0x70</c>, <c>gServiceStreamRequestQueue.c:81</c>)
    /// until the loaded portrait has played out, so the next queued entry can be serviced.
    /// </summary>
    private static int PlayOut(LevelScene scene, ScriptEventRing ring)
    {
        int frames = 0;
        while ((ring.Flags & 0x70) != 0 && frames < PlayOutCap)
        {
            Frame(scene);
            frames++;
        }
        return frames;
    }

    /// <summary>
    /// Requests <see cref="Message"/> through the ring and lets its chunks land. The start block of
    /// <c>:114-118</c> latches the id, the load bit and the <c>0xBB8</c> deadline; the requested
    /// module's chunks follow at the next frame close, whose completion clears the deadline again
    /// (<c>gParseStreamedModuleChunks.c:163-166</c>).
    /// </summary>
    /// <returns>The first loaded chunk and the frame total of the loaded portrait.</returns>
    private static (int Chunk, int FrameTotal) StartAndLoad(LevelScene scene, PurchasePadSystem pads,
        ScriptEventRing ring, PortraitPlayback portrait)
    {
        Request(pads, Message);
        Frame(scene);
        Assert.Equal(0x40, ring.Flags);
        Assert.NotEqual(0, ring.StreamDeadline);
        Frame(scene);
        Assert.Equal(0, ring.StreamDeadline);
        Assert.Equal(Message, portrait.OutStreamId);
        Assert.Equal(0, portrait.Current);
        var chunk = portrait.QueuedChunk(0);
        Assert.NotNull(chunk);
        return (chunk!.Offset, portrait.FrameTotal);
    }

    /// <summary>
    /// Repeating the request of the stream that is already loaded replays it: the entry is serviced
    /// (so the shortcut took it, not the busy gate), no start block runs, no chunk is reloaded, no
    /// deadline is armed and the playback restarts on the frames that are already queued.
    /// </summary>
    [RetailFact]
    public void RepeatedRequestReplaysTheLoadedPortraitWithoutReloadOrDeadline()
    {
        string mission = FindMission()!;
        var scene = new LevelScene(mission);
        scene.EnableObjectives();
        scene.SfxMixer = new SoundMixer(); // the host's mixer: the VAGB upload completes the load
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        var ring = pads.VmState.EventRing;
        var portrait = Assert.IsType<PortraitPlayback>(scene.Portrait);
        var starts = new List<short>();
        scene.OnScriptEvent = starts.Add;

        var (chunk, frameTotal) = StartAndLoad(scene, pads, ring, portrait);
        Assert.Equal(new short[] { Message }, starts);
        Assert.Equal(FirstChunk, chunk);

        // The same message again while its portrait still plays: the ring is busy, so the entry waits
        // at the head like any queued request of gQueueScriptEvent.
        Request(pads, Message);
        Assert.Equal(1, ring.Count);
        int frames = PlayOut(scene, ring);
        Assert.True(frames < PlayOutCap, $"the loaded portrait did not play out in {frames} frames");
        Assert.Equal(0x0F, ring.Flags); // 0x01 (VAGB arm :158) + 0x04 + 0x02 plus the 0x08 end bit

        // The frame close that follows takes the entry.
        Frame(scene);

        Assert.Equal(0, ring.Count);                    // serviced, not dropped
        Assert.Equal(new short[] { Message }, starts);  // :94-97 skipped the start block, so no :118 flush
        Assert.Equal(Message, portrait.OutStreamId);    // gOutStreamId kept
        Assert.Equal(0, ring.StreamDeadline);           // no new 0xBB8 deadline
        Assert.Equal(0, ring.Flags & 0x40);             // no load bit: nothing is requested again
        Assert.Equal(0, ring.Flags & 0x08);             // the shortcut's gBitFieldState &= 0xF7
        Assert.Equal(0x37, ring.Flags);                 // 0x01 VAGB bit :159, and :55-61 re-armed 0x30
        Assert.Equal(FirstChunk, portrait.QueuedChunk(0)!.Offset); // the same already-loaded chunk
        Assert.Equal(frameTotal, portrait.FrameTotal);
        // The replay itself: the loaded bank plays from its first frame again. It is only reachable
        // because the shortcut cleared 0x08 - the step returns at gStepSynchronizedPortrait.c:54 while
        // that bit is set.
        Assert.Equal(0, portrait.Current);
        Assert.True(scene.FrameSwitch);
    }

    /// <summary>
    /// A request for another id is not the current stream, so the start block runs: the id latches,
    /// the load bit and the <c>0xBB8</c> deadline are armed and the mission's next chunk pair - not
    /// the one already queued - is loaded and played.
    /// </summary>
    [RetailFact]
    public void DifferentRequestReloadsAndPlaysTheNextPortrait()
    {
        string mission = FindMission()!;
        var scene = new LevelScene(mission);
        scene.EnableObjectives();
        scene.SfxMixer = new SoundMixer(); // the host's mixer: the VAGB upload completes the load
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        var ring = pads.VmState.EventRing;
        var portrait = Assert.IsType<PortraitPlayback>(scene.Portrait);
        var starts = new List<short>();
        scene.OnScriptEvent = starts.Add;

        var (chunk, _) = StartAndLoad(scene, pads, ring, portrait);
        Assert.Equal(FirstChunk, chunk);
        int frames = PlayOut(scene, ring);
        Assert.True(frames < PlayOutCap, $"the loaded portrait did not play out in {frames} frames");

        Request(pads, OtherMessage);
        Frame(scene);

        Assert.Equal(new short[] { Message, OtherMessage }, starts); // :118 ran for the new id
        Assert.Equal(OtherMessage, portrait.OutStreamId);
        Assert.Equal(0x40, ring.Flags);
        Assert.NotEqual(0, ring.StreamDeadline);                     // :117 arms a new deadline

        Frame(scene);                                                // the next chunks land
        Assert.Equal(0, ring.StreamDeadline);
        Assert.Equal(0, portrait.Current);
        Assert.Equal(SecondChunk, portrait.QueuedChunk(0)!.Offset);  // reloaded, not the reused pair
    }

    /// <summary>
    /// The <c>0xBB8</c> load deadline of a still-loading stream (PA/CONFT.MIS carries no <c>CANM</c>)
    /// ends it the way <c>gUpdatePortraitStream.c:44-50</c> does: the deadline clears (<c>:45</c>),
    /// the guarded stop <c>gStopPortraitStreamAndVoice</c> (<c>func_80029DD8</c>, <c>:46</c>) releases
    /// the tracked voice before anything else, and with bit <c>0x40</c> still set the bit field is
    /// zeroed (<c>:48</c>) and <c>gOutStreamId</c> takes <c>-1</c> (<c>:49</c>). A duplicate of the
    /// same message queued during that load is therefore not the current stream any more: the same
    /// frame close services it through the start block of <c>gServiceStreamRequestQueue.c:114-118</c>
    /// instead of the <c>:94-97</c> shortcut. The end of the chunkless stream is unchanged - the
    /// deadline still runs out after <c>0xBB8</c> ticks plus the strict compare of <c>:44</c> and the
    /// <c>0x70</c> gate reopens in the expiry frame - because nothing ever completes its load.
    /// </summary>
    [ConftFact]
    public void DeadlineExpiryRunsTheGuardedStopSoTheDuplicateStartsANewStream()
    {
        // Frame delta of the scenario (40 ticks, inside the retail gFrameDelta range). It was 100: a
        // first frame of 100 ticks runs every Cfun timer whose load remainder is below 100, and since
        // todo 246 put their trigger and action draws on the level's one primary stream, one of those
        // actions appends message 0x1E to the ring ahead of the duplicate below, which then could not
        // be the next serviced entry. With 40 the duplicate is queued before that event; one
        // generator per consumer still passes with 100.
        const int dt = 40;
        string? path = LevelSceneRetirementTests.FindMission();
        Assert.True(path != null, "retail mission PA/CONFT.MIS is absent (FC_REQUIRE_RETAIL=1)");
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        var ring = pads.VmState.EventRing;
        var portrait = Assert.IsType<PortraitPlayback>(scene.Portrait);
        var starts = new List<short>();
        scene.OnScriptEvent = starts.Add;
        int releases = 0;
        string releaseState = "";
        ring.ReleaseTrackedVoice = () =>
        {
            releases++;
            // gStopPortraitStreamAndVoice.c:40-45: the guard is already latched, the flags and the
            // latch are still the caller's, and gUpdatePortraitStream.c:45 cleared the deadline.
            releaseState = $"{ring.RegisterGuard}:{ring.Flags:X2}:{ring.Latch}:{ring.StreamDeadline}";
        };

        Request(pads, Message);
        Frame(scene, dt);
        Assert.Equal(new short[] { Message }, starts);
        Assert.Equal(0x40, ring.Flags);
        Assert.Equal(dt + 0xBB8, ring.StreamDeadline);
        Assert.Equal(0, portrait.ChunkCount); // no CANM chunk: nothing loads, the deadline decides

        // The duplicate of the same message joins the ring while that chunkless stream loads. Op 12
        // is gAppendScriptEvent, which queues it behind the head without the latch or the stop the
        // op 13 producer runs (gQueueScriptEvent.c:63-69).
        int head = ring.Head;
        Request(pads, Message);
        Assert.Equal(1, ring.Count);
        Assert.Equal(head, ring.Head);

        // Run the clock past the deadline of :44 (strictly below the counter).
        int deadline = ring.StreamDeadline;
        int frames = 0, tick = dt;
        while (tick <= deadline && frames < 200)
        {
            Frame(scene, dt);
            tick += dt;
            frames++;
        }
        Assert.Equal(0xBB8 / dt + 1, frames); // the chunkless hold: 0xBB8 ticks plus the strict compare
        Assert.Equal(1, releases);            // :46 ran the guarded stop once
        // The load set the VAGB arm's bit 0x01 (gParseStreamedModuleChunks.c:159 sets it before the
        // upload check; without a mixer the upload itself fails and nothing else is written).
        Assert.Equal("1:41:0:0", releaseState);
        Assert.Equal(new short[] { Message, Message }, starts); // :114-118, not the :94-97 shortcut
        Assert.Equal((head + 1) & 7, ring.Head);               // the duplicate was serviced
        Assert.Equal(Message, portrait.OutStreamId);            // the restarted stream latched its id
        Assert.Equal(0x40, ring.Flags);                         // and its load bit of :115
        Assert.Equal((byte)0, ring.Latch);
        Assert.Equal((byte)0, ring.RegisterGuard);              // cleared again at :121
        Assert.Equal(tick + 0xBB8, ring.StreamDeadline);        // :117 armed a fresh deadline
        Assert.Equal(0, portrait.ChunkCount);
    }
}
