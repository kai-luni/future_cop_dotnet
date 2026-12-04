using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The owner-byte selector of func_8006BD48 (gGetScaledWeaponReserveLimit), pinned through the
/// production WeaponPickups.AmmoLimit / ReserveLimit call the resupply refills
/// (RefillAmmo/RefillReserve) use - not through a test-only helper.
/// </summary>
/// <remarks>
/// The six cases mirror tests/host/leaf_hundred_a_harness.c:514-525 (@leaf 8006BD48) with the same
/// seeds: the C target's +0x08 word (unk8) is 11 and its +0x28 word (unk28) is -13, the session
/// scalars start at 0 (gGameSession + 0x8) and 2 (gGameSession + 0x98), and control[0xC1] starts
/// at 0. The synthetic record below places those two words at the registry record's +0x08/+0x28,
/// so AmmoLimit/ReserveLimit read exactly the C target's unk8/unk28 through LimitsOf.
/// </remarks>
public class WeaponReserveLimitSelectorTests
{
    // ---- fixtures ---------------------------------------------------------------------------

    /// <summary>
    /// Builds one type-0x63 definition chunk plus its aRSL list, in the layout WeaponPickupTests
    /// uses: the record's +0x08/+0x28 words are the ammunition and reserve limits ReadLimits
    /// copies into the func_8006BD48 limit set.
    /// </summary>
    private static byte[] Definition(byte id, int section, int modelId, short ammoMax,
        short reserveMax, byte cycle)
    {
        var data = new byte[0x60 + 0x1C];
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0), ChunkReader.TagValue("tACT"));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), 0x60);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), section);
        data[12] = WeaponCatalog.RegistryPayloadType;
        int rec = 12 + 0x10;                                  // WeaponCatalog.RecordOffset
        data[rec] = id;                                       // record byte 0 = registry id
        int halfA = rec + 0x04;
        data[halfA + 0x00] = 0x03;                            // action
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(halfA + 0x02), ammoMax);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(rec + 0x08), ammoMax);    // tgt + 0x08
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(rec + 0x28), reserveMax);  // tgt + 0x28
        data[rec + 0x2A] = cycle;                             // tgt + 0x2A -> +0x93
        WriteList(data, 0x60, section, modelId);
        return data;
    }

    /// <summary>The aRSL list func_8006A918 walks: a Cobj reference and a null terminator.</summary>
    private static void WriteList(byte[] data, int list, int section, int modelId)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(list), ChunkReader.TagValue("aRSL"));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(list + 4), 0x1C);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(list + 8), section);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(list + 12), ChunkReader.TagValue("Cobj"));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(list + 16), modelId);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(list + 20), ChunkReader.TagValue("NULL"));
    }

    /// <summary>
    /// A field whose record carries the C harness's seeds: +0x08 = 11 (target.unk8) and
    /// +0x28 = -13 (target.unk28), plus a player slot holding that record.
    /// </summary>
    private static (WeaponPickups Field, WeaponSlots Slots) Field(int difficulty = 0)
    {
        var data = Definition(0x10, 0x44, 24, ammoMax: 11, reserveMax: -13, cycle: 1);
        var registry = WeaponCatalog.BuildRegistry(data, new[] { 24 });
        var field = new WeaponPickups(registry, difficulty, data);
        var slots = new WeaponSlots();
        slots.Reset(new byte[] { 0x10 }, registry, difficulty);
        return (field, slots);
    }

    // ---- func_8006BD48 cases, in the C host's order ------------------------------------------

    [Fact]
    public void HighFlagBitsAreIgnoredAndStateZeroLeavesTheBaseAlone()
    {
        // leaf_hundred_a_harness.c:516 (@leaf 8006BD48): flag 0x100 with control[0xC1] = 0 and the
        // session's primary scalar at its initial 0 returns 11 - only flag & 0xFF selects unk28 vs
        // unk8, and the port's flag-0 path is AmmoLimit, which reads the record's +0x08 word.
        var (field, slots) = Field();
        Assert.Equal(11, field.AmmoLimit(slots, 0, ownerPort: 0,
            sessionScalarPrimary: 0, sessionScalarSecondary: 2));
    }

    [Fact]
    public void QuarterBonusRoundsDown()
    {
        // leaf_hundred_a_harness.c:517-518: session.reserve_primary = 1, flag 0 ->
        // 11 + (11 >> 2) = 13; the quarter bonus floors.
        var (field, slots) = Field();
        Assert.Equal(13, field.AmmoLimit(slots, 0, ownerPort: 0,
            sessionScalarPrimary: 1, sessionScalarSecondary: 2));
    }

    [Fact]
    public void SignedAlternativeUsesFloorQuarter()
    {
        // leaf_hundred_a_harness.c:519: flag 1 reads the +0x28 word -13 with state 1:
        // -13 + (-13 >> 2) = -13 - 4 = -17. The arithmetic shift floors toward negative infinity,
        // it is not a division toward zero.
        var (field, slots) = Field();
        Assert.Equal(-17, field.ReserveLimit(slots, 0, ownerPort: 0,
            sessionScalarPrimary: 1, sessionScalarSecondary: 2));
    }

    [Fact]
    public void NonZeroOwnerByteSelectsTheSecondaryScalar()
    {
        // leaf_hundred_a_harness.c:520-521: control[0xC1] = 0x80 - a negative s8, and the C
        // compares == 0, not a sign test - switches to gGameSession + 0x98; state 2 adds a half:
        // -13 + (-13 >> 1) = -13 - 7 = -20.
        var (field, slots) = Field();
        Assert.Equal(-20, field.ReserveLimit(slots, 0, ownerPort: unchecked((sbyte)0x80),
            sessionScalarPrimary: 1, sessionScalarSecondary: 2));
    }

    [Fact]
    public void UnlimitedReserveIgnoresTheBaseField()
    {
        // leaf_hundred_a_harness.c:522-523: session.reserve_secondary = 3, flag 0 -> 0x270F
        // (9999) regardless of the +0x08 base word.
        var (field, slots) = Field();
        Assert.Equal(9999, field.AmmoLimit(slots, 0, ownerPort: unchecked((sbyte)0x80),
            sessionScalarPrimary: 1, sessionScalarSecondary: 3));
    }

    [Fact]
    public void UnknownModeLeavesTheValueUnscaled()
    {
        // leaf_hundred_a_harness.c:524-525: session.reserve_secondary = 4, flag 1 -> the +0x28
        // word -13 falls through the switch unscaled.
        var (field, slots) = Field();
        Assert.Equal(-13, field.ReserveLimit(slots, 0, ownerPort: unchecked((sbyte)0x80),
            sessionScalarPrimary: 1, sessionScalarSecondary: 4));
    }

    [Fact]
    public void SinglePlayerCallSitesKeepScalingWithTheDifficulty()
    {
        // The defaults: with no selector arguments the owner byte is 0 and both session scalars
        // fall back to the field's Difficulty, so every existing single-player call site - the
        // RefillAmmo/RefillReserve path included - scales exactly as before the selector was
        // threaded through func_8006BD48.
        var (field, slots) = Field(difficulty: 1);
        Assert.Equal(13, field.AmmoLimit(slots, 0));     // 11 + (11 >> 2)
        Assert.Equal(-17, field.ReserveLimit(slots, 0)); // -13 + (-13 >> 2)
    }
}