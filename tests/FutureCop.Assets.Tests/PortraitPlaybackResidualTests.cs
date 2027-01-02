using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class PortraitPlaybackResidualTests
{
    private const string Mission = "CW/M2C.MIS";

    /// <summary>
    /// A shipped Cact map zone actually produces this request: its RPNS script is A7 0C 00
    /// (push 39 - 0xA7 - 0x80 = 0x27 -, gAppendScriptEvent, return). gTestMapZoneTrigger.c:84-108 runs
    /// that script on contact; gServiceStreamRequestQueue.c:114-118 latches its id and load deadline,
    /// and the request tail (:125-130) starts the module read at state->unk4C + table[39].unk04.
    /// The CTRL header at file offset 0 stores 0x1E6000 (gParseStreamedModuleChunks.c:126-131) and
    /// tTOS entry 39 stores 0x15C000, so the read starts at 0x342000.
    /// </summary>
    [RetailFact]
    public void ShippedZoneRequest_PinsChunkSourceAndCompletionClose()
    {
        var scene = new LevelScene(RetailMissions.Find(Mission)!);
        scene.EnableObjectives();
        // The live host attaches its output mixer on scene entry; the portrait's VAGB upload, VAGM
        // start and tracked voice run through it (LevelScene.WirePortraitAudio).
        scene.SfxMixer = new SoundMixer();
        if (scene.Walker is null && scene.Parts.Count > 1)
            scene.AttachWalker(MechSpawn.CreateWalker(scene.Actor, scene.Parts[0].Model, scene.Map, scene.Parts[1].Model));
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        var zone = Assert.IsType<PurchasePad>(pads.FindPad(377));
        var portrait = Assert.IsType<PortraitPlayback>(scene.Portrait);
        var ring = pads.VmState.EventRing;
        var walker = Assert.IsType<MechBody>(scene.Walker);
        var mixer = scene.SfxMixer!;
        Assert.Equal(PurchasePadKind.MapZone, zone.Kind);
        Assert.Equal(-1, zone.TargetId); // this zone tests the player, not a cached entity
        Assert.Equal(0x2CE, zone.Script0Offset);
        Assert.Equal(new byte[] { 0xA7, 0x0C, 0x00 }, pads.Pool.Slice(zone.Script0Offset)[..3].ToArray());
        Assert.Null(zone.LastFire);
        Assert.Equal(0, ring.Count);
        Assert.Equal(0, portrait.ChunkCount);
        Assert.NotNull(portrait.StartVoice); // bound by the scene to the mixer's tracked voice
        Assert.Equal(0, portrait.AudioByteCount);
        var starts = new List<short>();
        scene.OnScriptEvent = starts.Add;

        // Place the real player in the real zone. The normal frame performs the box test and
        // executes the shipped script; no request, latch, queue or parser state is injected.
        walker.X = zone.WorldX;
        walker.Y = zone.WorldY;
        walker.Z = zone.WorldZ;
        scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);
        Assert.True(zone.LastFire is { Triggered: true });
        Assert.Equal(new short[] { 39 }, starts);
        Assert.Equal(39, portrait.OutStreamId);
        Assert.Equal(0x40, ring.Flags);
        Assert.Equal(3005, ring.StreamDeadline);
        Assert.Equal(0, portrait.ChunkCount);
        Assert.False(scene.FrameSwitch);

        // The read start of gServiceStreamRequestQueue.c:125-130: CTRL base 0x1E6000 + tTOS entry 39
        // (0x15C000) = 0x342000. The read callback (gCompleteModuleBufferRead, func_80028918) stops
        // the read at the SECOND 0x6000 buffer whose first word is the RVWS stream header: buffer 0
        // at 0x342000 is stream 39's own header ("1_05_11.stream") and is parsed, buffer 1 at
        // 0x348000 is stream 40's header and stops the read. Stream 39 therefore delivers only
        // [0x342000, 0x348000): its RVWS header, ONE VAGB block at 0x342024 (size 0x4618, index 1 of
        // total 1) and a FILL - no CANM chunk. The CANM pair at 0x3C0024/0x3C6000 that an earlier
        // port attribution gave to id 39 belongs to the id 55 read ([0x3C0000, 0x3D2000), stopped at
        // stream 56's header); old -> new attribution: stream 39 -> stream 55.
        var mission = File.ReadAllBytes(RetailMissions.Find(Mission)!);
        var stream39 = CanmPortraitBank.SelectStream(mission, 39);
        Assert.Equal(0x342000, stream39.ReadStart);
        Assert.Equal(0x348000, stream39.ReadEnd);
        Assert.True(stream39.StoppedAtBoundary);
        Assert.DoesNotContain(stream39.Chunks, c => c.Kind == CanmPortraitBank.ModuleStreamChunkKind.Canm);
        var vagb39 = Assert.Single(stream39.Chunks);
        Assert.Equal(CanmPortraitBank.ModuleStreamChunkKind.Vagb, vagb39.Kind);
        Assert.Equal(0x342024, vagb39.Offset);
        Assert.Equal(0x4618, vagb39.Size);
        Assert.Equal(1, vagb39.Index);
        Assert.Equal(1, vagb39.Total);
        var stream55 = CanmPortraitBank.SelectStream(mission, 55);
        Assert.Equal(0x3C0000, stream55.ReadStart);
        Assert.Equal(0x3D2000, stream55.ReadEnd);
        Assert.Equal(new[] { 3932196, 3956736 }, stream55.Chunks
            .Where(c => c.Kind == CanmPortraitBank.ModuleStreamChunkKind.Canm)
            .Select(c => c.Offset).ToArray()); // 0x3C0024, 0x3C6000
        Assert.Equal(0x1E6000, CanmPortraitBank.ModuleStreamBase(mission));

        // Frame 2 delivers the whole read range at the close (the port loads the image whole). The
        // VAGB arm of gParseStreamedModuleChunks.c:158-176 runs through the mixer's upload
        // (gUploadCvkSpuDataAndWait, func_80023CA4): flag bit 0x01 sets, the upload succeeds, index 1
        // resets the byte count and the block adds ((0x4618 + 0x27) >> 6) << 6 = 0x4600 - the same
        // rounding the upload applies to size - 0x18 (gUploadCvkSpuDataAndWait.c:44). Index == total
        // completes the load (:163-173): the deadline clears, flags become (0x41 | 4) & 0xBF = 0x05,
        // and with the game running the VAGM start arms (call gate 0 -> 3) and repositions the read
        // to CTRL base + CTRL+0x10 + next * 0x6000 = 0x1E6000 + 0x1F8000 = 0x3DE000.
        scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);
        Assert.Equal(new short[] { 39 }, starts);
        Assert.Equal(0, portrait.ChunkCount); // no CANM in stream 39's read range
        Assert.Equal(0x4600, portrait.AudioByteCount); // 17920 bytes of SPU upload
        Assert.Equal(((0x4618 + 0x27) >> 6) << 6, portrait.AudioByteCount); // :161 formula
        Assert.Equal(0, ring.StreamDeadline);
        Assert.Equal(0x3DE000, portrait.ReadPosition);
        Assert.Equal(-1, portrait.ActiveStreamId); // gStartVagmAudioStream.c:67
        Assert.True(portrait.Playing);
        Assert.Equal(3, mixer.VagmCallGate);
        // The frame-close step (gStepSynchronizedPortrait.c:52-62) latches the id, passes the 0x04
        // gate, latches 0x30 and starts the companion voice (:57-58) through the real mixer:
        // gAcquireTrackedSoundVoice stores the delay 0x4600 / 21 = 853 (gAcquireTrackedSoundVoice.c:78-80) and
        // gStartTrackedSoundVoice sets the deadline tick + delay (gStartTrackedSoundVoice.c:75). With no CANM
        // the animation bit is clear, so :60 clears 0x20 and :62 returns 0 - this radio message is
        // audio-only in retail and no panel plays.
        Assert.Equal(0x15, ring.Flags); // 0x01 (VAGB) | 0x04 (stream) | 0x10 (voice latch)
        Assert.False(scene.FrameSwitch);
        Assert.True(mixer.TrackedVoicePlaying);
        // gAcquireTrackedSoundVoice.c:69-75 stores the id only when gIsTrackedSoundId (func_80045028)
        // matches D_800A1800; that word never leaves -1 in the port, so the handle id is -1 and the
        // flag18 mix arm is unreachable (recorded in todo 167).
        Assert.Equal(-1, mixer.TrackedVoiceId);
        Assert.False(mixer.TrackedVoiceFlag18);
        Assert.Equal(853, mixer.TrackedVoiceDelay);
        Assert.Equal(10 + 853, mixer.TrackedVoiceDeadline); // tick 10 after two 5-tick frames
        Assert.True(mixer.HalfVolumeLimit); // func_80045050 set D_8009F738 (voice volume 0x40 != 0)

        // Walk the player out of the zone so the box test cannot re-fire while the voice runs out.
        walker.X = unchecked(zone.WorldX + 0x400000);

        // The voice ends on its own deadline: gUpdateTrackedSoundVoice (func_80023D78) stops it once
        // the tick passes start + delay, and gStopTrackedSoundVoice's tail runs
        // gMarkPortraitVoiceStopped (gMarkPortraitVoiceStopped.c:35-37), clearing the 0x10 latch and
        // setting 0x08 because 0x20 is clear - 0x15 -> 0x0D - which reopens the 0x70 gate of
        // gServiceStreamRequestQueue.c:81. The port no longer releases the latch itself at bank end.
        for (int i = 0; i < 400 && mixer.TrackedVoicePlaying; i++)
            scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);
        Assert.False(mixer.TrackedVoicePlaying);
        Assert.Equal(0x0D, ring.Flags); // 0x01 | 0x04 | 0x08
        Assert.Equal(0, ring.Flags & 0x70); // the request queue gate is open again
        Assert.Equal(new short[] { 39 }, starts); // the zone did not re-fire
    }

    /// <summary>
    /// The multi-block <c>VAGB</c> accounting of gParseStreamedModuleChunks.c:161-163 on a shipped
    /// stream: CW/M2C.MIS tTOS entry 4 reads [0x20A000, 0x216000) (stopped at stream 5's RVWS header)
    /// and carries two VAGB blocks - (size 0x5FD8, index 1 of 2) at 0x20A024 and (size 0x698, index
    /// 2 of 2) at 0x210000. Index 1 resets the count, each successful upload adds its rounded count,
    /// and only the last block (index == total) completes the load, so AudioByteCount is
    /// ((0x5FD8 + 0x27) >> 6) << 6 + ((0x698 + 0x27) >> 6) << 6 = 0x5FC0 + 0x680 = 0x6640 and the
    /// voice delay derives from it (0x6640 / 21 = 1246, gAcquireTrackedSoundVoice.c:78).
    /// </summary>
    [RetailFact]
    public void MultiBlockVagbStream_AccumulatesRoundedCountsAndCompletesOnTheLastBlock()
    {
        var mission = File.ReadAllBytes(RetailMissions.Find(Mission)!);
        var stream4 = CanmPortraitBank.SelectStream(mission, 4);
        var blocks = stream4.Chunks.Where(c => c.Kind == CanmPortraitBank.ModuleStreamChunkKind.Vagb).ToArray();
        Assert.Equal(2, blocks.Length);
        Assert.Equal(0x20A024, blocks[0].Offset);
        Assert.Equal(0x5FD8, blocks[0].Size);
        Assert.Equal(1, blocks[0].Index);
        Assert.Equal(2, blocks[0].Total);
        Assert.Equal(0x210000, blocks[1].Offset);
        Assert.Equal(0x698, blocks[1].Size);
        Assert.Equal(2, blocks[1].Index);
        Assert.Equal(2, blocks[1].Total);
        int expected = blocks.Sum(b => (b.Size + 0x27) >> 6 << 6);
        Assert.Equal(0x6640, expected);

        var scene = new LevelScene(RetailMissions.Find(Mission)!);
        scene.EnableObjectives();
        scene.SfxMixer = new SoundMixer();
        var portrait = scene.Portrait!;
        var ring = scene.PurchasePads!.VmState.EventRing;
        ring.Append(4);
        scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital); // the request
        Assert.Equal(4, portrait.OutStreamId);
        Assert.Equal(0x40, ring.Flags);
        scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital); // the delivery
        Assert.Equal(expected, portrait.AudioByteCount);
        Assert.Equal(0, ring.StreamDeadline); // the last block completed the load
        Assert.Equal(0x15, ring.Flags);
        Assert.Equal(expected / 21, scene.SfxMixer!.TrackedVoiceDelay);
        Assert.True(scene.SfxMixer.TrackedVoicePlaying);
        Assert.Equal(0, portrait.ChunkCount); // stream 4 carries no CANM either
    }
}
