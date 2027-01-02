using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// func_8006943C gClampToWorldBounds (src/game/gameplay-ai/gClampToWorldBounds.c:42) ported as
/// MechWalker.ClampToWorld. Inputs and expectations come from the leaf_more fixture
/// tests/host/leaf_more_harness.c:test_map, marker @leaf 8006943C, which sets
/// D_800A2950 = { 0x10000, 0x50000, -0x30000, 0x70000 }. The port reads the same four words from
/// MapHeader.WorldClipRect, so the map is a minimal synthetic mission whose GRDB header yields
/// exactly that clip rectangle through the func_80063DC8 arithmetic of the parser.
/// </summary>
public class ClampToWorldBoundsParityTests
{
    private const int Margin = 0x800;

    /// <summary>
    /// A streamed mission carrying one Cptc record with only a GRDB header: width 3, height 4,
    /// border 0 and origin (0x10000, -0x30000) produce WorldClipRect { 0x10000, 0x50000,
    /// -0x30000, 0x70000 }. No section is loaded; every position used below probes a cell
    /// outside the grid, so the ground probe stays empty.
    /// </summary>
    private static LevelMap FixtureMap()
    {
        var cptc = new byte[0x30];
        void Put(byte[] buffer, int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset), value);
        Put(cptc, 0x00, (int)ChunkReader.TagValue("GRDB"));
        Put(cptc, 0x04, cptc.Length);
        Put(cptc, 0x0C, 0);            // header word +0x00, not read by the loader
        Put(cptc, 0x10, 3);            // +0x04: cells along z
        Put(cptc, 0x14, 4);            // +0x08: cells along x
        Put(cptc, 0x18, 0x10000);      // +0x0C: origin x (becomes localZ)
        Put(cptc, 0x1C, -0x30000);     // +0x10: origin y (becomes localX)
        Put(cptc, 0x20, 0);            // +0x14: not read
        Put(cptc, 0x24, 0);            // +0x18: border

        var mis = new byte[128];
        Put(mis, 0x00, (int)ChunkReader.TagValue("SHOC"));
        Put(mis, 0x04, 60);            // header length; the SDAT packet starts at 60
        Put(mis, 0x10, (int)ChunkReader.TagValue("SHDR"));
        Put(mis, 0x18, (int)ChunkReader.TagValue("Cptc"));
        Put(mis, 0x1C, 1);             // resource id
        Put(mis, 0x20, cptc.Length);   // payload size
        Put(mis, 60, (int)ChunkReader.TagValue("SHOC"));
        Put(mis, 64, 20 + cptc.Length);
        Put(mis, 76, (int)ChunkReader.TagValue("SDAT"));
        cptc.CopyTo(mis, 80);

        var map = LevelMap.FromBytes(mis);
        Assert.Equal(new[] { 0x10000, 0x50000, -0x30000, 0x70000 }, map.Header.WorldClipRect.Take(4));
        Assert.Empty(map.Sections);
        return map;
    }

    private static MechBody Body(int x, int y, int z) => new() { X = x, Y = y, Z = z };

    // The C sequence mutates one vector; the port is exercised with the same words step by step.
    [Fact]
    public void LeafMoreCasesReturnTheSameWordsAndClampedValues()
    {
        var map = FixtureMap();
        var p = Body(-0x2f800, 123, 0x4f800);

        Assert.Equal(0, MechWalker.ClampToWorld(p, map));
        Assert.Equal((-0x2f800, 123, 0x4f800), (p.X, p.Y, p.Z));

        p.Z++;
        Assert.Equal(1, MechWalker.ClampToWorld(p, map));
        Assert.Equal(0x4f800, p.Z);

        p.X--;
        Assert.Equal(2, MechWalker.ClampToWorld(p, map));
        Assert.Equal(-0x2f800, p.X);

        (p.X, p.Z) = (0x70000, 0x10000);
        Assert.Equal(3, MechWalker.ClampToWorld(p, map));
        Assert.Equal((0x6f800, 123, 0x10800), (p.X, p.Y, p.Z));
    }

    // The harness only reaches the high z and low x limits; the other two edges and both
    // margins come straight from the C comparisons.
    [Fact]
    public void LowZAndHighXClampToTheOppositeLimits()
    {
        var map = FixtureMap();
        var p = Body(0, 0, 0x10000);
        Assert.Equal(1, MechWalker.ClampToWorld(p, map));
        Assert.Equal(0x10000 + Margin, p.Z);

        p.X = 0x70000;
        Assert.Equal(2, MechWalker.ClampToWorld(p, map));
        Assert.Equal(0x70000 - Margin, p.X);
    }

    // func_80053A74 / func_800549F0 call the clamp right after adding the velocity to the
    // position and drop the return value; the hover tick (MechWalker.cs:661) does the same.
    // Y is rewritten from the ground probe afterwards, so it is only checked to stay at the
    // probe height here; the static case above carries the Y-preservation.
    [Fact]
    public void HoverTickClampsThePositionAfterAddingVelocity()
    {
        var world = new MechWorld(FixtureMap());
        var body = new MechBody
        {
            X = 0x6f800 - 0x100, Y = 0, Z = 0x4f800 - 0x100,
            MotionX = 0x40000,   // +0x400 per tick: past the x limit
            MotionZ = 0x40000,   // +0x400 per tick: past the z limit
        };
        body.Track.Clips = new AnimationClip[1];
        body.Track.ClipIndex = 0;

        MechWalker.Tick(body, world, 1, 0);

        Assert.Equal((0x6f800, 0x4f800), (body.X, body.Z));
        Assert.Equal(0, body.Y);
    }
}
