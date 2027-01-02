using FutureCop.Assets;
using FutureCop.Game;
using FutureCop.Game.Mech;
using FutureCop.View;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Todo 162: the type-25 mover command queue compaction of gProcessMoverCommands.c:36-49
/// (func_8002F280). The scan reads the four opcode/argument pairs at +0x0C without trusting slot
/// order: every 0x50 pair writes its argument to the direction byte (+0xA1) and
/// gRemoveEntityCommand shifts the later pairs down while i stays put, so within one pass the last
/// direction wins and unknown opcodes survive in place; a full queue of unknown opcodes consumes
/// nothing. The vectors mirror the C leaf suite (@leaf 8002F280,
/// tests/host/leaf_century_d_harness.c:431-462) and run through the production path of a retail UN
/// scene: the script hook of LevelScene.cs:669-675 (gSendCommandByTag) queues via
/// MoverObject.TryQueueCommand, and the scene frame steps the mover once its first opcode is
/// nonzero (gStepMoverObject.c:120 -> gProcessMoverCommands).
/// </summary>
public sealed class MoverCommandCompactionTests
{
    private const int UnGateId = 348;

    private static string Un()
    {
        string? disc = LevelTerrainTests.FindDisc();
        Assert.NotNull(disc);
        string mis = Path.Combine(disc!, "CW", "UN.MIS");
        Assert.True(File.Exists(mis), mis);
        return mis;
    }

    private static void Frame(LevelScene scene)
    {
        var words = new uint[2];
        MechInput.RefreshPadWords(words, PadButtons.None, PadMapping.Default);
        uint translated = MechInput.TranslatePadButtons(words[0], players: 1, words[1]);
        scene.HeldButtons = PadButtons.None;
        scene.HeldPadWord = translated;
        scene.AdvanceSoloFrame(RetailClock.TicksPerFrame, 1, translated, AnalogPad.Digital);
    }

    /// <summary>
    /// Retail UN scene with the type-25 gate 348 at rest (mode 4, options 0, at the start angle 0,
    /// gInitMoverObject.c:132-148) and the mission walker parked beside it, so the active cull flags
    /// the mover (0x20000000) and the frame's message-6 broadcast steps it (MoverObject.OnMessage
    /// case 6).
    /// </summary>
    private static (LevelScene Scene, MoverObject Mover) RestingGateScene()
    {
        string mis = Un();
        var scene = new LevelScene(mis);
        scene.EnableObjectives();
        var mover = Assert.Single(scene.ObjectRegistry.Movers, m => m.Record.Id == UnGateId);
        Assert.Equal(4, mover.Mode);
        Assert.Equal(0, mover.Options);
        Assert.Equal((byte)0, mover.Direction);
        Assert.All(mover.CommandSlots, s => Assert.Equal((byte)0, s.Op));
        scene.EnableMechMovement();
        var walker = Assert.IsType<MechBody>(scene.Walker);
        int ground = LevelGround.Height(scene.Map, mover.X, 0x100000, mover.Z, out _);
        (walker.X, walker.Y, walker.Z) = (mover.X + 0x1000, ground, mover.Z);
        return (scene, mover);
    }

    /// <summary>
    /// Routes every pair through the production script hook (LevelScene.cs:669-675 ->
    /// MoverObject.TryQueueCommand) and proves the queue holds all pairs before the frame may
    /// compact them.
    /// </summary>
    private static void Enqueue(LevelScene scene, MoverObject mover, params (int Op, int Arg)[] pairs)
    {
        var pads = Assert.IsType<PurchasePadSystem>(scene.PurchasePads);
        Assert.NotNull(pads.VmState.OnCommandByTag);
        foreach (var (op, arg) in pairs)
            pads.VmState.OnCommandByTag!(UnGateId, op, arg);
        for (int i = 0; i < pairs.Length; i++)
        {
            Assert.Equal((byte)pairs[i].Op, mover.CommandSlots[i].Op);
            Assert.Equal((byte)pairs[i].Arg, mover.CommandSlots[i].Arg);
        }
        for (int i = pairs.Length; i < mover.CommandSlots.Count; i++)
            Assert.Equal((byte)0, mover.CommandSlots[i].Op);
    }

    [RetailFact]
    public void MixedQueueKeepsTheUnknownPairAndAppliesTheLastDirection()
    {
        var (scene, mover) = RestingGateScene();
        // C leaf vector 1: [(0x50,9), (0x11,3), (0x50,5)]. Each 0x50 consumption compacts the queue
        // under an unchanged i, so the scan re-reads the shifted pair: direction 5 wins, the unknown
        // pair shifts down to slot 0, and slots 1..3 lose their opcodes.
        Enqueue(scene, mover,
            (MoverObject.DirectionCommand, 9),
            (0x11, 3),
            (MoverObject.DirectionCommand, 5));
        Frame(scene); // one production frame: the step runs gProcessMoverCommands once
        Assert.Equal((byte)5, mover.Direction);
        Assert.Equal((byte)0x11, mover.CommandSlots[0].Op);
        Assert.Equal((byte)3, mover.CommandSlots[0].Arg);
        for (int i = 1; i < mover.CommandSlots.Count; i++)
            Assert.Equal((byte)0, mover.CommandSlots[i].Op);
    }

    [RetailFact]
    public void FourConsecutiveDirectionCommandsLeaveTheLastArgumentAsTheDirection()
    {
        var (scene, mover) = RestingGateScene();
        // C leaf vector 2: four 0x50 pairs. Every consumption shifts the next pair into slot 0 and
        // leaves i unchanged, so the scan keeps re-reading slot 0 until the terminator: the queue is
        // fully compacted, the last argument wins as the direction (4 differs from the start value 0
        // and from the first argument 1), and no opcode survives.
        Enqueue(scene, mover,
            (MoverObject.DirectionCommand, 1),
            (MoverObject.DirectionCommand, 2),
            (MoverObject.DirectionCommand, 3),
            (MoverObject.DirectionCommand, 4));
        Frame(scene);
        Assert.Equal((byte)4, mover.Direction);
        Assert.All(mover.CommandSlots, s => Assert.Equal((byte)0, s.Op));
    }

    [RetailFact]
    public void FullQueueOfUnknownOpcodesConsumesNothing()
    {
        var (scene, mover) = RestingGateScene();
        // C leaf vector 3: a full queue of opcodes gProcessMoverCommands does not consume. The scan
        // steps i past all four pairs and exits at the bound; nothing is removed and the direction
        // byte stays untouched.
        var pairs = new (int Op, int Arg)[] { (0x11, 1), (0x12, 2), (0x13, 3), (0x14, 4) };
        Enqueue(scene, mover, pairs);
        byte before = mover.Direction;
        Frame(scene);
        Assert.Equal(before, mover.Direction);
        for (int i = 0; i < pairs.Length; i++)
        {
            Assert.Equal((byte)pairs[i].Op, mover.CommandSlots[i].Op);
            Assert.Equal((byte)pairs[i].Arg, mover.CommandSlots[i].Arg);
        }
    }
}