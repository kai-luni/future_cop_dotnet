using System.Buffers.Binary;
using FutureCop.Assets;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Replays tests/host/terrain_surface_harness.c against LevelGround.Sample
/// (gSampleTileHeight, 0x80067480) and LevelGround.PlacementHeight
/// (gQuerySurfaceHeight, 0x80067684). Both use the production TerrainTables.
/// </summary>
public sealed class TerrainSurfaceParityTests
{
    private const int Aim = 0x3FFF;
    private const int MapX = 3;
    private const int MapZ = 3;
    private const int DescriptorTable = 0x3CC;
    private const int DescriptorList = 0x5D0;

    [Fact]
    public void SampleMode1AcceptsSumStartingAt65536()
    {
        var ramp = RampSection();
        AssertSample(ramp, 0, 32768, 32768, 10176);
        AssertSample(ramp, 0, 32768, 32767, null);
        AssertSample(ramp, 0, 65535, 65535, 13821);
        AssertSample(ramp, 0, 1, 65535, 13055);
    }

    [Fact]
    public void SampleMode0AcceptsSumThrough65536IncludingZeroHeight()
    {
        var ramp = RampSection();
        AssertSample(ramp, 1, 0, 0, 0);
        AssertSample(ramp, 1, 32768, 32768, 3648);
        AssertSample(ramp, 1, 32768, 32769, null);
        AssertSample(ramp, 1, 65535, 65535, null);
    }

    [Fact]
    public void SampleMode2AcceptsYAtLeastX()
    {
        var ramp = RampSection();
        AssertSample(ramp, 6, 4096, 4096, 1629);
        AssertSample(ramp, 6, 4096, 4095, null);
        AssertSample(ramp, 6, 0, 65535, 13055);
    }

    [Fact]
    public void SampleMode3AcceptsXAtLeastY()
    {
        var ramp = RampSection();
        AssertSample(ramp, 7, 4096, 4096, 99);
        AssertSample(ramp, 7, 4095, 4096, null);
        AssertSample(ramp, 7, 65535, 0, 766);
    }

    [Fact]
    public void SampleQuadInterpolatesEachSurfaceWithItsOwnCorners()
    {
        var ramp = RampSection();
        AssertSample(ramp, 60, 0, 0, 256);
        AssertSample(ramp, 60, 32768, 32768, 7040);
        AssertSample(ramp, 61, 0, 0, 512);
        AssertSample(ramp, 63, 65535, 65535, 14333);
    }

    [Fact]
    public void PlacementHeightRejectsRankMinusThree()
    {
        AssertPlacement(HarnessMap(1), Aim, Aim, -3, null);
    }

    [Fact]
    public void PlacementHeightRejectsOutsideMapButAcceptsOneStepInside()
    {
        var map = HarnessMap(1);
        const int lastRow = (MapZ - 1) << 17;
        const int lastColumn = (MapX - 1) << 17;
        AssertPlacement(map, 0, -1, -1, null);
        AssertPlacement(map, 0, lastRow, -1, null);
        AssertPlacement(map, -1, 0, -1, null);
        AssertPlacement(map, lastColumn, 0, -1, null);

        int? inside = LevelGround.PlacementHeight(map, 0, lastRow - 1, -1);
        Assert.True(inside.HasValue && inside.Value != 0,
            "LevelGround.PlacementHeight must return a nonzero hit one step inside the last row.");
    }

    [Fact]
    public void PlacementHeightRanksAgreeForOneSurface()
    {
        var map = HarnessMap(6);
        AssertPlacement(map, Aim, Aim, -1, -14078);
        AssertPlacement(map, Aim, Aim, -2, -14078);
        AssertPlacement(map, Aim, Aim, 0, -14078);
    }

    [Fact]
    public void PlacementHeightSortsTwoSurfacesInEitherDescriptorOrder()
    {
        var forward = HarnessMap(6, 7);
        var reversed = HarnessMap(7, 6);
        foreach (var map in new[] { forward, reversed })
        {
            AssertPlacement(map, Aim, Aim, -2, -14078);
            AssertPlacement(map, Aim, Aim, 0, -14078);
            AssertPlacement(map, Aim, Aim, -1, -14075);
            AssertPlacement(map, Aim, Aim, 1, -14075);
        }
    }

    [Fact]
    public void PlacementHeightRejectsEmptySubtile()
    {
        const int aimedTile = 1 * 16 + 1;
        var map = HarnessMap(1);
        BinaryPrimitives.WriteUInt16LittleEndian(map.Section(0)!.Data.AsSpan(DescriptorTable + 2 * aimedTile), 0);
        AssertPlacement(map, Aim, Aim, -1, null);
    }

