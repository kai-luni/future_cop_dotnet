using System.Buffers.Binary;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 167 residual: the post-completion repositioned read of <c>gStartVagmAudioStream</c>
/// (<c>gStartVagmAudioStream.c:67-69</c>). The start is ported whole in
/// <see cref="SoundMixer.StartVagmAudioStream"/> - guard <c>:58-59</c>, call gate <c>:60-64</c> and the
/// reader-word writes <c>unk0C = -1</c> (<c>:67</c>), <c>unk20 = 0</c> (<c>:68</c>) and
/// <c>unk08 = unk4C + unk48 + gVagmNextChunkIndex * 0x6000</c> (<c>:69</c>) - and
/// <see cref="PortraitPlayback"/> applies the recorded writes to its live <c>D_800A0B70</c> words when the
/// <c>VAGB</c> completion of <c>gParseStreamedModuleChunks.c:163-173</c> runs the production start call.
/// Both tests drive only production entries (<see cref="PortraitPlayback.StartStream"/>,
/// <see cref="PortraitPlayback.ServiceChunks"/>) over a synthetic mission image; no disc data is read.
/// </summary>
public sealed class VagmRepositionedReadTests
{
    /// <summary>The synthetic mission's <c>CTRL</c> <c>+0x14</c> word, <c>state-&gt;unk4C</c>.</summary>
    private const int ModuleBase = 0x1000;

    /// <summary>The synthetic mission's <c>CTRL</c> <c>+0x10</c> word, <c>state-&gt;unk48</c>.</summary>
    private const int VagmBase = 0x2000;

    /// <summary>The requested stream id; its <c>tTOS</c> entry offset is 0, so the read starts at
    /// <see cref="ModuleBase"/>.</summary>
    private const int StreamId = 1;

    /// <summary>The synthetic <c>VAGB</c> chunk size; the upload rounds <c>size - 0x18</c> = 0xE8 up to
    /// 0x100 (<c>gUploadCvkSpuDataAndWait.c:44</c>).</summary>
    private const int VagbSize = 0x100;

