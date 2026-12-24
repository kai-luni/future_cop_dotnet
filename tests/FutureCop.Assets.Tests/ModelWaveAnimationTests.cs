using FutureCop.Assets;
using FutureCop.Game;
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
                // Observe the live list through WalkTextured (used by WireframeScene); this
                // checks the read, not disc submission. LevelScene.QueueModel uses its own walk
                // and handles type 8 separately.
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

    /// <summary>
    /// Todo 348 acceptance gap (i), shipped-scene census over all 15 retail archives. Every 3DAL
    /// wave model is attributed to a producer that can reach the live model walk:
    /// - the shipped weapon id 0x22 (action 5 in every mission) names the wave pair as its
    ///   projectile resource words, record +0x44/+0x50 = the aRSL slots 0/3 of its definition chunk
    ///   (func_8006A918:95-101); firing it spawns a kind-15 projectile carrying that model, which
    ///   QueueShotModels walks every frame the shot lives (next test);
    /// - CW/M2C and CW/OV also place wave models as static linked props (dispatch type 30 ->
    ///   gHandleLinkedPropEntity) and type-11 actors (-> gType11EntityHandler), func_8002AE54.
    /// The type-99 records that also name the wave models are weapon 0x22's own definition chunk
    /// (record id == its tACT section id); the retail entity dispatcher returns handler 0 for
    /// type 99 (func_8002AE54 default), so those records never spawn as scene entities.
    /// The dynamic half runs the production enabler set of MenuFlow (Csac spawner, mech movement,
    /// firing, which runs the Cact actor walk) for eight idle frames, each rendered through the
    /// production Render pass, and records the model ids QueueModel walked (LastPassModelIds).
    /// </summary>
    [RetailFact]
    public void ShippedSceneCensusAttributesEveryWaveModelToAProducer()
    {
        string disc = LevelTerrainTests.FindDisc()
            ?? throw new InvalidOperationException("Retail disc tree is absent");
        string[] files = Directory.EnumerateFiles(disc, "*", SearchOption.AllDirectories)
            .Where(path => string.Equals(Path.GetExtension(path), ".MIS", StringComparison.OrdinalIgnoreCase))
            .Select(path => Path.GetRelativePath(disc, path).Replace('\\', '/'))
            .OrderBy(path => path, StringComparer.Ordinal).ToArray();
        Assert.Equal(15, files.Length);

        int missionsWithWaves = 0, waveModels = 0;
        var idleIntersections = new Dictionary<string, int[]>();
        foreach (string rel in files)
        {
            string path = Path.Combine(disc, rel);
            var mis = new MisFile(path);
            int[] waveIds = mis.Models.Where(m => m.WaveAnimation is not null).Select(m => m.Id).OrderBy(i => i).ToArray();
            if (waveIds.Length == 0)
            {
                // CW/FE.MIS, the front-end archive: no 3DAL chunk and no gameplay scene.
                Assert.Equal("CW/FE.MIS", rel);
                continue;
            }
            missionsWithWaves++;
            waveModels += waveIds.Length;

            var weapon = WeaponCatalog.LoadRegistry(mis)[0x22];
            var (word44, word50) = WeaponSlots.ProjectileResourceWords(weapon);
            var entities = MissionEntities.Parse(File.ReadAllBytes(path));
            foreach (int id in waveIds)
            {
                bool byWeapon = id == word44 || id == word50;
                bool byPlacement = entities.Any(r => r.Type is 6 or 8 or 30 or 33 or 36 or 11
                    && r.Resources.Any(res => res.Type == "Cobj" && res.Id == id));
                Assert.True(byWeapon || byPlacement, $"{rel} model {id} has no producer reference");
                foreach (var dead in entities.Where(r => r.Type == 99
                    && r.Resources.Any(res => res.Type == "Cobj" && res.Id == id)))
                    Assert.Equal(weapon.SectionId, dead.Id);
            }

            var scene = new LevelScene(path) { EnableCsacSpawner = true };
            scene.EnableMechMovement();
            scene.EnableFiring();
            var queued = new HashSet<int>();
            for (int f = 0; f < 8; f++)
            {
                scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
                scene.Render(new LevelCamera());
                queued.UnionWith(scene.LastPassModelIds);
            }
            idleIntersections[rel] = waveIds.Intersect(queued).OrderBy(i => i).ToArray();
        }

        Assert.Equal(14, missionsWithWaves);
        Assert.Equal(34, waveModels);
        // Pinned idle-census intersections (spawn neighbourhood, eight frames): only the CW/M2C
        // linked props and type-11 actors and the CW/OV ones reach the walk at spawn; every other
        // mission's wave models are reached through the weapon 0x22 projectile instead.
        Assert.Equal(new[] { 99, 103, 106, 111 }, idleIntersections["CW/M2C.MIS"]);
        Assert.Equal(new[] { 20, 32 }, idleIntersections["CW/OV.MIS"]);
        foreach (var (rel, intersection) in idleIntersections)
            if (rel is not ("CW/M2C.MIS" or "CW/OV.MIS"))
                Assert.Empty(intersection);
    }

    /// <summary>
    /// Todo 348 acceptance gap (i), production-path regression on the todo's own cited models:
    /// the shipped CONFT weapon id 0x22 (action 5, both halves) names Cobj 51/52 as its projectile
    /// resource words (+0x44/+0x50). Firing it through the production entry (TryFireSlot) spawns a
    /// kind-15 projectile whose model is Cobj 51, and the production Render pass walks that model's
    /// live polygons every frame the shot lives (QueueShotModels -> QueueModel): the pass queues
    /// model 51 and the polygon 4 bytes are exactly the wave formula at the scene clock, changing
    /// frame to frame. Cobj 52 (the +0x50 word) is not queued: it becomes the projectile model
    /// only after the reserve-empty swap of func_8006BA50:219-221 exchanges +0x44/+0x50.
    /// </summary>
    [ConftFact]
    public void ShippedWeaponProjectileCarriesTheWaveModelThroughTheLiveWalk()
    {
        string mis = RetailMissions.Find("PA/CONFT.MIS")!;
        var scene = new LevelScene(mis) { EnableCsacSpawner = true };
        scene.EnableMechMovement();
        scene.EnableFiring();
        var weapons = scene.Weapons!;
        weapons.Equip(new byte[] { 0x22, 0x22, 0x22 });
        var half = weapons.RecordOf(0)!.HalfA;
        Assert.Equal(5, half.Action);
        Assert.Equal(51, half.ModelId);
        var parts = PlayerAssembly.Build(scene.Actor, new MisFile(mis).Models, mainFrame: 0);
        var body = scene.Walker!;
        body.AxisX = 0x10000;
        body.AxisY = 0;
        body.AxisZ = 0;
        weapons.Slots.Ammo[0] = 30;
        weapons.Slots.Timers[0] = 0;
        Assert.Equal(1, weapons.TryFireSlot(body, parts, 0));

        var model = scene.ModelById(51)!;
        foreach (var (delta, expected) in new[]
        {
            (64, (192, 65, 192)), (64, (255, 2, 255)), (64, (191, 65, 191)), (64, (128, 128, 128)),
        })
        {
            scene.AdvanceSoloFrame(delta, 0, 0, AnalogPad.Digital);
            scene.Render(new LevelCamera());
            Assert.NotEmpty(weapons.Shots);
            Assert.Contains(51, scene.LastPassModelIds);
            Assert.DoesNotContain(52, scene.LastPassModelIds);
            var p = model.Polygons[4];
            Assert.Equal(expected, (p.V1, p.V2, p.V3));
        }
    }

    /// <summary>
    /// Todo 348 acceptance gap (ii): the wave clock is retail's gFrameTime channel - the raw clock
    /// sampled in gStepGameplayFrameTime's wait loop (gStepGameplayFrameTime.c:66-72), which keeps
    /// the full raw diff of a timing hitch; the four-sample smoothing and the 0x3C cap
    /// (:73-95) touch only gFrameDelta, and gStepAnimations hands gFrameTime to func_800135C0
    /// (gStepAnimations.c:79). The scene therefore applies no cap of its own: one frame of 100
    /// ticks advances the wave clock by the full 100, and any partition of the same total reaches
    /// the same bytes. A hitch above 60 ticks loses its excess only in the host's own cap
    /// (tools/FcMainMenu/MenuFlow.cs), outside the scene; the residual is documented on
    /// LevelScene._modelWaveFrameTime.
    /// </summary>
    [ConftFact]
    public void SceneWaveClockKeepsTheRawUncappedChannel()
    {
        var one = new LevelScene(RetailMissions.Find("PA/CONFT.MIS")!);
        var many = new LevelScene(RetailMissions.Find("PA/CONFT.MIS")!);
        one.AdvanceSoloFrame(100, 0, 0, AnalogPad.Digital);
        for (int i = 0; i < 20; i++)
            many.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
        foreach (int id in new[] { 51, 52 })
        {
            var a = one.ModelById(id)!.Polygons[4];
            var b = many.ModelById(id)!.Polygons[4];
            Assert.Equal((228, 29, 228), (a.V1, a.V2, a.V3));
            Assert.Equal((a.V1, a.V2, a.V3), (b.V1, b.V2, b.V3));
        }
    }
}
