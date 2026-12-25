using System.Buffers.Binary;
using System.Text;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 234: the voice pool of gAllocPrioritySoundVoice (func_80046B04, gAllocPrioritySoundVoice.c),
/// fed by gPopFreeSoundVoice (func_8004665C) and gReleaseSoundVoice (func_80046698) and linked by
/// gLinkActiveSoundVoice (func_80046870) / gInsertSoundBankVoiceByPriority (func_800469A0).
/// </summary>
/// <remarks>
/// <para>
/// The vectors are transferred from the C host harness
/// <c>tests/host/leaf_runtime_harness.c:1321-1450</c> (<c>@leaf 80046B04</c>,
/// <c>test_priority_voice</c>). The harness pokes the bank records of D_800A7938 and the global
/// priority list directly; the port derives both from its active voice list, so the vectors are
/// driven through <see cref="SoundMixer.AllocPriorityVoice"/> (the C signature: volume, the bank's
/// unk13 priority shift, the bank's unk14 cap, the class, the slot) and through the production
/// entries, and they observe <see cref="SoundMixer.ActiveVoices"/> instead of harness recorders.
/// </para>
/// <para>
/// One harness field keeps a different meaning in the port: the harness writes
/// <c>node.next</c> at +0x18 to model the bank-head steal's "successor" condition, but the
/// assembly of func_80046698 reads +0x18 as the voice's owner channel (it dereferences
/// <c>voice->owner</c> and clears +0x28, 8004669C-800467EC) and func_800462D0:800465D4 stores the
/// channel there, while the global list next pointer is +0x1C. The port therefore models +0x18 as
/// <see cref="SoundMixer.ActiveVoice.OwnerChannel"/> and transfers that vector accordingly.
/// </para>
/// <para>
/// Reservation rule (todo 258b, verified against asm/us/main.s): gInitSoundPools links 24 voices
/// into the free list and then reserves two of them as the D_800A1810 stream handles through
/// gAllocReservedStreamVoice = gAllocPrioritySoundVoice(0x7F, 0xA, 2, 0xFF)
/// (gInitSoundPools.c:97-101, asm 8004545C-80045474; gAllocReservedStreamVoice.c:25-27, asm
/// 80046AE0-80046AF0). The reserved class-2 voices keep bank 0xFF, so they sit on the class-2 list
/// D_8009F754 only: no steal path of gAllocPrioritySoundVoice.c:70-86 can take them and
/// gSoundHaltAllVoices walks only D_8009F744/D_8009F74C (gSoundHaltAllVoices.c:89-99). Every mixer
/// therefore starts with those two handles active (generation words 1 and 2 consumed, 22 voices
/// left for requests), and the fixtures below observe the requested voices through
/// <see cref="GeneralVoices"/> while <see cref="ReservedStreamHandles"/> pins the pair itself.
/// </para>
/// </remarks>
public sealed class SoundVoicePoolTests
{
    /// <summary>The voices a request can take: every active voice except the two reserved D_800A1810
    /// class-2 handles gInitSoundPools parks at init (gInitSoundPools.c:97-101).</summary>
    private static List<SoundMixer.ActiveVoice> GeneralVoices(SoundMixer mixer) =>
        mixer.ActiveVoices.Where(v => v.Class != 2 || v.BankIndex != SoundMixer.AnyBankSlot).ToList();

    /// <summary>The two reserved D_800A1810 stream handles (class 2, bank 0xFF, priority 0x11F).</summary>
    private static List<SoundMixer.ActiveVoice> ReservedStreamHandles(SoundMixer mixer) =>
        mixer.ActiveVoices.Where(v => v.Class == 2 && v.BankIndex == SoundMixer.AnyBankSlot).ToList();
    // The synthetic bank table: two one-shot banks with room, a bank with cap 0, a wide-cap bank
    // and a looping bank (f7 = 1 registers its id in D_800A1830, so it reaches the loop entries).
    private const byte RoomBank = 0x30;       // unk13 = 1, unk14 = 2
    private const byte ZeroCapBank = 0x31;    // unk13 = 1, unk14 = 0
    private const byte WideBank = 0x32;       // unk13 = 2, unk14 = 4
    private const byte ShiftTenBank = 0x33;   // unk13 = 10, unk14 = 1
    private const byte LoopBank = 0x34;       // unk13 = 1, unk14 = 3, looping sample, D_800A1830

    private static SoundBank Fixture()
    {
        // Cshd: one group (id 1) of five 12-byte records; key & 0xFF is the bank slot.
        var cshd = new byte[10 + 5 * 12];
        U16(cshd, 2, 1); U16(cshd, 4, 1); U16(cshd, 6, 5); U16(cshd, 8, 10);
        Record(cshd, 0, RoomBank, 0, f4: 1, f5: 2, f7: 0);
        Record(cshd, 1, ZeroCapBank, 1, f4: 1, f5: 0, f7: 0);
        Record(cshd, 2, WideBank, 2, f4: 2, f5: 4, f7: 0);
        Record(cshd, 3, ShiftTenBank, 3, f4: 10, f5: 1, f7: 0);
        Record(cshd, 4, LoopBank, 4, f4: 1, f5: 3, f7: 1);

        // Cvkh: five sub-entries, one per sample; sample 4 carries the loop flags 0x07.
        var vh = new byte[0x18 + 5 * 24];
        vh[4] = 5;
        for (int i = 0; i < 5; i++)
        {
            I32(vh, 0x10 + i * 4, 0x18 + i * 24);
            U16(vh, 0x18 + i * 24 + 4 + 0x0E, 0x1000);
            I32(vh, 0x18 + i * 24 + 4 + 0x10, i * 16);
            vh[0x18 + i * 24 + 4 + 1] = 0x7F;
            vh[0x18 + i * 24 + 4 + 2] = 0x7F;
        }

        var vb = new byte[5 * 16];
        for (int i = 0; i < 5; i++)
        {
            vb[i * 16 + 1] = i == 4 ? (byte)0x07 : (byte)0x01;
            vb[i * 16 + 2] = (byte)(0x11 + i);
        }

        using var stream = new MemoryStream();
        Chunk(stream, "Cvkh", vh);
        Chunk(stream, "Cvkb", vb);
        Chunk(stream, "Cshd", cshd);
        return SoundBank.FromMisBytes(stream.ToArray());
    }

    private static SoundMixer NewMixer() => new(Fixture());

    private static void Record(byte[] b, int index, byte bank, byte sampleIndex, byte f4, byte f5, byte f7)
    {
        int rec = 10 + index * 12;
        U16(b, rec, bank);
        b[rec + 2] = sampleIndex;
        b[rec + 4] = f4;
        b[rec + 5] = f5;
        b[rec + 6] = 0;
        b[rec + 7] = f7;
        b[rec + 8] = bank;
    }

