using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 167: the Crime War portrait panel plays. A script request queues the mission's <c>CANM</c>
/// chunks (gParseStreamedModuleChunks.c:177-186), <c>func_80029748</c> resolves the frame of the
/// current tick and queues its upload into the ring <c>D_800A0660</c> (<c>func_8001BBEC</c>), the frame
/// submission drains it into VRAM <c>(0x3C0, 0x1CC)</c> (<c>func_8001B4A8</c>), and the frame-close hook
/// <c>func_800486FC</c> with the layout mode <c>func_800487CC</c> decides whether
/// <c>gEmitHudPanelSprite</c> (<c>func_800485AC</c>) draws the panel of that frame.
/// </summary>
public class PortraitPlaybackTests
{
    private const string M2C = "CW/M2C.MIS";
    private const byte Sentinel = 0x5A;

    /// <summary>
    /// The value the script pushes into the request ring: it is the stream id <c>gOutStreamId</c>
    /// (<c>D_8009F6BC</c>) and selects this mission's <c>tTOS</c> entry 3 (0x12000 after the
    /// <c>CTRL</c> base 0x1E6000, read start 0x1F8000). Under the read callback's <c>RVWS</c> stop
    /// (<c>gCompleteModuleBufferRead</c>, <c>func_80028918</c>) that read delivers
    /// <c>[0x1F8000, 0x20A000)</c> - stopped at entry 4's header - which carries the mission's first
    /// pair of <c>CANM</c> chunks (see <see cref="CanmPortraitBank.SelectStream"/>). Entries 1 and 2
    /// are audio-only streams, so the earlier id 1 attribution was wrong.
    /// </summary>
    private const short RequestedStreamId = 0x03;

    /// <summary>The id of the mission's second portrait pair (<c>tTOS</c> entry 11, read start
    /// 0x23A000, delivering <c>[0x23A000, 0x24C000)</c>).</summary>
    private const short SecondStreamId = 0x0B;

    private static LevelScene CrimeWarScene()
    {
        var scene = new LevelScene(RetailMissions.Find(M2C)!);
        scene.EnableObjectives();
        // The live host attaches its output mixer on scene entry; without it the scene has no sound
        // system (gSpuBufferPtr == 0 in retail) and no VAGB upload succeeds, so no stream load ever
        // completes and no portrait plays.
        scene.SfxMixer = new SoundMixer();
        return scene;
    }

    /// <summary>One frame through the scene's solo or split production frame path.</summary>
    private static void AdvanceFrame(LevelScene scene, int ticks)
    {
        if (scene.SecondPlayer is null)
            scene.AdvanceSoloFrame(ticks, 0, 0, AnalogPad.Digital);
        else
            scene.AdvanceSplitFrame(ticks, 0, 0, AnalogPad.Digital, 0, AnalogPad.Digital);
    }

    private static byte[] SentinelFrame()
    {
        var rgb = new byte[LevelScene.Width * LevelScene.Height * 3];
        Array.Fill(rgb, Sentinel);
        return rgb;
    }

    /// <summary>
    /// The panel rectangle of gEmitHudPanelSprite.c:113-121 in the solo layout: 0x40 x 0x30 at
    /// (<c>0xF4</c>, <c>0xB2</c>), sampled from <c>(u, 0xCC)</c> of the tpage the packet latches.
    /// </summary>
    private static void AssertSoloPanel(LevelScene scene, byte[] rgb, CanmPortraitBank bank, int local)
    {
        var frame = bank.DecodeFrame(local, WveVlcTable.BuildDefault());
        Assert.Equal(MdecDecodeStatus.Complete, frame.Status);
        Assert.Equal((64, 48), (frame.Width, frame.Height));
        int distinct = 0;
        var seen = new HashSet<int>();
        for (int y = 0; y < LevelScene.Height; y++)
            for (int x = 0; x < LevelScene.Width; x++)
            {
                int o = (y * LevelScene.Width + x) * 3;
                bool inside = x >= 0xF4 && x < 0xF4 + 0x40 && y >= 0xB2 && y < 0xB2 + 0x30;
                if (!inside)
                {
                    Assert.True(rgb[o] == Sentinel && rgb[o + 1] == Sentinel && rgb[o + 2] == Sentinel,
                        $"({x},{y}) outside the panel changed");
                    continue;
                }
                int argb = frame.Argb[(y - 0xB2) * 64 + (x - 0xF4)];
                Assert.Equal(Expand5((argb >> 16) & 0xFF), rgb[o]);
                Assert.Equal(Expand5((argb >> 8) & 0xFF), rgb[o + 1]);
                Assert.Equal(Expand5(argb & 0xFF), rgb[o + 2]);
                if (seen.Add((rgb[o] << 16) | (rgb[o + 1] << 8) | rgb[o + 2])) distinct++;
            }
        Assert.True(distinct > 100, $"only {distinct} colours: not a picture");
    }

