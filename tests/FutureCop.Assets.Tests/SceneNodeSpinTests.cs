using FutureCop.Assets;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The per-frame yaw of the Cact type-0x60 node pass (<c>gDrawCellWindowModels.c:184-223</c>): the
/// spin rate <c>node +0x56</c> turns the drawn basis with the frame clock <c>D_8009FAA4</c>, the
/// negative rate runs through the complement, and the <c>0x80</c> sweep form folds the angle into a
/// triangle of half-width <c>+0x52</c> around the base yaw <c>+0x50</c>.
/// </summary>
/// <remarks>
/// The expected pairs are the retail sine table (<c>D_8009A234</c> through <c>gSinCos</c>,
/// <c>func_8001846C</c>) evaluated at the angle the C formula produces; they were derived from the
/// table bytes with the C expression, not read back from the port.
/// </remarks>
public sealed class SceneNodeSpinTests
{
    private static string Pa(string name)
        => Path.Combine(Path.GetDirectoryName(LevelSceneRetirementTests.FindMission()!)!, name);

    /// <summary>Scene with the walker standing on the node, so the node is inside the cell window.</summary>
    private static LevelScene SceneAt(string misPath, int id)
    {
        var scene = new LevelScene(misPath);
        scene.EnableObjectives();
        var prop = scene.ObjectRegistry.SceneProps.Single(p => p.Id == id);
        int ground = LevelGround.Height(scene.Map, prop.X, 0x100000, prop.Z, out _);
        scene.AttachWalker(new MechBody { X = prop.X, Y = ground, Z = prop.Z, Form = 0 });
        return scene;
    }

    private static SceneNodePass PassAt(LevelScene scene, int id, int clock)
    {
        while (scene.PurchaseFrameTime < clock) scene.AdvanceDrawFrame();
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        var pass = scene.SceneNodePasses.SingleOrDefault(p => p.Id == id);
        Assert.True(pass.Drawn, $"node {id} of {Path.GetFileName(scene.MissionPath)} is not drawn at clock {clock}");
        // The stored yaw entries: sine at matrix entry 6, cosine at entry 0 (gDrawCellWindowModels.c:206-222).
        return pass;
    }

    /// <summary>
    /// CONFT nodes 218 and 374 both carry spin byte 8 and no sweep byte: the drawn pair is
    /// <c>gSinCos(((clock &amp; 0xFFF) * 8) &amp; 0xFFF)</c>, which is the neutral (0, 0x10000) triple at
    /// clock 0 because the angle is zero.
    /// </summary>
    [RetailFact]
    public void ConftSpinNodesDrawTheClockRotation()
    {
        foreach (var id in new[] { 218, 374 })
        {
            var scene = SceneAt(Pa("CONFT.MIS"), id);
            var prop = scene.ObjectRegistry.SceneProps.Single(p => p.Id == id);
            Assert.Equal(8, prop.Spin);
            Assert.Equal(0, prop.Record.U8(0x23));

            var at0 = PassAt(scene, id, 0);
            Assert.Equal((0, 0x10000), (at0.Sin, at0.Cos)); // :212-218 zero-angle branch
            var at1 = PassAt(scene, id, 1);
            Assert.Equal((804, 65532), (at1.Sin, at1.Cos)); // gSinCos(8)
            var at341 = PassAt(scene, id, 341);
            Assert.Equal((-56622, -33000), (at341.Sin, at341.Cos)); // gSinCos(341 * 8 & 0xFFF = 0xAA8)

            Assert.NotEqual((at1.Sin, at1.Cos), (at341.Sin, at341.Cos));
        }
    }

