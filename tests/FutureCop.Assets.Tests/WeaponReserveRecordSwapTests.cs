using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Regression tests for the cached weapon registry record word swap performed by
/// gRefillWeaponSlotReserve (func_8006BDFC, gRefillWeaponSlotReserve.c:62-78) when reached
/// through the live resupply path gApplyPlayerResupply (func_8002FC90, gApplyPlayerResupply.c:194-201)
/// and pickup proximity gApplyRotatingPropProximityEffect (func_8002FF6C).
/// </summary>
/// <remarks>
/// In the C runtime, gRegistryLoad (func_8006A918:95-101) populates <c>entry-&gt;unk44[0..3]</c>
/// (<c>+0x44..+0x50</c>) from the four <c>aRSL</c> references of each type-0x63 weapon record.
/// func_8006BDFC:70-76 swaps the two <c>s32</c> words at <c>+0x44</c> and <c>+0x50</c> under the
/// same <c>reserve &lt;= 0</c> gate as the <c>+0x2A</c> cycle-byte copy before unconditionally
/// reloading <c>+0x8A</c> via func_8006BD48. C consumer: gWeaponFireDispatch
/// (func_8006ACB0:225-265) passes <c>+0x44</c> to the projectile spawners, and gWeaponSlotUpdate
/// (func_8006BA50:215-222) swaps them back on reserve exhaustion; in the port, projectile spawning
/// still reads <see cref="ShotDefinition.ModelId"/>, so the swap effect is currently latent and
/// does not alter muzzle selection.
/// </remarks>
public class WeaponReserveRecordSwapTests
{
    /// <summary>
    /// Builds one type-0x63 definition chunk plus its four-entry aRSL list matching the layout
    /// gRegistryLoad (func_8006A918:83-101) reads into D_800A3340.
    /// </summary>
    private static byte[] Definition(byte id, int section, short ammoMax, short reserveMax, byte cycle,
        int word44, int word50, short startAmmo = 0)
    {
        var data = new byte[0x60 + 0x2C];
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0), ChunkReader.TagValue("tACT"));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), 0x60);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), section);
        data[12] = WeaponCatalog.RegistryPayloadType;
        int rec = 12 + 0x10;                                       // WeaponCatalog.RecordOffset
        data[rec] = id;
        int halfA = rec + 0x04;
        data[halfA + 0x00] = 0x03;                                 // action
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(halfA + 0x02),
            startAmmo == 0 ? ammoMax : startAmmo);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(rec + 0x08), ammoMax);    // tgt + 0x08
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(rec + 0x28), reserveMax); // tgt + 0x28
        data[rec + 0x2A] = cycle;                                  // tgt + 0x2A -> +0x93

        // Four-entry aRSL chunk: entries 0 and 3 seed entry->unk44[0] (+0x44) and entry->unk44[3] (+0x50).
        int list = 0x60;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(list), ChunkReader.TagValue("aRSL"));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(list + 4), 0x2C);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(list + 8), section);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(list + 12), ChunkReader.TagValue("Cobj"));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(list + 16), word44);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(list + 20), ChunkReader.TagValue("NULL"));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(list + 24), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(list + 28), ChunkReader.TagValue("NULL"));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(list + 32), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(list + 36), ChunkReader.TagValue("Cobj"));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(list + 40), word50);
        return data;
    }

    private static (WeaponPickups Field, PlayerResupplyState Player, WeaponSlots Slots) HarnessField(
        int word44, int word50, int difficulty = 1, short reserveMax = 40, byte cycle = 0x55)
    {
        var data = Definition(0x07, 0x46, ammoMax: 120, reserveMax: reserveMax, cycle: cycle,
            word44: word44, word50: word50);
        var registry = WeaponCatalog.BuildRegistry(data, Array.Empty<int>());
        var field = new WeaponPickups(registry, difficulty, data);
        var player = new PlayerResupplyState { EntityType = 1, Gauge = 100, GaugeMax = 500 };
        player.Slots.Reset(new byte[] { 0x07, 0x07, 0x07 }, registry, difficulty);
        return (field, player, player.Slots);
    }

    [Fact]
    public void ResupplySwapsRecordWordsAndCopiesCycleByteWhenReserveIsZero()
    {
        // Mirrors leaf_century_b_harness.c:678-691 (func_8006BDFC): reserve base 40 with +25%
        // difficulty scaling -> 50, cycle byte 0x55, words +0x44 = 111 and +0x50 = 222.
        var (field, player, slots) = HarnessField(word44: 111, word50: 222, difficulty: 1,
            reserveMax: 40, cycle: 0x55);
        var before = field.LimitsOf(0x07);
        Assert.Equal(111, before.ResourceWord44);
        Assert.Equal(222, before.ResourceWord50);

        slots.Reserve[1] = 0;
        slots.Cycles[1] = 0x11;
        int accumulator = 0;
        // Payload bit 0x20 targets slot 1 reserve (gApplyPlayerResupply.c:194-201 -> func_8006BDFC).
        var outcome = field.Apply(ResupplyContext.Solo(player, RetailClock.TicksPerFrame), player,
            WeaponPickups.Instant | 0x0020, -1, ref accumulator, 1);

        Assert.True(outcome.Paid);
        Assert.Equal(1, outcome.Slots);
        Assert.Equal(0x55, slots.Cycles[1]);
        Assert.Equal(50, slots.Reserve[1]);
        var after = field.LimitsOf(0x07);
        Assert.Equal(222, after.ResourceWord44);
        Assert.Equal(111, after.ResourceWord50);
    }

    [Fact]
    public void ResupplySwapsRecordWordsAndCopiesCycleByteWhenReserveIsNegative()
    {
        // Signed 32-bit words (including a negative value) must swap cleanly under val <= 0.
        var (field, player, slots) = HarnessField(word44: -123456, word50: 789012, difficulty: 0,
            reserveMax: 30, cycle: 9);
        int accumulator = 0;
        var ctx = ResupplyContext.Solo(player, RetailClock.TicksPerFrame);

        slots.Reserve[1] = -7;
        slots.Cycles[1] = 99;
        var first = field.Apply(ctx, player, WeaponPickups.Instant | 0x0020, -1, ref accumulator, 1);

        Assert.True(first.Paid);
        Assert.Equal(9, slots.Cycles[1]);
        Assert.Equal(30, slots.Reserve[1]);
        var swapped = field.LimitsOf(0x07);
        Assert.Equal(789012, swapped.ResourceWord44);
        Assert.Equal(-123456, swapped.ResourceWord50);

        // A second nonpositive refill on the same shared registry record swaps the words back.
        slots.Reserve[1] = -1;
        slots.Cycles[1] = 77;
        var second = field.Apply(ctx, player, WeaponPickups.Instant | 0x0020, -1, ref accumulator, 1);

        Assert.True(second.Paid);
        Assert.Equal(9, slots.Cycles[1]);
        Assert.Equal(30, slots.Reserve[1]);
        var restored = field.LimitsOf(0x07);
        Assert.Equal(-123456, restored.ResourceWord44);
        Assert.Equal(789012, restored.ResourceWord50);
    }

    [Fact]
    public void ResupplyDoesNotSwapRecordWordsOrCopyCycleByteWhenReserveIsPositive()
    {
        // Mirrors leaf_century_b_harness.c:693-697 (func_8006BDFC): reserve > 0 skips both the
        // cycle copy and the +0x44/+0x50 swap, while still reloading the reserve counter.
        var (field, player, slots) = HarnessField(word44: 111, word50: 222, difficulty: 1,
            reserveMax: 40, cycle: 0x55);
        int accumulator = 0;
        var ctx = ResupplyContext.Solo(player, RetailClock.TicksPerFrame);

        slots.Reserve[1] = 1;
        slots.Cycles[1] = 42;
        var outcome = field.Apply(ctx, player, WeaponPickups.Instant | 0x0020, -1, ref accumulator, 1);

        Assert.True(outcome.Paid);
        Assert.Equal(1, outcome.Slots);
        Assert.Equal(42, slots.Cycles[1]);
        Assert.Equal(50, slots.Reserve[1]);
        var after = field.LimitsOf(0x07);
        Assert.Equal(111, after.ResourceWord44);
        Assert.Equal(222, after.ResourceWord50);
    }

    [ConftFact]
    public void RetailConftReservePickupSwapsAuthoredResourceWordsOnlyWhenReserveIsNonPositive()
    {
        var mis = LevelSceneRetirementTests.FindMission();
        Assert.NotNull(mis);
        var file = new MisFile(mis!);
        var registry = WeaponCatalog.LoadRegistry(file);
        var field = WeaponPickups.FromMission(file.Bytes, registry, map: null);

        // Retail CONFT.MIS weapon 0x13 (tACT 0x46) carries distinct authored aRSL Cobj ids in
        // slots 0 and 3 (+0x44 = 45, +0x50 = 46), reserve base 80 (scaled to 100 at difficulty 1),
        // and cycle byte 8.
        var initial = field.LimitsOf(0x13);
        Assert.Equal(45, initial.ResourceWord44);
        Assert.Equal(46, initial.ResourceWord50);
        Assert.Equal(8, initial.CycleByte);
        Assert.Equal(80, initial.ReserveWord);

        var player = new PlayerResupplyState { EntityType = 1, Gauge = 100, GaugeMax = 0x7F00 };
        player.Slots.Reset(new byte[] { 0x00, 0x13, 0x20 }, registry);
        var ctx = ResupplyContext.Solo(player, RetailClock.TicksPerFrame);

        // Section 284 is the real CONFT slot-1 reserve pickup (payload 0x03000020).
        var pickup = field.Items.Single(p => p.SectionId == 284);
        Assert.Equal(0x03000020u, pickup.Payload);

        // Zero reserve: walking over pickup 284 triggers func_8002FF6C -> func_8002FC90 -> func_8006BDFC.
        player.Slots.Reserve[1] = 0;
        player.Slots.Cycles[1] = 99;
        Assert.Equal(1, field.Update(ctx, pickup.X, pickup.Y, pickup.Z));
        Assert.True(pickup.Collected);
        Assert.Equal(8, player.Slots.Cycles[1]);
        Assert.Equal(100, player.Slots.Reserve[1]);
        var afterZero = field.LimitsOf(0x13);
        Assert.Equal(46, afterZero.ResourceWord44);
        Assert.Equal(45, afterZero.ResourceWord50);

        // Positive reserve: re-applying the same payload keeps the words and cycle untouched,
        // while still reloading the reserve counter to 100.
        player.Slots.Reserve[1] = 37;
        player.Slots.Cycles[1] = 77;
        int accumulator = 0;
        var positive = field.Apply(ctx, player, pickup.Payload, pickup.Amount, ref accumulator, pickup.Period);
        Assert.True(positive.Paid);
        Assert.Equal(77, player.Slots.Cycles[1]);
        Assert.Equal(100, player.Slots.Reserve[1]);
        var afterPositive = field.LimitsOf(0x13);
        Assert.Equal(46, afterPositive.ResourceWord44);
        Assert.Equal(45, afterPositive.ResourceWord50);

        // Negative reserve: swaps the shared registry words back and copies the cycle byte again.
        player.Slots.Reserve[1] = -3;
        player.Slots.Cycles[1] = 77;
        var negative = field.Apply(ctx, player, pickup.Payload, pickup.Amount, ref accumulator, pickup.Period);
        Assert.True(negative.Paid);
        Assert.Equal(8, player.Slots.Cycles[1]);
        Assert.Equal(100, player.Slots.Reserve[1]);
        var afterNegative = field.LimitsOf(0x13);
        Assert.Equal(45, afterNegative.ResourceWord44);
        Assert.Equal(46, afterNegative.ResourceWord50);
    }
}
