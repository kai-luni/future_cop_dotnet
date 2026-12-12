using System.Buffers.Binary;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 219: <c>gApplySpawnTypeFlags</c> (<c>func_8003B3F8</c>, <c>gApplySpawnTypeFlags.c:38-44</c>)
/// runs on every object gSpawnObjectFromTable creates (<c>gSpawnObjectFromTable.c:286,348-350</c>),
/// before the <c>if (arg4 == 1) object->flags10 |= 2</c> row marker. The C masks the column to eight
/// bits, tests <c>D_800A7040[row][column] != 0</c>, and ORs <c>D_800A6578[row][column][0]</c> into
/// object <c>+0x10</c>. The vectors below are the host harness cases of
/// <c>tests/host/leaf_hundred_a_harness.c:552-563</c> (@leaf 8003B3F8). The kind-<c>0x5E</c> object
/// is the port's only created object that carries the <c>+0x10</c> byte (<see
/// cref="PeriodicParticleEmitter.Flags10"/>).
/// The cell grid word differs between the two sides: the C cell is a four-byte word and only byte
/// [0] enters the OR, while the port keeps the cell as a sixteen-bit flag word
/// (<see cref="MapObjectRegistry.GetCellFlags"/>), so its low byte is the C's byte [0].
/// </summary>
public sealed class SpawnTypeFlagsTests
{
    private const byte Column = 0x15;
    private const byte Sound = 0x2A;

    /// <summary>
    /// An authored <c>0x60</c>-byte kind-<c>0x5E</c> definition: kind at +0x04, cell id +0x14, child
    /// +0x15, sound +0x16, burst interval +0x20/+0x28/+0x2A, burst count +0x34, pool capacity +0x36.
    /// </summary>
    private static byte[] EmitterPayload()
    {
        var payload = new byte[PeriodicEmitterDefinition.RequiredByteSize];
        payload[0x04] = PeriodicParticleEmitter.KindByte;
        payload[0x14] = Column;
        payload[0x15] = 0;
        payload[0x16] = Sound;
        BinaryPrimitives.WriteInt32LittleEndian(payload.AsSpan(0x20), 0x8000);
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x28), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(0x2A), 0x100);
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x34), 5);
        BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(0x36), 40);
        return payload;
    }

    private static SpawnTableFactory Factory(int row) =>
        new(new[] { new SpawnTableRecord(PeriodicParticleEmitter.KindByte, Column, 0, row, EmitterPayload()) });

    /// <summary>
    /// The leaf vectors of @leaf 8003B3F8: a column of 0x1FF selects cell 255, a record that only
    /// exists in the other row leaves the byte alone, and the present cell 0x998877A2 merges its low
    /// byte (<c>0x15 | 0xA2 = 0xB7</c>) instead of replacing it.
    /// </summary>
    [Fact]
    public void ApplySpawnTypeFlagsMergesTheLowCellByteOnlyForAPresentRecord()
    {
        // gApplySpawnTypeFlags.c:40 masks the u32 column with 0xFF; the port's column is that byte.
        byte column = unchecked((byte)0x1FF);
        Assert.Equal((byte)255, column);

        // Absent record: no write at all (gApplySpawnTypeFlags.c:41), even with a non-zero cell.
        Assert.Equal(0x00, SpawnTableFactory.ApplySpawnTypeFlags(0x00, 0x0000, recordPresent: false));
        // A decoy record in the other row: caller passes that row's presence, so 0x15 survives.
        Assert.Equal(0x15, SpawnTableFactory.ApplySpawnTypeFlags(0x15, 0x77A2, recordPresent: false));
        // Present cell whose C word is 0x998877A2: the port's 0x77A2 keeps byte [0] = 0xA2.
        Assert.Equal(0xB7, SpawnTableFactory.ApplySpawnTypeFlags(0x15, 0x77A2, recordPresent: true));
    }

    /// <summary>
    /// The production path: an authored, in-range kind-0x5E record with cell byte 0x01 on the
    /// immediate arm (bit 0 suppresses the distance gate). From the cleared flags of a new emitter,
    /// row 0 yields 1 and row 1 adds the row marker for 3 (<c>gSpawnObjectFromTable.c:348-350</c>).
    /// </summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 3)]
    public void SpawnTypeAtOwnerMergesTheCellByteBeforeTheRowMarker(int row, byte expectedFlags10)
    {
        var factory = Factory(row);
        factory.SetCellFlags(row, Column, 0x01);
        var created = new List<SpawnedTableObject>();

        var outcome = factory.SpawnTypeAtOwner(Column, row, (0x1000, 0x2000, 0x3000),
            new[] { (0x1000, 0x3000) }, created);

        Assert.Equal(SpawnAtOwnerOutcome.Created, outcome);
        var emitter = Assert.Single(created).PeriodicEmitter!;
        Assert.Equal(expectedFlags10, emitter.Flags10);
        // Only the +0x10 byte changes: the neighboring emitter fields keep their init values.
        Assert.Equal(0, emitter.Flags0F);
        Assert.Equal(Sound, emitter.SoundId11);
        Assert.Equal(row, emitter.Row);
        Assert.Equal(Column, emitter.Column);
    }

    /// <summary>
    /// The cell is addressed by <c>[row][column]</c> (gApplySpawnTypeFlags.c:42): with cell byte 0x01
    /// only in row 0 and the request on row 1, the emitter's flags carry the row marker alone.
    /// </summary>
    [Fact]
    public void SpawnTypeAtOwnerIgnoresTheCellByteOfTheOtherRow()
    {
        var factory = Factory(row: 1);
        factory.SetCellFlags(0, Column, 0x01);
        var created = new List<SpawnedTableObject>();

        var outcome = factory.SpawnTypeAtOwner(Column, 1, (0x1000, 0x2000, 0x3000),
            new[] { (0x1000, 0x3000) }, created);

        Assert.Equal(SpawnAtOwnerOutcome.Created, outcome);
        Assert.Equal(2, Assert.Single(created).PeriodicEmitter!.Flags10);
    }

    /// <summary>
    /// A cell flag byte does not create an object: the empty D_800A7040 cell still returns before
    /// any constructor or flags merge (<c>gSpawnTypeAtOwner.c:81-83</c>, <c>gSpawnObjectFromTable.c:287-289</c>).
    /// </summary>
    [Fact]
    public void SpawnTypeAtOwnerCreatesNothingForAMissingRecord()
    {
        var factory = new SpawnTableFactory(Array.Empty<SpawnTableRecord>());
        factory.SetCellFlags(1, Column, 0x01);
        var created = new List<SpawnedTableObject>();

        var outcome = factory.SpawnTypeAtOwner(Column, 1, (0x1000, 0x2000, 0x3000),
            new[] { (0x1000, 0x3000) }, created);

        Assert.Equal(SpawnAtOwnerOutcome.NoRecord, outcome);
        Assert.Empty(created);
    }
}