    [Fact]
    public void PlacementHeightRejectsOutOfRangeType()
    {
        AssertPlacement(HarnessMap(0x47), Aim, Aim, -1, null);
    }

    [Fact]
    public void PlacementHeightRejectsWhenAllSamplesMiss()
    {
        // Type 1 has mode 0, which rejects the sum of the two fractions at Aim.
        AssertPlacement(HarnessMap(1), Aim, Aim, -1, null);
    }

    [Fact]
    public void PlacementHeightKeepsAZeroHeightHit()
    {
        // The same mode-0 origin sample as in the harness, this time through the query.
        var map = HarnessMap(1);
        FillRamp(map.Section(0)!.Data);
        AssertPlacement(map, 0, 0, -1, 0);
    }

    private static void AssertSample(LevelSection ramp, int type, int x, int y, int? expected)
    {
        bool hit = LevelGround.Sample(ramp, 0, type, x, y, out int height);
        string sample = $"LevelGround.Sample type {type} at ({x}, {y})";
        if (expected.HasValue)
        {
            Assert.True(hit, $"{sample}: expected a hit.");
            Assert.True(height == expected.Value, $"{sample}: expected height {expected}, got {height}.");
        }
        else
        {
            // A managed miss has no meaningful out value, unlike the C caller's sentinel.
            Assert.False(hit, $"{sample}: expected a miss, got height {height}.");
        }
    }

    private static void AssertPlacement(LevelMap map, int x, int z, int rank, int? expected)
    {
        int? actual = LevelGround.PlacementHeight(map, x, z, rank);
        Assert.True(actual == expected,
            $"LevelGround.PlacementHeight at ({x}, {z}), rank {rank}: " +
            $"expected {expected?.ToString() ?? "null"}, got {actual?.ToString() ?? "null"}.");
    }

    private static LevelSection RampSection()
    {
        var section = HarnessMap().Section(0)!;
        FillRamp(section.Data);
        return section;
    }

    private static void FillRamp(byte[] section)
    {
        for (int i = 0; i < 64; i++)
            section[0x0C + i] = (byte)i;
    }

    private static LevelMap HarnessMap(params int[] types)
    {
        // D_8009F80C: GRDB grid words are zero, so every cell selects section 0.
        var grid = new byte[0x30 + MapZ * MapX * 4];
        Write32(grid, 0, ChunkReader.TagValue("GRDB"));
        Write32(grid, 4, (uint)grid.Length);
        Write32(grid, 0x10, MapZ);
        Write32(grid, 0x14, MapX);

        // D_8009F808: one block with the harness's irregular fill (read as signed height bytes).
        var block = new byte[0x200 * 4];
        for (int i = 0; i < block.Length; i++)
        {
            uint value = unchecked((uint)i * 0x9E3779B9u + 0x5A5A5A5Au);
            block[i] = unchecked((byte)(value ^ (value >> 13)));
        }

        // The managed loader needs a Sect header; these metadata words do not change the samples.
        Write32(block, 0, ChunkReader.TagValue("Sect"));
        Write32(block, 4, (uint)block.Length);
        Write32(block, 8, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(0x3CA), (ushort)types.Length);

        // All 256 subtiles use byte offset 0 within the descriptor list.
        for (int tile = 0; tile < 0x100; tile++)
            BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(DescriptorTable + 2 * tile), (ushort)types.Length);
        for (int i = 0; i < types.Length; i++)
            Write32(block, DescriptorList + 4 * i, (uint)types[i] << 15);

        using var mission = new MemoryStream();
        WriteResource(mission, "Cptc", grid);
        WriteResource(mission, "Ctil", block);
        return LevelMap.FromBytes(mission.ToArray());
    }

    private static void WriteResource(Stream mission, string type, byte[] payload)
    {
        // One streamed SHDR/SDAT pair, with resource id 0.
        var framing = new byte[64 + 20];
        Write32(framing, 0, ChunkReader.TagValue("SHOC"));
        Write32(framing, 4, 64);
        Write32(framing, 16, ChunkReader.TagValue("SHDR"));
        Write32(framing, 24, ChunkReader.TagValue(type));
        Write32(framing, 32, (uint)payload.Length);
        Write32(framing, 64, ChunkReader.TagValue("SHOC"));
        Write32(framing, 68, (uint)(payload.Length + 20));
        Write32(framing, 80, ChunkReader.TagValue("SDAT"));
        mission.Write(framing);
        mission.Write(payload);
    }

    private static void Write32(byte[] data, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), value);
}
