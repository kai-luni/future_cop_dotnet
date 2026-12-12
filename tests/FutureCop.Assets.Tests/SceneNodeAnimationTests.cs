using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The frame selection of the Cact type-0x60 node pass (<c>gDrawCellWindowModels.c:154-183</c>): the
/// frame index comes from the frame clock, the delay <c>node +0x4D</c> (<c>300 / rate</c>, 0xFF for
/// rate 1, 0 for rate 0) and the model's frame count, in the plain, triangle-wave and ping-pong modes.
/// </summary>
/// <remarks>
/// Fixture limit: no shipped scene node reaches the ping-pong (<c>flags &amp; 0x20</c>) or the
/// triangle-wave (<c>flags &amp; 0x04</c>) mode with a non-zero rate, so those two branches are
/// covered by driving <see cref="SceneNodeState.StepFrame"/> directly instead of through a rendered
/// frame. OV's two <c>0x30</c> nodes carry rate 0 and never advance.
/// </remarks>
public sealed class SceneNodeAnimationTests
{
    private static string Pa(string name)
        => Path.Combine(Path.GetDirectoryName(LevelSceneRetirementTests.FindMission()!)!, name);

    private static string Cw(string name)
        => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(LevelSceneRetirementTests.FindMission()!)!)!, "CW", name);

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
        return pass;
    }

    /// <summary>
    /// HK node 123: rate 8, so the delay is <c>300 / 8 = 37</c>, and model 61 carries 9 vertex frames.
    /// The plain branch wraps over <c>37 * 9 = 333</c> clock ticks, giving frame 0 at clock 0, frame 2 at
    /// clock 100 (<c>100 / 37</c>) and frame 1 at clock 400 (<c>(400 % 333) / 37</c>).
    /// </summary>
    [RetailFact]
    public void HkNodeFollowsTheClockOverNineFrames()
    {
        var scene = SceneAt(Pa("HK.MIS"), 123);
        var prop = scene.ObjectRegistry.SceneProps.Single(p => p.Id == 123);
        var model = scene.ModelById(prop.ModelId)!;
        var node = scene.SceneNodeStateOf(123)!;
        Assert.Equal(8, prop.AnimateRate);
        Assert.Equal(37, node.Timer);
        Assert.Equal(9, (int)(model.Flags & 0xFFFFu));
        Assert.Equal(9, model.Vertices.Count);
        Assert.Equal(0, node.Flags & 0x0C); // neither the frozen bit nor a wave mode

        Assert.Equal(0, PassAt(scene, 123, 0).Frame);
        Assert.Equal(2, PassAt(scene, 123, 100).Frame);
        Assert.Equal(1, PassAt(scene, 123, 400).Frame);
        Assert.Equal(1, node.CurrentFrame);

        // The drawn chunk is the one the frame names, so the frame is not merely reported: the node
        // moved off the first 4DVL chunk onto chunk 2.
        Assert.Equal(2, node.CurrentFrame + 1);
        Assert.True(model.Vertices.ContainsKey(2));
        Assert.NotEqual(model.Vertices[1], model.Vertices[2]);
    }

    /// <summary>
    /// The census the frame count rests on: 45 HK nodes animate (23 on model 61, 22 on model 62), each
    /// model's flag word low half is 9 and each has 9 vertex chunks; M3A's 12 nodes share model 42 with
    /// 6 frames; JOKE's 6 animated nodes are 2 on model 60 (15 frames) and 4 on model 82 (10 frames).
    /// </summary>
    [RetailFact]
    public void AnimatedNodeCensusMatchesTheModelFrameCounts()
    {
        var hk = new MisFile(Pa("HK.MIS"));
        var hkNodes = MissionEntities.Load(hk)
            .Where(r => r.Container == EntityContainer.Cact && r.Type == 0x60 && r.U8(0x1E) != 0).ToList();
        Assert.Equal(45, hkNodes.Count);
        Assert.Equal(23, hkNodes.Count(n => n.Model() == 61));
        Assert.Equal(22, hkNodes.Count(n => n.Model() == 62));
        Assert.All(hkNodes, n => Assert.Equal(9, (int)(hk.Models.Single(m => m.Id == n.Model()).Flags & 0xFFFFu)));
        Assert.All(hkNodes, n => Assert.Equal(9, hk.Models.Single(m => m.Id == n.Model()).Vertices.Count));

        var joke = new MisFile(Pa("JOKE.MIS"));
        var jokeNodes = MissionEntities.Load(joke)
            .Where(r => r.Container == EntityContainer.Cact && r.Type == 0x60 && r.U8(0x1E) != 0).ToList();
        Assert.Equal(6, jokeNodes.Count);
        Assert.All(jokeNodes, n =>
        {
            var model = joke.Models.Single(m => m.Id == n.Model());
            Assert.Equal((int)(model.Flags & 0xFFFFu), model.Vertices.Count);
        });
        Assert.Equal(new[] { 134, 135, 343, 344, 345, 346 }, jokeNodes.Select(n => n.Id));
        Assert.Equal(new[] { 15, 14, 14, 13, 15, 16 }, jokeNodes.Select(n => n.U8(0x1E)));
    }

    /// <summary>
    /// M3A model 42: the ambiguity of the todo is the 12 <c>3DBB</c> records against 6 vertex frames. The
    /// chunk index gives 2 collision part groups (<c>Model.CollisionPartCount</c> is the <c>3DBB</c> chunk
    /// index), so the 12 records are 2 parts times 6 frames and the frame index maps to vertex chunk
    /// <c>frame + 1</c> exactly as on HK. Rate 10 gives delay 30 over 6 frames: frame 3 at clock 100,
    /// frame 1 at clock 400 (<c>(400 % 180) / 30</c>).
    /// </summary>
    [RetailFact]
    public void M3aModel42MapsItsSixVertexFramesByPartGroup()
    {
        var file = new MisFile(Cw("M3A.MIS"));
        var model = file.Models.Single(m => m.Id == 42);
        Assert.Equal(6, (int)(model.Flags & 0xFFFFu));
        Assert.Equal(6, model.Vertices.Count);
        Assert.Equal(6, model.FrameBounds.Count / model.CollisionPartCount);
        Assert.Equal(2, model.CollisionPartCount);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, model.Vertices.Keys.OrderBy(k => k));

        var scene = SceneAt(Cw("M3A.MIS"), 187);
        var node = scene.SceneNodeStateOf(187)!;
        Assert.Equal(10, scene.ObjectRegistry.SceneProps.Single(p => p.Id == 187).AnimateRate);
        Assert.Equal(30, node.Timer);
        Assert.Equal(0, PassAt(scene, 187, 0).Frame);
        Assert.Equal(3, PassAt(scene, 187, 100).Frame);
        Assert.Equal(1, PassAt(scene, 187, 400).Frame);
    }

    /// <summary>
    /// A rate of 0 leaves the delay at 0, so <c>:155</c> skips the whole animation: JOKE node 344's model
    /// 82 has 10 frames but stays on frame 0 across the clock. The JOKE node with the highest delay to
    /// compare against is node 343 (rate 14, delay 21, frame 4 at clock 100).
    /// </summary>
    [RetailFact]
    public void RateZeroKeepsFrameZeroAndARealRateAdvances()
    {
        var scene = SceneAt(Pa("JOKE.MIS"), 344);
        var model = scene.ModelById(scene.ObjectRegistry.SceneProps.Single(p => p.Id == 344).ModelId)!;
        Assert.Equal(10, (int)(model.Flags & 0xFFFFu));
        Assert.Equal(23, scene.SceneNodeStateOf(344)!.Timer);
        Assert.Equal(0, PassAt(scene, 344, 0).Frame);
        Assert.Equal(4, PassAt(scene, 344, 100).Frame);
        Assert.Equal(7, PassAt(scene, 344, 400).Frame); // (400 % 230) / 23

        var still = SceneAt(Cw("M3A.MIS"), 62);
        var staticNode = still.SceneNodeStateOf(62)!;
        staticNode.Timer = 0; // the only way a shipped node is static: the record's rate byte is 0
        var at0 = PassAt(still, 62, 0);
        var at400 = PassAt(still, 62, 400);
        Assert.Equal(0, at0.Frame);
        Assert.Equal(at0.Frame, at400.Frame);
    }

    /// <summary>
    /// The triangle wave of <c>:171-177</c> on the same HK node: with the wave bit set, the signed clock
    /// remainder spans <c>2 * 37 * 8 = 592</c> ticks and the index past the last frame folds back through
    /// <c>k = frames - 2</c>, so clock 440 (<c>440 / 37 = 11</c>) draws frame 5 rather than wrapping.
    /// </summary>
    [RetailFact]
    public void TriangleWaveFoldsBackAtTheLastFrame()
    {
        var scene = SceneAt(Pa("HK.MIS"), 123);
        var model = scene.ModelById(scene.ObjectRegistry.SceneProps.Single(p => p.Id == 123).ModelId)!;
        var node = scene.SceneNodeStateOf(123)!;
        node.Flags |= 0x04; // the record's +0x1D bit 2; no shipped animated HK node carries it
        Assert.Equal(0, node.StepFrame(0, model, null));
        Assert.Equal(5, node.StepFrame(440, model, null)); // 11 -> 7 - (11 - 9)
        Assert.Equal(0, node.StepFrame(600, model, null)); // 600 % 592 = 8 -> 0
        Assert.Equal(1, node.StepFrame(560, model, null)); // 560 / 37 = 15 -> 7 - (15 - 9)
    }

    /// <summary>
    /// The ping-pong countdown of <c>:157-170</c>: the delay loses the low three clock bits, a value in
    /// 1..0xF0 keeps counting, and an underflow flips the frame and reloads the delay from
    /// <c>func_800196C4</c> (<c>&amp; 0xF</c> for the 0-to-1 flip, <c>&amp; 0x7F</c> for 1-to-0).
    /// </summary>
    [RetailFact]
    public void PingPongReloadsItsDelayFromTheRandomSource()
    {
        var scene = SceneAt(Pa("HK.MIS"), 123);
        var model = scene.ModelById(scene.ObjectRegistry.SceneProps.Single(p => p.Id == 123).ModelId)!;
        var node = scene.SceneNodeStateOf(123)!;
        node.Flags |= 0x20;

        node.Timer = 0x40;
        Assert.Equal(0, node.StepFrame(5, model, () => 0x2A));
        Assert.Equal(0x3B, node.Timer); // 0x40 - 5: still counting
        Assert.Equal(0, node.CurrentFrame);

        node.Timer = 3;
        Assert.Equal(1, node.StepFrame(5, model, () => 0x2A)); // 3 - 5 wraps: flip to 1
        Assert.Equal(0xB, node.Timer); // (0x2A & 0xF) + 1

        node.Timer = 1;
        Assert.Equal(0, node.StepFrame(5, model, () => 0x2A)); // 1 - 5 wraps: flip to 0
        Assert.Equal(0x2B, node.Timer); // (0x2A & 0x7F) + 1
    }
}
