using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class GroundObjectQueryTests
{
    private sealed class StubSurface : IGroundSurface
    {
        public int X { get; init; }
        public int Z { get; init; }
        public int Yaw() => 0;
    }

    private static Model ReadReal3DbbModel(int frames, int parts, params short[][] boxes)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        writer.Write(ChunkReader.TagValue("Cobj"));
        writer.Write(new byte[52]);
        writer.Write(ChunkReader.TagValue("4DGI"));
        writer.Write(16);
        writer.Write(0);
        writer.Write(0x08000000 | frames);
        writer.Write(ChunkReader.TagValue("3DBB"));
        writer.Write(16 + boxes.Length * 16);
        writer.Write(parts);
        writer.Write(-1);
        foreach (var box in boxes)
            foreach (short value in box)
                writer.Write(value);

        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, bytes.ToArray());
            return Assert.Single(new MisFile(path).Models);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static GroundObjectEntry CreateEntry(IGroundSurface surface, Model model, byte id,
        uint flags = 0x20000000u, Vec3? radiusCenter = null, short radius = 16, int tx = 840, int ty = 151, int tz = -620)
    {
        var entry = new GroundObjectEntry(surface, model, id)
        {
            Flags = flags,
            RadiusCenter = radiusCenter ?? new Vec3(1000, 535, -300),
            Radius = radius,
            BoxIndex = 0,
        };
        entry.Matrix[0] = 0x10000;
        entry.Matrix[4] = 0x10000;
        entry.Matrix[8] = 0x10000;
        entry.Matrix[9] = tx;
        entry.Matrix[10] = ty;
        entry.Matrix[11] = tz;
        return entry;
    }

    [Fact]
    public void FlagClearAndExactRadiusMissAndLeaveOutputVectorUntouched()
    {
        // Mirrors leaf_ai_r4_harness.c:600 (@leaf 8006320C): flagless and exact-radius candidates miss.
        var model = ReadReal3DbbModel(2, 2,
            new short[] { 9, 16, 19, 1, 4, 1, 0, 0 }, new short[8],
            new short[] { 9, 60, 19, 1, 4, 1, 0, 0 }, new short[8]);
        var pos = new Vec3(1000, 535, -300);
        var normal = new Vec3(-11, -22, -33);

        var registry = new MapObjectRegistry();
        Assert.Null(registry.ProbeGroundObjects(pos, ref normal));
        Assert.Equal(new Vec3(-11, -22, -33), normal);

        var noFlag = CreateEntry(new StubSurface(), model, 40, flags: 0x10000000u);
        var exactRadius = CreateEntry(new StubSurface(), model, 41, radiusCenter: pos with { X = pos.X + 256 }, radius: 16);
        Assert.True(registry.RegisterGroundObject(noFlag));
        Assert.True(registry.RegisterGroundObject(exactRadius));

        Assert.Null(registry.ProbeGroundObjects(pos, ref normal));
        Assert.Equal(new Vec3(-11, -22, -33), normal);
    }

    [Fact]
    public void MultiBoxSkipsFirstBoxAndReturnsFirstHitWithRoundedHeightAndId()
    {
        // Strided 3DBB (2 frames per part -> stride 32): part 0 would match at height 512 but must be skipped.
        var multiModel = ReadReal3DbbModel(2, 4,
            new short[] { 9, 16, 19, 1, 4, 1, 0, 0 }, new short[8],
            new short[] { 5, 60, 19, 1, 4, 1, 0, 0 }, new short[8],
            new short[] { 9, 61, 19, 1, 4, 1, 0, 0 }, new short[8],
            new short[] { 9, 60, 19, 1, 4, 1, 0, 0 }, new short[8]);
        Assert.Equal((4, 32), (multiModel.CollisionPartCount, multiModel.CollisionPartStride));

        var secondModel = ReadReal3DbbModel(1, 1, new short[] { 9, 68, 19, 1, 12, 1, 0, 0 });
        var pos = new Vec3(1000, 535, -300);
        var normal = new Vec3(-11, -22, -33);

        var firstSurface = new StubSurface();
        var secondSurface = new StubSurface();
        var registry = new MapObjectRegistry();
        Assert.True(registry.RegisterGroundObject(CreateEntry(firstSurface, multiModel, 42)));
        Assert.True(registry.RegisterGroundObject(CreateEntry(secondSurface, secondModel, 43)));

        var hit = Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(pos, ref normal));
        Assert.Same(firstSurface, hit.Surface);
        Assert.Equal(1280, hit.Height);
        Assert.Equal((byte)42, hit.Id);
        Assert.Equal(new Vec3(0, 0x10000, 0), normal);

        // One unit below the vertical threshold misses and leaves normal untouched.
        var missNormal = new Vec3(-11, -22, -33);
        Assert.Null(registry.ProbeGroundObjects(pos with { Y = pos.Y - 1 }, ref missNormal));
        Assert.Equal(new Vec3(-11, -22, -33), missNormal);
    }

    [Fact]
    public void MultiBoxWithOnlyFirstBoxMatchingMissesBecauseFirstBoxIsSkipped()
    {
        var model = ReadReal3DbbModel(1, 2,
            new short[] { 9, 16, 19, 1, 4, 1, 0, 0 },
            new short[] { 5, 60, 19, 1, 4, 1, 0, 0 });
        var pos = new Vec3(1000, 535, -300);
        var normal = new Vec3(-11, -22, -33);

        var registry = new MapObjectRegistry();
        Assert.True(registry.RegisterGroundObject(CreateEntry(new StubSurface(), model, 44)));
        Assert.Null(registry.ProbeGroundObjects(pos, ref normal));
        Assert.Equal(new Vec3(-11, -22, -33), normal);
    }

    [Fact]
    public void SingleBoxModelTestsBoxZeroWithoutSkipping()
    {
        var model = ReadReal3DbbModel(1, 1, new short[] { 9, 16, 19, 1, 4, 1, 0, 0 });
        var pos = new Vec3(1000, 535, -300);
        var normal = new Vec3(-11, -22, -33);

        var surface = new StubSurface();
        var registry = new MapObjectRegistry();
        Assert.True(registry.RegisterGroundObject(CreateEntry(surface, model, 42)));

        var hit = Assert.IsType<GroundObjectHit>(registry.ProbeGroundObjects(pos, ref normal));
        Assert.Same(surface, hit.Surface);
        Assert.Equal(512, hit.Height);
        Assert.Equal((byte)42, hit.Id);
        Assert.Equal(new Vec3(0, 0x10000, 0), normal);
    }
}
