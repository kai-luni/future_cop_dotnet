using System.Globalization;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class ModelPartContactTests
{
    [Fact]
    public void CoarsePassingContactOnlyDispatchesForOverlappingParts()
    {
        var targetModel = ReadModel(3, 2, new short[][] {
            Aggregate(), Aggregate(), new short[8],
            Box(-20, 0), Box(6, 0), new short[8],
        });
        var shotModel = ReadModel(2, 3, new short[][] {
            Aggregate(), Aggregate(), Box(-10, 0), Box(-12, 0), Box(0, -20), Box(0, 2),
        });
        Assert.Equal((2, 48), (targetModel.CollisionPartCount, targetModel.CollisionPartStride));
        Assert.Equal((3, 32), (shotModel.CollisionPartCount, shotModel.CollisionPartStride));
        int[] shotBasis = { 0, 0, -65536, 0, 65536, 0, 65536, 0, 0 };

        foreach (string row in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "golden", "model-part-contact.vectors")))
        {
            if (row.StartsWith('#') || row.Length == 0) continue;
            var fields = row.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int x = int.Parse(fields[0], CultureInfo.InvariantCulture);
            uint mask = uint.Parse(fields[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            bool hit = mask != 0;
            var world = new EntityWorld();
            var target = new Target { Coord = CollisionCoord.FromModel(0, 0, 0, targetModel, frame: 1) };
            world.Spawn(target);
            world.CullActive(0, 0);
            var shotCoord = CollisionCoord.FromModel(x, 0, 0, shotModel, frame: 1, basis: shotBasis);
            var shot = new ProjectileContact(1, 1, 0, x, 0);

            Assert.True(EntityPairCollision.ReachesPartTest(target.Coord.Value, shotCoord));
            LevelScene.DeliverShotContact(world, shot, shotCoord);

            Assert.True(target.Contacts == (hit ? 1 : 0), $"x={x}: target received {target.Contacts} message 11 callbacks");
            Assert.Equal(hit, shot.Health < 0);
            Assert.Equal(hit, shot.RuntimeId > 0);
            Assert.Equal(mask, EntityPairCollision.PartHitMask(target.Coord.Value, shotCoord));
        }
    }

    private static short[] Aggregate() => new short[] { 0, 0, 0, 32, 32, 32, 32, 32 };
    private static short[] Box(short x, short z) => new short[] { x, 0, z, 1, 1, 1, 0, 0 };

    private static Model ReadModel(int frames, int parts, short[][] boxes)
    {
        // Raw Cobj with just enough 4DGI and 3DBB for the production reader. The on-disc
        // stride is deliberately unusable: relocation derives it from 4DGI +0x0C.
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

    private sealed class Target : LiveEntity
    {
        public int Contacts { get; private set; }
        public override int RecordId => 2;
        public override int DispatchType => 5;
        public override (int X, int Z) GroundPosition => (0, 0);

        public override int HandleMessage(int message, EntityWorld world, object? data)
        {
            if (message == 11)
            {
                Assert.IsType<ProjectileContact>(data);
                Contacts++;
            }
            return 1;
        }
    }
}
