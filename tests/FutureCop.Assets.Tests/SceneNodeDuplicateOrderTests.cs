using System.Buffers.Binary;
using System.Reflection;
using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>Duplicate IDs through func_800841C4, with static insertion as in func_80083A10.</summary>
public sealed class SceneNodeDuplicateOrderTests
{
    private static EntityRecord WithId(EntityRecord source, ushort id)
    {
        byte[] bytes = (byte[])source.Source.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, id);
        return source with { Id = id, Source = bytes };
    }

    private static LevelScene Scene(out IReadOnlyList<EntityRecord> records)
    {
        string mission = LevelSceneRetirementTests.FindMission()!;
        records = MissionEntities.Load(new MisFile(mission));
        var scene = new LevelScene(mission);
        scene.EnableObjectives();
        var pad = scene.PurchasePads!.FindPad(47)!;
        int ground = LevelGround.Height(scene.Map, pad.WorldX, 0x100000, pad.WorldZ, out _);
        scene.AttachWalker(new MechBody { X = pad.WorldX, Y = ground, Z = pad.WorldZ, Form = 0 });
        return scene;
    }

    private static Dictionary<SceneProp, SceneNodeState> States(LevelScene scene) =>
        (Dictionary<SceneProp, SceneNodeState>)typeof(LevelScene)
            .GetField("_sceneNodeStates", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene)!;

    private static void Command(LevelScene scene, int mode, int index) =>
        RpnsScriptVm.Execute(new byte[] { 0x03, 0, 7, (byte)(0x80 | mode), (byte)(0x80 | index), 0x3E, 0 },
            scene.PurchasePads!.VmState);

    private static void Render(LevelScene scene) => scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

    private static bool Drawn(LevelScene scene, int id, int model) =>
        scene.SceneNodePasses.Any(p => p.Id == id && p.ModelId == model && p.Drawn);

    [RetailFact]
    public void CrossCellCommandsChooseHigherBucketThenSurvivor()
    {
        var scene = Scene(out var records);
        // These two real CONFT records are both drawn from pad 47, in distinct bound-centre buckets.
        var lowRecord = WithId(records.Single(r => r.Id == 196), 7);
        var highRecord = WithId(records.Single(r => r.Id == 159), 7);
        var headRecord = WithId(highRecord, 5);
        Assert.Equal(3, scene.ObjectRegistry.PlaceDeferredSceneAssets(new[] { lowRecord, headRecord, highRecord }));
        var props = scene.ObjectRegistry.SceneProps;
        var low = props[0]; var head = props[1]; var high = props[2];
        Assert.Equal(new[] { 7, 5, 7 }, props.Select(p => p.Id));
        Assert.All(props, p => { Assert.Equal(0x60, p.Record.Type); Assert.NotNull(scene.ModelById(p.ModelId)); });
        int width = scene.Map.Header.Width - 1;
        Assert.Equal(13, width);
        Assert.Equal(15, scene.Map.Header.Height - 1);
        Assert.Equal((4, 6), (low.Row, low.Column));
        Assert.Equal((4, 8), (head.Row, head.Column));
        Assert.Equal((4, 8), (high.Row, high.Column));
        Assert.Equal(58, low.Row * width + low.Column);
        Assert.Equal(60, high.Row * width + high.Column);
        Assert.NotEqual(low.ModelId, high.ModelId);

        Render(scene); // initializes the real node states independently of id lookup
        var states = States(scene);
        var lowState = states[low]; var headState = states[head]; var highState = states[high];
        Assert.False(lowState.Hidden); Assert.False(headState.Hidden); Assert.False(highState.Hidden);
        Assert.True(Drawn(scene, 7, low.ModelId)); Assert.True(Drawn(scene, 7, high.ModelId)); Assert.True(Drawn(scene, 5, head.ModelId));

        Command(scene, 0x1B, 0);
        Assert.False(lowState.Hidden); Assert.False(headState.Hidden); Assert.True(highState.Hidden);
        Render(scene);
        Assert.True(Drawn(scene, 7, low.ModelId)); Assert.False(Drawn(scene, 7, high.ModelId)); Assert.True(Drawn(scene, 5, head.ModelId));

        Command(scene, 0x1B, 1);
        Assert.False(lowState.Hidden); Assert.False(headState.Hidden); Assert.False(highState.Hidden);
        Render(scene);
        Assert.True(Drawn(scene, 7, low.ModelId)); Assert.True(Drawn(scene, 7, high.ModelId)); Assert.True(Drawn(scene, 5, head.ModelId));

        Command(scene, 0x19, 0);
        Assert.False(lowState.Retired); Assert.False(headState.Retired); Assert.True(highState.Retired);
        Render(scene);
        Assert.True(Drawn(scene, 7, low.ModelId)); Assert.False(Drawn(scene, 7, high.ModelId)); Assert.True(Drawn(scene, 5, head.ModelId));
        byte headTimer = headState.Timer, highTimer = highState.Timer;
        Command(scene, 0x1A, 7);
        Assert.Equal(42, lowState.Timer); Assert.Equal(headTimer, headState.Timer); Assert.Equal(highTimer, highState.Timer);
        Assert.Same(low, props[0]); Assert.Same(head, props[1]); Assert.Same(high, props[2]);
    }

    [RetailFact]
    public void WrappedColumnSharesBucketAndKeepsInsertionOrder()
    {
        var scene = Scene(out var records);
        var source = records.Single(r => r.Id == 159);
        // Synthetic boundary case, placed through the production path: the bound-centre shift
        // remains unchanged while the origins move by whole cells.
        var higherRow = WithId(source, 7) with { X = source.X + (1 << 17), Z = source.Z - (8 << 17) };
        var wrapped = WithId(source, 7) with { Z = source.Z + (5 << 17) };
        Assert.Equal(2, scene.ObjectRegistry.PlaceDeferredSceneAssets(new[] { higherRow, wrapped }));
        var first = scene.ObjectRegistry.SceneProps[0];
        var second = scene.ObjectRegistry.SceneProps[1];
        Assert.Equal((5, 0), (first.Row, first.Column));
        Assert.Equal((4, 13), (second.Row, second.Column));
        Assert.Equal(13, scene.Map.Header.Width - 1);
        // gSpawnSceneNode.c:429 indexes column + width * row, so both map to 65.
        Assert.Equal(65, first.Column + 13 * first.Row);
        Assert.Equal(65, second.Column + 13 * second.Row);

        Command(scene, 0x1B, 0);
        var states = States(scene);
        Assert.True(states[first].Hidden);
        Assert.False(states.ContainsKey(second));
        Command(scene, 0x19, 0);
        Command(scene, 0x1B, 0);
        Assert.True(states[first].Retired);
        Assert.True(states[second].Hidden);

        // Reverse insertion to distinguish the collision from a larger-stride ordering.
        Assert.Equal(2, scene.ObjectRegistry.PlaceDeferredSceneAssets(new[] { wrapped, higherRow }));
        var wrappedFirst = scene.ObjectRegistry.SceneProps[0];
        var higherRowSecond = scene.ObjectRegistry.SceneProps[1];
        Command(scene, 0x1B, 0);
        Assert.True(states[wrappedFirst].Hidden);
        Assert.False(states.ContainsKey(higherRowSecond));
    }

    [RetailFact]
    public void OutsideRetailGridDoesNotMaskLiveDuplicate()
    {
        var scene = Scene(out var records);
        var source = records.Single(r => r.Id == 159);
        // Synthetic boundary case: move a real record by whole cells, then place normally.
        var inside = WithId(source, 7) with { X = source.X + (10 << 17), Z = source.Z - (8 << 17) };
        var outside = WithId(source, 7) with { X = source.X + (11 << 17), Z = source.Z - (8 << 17) };
        Assert.Equal(2, scene.ObjectRegistry.PlaceDeferredSceneAssets(new[] { inside, outside }));
        var valid = scene.ObjectRegistry.SceneProps[0];
        var invalid = scene.ObjectRegistry.SceneProps[1];
        Assert.Equal((14, 0), (valid.Row, valid.Column));
        Assert.Equal((15, 0), (invalid.Row, invalid.Column));
        Assert.Equal(13, scene.Map.Header.Width - 1);
        Assert.Equal(15, scene.Map.Header.Height - 1);
        Assert.Equal(182, valid.Column + 13 * valid.Row);
        Assert.Equal(195, invalid.Column + 13 * invalid.Row); // first index past 13 * 15
        Command(scene, 0x1B, 0);
        var states = States(scene);
        Assert.True(states[valid].Hidden);
        Assert.False(states.ContainsKey(invalid));
    }

    [RetailFact]
    public void SameCellFirstInsertedDuplicateWins()
    {
        var scene = Scene(out var records);
        var record = records.Single(r => r.Id == 159);
        Assert.Equal(2, scene.ObjectRegistry.PlaceDeferredSceneAssets(new[] { WithId(record, 7), WithId(record, 7) }));
        var first = scene.ObjectRegistry.SceneProps[0]; var second = scene.ObjectRegistry.SceneProps[1];
        Assert.Equal((4, 8), (first.Row, first.Column)); Assert.Equal((4, 8), (second.Row, second.Column));
        Render(scene);
        Assert.Equal(2, scene.SceneNodePasses.Count(p => p.Id == 7 && p.Drawn));
        var states = States(scene);
        var firstState = states[first]; var secondState = states[second];
        Assert.False(firstState.Hidden); Assert.False(secondState.Hidden);
        Command(scene, 0x1B, 0);
        Assert.True(firstState.Hidden); Assert.False(secondState.Hidden);
        Render(scene);
        Assert.Single(scene.SceneNodePasses, p => p.Id == 7 && p.Drawn);
    }
}
