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
/// (<c>gAppendScriptEvent</c>, the producer the mission scripts use) and the scene's frame close is
/// the consumer.
/// </summary>
public sealed class RepeatedPortraitRequestTests
{
    /// <summary>The radio message id the board entry measures.</summary>
    private const short Message = 0x2A;

    /// <summary>A second id, so a request that is not the current stream still starts its own.</summary>
    private const short OtherMessage = 0x2B;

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

    /// <summary>One frame close of the level, i.e. one consumer pass of the script event ring.</summary>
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
        Assert.Equal(0x0E, ring.Flags); // 0x04 + 0x02 plus the 0x08 end bit of gStepSynchronizedPortrait.c:70

        // The frame close that follows takes the entry.
        Frame(scene);

        Assert.Equal(0, ring.Count);                    // serviced, not dropped
        Assert.Equal(new short[] { Message }, starts);  // :94-97 skipped the start block, so no :118 flush
        Assert.Equal(Message, portrait.OutStreamId);    // gOutStreamId kept
        Assert.Equal(0, ring.StreamDeadline);           // no new 0xBB8 deadline
        Assert.Equal(0, ring.Flags & 0x40);             // no load bit: nothing is requested again
        Assert.Equal(0, ring.Flags & 0x08);             // the shortcut's gBitFieldState &= 0xF7
        Assert.Equal(0x36, ring.Flags);                 // and gStepSynchronizedPortrait.c:55-61 re-armed 0x30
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
    /// A stream without module chunks (PA/CONFT.MIS carries no <c>CANM</c>) leaves the load state only
    /// through the <c>0xBB8</c> deadline. This pins the port's deliberate deviation at that deadline,
    /// not retail: <c>gUpdatePortraitStream.c:44-50</c> clears the deadline, runs the guarded stop
    /// <c>gStopPortraitStreamAndVoice</c> and, with bit <c>0x40</c> still set, zeroes the flags and
    /// writes <c>gOutStreamId = -1</c>. The port clears only the deadline, the flags and the latch and
    /// keeps the stream id, because it has no audio-stream completion and a chunkless stream ends on
    /// this deadline. A duplicate request queued during that load is therefore still the same stream
    /// in the port when the deadline passes: it clears bit <c>0x08</c> and arms no new deadline. The
    /// unported retail expiry path is todo 215.
    /// </summary>
    [ConftFact]
    public void DeadlineExpiryKeepsTheStreamIdSoADuplicateStaysTheSameStream()
    {
        string? path = LevelSceneRetirementTests.FindMission();
        Assert.True(path != null, "retail mission PA/CONFT.MIS is absent (FC_REQUIRE_RETAIL=1)");
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        var ring = pads.VmState.EventRing;
        var portrait = Assert.IsType<PortraitPlayback>(scene.Portrait);
        var starts = new List<short>();
        scene.OnScriptEvent = starts.Add;

        Request(pads, Message);
        Frame(scene, dt: 100);
        Assert.Equal(new short[] { Message }, starts);
        Assert.Equal(0x40, ring.Flags);
        Assert.NotEqual(0, ring.StreamDeadline);
        Assert.Equal(0, portrait.ChunkCount); // no CANM chunk: nothing loads, the deadline decides

        // The duplicate of the same message joins the ring while that chunkless stream loads.
        int head = ring.Head;
        Request(pads, Message);
        Assert.Equal(1, ring.Count);
        Assert.Equal(head, ring.Head);

        int frames = 0;
        while (ring.StreamDeadline != 0 && frames < 200)
        {
            Frame(scene, dt: 100);
            frames++;
        }
        Assert.True(frames < 200, "the load deadline never expired");

        Assert.Equal(0, ring.Flags & 0x40);            // the expiry cleared the load bit
        Assert.Equal(Message, portrait.OutStreamId);   // port deviation: retail writes -1 (:47-49, todo 215)
        Assert.Equal((head + 1) & 7, ring.Head);       // the duplicate was serviced, not left behind
        Assert.Equal(new short[] { Message }, starts); // and the shortcut handled it, not :118
        Assert.Equal(0, ring.StreamDeadline);          // so no new 0xBB8 deadline was armed
    }
}