    private static void U16(byte[] b, int p, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(p), v);
    private static void I32(byte[] b, int p, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(p), v);

    private static void Chunk(Stream stream, string name, byte[] payload)
    {
        int size = (payload.Length + 3) & ~3;
        var header = new byte[36];
        Tag(header, 0, "SHOC"); I32(header, 4, 36);
        Tag(header, 16, "SHDR"); Tag(header, 24, name); I32(header, 28, 1); I32(header, 32, payload.Length);
        var packet = new byte[20 + size];
        Tag(packet, 0, "SHOC"); I32(packet, 4, packet.Length); Tag(packet, 16, "SDAT");
        payload.CopyTo(packet, 20);
        stream.Write(header);
        stream.Write(packet);
    }

    private static void Tag(byte[] b, int p, string tag)
    {
        var bytes = Encoding.ASCII.GetBytes(tag);
        Array.Reverse(bytes);
        bytes.CopyTo(b, p);
    }

    // ------------------------------------------------ @leaf 80046B04 vectors
    // (leaf_runtime_harness.c:1321-1450, gAllocPrioritySoundVoice.c:59-107)

    [Fact]
    public void AnyBankRequestPopsAFreeVoiceWithoutConsultingABank()
    {
        // Harness: "0xFF with a free voice: bank fields are not consulted" - cap 0 would reject the
        // same request on any real bank (ZeroCapBankRequestNeverTakesAFreeVoice below).
        var mixer = NewMixer();
        // The two reserved D_800A1810 handles (gInitSoundPools.c:97-101) already hold generation
        // words 1 and 2, so this request takes the third voice of the pool.
        Assert.Equal(2, ReservedStreamHandles(mixer).Count);
        Assert.True(mixer.AllocPriorityVoice(0x40, 3, bankCapacity: 0, voiceClass: 0, slot: SoundMixer.AnyBankSlot));

        var voice = Assert.Single(GeneralVoices(mixer));
        Assert.Equal(SoundMixer.AnyBankSlot, voice.BankIndex); // v.slot = 0xFF
        Assert.Equal(0x40, voice.Volume);                      // v.volume = arg0
        Assert.Equal(0, voice.Class);                          // v.pan = arg2
        Assert.Equal(0x40 + 0x30, voice.Priority);             // v.time = arg0 + (arg1 << 4)
        Assert.Equal(3, voice.Generation);                     // v.seq = the generation word
        Assert.Null(voice.OwnerChannel);                       // v.next (= owner word) cleared
        Assert.Equal(4, mixer.NextVoiceGeneration);            // "generation advances"
    }

    [Fact]
    public void ClassOneRequestGetsThe0x64PriorityBonus()
    {
        var mixer = NewMixer();
        Assert.True(mixer.AllocPriorityVoice(0x10, 1, bankCapacity: 0, voiceClass: 1, slot: SoundMixer.AnyBankSlot));

        var voice = Assert.Single(GeneralVoices(mixer));
        Assert.Equal(0x10 + 0x10 + 0x64, voice.Priority); // "class 1 priority gets the 0x64 bonus"
        Assert.Equal(1, voice.Class);                     // "class 1 stored in pan"
    }

    [Fact]
    public void GenerationSequenceIsStoredAsIsAndWrapsToZero()
    {
        // Harness: "generation wraps to 1, never 0" - the stored word is the current value, the
        // counter is incremented and only a zero result is replaced by 1
        // (gAllocPrioritySoundVoice.c:100-104).
        var mixer = NewMixer();
        mixer.NextVoiceGeneration = -1;
        Assert.True(mixer.AllocPriorityVoice(0, 0, bankCapacity: 0, voiceClass: 0, slot: SoundMixer.AnyBankSlot));
        Assert.Equal(-1, GeneralVoices(mixer)[0].Generation); // "the current generation is stored as-is"
        Assert.Equal(1, mixer.NextVoiceGeneration);         // "generation 0 wraps to 1"

        // 0x7FFFFFFF + 1 does not wrap: only the 0xFFFFFFFF step does.
        mixer.NextVoiceGeneration = 0x7FFFFFFF;
        Assert.True(mixer.AllocPriorityVoice(0, 0, bankCapacity: 1, voiceClass: 0, slot: WideBank));
        Assert.Equal(0x7FFFFFFF, GeneralVoices(mixer)[1].Generation);
        Assert.Equal(unchecked((int)0x80000000), mixer.NextVoiceGeneration);
    }

    [Fact]
    public void BankWithRoomAllocatesAFreeVoice()
    {
        // Harness: "a real bank with room takes a free voice" (bank->voices < bank->unk14, :70).
        var mixer = NewMixer();
        Assert.True(mixer.PlayEffect(RoomBank, 0x20));
        Assert.True(mixer.PlayEffect(RoomBank, 0x20));

        var voices = GeneralVoices(mixer);
        Assert.Equal(2, voices.Count);
        Assert.All(voices, v =>
        {
            Assert.Equal(RoomBank, v.BankIndex);            // "the real slot is stored"
            Assert.Equal(1, v.Class);                       // one-shot class 1
            Assert.Equal(0x20, v.Volume);
            Assert.Equal(0x20 + 0x10 + 0x64, v.Priority);   // unk13 = 1 -> +0x10, class 1 -> +0x64
        });
        Assert.Equal(new[] { 3, 4 }, voices.Select(v => v.Generation)); // reserved pair took 1 and 2
    }

    [Fact]
    public void ZeroCapBankRequestNeverTakesAFreeVoice()
    {
        // Harness: "an empty full bank yields nothing" (voices 0 < unk14 0 is false, :70) - the
        // port cannot empty a full bank, so cap 0 exercises the same reject branch.
        var mixer = NewMixer();
        Assert.False(mixer.PlayEffect(ZeroCapBank, 0x7F));
        Assert.Empty(GeneralVoices(mixer)); // only the two reserved handles remain active
        Assert.Equal(3, mixer.NextVoiceGeneration); // a rejected request stores no generation (1 + 2 reserved)
    }

    [Fact]
    public void FullBankStealsItsHeadOnlyForAStrictlyHigherPriority()
    {
        // Harness: "equal priority is not stolen (strict <)" and "a full bank steals its head"
        // (:79-86). The request is compared by its raw value volume + (unk13 << 4), while a class-1
        // voice stores that value plus 0x64 (:95-99), so only a head whose stored priority is still
        // below the raw request value is stealable.
        var mixer = NewMixer();
        Assert.True(mixer.PlayEffect(RoomBank, 0x00)); // head: 0x00 + 0x10 + 0x64
        Assert.True(mixer.PlayEffect(RoomBank, 0x40));
        Assert.Equal(new[] { 0x74, 0xB4 }, GeneralVoices(mixer).Select(v => v.Priority));

        Assert.False(mixer.PlayEffect(RoomBank, 0x40)); // 0x50 is not above the head's 0x74
        Assert.Equal(new[] { 3, 4 }, GeneralVoices(mixer).Select(v => v.Generation));

        Assert.True(mixer.PlayEffect(RoomBank, 0x7F)); // 0x8F beats the head: release, pop, link
        var voices = GeneralVoices(mixer);
        Assert.Equal(2, voices.Count);
        Assert.Equal(new[] { 4, 5 }, voices.Select(v => v.Generation)); // generation 3 was the head
        Assert.Equal(0x7F + 0x10 + 0x64, voices[1].Priority);           // the steal takes the new priority
    }

