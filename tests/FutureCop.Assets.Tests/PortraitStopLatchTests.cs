using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 205: the portrait stop clears the tracked-voice latch. The original's
/// <c>gStopPortraitStreamAndVoice</c> (<c>func_80029DD8</c>, <c>gStopPortraitStreamAndVoice.c:35-46</c>)
/// calls <c>gStopTrackedSoundVoice</c> (<c>gStopTrackedSoundVoice.c:55-69</c>), whose last statement is
/// <c>gMarkPortraitVoiceStopped</c> (<c>gMarkPortraitVoiceStopped.c:31-39</c>): bit <c>0x10</c> of the
/// shared flag byte <c>D_8009F6B8</c> clears, and <c>0x08</c> follows only while the value read before
/// that clear lacked <c>0x20</c>. The consumer's <c>0x70</c> gate
/// (<c>gServiceStreamRequestQueue.c:81</c>) is what makes that bit matter: while it stays set, a radio
/// message requested during a portrait is never served.
/// </summary>
public class PortraitStopLatchTests
{
    private const string M2C = "CW/M2C.MIS";
    private const byte Sentinel = 0x5A;

    /// <summary>
    /// The stream id the script pushes into the request ring (see <see cref="PortraitPlayback"/>).
    /// Under the read callback's <c>RVWS</c> stop (<c>gCompleteModuleBufferRead</c>,
    /// <c>func_80028918</c>) tTOS entry 3 is the mission's first <c>CANM</c>-carrying stream
    /// (<c>[0x1F8000, 0x20A000)</c>); the earlier 0x2A attribution crossed stream boundaries.
    /// </summary>
    private const short PortraitStreamId = 0x03;

    /// <summary>The radio message requested while <see cref="PortraitStreamId"/> still plays.</summary>
    private const short RadioMessage = 0x2B;

    /// <summary>The entity-tagged request of <c>gQueueEntityStreamRequest</c> (<c>func_80029A60</c>).</summary>
    private const short PriorityMessage = 0x2C;

    /// <summary>
    /// One tick per frame through the solo frame path (<c>gRunSoloSessionFrame</c>) at a neutral pad,
    /// as <see cref="PortraitPlaybackTests"/> advances the portrait clock.
    /// </summary>
    private static void AdvanceFrame(LevelScene scene) =>
        scene.AdvanceSoloFrame(1, 0, 0, AnalogPad.Digital);

    private static byte[] SentinelFrame()
    {
        var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
        Array.Fill(rgb, Sentinel);
        return rgb;
    }

    /// <summary>RPNS op 13 (<c>gQueueScriptEvent</c>, <c>func_80029974</c>) of <paramref name="value"/>.</summary>
    private static void QueueEvent(RpnsVmState state, short value) =>
        RpnsScriptVm.Execute(new[] { unchecked((byte)(0x80 | value)), (byte)0x0D, (byte)0x00 }, state);

    /// <summary>
    /// The divergence: a radio message requested during a portrait reaches the guarded stop of
    /// <c>gQueueScriptEvent.c:69</c> with the voice latch <c>0x10</c> of the playing portrait
    /// (<c>gStepSynchronizedPortrait.c:56</c>). Retail's stop clears it, so the flags end at <c>0x0F</c>
    /// and the consumer's <c>0x70</c> gate reopens on the next frame; without the clear they end at
    /// <c>0x1F</c>, the gate stays shut and the message plays never.
    /// </summary>
    [MissionFact(M2C)]
    public void InterruptedPortrait_ClearsTheLatch_AndTheQueuedMessageIsServed()
    {
        var scene = new LevelScene(RetailMissions.Find(M2C)!);
        scene.EnableObjectives();
        scene.SfxMixer = new SoundMixer(); // the host's mixer: the VAGB upload completes the load
        var portrait = scene.Portrait!;
        var pads = scene.PurchasePads!;
        var ring = pads.VmState.EventRing;
        var served = new List<short>();
        scene.OnScriptEvent = served.Add;

        // The first portrait: the request latches <c>0x40</c>, its chunks land on the next frame and
        // gStepSynchronizedPortrait.c:55-58 sets <c>0x30</c> and starts the animation.
        ring.Append(PortraitStreamId);
        AdvanceFrame(scene);
        Assert.Equal(PortraitStreamId, portrait.OutStreamId);
        AdvanceFrame(scene);
        Assert.True(scene.FrameSwitch);
        Assert.Equal(0x37, ring.Flags); // 0x01 (VAGB arm :159), 0x04 (stream), 0x02 (animation), 0x30 (voice latch)
        var firstClose = SentinelFrame();
        Assert.False(scene.PaintPortraitPanel(firstClose, 0));
        Assert.All(firstClose, b => Assert.Equal(Sentinel, b));
        AdvanceFrame(scene);
        var painted = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(painted, 0));
        Assert.Contains(painted, b => b != Sentinel);

