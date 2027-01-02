using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Ground-registry removal order (todo 152). func_80063194 (gRemoveGroundKeyEntry.c:47-61)
/// does not shift the table on delete: it copies the LAST active entry into the removed slot
/// and clears only the tail, so deleting a non-tail entry reorders the table.
/// gFindGroundObjectAtPosition (func_8006320C, 8006320C.c:39-90) walks the table in order and
/// returns the FIRST matching entry, so the swap-delete order decides which overlapping surface
/// a ground query returns. The @leaf 80063194 harness (tests/host/leaf_a2_harness.c:670-684)
/// pins the same order on the C side: removing 0x111 from [0x111, 0x222, 0x333] moves 0x333
/// into slot 0 while the middle 0x222 stays, a missing key changes nothing, and removing the
/// last entry only clears it. A stable List.RemoveAt(i) would pass a single-lift test but
/// return the wrong overlapping surface here.
/// </summary>
public sealed class GroundRegistrySwapDeleteTests
{
    /// <summary>
    /// Mirrors <see cref="ElevatorTests.Record"/> but parameterised on the record id (the
    /// runtime entity id PlaceMissionObjects passes to the lift) and the ground-table byte
    /// 0x39 (the hit Id, Elevator.GroundKind), so each overlapping lift is individually
    /// identifiable. Position, stops and flags are identical across calls, so all three
    /// placed lifts overlap the same probe point.
    /// </summary>
    private static EntityRecord LiftRecord(int recordId, byte groundKind)
    {
        var source = new byte[0x3B];
        source[0x24] = 2; // stop count
        source[0x25] = 1; // start stop
        short[] fields = { 81, 921, 1228, 0, 384, 768, 204, 409, 0 };
        for (int i = 0; i < fields.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(source.AsSpan(0x26 + 2 * i), fields[i]);
        source[0x38] = 0;
        source[0x39] = groundKind;
        source[0x3A] = 71;
        return new EntityRecord(recordId, Elevator.EntityType, 0x100000, 0x10000, 0x200000,
            0x20000000, 100, 0, EntityContainer.Cact, 0, 0, source, Array.Empty<int>(),
            new[] { new ResourceReference("Cobj", 34) });
    }

    /// <summary>
    /// Places three distinct type-10 lifts A, B, C at the same position, in that registration
    /// order, through the production placement path (PlaceMissionObjects ->
    /// GroundObjectEntry.ForElevator). The ground-table byte 0x39 differs per lift (14, 21, 22)
    /// and so does the record id (15, 16, 17).
    /// </summary>
    private static (MapObjectRegistry Registry, Elevator A, Elevator B, Elevator C) PlaceThreeLifts()
    {
        var model = new Model { Id = 34 };
        model.FrameBounds.Add(new short[] { 0, 0, 0, 0, 0, 0, 300, 0 });
        model.FrameBounds.Add(new short[] { 0, 0, 100, 64, 20, 64, 0, 0 });
        var registry = new MapObjectRegistry { GroundHeight = _ => 100, ResolveModel = _ => model };
        registry.LiveObjects.Allocate();
        Assert.Equal(3, registry.PlaceMissionObjects(new[]
        {
            LiftRecord(15, 14), LiftRecord(16, 21), LiftRecord(17, 22),
        }));
        var lifts = registry.Elevators.ToArray();
        Assert.Equal(3, lifts.Length);
        return (registry, lifts[0], lifts[1], lifts[2]);
    }

    /// <summary>A point over the shared lift position that every placed lift's box covers.</summary>
    private static Vec3 ProbePoint(Elevator lift) => new Vec3(lift.X, lift.Y, lift.Z + 1600);

    [Fact]
    public void ProbeReturnsTheFirstRegisteredSurfaceOfTheOverlappingLifts()
    {
        var (registry, a, _, _) = PlaceThreeLifts();
        var hit = Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(ProbePoint(a)));
        Assert.Same(a, hit.Surface);
        Assert.Equal(14, hit.Id); // A's ground-table byte, not B's 21 or C's 22
    }

    [Fact]
    public void RemovingTheHeadLiftSwapsTheTailIntoSlotZeroAndTheProbeReturnsIt()
    {
        var (registry, a, b, c) = PlaceThreeLifts();
        Assert.True(registry.RemoveGroundObject(a));
        // func_80063194 copied the tail C into slot 0: the probe must answer C, not the
        // middle B. A stable RemoveAt(0) would leave [B, C] and return B here.
        var hit = Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(ProbePoint(a)));
        Assert.Same(c, hit.Surface);
        Assert.NotSame(b, hit.Surface);
        Assert.Equal(22, hit.Id); // C's own ground-table byte
    }

    [Fact]
    public void RemovingAnUnregisteredSurfaceReturnsFalseAndLeavesTheProbeUnchanged()
    {
        var (registry, a, _, c) = PlaceThreeLifts();
        Assert.True(registry.RemoveGroundObject(a));
        var hit = Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(ProbePoint(a)));
        Assert.Same(c, hit.Surface);

        // A lift built but never placed is not in the table, and A is gone already: both
        // removals answer false (missing key, gRemoveGroundKeyEntry.c:47-61) and the table,
        // hence the probe, keeps answering C.
        var unplaced = new Elevator(LiftRecord(18, 23), 100);
        Assert.False(registry.RemoveGroundObject(unplaced));
        Assert.False(registry.RemoveGroundObject(a));
        hit = Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(ProbePoint(a)));
        Assert.Same(c, hit.Surface);
        Assert.Equal(22, hit.Id);
    }

    [Fact]
    public void RemovingTailLiftsLeavesNoStaleMatchAndAnEmptyTableProbesNull()
    {
        var (registry, a, b, c) = PlaceThreeLifts();
        Assert.True(registry.RemoveGroundObject(a)); // table [C, B] after the swap
        // B is the tail now: removing it clears the last slot without moving anything.
        Assert.True(registry.RemoveGroundObject(b));
        var hit = Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(ProbePoint(a)));
        Assert.Same(c, hit.Surface); // no stale match for the removed B

        // Clearing the last entry empties the table; the probe must find nothing.
        Assert.True(registry.RemoveGroundObject(c));
        Assert.Null(registry.ProbeGroundObjects(ProbePoint(a)));
    }
}