    [Fact]
    public void ClassZeroBankHeadWithoutAnOwnerChannelIsNotStolen()
    {
        // Harness: "a centre-panned head without successor is not stolen". The +0x18 word the
        // assembly tests is the owner channel (see the class remarks). Entity loops no longer
        // produce these heads: func_800471C4 and the func_80047088 :87 start key the retained
        // D_800A1810 handle, which keeps bank 0xFF because gPlaySoundIdOnVoice.c:66-73 takes the
        // handle path and the starter never rewrites the voice's bank word. The unowned class-0
        // bank heads of this vector therefore come from the allocator directly, the same shape
        // gRefreshPlayerWeaponSound produces (80046CF0.c:110).
        var mixer = NewMixer();
        for (int i = 0; i < 3; i++)
            Assert.True(mixer.AllocPriorityVoice(0x40, 1, 3, voiceClass: 0, slot: LoopBank));
        var loops = GeneralVoices(mixer);
        Assert.Equal(3, loops.Count); // bank unk14 = 3
        Assert.All(loops, v =>
        {
            Assert.Equal(0, v.Class);
            Assert.Null(v.OwnerChannel);
            Assert.Equal(0x40 + 0x10, v.Priority); // class 0: no 0x64 bonus
        });

        Assert.False(mixer.AllocPriorityVoice(0x7F, 1, 3, voiceClass: 1, LoopBank));
        Assert.Equal(3, GeneralVoices(mixer).Count); // nothing was released
    }

    [Fact]
    public void ClassZeroBankHeadWithAnOwnerChannelIsStolen()
    {
        // Harness: "a head with a successor is stealable". gUpdateSoundVoiceAssignments allocates a
        // tracked channel voice as class 0 (800465C4) and stores the channel at +0x18
        // (800465D4), which is what makes such a head stealable (:81).
        var mixer = NewMixer();
        Assert.Equal(0, mixer.AllocPositionalChannel(LoopBank, 0x40000001, 0x1F000, 0, 0, 0, 0));
        // Unowned class-0 bank voices come from the allocator directly now: entity loops key the
        // retained D_800A1810 handles and never enter a bank list (gPlaySoundIdOnVoice.c:66-73).
        Assert.True(mixer.AllocPriorityVoice(0x40, 1, 3, voiceClass: 0, slot: LoopBank));
        Assert.True(mixer.AllocPriorityVoice(0x40, 1, 3, voiceClass: 0, slot: LoopBank));

        var voices = GeneralVoices(mixer);
        Assert.Equal(3, voices.Count);
        var head = voices.OrderBy(v => v.Priority).First();
        Assert.Equal(0, head.OwnerChannel);              // the tracked channel voice is the head
        Assert.Equal(0, head.Class);
        Assert.All(voices.Where(v => v.OwnerChannel is null), v => Assert.Equal(0x50, v.Priority));

        Assert.True(mixer.AllocPriorityVoice(0x60, 1, 3, voiceClass: 1, LoopBank));
        var after = GeneralVoices(mixer);
        Assert.Equal(3, after.Count);
        Assert.DoesNotContain(after, v => v.OwnerChannel is not null); // the owned head was released
        Assert.Equal(2, after.Count(v => v.Class == 0 && v.OwnerChannel is null)); // unowned heads survive
    }

    [Fact]
    public void PoolHoldsTwentyFourVoices()
    {
        // gInitSoundPools.c:74, :81: gFreeSoundVoiceCount = 0x18.
        Assert.Equal(0x18, SoundMixer.MaxVoices);
        var mixer = NewMixer();
        // gInitSoundPools reserves two of the 24 voices as the D_800A1810 stream handles
        // (gInitSoundPools.c:97-101), so 22 requests fit before the free list runs dry.
        Assert.Equal(2, ReservedStreamHandles(mixer).Count);
        for (int slot = 0; slot < SoundMixer.MaxVoices - 2; slot++)
            Assert.True(mixer.AllocPriorityVoice(0x10, 1, 1, voiceClass: 1, slot));
        Assert.Equal(SoundMixer.MaxVoices, mixer.ActiveVoiceCount); // 22 requested + 2 reserved

        // Harness: "Null global list: failure with no link" - the free list is empty and a request
        // below every priority steals nothing.
        Assert.False(mixer.AllocPriorityVoice(0x00, 0, 5, voiceClass: 1, WideBank));
        Assert.Equal(SoundMixer.MaxVoices, mixer.ActiveVoiceCount);
        Assert.Equal(0x19, mixer.NextVoiceGeneration); // 24 allocations in total, no failure consumed a word
    }

    [Fact]
    public void AnyBankRequestWithAFullPoolStealsThePriorityListHead()
    {
        // Harness: "0xFF with an empty free list falls back to the global priority list"
        // (:72-78): pop, release, pop, link.
        var mixer = NewMixer();
        for (int slot = 0; slot < SoundMixer.MaxVoices - 2; slot++) // 2 voices are the reserved handles
            Assert.True(mixer.AllocPriorityVoice(0x10, 1, 1, voiceClass: 1, slot));
        Assert.All(GeneralVoices(mixer), v => Assert.Equal(0x10 + 0x10 + 0x64, v.Priority));

        // "equal global priority is not stolen": the head carries 0x84, the raw request is 0x84.
        Assert.False(mixer.AllocPriorityVoice(0x74, 1, 0, voiceClass: 1, SoundMixer.AnyBankSlot));
        Assert.Equal(SoundMixer.MaxVoices, mixer.ActiveVoiceCount);

        Assert.True(mixer.AllocPriorityVoice(0x7F, 1, 0, voiceClass: 1, SoundMixer.AnyBankSlot));
        var voices = mixer.ActiveVoices;
        Assert.Equal(SoundMixer.MaxVoices, voices.Count);
        Assert.DoesNotContain(voices, v => v.Generation == 3); // the list head was released
        Assert.Equal(0x7F + 0x10 + 0x64, voices[^1].Priority);
        Assert.Equal(SoundMixer.AnyBankSlot, voices[^1].BankIndex);
        Assert.Equal(SoundMixer.MaxVoices + 1, voices[^1].Generation);
    }

