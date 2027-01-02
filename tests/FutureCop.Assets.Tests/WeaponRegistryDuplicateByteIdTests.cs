using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// TODO 369: two weapon definitions can share the lookup byte while their sections differ.
/// Replay of the original leaf @leaf 8006AAEC (PS1 b0b3084d, tests/host/leaf_more_harness.c:359-369):
/// gRegistryFind (src/game/gameplay-ai/gRegistryFind.c:36-41, func_8006AAEC) scans D_800A3340
/// forward and returns the FIRST matching record, so the first duplicate wins for 0xF2.
/// BuildRegistry keys that byte with TryAdd and WeaponSlots.Reset (func_8006AB38,
/// gResetPlayerWeaponLoadout.c:76-90) reads the selected record's two ammo words.
/// Synthetic inputs only - the three in-count records of the leaf, not a shipped loadout claim.
/// </summary>
public class WeaponRegistryDuplicateByteIdTests
{
    private static readonly int[] Models = { 44, 45, 46 };

    // The leaf's table holds ids 9, 0xF2, 0xF2, 7 with count three; only the three in-count
    // records reach the scanner. Distinct sections, ammo and actions identify the winner.
    private static byte[] Nine() => WeaponRegistryTests.SyntheticRecord(
        id: 9, section: 0x44, modelId: 44, action: 3, ammoA: 145);

    private static byte[] FirstF2() => WeaponRegistryTests.SyntheticRecord(
        id: 0xF2, section: 0x45, modelId: 45, action: 5, ammoA: 100, ammoB: 3, actionB: 0x12);

    private static byte[] SecondF2() => WeaponRegistryTests.SyntheticRecord(
        id: 0xF2, section: 0x46, modelId: 46, action: 6, ammoA: 200, ammoB: 7, actionB: 0x13);

    [Fact]
    public void FirstDuplicateWinsAtResetAndLookup()
    {
        var data = Nine().Concat(FirstF2()).Concat(SecondF2()).ToArray();
        var registry = WeaponCatalog.BuildRegistry(data, Models);
        Assert.Equal(2, registry.Count);    // bytes 9 and 0xF2; the second 0xF2 adds no key

        // leaf_more_harness.c:366: gRegistryFind(0xf2) == &gVmRecordTable[1]. Identity, not
        // just the key: the first duplicate's section, ammo and action are the cached ones.
        var winner = registry[0xF2];
        Assert.Equal(0xF2, winner.Id);
        Assert.Equal(0x45, winner.SectionId);
        Assert.Equal(100, winner.AmmoA);
        Assert.Equal(3, winner.AmmoB);
        Assert.Equal(5, winner.HalfA.Action);
        Assert.Equal(0x12, winner.Half(secondHalf: true).Action);

        // func_8006AB38 at difficulty zero copies the selected record's ammo words unscaled.
        var slots = new WeaponSlots();
        slots.Reset(new byte[] { 9, 0xF2, 0xF2 }, registry, difficulty: 0);
        Assert.Equal(new byte[] { 9, 0xF2, 0xF2 }, slots.SlotIds);
        Assert.Equal(145, slots.Ammo[0]);
        Assert.Equal(100, slots.Ammo[1]);
        Assert.Equal(3, slots.Reserve[1]);
        Assert.Equal(100, slots.Ammo[2]);
        Assert.Equal(3, slots.Reserve[2]);
        // Both 0xF2 slots resolve through the same first-wins record: section and action too.
        var resolved = registry[slots.SlotIds[1]];
        Assert.Same(winner, resolved);
        Assert.Equal(0x45, resolved.SectionId);
        Assert.Equal(5, resolved.HalfA.Action);
    }

    [Fact]
    public void SwappingTheDuplicateChunksReversesTheWinner()
    {
        // Swap just the two 0xF2 chunks; id 9 keeps its place (leaf_more_harness.c:365).
        var data = Nine().Concat(SecondF2()).Concat(FirstF2()).ToArray();
        var registry = WeaponCatalog.BuildRegistry(data, Models);
        var winner = registry[0xF2];
        Assert.Equal(0x46, winner.SectionId);
        Assert.Equal(200, winner.AmmoA);
        Assert.Equal(7, winner.AmmoB);
        Assert.Equal(6, winner.HalfA.Action);
        Assert.Equal(0x13, winner.Half(secondHalf: true).Action);

        var slots = new WeaponSlots();
        slots.Reset(new byte[] { 9, 0xF2, 0xF2 }, registry, difficulty: 0);
        Assert.Equal(200, slots.Ammo[1]);
        Assert.Equal(7, slots.Reserve[1]);
        Assert.Equal(200, slots.Ammo[2]);
        Assert.Equal(7, slots.Reserve[2]);

        // ID 9 stays unchanged in either chunk order.
        Assert.Equal(0x44, registry[9].SectionId);
        Assert.Equal(145, registry[9].AmmoA);
        Assert.Equal(3, registry[9].HalfA.Action);
        Assert.Equal(145, slots.Ammo[0]);
    }

    [Fact]
    public void AbsentSevenAndEmptyRegistryMissAtLookup()
    {
        var data = Nine().Concat(FirstF2()).Concat(SecondF2()).ToArray();
        var registry = WeaponCatalog.BuildRegistry(data, Models);
        // leaf_more_harness.c:367: id 7 sits beyond the count and is never found. The scanner
        // only received the three in-count records, so 7 misses at lookup; retail reset is
        // not asked to dereference the miss.
        Assert.False(registry.TryGetValue(7, out _));
        Assert.DoesNotContain((byte)7, registry);

        // leaf_more_harness.c:368-369: count zero finds nothing.
        var empty = WeaponCatalog.BuildRegistry(Array.Empty<byte>(), Models);
        Assert.Empty(empty);
        Assert.False(empty.TryGetValue(9, out _));
        Assert.False(empty.TryGetValue(0xF2, out _));
    }
}