    /// <summary>
    /// The texels the drained ring entry leaves at <c>(0x3C0, 0x1CC)</c>: gDecodeMdecFrameToVram with
    /// mode 0 writes 15-bit texels whose mask bit is set (<see cref="CanmPortraitBank.UploadFrame"/>).
    /// </summary>
    private static void AssertVramHoldsFrame(LevelScene scene, CanmPortraitBank bank, int local)
    {
        var frame = bank.DecodeFrame(local, WveVlcTable.BuildDefault());
        Assert.Equal(MdecDecodeStatus.Complete, frame.Status);
        for (int row = 0; row < frame.Height; row++)
            for (int col = 0; col < frame.Width; col++)
            {
                int argb = frame.Argb[row * frame.Width + col];
                ushort expected = (ushort)(0x8000 | (((argb & 0xFF) >> 3) << 10)
                    | ((((argb >> 8) & 0xFF) >> 3) << 5) | (((argb >> 16) & 0xFF) >> 3));
                Assert.Equal(expected,
                    scene.Vram.ReadCell(CanmPortraitBank.VramX + col, CanmPortraitBank.VramY + row));
            }
    }

    /// <summary>MDEC 15-bit output keeps the top five bits; the GPU shows them widened.</summary>
    private static byte Expand5(int c8)
    {
        int c5 = c8 >> 3;
        return (byte)(((c5 << 3) | (c5 >> 2)) & 0xFF);
    }

