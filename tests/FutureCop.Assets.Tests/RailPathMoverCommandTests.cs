using System.Reflection;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Ports <c>gProcessPathMoverCommands</c> (<c>func_8004F188</c>),
/// <c>tests/host/leaf_render_harness.c:673</c>.
/// </summary>
public sealed class RailPathMoverCommandTests
{
    [Fact]
    public void FourHandledCommandsCompactFromTheHead()
    {
        PathNode[] nodes = { new(), new() { NodeFlags = 0x07 }, new() { NodeFlags = 0x01 }, new() };
        var network = new PathNetwork(7, nodes);
        var record = new EntityRecord(1, 5, 0, 0, 0, 0, 100, 0, EntityContainer.Csac, 0, 0,
            new byte[0x47], new[] { 0, 0, 0 }, Array.Empty<ResourceReference>());
        var mover = new RailPathMover();
        mover.Initialize(record, network, () => 0);
        Assert.Same(network, mover.Network);

        mover.Flags = 0xA5000040;
        mover.BaseSpeed = 0x77;
        mover.TargetSpeed = 0;
        mover.CurrentSpeed = 0x55;
        Queue(mover, (3, 7), (19, 1), (21, 2), (20, 1));

        mover.ProcessCommands();

        Assert.Equal(7, mover.TargetArg);
        Assert.Equal(0xA2000000u, mover.Flags);
        Assert.Equal(0x77, mover.TargetSpeed);
        Assert.Equal(0x03, nodes[2].NodeFlags);
        Assert.Equal(0x05, nodes[1].NodeFlags);
        Assert.Equal(0x55, mover.CurrentSpeed);
        // All four must have been removed without skipping the command shifted into slot 0.
        AssertSlots(mover, (0, 1), (0, 1), (0, 1), (0, 1)); // gRemoveEntityCommand.c:58 preserves the trailing argument
    }

    [Fact]
    public void ThreeHandledCommandsCompactFromSlotOneAndKeepUnknownHead()
    {
        var mover = new RailPathMover { Flags = 0x0F000000, CurrentSpeed = 0x55 };
        Queue(mover, (8, 9), (19, 0), (22, 30), (15, 0x80));

        mover.ProcessCommands();

        Assert.Equal(0x0E000040u, mover.Flags);
        Assert.Equal(0, mover.CurrentSpeed);
        Assert.Equal(65, mover.BaseSpeed);
        Assert.Equal(0x80, mover.TargetArg);
        AssertSlots(mover, (8, 9), (0, 0x80), (0, 0x80), (0, 0x80)); // gRemoveEntityCommand.c:52-58
    }

    [Fact]
    public void FourUnknownCommandsStayQueuedAndThereIsNoFifthSlot()
    {
        var mover = new RailPathMover();
        Queue(mover, (8, 0), (9, 0), (16, 0), (23, 0));

        // The C fixture has a decoy command after slot 3. Managed storage cannot hold it.
        Assert.False(mover.TryQueueCommand(1, 0x33));
        mover.ProcessCommands();

        Assert.Equal(0, mover.TargetArg);
        AssertSlots(mover, (8, 0), (9, 0), (16, 0), (23, 0));
    }

    [Fact]
    public void ZeroHeadTerminatesWithoutRemovingLaterCommands()
    {
        var mover = new RailPathMover();
        Queue(mover, (1, 0), (1, 5), (1, 5), (1, 5));
        // TryQueueCommand fills the first empty slot, so seed the fixture's hole directly.
        Slots(mover, "_cmdOp")[0] = 0;

        mover.ProcessCommands();

        Assert.Equal(0, mover.TargetArg);
        AssertSlots(mover, (0, 0), (1, 5), (1, 5), (1, 5));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    public void ModeOpcodesReplaceOnlyTheModeNibbleAndCopyTheArgument(byte opcode)
    {
        var mover = new RailPathMover { Flags = 0xAFFFFFFF };
        Queue(mover, (opcode, 0x80));

        mover.ProcessCommands();

        Assert.Equal(0xA0FFFFFFu | ((uint)(opcode - 1) << 24), mover.Flags);
        Assert.Equal(0x80, mover.TargetArg);
        AssertSlots(mover, (0, 0), (0, 0), (0, 0), (0, 0));
    }

    private static void Queue(RailPathMover mover, params (byte Op, byte Arg)[] commands)
    {
        foreach (var (op, arg) in commands)
            Assert.True(mover.TryQueueCommand(op, arg));
    }

    private static void AssertSlots(RailPathMover mover, params (byte Op, byte Arg)[] expected)
    {
        Assert.Equal(expected, Slots(mover, "_cmdOp").Zip(Slots(mover, "_cmdArg")));
    }

    private static byte[] Slots(RailPathMover mover, string name) =>
        (byte[])typeof(EntityCommandQueue).GetProperty(name == "_cmdOp" ? "RawOps" : "RawArgs", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(typeof(RailPathMover).GetField("_commands", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(mover))!;
}