        // The radio message arrives while the portrait still plays: a non-empty, non-loading ring, so
        // gQueueScriptEvent.c:66-69 takes the guarded stop (<c>0x40</c> is clear, <c>0x30</c> is not).
        QueueEvent(pads.VmState, RadioMessage);
        Assert.Equal((short)RadioMessage, ring.GetValue(ring.Head));

        // gStopPortraitStreamAndVoice.c:41-45 in the order of the C: the guard latches, the voice
        // release of func_80023E84 ends in gMarkPortraitVoiceStopped (bit 0x10 clears), then the
        // deadline and the latch clear and the flags are rewritten as (0x27 & 0xDF) | 0x08.
        Assert.Equal((byte)0x0F, ring.Flags);
        Assert.Equal((byte)0, ring.Latch);
        Assert.Equal(0, ring.StreamDeadline);
        Assert.Equal((byte)1, ring.RegisterGuard);

        // The next frame close passes the reopened 0x70 gate and starts the queued message; the
        // stopped portrait no longer steps (<c>gStepSynchronizedPortrait.c:54</c>, bit 0x08).
        AdvanceFrame(scene);
        Assert.Equal(new short[] { PortraitStreamId, RadioMessage }, served);
        Assert.Equal(RadioMessage, portrait.OutStreamId);
        Assert.Equal((byte)0x40, ring.Flags); // the new stream of gServiceStreamRequestQueue.c:115
        Assert.False(scene.FrameSwitch);
        var stoppingFrame = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(stoppingFrame, 0));
        Assert.Equal(painted, stoppingFrame); // prior close's packet survives the stop close
        AdvanceFrame(scene);
        var afterStop = SentinelFrame();
        Assert.False(scene.PaintPortraitPanel(afterStop, 0));
        Assert.All(afterStop, b => Assert.Equal(Sentinel, b));
    }

    /// <summary>
    /// The same latch through the other production stop site: a priority entity request on a
    /// non-empty ring runs the guarded stop before it prepends
    /// (<c>gQueueEntityStreamRequest.c:74-79</c>, <c>func_80029A60</c>), so the voice latch
    /// <c>0x10</c> of the playing portrait has to clear there too and the next frame close serves the
    /// request instead of meeting a shut <c>0x70</c> gate (<c>gServiceStreamRequestQueue.c:81</c>).
    /// The stop leaves <c>0x0F</c> - never the <c>0x1F</c> of a stop that only rewrites
    /// <c>0x20</c>/<c>0x08</c> (<c>gStopPortraitStreamAndVoice.c:45</c>) - and it is the
    /// <c>gMarkPortraitVoiceStopped</c> tail of the release (<c>gStopTrackedSoundVoice.c:68</c>,
    /// <c>gMarkPortraitVoiceStopped.c:35-37</c>) that clears it.
    /// </summary>
    [MissionFact(M2C)]
    public void EntityRequestPreemption_ClearsTheLatch_AndIsServed()
    {
        var scene = new LevelScene(RetailMissions.Find(M2C)!);
        scene.EnableObjectives();
        scene.SfxMixer = new SoundMixer(); // the host's mixer: the VAGB upload completes the load
        var portrait = scene.Portrait!;
        var ring = scene.PurchasePads!.VmState.EventRing;
        var served = new List<short>();
        scene.OnScriptEvent = served.Add;

        ring.Append(PortraitStreamId);
        AdvanceFrame(scene);
        AdvanceFrame(scene);
        Assert.True(scene.FrameSwitch);
        Assert.Equal((byte)0x37, ring.Flags); // 0x01 VAGB arm :159, 0x30 voice latch, 0x04 stream, 0x02 animation

        // A plain append has no flag gate (gAppendScriptEvent.c:50), so it only makes the ring
        // non-empty: that is what the priority request of :74 needs to reach the stop.
        ring.Append(RadioMessage);
        Assert.Equal((byte)0x37, ring.Flags);

        Assert.Equal(1, ring.QueueEntityStreamRequest(PriorityMessage, entity: null, priority: true));

        // gStopPortraitStreamAndVoice.c:41-45 again: the release ends with the 0x10 clear, then the
        // deadline and the latch clear and the rewrite (0x27 & 0xDF) | 0x08 runs.
        Assert.Equal((byte)0x0F, ring.Flags);
        Assert.Equal((byte)0, ring.Latch);
        Assert.Equal(0, ring.StreamDeadline);
        Assert.Equal((byte)1, ring.RegisterGuard);
        Assert.Equal((short)PriorityMessage, ring.GetValue(ring.Head));

        // The next frame close passes the reopened gate and serves the priority request, which is
        // the refusal the shut gate would produce instead.
        AdvanceFrame(scene);
        Assert.Equal(new short[] { PortraitStreamId, PriorityMessage }, served);
        Assert.Equal(PriorityMessage, portrait.OutStreamId);
        Assert.Equal((byte)0x40, ring.Flags);
    }

    /// <summary>
    /// <c>gMarkPortraitVoiceStopped.c:33-38</c> on its own, both branches: <c>0x10</c> always clears,
    /// and <c>0x08</c> is set only with the <c>0x20</c> bit of the value read before that clear missing.
    /// </summary>
    [Fact]
    public void MarkPortraitVoiceStopped_Clears0x10_AndSets0x08OnlyWithout0x20()
    {
        // 0x1E (0x10|0x08|0x04|0x02, 0x20 clear): 0x10 clears, 0x08 is (re)set.
        var without = new ScriptEventRing(() => 0u, () => 1) { Flags = 0x1E };
        without.MarkPortraitVoiceStopped();
        Assert.Equal((byte)0x0E, without.Flags);

        // 0x36 (0x20|0x10|0x04|0x02, 0x20 set): 0x10 clears, 0x08 must NOT be set.
        var with = new ScriptEventRing(() => 0u, () => 1) { Flags = 0x36 };
        with.MarkPortraitVoiceStopped();
        Assert.Equal((byte)0x26, with.Flags);

        // 0x2A (0x20 kept, 0x08 clear): nothing to clear in 0x10, and no 0x08 either.
        var kept = new ScriptEventRing(() => 0u, () => 1) { Flags = 0x2A };
        kept.MarkPortraitVoiceStopped();
        Assert.Equal((byte)0x2A, kept.Flags);
    }

    /// <summary>
    /// The <c>0x20</c>-set branch through the whole stop: the mark leaves <c>0x08</c> clear
    /// (<c>0x36 &rarr; 0x26</c>), and the flag rewrite of <c>gStopPortraitStreamAndVoice.c:45</c> then
    /// sets it anyway, which is why both branches leave the stop at <c>0x0E</c>. The body runs once:
    /// the guard a set stop leaves behind makes the next call a no-op.
    /// </summary>
    [Fact]
    public void StopPortraitStreamAndVoice_With0x20Set_ClearsTheLatch_AndSkipsOnTheGuard()
    {
        var ring = new ScriptEventRing(() => 0u, () => 1)
        {
            Flags = 0x36,
            Latch = 0x7f,
            StreamDeadline = 0x1234,
        };

        ring.StopPortraitStreamAndVoice();

        Assert.Equal((byte)0x0E, ring.Flags); // (0x36 & 0xEF) & 0xDF | 0x08
        Assert.Equal((byte)0, ring.Latch);
        Assert.Equal(0, ring.StreamDeadline);
        Assert.Equal((byte)1, ring.RegisterGuard);

        // A set guard skips the whole body (gStopPortraitStreamAndVoice.c:39).
        ring.Flags = 0x36;
        ring.Latch = 0x7f;
        ring.StreamDeadline = 0x1234;
        ring.StopPortraitStreamAndVoice();
        Assert.Equal((byte)0x36, ring.Flags);
        Assert.Equal((byte)0x7f, ring.Latch);
        Assert.Equal(0x1234, ring.StreamDeadline);
        Assert.Equal((byte)1, ring.RegisterGuard);
    }
}