    /// <summary>
    /// A synthetic mission image: the <c>CTRL</c> header at file offset 0 (armed word <c>+0x0C</c> = 1,
    /// <c>unk48</c> <c>+0x10</c> = <see cref="VagmBase"/>, <c>unk4C</c> <c>+0x14</c> =
    /// <see cref="ModuleBase"/>), a <c>tTOS</c> record whose entry <see cref="StreamId"/> points at
    /// <see cref="ModuleBase"/>, and one delivered 0x6000-byte buffer there holding an <c>RVWS</c> stream
    /// header (size 0x24) and one <c>VAGB</c> chunk (index 1 of total 1) followed by a <c>FILL</c>.
    /// With <paramref name="stopAtBoundary"/> the next buffer starts with a second <c>RVWS</c> header, so
    /// the read callback's stop (<c>gCompleteModuleBufferRead.c:94-100</c>) ends the read at the stream
    /// boundary; without it the walk runs to the end of the image and the read never stops.
    /// </summary>
    private static byte[] BuildMission(bool stopAtBoundary)
    {
        var mission = new byte[0x8000];
        BinaryPrimitives.WriteUInt32LittleEndian(mission.AsSpan(0x00), CanmPortraitBank.CtrlTag);
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(0x04), 0x18);
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(0x0C), 1);            // unk44: stream armed
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(0x10), VagmBase);      // unk48
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(0x14), ModuleBase);   // unk4C
        BinaryPrimitives.WriteUInt32LittleEndian(mission.AsSpan(0x100), CanmPortraitBank.StreamTableTag);
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(0x104), 0x24);         // 12 + 2 entries * 12
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(0x108), 1);            // table id (nonzero)
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(0x11C), 0);           // entry 1 offset: read at ModuleBase
        int block = ModuleBase;
        BinaryPrimitives.WriteUInt32LittleEndian(mission.AsSpan(block), CanmPortraitBank.RvwsHeaderTag);
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(block + 0x04), 0x24); // RVWS header size
        int vagb = block + 0x24;
        BinaryPrimitives.WriteUInt32LittleEndian(mission.AsSpan(vagb), CanmPortraitBank.VagbTag);
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(vagb + 0x04), VagbSize);
        BinaryPrimitives.WriteUInt16LittleEndian(mission.AsSpan(vagb + 0x14), 1);     // total
        BinaryPrimitives.WriteUInt16LittleEndian(mission.AsSpan(vagb + 0x16), 1);     // index
        BinaryPrimitives.WriteUInt32LittleEndian(mission.AsSpan(vagb + VagbSize), CanmPortraitBank.FillTag);
        BinaryPrimitives.WriteInt32LittleEndian(mission.AsSpan(vagb + VagbSize + 0x04), 0x14);
        if (stopAtBoundary)
            BinaryPrimitives.WriteUInt32LittleEndian(mission.AsSpan(block + 0x6000), CanmPortraitBank.RvwsHeaderTag);
        return mission;
    }

    /// <summary>Runs the production request and parser delivery over the synthetic mission.</summary>
    private static (PortraitPlayback Portrait, SoundMixer Mixer, ScriptEventRing Ring) Deliver(byte[] mission,
        int completedReads = int.MaxValue)
    {
        var ring = new ScriptEventRing(() => 0u, () => 0x40);
        var portrait = new PortraitPlayback(ring, mission);
        var mixer = new SoundMixer();
        portrait.Mixer = mixer;
        // A read past the limit stays in flight: its completion callback has not run yet.
        var host = portrait.ModuleRead.ReadFileSlot!;
        portrait.ModuleRead.ReadFileSlot = (slot, node, size, completion) =>
        {
            if (completedReads-- > 0) host(slot, node, size, completion);
        };
        ring.Flags = 0x40;                          // gServiceStreamRequestQueue.c:115, seeded like the C harnesses seed D_8009F6B8
        portrait.StartStream(StreamId);             // the request latch and read tail (:114-130)
        Assert.False(portrait.ServiceChunks());     // the parser delivery; no CANM chunk queues
        return (portrait, mixer, ring);
    }

    /// <summary>
    /// The <c>VAGB</c> completion (<c>gParseStreamedModuleChunks.c:163-173</c>) runs the production start
    /// call while the read has stopped at the stream boundary, so the start arms and performs the
    /// repositioned read of <c>gStartVagmAudioStream.c:67-69</c>: the mixer records
    /// <c>unk0C = -1</c> (<c>:67</c>, disabling the read callback's <c>RVWS</c> stop),
    /// <c>unk20 = 0</c> (<c>:68</c>) and <c>unk08 = unk4C + unk48 + gVagmNextChunkIndex * 0x6000</c>
    /// (<c>:69</c>), and the portrait applies those writes to its live reader words.
    /// </summary>
    [Fact]
    public void VagmStartAfterVagbCompletion_RepositionsTheReadWithTheOriginalWords()
    {
        var (portrait, mixer, ring) = Deliver(BuildMission(stopAtBoundary: true));
        Assert.Equal(0x100, portrait.AudioByteCount);          // :161-162 ((0x100 - 0x18 + 0x27) >> 6) << 6
        Assert.Equal(0, ring.StreamDeadline);                  // :164
        Assert.Equal(0x05, ring.Flags);                        // :165 (0x41 | 4) & 0xBF
        Assert.True(portrait.Playing);                         // :171
        Assert.Equal(3, mixer.VagmCallGate);                   // :60-62, from 0
        Assert.Equal(0, mixer.VagmPrimeBlockCount);            // :62
        Assert.Equal(-1, mixer.VagmStartActiveStreamId);       // :67 p->unk0C = -1
        Assert.False(mixer.VagmStartReadStopped);              // :68 p->unk20 = 0
        Assert.Equal(0, mixer.VagmNextChunkIndex);             // gDequeueVagmChunk (func_8002A398) is not ported
        Assert.Equal(ModuleBase + VagmBase + mixer.VagmNextChunkIndex * 0x6000, mixer.VagmStartReadPosition); // :69
        Assert.Equal(0x3000, mixer.VagmStartReadPosition);     // 0x1000 + 0x2000 + 0 * 0x6000
        // The production start call applied the mixer's recorded writes to the live D_800A0B70 words.
        Assert.Equal(-1, portrait.ActiveStreamId);             // :67 unk0C
        Assert.False(portrait.ReadStopped);                    // :68 unk20
        Assert.Equal(mixer.VagmStartReadPosition, portrait.ReadPosition); // :69 unk08
    }

    /// <summary>
    /// The <c>unk20 != 0</c> guard of <c>gStartVagmAudioStream.c:58-59</c> through the production path:
    /// while the stream's second read is still in flight the stop byte is clear, so the <c>VAGB</c>
    /// completion of the first buffer runs (<c>:163-171</c>) but the start does not arm - no call-gate
    /// move and no reader-word writes.
    /// </summary>
    [Fact]
    public void VagmStartWithAnUnstoppedRead_DoesNotArmAndLeavesTheReaderWordsAlone()
    {
        var (portrait, mixer, ring) = Deliver(BuildMission(stopAtBoundary: true), completedReads: 1);
        Assert.Equal(0x100, portrait.AudioByteCount);          // the VAGB arm still completed
        Assert.Equal(0, ring.StreamDeadline);                  // :164
        Assert.Equal(0x05, ring.Flags);                        // :165
        Assert.True(portrait.Playing);                         // :171, set ahead of the start call
        Assert.Equal(0, mixer.VagmCallGate);                   // :58-59 guard: unk20 == 0, no arm
        Assert.Equal(0, mixer.VagmStartActiveStreamId);        // no :67 write
        Assert.Equal(0, mixer.VagmStartReadPosition);          // no :69 write
        Assert.Equal(StreamId, portrait.ActiveStreamId);       // the request tail's unk0C, not -1
        Assert.False(portrait.ReadStopped);
        Assert.Equal(ModuleBase + 0x6000, portrait.ReadPosition); // one completed buffer, not repositioned
        Assert.True(portrait.ModuleRead.Busy);
    }

    /// <summary>
    /// A read that reaches the end of the file stops there: gCompleteModuleBufferRead.c:82-85 sets the
    /// stop byte at the terminal position <c>gFileSlotTable[i].unk08</c>, with no second <c>RVWS</c>
    /// header needed, and the start arms.
    /// </summary>
    [Fact]
    public void VagmStartAfterATerminalStop_Arms()
    {
        var (portrait, mixer, _) = Deliver(BuildMission(stopAtBoundary: false));
        Assert.Equal(3, mixer.VagmCallGate);
        Assert.Equal(-1, portrait.ActiveStreamId);
        Assert.Equal(ModuleBase + VagmBase, portrait.ReadPosition);
        Assert.False(portrait.ReadStopped);                    // :68 cleared it again
    }
}
