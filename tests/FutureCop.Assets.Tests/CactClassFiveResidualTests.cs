using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 253, residual class-5 sites: the two tails the type-26 and type-28 spawn handlers run after the
/// shared class-5 setup, and the message-3 draw of a class-5 entity.
/// <para>
/// C: <c>gSetupType26Entity.c:68-83</c> copies the descriptor bytes <c>tACT +0x48..+0x4F</c> into
/// <c>obj +0x15F..+0x167</c> after <c>gHandleType5Entity</c>; <c>gInitType28Entity.c:60-76</c> leaves
/// the four-slot counter at <c>obj +0x73</c> behind. Both handlers are reached from the default entity
/// spawn of <c>gLoadActorChunk</c> (<c>8004D6D4.c:157-163</c>), i.e. the port's archive walk.
/// </para>
/// <para>
/// The statements of those tails that read <c>+0xAA</c>, <c>+0x10C</c> and <c>+0x10E</c> are not
/// modelled: no writer of the C initialises those block words before the setup (the block comes from
/// <c>gAllocMemory</c>, <c>80017EBC</c>, which does not clear - every caller memsets the block itself,
/// <c>gInitMapTables.c:64-67</c>), and their only readers are the unported type-26 actor machine. They
/// are recorded in <c>docs/todo/253-ground-object-residual-sites.md</c>.
/// </para>
/// </summary>
public sealed class CactClassFiveResidualTests
{
    private const string M2C = "CW/M2C.MIS";