    [Fact]
    public void AnyBankRequestWithNoPriorityVoiceFails()
    {
        // Harness: "the global list only holds class 0/2 voices" - D_8009F744 stays empty, so the
        // 0xFF request finds no head even though the pool is full. The reserved pair is class 2 and
        // the fills are class 0, so neither list the steal path reads holds a candidate.
        var mixer = NewMixer();
        for (int slot = 0; slot < SoundMixer.MaxVoices - 2; slot++) // 2 voices are the reserved handles
            Assert.True(mixer.AllocPriorityVoice(0x10, 1, 1, voiceClass: 0, slot));
        Assert.False(mixer.AllocPriorityVoice(0x7F, 1, 0, voiceClass: 1, SoundMixer.AnyBankSlot));
        Assert.Equal(SoundMixer.MaxVoices, mixer.ActiveVoiceCount);
    }

    // ------------------------------------------------ production wiring
    // The retail callers of gAllocPrioritySoundVoice, with the CONFT bank records the disc carries.

    private static string Conft => LevelSceneRetirementTests.FindMission()!;

    [ConftFact]
    public void EffectEntryRequestsTheOneShotClassWithTheBankRecordBytes()
    {
        var bank = SoundBank.FromMisFile(Conft);
        // CONFT.MIS: D_800A1880 id 0x2F registers bank 0x4B with unk13 = 7 and unk14 = 3.
        var entry = bank.LookupEffect(0x2F)!;
        Assert.Equal(0x4B, entry.BankIndex);
        Assert.Equal(7, entry.Flags4);
        Assert.Equal(3, entry.Flags5);

        var mixer = new SoundMixer(bank);
        for (int i = 0; i < entry.Flags5; i++) Assert.True(mixer.PlayEffect(0x2F));
        Assert.All(GeneralVoices(mixer), v =>
        {
            Assert.Equal(0x4B, v.BankIndex);
            Assert.Equal(1, v.Class);                             // gPlayNonpositionalSoundEffect:46
            Assert.Equal(0x40 + (7 << 4) + 0x64, v.Priority);     // D_8009F330 word + unk13 + class 1
        });

        // The bank is at unk14: retail starts no fifth voice of the same priority.
        Assert.False(mixer.PlayEffect(0x2F));
        Assert.Equal(entry.Flags5, GeneralVoices(mixer).Count);
    }

    [ConftFact]
    public void WeaponLoopEntryRequestsTheClassZeroList()
    {
        var bank = SoundBank.FromMisFile(Conft);
        var entry = bank.LookupWeaponState(0x1A)!; // bank 0x34, unk13 = 7, unk14 = 3
        var mixer = new SoundMixer(bank);
        Assert.True(mixer.RefreshWeaponLoop(0x1A));
        // gRefreshPlayerWeaponSound:110 -> gPlaySpatialSoundBankSlot(..., 0): class 0, no bonus.
        var voice = Assert.Single(GeneralVoices(mixer));
        Assert.Equal(entry.BankIndex, voice.BankIndex);
        Assert.Equal(0, voice.Class);
        Assert.Equal(0x40 + (7 << 4), voice.Priority);

        // The handle identity check keeps the same voice instead of allocating a second one
        // (gRefreshPlayerWeaponSound.c:87-95).
        Assert.True(mixer.RefreshWeaponLoop(0x1A));
        Assert.Single(GeneralVoices(mixer));
    }

    [ConftFact]
    public void TrackedChannelVoiceCarriesItsOwnerWord()
    {
        var bank = SoundBank.FromMisFile(Conft);
        var entry = bank.LookupWeaponState(0x28)!;
        var mixer = new SoundMixer(bank);
        Assert.Equal(0, mixer.AllocPositionalChannel(0x28, 0x40000001, 0x800, 0, 0, 0, 0));

        // gUpdateSoundVoiceAssignments allocates class 0 (800465C4) and keeps the channel at
        // voice +0x18 (800465D4), clear of the class-1 priority list.
        var voice = Assert.Single(GeneralVoices(mixer));
        Assert.Equal(entry.BankIndex, voice.BankIndex);
        Assert.Equal(0, voice.Class);
        Assert.Equal(0, voice.OwnerChannel);
    }

    // ------------------------------------------------ scene overlap

    [ConftFact]
    public void SeventeenPlusOverlappingWorldSoundsKeepTheRetailVoiceSet()
    {
        // func_80046B04 with more than 16 overlapping one-shots: every bank keeps its unk14 voices
        // and nothing is evicted while the pool and the requesting bank have room. The old port
        // pool (16 voices, first one-shot evicted) could not hold this set.
        var scene = new LevelScene(Conft);
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;
        scene.SoundListener = () => (0, 0, 0);
        var play = scene.EnemyFire!.OnPlaySound; // bound to LevelScene.PlayWorldSound (:166)
        Assert.NotNull(play);

        // Six distinct CONFT banks, capacities 4+4+4+2+3+3 = 20 voices, all played at the (0, 0)
        // source of a listener at the origin.
        (int Id, int Capacity)[] banks =
        {
            (0x23, 4), (0x24, 4), (0x27, 4), (0x41, 2), (0x01, 3), (0x02, 3),
        };
        var bank = SoundBank.FromMisFile(Conft);
        var expected = new List<int>();
        int generation = 0;
        int baseGeneration = mixer.NextVoiceGeneration; // the reserved pair already consumed 1 and 2
        foreach (var (id, capacity) in banks)
        {
            var entry = bank.LookupEffect((byte)id)!;
            Assert.Equal(capacity, entry.Flags5);
            for (int i = 0; i < capacity; i++)
            {
                play!(id, 0, 0, -1);
                expected.Add(entry.BankIndex);
                generation++;
                Assert.Equal(baseGeneration + generation - 1, mixer.NextVoiceGeneration - 1);
            }
        }

        Assert.True(mixer.ActiveVoiceCount > 16, $"only {mixer.ActiveVoiceCount} overlapping voices");
        Assert.Equal(20, GeneralVoices(mixer).Count);
        Assert.Equal(expected, GeneralVoices(mixer).Select(v => (int)v.BankIndex));
        Assert.All(GeneralVoices(mixer), v =>
        {
            Assert.Equal(1, v.Class);   // func_80047284 -> gPlaySpatialSoundBankSlot(..., 1)
            Assert.Equal(0x40, v.Volume);
            Assert.Equal(0x40 + (7 << 4) + 0x64, v.Priority);
        });

        // Every bank is at its cap and every one-shot priority is equal, so a further request of
        // the same class starts nothing instead of evicting a voice.
        play!(0x01, 0, 0, -1);
        Assert.Equal(20, GeneralVoices(mixer).Count);
        Assert.Equal(expected, GeneralVoices(mixer).Select(v => (int)v.BankIndex));
    }

