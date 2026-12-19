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
    /// (push 39, gAppendScriptEvent, return). gTestMapZoneTrigger.c:84-108 runs that script
    /// on contact; gServiceStreamRequestQueue.c:114-118 latches its id and load deadline, and
    /// :125-130 starts the module read at state->unk4C + table[39].unk04. The CTRL header at file
    /// offset 0 stores 0x1E6000 (gParseStreamedModuleChunks.c:103-107) and tTOS entry 39 stores
    /// 0x15C000, so the read starts at 0x342000; walking the 0x6000 blocks from there, the first two
    /// CANM chunks are at 0x3C0024 and 0x3C6000. The completion close is still the port's frame-close
    /// delivery, NOT retail's SPU/VAGB timing (the port has no SPU upload, todo 167).
    /// </summary>
    [RetailFact]
    public void ShippedZoneRequest_PinsChunkSourceAndCompletionClose()
    {
        var scene = new LevelScene(RetailMissions.Find(Mission)!);
        scene.EnableObjectives();
        if (scene.Walker is null && scene.Parts.Count > 1)
            scene.AttachWalker(MechSpawn.CreateWalker(scene.Actor, scene.Parts[0].Model, scene.Map, scene.Parts[1].Model));
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        var zone = Assert.IsType<PurchasePad>(pads.FindPad(377));
        var portrait = Assert.IsType<PortraitPlayback>(scene.Portrait);
        var ring = pads.VmState.EventRing;
        var walker = Assert.IsType<MechBody>(scene.Walker);
        Assert.Equal(PurchasePadKind.MapZone, zone.Kind);
        Assert.Equal(-1, zone.TargetId); // this zone tests the player, not a cached entity
        Assert.Equal(0x2CE, zone.Script0Offset);
        Assert.Equal(new byte[] { 0xA7, 0x0C, 0x00 }, pads.Pool.Slice(zone.Script0Offset)[..3].ToArray());
        Assert.Null(zone.LastFire);
        Assert.Equal(0, ring.Count);
        Assert.Equal(0, portrait.ChunkCount);
        Assert.Null(portrait.StartVoice);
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
        // (0x15C000) = 0x342000. The first two CANM chunks the parser meets in the blocks from there
        // (gParseStreamedModuleChunks.c:177-186) are the mission's last portrait pair.
        scene.AdvanceSoloFrame(5, 0, 0, AnalogPad.Digital);
        Assert.Equal(new short[] { 39 }, starts);
        Assert.Equal(2, portrait.ChunkCount); // gParseStreamedModuleChunks.c:177-185
        Assert.Equal(3932196, portrait.QueuedChunk(0)!.Offset); // 0x3C0024
        Assert.Equal(3956736, portrait.QueuedChunk(1)!.Offset); // 0x3C6000
        Assert.Equal(2064420, CanmPortraitBank.FindAll(File.ReadAllBytes(RetailMissions.Find(Mission)!))[0].Offset);
        Assert.Equal(0x1E6000, CanmPortraitBank.ModuleStreamBase(File.ReadAllBytes(RetailMissions.Find(Mission)!)));
        Assert.Equal(portrait.QueuedChunk(0)!.FrameCount + portrait.QueuedChunk(1)!.FrameCount, portrait.FrameTotal);
        Assert.Equal(0, ring.StreamDeadline);
        Assert.Equal(0x36, ring.Flags);
        Assert.Equal(0, portrait.AudioByteCount); // no VAGB parser/upload in this path
        Assert.Equal(0, portrait.Current);
        Assert.True(scene.FrameSwitch);
    }
}
