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
    /// (<c>D_8009F6BC</c>), never a chunk selector in the port - see
    /// <see cref="PortraitPlayback.StartStream"/>.
    /// </summary>
    private const short PortraitStreamId = 0x2A;

    private static LevelScene CrimeWarScene()
    {
        var scene = new LevelScene(RetailMissions.Find(M2C)!);
        scene.EnableObjectives();
        return scene;
    }

    /// <summary>One frame of retail time through the solo frame path (<c>gRunSoloSessionFrame</c>).</summary>
    private static void AdvanceFrame(LevelScene scene, int ticks) =>
        scene.AdvanceSoloFrame(ticks, 0, 0, AnalogPad.Digital);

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
        ring.Append(PortraitStreamId);

        // Frame 1 services the request: gServiceStreamRequestQueue.c:121-124 latches the stream id and
        // the 0x40 load bit. The module's blocks land on the frames that follow, so nothing plays yet.
        AdvanceFrame(scene, 1);
        Assert.Equal(PortraitStreamId, portrait.OutStreamId);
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

        // The frame the panel shows: func_8001B4A8 drains the ring into VRAM, then the sprite of
        // gEmitHudPanelSprite.c:113-121 copies it to (0xF4, 0xB2) because the switch is on.
        var rgb = SentinelFrame();
        Assert.True(scene.PaintPortraitPanel(rgb, 0));
        AssertVramHoldsFrame(scene, banks[0], 0);
        AssertSoloPanel(scene, rgb, banks[0], 0);
        // func_800487CC:45-48 forced mode 2 on the frame switch's rising edge, which is the mode
        // func_800486FC:49-51 requires before it emits the solo panel.
        Assert.Equal(2, scene.HudLayout.Mode);

        // :66-67 again: the index only moves once thirty ticks have passed, so ticks 2..30 repeat
        // frame 0 and tick 31 is the first frame of index 1.
        for (int tick = 3; tick <= 31; tick++)
        {
            AdvanceFrame(scene, 1);
            Assert.Equal(0, portrait.Current);
            AssertVramHoldsFrame(scene, banks[0], 0);
        }
        AdvanceFrame(scene, 1);
        Assert.Equal(1, portrait.Current);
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
        // The same frame close that turned the switch off ran func_800487CC(:44-53): the cleared
        // overlay timer with mode 2 makes the advance probe (:38-42) hold, so the mode cycles to 0
        // and func_800486FC's gate (:49-51) drops the panel in the frame the bank ended.
        Assert.Equal(0, scene.HudLayout.Mode);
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

        Play(PortraitStreamId, 0);
        // The queue flush of the second start drops the first portrait's queue before its own chunks
        // land, so the slots hold the next two chunks in file order and the frame index restarts.
        Play(PortraitStreamId + 1, 2);

        void Play(int streamId, int firstChunk)
        {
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
        var portrait = new PortraitPlayback(ring, banks);
        portrait.StartStream(PortraitStreamId);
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
        ring.Append(PortraitStreamId);
        AdvanceFrame(scene, 1);   // the request
        AdvanceFrame(scene, 1);   // the module's chunks, then the frame-close step
        Assert.True(scene.FrameSwitch);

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

    [MissionFact(M2C)]
    public void SplitScreenFrame_PaintsHalfThePortraitPerSubScreen()
    {
        var scene = CrimeWarScene();
        scene.AttachWalker(new MechBody { X = 0x200000, Y = 0, Z = 0x200000, Form = 0 });
        scene.EnableSecondPlayer();
        var ring = scene.PurchasePads!.VmState.EventRing;
        ring.Append(PortraitStreamId);
        AdvanceFrame(scene, 1);   // the request
        AdvanceFrame(scene, 1);   // the module's chunks, then the frame-close step
        Assert.True(scene.FrameSwitch);

        // gRunSessionFrame.c:274,307 emit both sub-screens unconditionally; gEmitHudPanelSprite.c:76-79
        // and :107-116 put 0x20 pixels at local x = 0x80 (u 0) and x = 0 (u 0x20) for a two-player
        // frame, and sub-screen 1 is drawn with the draw offset +0xA0 (gSubmitRenderFrame.c:251-289),
        // so its half lands at x = 0xA0 of the frame.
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
                    var (r, g, b, _) = scene.Vram.SampleRgb(InGameHud.PanelTpage, 0, u0 + x - x0, 0xCC + y - 0xB2);
                    Assert.Equal((r, g, b), (rgb[o], rgb[o + 1], rgb[o + 2]));
                }
        }
    }
}
