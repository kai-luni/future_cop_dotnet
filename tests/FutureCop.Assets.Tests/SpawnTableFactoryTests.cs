using System.Buffers.Binary;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 132: the creation gates and the child chain of gSpawnTypeAtOwner (func_800402DC,
/// gSpawnTypeAtOwner.c:79-95) and gSpawnObjectFromTable (func_8003E984, gSpawnObjectFromTable.c:
/// 287-345, 486-502), which decide which spawned objects exist and therefore which creation sounds
/// play. Synthetic D_800A7040 records (identified as such): each pins one retail branch; the shipped
/// cases run through the scene in <see cref="PlayerFireCreationSoundTests"/> and
/// <see cref="SpawnCreationSoundTests"/>.
/// </summary>
public sealed class SpawnTableFactoryTests
{
    private static readonly (int X, int Z)[] Origin = { (0, 0) };

    /// <summary>A synthetic 0x4C-byte record: kind +0x04, column +0x14, child +0x15, sound +0x16,
    /// +0x20 word, +0x24 word, +0x32 flags.</summary>
    private static SpawnTableRecord Record(byte column, byte kind = 0x59, byte child = 0, byte sound = 0,
        int unk20 = 1, int unk24 = 0, ushort flags32 = 0, int row = 1)
    {
        var payload = new byte[0x4C];
        payload[0x04] = kind;
        payload[0x14] = column;
        payload[0x15] = child;
        payload[0x16] = sound;
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0x20), unk20);
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0x24), unk24);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x32), flags32);
        return new SpawnTableRecord(kind, column, child, row, payload);
    }

    private static (SpawnAtOwnerOutcome Outcome, List<SpawnedTableObject> Created) Spawn(SpawnTableFactory factory,
        byte column, (int, int, int) position, (int X, int Z)[]? anchors = null, (int, int, int)? owner = null)
    {
        var created = new List<SpawnedTableObject>();
        var outcome = factory.SpawnTypeAtOwner(column, 1, position, anchors ?? Origin, created, owner);
        return (outcome, created);
    }

    [Fact]
    public void EmptyCellAndKindsWithoutConstructorCreateNothing()
    {
        var factory = new SpawnTableFactory(new[] { Record(0x10, kind: 0x5B, sound: 7) });
        Assert.Equal(SpawnAtOwnerOutcome.NoRecord, Spawn(factory, 0x11, (0, 0, 0)).Outcome); // :81-83
        var (outcome, created) = Spawn(factory, 0x10, (0, 0, 0)); // :337-345, case 0x5B: tmp = 0
        Assert.Equal(SpawnAtOwnerOutcome.Rejected, outcome);
        Assert.Empty(created);
    }

    [Fact]
    public void DistanceGateMeasuresTheObjectAgainstEachViewAnchorWithZeroHeight()
    {
        // gSpawnObjectFromTable.c:299-313: the cell has neither bit 0 nor bit 2, so some anchor
        // (x, 0, z) must lie within gVectorLength3D 0x1FFFF; the object's own y enters the length.
        var factory = new SpawnTableFactory(new[] { Record(0x20, sound: 5) });
        Assert.Equal(0, factory.GetCellFlags(1, 0x20) & 5);
        Assert.Equal(SpawnAtOwnerOutcome.Created, Spawn(factory, 0x20, (0x1FFFF, 0, 0)).Outcome);
        Assert.Equal(SpawnAtOwnerOutcome.Rejected, Spawn(factory, 0x20, (0x20000, 0, 0)).Outcome);
        Assert.Equal(SpawnAtOwnerOutcome.Rejected, Spawn(factory, 0x20, (0, 0x20000, 0)).Outcome);
        // gPlayerCount = 2: the second view's anchor alone admits the object.
        Assert.Equal(SpawnAtOwnerOutcome.Created,
            Spawn(factory, 0x20, (0x40000, 0, 0), new[] { (0, 0), (0x40000, 0x100) }).Outcome);
        // Bit 0 of the cell (gAttachPartEffect.c:239-241 sets it) skips the gate.
        factory.SetCellFlags(1, 0x20, 1);
        Assert.Equal(SpawnAtOwnerOutcome.Created, Spawn(factory, 0x20, (0x40000, 0, 0)).Outcome);
    }

    [Fact]
    public void MarkedCellIsDeferredAndOnlyAnOwnedRequestInRangeIsStreamed()
    {
        // gMarkSpawnRecordChains marks a kind-0x57 record whose +0x20 word is 0 with bit 2.
        var factory = new SpawnTableFactory(new[] { Record(0x30, kind: 0x57, unk20: 0, sound: 9) });
        Assert.Equal(4, factory.GetCellFlags(1, 0x30) & 5);
        // gSpawnTypeAtOwner.c:84-87: without an owner nothing is created, not even in range.
        var (outcome, created) = Spawn(factory, 0x30, (0, 0, 0));
        Assert.Equal(SpawnAtOwnerOutcome.Deferred, outcome);
        Assert.Empty(created);
        // :88-90 parks the owner's request; the frame's gStreamDeferredSpawns instantiates it only
        // while the owner is within range of a view anchor.
        Assert.Equal(SpawnAtOwnerOutcome.Deferred, Spawn(factory, 0x30, (0, 0, 0), owner: (0x30000, 0, 0)).Outcome);
        (outcome, created) = Spawn(factory, 0x30, (0, 0, 0), owner: (0x100, 0, 0));
        Assert.Equal(SpawnAtOwnerOutcome.Streamed, outcome);
        Assert.Equal(9, Assert.Single(created).SoundId);
        // gAttachNearPlayerEffect.c:238-240 clears bit 2 first: the plain path then creates it.
        factory.SetCellFlags(1, 0x30, (ushort)(factory.GetCellFlags(1, 0x30) & ~4));
        Assert.Equal(SpawnAtOwnerOutcome.Created, Spawn(factory, 0x30, (0, 0, 0)).Outcome);
    }

    [Fact]
    public void ChildChainSpawnsAfterTheParentUntilAStopCondition()
    {
        // :486-502: child +0x15 recursively, parent first; +0x24 != 0, child 0 or flags 0x800 stop.
        var factory = new SpawnTableFactory(new[]
        {
            Record(0x40, child: 0x41, sound: 1),
            Record(0x41, child: 0x42, sound: 2),
            Record(0x42, child: 0x43, sound: 3, unk24: 1),
            Record(0x43, sound: 4),
            Record(0x50, child: 0x51, sound: 5, flags32: 0x800),
            Record(0x51, sound: 6),
            Record(0x60, child: 0x61, sound: 7),
            Record(0x61, sound: 8),
        });
        var (outcome, created) = Spawn(factory, 0x40, (0, 0, 0));
        Assert.Equal(SpawnAtOwnerOutcome.Created, outcome);
        Assert.Equal(new[] { (0x40, 1, 0), (0x41, 2, 1), (0x42, 3, 2) },
            created.Select(c => ((int)c.Type, (int)c.SoundId, c.Depth)).ToArray());
        Assert.Equal(new byte[] { 5 }, Spawn(factory, 0x50, (0, 0, 0)).Created.Select(c => c.SoundId));
        // The child passes its own cell's gate: out of range only the bit-0 parent survives.
        factory.SetCellFlags(1, 0x60, 1);
        Assert.Equal(new byte[] { 7 }, Spawn(factory, 0x60, (0x40000, 0, 0)).Created.Select(c => c.SoundId));
        Assert.Equal(new byte[] { 7, 8 }, Spawn(factory, 0x60, (0, 0, 0)).Created.Select(c => c.SoundId));
    }

    [Fact]
    public void SharedRangeHelper_MatchesInclusiveBoundaryAndGroundHeightZero()
    {
        var anchors = new[] { (10_000, 20_000) };
        Assert.True(SpawnTableFactory.IsInPlayerRange((10_000 + SpawnTableFactory.PlayerRange, 0, 20_000), anchors));
        Assert.False(SpawnTableFactory.IsInPlayerRange((10_000 + SpawnTableFactory.PlayerRange + 1, 0, 20_000), anchors));
        Assert.True(SpawnTableFactory.IsInPlayerRange((10_000, SpawnTableFactory.PlayerRange, 20_000), anchors));
        Assert.False(SpawnTableFactory.IsInPlayerRange((10_000, SpawnTableFactory.PlayerRange + 1, 20_000), anchors));
        Assert.Equal(
            SpawnTableFactory.IsInPlayerRange((10_000 + 92_000, 0, 20_000 + 92_000), anchors),
            DeferredSpawnStreaming.IsInRange((10_000 + 92_000, 0, 20_000 + 92_000), anchors));
    }
}
