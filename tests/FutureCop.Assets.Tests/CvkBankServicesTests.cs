using System.Buffers.Binary;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Transfers the round-8 QEMU cases for the CVK bank band to the managed production path:
/// leaf_queue_r8_harness.c:426 (func_80021CB0 gRegisterSoundBank), :490 (func_800236FC
/// gRegisterPendingCvkPair), :552 (func_8002385C gPollCvkBankSlots) and :596 (func_80022654
/// gPollAudioStreamStop). Every expectation is worked from the C unit bodies and the harness
/// fixtures, not from the port's output; the hardware callees are the same recording stand-ins
/// the harness binds (one ordered call log per callee). The band under test is the one the
/// <see cref="SoundMixer"/> constructor builds; CvkProductionBindingTests covers its shipped producer.
/// </summary>
public class CvkBankServicesTests
{
    private static readonly uint CvkhTag = ChunkReader.TagValue("Cvkh");
    private static readonly uint CvkbTag = ChunkReader.TagValue("Cvkb");
    private static readonly uint CshdTag = ChunkReader.TagValue("Cshd");

    private static int Word(byte[] buffer, int offset) =>
        BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(offset, 4));

    private static void SetWord(byte[] buffer, int offset, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset, 4), value);

    /// <summary>
    /// The harness fixture rig: init_banks (leaf_queue_r8_harness.c:410-421) and init_cvk
    /// (:465-486) with the recording stand-ins rec_upload/rec_free/rec_install/rec_cvk_down/
    /// rec_stream_stop/rec_stream_restart bound to the band's adapters.
    /// </summary>
    private sealed class Rig
    {
        public readonly SoundMixer Mixer = new();
        public readonly CvkBankServices Services;
        public readonly List<(byte[] Entry, int Arg1, Action<int>? Callback, int Context)> Uploads = new();
        public readonly List<CvkChunkNode> Frees = new();
        public readonly List<int> Installs = new();
        public int Shutdowns;
        public int StreamStops;
        public readonly List<int> RestartDeadlines = new();
        public int UploadResult = 0x5000;

        public byte[] Bank = NewBank();
        public readonly byte[] BankB = new byte[8];
        public CvkChunkNode Cvkh = null!;
        public CvkChunkNode Cvkb = null!;
        public CvkChunkNode Cshd = null!;

        public Rig()
        {
            Services = Mixer.CvkServices;
            Services.BankUpload = (entry, arg1, callback, context) =>
            {
                Uploads.Add((entry, arg1, callback, context));
                return UploadResult;
            };
            Services.FreeBlock = node => Frees.Add(node);
            Services.InstallCvkGroupSamples = id => Installs.Add(id);
            Services.ShutdownCvkSystem = () => Shutdowns++;
            Services.StopAudioStreamAndClearChannels = () => StreamStops++;
            Services.RestartVagmStreamOnTimeout = () => RestartDeadlines.Add(Services.StreamDeadline);
            ResetBanks();
        }

        /// <summary>init_banks (leaf_queue_r8_harness.c:410-421): a 0x40-byte bank with one
        /// program at +0x20 holding one sample offset word at +0x34, a five-cell bank table
        /// with the count limit 2, and the upload stand-in returning 0x5000.</summary>
        public void ResetBanks()
        {
            Bank = NewBank();
            Services.BankItems = new byte[5][];
            Services.BankSlotCount = 2;
            UploadResult = 0x5000;
            Uploads.Clear();
            Frees.Clear();
            Installs.Clear();
            Shutdowns = 0;
            StreamStops = 0;
            RestartDeadlines.Clear();
        }

        private static byte[] NewBank()
        {
            var bank = new byte[0x40];
            bank[4] = 1;                 // one program ...
            SetWord(bank, 0x10, 0x20);   // ... at +0x20 ...
            bank[0x20] = 1;              // ... with one sample offset at +0x34
            SetWord(bank, 0x34, 0x30);
            return bank;
        }

        /// <summary>init_cvk (leaf_queue_r8_harness.c:465-486): zeroed slots with the -1 free
        /// marker in byte +0x00, the two-group CSHD header (ids 5 and 0x109), the pending
        /// Cvkh/Cvkb pair (value words bank and 0x6000, id 0x109) and frame tick 100.
        ///
        /// The harness pokes gCshdNodeSlots directly, bypassing gRegisterCvkChunk; these tests
        /// drive the real producer, so the Cshd payload opens with the halfword 4 the
        /// gRegisterCvkChunk.c:70 gate requires - the same halfword the retail FE.MIS Cshd
        /// payload opens with (see RetailCshdPayloadOpensWithTheProducerGateHalfword).</summary>
        public void ResetCvk()
        {
            ResetBanks();
            for (int i = 0; i < Services.Slots.Length; i++)
            {
                Services.Slots[i].BankIndex = -1;
                Services.Slots[i].GroupId = 0;
                Services.Slots[i].State = 0;
                Services.Slots[i].HeaderNode = null;
                Services.Slots[i].BodyNode = null;
                Services.Slots[i].Deadline = 0;
            }
            Services.CshdSlots[0] = null;
            Services.CshdSlots[1] = null;
            var group = new byte[16];
            BinaryPrimitives.WriteUInt16LittleEndian(group.AsSpan(0, 2), 4);     // producer gate
            BinaryPrimitives.WriteUInt16LittleEndian(group.AsSpan(2, 2), 2);     // two groups
            BinaryPrimitives.WriteUInt16LittleEndian(group.AsSpan(4, 2), 5);      // ids 5 ...
            BinaryPrimitives.WriteUInt16LittleEndian(group.AsSpan(10, 2), 0x109); // ... and 0x109
            Cshd = new CvkChunkNode(CshdTag, 1, group);
            Cvkh = new CvkChunkNode(CvkhTag, 0x109, Bank);
            Cvkb = new CvkChunkNode(CvkbTag, 0x109, null, 0x6000);
            Services.PendingCvkhNode = null;
            Services.PendingCvkbNode = null;
            Services.FrameTickCounter = 100;
            Mixer.CvkSystemActive = true;
        }

        /// <summary>Delivers the fixture's three chunks through the real producer
        /// (gRegisterCvkChunk, func_80023930) in file order: Cshd, Cvkh, Cvkb.</summary>
        public void DeliverPair()
        {
            Services.RegisterCvkChunk(Cshd);
            Services.RegisterCvkChunk(Cvkh);
            Services.RegisterCvkChunk(Cvkb);
        }
    }

    /// <summary>
    /// leaf_queue_r8_harness.c:426 test_80021CB0: first free or requested slot with an
    /// inclusive limit, -1 full, -2 occupied, -3 upload failed, and the real sample rebasing of
    /// the linked func_800219EC.
    /// </summary>
    [Fact]
    public void RegisterSoundBankSearchesSlotsAndRebasesLikeFunc80021CB0()
    {
        var rig = new Rig();
        var services = rig.Services;

        // First free slot: cell 0 occupied, the search lands on cell 1 and uploads once with
        // (entry, arg1, arg3, arg4) forwarded in order (gRegisterSoundBank.c:58).
        rig.ResetBanks();
        services.BankItems[0] = rig.BankB;
        Action<int> callback = _ => { };
        Assert.Equal(1, services.RegisterSoundBank(rig.Bank, 11, -1, callback, 44));
        Assert.Single(rig.Uploads);
        Assert.Equal((rig.Bank, 11, callback, 44), rig.Uploads[0]);
        Assert.Same(rig.Bank, services.BankItems[1]);
        Assert.Equal(0x5000, Word(rig.Bank, 8));       // entry->value = amount (:60)
        Assert.Equal(0x5030, Word(rig.Bank, 0x34));    // real func_800219EC rebasing (:61)

        // The limit is inclusive: slot 2 is usable with a limit of 2 (:49-50).
        rig.ResetBanks();
        services.BankItems[0] = rig.BankB;
        services.BankItems[1] = rig.BankB;
        Assert.Equal(2, services.RegisterSoundBank(rig.Bank, 0, -1, null, 0));

        // Table full: -1, no upload, nothing installed.
        rig.ResetBanks();
        services.BankItems[0] = rig.BankB;
        services.BankItems[1] = rig.BankB;
        services.BankItems[2] = rig.BankB;
        Assert.Equal(-1, services.RegisterSoundBank(rig.Bank, 0, -1, null, 0));
        Assert.Empty(rig.Uploads);
        Assert.Null(services.BankItems[3]);

        // A requested slot is used as-is; an occupied request is -2 without an upload.
        rig.ResetBanks();
        Assert.Equal(1, services.RegisterSoundBank(rig.Bank, 0, 1, null, 0));
        Assert.Null(services.BankItems[0]);             // earlier free slot not used
        Assert.Equal(-2, services.RegisterSoundBank(rig.BankB, 0, 1, null, 0));
        Assert.Single(rig.Uploads);             // occupied: no upload
        services.BankItems[0] = rig.BankB;
        Assert.Equal(-2, services.RegisterSoundBank(rig.Bank, 0, 0, null, 0)); // slot 0 is a request

        // Upload address 0 is a failure: -3, not installed, not rebased (:59).
        rig.ResetBanks();
        rig.UploadResult = 0;
        Assert.Equal(-3, services.RegisterSoundBank(rig.Bank, 0, 0, null, 0));
        Assert.Null(services.BankItems[0]);
        Assert.Equal(0x30, Word(rig.Bank, 0x34));
        Assert.Equal(0, Word(rig.Bank, 8));
    }

    /// <summary>
    /// leaf_queue_r8_harness.c:490 test_800236FC, driven through the real chunk producer
    /// (func_80023930 -> func_800236FC): a matching pair with a known group registers in the
    /// first free slot via the real bank registration; rejections free both nodes; a failed
    /// upload only drops the pointers.
    /// </summary>
    [Fact]
    public void RegisterPendingCvkPairRegistersThroughTheChunkProducer()
    {
        var rig = new Rig();
        var services = rig.Services;

        // Matching pair, slot 0 occupied, bank cell 0 occupied: the pair takes object slot 1
        // and bank cell 1, with the 1500-tick deadline (gRegisterPendingCvkPair.c:59-67).
        rig.ResetCvk();
        services.Slots[0].BankIndex = 0;
        services.BankItems[0] = rig.BankB;
        rig.DeliverPair();
        Assert.Single(rig.Uploads);             // one upload, nothing freed
        Assert.Empty(rig.Frees);
        Action<int> markReady = services.MarkCvkSlotReady;
        Assert.Equal((rig.Bank, 0x6000, markReady, 1), rig.Uploads[0]); // :59 args, slot index 1
        Assert.Equal(1, services.Slots[1].BankIndex);   // bank index
        Assert.Equal(0x09, services.Slots[1].GroupId);  // group id stored as a byte (:65)
        Assert.Equal(1, services.Slots[1].State);      // state: upload pending (:61)
        Assert.Same(rig.Cvkh, services.Slots[1].HeaderNode); // header node kept (:66)
        Assert.Same(rig.Cvkb, services.Slots[1].BodyNode);   // body node kept (:67)
        Assert.Equal(1600, services.Slots[1].Deadline);      // deadline tick + 1500 (:62-64)
        Assert.Null(services.PendingCvkhNode);          // pending pair consumed (:70-71)
        Assert.Null(services.PendingCvkbNode);

        // A fresh pair takes object slot 0: the search starts at slot 0 (:49-52).
        rig.ResetCvk();
        rig.DeliverPair();
        Assert.Equal(1, services.Slots[0].State);

        // Only one half has arrived: the pair waits, the first half stays pending (:47).
        rig.ResetCvk();
        services.RegisterCvkChunk(rig.Cshd);
        services.RegisterCvkChunk(rig.Cvkh);
        Assert.Empty(rig.Uploads);
        Assert.Same(rig.Cvkh, services.PendingCvkhNode);

        // Id mismatch frees both nodes, header first (:55-57), and consumes the pair.
        rig.ResetCvk();
        rig.Cvkb = new CvkChunkNode(CvkbTag, 5, null, 0x6000);
        rig.DeliverPair();
        Assert.Equal(2, rig.Frees.Count);
        Assert.Same(rig.Cvkh, rig.Frees[0]);
        Assert.Same(rig.Cvkb, rig.Frees[1]);
        Assert.Empty(rig.Uploads);
        Assert.Null(services.PendingCvkhNode);
        Assert.Null(services.PendingCvkbNode);

        // Unknown group frees both (:48, :54-57).
        rig.ResetCvk();
        rig.Cvkh = new CvkChunkNode(CvkhTag, 6, rig.Bank);
        rig.Cvkb = new CvkChunkNode(CvkbTag, 6, null, 0x6000);
        rig.DeliverPair();
        Assert.Equal(2, rig.Frees.Count);
        Assert.Empty(rig.Uploads);

        // No free object slot frees both (:53).
        rig.ResetCvk();
        for (int i = 0; i < 8; i++)
            services.Slots[i].BankIndex = (sbyte)i;
        rig.DeliverPair();
        Assert.Equal(2, rig.Frees.Count);
        Assert.Empty(rig.Uploads);

        // The eighth slot is usable (:49-52).
        rig.ResetCvk();
        for (int i = 0; i < 7; i++)
            services.Slots[i].BankIndex = (sbyte)i;
        rig.DeliverPair();
        Assert.Equal(1, services.Slots[7].State);

        // Failed upload: the slot stays untouched, the pointers drop, the nodes are NOT freed
        // (:59-60 with a negative func_80021CB0 result).
        rig.ResetCvk();
        rig.UploadResult = -1;
        rig.DeliverPair();
        Assert.Single(rig.Uploads);             // only the upload ran
        Assert.Empty(rig.Frees);
        Assert.Equal(-1, services.Slots[0].BankIndex);  // slot still free
        Assert.Equal(0, services.Slots[0].State);
        Assert.Null(services.PendingCvkhNode);          // pointers dropped (:70-71)
        Assert.Null(services.PendingCvkbNode);
    }

    /// <summary>
    /// leaf_queue_r8_harness.c:552 test_8002385C: state 2 frees and installs, state 1 waits
    /// (returns 0) until the deadline has passed, expiry shuts down and stops the scan.
    /// </summary>
    [Fact]
    public void PollCvkBankSlotsRunsTheEightSlotLifetimeLikeFunc8002385C()
    {
        var rig = new Rig();
        var services = rig.Services;

        // Inactive system: ready (1) and not scanned (gPollCvkBankSlots.c:54-55).
        rig.ResetCvk();
        services.Slots[0].State = 2;
        rig.Mixer.CvkSystemActive = false;
        Assert.Equal(1, services.PollCvkBankSlots());
        Assert.Equal(0, rig.Frees.Count + rig.Installs.Count + rig.Shutdowns);

        // First and last slot ready, the last one without a body node (:59-65).
        rig.ResetCvk();
        services.Slots[0].GroupId = 3;
        services.Slots[0].State = 2;
        services.Slots[0].BodyNode = rig.Cvkb;
        services.Slots[7].GroupId = 0xF0;
        services.Slots[7].State = 2;
        Assert.Equal(1, services.PollCvkBankSlots());   // nothing pending
        Assert.Equal(3, rig.Frees.Count + rig.Installs.Count); // one free, two installs
        Assert.Same(rig.Cvkb, rig.Frees[0]);            // free first (:61)
        Assert.Equal(3, rig.Installs[0]);               // then the installs (:65)
        Assert.Equal(-16, rig.Installs[1]);             // the group byte read signed
        Assert.Null(services.Slots[0].BodyNode);        // block pointer cleared (:62)
        Assert.Equal(0, services.Slots[0].State);       // slot done (:64)
        Assert.Equal(0, services.Slots[7].State);

        // A pending slot reports 0 up to and including its deadline tick (:67-68).
        rig.ResetCvk();
        services.Slots[2].State = 1;
        services.Slots[2].Deadline = 100;
        services.Slots[5].State = 2;
        Assert.Equal(0, services.PollCvkBankSlots());   // still loading
        Assert.Single(rig.Installs);            // later slots are still served
        Assert.Equal(0, rig.Installs[0]);

        // One tick later the system goes down and the scan ends (:68-72).
        services.Slots[5].State = 2;
        services.FrameTickCounter = 101;
        rig.Installs.Clear();
        rig.Frees.Clear();
        Assert.Equal(1, services.PollCvkBankSlots());   // expired
        Assert.Equal(1, rig.Shutdowns);                 // shutdown only
        Assert.Equal(0, rig.Installs.Count + rig.Frees.Count);
        Assert.Equal(2, services.Slots[5].State);       // slots behind the expiry not served
    }

    /// <summary>
    /// leaf_queue_r8_harness.c:596 test_80022654, driven through the frame/audio producer:
    /// func_800462D0 calls func_8002441C at gUpdateSoundVoiceAssignments.c:213, which
    /// SoundMixer.UpdateVoiceAssignments dispatches through the bound band. Active stream only:
    /// the stop request wins over the deadline, and an expired deadline is cleared before the
    /// restart.
    /// </summary>
    [Fact]
    public void PollAudioStreamStopDispatchesThroughTheFrameAudioProducer()
    {
        var rig = new Rig();
        var services = rig.Services;
        // The harness runs every case at tick 50. The mixer takes the absolute counter from the
        // frame's func_80023D78 call; an update with delta 0 then polls at that same tick.
        rig.Mixer.UpdateTrackedSoundVoice(50);

        // Inactive stream: nothing runs even with a stop request and a deadline set (:46).
        services.StreamActive = 0;
        services.StreamStopRequest = 1;
        services.StreamDeadline = 1;
        rig.Mixer.UpdateVoiceAssignments(0, 0, 0, 0);
        Assert.Equal(0, rig.StreamStops);
        Assert.Empty(rig.RestartDeadlines);

        // Active stream with a stop request: the stop wins and the deadline is untouched (:47-48).
        services.StreamActive = 1;
        rig.Mixer.UpdateVoiceAssignments(0, 0, 0, 0);
        Assert.Equal(1, rig.StreamStops);
        Assert.Equal(1, services.StreamDeadline);
        Assert.Empty(rig.RestartDeadlines);

        // No stop request: the deadline tick itself is not expired (:49, strict <).
        services.StreamStopRequest = 0;
        services.StreamDeadline = 50;
        rig.Mixer.UpdateVoiceAssignments(0, 0, 0, 0);
        Assert.Equal(1, rig.StreamStops);
        Assert.Empty(rig.RestartDeadlines);

        // One tick past: the deadline clears to -1 before the restart runs (:50-51), so the
        // callee observes the cleared word (rec_stream_restart records W(gMixerState, 0x88)).
        services.StreamDeadline = 49;
        rig.Mixer.UpdateVoiceAssignments(0, 0, 0, 0);
        Assert.Equal(1, rig.StreamStops);
        Assert.Single(rig.RestartDeadlines);
        Assert.Equal(-1, rig.RestartDeadlines[0]);
        Assert.Equal(-1, services.StreamDeadline);
    }

    /// <summary>
    /// Disc anchor for the producer gate the pair tests drive through: gRegisterCvkChunk.c:70
    /// frees a Cshd node whose data does not open with the halfword 4, and the retail FE.MIS
    /// Cshd payload opens with exactly that halfword (04 00), so real chunks pass the gate.
    /// </summary>
    [RetailFact]
    public void RetailCshdPayloadOpensWithTheProducerGateHalfword()
    {
        string root = LevelTerrainTests.FindDisc()!;
        byte[] mis = File.ReadAllBytes(Path.Combine(root, "CW", "FE.MIS"));
        uint shoc = ChunkReader.TagValue("SHOC");
        uint shdr = ChunkReader.TagValue("SHDR");
        byte[]? payload = null;
        for (int p = 24; p + 12 <= mis.Length; p += 4)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(mis.AsSpan(p, 4)) != CshdTag) continue;
            if (BinaryPrimitives.ReadUInt32LittleEndian(mis.AsSpan(p - 24, 4)) != shoc) continue;
            if (BinaryPrimitives.ReadUInt32LittleEndian(mis.AsSpan(p - 8, 4)) != shdr) continue;
            int size = BinaryPrimitives.ReadInt32LittleEndian(mis.AsSpan(p + 8, 4));
            payload = MisFile.ReassembleStreamedPayload(mis, p - 24, size, 28, true);
            break;
        }
        Assert.NotNull(payload);
        Assert.Equal(4, BinaryPrimitives.ReadUInt16LittleEndian(payload!.AsSpan(0, 2)));
        Assert.True(BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(2, 2)) >= 1);
    }
}
