using System.Buffers.Binary;
using System.Text;
using FutureCop.Assets;
using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Port of the five looping-track cases of leaf_spu_r3's test_800471C4
/// (tests/host/leaf_spu_r3_harness.c:433), which asserts them against the unchanged retail unit
/// under qemu-mipsel (LEAF func_800471C4 checks=32 failures=0, suite total 94 checks PASS).
/// gSetEntityLoopingSound (0x800471C4) is ported as <see cref="MechWorld.SetLoopingSound"/>; the
/// fixture's SPU stop/play callbacks (func_800243F8 / func_80046E88) collapse into the single
/// track-change notification <see cref="MechWorld.LoopingSound"/>, so the raw playing byte, handle
/// reuse, call arguments and the stop-before-play order are not observable at this seam and are
/// deliberately not simulated. PS1 stream indices 2 and 5 map to managed stream 1 because
/// <see cref="MechWorld"/> has only two slots; PS1 stream 0 maps to managed stream 0. Map
/// geometry plays no part in any assertion, so a minimal synthetic Cptc/GRDB map stands in for
/// the mission file and no case can skip.
/// </summary>
public class MechLoopingSoundParityTests
{
    // Track value seeded into the slot a case does not touch, to prove stream isolation.
    private const int OtherSlotSentinel = 0x2A;

    /// <summary>
    /// Hand-written recorder standing in for the fixture's SPU stop/play callbacks: every
    /// <see cref="MechWorld.LoopingSound"/> notification, plus the
    /// <see cref="MechWorld.LoopingTracks"/>[stream] value read from inside the callback, which
    /// proves MechWorld.SetLoopingSound (gSetEntityLoopingSound, 0x800471C4) stores the new track
    /// before the notification fires.
    /// </summary>
    private sealed class Recorder
    {
        public readonly List<(int Stream, int Track)> Calls = new();
        public readonly List<int> TrackAtNotification = new();

        public void Attach(MechWorld world) => world.LoopingSound = (stream, track) =>
        {
            Calls.Add((stream, track));
            TrackAtNotification.Add(world.LoopingTracks[stream]);
        };
    }

    /// <summary>Minimal mission: MIS header plus one streamed Cptc chunk with a 2x2 GRDB grid.</summary>
    private static MechWorld NewWorld()
    {
        var cptc = new byte[0x30];
        Write32(cptc, 0x00, Tag("GRDB"));
        Write32(cptc, 0x04, cptc.Length);
        Write32(cptc, 0x0C, 0);
        Write32(cptc, 0x10, 2);  // w (MapHeader word +0x04)
        Write32(cptc, 0x14, 2);  // h (MapHeader word +0x08)
        Write32(cptc, 0x24, 1);  // border (MapHeader word +0x18)

        using var archive = new MemoryStream();
        using (var writer = new BinaryWriter(archive, Encoding.UTF8, true))
        {
            writer.Write(Encoding.ASCII.GetBytes("MIS "));
            writer.Write(new byte[20]);
            Streamed(writer, "Cptc", 0, cptc);
        }
        return new MechWorld(LevelMap.FromBytes(archive.ToArray()));
    }

    /// <summary>SHOC header block + one SDAT packet, the framing func_80024EC8 streams.</summary>
    private static void Streamed(BinaryWriter writer, string tag, int id, byte[] payload)
    {
        writer.Write(Tag("SHOC"));
        writer.Write(64);
        writer.Write(0);
        writer.Write(0);
        writer.Write(Tag("SHDR"));
        writer.Write(0);
        writer.Write(Tag(tag));
        writer.Write(id);
        writer.Write(payload.Length);
        writer.Write(new byte[64 - 36]);
        writer.Write(Tag("SHOC"));
        writer.Write(payload.Length + 20);
        writer.Write(0);
        writer.Write(0);
        writer.Write(Tag("SDAT"));
        writer.Write(payload);
    }

