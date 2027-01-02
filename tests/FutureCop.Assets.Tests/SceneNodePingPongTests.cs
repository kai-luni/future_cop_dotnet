using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Regression tests for scene-node ping-pong animation (<c>gDrawCellWindowModels.c:155-170</c>):
/// reload draws from the secondary PRNG stream (<c>func_800196C4</c>, <see cref="SecondaryPrng"/>)
/// and leaves the primary stream (<c>func_80019668</c>, <see cref="CsacUnitSpawner.Random"/>)
/// untouched.
/// </summary>
public sealed class SceneNodePingPongTests
{
    private static string OvMission()
    {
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

    /// <summary>Pushes <paramref name="id"/> (op 3), <paramref name="mode"/>, <paramref name="index"/> and runs op 62.</summary>
    private static byte[] Command(int id, int mode, int index)
    {
        var bytes = new List<byte> { 0x03, (byte)(id >> 8), (byte)id };
        if (mode >= 1 && mode <= 0x7F) bytes.Add((byte)(0x80 | mode));
        else bytes.AddRange(new byte[] { 0x03, (byte)(mode >> 8), (byte)mode });
        if (index >= 1 && index <= 0x7F) bytes.Add((byte)(0x80 | index));
        else if (index < 0) bytes.AddRange(new byte[] { 0x01, (byte)~index });
        else bytes.Add(0x80);
        bytes.Add(0x3E);
        bytes.Add(0);
        return bytes.ToArray();
    }

    /// <summary>
    /// OV node 542 ships with flag <c>0x30</c> (<c>0x20</c> ping-pong | <c>0x10</c> hidden) and rate 0.
    /// Enabling it through op 62 mode <c>0x1B</c> (show) and mode <c>0x1A</c> (delay = <c>0x12C / index</c>)
    /// drives the real <see cref="LevelScene.Render"/> pass into both ping-pong reload branches
    /// (<c>0 -&gt; 1</c> with <c>&amp; 0xF</c>, then <c>1 -&gt; 0</c> with <c>&amp; 0x7F</c>). The reloads
    /// must consume <see cref="LevelScene.SecondaryRandom"/> (<c>func_800196C4</c>) and must not advance
    /// <see cref="CsacUnitSpawner.Random"/> (<c>func_80019668</c>).
    /// </summary>
    [RetailFact]
    public void PingPongReloadDrawsFromSecondaryStreamWithoutAdvancingPrimary()
    {
        var scene = OvSceneAtNode(542);
        var baseline = OvSceneAtNode(542);
        var camera = new LevelCamera(0.0, 20.0, 0x1200);

        var node = scene.SceneNodeStateOf(542)!;
        Assert.Equal(0xB0, node.Flags); // 0x20 ping-pong | 0x10 hidden | 0x80 static-node bit
        Assert.Equal(0, node.Timer);
        Assert.Equal(0, node.CurrentFrame);

        // Unhide node 542 (op 62 mode 0x1B, index 1) and give it delay 2 (mode 0x1A, index 127 -> 300/127 = 2).
        RpnsScriptVm.Execute(Command(542, 0x1B, 1), scene.PurchasePads!.VmState);
        RpnsScriptVm.Execute(Command(542, 0x1A, 127), scene.PurchasePads!.VmState);
        Assert.Equal(0xA0, node.Flags);
        Assert.Equal(2, node.Timer);

        var expectedSecondary = new SecondaryPrng(SecondaryPrng.DefaultSeed);

        // Frame clock 1 (1 & 7 = 1): Timer 2 -> 1, no underflow yet.
        // Frame clock 2 (2 & 7 = 2): Timer 1 -> 0xFF (underflow), flips 0 -> 1, reloads (draw0 & 0xF) + 1 = 2.
        StepBoth(scene, baseline, camera);
        Assert.Equal(0, node.CurrentFrame);
        Assert.Equal(1, node.Timer);

        StepBoth(scene, baseline, camera);
        int draw0 = expectedSecondary.Next();
        Assert.Equal(1, node.CurrentFrame);
        Assert.Equal((draw0 & 0xF) + 1, node.Timer);

        // Frame clock 3 (3 & 7 = 3): Timer 2 -> 0xFF (underflow), flips 1 -> 0, reloads (draw1 & 0x7F) + 1 = 117.
        StepBoth(scene, baseline, camera);
        int draw1 = expectedSecondary.Next();
        Assert.Equal(0, node.CurrentFrame);
        Assert.Equal((draw1 & 0x7F) + 1, node.Timer);

        // LevelScene's secondary stream advanced by those exact two draws, while the primary stream stayed put.
        Assert.Equal(expectedSecondary.Next(), scene.SecondaryRandom.Next());
        for (int i = 0; i < 10; i++)
            Assert.Equal(baseline.CsacSpawner!.Random.Next(), scene.CsacSpawner!.Random.Next());
    }

    private static void StepBoth(LevelScene scene, LevelScene baseline, LevelCamera camera)
    {
        scene.AdvanceDrawFrame();
        baseline.AdvanceDrawFrame();
        scene.Render(camera);
        baseline.Render(camera);
    }
}
