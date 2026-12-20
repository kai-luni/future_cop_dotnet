using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The sub-cell band test of the Cact type-0x60 node pass: <c>gDrawCellWindowModels.c:153</c> draws a node
/// only when its own band word <c>node +0x4E</c> shares a sub-cell with the cell mask, and the band is
/// built at <c>gSpawnSceneNode.c:358-431</c> from the first <c>3DBB</c> record of the node's model.
/// </summary>
public sealed class SceneNodeBandTests
{
    private static string Pa(string name)
        => Path.Combine(Path.GetDirectoryName(LevelSceneRetirementTests.FindMission()!)!, name);

    private static LevelScene SceneAtPad(int padId)
    {
        var scene = new LevelScene(Pa("CONFT.MIS"));
        scene.EnableObjectives();
        var pad = scene.PurchasePads!.FindPad(padId)!;
        int ground = LevelGround.Height(scene.Map, pad.WorldX, 0x100000, pad.WorldZ, out _);
        scene.AttachWalker(new MechBody { X = pad.WorldX, Y = ground, Z = pad.WorldZ, Form = 0 });
        return scene;
    }

    /// <summary>
    /// The test's own copy of `gBuildSubcellMask` as the test's own transcription of the C, so the helper in
    /// <see cref="SceneNodeState"/> is checked against a second copy of the loop rather than against
    /// itself.
    /// </summary>
    private static ushort Mask(int x, int y, int left, int right, int top, int bottom)
    {
        left = (left >> 17) != (x >> 17) ? 0 : (left >> 15) & 3;
        right = (right >> 17) != (x >> 17) ? 3 : (right >> 15) & 3;
        top = (top >> 17) != (y >> 17) ? 0 : (top >> 15) & 3;
        bottom = (bottom >> 17) != (y >> 17) ? 3 : (bottom >> 15) & 3;
        int result = 0;
        for (int i = left + top * 4; i < 16; i++)
            if ((i & 3) >= left && (i & 3) <= right && (i >> 2) >= top && (i >> 2) <= bottom)
                result |= 0x8000 >> i;
        return (ushort)result;
    }

    /// <summary>The band of <c>gSpawnSceneNode.c:358-431</c>, transcribed from the C.</summary>
    private static ushort RetailBand(SceneProp prop, Model model)
    {
        var basis = new int[9];
        prop.Basis(basis);
        var bounds = model.FrameBounds[0];
        var rotation = Gte.Load(new Gte.Mat(basis, 0, 0, 0));
        var (offsetX, _, offsetZ, _) = Gte.Mvmva(rotation, bounds[0], bounds[1], bounds[2]);
        int x = prop.X + (offsetX << 4);
        int z = prop.Z + (offsetZ << 4);
        int extentX = bounds[3] << 4;
        int extentZ = bounds[5] << 4;
        int lo = extentX > 0 ? -extentX : extentX;
        int hi = extentX > 0 ? extentX : -extentX;
        int lo2 = extentZ > 0 ? -extentZ : extentZ;
        int hi2 = extentZ > 0 ? extentZ : -extentZ;
        return Mask(z, x, z + lo2, z + hi2, x + lo, x + hi);
    }

    /// <summary>
    /// The band word per node equals the C derivation on every CONFT node the window considers, and the
    /// visible counter still stops at the mask test (<c>gDrawCellWindowModels.c:141-146</c>).
    /// </summary>
    [RetailFact]
    public void ConftBandWordsFollowTheModelExtents()
    {
        var scene = SceneAtPad(47);
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        Assert.NotEmpty(scene.SceneNodePasses);
        Assert.All(scene.SceneNodePasses, pass =>
        {
            var prop = scene.ObjectRegistry.SceneProps.Single(p => p.Id == pass.Id);
            var model = scene.ModelById(prop.ModelId)!;
            Assert.Equal(RetailBand(prop, model), pass.Band);
        });

        // Literal pins: the sub-cell corner each of these three CONFT nodes covers in its own cell.
        Assert.Equal(0x0800, scene.SceneNodePasses.Single(p => p.Id == 194).Band);
        Assert.Equal(0x0C00, scene.SceneNodePasses.Single(p => p.Id == 195).Band);
        Assert.Equal(0x0300, scene.SceneNodePasses.Single(p => p.Id == 196).Band);
    }

    /// <summary>
    /// The measured CONFT case: at pad 47 node 194's band <c>0x0800</c> misses its cell mask
    /// <c>0x0771</c>, so it is not drawn although it is in the window, while its neighbours 195/196/197
    /// share a sub-cell with the same mask and are drawn.
    /// </summary>
    [RetailFact]
    public void BandMissIsNotDrawnWhileItsNeighbourIs()
    {
        var scene = SceneAtPad(47);
        // Record-driven camera: controlled caller camera for the measured cell masks; once the walker is
        // attached the drawn view takes elevation and boom from the chase record, so the
        // attribution switch restores the caller elevation and boom (the record yaw still drives).
        scene.UseOrbitElevationAndBoomForTests = true;
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        var missed = scene.SceneNodePasses.Single(p => p.Id == 194);
        Assert.Equal(0x0800, missed.Band);
        Assert.Equal(0x0771u, missed.CellMask);
        Assert.Equal(0u, (uint)missed.Band & missed.CellMask);
        Assert.False(missed.Drawn);

        foreach (var id in new[] { 195, 196, 197 })
        {
            var neighbour = scene.SceneNodePasses.Single(p => p.Id == id);
            Assert.NotEqual(0u, (uint)neighbour.Band & neighbour.CellMask);
            Assert.True(neighbour.Drawn, $"neighbour {id} of the band miss is not drawn");
        }
    }

