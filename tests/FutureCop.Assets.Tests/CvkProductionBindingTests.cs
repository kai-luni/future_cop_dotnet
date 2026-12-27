using System.Buffers.Binary;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 338, the production side of the CVK band: the shipped Cshd/Cvkh/Cvkb chunks reach
/// gRegisterCvkChunk through the <see cref="SoundMixer"/> constructor every audio host uses, and the
/// VAGM stream words (D_800A0968) are written by the mixer's own stream lifecycle and read by its
/// per-frame poll.
///
/// The numbers of the stream tests come from the unchanged retail C units linked under qemu-mipsel
/// (800244A4, 80022484, 80022710, 800228F4, 80024630, 80022A64, 800246A8, 8002A398, 8002A49C,
/// 8002A544, 8002A23C, 80022654 and their helpers), with stand-ins for the SPU, the DMA queue, the
/// voices, the asset release and the reader start. func_80022BEC was a transcription, because it
/// addresses 0x800A0000 directly. The DMA stand-in never completed a transfer.
/// </summary>
public sealed class CvkProductionBindingTests
{
    private static readonly uint Cshd = ChunkReader.TagValue("Cshd");
    private static readonly uint Cvkh = ChunkReader.TagValue("Cvkh");
    private static readonly uint Cvkb = ChunkReader.TagValue("Cvkb");

    private static readonly string[] CrimeWar =
        { "LAX1", "LAX2", "M1A1", "M2C", "M3A", "M3B", "M4A1", "OV", "UN" };