    /// <summary>
    /// A solo frame budget that settles the chase camera, so <see cref="LevelScene.LastView"/> is the
    /// view the class-5 arm is composed with.
    /// </summary>
    private static void Settle(LevelScene scene, int x, int z)
    {
        int ground = LevelGround.Height(scene.Map, x, 0x100000, z, out _);
        scene.AttachWalker(new MechBody { X = x, Y = ground, Z = z, Form = 0 });
        for (int i = 0; i < 8; i++)
            scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 0, 0, AnalogPad.Digital);
    }

    /// <summary>
    /// The type-26 tail of <c>gSetupType26Entity.c:73-83</c> reads the record the spawn descriptor at
    /// <c>s0 + 0x08</c> points to (<c>gLoadActorChunk.c:103,157-163</c>), so each byte lands in the
    /// <c>+0x15F..+0x167</c> state bytes of the same record's entity. Six shipped <c>M2C</c> records are
    /// type 26; the walk loads every one of them.
    /// </summary>
    [RetailFact]
    public void ShippedCactType26Records_CopyTheDescriptorBytesOfTheSetupTail()
    {
        string path = RetailMissions.Find(M2C)!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var records = MissionEntities.Load(new MisFile(path))
            .Where(r => r.Container == EntityContainer.Cact && r.Type == CactClassFiveEntity.Type26EntityType)
            .ToList();
        var loaded = scene.Entities!.Units.OfType<CactClassFiveEntity>()
            .Where(e => e.DispatchType == CactClassFiveEntity.Type26EntityType).ToList();

        Assert.Equal(6, records.Count);
        Assert.Equal(records.Select(r => r.Id), loaded.OrderBy(e => e.RuntimeId).Select(e => e.RecordId));

        foreach (var record in records)
        {
            var entity = loaded.Single(e => e.RecordId == record.Id);
            Assert.Equal(record.U8(0x48), entity.StateByte15F);            // :74 def->f48
            Assert.Equal(record.U8(0x4F), entity.StateByte160);            // :73 def->f4F
            Assert.Equal(record.U8(0x49) | 1, entity.StateByte163);        // :76 def->f49 | 1
            Assert.Equal(record.U8(0x4A), entity.StateByte164);            // :77
            Assert.Equal(record.U8(0x4B), entity.StateByte165);            // :78
            Assert.Equal(record.U8(0x4C), entity.StateByte166);            // :79
            Assert.Equal(record.U8(0x4E), entity.StateByte167);            // :83
            // :85-89 overwrites +0x15A from the uninitialised +0xAA range word, so the +0x15A the
            // class-5 arm wrote at :106 is what a port can reproduce.
            Assert.Equal(0, entity.SubState15A);
        }

        // The copied bytes are not vacuous: the shipped records differ in every field the tail writes.
        Assert.Contains(loaded, e => e.StateByte15F != 0);
        Assert.Contains(loaded, e => e.StateByte160 != 0);
        Assert.Contains(loaded, e => e.StateByte163 != 1);
        Assert.Contains(loaded, e => e.StateByte164 != 0);
        Assert.Contains(loaded, e => e.StateByte166 != 0);
    }

    /// <summary>
    /// <c>gInitType28Entity.c:60-76</c>: the mounted-part loop walks four slots and leaves
    /// <c>arg1[0x73] = i</c> behind. The children themselves (<c>gSpawnMountedPartChild</c>,
    /// <c>80039418.c</c>) are not ported - <c>M2C</c> record 27 has three present slots, so the gap is
    /// reachable and recorded, while the counter is what the handler's own setup writes.
    /// </summary>
    [RetailFact]
    public void ShippedCactType28Records_LeaveTheFourSlotCount()
    {
        string path = RetailMissions.Find(M2C)!;
        var scene = new LevelScene(path);
        scene.EnableObjectives();
        var records = MissionEntities.Load(new MisFile(path))
            .Where(r => r.Container == EntityContainer.Cact && r.Type == CactClassFiveEntity.Type28EntityType)
            .ToList();
        var loaded = scene.Entities!.Units.OfType<CactClassFiveEntity>().ToList();

        Assert.NotEmpty(records);
        foreach (var record in records)
        {
            var entity = loaded.Single(e => e.RecordId == record.Id);
            Assert.Equal(4, entity.ChildSlotCount);
            // The type-28 setup clears the +0xA0 slot of gInitRailMoverEntity.c:102 (:88).
            Assert.Null(entity.ArmyHandler);
            // LSRa entries 3..6 are the per-slot presence words the unported child spawner reads (:61).
            Assert.InRange(record.Resources.Count, 4, 7);
        }

        // Only the type-28 handler walks that loop; a type-5/26 entity keeps the word no writer sets.
        Assert.All(loaded.Where(e => e.DispatchType != CactClassFiveEntity.Type28EntityType),
            e => Assert.Equal(0, e.ChildSlotCount));
    }

    /// <summary>
    /// The message-3 draw of a class-5 entity (<c>gEntityBaseHandler.c:83-87</c> ->
    /// <c>gSubmitModelWithUvOffset(object, 1)</c>, <c>gSubmitModelWithUvOffset.c:58-69</c>): the
    /// <c>obj+0x28</c> model at the <c>obj+0x2C</c> basis the message-2 arm oriented, with the frame
    /// <c>gSetModelFrame</c> committed (<c>800382B4.c:282-283</c>) and the <c>+0x92/+0x93</c> range
    /// bytes. The expected face count of every live actor is measured with the pass's own
    /// <see cref="LevelScene.QueueModel"/>, so the assertion is the pass's arithmetic, not a golden.
    /// </summary>
    [RetailFact]
    public void ShippedCactClassFiveActors_AreDrawnAndRespectTheMessageThreeGate()
    {
        var scene = new LevelScene(RetailMissions.Find(M2C)!);
        scene.EnableObjectives();
        Settle(scene, 786432, 524288);
        scene.DrawMech = false;
        var camera = new LevelCamera(0.0, 20.0, 0x1200);
        scene.Render(camera);

        var actors = scene.Entities!.Units.OfType<CactClassFiveEntity>().ToList();
        Assert.Equal(27, actors.Count);
        var view = scene.LastView!.Value;
        int order = 0;
        int expected = 0;
        foreach (var actor in actors)
        {
            Assert.NotEqual(0, actor.RuntimeId);
            if ((actor.Flags & 0x20) != 0) continue;
            Assert.NotNull(actor.Model);
            var model = actor.Model!;
            int frame = Math.Max(0, (int)(actor.Animation?.Frame ?? 0));
            if (!model.Vertices.TryGetValue(model.IsScripted ? 1 : frame + 1, out var verts) || verts.Count == 0)
                continue;
            expected += scene.QueueModel(model, verts, frame,
                scene.PlacedMatrix(actor.X, actor.Y, actor.Z, view, actor.Basis), 0xFF, ref order,
                actor.ModelUvOffset);
        }
        Assert.True(expected > 0, "no class-5 actor queued geometry");
        Assert.Equal(expected, scene.CactClassFivePrimitives);

        // 8002AD58.c:83-87: obj+0x24 bit 0x20 answers message 3 without submitting the model. No test
        // writes any other flag.
        foreach (var actor in actors) actor.Flags |= 0x20;
        scene.Render(camera);
        Assert.Equal(0, scene.CactClassFivePrimitives);
        byte[] suppressed = (byte[])scene.Rgb.Clone();

        foreach (var actor in actors) actor.Flags &= ~0x20u;
        scene.Render(camera);
        Assert.Equal(expected, scene.CactClassFivePrimitives);
        Assert.False(suppressed.AsSpan().SequenceEqual(scene.Rgb),
            "the class-5 actors changed no pixels of the frame they were suppressed in");
    }
}