    /// <summary>
    /// The two counters: <see cref="LevelScene.VisibleSceneProps"/> keeps its old meaning (in-window with a
    /// non-zero cell mask) and <see cref="LevelScene.DrawnSceneProps"/> reports the props actually queued,
    /// so the band miss shows up as the difference. At pad 47 every drawn prop is a scene node, so the
    /// pass list agrees with the counter.
    /// </summary>
    [RetailFact]
    public void VisibleAndDrawnCountersAreSeparate()
    {
        var scene = SceneAtPad(47);
        // Record-driven camera: controlled caller camera for the visible/drawn counter pins; once the walker
        // is attached the drawn view takes elevation and boom from the chase record, so the
        // attribution switch restores the caller elevation and boom (the record yaw still drives).
        scene.UseOrbitElevationAndBoomForTests = true;
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        Assert.Equal(17, scene.VisibleSceneProps);
        Assert.Equal(16, scene.DrawnSceneProps);
        Assert.Equal(scene.DrawnSceneProps, scene.SceneNodePasses.Count(p => p.Drawn));
        Assert.Single(scene.SceneNodePasses, p => !p.Drawn); // the one band miss
        Assert.Equal(194, scene.SceneNodePasses.Single(p => !p.Drawn).Id);
        Assert.True(scene.ScenePropPrimitives > 0);
    }

    /// <summary>
    /// The band test is not a CONFT coincidence: at the first HK node, node 126 misses the mask with band
    /// <c>0x0200</c> against <c>0x0110</c> while node 123 is drawn.
    /// </summary>
    [RetailFact]
    public void HkBandMissIsNotDrawnEither()
    {
        var scene = new LevelScene(Pa("HK.MIS"));
        scene.EnableObjectives();
        // Record-driven camera: controlled caller camera for the measured cell masks; once the walker is
        // attached the drawn view takes elevation and boom from the chase record, so the
        // attribution switch restores the caller elevation and boom (the record yaw still drives).
        scene.UseOrbitElevationAndBoomForTests = true;
        var prop = scene.ObjectRegistry.SceneProps.First();
        scene.AttachWalker(new MechBody { X = prop.X, Y = prop.Y, Z = prop.Z, Form = 0 });
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        var missed = scene.SceneNodePasses.Single(p => p.Id == 126);
        Assert.Equal(0x0200, missed.Band);
        Assert.Equal(0x0110u, missed.CellMask);
        Assert.Equal(0u, (uint)missed.Band & missed.CellMask);
        Assert.False(missed.Drawn);
        Assert.True(scene.SceneNodePasses.Single(p => p.Id == 123).Drawn);
    }

    /// <summary>
    /// The window of OV's ten hidden nodes (534-543, dropped by the hide bit of :150 before the band
    /// test runs): the three nodes left in the pass all miss the cell mask, so the band words hold on
    /// the mission where the hide bit is set as well. The visible counter stops at the mask test
    /// (<c>:141-146</c>) and therefore counts the ten hidden nodes too, while the drawn counter does not.
    /// </summary>
    [RetailFact]
    public void OvBandWordsFollowTheModelExtents()
    {
        string pa = Path.GetDirectoryName(LevelSceneRetirementTests.FindMission()!)!;
        string ov = Path.Combine(Path.GetDirectoryName(pa)!, "CW", "OV.MIS");
        var scene = new LevelScene(ov);
        scene.EnableObjectives();
        // Record-driven camera: controlled caller camera for the measured cell masks and counters; once the
        // walker is attached the drawn view takes elevation and boom from the chase record, so
        // the attribution switch restores the caller elevation and boom (the record yaw still drives).
        scene.UseOrbitElevationAndBoomForTests = true;
        var prop = scene.ObjectRegistry.SceneProps.Single(p => p.Id == 534);
        int ground = LevelGround.Height(scene.Map, prop.X, 0x100000, prop.Z, out _);
        scene.AttachWalker(new MechBody { X = prop.X, Y = ground, Z = prop.Z, Form = 0 });
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        Assert.All(scene.SceneNodePasses, pass =>
        {
            var node = scene.ObjectRegistry.SceneProps.Single(p => p.Id == pass.Id);
            var model = scene.ModelById(node.ModelId)!;
            Assert.True(model.FrameBounds.Count > 0, $"node {node.Id} has no 3DBB record");
            Assert.Equal(RetailBand(node, model), pass.Band);
        });
        Assert.Equal(new[] { 33, 34, 656 }, scene.SceneNodePasses.Select(p => p.Id).Order());
        Assert.Equal(0x0880, scene.SceneNodePasses.Single(p => p.Id == 33).Band);
        Assert.Equal(0x001Fu, scene.SceneNodePasses.Single(p => p.Id == 33).CellMask);
        Assert.Equal(0x0440, scene.SceneNodePasses.Single(p => p.Id == 34).Band);
        Assert.Equal(0x0040, scene.SceneNodePasses.Single(p => p.Id == 656).Band);
        Assert.Equal(0x1100u, scene.SceneNodePasses.Single(p => p.Id == 656).CellMask);
        Assert.All(scene.SceneNodePasses, p => Assert.Equal(0u, (uint)p.Band & p.CellMask));
        Assert.Equal(13, scene.VisibleSceneProps);
        Assert.Equal(0, scene.DrawnSceneProps);
    }
}