    // ------------------------------------------------ per-frame release & decay (func_800462D0)

    [Fact]
    public void PriorityListDecaysPerFrameUntilNonPositiveWhileClassZeroStaysFixed()
    {
        // gUpdateSoundVoiceAssignments.c:216-225 (asm 800463FC-8004642C): D_8009F744 (class != 0 &&
        // class != 2) subtracts clamped delta while Priority > 0 (allowing one cross below zero),
        // while class-0 voices stay untouched.
        var mixer = NewMixer();
        Assert.True(mixer.AllocPriorityVoice(0x05, 0, bankCapacity: 2, voiceClass: 1, slot: RoomBank));
        Assert.True(mixer.AllocPriorityVoice(0x40, 0, bankCapacity: 2, voiceClass: 1, slot: RoomBank));
        Assert.Equal(0, mixer.AllocPositionalChannel(LoopBank, 0x40000001, 0, 0, 0, 0, 0));

        // Initial priorities: class-1 0x69 (105) & 0xA4 (164); class-0 tracked channel 0x40 + 0x10 = 0x50 (80).
        Assert.Equal(new[] { 105, 164, 80 }, GeneralVoices(mixer).Select(v => v.Priority));

        // Delta clamp 0x12C (300): passing 500 only subtracts 300 from positive D_8009F744 priorities.
        // 105 - 300 = -195; 164 - 300 = -136; class-0 stays 80.
        mixer.StepTicks(500);
        Assert.Equal(new[] { -195, -136, 80 }, GeneralVoices(mixer).Select(v => v.Priority));

        // Once <= 0, further StepTicks calls do not decrement D_8009F744 priorities again.
        mixer.StepTicks(10);
        Assert.Equal(new[] { -195, -136, 80 }, GeneralVoices(mixer).Select(v => v.Priority));

        // Now RoomBank's head (-195) is strictly below a fresh 0x01 request (0x01 + 0x10 = 17), so it steals.
        Assert.True(mixer.PlayEffect(RoomBank, 0x01));
        Assert.Equal(3, GeneralVoices(mixer).Count);
        Assert.DoesNotContain(mixer.ActiveVoices, v => v.Generation == 3);
    }