    private static int Tag(string name) => unchecked((int)ChunkReader.TagValue(name));
    private static void Write32(byte[] data, int offset, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset), value);

    // leaf_spu_r3_harness.c test_800471C4 case 1: PS1 stream 2 (managed stream 1) holds track 7
    // and is playing; requesting 7 again makes no call and changes nothing.
    [Fact]
    public void EqualTrackIsANoOp()
    {
        var world = NewWorld();
        var recorder = new Recorder();
        recorder.Attach(world);
        world.LoopingTracks[1] = 7;                  // gStreamTable[2].track = 7
        world.LoopingTracks[0] = OtherSlotSentinel;
        world.SetLoopingSound(1, 7);                 // gSetEntityLoopingSound (0x800471C4)
        Assert.Empty(recorder.Calls);                // MechWorld.LoopingSound: equal track, no notification
        Assert.Empty(recorder.TrackAtNotification);
        Assert.Equal(7, world.LoopingTracks[1]);     // MechWorld.LoopingTracks[1] unchanged by SetLoopingSound
        Assert.Equal(OtherSlotSentinel, world.LoopingTracks[0]); // stream 0 isolated from the stream-1 call
    }

    // test_800471C4 case 2: PS1 stream 2 (managed stream 1) holds track 7; requesting 9 replaces
    // the loop: one notification carrying track 9, stored before the callback runs.
    [Fact]
    public void ChangedTrackIsStoredThenNotifiedOnce()
    {
        var world = NewWorld();
        var recorder = new Recorder();
        recorder.Attach(world);
        world.LoopingTracks[1] = 7;                  // gStreamTable[2].track = 7
        world.LoopingTracks[0] = OtherSlotSentinel;
        world.SetLoopingSound(1, 9);                 // gSetEntityLoopingSound (0x800471C4)
        Assert.Equal(new[] { (1, 9) }, recorder.Calls); // MechWorld.LoopingSound: exactly one replacement request
        // MechWorld.SetLoopingSound (gSetEntityLoopingSound, 0x800471C4) writes LoopingTracks[stream]
        // before invoking LoopingSound, so the recorder already sees the new track 9.
        Assert.Equal(new[] { 9 }, recorder.TrackAtNotification);
        Assert.Equal(9, world.LoopingTracks[1]);     // MechWorld.LoopingTracks[1] = 9 after the change
        Assert.Equal(OtherSlotSentinel, world.LoopingTracks[0]); // stream 0 isolated from the stream-1 call
    }

    // test_800471C4 case 3: PS1 stream 0 (managed stream 0) holds track 3 on an idle stream;
    // requesting 4 starts the loop: one notification carrying track 4, stored first.
    [Fact]
    public void IdleStreamChangeIsStoredThenNotifiedOnce()
    {
        var world = NewWorld();
        var recorder = new Recorder();
        recorder.Attach(world);
        world.LoopingTracks[0] = 3;                  // gStreamTable[0].track = 3
        world.LoopingTracks[1] = OtherSlotSentinel;
        world.SetLoopingSound(0, 4);                 // gSetEntityLoopingSound (0x800471C4)
        Assert.Equal(new[] { (0, 4) }, recorder.Calls); // MechWorld.LoopingSound: exactly one start request
        // Stored-before-notification: the recorder reads LoopingTracks[0] == 4 inside the callback
        // (MechWorld.SetLoopingSound, gSetEntityLoopingSound, 0x800471C4).
        Assert.Equal(new[] { 4 }, recorder.TrackAtNotification);
        Assert.Equal(4, world.LoopingTracks[0]);     // MechWorld.LoopingTracks[0] = 4 after the change
        Assert.Equal(OtherSlotSentinel, world.LoopingTracks[1]); // stream 1 isolated from the stream-0 call
    }

    // test_800471C4 case 4: PS1 stream 5 (managed stream 1) holds track 8; requesting 0xFF stops
    // the loop: one 0xFF change notification (stored track differs), and 0xFF is recorded.
    [Fact]
    public void StopTrackOnPlayingStreamNotifiesOnceWithFF()
    {
        var world = NewWorld();
        var recorder = new Recorder();
        recorder.Attach(world);
        world.LoopingTracks[1] = 8;                  // gStreamTable[5].track = 8
        world.LoopingTracks[0] = OtherSlotSentinel;
        world.SetLoopingSound(1, 0xFF);              // gSetEntityLoopingSound (0x800471C4)
        Assert.Equal(new[] { (1, 0xFF) }, recorder.Calls); // MechWorld.LoopingSound: exactly one 0xFF change notification
        // Stored-before-notification: the recorder reads LoopingTracks[1] == 0xFF inside the callback
        // (MechWorld.SetLoopingSound, gSetEntityLoopingSound, 0x800471C4).
        Assert.Equal(new[] { 0xFF }, recorder.TrackAtNotification);
        Assert.Equal(0xFF, world.LoopingTracks[1]);  // MechWorld.LoopingTracks[1] = 0xFF recorded
        Assert.Equal(OtherSlotSentinel, world.LoopingTracks[0]); // stream 0 isolated from the stream-1 call
    }

    // test_800471C4 case 5: PS1 stream 5 (managed stream 1) holds track 1; requesting 0xFF still
    // records and notifies once (the stored track differs), and repeating 0xFF is a no-op.
    [Fact]
    public void StopTrackOnIdleStreamRecordsAndNotifiesOnceThenRepeatsAreSilent()
    {
        var world = NewWorld();
        var recorder = new Recorder();
        recorder.Attach(world);
        world.LoopingTracks[1] = 1;                  // gStreamTable[5].track = 1
        world.LoopingTracks[0] = OtherSlotSentinel;
        world.SetLoopingSound(1, 0xFF);              // gSetEntityLoopingSound (0x800471C4)
        // The changed 0xFF on the seeded idle stream is a managed notification (the port has one
        // callback, not separate stop/play), not evidence of an SPU stop or start.
        Assert.Equal(new[] { (1, 0xFF) }, recorder.Calls); // MechWorld.LoopingSound: exactly one 0xFF change notification
        // Stored-before-notification: the recorder reads LoopingTracks[1] == 0xFF inside the callback
        // (MechWorld.SetLoopingSound, gSetEntityLoopingSound, 0x800471C4).
        Assert.Equal(new[] { 0xFF }, recorder.TrackAtNotification);
        Assert.Equal(0xFF, world.LoopingTracks[1]);  // MechWorld.LoopingTracks[1] = 0xFF recorded
        world.SetLoopingSound(1, 0xFF);              // repeat: equal track
        Assert.Equal(new[] { (1, 0xFF) }, recorder.Calls); // MechWorld.LoopingSound: no notification on repetition
        Assert.Equal(0xFF, world.LoopingTracks[1]);  // MechWorld.LoopingTracks[1] still 0xFF
        Assert.Equal(OtherSlotSentinel, world.LoopingTracks[0]); // stream 0 isolated throughout
    }
}