    /// <summary>Checks one split sub-screen's half of the panel against decoded retail data.</summary>
    private static void AssertPanelFace(LevelScene scene, CanmPortraitBank bank, int local, int sub)
    {
        var decoded = bank.DecodeFrame(local, WveVlcTable.BuildDefault());
        Assert.Equal(MdecDecodeStatus.Complete, decoded.Status);
        int x0 = sub == 0 ? 0x80 : 0xA0;
        int u0 = sub == 0 ? 0 : 0x20;
        var rgb = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(rgb, sub));
        for (int y = 0; y < LevelScene.Height; y++)
            for (int x = 0; x < LevelScene.Width; x++)
            {
                int o = (y * LevelScene.Width + x) * 3;
                bool inside = x >= x0 && x < x0 + 0x20 && y >= 0xB2 && y < 0xB2 + 0x30;
                if (!inside)
                {
                    Assert.Equal(Sentinel, rgb[o]);
                    continue;
                }
                int argb = decoded.Argb[(y - 0xB2) * 64 + u0 + x - x0];
                Assert.Equal((Expand5((argb >> 16) & 0xFF), Expand5((argb >> 8) & 0xFF),
                    Expand5(argb & 0xFF)), (rgb[o], rgb[o + 1], rgb[o + 2]));
            }
    }

    [MissionFact(M2C)]
    public void ShippedMapZone_RequestsAndPaintsItsPortraitThroughTheSoloFrame()
    {
        var mission = File.ReadAllBytes(RetailMissions.Find(M2C)!);
        // The shipped zone's B7 0C 00 pushes 55 and runs gAppendScriptEvent
        // (gInterpretEntityScript.c:317-319); tTOS 55 owns this CANM pair.
        var chunks = CanmPortraitBank.SelectStream(mission, 55).Chunks
            .Where(c => c.Kind == CanmPortraitBank.ModuleStreamChunkKind.Canm)
            .Select(c => c.Portrait!).ToArray();
        Assert.Equal(new[] { 0x3C0024, 0x3C6000 }, chunks.Select(c => c.Offset).ToArray());
        var scene = CrimeWarScene();
        if (scene.Walker is null)
            scene.AttachWalker(MechSpawn.CreateWalker(scene.Actor, scene.Parts[0].Model, scene.Map, scene.Parts[1].Model));
        var zone = Assert.IsType<PurchasePad>(scene.PurchasePads!.FindPad(49));
        var walker = Assert.IsType<MechBody>(scene.Walker);
        Assert.Equal(PurchasePadKind.MapZone, zone.Kind);
        Assert.Equal(-1, zone.TargetId);
        Assert.Equal(0x3BA, zone.Script0Offset);
        Assert.Equal(new byte[] { 0xB7, 0x0C, 0x00 }, scene.PurchasePads.Pool.Slice(zone.Script0Offset)[..3].ToArray());
        var requests = new List<short>();
        scene.OnScriptEvent = requests.Add;
        walker.X = zone.WorldX;
        walker.Y = zone.WorldY;
        walker.Z = zone.WorldZ;

        AdvanceFrame(scene, 1); // gTestMapZoneTrigger.c:84-108 executes the shipped script
        Assert.True(zone.LastFire is { Triggered: true });
        Assert.Equal(new short[] { 55 }, requests);
        Assert.Equal(55, scene.Portrait!.OutStreamId); // gServiceStreamRequestQueue.c:114
        scene.PaintPortraitPanel(SentinelFrame(), 0);
        walker.X = unchecked(zone.WorldX + 0x400000); // prevent the zone firing again
        AdvanceFrame(scene, 1);
        var portrait = scene.Portrait;
        Assert.Equal(2, portrait.ChunkCount); // gParseStreamedModuleChunks.c:177-186
        Assert.Equal(chunks.Select(c => c.Offset), Enumerable.Range(0, 2).Select(i => portrait.QueuedChunk(i)!.Offset));
        Assert.Equal(0, portrait.Current); // gStepSynchronizedPortrait.c:59,66-67
        Assert.True(scene.FrameSwitch);
        Assert.False(scene.PaintPortraitPanel(SentinelFrame(), 0));
        AssertVramHoldsFrame(scene, chunks[0], 0); // gSubmitRenderFrame.c:346-357
        AdvanceFrame(scene, 1);
        var first = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(first, 0)); // gUpdateFrameCloseHud.c:47-51
        AssertSoloPanel(scene, first, chunks[0], 0);
        for (int tick = 4; tick <= 31; tick++)
        {
            AdvanceFrame(scene, 1);
            Assert.Equal(0, portrait.Current); // gStepSynchronizedPortrait.c:66-67
            scene.PaintPortraitPanel(SentinelFrame(), 0);
        }
        AdvanceFrame(scene, 1);
        Assert.Equal(1, portrait.Current);
        scene.PaintPortraitPanel(SentinelFrame(), 0);
        AssertVramHoldsFrame(scene, chunks[0], 1);
        AdvanceFrame(scene, 1);
        var second = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(second, 0));
        AssertSoloPanel(scene, second, chunks[0], 1);
        for (int i = 0; i < portrait.FrameTotal + 1 && scene.FrameSwitch; i++)
        {
            AdvanceFrame(scene, 30);
            scene.PaintPortraitPanel(SentinelFrame(), 0);
        }
        Assert.False(scene.FrameSwitch); // gStepSynchronizedPortrait.c:68-71
        AdvanceFrame(scene, 1);
        var off = SentinelFrame();
        Assert.False(scene.PaintPortraitPanel(off, 0));
        Assert.All(off, b => Assert.Equal(Sentinel, b));
    }

    [MissionFact(M2C)]
    public void PanelPaint_UsesPreviousCloseAtStartAndFrameTransition()
    {
        var banks = CanmPortraitBank.FindAll(File.ReadAllBytes(RetailMissions.Find(M2C)!));
        var scene = CrimeWarScene();
        scene.PurchasePads!.VmState.EventRing.Append(RequestedStreamId);

        AdvanceFrame(scene, 1);
        Assert.False(scene.PaintPortraitPanel(SentinelFrame(), 0));
        AdvanceFrame(scene, 1); // close queues frame 0; this frame's submit precedes that close
        Assert.True(scene.FrameSwitch);
        var beforeStart = SentinelFrame();
        Assert.False(scene.PaintPortraitPanel(beforeStart, 0));
        Assert.All(beforeStart, b => Assert.Equal(Sentinel, b));

        AdvanceFrame(scene, 1);
        var first = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(first, 0));
        AssertSoloPanel(scene, first, banks[0], 0);
        while (scene.Portrait!.Current == 0)
        {
            AdvanceFrame(scene, 1);
            var frame = SentinelFrame();
            Assert.True(scene.PaintPortraitPanel(frame, 0));
            // Even when this close queues frame 1, its submit belongs to the next display.
            AssertSoloPanel(scene, frame, banks[0], 0);
        }
        Assert.Equal(1, scene.Portrait!.Current);
        // A second paint of the same frame must not expose the newly drained frame.
        var repeat = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(repeat, 0));
        AssertSoloPanel(scene, repeat, banks[0], 0);
        AdvanceFrame(scene, 1);
        var second = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(second, 0));
        AssertSoloPanel(scene, second, banks[0], 1);
    }

    [MissionFact(M2C)]
    public void CrimeWarPortrait_PlaysEveryThirtyTicks_FromTheRequestRingToThePanel()
    {
        string mission = RetailMissions.Find(M2C)!;
        var banks = CanmPortraitBank.FindAll(File.ReadAllBytes(mission));
        Assert.True(banks.Count >= 2, "M2C carries fewer than two CANM chunks");
        var scene = CrimeWarScene();
        var portrait = scene.Portrait!;
        var ring = scene.PurchasePads!.VmState.EventRing;

        // A script request: gAppendScriptEvent (RPNS op 12) of the portrait's stream id.
        ring.Append(RequestedStreamId);

        // Frame 1 services the request: gServiceStreamRequestQueue.c:121-124 latches the stream id and
        // the 0x40 load bit. The module's blocks land on the frames that follow, so nothing plays yet.
        AdvanceFrame(scene, 1);
        Assert.Equal(RequestedStreamId, portrait.OutStreamId);
        Assert.Equal(0, portrait.ChunkCount);
        Assert.False(scene.FrameSwitch);

        // Frame 2: gParseStreamedModuleChunks keeps at most two chunks (:177) and sums their +0x16
        // frame counts into the byte func_80029748 compares against (:185, read back at :68), and the
        // same frame close steps the portrait.
        AdvanceFrame(scene, 1);
        Assert.Equal(2, portrait.ChunkCount);
        Assert.Equal(banks[0].FrameCount + banks[1].FrameCount, portrait.FrameTotal);
        // The scene holds its own copy of the image, so the queue is compared by chunk offset.
        Assert.Equal(banks[0].Offset, portrait.QueuedChunk(0)!.Offset);
        Assert.Equal(banks[1].Offset, portrait.QueuedChunk(1)!.Offset);
        // :59-60 seeds the start tick one frame back, so :66-67 resolves index 0 on this frame.
        Assert.Equal(0, portrait.Current);
        // :85 returns 1 while the bank lasts: gFrameSwitch (D_8009FAC8) is on.
        Assert.True(scene.FrameSwitch);

        // Frame 2's submit precedes this close: it drains frame 0 for the next frame, but
        // the panel uses close 1's off switch (gRunSoloSessionFrame.c:206, gUpdateFrameCloseHud.c:47-50).
        var beforeStart = SentinelFrame();
        Assert.False(scene.PaintPortraitPanel(beforeStart, 0));
        Assert.All(beforeStart, b => Assert.Equal(Sentinel, b));
        AssertVramHoldsFrame(scene, banks[0], 0);
        Assert.Equal(2, scene.HudLayout.Mode);
        AdvanceFrame(scene, 1);
        var rgb = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(rgb, 0));
        AssertSoloPanel(scene, rgb, banks[0], 0);

        // :66-67 again: the index only moves once thirty ticks have passed. The close at
        // tick 32 queues frame 1, but the displayed panel still holds frame 0 until tick 33.
        for (int tick = 4; tick <= 31; tick++)
        {
            AdvanceFrame(scene, 1);
            Assert.Equal(0, portrait.Current);
            AssertVramHoldsFrame(scene, banks[0], 0);
        }
        AdvanceFrame(scene, 1);
        Assert.Equal(1, portrait.Current);
        var oldFrame = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(oldFrame, 0));
        AssertVramHoldsFrame(scene, banks[0], 1);
        AssertSoloPanel(scene, oldFrame, banks[0], 0);
        AdvanceFrame(scene, 1);
        var rgb1 = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(rgb1, 0));
        AssertVramHoldsFrame(scene, banks[0], 1);
        AssertSoloPanel(scene, rgb1, banks[0], 1);

        // :75-82: past the first chunk's frame count the walk subtracts that length and steps to the
        // second chunk, so the upload comes from banks[1] frame 0.
        while (portrait.Current < banks[0].FrameCount)
        {
            AdvanceFrame(scene, 1);
            scene.PaintPortraitPanel(SentinelFrame(), 0);
        }
        Assert.Equal(banks[0].FrameCount, portrait.Current);
        AssertVramHoldsFrame(scene, banks[1], 0);
        var lastFirstChunk = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(lastFirstChunk, 0));
        AssertSoloPanel(scene, lastFirstChunk, banks[0], banks[0].FrameCount - 1);
        AdvanceFrame(scene, 1);
        var rgb2 = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(rgb2, 0));
        AssertVramHoldsFrame(scene, banks[1], 0);
        AssertSoloPanel(scene, rgb2, banks[1], 0);

        // :68-72 spends the bank at index == count: the animation bit is cleared, 0x08 is set and the
        // step returns 0, which turns gFrameSwitch off.
        int last = -1;
        while (scene.FrameSwitch)
        {
            last = portrait.Current;
            AdvanceFrame(scene, 1);
            scene.PaintPortraitPanel(SentinelFrame(), 0);
        }
        Assert.Equal(portrait.FrameTotal - 1, last);
        // The falling edge updates the layout at this close, but its previous close's packet
        // still draws the last frame (gUpdateFrameCloseHud.c:47-50; gSubmitRenderFrame.c:362).
        Assert.Equal(0, scene.HudLayout.Mode);
        var lastFrame = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(lastFrame, 0));
        AssertSoloPanel(scene, lastFrame, banks[1], banks[1].FrameCount - 1);
        AdvanceFrame(scene, 1);
        var rgbOff = SentinelFrame();
        Assert.False(scene.PaintPortraitPanel(rgbOff, 0));
        Assert.All(rgbOff, b => Assert.Equal(Sentinel, b));
    }

    /// <summary>
    /// Two portraits in a row. The bank end of the first performs the voice release of
    /// gMarkPortraitVoiceStopped.c:33-38 - the only writer that clears the <c>0x10</c> latch of
    /// gStepSynchronizedPortrait.c:56 - so the <c>0x70</c> gate of the request queue
    /// (gServiceStreamRequestQueue.c:81) opens again, and the start of the second runs the queue flush
    /// of func_80029520 (:118, gFlushDeferredAssetReleases.c:57-59): chunk count and frame sum go to
    /// zero and <c>current</c> to <c>0xFF</c> before the new chunks land. Without the one the queue
    /// never serves the second request; without the other the first portrait's two chunks stay queued
    /// and replay.
    /// </summary>
    [MissionFact(M2C)]
    public void TwoSuccessivePortraitsBothPlay()
    {
        string mission = RetailMissions.Find(M2C)!;
        var banks = CanmPortraitBank.FindAll(File.ReadAllBytes(mission));
        Assert.True(banks.Count >= 4, "M2C carries fewer than four CANM chunks");
        var scene = CrimeWarScene();
        var portrait = scene.Portrait!;
        var ring = scene.PurchasePads!.VmState.EventRing;

        Play(RequestedStreamId, 0);
        // The queue flush of the second start drops the first portrait's queue before its own chunks
        // land, so the slots hold the second stream's pair (tTOS entry 11 -> banks[2], banks[3]) and
        // the frame index restarts.
        Play(SecondStreamId, 2);

        void Play(int streamId, int firstChunk)
        {
            // The 0x70 gate stays closed until BOTH legs end: the animation bank and the tracked
            // voice (its deadline is start + AudioByteCount / 21, gUpdateTrackedSoundVoice
            // func_80023D78). Stream 3's voice (908 ticks) outlives its 900-tick animation, so the
            // next request waits for the voice's own completion mark.
            for (int wait = 0; wait < 4000 && (ring.Flags & 0x70) != 0; wait++)
                AdvanceFrame(scene, 1);
            Assert.Equal(0, ring.Flags & 0x70);
            ring.Append((short)streamId);
            AdvanceFrame(scene, 1);   // the request: the 0x40 load bit and the id latch
            Assert.Equal(streamId, portrait.OutStreamId);
            Assert.Equal(0, portrait.ChunkCount);       // func_80029520 zeroed the queue
            Assert.Equal(0, portrait.FrameTotal);
            Assert.Equal(PortraitPlayback.NoFrame, portrait.Current);
            AdvanceFrame(scene, 1);   // the module's chunks, then the frame-close step
            Assert.Equal(2, portrait.ChunkCount);
            Assert.Equal(banks[firstChunk].FrameCount + banks[firstChunk + 1].FrameCount,
                portrait.FrameTotal);
            Assert.Equal(banks[firstChunk].Offset, portrait.QueuedChunk(0)!.Offset);
            Assert.Equal(banks[firstChunk + 1].Offset, portrait.QueuedChunk(1)!.Offset);
            Assert.Equal(0, portrait.Current);
            Assert.True(scene.FrameSwitch);
            // One tick per frame until the bank is spent (:68-70 turns the switch off).
            for (int tick = 0; tick < 4000 && scene.FrameSwitch; tick++)
                AdvanceFrame(scene, 1);
            Assert.False(scene.FrameSwitch);
            Assert.Equal(portrait.FrameTotal - 1, portrait.Current);
        }
    }

    /// <summary>
    /// The id reset of the load-deadline expiry, <c>gUpdatePortraitStream.c:49</c>: with bit
    /// <c>0x40</c> still set after the guarded stop of <c>:46</c>, only <c>gOutStreamId</c> takes
    /// <c>-1</c>. The queue bytes <c>0x10..0x13</c> keep their values, unlike
    /// <see cref="PortraitPlayback.Reset"/> (gInitModuleStream.c:130-133, which writes them too): the
    /// expiry arm of the C touches nothing but the id. The scene calls it from the frame close, see
    /// <c>RepeatedPortraitRequestTests</c>.
    /// </summary>
    [MissionFact(M2C)]
    public void ClearOutStreamId_WritesOnlyTheStreamId()
    {
        string mission = RetailMissions.Find(M2C)!;
        var banks = CanmPortraitBank.FindAll(File.ReadAllBytes(mission));
        Assert.True(banks.Count >= 2, "M2C carries fewer than two CANM chunks");
        var ring = new ScriptEventRing(() => 0u, () => 1);
        var portrait = new PortraitPlayback(ring, File.ReadAllBytes(mission));
        portrait.StartStream(RequestedStreamId);
        portrait.EnqueueChunk(banks[0]);
        portrait.EnqueueChunk(banks[1]);

        portrait.ClearOutStreamId();

        Assert.Equal(-1, portrait.OutStreamId);
        Assert.Equal(2, portrait.ChunkCount);                                  // gParseStreamedModuleChunks.c:180
        Assert.Equal(banks[0].FrameCount + banks[1].FrameCount, portrait.FrameTotal); // :185
        Assert.Equal(PortraitPlayback.NoFrame, portrait.Current);

        // The init path of gInitModuleStream.c:130-133 is the one that clears those bytes.
        portrait.Reset();
        Assert.Equal(-1, portrait.OutStreamId);
        Assert.Equal(0, portrait.ChunkCount);
        Assert.Equal(0, portrait.FrameTotal);
    }

    [MissionFact(M2C)]
    public void PortraitPanel_IsSuppressedWhileTheStreamIsPreempted()
    {
        var scene = CrimeWarScene();
        var ring = scene.PurchasePads!.VmState.EventRing;
        ring.Append(RequestedStreamId);
        AdvanceFrame(scene, 1);   // the request
        AdvanceFrame(scene, 1);   // the module's chunks, then the frame-close step
        Assert.True(scene.FrameSwitch);
        scene.PaintPortraitPanel(SentinelFrame(), 0); // drain close's queued frame at frame end
        AdvanceFrame(scene, 1); // previous close is now the displayed panel

        // gEmitHudPanelSprite.c:71-73: a nonzero gStreamPreemptFlag[0] (D_8009F9B0) returns before
        // any packet is built, whatever the frame switch says.
        scene.StreamPreemptFlag = 1;
        var rgb = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(rgb, 0));
        Assert.All(rgb, b => Assert.Equal(Sentinel, b));

        scene.StreamPreemptFlag = 0;
        var rgbOn = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(rgbOn, 0));
        Assert.NotEqual(Sentinel, rgbOn[(0xB2 * LevelScene.Width + 0xF4) * 3]);
    }

    /// <summary>
    /// The out parameter of <c>func_80029748</c>: <c>gUpdateFrameCloseHud.c:47</c> hands the global
    /// <c>D_8009F9B4</c> (<c>gPortraitStreamId</c>) to the step, which writes
    /// <c>gOutStreamId</c> through it (<c>gStepSynchronizedPortrait.c:52</c>) before the
    /// <c>0x04</c> and <c>0x08</c> gates of <c>:53-54</c>. The word is BSS and outside the reset
    /// list of <c>gInitModuleStream.c:135-147</c>, so a fresh scene reports 0, and the latch follows
    /// the id on every frame close - including the closes whose step returns 0. It is the value
    /// <c>gStepPortraitScreen.c:43</c> compares with a kind-<c>0x22</c> entity's <c>+0xA4</c>.
    /// </summary>
    [MissionFact(M2C)]
    public void PortraitStreamId_IsLatchedOnEveryFrameClose_BeforeTheStepGates()
    {
        var scene = CrimeWarScene();
        var portrait = scene.Portrait!;
        var ring = scene.PurchasePads!.VmState.EventRing;
        Assert.Equal(0, portrait.PortraitStreamId);          // BSS default, :52 has not run yet

        ring.Append(RequestedStreamId);
        // The request frame: gServiceStreamRequestQueue.c:114 latches the id and no chunk has landed,
        // so :53 returns 0 without a frame. :52 has already latched the id.
        AdvanceFrame(scene, 1);
        Assert.Equal(RequestedStreamId, portrait.OutStreamId);
        Assert.Equal(0, ring.Flags & 0x04);                  // the gate of :53 closed the step
        Assert.False(scene.FrameSwitch);
        Assert.Equal(RequestedStreamId, portrait.PortraitStreamId);

        // The chunk frame: the animation bit is set and the step runs through both gates.
        AdvanceFrame(scene, 1);
        Assert.True(scene.FrameSwitch);
        Assert.Equal(RequestedStreamId, portrait.PortraitStreamId);

        // gStepSynchronizedPortrait.c:68-71 ends the bank; :54 then returns before any frame work,
        // and :52 still follows the id. Bit 0x08 sets when the SECOND leg ends - here the tracked
        // voice, whose deadline (start + AudioByteCount / 21) outlives the 900-tick animation - via
        // gMarkPortraitVoiceStopped (gMarkPortraitVoiceStopped.c:35-37).
        for (int tick = 0; tick < 4000 && scene.FrameSwitch; tick++)
            AdvanceFrame(scene, 1);
        Assert.False(scene.FrameSwitch);
        for (int tick = 0; tick < 4000 && (ring.Flags & 0x10) != 0; tick++)
            AdvanceFrame(scene, 1);
        Assert.NotEqual(0, ring.Flags & 0x08);
        Assert.Equal(RequestedStreamId, portrait.OutStreamId);
        AdvanceFrame(scene, 1);
        Assert.Equal(RequestedStreamId, portrait.PortraitStreamId);
    }

    [MissionFact(M2C)]
    public void SplitScreenFrame_PaintsHalfThePortraitPerSubScreen()
    {
        var scene = CrimeWarScene();
        var bank = CanmPortraitBank.FindAll(File.ReadAllBytes(RetailMissions.Find(M2C)!))[0];
        scene.AttachWalker(new MechBody { X = 0x200000, Y = 0, Z = 0x200000, Form = 0 });
        scene.EnableSecondPlayer();
        var ring = scene.PurchasePads!.VmState.EventRing;
        ring.Append(RequestedStreamId);
        AdvanceFrame(scene, 1);   // the request
        AdvanceFrame(scene, 1);   // the module's chunks, then the frame-close step
        Assert.True(scene.FrameSwitch);
        scene.PaintPortraitPanel(SentinelFrame(), 0); // drain close's queued frame
        AdvanceFrame(scene, 1); // both faces use the previous close's pair in the port

        // gRunSessionFrame.c:274,307 emit both sub-screens unconditionally; gEmitHudPanelSprite.c:76-79
        // and :107-116 put 0x20 pixels at local x = 0x80 (u 0) and x = 0 (u 0x20) for a two-player
        // frame, and sub-screen 1 is drawn with the draw offset +0xA0 (gSubmitRenderFrame.c:251-289),
        // so its half lands at x = 0xA0 of the frame.
        CheckBothFaces(0);
        while (scene.Portrait!.Current == 0)
        {
            AdvanceFrame(scene, 1);
            scene.PaintPortraitPanel(SentinelFrame(), 0);
            scene.PaintPortraitPanel(SentinelFrame(), 1);
        }
        Assert.Equal(1, scene.Portrait!.Current);
        CheckBothFaces(0); // both faces use the pre-step drain at :275, so both still show frame 0
        AssertVramHoldsFrame(scene, bank, 0); // frame 1 was queued at :308 and waits for the next :275
        AdvanceFrame(scene, 1); // this frame's sub-screen-0 end drains it into VRAM before :308
        CheckBothFaces(1);
        AssertVramHoldsFrame(scene, bank, 1);

        void CheckBothFaces(int local)
        {
            // Verify against decoded retail data, not live VRAM, which paint also drains.
            var decoded = bank.DecodeFrame(local, WveVlcTable.BuildDefault());
            Assert.Equal(MdecDecodeStatus.Complete, decoded.Status);
            foreach (var (sub, x0, u0) in new[] { (0, 0x80, 0), (1, 0xA0, 0x20) })
            {
                var rgb = SentinelFrame();
                Assert.True(scene.PaintPortraitPanel(rgb, sub));
                for (int y = 0; y < LevelScene.Height; y++)
                    for (int x = 0; x < LevelScene.Width; x++)
                    {
                        int o = (y * LevelScene.Width + x) * 3;
                        bool inside = x >= x0 && x < x0 + 0x20 && y >= 0xB2 && y < 0xB2 + 0x30;
                        if (!inside)
                        {
                            Assert.Equal(Sentinel, rgb[o]);
                            continue;
                        }
                        int argb = decoded.Argb[(y - 0xB2) * 64 + u0 + x - x0];
                        Assert.Equal((Expand5((argb >> 16) & 0xFF), Expand5((argb >> 8) & 0xFF),
                            Expand5(argb & 0xFF)), (rgb[o], rgb[o + 1], rgb[o + 2]));
                    }
            }
        }
    }

    /// <summary>
    /// Split-screen drain asymmetry: gRunSessionFrame.c:274 emits sub-screen 0 and :275 ends it,
    /// :307 emits sub-screen 1 and :313 ends it after the :308 close step. Both ends call
    /// gEndSubScreenFrame (gEndSubScreenFrame.c:47-53), whose func_8001B4A8(0) drains the upload ring
    /// only while gSubScreenActive == 0 (gSubmitRenderFrame.c:331-357) and then toggles it. Entering
    /// a split frame with parity 1 (one odd solo frame before enabling the second player, since a
    /// solo frame ends once and toggles parity at gRunSoloSessionFrame.c:206) makes the sub-screen-0
    /// end skip the drain and the sub-screen-1 end drain after the step. Sub-screen 0 therefore draws
    /// the previous decoded frame while sub-screen 1 draws the frame this frame's step queued.
    /// </summary>
    [MissionFact(M2C)]
    public void SplitScreenParityOne_DrainsAtSubScreenOneEndSoTheHalvesDiffer()
    {
        var mission = File.ReadAllBytes(RetailMissions.Find(M2C)!);
        var bank = CanmPortraitBank.FindAll(mission)[0];
        var scene = CrimeWarScene();
        scene.AttachWalker(new MechBody { X = 0x200000, Y = 0, Z = 0x200000, Form = 0 });
        var ring = scene.PurchasePads!.VmState.EventRing;
        ring.Append(RequestedStreamId);

        AdvanceFrame(scene, 1);   // solo request frame: parity 0 -> 1
        AdvanceFrame(scene, 1);   // solo chunks and step 0: parity 1 -> 0
        Assert.True(scene.FrameSwitch);
        scene.PaintPortraitPanel(SentinelFrame(), 0); // solo paint drains frame 0 into VRAM
        AdvanceFrame(scene, 1);   // third solo frame: parity 0 -> 1
        Assert.Equal(0, scene.Portrait!.Current);
        AssertVramHoldsFrame(scene, bank, 0); // VRAM still frame 0, parity is now 1
        scene.EnableSecondPlayer();

        while (scene.Portrait.Current == 0)
            AdvanceFrame(scene, 1); // each split frame toggles parity twice: stays 1
        Assert.Equal(1, scene.Portrait.Current);

        // This frame's sub-screen-0 end (:275) did not drain (parity 1); its :308 step queued frame 1;
        // its sub-screen-1 end (:313) drained it before the draw of that face.
        AssertVramHoldsFrame(scene, bank, 1);
        AssertPanelFace(scene, bank, 0, sub: 0);
        AssertPanelFace(scene, bank, 1, sub: 1);
    }
}