    private static int Word(byte[] data, int offset) =>
        BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, 4));

    private static List<string> MissionArchives()
    {
        string root = LevelTerrainTests.FindDisc()!;
        var files = Directory.GetFiles(Path.Combine(root, "CW"), "*.MIS")
            .Concat(Directory.GetFiles(Path.Combine(root, "PA"), "*.MIS"))
            .Where(f => Path.GetFileName(f) != "FE.MIS")
            .OrderBy(f => f, StringComparer.Ordinal).ToList();
        Assert.Equal(14, files.Count);
        return files;
    }

    /// <summary>
    /// gLoadQueuedAssets.c:203-206 through the constructor call of the desktop and Tizen audio hosts.
    /// FE.MIS carries one Cshd and one bank pair, every mission two Cshd and 17 pairs. All Cshd nodes
    /// pass the halfword gate (gRegisterCvkChunk.c:70) into D_8009F640 in file order, every pair is
    /// consumed (gRegisterPendingCvkPair.c:70-71), and with no SPU transfer ported each one takes the
    /// failed-upload arm (gRegisterSoundBank.c:59), so no slot or bank cell is filled.
    /// </summary>
    [RetailFact]
    public void ShippedBanksRunThroughTheProducerWhenTheMixerIsBuilt()
    {
        string frontEnd = Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "FE.MIS");
        foreach (string file in MissionArchives().Prepend(frontEnd))
        {
            var bank = SoundBank.FromMisFile(file);
            var mixer = new SoundMixer(bank);
            var services = mixer.CvkServices;
            int cshdCount = file == frontEnd ? 1 : 2, pairs = file == frontEnd ? 1 : 17;
            var cshd = bank.CvkChunks.Where(c => c.Tag == Cshd).ToArray();
            var headers = bank.CvkChunks.Where(c => c.Tag == Cvkh).Select(c => c.Id).ToArray();
            Assert.Equal(cshdCount, cshd.Length);
            Assert.Equal(pairs, headers.Length);
            Assert.Equal(headers, bank.CvkChunks.Where(c => c.Tag == Cvkb).Select(c => c.Id));

            Assert.Same(cshd[0], services.CshdSlots[0]);
            Assert.Same(cshdCount == 2 ? cshd[1] : null, services.CshdSlots[1]);
            Assert.Null(services.PendingCvkhNode);
            Assert.Null(services.PendingCvkbNode);
            Assert.All(services.Slots, s => Assert.Equal((-1, 0xFF, 0), (s.BankIndex, s.GroupId, s.State)));
            Assert.All(services.BankItems, Assert.Null);
        }
    }

    /// <summary>
    /// The shipped mission nodes against the eight slots, with the round-8 harness's upload stand-in
    /// (a handle, no completion). The first eight pairs register: state 1, deadline tick + 1500, the
    /// handle at bank +0x08 and every sample offset rebased by it (gRegisterSoundBank.c:60-61,
    /// gAdjustSoundBankSampleOffsets.c:37-42). The other nine find no slot and are freed, header first,
    /// without an upload (gRegisterPendingCvkPair.c:53-57). Retail never meets that overflow, because it
    /// loads only the chosen loadout's banks; that selection is not ported.
    /// </summary>
    [RetailFact]
    public void ShippedMissionPairsFillTheEightSlotsAndRebaseTheirSamples()
    {
        foreach (string file in MissionArchives())
        {
            var bank = SoundBank.FromMisFile(file);
            var headers = bank.CvkChunks.Where(c => c.Tag == Cvkh).ToArray();
            var bodies = bank.CvkChunks.Where(c => c.Tag == Cvkb).ToArray();
            var original = headers.Select(h => (byte[])h.Data!.Clone()).ToArray();
            var mixer = new SoundMixer(bank);
            var services = mixer.CvkServices;
            mixer.UpdateTrackedSoundVoice(100);
            var uploads = new List<byte[]>();
            var frees = new List<CvkChunkNode>();
            services.BankUpload = (entry, _, _, _) => { uploads.Add(entry); return 0x5000 * uploads.Count; };
            services.FreeBlock = frees.Add;
            foreach (var node in bank.CvkChunks.Where(c => c.Tag != Cshd))
                services.RegisterCvkChunk(node);

            Assert.Equal(headers.Take(8).Select(h => h.Data), uploads);
            Assert.Equal(headers.Zip(bodies).Skip(8).SelectMany(p => new[] { p.First, p.Second }), frees);
            int rebased = 0;
            for (int i = 0; i < 8; i++)
            {
                var slot = services.Slots[i];
                Assert.Equal((i, headers[i].Id, 1, 1600), (slot.BankIndex, slot.GroupId, slot.State, slot.Deadline));
                Assert.Same(headers[i], slot.HeaderNode);
                Assert.Same(bodies[i], slot.BodyNode);
                int handle = 0x5000 * (i + 1);
                byte[] expected = original[i];
                BinaryPrimitives.WriteInt32LittleEndian(expected.AsSpan(8, 4), handle);
                for (int program = 0; program < expected[4]; program++)
                {
                    int entry = Word(expected, 0x10 + program * 4);
                    if (entry == 0) continue;
                    for (int sample = 0; sample < expected[entry]; sample++, rebased++)
                    {
                        int at = entry + 0x14 + sample * 0x14;
                        BinaryPrimitives.WriteInt32LittleEndian(expected.AsSpan(at, 4), Word(expected, at) + handle);
                    }
                }
                Assert.Equal(expected, headers[i].Data);
            }
            Assert.True(rebased >= 8);
        }
    }

    /// <summary>Arms the VAGM stream at tick 100 through its production entries: the start call of the
    /// VAGB completion and two queued blocks (gParseStreamedModuleChunks.c:134-151,172).</summary>
    private static SoundMixer StartedStream(int tick = 100)
    {
        var mixer = new SoundMixer();
        mixer.UpdateTrackedSoundVoice(tick);
        Assert.True(mixer.StartVagmAudioStream(1, streamArmed: true, readStopped: true, loadBitSet: false));
        Assert.True(mixer.QueueVagmBlock());
        Assert.Equal(0, mixer.CvkServices.StreamActive);
        Assert.True(mixer.QueueVagmBlock());
        return mixer;
    }

    /// <summary>
    /// The initialize activates the stream and sets the deadline to tick + 2730: (0x2FC0 * 3 + 0x17E0)
    /// * 300 / 0x37B4 = 900, (900 + 10) * 3 (gConfigureAudioStreaming.c:104,117,
    /// gStartAudioStreamChannels.c:88,111).
    /// </summary>
    [Fact]
    public void VagmInitializeActivatesTheStreamWithTheRetailDeadline()
    {
        var mixer = StartedStream();
        var services = mixer.CvkServices;
        Assert.Equal(2730u, services.StreamTimeoutInterval);
        Assert.Equal((1, 1, 0, 2830), (services.StreamActive, services.StreamAvailable,
            services.StreamStopRequest, services.StreamDeadline));
        Assert.True(mixer.VagmStreamConfigured);
        Assert.Equal((1, 1), (mixer.VagmCommandState, mixer.VagmCallGate));

        // A second initialize takes the remaining block, stops the running stream and restarts it.
        mixer.UpdateTrackedSoundVoice(500);
        Assert.Equal(1, mixer.InitializeVagmAudioStream());
        Assert.Equal((1, 3230), (services.StreamActive, services.StreamDeadline));

        // The addition wraps like the C's 32-bit sum: 0x7FFFFFFF + 2730.
        Assert.Equal(-2147480919, StartedStream(int.MaxValue).CvkServices.StreamDeadline);
    }

    /// <summary>gInitializeVagmAudioStream.c:71-72: without a queued block the result is 0 and the
    /// channels never start; without the CVK enable nothing changes (:56).</summary>
    [Fact]
    public void VagmInitializeWithoutABlockLeavesTheStreamInactive()
    {
        var mixer = new SoundMixer();
        mixer.UpdateTrackedSoundVoice(100);
        Assert.Equal(0, mixer.InitializeVagmAudioStream());
        Assert.True(mixer.VagmStreamConfigured);
        Assert.False(mixer.VagmStreamStarted);
        Assert.Equal((0, 0, 1), (mixer.CvkServices.StreamAvailable, mixer.CvkServices.StreamDeadline,
            mixer.VagmCommandState));

        // The parser resets the stream state when the initialize fails (gParseStreamedModuleChunks.c:148).
        // With the CVK system down nothing is dequeued, so the reset is what empties the ring.
        var off = new SoundMixer { CvkSystemActive = false };
        Assert.True(off.StartVagmAudioStream(1, true, true, false));
        Assert.True(off.QueueVagmBlock());
        Assert.True(off.QueueVagmBlock());
        Assert.Equal(0, off.VagmCallGate);
        Assert.False(off.VagmStreamConfigured);
        Assert.True(off.StartVagmAudioStream(1, true, true, false));
        off.CvkSystemActive = true;
        Assert.Equal(new[] { true, true, true, true, true, false },
            Enumerable.Range(0, 6).Select(_ => off.QueueVagmBlock())); // four slots, one freed at the second prime
    }

    /// <summary>
    /// The timeout through the frame path (gUpdateSoundVoiceAssignments.c:213, gPollAudioStreamStop.c:49-51):
    /// the poll reads the counter of the same update, tick 2830 is not expired and 2831 is. The deadline
    /// is -1 before the restart callee runs, which shuts the stream down and then asks for a start with
    /// argument 1 (gRestartVagmStreamOnTimeout.c:28-31).
    /// </summary>
    [Fact]
    public void ExpiredStreamDeadlineShutsDownAndRequestsTheRestart()
    {
        var mixer = StartedStream();
        var services = mixer.CvkServices;
        var calls = new List<(string Call, int Gate, int Active, int Deadline)>();
        mixer.MarkVagmReaderStopped = () =>
            calls.Add(("stop", mixer.VagmCallGate, services.StreamActive, services.StreamDeadline));
        mixer.RequestVagmStreamStart = arg =>
            calls.Add(("start " + arg, mixer.VagmCallGate, services.StreamActive, services.StreamDeadline));

        mixer.UpdateTrackedSoundVoice(2825);
        mixer.UpdateVoiceAssignments(5, 0, 0, 0);
        Assert.Equal((2830, 2830, 1), (services.FrameTickCounter, services.StreamDeadline, services.StreamActive));
        Assert.Empty(calls);
        mixer.StepTicks(1); // the front end's entry into the same update
        Assert.Equal(new[] { ("stop", 1, 0, -1), ("start 1", 0, 0, -1) }, calls);
        Assert.False(mixer.VagmStreamConfigured);
        Assert.Equal((0, 0, 0), (services.StreamAvailable, mixer.VagmCommandState, mixer.VagmCallGate));

        // The counter keeps the raw delta where the voice timers clamp it to 0x12C.
        mixer.StepTicks(1000);
        Assert.Equal(3831, services.FrameTickCounter);
        Assert.Equal(2, calls.Count);
    }

    /// <summary>gShutdownVagmAudioStream.c:44-50 with a nonzero argument: the stream runs on until the
    /// next poll stops it, and neither the request nor the deadline is cleared by the stop.</summary>
    [Fact]
    public void DeferredShutdownStopsTheStreamAtTheNextPoll()
    {
        var mixer = StartedStream();
        var services = mixer.CvkServices;
        mixer.ShutdownVagmAudioStream(1);
        Assert.Equal((1, 1, 0, 0), (services.StreamActive, services.StreamStopRequest,
            mixer.VagmCommandState, mixer.VagmCallGate));
        mixer.UpdateVoiceAssignments(5, 0, 0, 0);
        Assert.Equal((0, 0, 1, 2830), (services.StreamActive, services.StreamAvailable,
            services.StreamStopRequest, services.StreamDeadline));
        Assert.False(mixer.VagmStreamConfigured);
    }

    /// <summary>
    /// gSoundHaltAllVoices.c:70-72: the halt marks the tracked voice first, then shuts the VAGM stream
    /// down. The state reset runs even when no stream was initialized; without the CVK enable the
    /// shutdown does nothing (gShutdownVagmAudioStream.c:43).
    /// </summary>
    [Fact]
    public void HaltingAllVoicesShutsTheVagmStreamDown()
    {
        var mixer = StartedStream();
        var services = mixer.CvkServices;
        var order = new List<string>();
        mixer.TrackedVoiceStopped = () => order.Add("tracked");
        mixer.MarkVagmReaderStopped = () => order.Add("reader");
        mixer.StopAll();
        Assert.Equal(new[] { "tracked", "reader" }, order);
        Assert.Equal((0, 0, 2830), (services.StreamActive, services.StreamStopRequest, services.StreamDeadline));
        Assert.Equal((0, 0), (mixer.VagmCommandState, mixer.VagmCallGate));

        var primed = new SoundMixer();
        Assert.True(primed.StartVagmAudioStream(1, true, true, false));
        Assert.True(primed.QueueVagmBlock());
        primed.CvkSystemActive = false;
        primed.StopAll();
        Assert.Equal(3, primed.VagmCallGate);
        primed.CvkSystemActive = true;
        primed.StopAll();
        Assert.Equal(0, primed.VagmCallGate);
    }

    /// <summary>
    /// The shipped reach: map zone 377 of CW/M2C.MIS requests stream 39, whose VAGB completion arms the
    /// VAGM gate (3) through the live scene. The scene's frames feed the counter the poll reads, and the
    /// halt that ends the level's audio clears the gate. The stream itself never becomes active, because
    /// no VAGM block follows.
    /// </summary>
    [RetailFact]
    public void LevelFramesFeedTheTickAndTheHaltClearsAShippedVagmGate()
    {
        string path = RetailMissions.Find("CW/M2C.MIS")!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var mixer = new SoundMixer(SoundBank.FromMisFile(path));
        scene.SfxMixer = mixer;
        if (scene.Walker is null && scene.Parts.Count > 1)
            scene.AttachWalker(MechSpawn.CreateWalker(scene.Actor, scene.Parts[0].Model, scene.Map, scene.Parts[1].Model));
        var zone = scene.PurchasePads!.FindPad(377)!;
        scene.Walker!.X = zone.WorldX;
        scene.Walker.Y = zone.WorldY;
        scene.Walker.Z = zone.WorldZ;
        int ticksAtPoll = 0;
        foreach (int dt in new[] { 5, 7, 10 })
        {
            scene.AdvanceSoloFrame(dt, 0, 0, AnalogPad.Digital);
            Assert.Equal(ticksAtPoll += dt, mixer.CvkServices.FrameTickCounter);
        }
        Assert.Equal((3, 0, false), (mixer.VagmCallGate, mixer.VagmCommandState, mixer.VagmStreamStarted));
        mixer.StopAll();
        Assert.Equal(0, mixer.VagmCallGate);
    }

    /// <summary>
    /// The measured negative behind the open stream half of todo 338: no stream id of the nine Crime War
    /// missions reads a VAGM block, although every one of those archives contains some. They lie behind
    /// the repositioned read of gStartVagmAudioStream.c:67-69, which is not ported (todo 167), so
    /// shipped data never reaches the VAGM initialize.
    /// </summary>
    [RetailFact]
    public void NoShippedStreamRequestReadsAVagmBlock()
    {
        foreach (string mission in CrimeWar)
        {
            byte[] image = File.ReadAllBytes(RetailMissions.Find($"CW/{mission}.MIS")!);
            int blocks = 0;
            for (int block = 0; block < image.Length; block += CanmPortraitBank.ModuleBlockSize)
                if (BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(block)) == CanmPortraitBank.VagmTag)
                    blocks++;
            Assert.True(blocks > 0, $"{mission}: no VAGM block in the archive");
            int ids = (Word(image, CanmPortraitBank.FindStreamTable(image) - 8) - 12) / 12, vagb = 0;
            Assert.True(ids > 0);
            for (int id = 0; id < ids; id++)
            {
                var chunks = CanmPortraitBank.SelectStream(image, id).Chunks;
                vagb += chunks.Count(c => c.Kind == CanmPortraitBank.ModuleStreamChunkKind.Vagb);
                Assert.DoesNotContain(chunks, c => c.Kind == CanmPortraitBank.ModuleStreamChunkKind.Vagm);
            }
            Assert.True(vagb > 0, $"{mission}: the walk met no VAGB block either");
        }
    }
}