    /// <summary>
    /// A negative spin byte takes the complement branch of <c>:188-190</c>, so the node turns the other
    /// way: CONFT node 368 carries spin -2 and its first frame is <c>gSinCos(~((clock &amp; 0xFFF) * 2))</c>.
    /// </summary>
    [RetailFact]
    public void NegativeSpinByteTakesTheComplement()
    {
        var scene = SceneAt(Pa("CONFT.MIS"), 368);
        var prop = scene.ObjectRegistry.SceneProps.Single(p => p.Id == 368);
        Assert.Equal(-2, unchecked((sbyte)prop.Spin));

        var at1 = PassAt(scene, 368, 1);
        Assert.Equal((-302, 65536), (at1.Sin, at1.Cos)); // ~2 & 0xFFF = 0xFFD
        var at341 = PassAt(scene, 368, 341);
        Assert.Equal((-56772, 32738), (at341.Sin, at341.Cos)); // ~682 & 0xFFF = 0xD55

        // The positive form of the same rate would be the mirrored angle, so the complement is not a
        // no-op: ~(t * 2) & 0xFFF = 0xFFE at t = 1 against 2 for the positive direction.
        Assert.NotEqual((RetailAngles.SinCos(2).Sin, RetailAngles.SinCos(2).Cos), (at1.Sin, at1.Cos));
    }

    /// <summary>
    /// JOKE node 64 (spin 8, sweep byte 60, base yaw 1024) draws the triangle sweep of <c>:191-210</c>
    /// around its base yaw: half-width <c>(60 &lt;&lt; 12) / 360 = 682</c>, folded at the top and doubled
    /// back. Clock 341 sits past the fold and clock 511 inside the second fold; clock 0 is the base yaw.
    /// </summary>
    [RetailFact]
    public void SweepNodeDrawsTheTriangleAroundItsBaseYaw()
    {
        var scene = SceneAt(Pa("JOKE.MIS"), 64);
        var prop = scene.ObjectRegistry.SceneProps.Single(p => p.Id == 64);
        var node = scene.SceneNodeStateOf(64)!;
        Assert.Equal(8, prop.Spin);
        Assert.Equal(60, prop.Record.U8(0x23));
        Assert.Equal(1024, prop.Yaw);
        Assert.Equal(682, node.Amplitude);
        Assert.Equal(1024, node.BaseAngle);
        Assert.Equal(0xC4, node.Flags); // the record's 0x44 plus the static sweep bit 0x80

        var at0 = PassAt(scene, 64, 0);
        Assert.Equal((65536, 0), (at0.Sin, at0.Cos)); // gSinCos(1024): the base yaw alone
        var at1 = PassAt(scene, 64, 1);
        Assert.Equal((65534, 402), (at1.Sin, at1.Cos)); // 682 * 16 / 4096 = 2 -> 1026
        var at341 = PassAt(scene, 64, 341);
        Assert.Equal((50404, -41886), (at341.Sin, at341.Cos)); // folded back: 1476
        var at511 = PassAt(scene, 64, 511);
        Assert.Equal((65534, -604), (at511.Sin, at511.Cos)); // second fold: 1030
    }

    /// <summary>
    /// A node without a spin byte keeps the static basis of <see cref="SceneProp.Basis"/> at every clock
    /// (<c>:185-187</c> never touches the node matrix). CONFT node 194 faces yaw 1024, i.e. a basis whose
    /// entries 6/0 are (0x10000, 0).
    /// </summary>
    [RetailFact]
    public void ZeroSpinByteKeepsTheStaticBasis()
    {
        var scene = SceneAt(Pa("CONFT.MIS"), 194);
        var prop = scene.ObjectRegistry.SceneProps.Single(p => p.Id == 194);
        Assert.Equal(0, prop.Spin);
        var basis = new int[9];
        prop.Basis(basis);
        Assert.Equal((basis[6], basis[0]), (65536, 0));

        var at0 = PassAt(scene, 194, 0);
        var at341 = PassAt(scene, 194, 341);
        Assert.Equal((basis[6], basis[0]), (at0.Sin, at0.Cos));
        Assert.Equal((basis[6], basis[0]), (at341.Sin, at341.Cos));
    }
}
