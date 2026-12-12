using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Script op 62 (<c>gSendSceneNodeCommandById</c>, <c>func_800841C4</c>): the VM dispatch of
/// <c>80069D68.c:401-403</c> and the three command bodies the original implements
/// (<c>gSendSceneNodeCommandById.c:86-127</c>) on the Cact type-0x60 nodes of CW/OV.MIS.
/// </summary>
/// <remarks>
/// Fixture limit: OV has no supported WALK spawn record in the port ("Actor 19 has no supported WALK
/// spawn record"), so these tests cannot walk into zone 532 and let the trigger system run the zone.
/// They drive the same shipped script through the scene's live script state
/// (<see cref="LevelScene.PurchasePads"/>'s <see cref="RpnsPadSystem"/> state), which is the state the
/// zone trigger would use, and they state that limit here.
/// </remarks>
public sealed class SceneNodeCommandTests
{
    private static readonly int[] Hidden = { 534, 535, 536, 537, 538, 539, 540, 541, 542, 543 };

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

    /// <summary>Op 3 pushes a 16-bit id, op 2 a value in 0x80..0xFF, op 1 the complement of a byte.</summary>
    private static void Run(LevelScene scene, params byte[] script)
    {
        Assert.Equal(0, script[^1]);
        RpnsScriptVm.Execute(script.AsSpan(), scene.PurchasePads!.VmState);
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
    /// The call site loads <c>$a0 = c</c> (the id), <c>$a1 = b</c> (the mode) and <c>$a2 = a</c> (the
    /// index), so the hook receives (id, mode, index) - the order the two neighbouring engine commands
    /// use and the <c>(c, b, a)</c> the read-only decompilation prints at
    /// <c>gInterpretEntityScript.c:402</c>.
    /// </summary>
    [Fact]
    public void Op62DeliversIdModeAndIndex()
    {
        var state = new RpnsVmState();
        var calls = new List<(int Id, int Mode, int Index)>();
        state.OnSceneNodeCommandById = (id, mode, index) => calls.Add((id, mode, index));

        // 534 (op 3), 0x1B (op 2), 1 (op 80), 62. The script leaves the operand stack at its initial
        // depth word, so the interpreter returns that word (80069D68.c:170-171,414-415).
        Assert.Equal(1, RpnsScriptVm.Execute(new byte[] { 0x03, 0x02, 0x16, 0x9B, 0x81, 0x3E, 0 }, state));

        var call = Assert.Single(calls);
        Assert.Equal((534, 0x1B, 1), call);
    }

    /// <summary>
    /// OV zone 532's own shipped script (Cact 532, script slot 0) sends ten op-62 commands with
    /// <c>0x1B</c> and index 1, which clears the hide bit of nodes 534-543, and a following hide
    /// command (<c>0x1B</c> with index 0) sets it again.
    /// </summary>
    [RetailFact]
    public void OvZone532ScriptShowsTheTenHiddenNodesAndAHideSetsThemAgain()
    {
        var scene = OvSceneAtNode(534);
        var file = new MisFile(OvMission());
        var pool = RpnsPool.Extract(file.Bytes)!;
        var zone = MissionEntities.Load(file).Single(r => r.Id == 532);
        Assert.Equal(95, zone.Type);
        Assert.NotEqual(0, zone.Scripts[0]);
        Assert.All(Hidden, id => Assert.True(scene.SceneNodeStateOf(id)!.Hidden));

        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.DoesNotContain(scene.SceneNodePasses, p => Hidden.Contains(p.Id));

        var state = scene.PurchasePads!.VmState;
        RpnsScriptVm.Execute(pool.Slice(zone.Scripts[0]), state);

        Assert.All(Hidden, id => Assert.False(scene.SceneNodeStateOf(id)!.Hidden));
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        var shown = scene.SceneNodePasses.Where(p => Hidden.Contains(p.Id) && p.Drawn).Select(p => p.Id).ToArray();
        Assert.NotEmpty(shown);

        Run(scene, Command(534, 0x1B, 0));
        Assert.True(scene.SceneNodeStateOf(534)!.Hidden);
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.DoesNotContain(scene.SceneNodePasses, p => p.Id == 534);
    }

    /// <summary>
    /// The shipped hide scripts: each of the twelve OV type-6 props runs
    /// <c>03 02 xx 9B 80 3E</c>, i.e. op 62 with mode <c>0x1B</c> and index 0 for one node id.
    /// </summary>
    [RetailFact]
    public void OvType6ScriptsHideTheirNodes()
    {
        var scene = OvSceneAtNode(534);
        var file = new MisFile(OvMission());
        var pool = RpnsPool.Extract(file.Bytes)!;
        var records = MissionEntities.Load(file);
        var expected = new (int Record, int Node)[]
        {
            (196, 209), (205, 204), (507, 436), (508, 202), (509, 207), (510, 214),
            (515, 225), (758, 261), (760, 759), (761, 262), (762, 263), (763, 264),
        };
        var state = scene.PurchasePads!.VmState;
        foreach (var (recordId, nodeId) in expected)
        {
            var record = records.Single(r => r.Id == recordId);
            Assert.Equal(6, record.Type);
            Assert.NotEqual(0, record.Scripts[1]);
            Assert.False(scene.SceneNodeStateOf(nodeId)!.Hidden);

            RpnsScriptVm.Execute(pool.Slice(record.Scripts[1]), state);

            Assert.True(scene.SceneNodeStateOf(nodeId)!.Hidden, $"type-6 {recordId} did not hide node {nodeId}");
        }
    }

    /// <summary>
    /// The command bodies of <c>gSendSceneNodeCommandById.c:86-127</c> on one real node: <c>0x1B</c>
    /// toggles the hide bit, <c>0x1A</c> writes the frame delay <c>0x12C / index</c> and bit 0x08, and
    /// <c>0x19</c> rewrites the sound deadline +0x50 and clears the low flag bits before retiring the
    /// node with a zero index.
    /// </summary>
    [RetailFact]
    public void SceneNodeCommandsRewriteTheNodeWords()
    {
        var scene = OvSceneAtNode(534);
        var node = scene.SceneNodeStateOf(534)!;
        Assert.Equal(0x90, node.Flags); // record 0x10 (hidden) plus the static-node bit 0x80
        Assert.Equal(0, node.Timer); // OV nodes carry no animation rate

        Run(scene, Command(534, 0x1B, 1));
        Assert.Equal(0x80, node.Flags);
        Run(scene, Command(534, 0x1A, 16));
        Assert.Equal(300 / 16, node.Timer);
        Assert.Equal(0x80, node.Flags);
        Run(scene, Command(534, 0x1A, 0));
        Assert.Equal(0x88, node.Flags);
        Run(scene, Command(534, 0x1B, 0));
        Assert.Equal(0x98, node.Flags);

        Run(scene, Command(534, 0x19, 2));
        Assert.Equal(unchecked(scene.PurchaseFrameTime + 600), node.SoundTime);
        Assert.Equal(0x18, node.Flags); // 0x98 & 0x7F: the static sweep bit is gone too
        Run(scene, Command(534, 0x19, -1));
        Assert.Equal(-1, node.SoundTime);

        Run(scene, Command(534, 0x19, 0));
        Assert.True(node.Retired);
        Assert.Null(scene.SceneNodeStateOf(534));
        scene.Render(new LevelCamera(0.0, 20.0, 0x1200));
        Assert.DoesNotContain(scene.SceneNodePasses, p => p.Id == 534);
    }

    /// <summary>
    /// An id that no node carries and a command byte the original does not implement both return
    /// without touching any node (<c>gSendSceneNodeCommandById.c:71,79-81</c>).
    /// </summary>
    [RetailFact]
    public void UnknownIdAndUnknownCommandAreNoOps()
    {
        var scene = OvSceneAtNode(534);
        var before = scene.ObjectRegistry.SceneProps
            .ToDictionary(p => p.Id, p => (scene.SceneNodeStateOf(p.Id)!.Flags, scene.SceneNodeStateOf(p.Id)!.Timer));

        Run(scene, Command(767, 0x1B, 1)); // no OV node carries id 767
        Run(scene, Command(534, 0x7F, 1)); // 0x7F is not one of 0x19/0x1A/0x1B
        Run(scene, Command(534, 0x1C, 0));

        var after = scene.ObjectRegistry.SceneProps
            .ToDictionary(p => p.Id, p => (scene.SceneNodeStateOf(p.Id)!.Flags, scene.SceneNodeStateOf(p.Id)!.Timer));
        Assert.Equal(before, after);
        Assert.True(scene.SceneNodeStateOf(534)!.Hidden);
    }
}
