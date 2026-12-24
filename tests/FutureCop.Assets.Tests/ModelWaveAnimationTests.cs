using FutureCop.Assets;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class ModelWaveAnimationTests
{
    [Fact]
    public void HostWaveVectorsFoldWrapAndKeepCanariesAndEntryPointer()
    {
        static Model Make(int count, byte[] entries, int polygonCount)
        {
            var m = new Model { WaveAnimation = new ModelWaveAnimation(count, entries) };
            for (int i = 0; i < polygonCount; i++)
                m.Polygons.Add(new Polygon(0xA5, 0xA5, 0xA5A5, 0xA5, 0xA5, 0xA5, 0xA5,
                    0xA5, 0xA5, 0xA5, 0xA5));
            return m;
        }
        var head = Make(2, new byte[] { 1, 1, 10, 45, 100, 29, 4, 139,
            0, 1, 1, 2, 3, 4, 5, 6 }, 2);
        var tail = Make(1, new byte[] { 0, 2, 21, 77, 99, 40, 92, 99 }, 1);
        var absent = Make(0, Array.Empty<byte>(), 1);
        absent.WaveAnimation = null;
        var untouched = head.Polygons[0];
        var headOriginal = head.Polygons[1];
        var tailOriginal = tail.Polygons[0];
        var set = new ModelWaveAnimationSet(new[] { tail, head, absent });
        set.Advance(1024);
        Assert.Equal((20, 25, 120), Colour(head.Polygons[1]));
        Assert.Equal((40, 92, 99), Colour(tail.Polygons[0]));
        Assert.Equal(untouched, head.Polygons[0]);
        Assert.Equal(headOriginal with { V1 = 20, V2 = 25, V3 = 120 }, head.Polygons[1]);
        Assert.Equal(tailOriginal with { V1 = 40, V2 = 92, V3 = 99 }, tail.Polygons[0]);
        Assert.Equal(untouched, absent.Polygons[0]);
        set.Advance(1024);
        Assert.Equal((20, 25, 120), Colour(head.Polygons[1]));
        set.Advance(4096);
        Assert.Equal((10, 45, 100), Colour(head.Polygons[1]));
        tail.WaveAnimation = new ModelWaveAnimation(0, tail.WaveAnimation!.Entries);
        tail.Polygons[0] = tailOriginal;
        set.Advance(1024);
        Assert.Equal(tailOriginal, tail.Polygons[0]);
    }

    [ConftFact]
    public void SceneClockPartitionsReachTheSameColour()
    {
        var one = new LevelScene(RetailMissions.Find("PA/CONFT.MIS")!);
        var two = new LevelScene(RetailMissions.Find("PA/CONFT.MIS")!);
        one.AdvanceSoloFrame(64, 0, 0, AnalogPad.Digital);
        two.AdvanceSoloFrame(32, 0, 0, AnalogPad.Digital);
        two.AdvanceSoloFrame(32, 0, 0, AnalogPad.Digital);
        foreach (int id in new[] { 51, 52 })
        {
            Assert.Equal((192, 65, 192), Colour(one.ModelById(id)!.Polygons[4]));
            Assert.Equal(Colour(one.ModelById(id)!.Polygons[4]), Colour(two.ModelById(id)!.Polygons[4]));
        }
        two.AdvanceSoloFrame(0, 0, 0, AnalogPad.Digital);
        Assert.Equal((192, 65, 192), Colour(two.ModelById(51)!.Polygons[4]));
    }

    private sealed class ObservedParts : IReadOnlyList<Polygon>
    {
        private readonly IReadOnlyList<Polygon> _inner;
        private readonly Dictionary<int, Polygon> _reads;
        public ObservedParts(IReadOnlyList<Polygon> inner, Dictionary<int, Polygon> reads)
        {
            _inner = inner;
            _reads = reads;
        }
        public int Count => _inner.Count;
        public Polygon this[int index]
        {
            get
            {
                var value = _inner[index];
                _reads[index] = value;
                return value;
            }
        }
        public IEnumerator<Polygon> GetEnumerator() => _inner.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static (int, int, int) Colour(Polygon p) => (p.V1, p.V2, p.V3);

    [ConftFact]
    public void ConftWaveUsesTheSceneClockForBothLiveModelParts()
    {
        var scene = new LevelScene(RetailMissions.Find("PA/CONFT.MIS")!);
        var models = new[] { scene.ModelById(51)!, scene.ModelById(52)! };
        var fromFile = new MisFile(RetailMissions.Find("PA/CONFT.MIS")!);
        foreach (int id in new[] { 51, 52 })
        {
            var wave = Assert.IsType<ModelWaveAnimation>(fromFile.Models.Single(m => m.Id == id).WaveAnimation);
            Assert.Equal(1, wave.Count);
            Assert.Equal(new byte[] { 4, 16, 128, 128, 128, 255, 0, 255 }, wave.Entries);
        }
        Assert.Equal(new[] { 0x16EDC4, 0x16F214 }, models.Select(m => m.RecordOffset));
        var original = models.Select(m => m.Polygons.ToArray()).ToArray();
        foreach (var model in models)
        {
            Assert.Equal(8, model.Polygons[4].PrimitiveType);
            Assert.Equal(34, model.Polygons[4].V0);
        }

        foreach (var (delta, expected) in new[]
        {
            (0, (128, 128, 128)), (64, (192, 65, 192)),
            (64, (255, 2, 255)), (128, (128, 128, 128)),
        })
        {
            scene.AdvanceSoloFrame(delta, 0, 0, AnalogPad.Digital);
            for (int i = 0; i < models.Length; i++)
            {
                // Observe the live list read by the production walk. Type 8 is intentionally
                // skipped by PartPrep until the separate disc-submission work is implemented.
                var reads = new Dictionary<int, Polygon>();
                var parts = new ObservedParts(models[i].Polygons, reads);
                var vertices = Enumerable.Repeat(new ScreenVertex(0, 100, 0xC0), 256).ToArray();
                _ = ModelRender.WalkTextured(parts, vertices, new short[256], 0xFF, 0);
                var p = reads[4];
                Assert.Equal(models[i].Polygons[4], p);
                Assert.Equal(expected, ((int)p.V1, (int)p.V2, (int)p.V3));
                Assert.Equal(original[i][4].V0, p.V0);
                Assert.Equal((original[i][4].N0, original[i][4].N1, original[i][4].N2, original[i][4].N3),
                    (p.N0, p.N1, p.N2, p.N3));
                Assert.Equal(original[i][3], models[i].Polygons[3]);
                Assert.Equal(original[i][5], models[i].Polygons[5]);
            }
        }
    }
}
