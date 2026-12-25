using FutureCop.Assets;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The hide bit of the Cact type-0x60 node pass: <c>gDrawCellWindowModels.c:150</c> skips a node whose
/// flag byte <c>+0x4C</c> carries <c>0x10</c>, the bit script command <c>0x1B</c> sets and clears
/// (<c>gSendSceneNodeCommandById.c:117-125</c>). CW/OV.MIS ships ten such nodes.
/// </summary>
public sealed class SceneNodeVisibilityTests
{
    /// <summary>The ten OV nodes whose record flag byte <c>+0x1D</c> carries the hide bit.</summary>
    private static readonly int[] Hidden = { 534, 535, 536, 537, 538, 539, 540, 541, 542, 543 };

    private static string OvMission()
    {
        // LevelSceneRetirementTests.FindMission() is PA/CONFT.MIS; OV.MIS is its sibling in CW/.
        var pa = Path.GetDirectoryName(LevelSceneRetirementTests.FindMission()!)!;
        string ov = Path.Combine(Path.GetDirectoryName(pa)!, "CW", "OV.MIS");
        Assert.True(File.Exists(ov), "CW/OV.MIS is missing from the retail disc.");
        return ov;
    }

    private static LevelScene OvSceneAtNode(int id)
    {
        var scene = new LevelScene(OvMission());
        scene.EnableObjectives();
        var prop = scene.ObjectRegistry.SceneProps.Single(p => p.Id == id);
        int ground = LevelGround.Height(scene.Map, prop.X, 0x100000, prop.Z, out _);
        scene.AttachWalker(new MechBody { X = prop.X, Y = ground, Z = prop.Z, Form = 0 });
        return scene;
    }

    /// <summary>
    /// OV's ten hidden nodes are in the registry with the bit set and the pass never lets one of them
    /// through, while the same window still holds nodes without the bit.
    /// </summary>
    [RetailFact]
    public void OvDoesNotDrawItsTenHiddenNodes()
    {
        var scene = OvSceneAtNode(534);
        Assert.Equal(147, scene.ObjectRegistry.SceneProps.Count);
        Assert.All(Hidden, id =>
            Assert.NotEqual(0, scene.ObjectRegistry.SceneProps.Single(p => p.Id == id).Flags & 0x10));

        // PR #90 review round 1: pin the controlled caller camera (UseOrbitElevationAndBoomForTests) -
        // the explicit LevelCamera defines the inspected cell window, not the production chase eye.
        scene.UseOrbitElevationAndBoomForTests = true;
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));

        Assert.DoesNotContain(scene.SceneNodePasses, p => Hidden.Contains(p.Id));
        // Non-vacuous: the window around that cell considers its three non-hidden nodes 33, 34 and 656,
        // so the absence above is the bit and not an empty window. None of the three survives the
        // sub-cell band test of :153 (TODO 210), so the drawn evidence for an OV node is the next test,
        // which clears the bit of 534 in this same window.
        Assert.Equal(new[] { 33, 34, 656 }, scene.SceneNodePasses.Select(p => p.Id).Order());
    }

    /// <summary>
    /// The bit is the gate, not a side effect of the record data: clearing it through the node state
    /// (exactly what command <c>0x1B</c> with a non-zero index does) puts the node back into the pass.
    /// </summary>
    [RetailFact]
    public void ClearingTheHideBitPutsTheNodeBackIntoThePass()
    {
        var scene = OvSceneAtNode(534);
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.DoesNotContain(scene.SceneNodePasses, p => p.Id == 534);

        var node = scene.SceneNodeStateOf(534)!;
        Assert.True(node.Hidden);
        node.Flags &= 0xEF;
        Assert.False(node.Hidden);
        Assert.Equal(0x80, node.Flags & 0x80);

        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.Contains(scene.SceneNodePasses, p => p.Id == 534 && p.Drawn);

        // The other nine stay out: their bit was not touched.
        Assert.DoesNotContain(scene.SceneNodePasses, p => Hidden.Where(id => id != 534).Contains(p.Id));
    }
}