    [ConftFact]
    public void LevelSceneAdvanceSoloFrameDecaysWorldSoundPrioritiesAtFrameClose()
    {
        // gRunGameFrameLoop.c:172 -> gUpdateSoundVoiceAssignments (func_800462D0:216-225):
        // CONFT id 0x2F (bank 0x4B, unk13 = 7, unk14 = 3) starts at priority 0x40 + 0x70 + 0x64 = 276.
        var scene = new LevelScene(Conft);
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;
        scene.SoundListener = () => (0, 0, 0);
        var play = scene.EnemyFire!.OnPlaySound!;

        for (int i = 0; i < 3; i++) play(0x2F, 0, 0, -1);
        Assert.Equal(3, GeneralVoices(mixer).Count);
        Assert.Equal(6, mixer.NextVoiceGeneration); // 2 reserved + 3 plays + 1

        // Same frame: bank 0x4B is full and 276 < 176 is false -> 4th play is dropped.
        play(0x2F, 0, 0, -1);
        Assert.Equal(6, mixer.NextVoiceGeneration);

        // Advance 21 solo frames at 5 ticks/frame (105 ticks): 276 -> 171 < 176.
        for (int frame = 0; frame < 21; frame++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.All(GeneralVoices(mixer), v => Assert.Equal(276 - 105, v.Priority));

        // Now a 4th play of 0x2F (raw value 176) steals the decayed head.
        play(0x2F, 0, 0, -1);
        Assert.Equal(3, GeneralVoices(mixer).Count);
        Assert.Equal(7, mixer.NextVoiceGeneration);
        Assert.DoesNotContain(mixer.ActiveVoices, v => v.Generation == 3);
    }

    [ConftFact]
    public void LevelSceneAdvanceSoloFrameExpiresPlayerWeaponLoopAfterGraceAndThirtyTicks()
    {
        // gRunGameFrameLoop.c:172 -> gUpdateSoundVoiceAssignments.c:180-211:
        // player weapon loop (unk4 = 1, status = 30) consumes grace on frame 1, then counts down
        // 30 ticks across frames and releases the voice via gReleaseSoundVoice.
        var scene = new LevelScene(Conft);
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;

        Assert.True(mixer.RefreshWeaponLoop(0x1A));
        Assert.Equal(1, mixer.ActiveWeaponLoopCount);

        // Frame 1: consumes grace tick, status remains 30.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.Equal(30, mixer.GetWeaponLoopTicksRemaining(0x1A));
        Assert.Equal(1, mixer.ActiveWeaponLoopCount);

        // Frames 2..6 (25 ticks): status = 5, voice still active.
        for (int i = 0; i < 5; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.Equal(5, mixer.GetWeaponLoopTicksRemaining(0x1A));
        Assert.Equal(1, mixer.ActiveWeaponLoopCount);

        // Frame 7 (5 - 5 <= 0): released from both weapon slots and bank list.
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.Equal(0, mixer.ActiveWeaponLoopCount);
        // Only the two reserved D_800A1810 handles remain active (gInitSoundPools.c:97-101).
        Assert.Equal(2, mixer.ActiveVoiceCount);
    }

    [ConftFact]
    public void UpdateVoiceAssignmentsCapsTrackedPositionalChannelsAtEightAndReleasesOutOfRange()
    {
        // gUpdateSoundVoiceAssignments.c:228-351: at most 8 audible tracked channels stay voiced,
        // ordered descending by priority; excess and zero-priority channels release via func_80046698.
        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        mixer.SetAudioPlaybackEnabled(true);

        byte[] channelIds = { 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x29, 0x2A, 0x2F };
        for (int i = 0; i < channelIds.Length; i++)
        {
            int dist = (i + 1) * 0x1000;
            Assert.Equal(i, mixer.AllocPositionalChannel(channelIds[i], 0x40000000 | (i + 1), dist, 0, 0, 0, 0));
        }
        Assert.Equal(12, mixer.ActiveVoiceCount); // 10 channel voices + the 2 reserved handles

        // First per-frame assignment keeps only the 8 closest (highest-priority) channels 0..7.
        mixer.UpdateVoiceAssignments(RetailClock.TicksPerFrame, 0, 0, 0);
        Assert.Equal(SoundMixer.MaxActivePositionalChannels + 2, mixer.ActiveVoiceCount);
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7 },
            mixer.ActiveVoices.Where(v => v.OwnerChannel is not null).Select(v => v.OwnerChannel!.Value).OrderBy(c => c));

        // Move channel 0 beyond MaxAudibleDistance (0x1FFFF): UpdateVoiceAssignments sees priority 0,
        // releases channel 0's voice and allocates a voice for channel 8.
        mixer.SetPositionalChannelPosition(0, 0x30000, 0, 0, 0, 0);
        mixer.UpdateVoiceAssignments(RetailClock.TicksPerFrame, 0, 0, 0);
        Assert.Equal(SoundMixer.MaxActivePositionalChannels + 2, mixer.ActiveVoiceCount);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8 },
            mixer.ActiveVoices.Where(v => v.OwnerChannel is not null).Select(v => v.OwnerChannel!.Value).OrderBy(c => c));

        // gSetAudioPlaybackEnabled(0) -> gSoundHaltAllVoices(0): clears StreamAudioFlag and the
        // priority/class-0 voices; the class-2 list D_8009F754 is never walked
        // (gSoundHaltAllVoices.c:89-99), so the two reserved handles survive the halt.
        mixer.SetAudioPlaybackEnabled(false);
        Assert.False(mixer.StreamAudioFlag);
        Assert.Equal(2, mixer.ActiveVoiceCount);
    }

    [ConftFact]
    public void LevelSceneAdvanceSoloFrameCapsTrackedPositionalChannelsAtEight()
    {
        // Production LevelScene frame seam: allocating 10 audible mover/prop channels through
        // ObjectRegistry.AllocPositionalSoundChannel and stepping one frame caps active voices at 8.
        var scene = new LevelScene(Conft);
        scene.EnableMechMovement();
        scene.EnableObjectives();
        var mixer = new SoundMixer(SoundBank.FromMisFile(Conft));
        scene.SfxMixer = mixer;
        scene.SoundListener = () => (0, 0, 0);

        byte[] channelIds = { 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x29, 0x2A, 0x2F };
        for (int i = 0; i < channelIds.Length; i++)
        {
            int ch = scene.ObjectRegistry.AllocPositionalSoundChannel!(channelIds[i], 0x40000000 | (i + 1), (i + 1) * 0x1000, 0);
            Assert.Equal(i, ch);
        }
        Assert.Equal(12, mixer.ActiveVoiceCount); // 10 channel voices + the 2 reserved handles

        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        Assert.Equal(SoundMixer.MaxActivePositionalChannels + 2, mixer.ActiveVoiceCount);
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5, 6, 7 },
            mixer.ActiveVoices.Where(v => v.OwnerChannel is not null).Select(v => v.OwnerChannel!.Value).OrderBy(c => c));
    }

    // ------------------------------------------------ host wiring: one func_800462D0 per level frame

    private static string RepoFile(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string candidate = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException(Path.Combine(parts));
    }

    /// <summary>Per-frame voice updates a host wires for the level mixer: the scene-owned
    /// func_800462D0 (<c>LevelScene.UpdateSoundVoiceAssignments</c>, reached once the host hands the
    /// scene its mixer) plus any <c>LevelTicksAdvanced -&gt; StepTicks</c> subscription.</summary>
    private static (bool SceneOwnsUpdate, bool HostSteps) HostVoiceUpdates(string programPath)
    {
        string source = File.ReadAllText(programPath);
        bool sceneOwnsUpdate = System.Text.RegularExpressions.Regex.IsMatch(source, @"\.SfxMixer\s*=");
        bool hostSteps = System.Text.RegularExpressions.Regex.IsMatch(source,
            @"LevelTicksAdvanced\s*\+=[^;]*StepTicks");
        return (sceneOwnsUpdate, hostSteps);
    }

    [Fact]
    public void EveryHostRunsTheLevelVoiceUpdateExactlyOncePerFrame()
    {
        // gRunGameFrameLoop.c:172 calls func_800462D0 once per frame. A host that hands LevelScene its
        // mixer already gets that call from the scene; a second LevelTicksAdvanced -> StepTicks step
        // would advance the weapon-loop timers and the D_8009F744 decay twice.
        foreach (var host in new[] { new[] { "tools", "FcMainMenu", "Program.cs" },
                                     new[] { "tools", "FcMainMenu.Tizen", "Program.cs" } })
        {
            var (sceneOwnsUpdate, hostSteps) = HostVoiceUpdates(RepoFile(host));
            Assert.True((sceneOwnsUpdate ? 1 : 0) + (hostSteps ? 1 : 0) == 1,
                $"{string.Join('/', host)}: scene update {sceneOwnsUpdate}, host StepTicks {hostSteps}");
        }
    }

    [RetailFact]
    public void DesktopHostLevelFrameDecaysAOneShotByTheFrameTicksOnce()
    {
        // The desktop host wiring (tools/FcMainMenu/Program.cs) on the production MenuFlow/LevelScene
        // path: the host hands the scene its level mixer and, if it subscribes one, steps the mixer
        // from LevelTicksAdvanced. func_800462D0 subtracts the frame's clamped tick delta once from
        // every positive D_8009F744 priority (gUpdateSoundVoiceAssignments.c:153-173, :216-225).
        string disc = LevelTerrainTests.FindDisc()!;
        var (sceneOwnsUpdate, hostSteps) = HostVoiceUpdates(RepoFile("tools", "FcMainMenu", "Program.cs"));
        Assert.True(sceneOwnsUpdate, "the desktop host no longer hands LevelScene its mixer");

        var flow = new FcMainMenu.MenuFlow(Path.Combine(disc, "CW", "FE.MIS"), FcMainMenu.SceneKind.Level,
            TextWriter.Null, TextWriter.Null, enableLevelMovement: true);
        SoundMixer? mixer = null;
        flow.SceneEntered += () =>
        {
            mixer = new SoundMixer(SoundBank.FromMisFile(flow.Level!.MissionPath));
            flow.Level.SfxMixer = mixer;                       // Program.cs: flow.Level.SfxMixer = ...
        };
        if (hostSteps) flow.LevelTicksAdvanced += ticks => mixer?.StepTicks(ticks);
        int frameTicks = 0, locomotionTicks = 0, frames = 0;
        flow.LevelTicksAdvanced += ticks =>
        {
            frameTicks += flow.Level!.LastSoloFrame.Ticks;
            locomotionTicks += ticks;
            frames++;
        };

        const uint Down = 116, Right = 114, Enter = 36, Left = 113;
        foreach (uint key in new[] { Down, Down, Enter, Enter, Enter, Right, Left, Enter, Down, Right,
                                     Down, Down, Down, Enter })
            flow.HandleKey(key);
        Assert.Equal(FcMainMenu.MenuScreen.Scene, flow.Screen);
        flow.HandleKeyRelease(Enter);
        Assert.NotNull(mixer);

        Assert.True(mixer!.PlayEffect(0x2F));
        var played = mixer.ActiveVoices[^1];
        Assert.Equal(1, played.Class);
        // Several 60 Hz frames, so the frames also carry locomotion substeps (8 ticks each) and a
        // LevelTicksAdvanced subscriber would receive a nonzero tick count.
        for (int i = 0; i < 6; i++) flow.Advance(1.0 / 60);
        Assert.Equal(6, frames);
        Assert.InRange(frameTicks, 1, played.Priority - 1);
        Assert.Equal(6 * RetailClock.TicksPerFrame, frameTicks);
        Assert.True(locomotionTicks > 0);
        var after = mixer.ActiveVoices.Single(v => v.Generation == played.Generation);
        Assert.Equal(played.Priority - frameTicks, after.Priority);
    }

    [RetailFact]
    public void TizenHostLevelFrameDecaysAOneShotByTheFrameTicksOnce()
    {
        // The Tizen host wiring (tools/FcMainMenu.Tizen/Program.cs) on the production
        // MenuFlow/LevelScene path, driven by its own TvLevelControl tick: StartLevelAudio hands the
        // scene the level mixer and no LevelTicksAdvanced step subscribes it a second time. The scene
        // then runs func_800462D0 itself (gRunGameFrameLoop.c:172), which subtracts the frame's
        // clamped tick delta once from every positive D_8009F744 priority
        // (gUpdateSoundVoiceAssignments.c:153-173, :216-225).
        string disc = LevelTerrainTests.FindDisc()!;
        var (sceneOwnsUpdate, hostSteps) = HostVoiceUpdates(RepoFile("tools", "FcMainMenu.Tizen", "Program.cs"));
        Assert.True(sceneOwnsUpdate, "the Tizen host no longer hands LevelScene its mixer");

        var flow = FcMainMenu.TvLevelControl.CreateFlow(Path.Combine(disc, "CW", "FE.MIS"),
            Path.Combine(disc, "PA"), TextWriter.Null, TextWriter.Null);
        SoundMixer? mixer = null;
        flow.SceneEntered += () =>
        {
            mixer = new SoundMixer(SoundBank.FromMisFile(flow.Level!.MissionPath));
            flow.Level.SfxMixer = mixer;                       // Program.cs: flow.Level.SfxMixer = ...
        };
        if (hostSteps) flow.LevelTicksAdvanced += ticks => mixer?.StepTicks(ticks);
        long now = 0;
        var control = new FcMainMenu.TvLevelControl(flow, () => now, 1_000_000);
        int frameTicks = 0, locomotionTicks = 0, frames = 0;
        flow.LevelTicksAdvanced += ticks =>
        {
            frameTicks += flow.Level!.LastSoloFrame.Ticks;
            locomotionTicks += ticks;
            frames++;
        };

        const uint Down = 116, Right = 114, Enter = 36, Left = 113;
        foreach (uint key in new[] { Down, Down, Enter, Enter, Enter, Right, Left, Enter, Down, Right,
                                     Down, Down, Down, Enter })
            flow.HandleKey(key);
        Assert.Equal(FcMainMenu.MenuScreen.Scene, flow.Screen);
        flow.HandleKeyRelease(Enter);
        Assert.NotNull(mixer);

        Assert.True(mixer!.PlayEffect(0x2F));
        var played = mixer.ActiveVoices[^1];
        Assert.Equal(1, played.Class);
        // The first tick after the scene appears only arms TvLevelControl; the next six are level
        // frames of one 16 ms NUI timer period each.
        now += 16_667;
        Assert.True(control.Tick());
        Assert.Equal(0, frames);
        for (int i = 0; i < 6; i++) { now += 16_667; Assert.True(control.Tick()); }
        Assert.Equal(6, frames);
        Assert.Equal(6 * RetailClock.TicksPerFrame, frameTicks);
        // Those frames also carry locomotion substeps (8 ticks each), so a LevelTicksAdvanced
        // subscriber would reach the mixer with a nonzero tick count on top of the frame delta.
        Assert.True(locomotionTicks > 0);
        var after = mixer.ActiveVoices.Single(v => v.Generation == played.Generation);
        Assert.Equal(played.Priority - frameTicks, after.Priority);
    }

    // ------------------------------------------------ front-end frames: one func_800462D0 per menu frame

    /// <summary>Front-end mixer wiring of a host's program source: the front-end frame event
    /// (<c>FrontEndTicksAdvanced</c>) must be stepped into a mixer, once.</summary>
    private static bool HostStepsFrontEndVoices(string programPath) =>
        System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(programPath),
            @"FrontEndTicksAdvanced\s*\+=[^;]*Step");

    [Fact]
    public void EveryHostStepsTheFrontEndMixerFromTheFrontEndFrameEvent()
    {
        // gRunInteractiveScreenLoop.c:57-59 runs func_800462D0 every front-end frame, so both hosts
        // must step the front-end mixer from the frame delta MenuFlow raises.
        foreach (var host in new[] { new[] { "tools", "FcMainMenu", "Program.cs" },
                                     new[] { "tools", "FcMainMenu.Tizen", "Program.cs" } })
            Assert.True(HostStepsFrontEndVoices(RepoFile(host)), $"{string.Join('/', host)} never steps the front-end mixer");
    }

    [RetailFact]
    public void FrontEndFrameDecaysHeldMenuVoicesByTheFrameTicksOnce()
    {
        // Host path: MenuFlow raises one frame event per front-end frame and the host steps the
        // front-end mixer with it (tools/FcMainMenu/Program.cs, tools/FcMainMenu.Tizen/Program.cs).
        // func_800462D0 subtracts the clamped frame delta once from every positive D_8009F744
        // priority (gUpdateSoundVoiceAssignments.c:153-173, :216-225), and no front-end frame runs it
        // twice: a doubled update would decay the voice by two frames' ticks.
        string fe = Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "FE.MIS");
        var flow = new FcMainMenu.MenuFlow(fe, FcMainMenu.SceneKind.Level, TextWriter.Null, TextWriter.Null);
        var menu = new SoundMixer(SoundBank.FromMisFile(fe), MenuMusic.SampleRate);
        var ticks = new List<int>();
        flow.FrontEndTicksAdvanced += t => { ticks.Add(t); menu.StepTicks(t); };
        flow.MenuSoundTriggered += id => menu.PlayEffect(id);

        flow.HandleKey(116); // Down: the main menu's SINGLE PLAYER move (MenuFlow.MenuSoundMove 0x46)
        var played = Assert.Single(GeneralVoices(menu));
        var entry = SoundBank.FromMisFile(fe).LookupHigh(FcMainMenu.MenuFlow.MenuSoundMove)!;
        Assert.Equal(0x40 + (entry.Flags4 << 4) + SoundMixer.ClassOnePriorityBonus, played.Priority);

        for (int i = 0; i < 3; i++) flow.AdvanceFrontEnd(1.0 / 60);
        Assert.Equal(new[] { RetailClock.TicksPerFrame, RetailClock.TicksPerFrame, RetailClock.TicksPerFrame }, ticks);
        var after = menu.ActiveVoices.Single(v => v.Generation == played.Generation);
        Assert.Equal(played.Priority - 3 * RetailClock.TicksPerFrame, after.Priority);
    }

    [Fact]
    public void TvTimerTicksTheFrontEndVoiceUpdateOncePerMenuFrame()
    {
        // The Tizen host reaches the front-end frame through TvLevelControl.Tick (NUI timer), which is
        // the only timer tick that runs while the front end, not a level, is on screen.
        var flow = new FcMainMenu.MenuFlow("FE.MIS", FcMainMenu.SceneKind.Level, TextWriter.Null, TextWriter.Null);
        long now = 0;
        var control = new FcMainMenu.TvLevelControl(flow, () => now, 1_000_000);
        var ticks = new List<int>();
        flow.FrontEndTicksAdvanced += ticks.Add;

        now += 16_667; // one 16 ms NUI timer tick
        Assert.False(control.Tick());
        Assert.Equal(new[] { RetailClock.TicksPerFrame }, ticks);
        now += 16_667;
        Assert.False(control.Tick());
        Assert.Equal(new[] { RetailClock.TicksPerFrame, RetailClock.TicksPerFrame }, ticks);
    }

    [RetailFact]
    public void MenuVoiceStaysAllocatedAndSilentAfterItsSampleEndsUntilASteal()
    {
        // Retail has no voice-end release: no code reads SPU ENDX (0x19C) and the only jal func_80046698
        // sites are func_800457B8, func_800462D0 x2, func_80046A34, func_80046B04, func_80046E88,
        // func_80046F9C and func_80047554 x2 (asm/us/main.s). A finished menu voice therefore keeps its
        // pool slot - silent - until a later request steals it after func_800462D0 decayed it
        // (gAllocPrioritySoundVoice.c:70-86).
        string fe = Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "FE.MIS");
        var flow = new FcMainMenu.MenuFlow(fe, FcMainMenu.SceneKind.Level, TextWriter.Null, TextWriter.Null);
        var menu = new SoundMixer(SoundBank.FromMisFile(fe), MenuMusic.SampleRate);
        var starts = new List<bool>();
        flow.FrontEndTicksAdvanced += ticks => menu.StepTicks(ticks);
        flow.MenuSoundTriggered += id => starts.Add(menu.PlayEffect(id));

        flow.HandleKey(116); // Down: menu move 0x46, 3976 PCM frames at 22050 Hz
        var first = Assert.Single(GeneralVoices(menu));
        Assert.True(starts[^1]);

        // Mix past the sample end at the menu mixer's 14260 Hz: 3976 frames of PCM last 2572 frames.
        var pcm = new short[285 * 2];
        for (int chunk = 0; chunk < 14; chunk++)
        {
            Array.Clear(pcm);
            menu.MixAdditive(pcm);
            if (chunk >= 12) Assert.True(Rms(pcm) == 0.0, $"chunk {chunk} still carries audio");
        }

        var held = Assert.Single(GeneralVoices(menu));
        Assert.Equal(first.Generation, held.Generation); // nothing released the finished voice
        Assert.Equal(first.Priority, held.Priority);

        // Fill the 0x46 bank to its unk14 cap of four without any decay: the finished voice keeps its
        // slot, so the fourth request still fits and the fifth is dropped at the cap.
        for (int i = 0; i < 3; i++) flow.HandleKey(116);
        Assert.Equal(4, GeneralVoices(menu).Count);
        Assert.Contains(menu.ActiveVoices, v => v.Generation == first.Generation);
        flow.HandleKey(116);
        Assert.False(starts[^1]);
        Assert.Equal(4, GeneralVoices(menu).Count);

        // func_800462D0 decay (one clamped 0x12C update) makes the held voices stealable; the voice
        // whose sample ended is the oldest, so the steal takes it.
        flow.AdvanceFrontEnd(1.0);
        flow.HandleKey(116);
        Assert.True(starts[^1]);
        Assert.Equal(4, GeneralVoices(menu).Count);
        Assert.DoesNotContain(menu.ActiveVoices, v => v.Generation == first.Generation);
    }

    [RetailFact]
    public void FastMenuPressesWithinOneHundredTicksDropTheRequestOverTheBankCap()
    {
        // The four FE.MIS menu sounds sit in their own banks with unk13 = 7 and unk14 = 4, so a move
        // voice holds priority 0x40 + (7 << 4) + 0x64 = 276 and the bank admits four of them
        // (gAllocPrioritySoundVoice.c:70). A fifth request (176) is dropped while func_800462D0 has not
        // decayed the bank head, and the next move after decay steals it.
        string fe = Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "FE.MIS");
        var flow = new FcMainMenu.MenuFlow(fe, FcMainMenu.SceneKind.Level, TextWriter.Null, TextWriter.Null);
        SoundMixer? menu = null;
        var starts = new List<bool>();
        flow.FrontEndTicksAdvanced += ticks => menu?.StepTicks(ticks);
        flow.MenuSoundTriggered += id => starts.Add(menu is not null && menu.PlayEffect(id));

        flow.HandleKey(116); flow.HandleKey(116); flow.HandleKey(36); // Main -> Setup, no mixer yet
        Assert.Equal(FcMainMenu.MenuScreen.Setup, flow.Screen);
        menu = new SoundMixer(SoundBank.FromMisFile(fe), MenuMusic.SampleRate);
        starts.Clear();

        // Four moves, one 60 Hz frame (5 ticks) apart: 20 ticks of decay, far inside 100 ticks.
        for (int i = 0; i < 4; i++) { flow.HandleKey(116); flow.AdvanceFrontEnd(1.0 / 60); }
        Assert.Equal(new[] { true, true, true, true }, starts);
        Assert.Equal(4, GeneralVoices(menu).Count);
        Assert.Equal(new[] { 276 - 20, 276 - 15, 276 - 10, 276 - 5 },
            GeneralVoices(menu).Select(v => v.Priority).OrderBy(p => p));

        flow.HandleKey(116); // fifth request at priority 176, below the bank head
        Assert.False(starts[^1]);
        Assert.Equal(4, GeneralVoices(menu).Count);

        flow.AdvanceFrontEnd(1.0); // 300 ticks, clamped to 0x12C by func_800462D0
        flow.HandleKey(116);
        Assert.True(starts[^1]);
        Assert.Equal(4, GeneralVoices(menu).Count);
    }

    private static double Rms(ReadOnlySpan<short> pcm)
    {
        double sum = 0;
        for (int i = 0; i < pcm.Length; i++) sum += (double)pcm[i] * pcm[i];
        return Math.Sqrt(sum / pcm.Length);
    }
}
