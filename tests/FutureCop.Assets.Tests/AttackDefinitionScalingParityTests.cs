using System.Buffers.Binary;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 169: the two independent signed Q12 conversions of an attack definition entry, read through
/// the public <see cref="AttackDefinitionLoader.LoadFromMission"/> from a synthetic tACT chunk of
/// type 0x62.
/// </summary>
/// <remarks>
/// func_80060838 (gLoadAttackDefinition, src/game/memory-resources/gLoadAttackDefinition.c:74-84)
/// copies 0x20 bytes of the chunk payload into the next D_800A2300 slot and scales the two s16
/// fields separately: <c>unk08 = (unk08 &lt;&lt; 12) / 218</c> and <c>unk0A = (unk0A &lt;&lt; 12) / 218</c>.
/// </remarks>
public sealed class AttackDefinitionScalingParityTests
{
    // Chunk words as LoadFromMission scans them: 'tACT' tag, length, id, then the type byte.
    private const uint TactTag = 0x74414354;

    // The 0x20-byte entry window ends at chunk +0x3C; 0x40 also keeps the chunk word-aligned.
    private const int ChunkLength = 0x40;

    private const int EntryOffset = 0x1C;

    private const int KeyOffset = EntryOffset + 0x00;
    private const int W08Offset = EntryOffset + 0x08;   // chunk +0x24
    private const int W0AOffset = EntryOffset + 0x0A;   // chunk +0x26

    private const byte DefinitionKey = 0x5A;

    private static byte[] DefinitionChunk(short w08, short w0A)
    {
        var chunk = new byte[ChunkLength];
        BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(0x00), TactTag);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(0x04), (uint)ChunkLength);
        BinaryPrimitives.WriteUInt32LittleEndian(chunk.AsSpan(0x08), 0x169u);
        chunk[0x0C] = 0x62;
        chunk[KeyOffset] = DefinitionKey;
        BinaryPrimitives.WriteInt16LittleEndian(chunk.AsSpan(W08Offset), w08);
        BinaryPrimitives.WriteInt16LittleEndian(chunk.AsSpan(W0AOffset), w0A);
        return chunk;
    }

    private static AttackDefinition LoadSingleEntry(short w08, short w0A)
    {
        AttackDefinitionTable table = AttackDefinitionLoader.LoadFromMission(DefinitionChunk(w08, w0A));
        Assert.Equal(1, table.Count);
        AttackDefinition entry = Assert.Single(table.Entries);
        Assert.Equal(DefinitionKey, entry.Key);
        return entry;
    }

    // tests/host/leaf_runtime_harness.c:2183-2199 (@leaf 80060838): 218 -> 4096 and 109 -> 2048.
    // 218 << 12 = 892928 = 4096 * 218; 109 << 12 = 446464 = 2048 * 218.
    [Fact]
    public void PositiveInputsScaleIndependently()
    {
        AttackDefinition entry = LoadSingleEntry(218, 109);

        Assert.Equal(4096, entry.W08);
        Assert.Equal(2048, entry.W0A);
    }

    // The PS1-target unit divides toward zero (also verified with a scratch QEMU leaf case).
    // -409600 = -(1878 * 218 + 196) -> -1878; -888832 = -(4077 * 218 + 46) -> -4077.
    [Fact]
    public void NegativeNonMultiplesTruncateTowardZero()
    {
        AttackDefinition entry = LoadSingleEntry(-100, -217);

        Assert.Equal(-1878, entry.W08);
        Assert.Equal(-4077, entry.W0A);
    }
}
