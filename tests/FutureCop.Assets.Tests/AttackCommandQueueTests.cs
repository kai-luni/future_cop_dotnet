using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Pins the 4-slot attack command queue of an entity (+0x0C): the walk of
/// func_8005FFB8 gApplyAttackCommands (8005FFB8.c:61-108) and the compaction of
/// func_8002A5B4 gRemoveEntityCommand (8002A5B4.c:40-58). Handled opcodes are removed
/// WITHOUT advancing the index, so the compacted successor is re-examined in the same pass.
/// </summary>
public class AttackCommandQueueTests
{
    private const byte Unrecognised = 0x30;

    private static AttackCommandQueue Queue(params (byte Op, byte Arg)[] commands)
    {
        var q = new AttackCommandQueue();
        for (int i = 0; i < commands.Length; i++)
        {
            q.Ops[i] = commands[i].Op;
            q.Args[i] = commands[i].Arg;
        }
        return q;
    }

    private static AttackDefinitionTable Table() => new(new[]
    {
        new AttackDefinition { Key = 0x10, Type = 1, W02 = 0x1111 },
        new AttackDefinition { Key = 0x11, Type = 1, W02 = 0x2222 },
    });

    private static byte[] ClearedOps => new byte[] { 0, 0, 0, 0 };

    // 8005FFB8.c:80-87: opcodes 0x1F..0x23 write the class byte and the argument word.
    [Theory]
    [InlineData(0x1F)]
    [InlineData(0x20)]
    [InlineData(0x21)]
    [InlineData(0x22)]
    [InlineData(0x23)]
    public void ClassValueOpcodesWriteTargetClassAndArgument(int op)
    {
        var slot = new AttackSlot { TargetClass06 = 0x77, Value08 = 0x9999 };
        var q = Queue(((byte)op, 0x5A));
        EnemyAttackScheduler.ApplyCommands(slot, q, Table());
        Assert.Equal((byte)(op - 0x1E), slot.TargetClass06);
        Assert.Equal((ushort)0x5A, slot.Value08);
        Assert.Equal(ClearedOps, q.Ops);
    }

    // 8005FFB8.c:88-94: arg 0 sets flag 0x100, any other arg clears it; other bits survive.
    [Theory]
    [InlineData(0, (ushort)0x0000, (ushort)0x0100)]
    [InlineData(0, (ushort)0x8001, (ushort)0x8101)]
    [InlineData(1, (ushort)0x8100, (ushort)0x8000)]
    [InlineData(0xFF, (ushort)0x0100, (ushort)0x0000)]
    public void FlagOpcodeSetsOrClearsBit0100(int arg, ushort before, ushort expected)
    {
        var slot = new AttackSlot { Flags = before };
        var q = Queue((0x1E, (byte)arg));
        EnemyAttackScheduler.ApplyCommands(slot, q, Table());
        Assert.Equal(expected, slot.Flags);
        Assert.Equal(ClearedOps, q.Ops);
    }

    // 8005FFB8.c:95-101 with func_8005FF70: opcode 0x26 switches the definition by key
    // and copies the entry's +0x02 word into the +0x20 gate.
    [Fact]
    public void DefinitionOpcodeSwitchesTheAttackDefinition()
    {
        var table = Table();
        var slot = new AttackSlot { Definition = table.Entries[0], AmmoGate20 = 0x1111 };
        var q = Queue((0x26, 0x11));
        EnemyAttackScheduler.ApplyCommands(slot, q, table);
        Assert.Same(table.Entries[1], slot.Definition);
        Assert.Equal((short)0x2222, slot.AmmoGate20);
        Assert.Equal(ClearedOps, q.Ops);
    }

    // 8005FFB8.c:75-77: opcode 0 ends the walk; the slots behind it are neither applied nor moved.
    [Fact]
    public void TrailingOpcodeZeroStopsTheWalk()
    {
        var slot = new AttackSlot { Definition = Table().Entries[0], TargetClass06 = 0x77, Value08 = 0x9999 };
        var q = Queue((0x20, 0x11), (0x00, 0x7F), (0x23, 0x99), (0x21, 0x22));
        EnemyAttackScheduler.ApplyCommands(slot, q, Table());
        Assert.Equal((byte)2, slot.TargetClass06);       // only (0x20, 0x11) applied
        Assert.Equal((ushort)0x11, slot.Value08);
        Assert.Equal(new byte[] { 0x00, 0x23, 0x21, 0x00 }, q.Ops); // compacted once, then stopped
        Assert.Equal((byte)0x99, q.Args[1]);             // (0x23, 0x99) still queued behind the zero
        Assert.Equal((byte)0x22, q.Args[2]);             // (0x21, 0x22) shifted down, not consumed
    }

    // 8005FFB8.c:107: the consumed slot is removed without advancing i, so three consecutive
    // handled opcodes are all consumed in ONE call and the queue ends cleared.
    [Fact]
    public void ConsecutiveHandledOpcodesAreAllConsumedInOneCall()
    {
        var table = Table();
        var slot = new AttackSlot { Definition = table.Entries[1], Flags = 0 };
        var q = Queue((0x1E, 0x00), (0x22, 0x77), (0x26, 0x10));
        EnemyAttackScheduler.ApplyCommands(slot, q, table);
        Assert.Equal(ClearedOps, q.Ops);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, q.Args);
        Assert.Equal((ushort)0x100, slot.Flags);           // (0x1E, 0) applied
        Assert.Equal((byte)4, slot.TargetClass06);        // (0x22, 0x77) applied: 0x22 - 0x1E
        Assert.Equal((ushort)0x77, slot.Value08);
        Assert.Same(table.Entries[0], slot.Definition);    // (0x26, 0x10) applied
        Assert.Equal((short)0x1111, slot.AmmoGate20);
    }

    // 8005FFB8.c:102-105: an unrecognised opcode advances the index and stays queued; the walk
    // goes on to the slot behind it, which is consumed at the advanced index.
    [Fact]
    public void UnrecognisedOpcodeStaysQueuedAndTheWalkContinuesBehindIt()
    {
        var table = Table();
        var slot = new AttackSlot { Definition = table.Entries[0], AmmoGate20 = 0x1111 };
        var q = Queue((0x21, 0x40), (Unrecognised, 0xAA), (0x22, 0x55), (0x26, 0x11));
        EnemyAttackScheduler.ApplyCommands(slot, q, table);
        Assert.Equal(new byte[] { Unrecognised, 0x00, 0x00, 0x00 }, q.Ops);
        Assert.Equal((byte)0xAA, q.Args[0]);
        Assert.Equal((byte)4, slot.TargetClass06);        // last class write wins (0x22, 0x55)
        Assert.Equal((ushort)0x55, slot.Value08);
        Assert.Same(table.Entries[1], slot.Definition);
        Assert.Equal((short)0x2222, slot.AmmoGate20);
    }

    // 8002A5B4.c:48-58: later slots shift down by one, the trailing opcode is cleared.
    [Theory]
    [InlineData(0, new byte[] { 0x22, 0x33, 0x44, 0x00 }, new byte[] { 0xA2, 0xA3, 0xA4 })]
    [InlineData(2, new byte[] { 0x11, 0x22, 0x44, 0x00 }, new byte[] { 0xA1, 0xA2, 0xA4 })]
    [InlineData(3, new byte[] { 0x11, 0x22, 0x33, 0x00 }, new byte[] { 0xA1, 0xA2, 0xA3 })]
    public void RemoveEntityCommandCompactsAFullQueue(int index, byte[] expectedOps, byte[] expectedArgs)
    {
        var q = Queue((0x11, 0xA1), (0x22, 0xA2), (0x33, 0xA3), (0x44, 0xA4));
        EnemyAttackScheduler.RemoveEntityCommand(q, index);
        Assert.Equal(expectedOps, q.Ops);
        Assert.Equal(expectedArgs, q.Args[..3]);
    }

    // 8002A5B4.c:48-58 with index 0 of a one-entry queue: nothing follows, the queue clears.
    [Fact]
    public void RemoveEntityCommandClearsAOneEntryQueue()
    {
        var q = Queue((0x21, 0x42));
        EnemyAttackScheduler.RemoveEntityCommand(q, 0);
        Assert.Equal(ClearedOps, q.Ops);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, q.Args);
    }

    // 80060238.c:165-167: the scheduler step merges the primary owner's queue (+0x0C) into its
    // own attack slot (+0xA0) before the enable gates; flag 0x100 from the merge then returns 0.
    [Fact]
    public void StepMergesTheTurretOwnersQueueIntoItsSlot()
    {
        var env = new EnemyWorld(0, 100) { Table = Table() };
        var turret = env.NewOwner();                       // the object owning both queue and slot
        turret.Queue = Queue((0x1E, 0x00), (0x1F, 0x05), (0x26, 0x10));
        var slot = new AttackSlot { Definition = env.Table.Entries[1], AmmoGate20 = 0x2222, TargetClass06 = 0x77 };

        int ret = EnemyAttackScheduler.Step(slot, 1, turret, null, 1, env);

        Assert.Equal(ClearedOps, turret.Queue.Ops);        // all three consumed by the step
        Assert.Equal((ushort)0x100, slot.Flags);
        Assert.Equal((byte)1, slot.TargetClass06);
        Assert.Equal((ushort)0x05, slot.Value08);
        Assert.Same(env.Table.Entries[0], slot.Definition);
        Assert.Equal((short)0x1111, slot.AmmoGate20);
        Assert.Equal(0, ret);                              // flag 0x100 gate (80060238.c:172-174)
    }

    // 80060238.c:165: a queue whose head opcode is 0 is not merged at all.
    [Fact]
    public void StepIgnoresAQueueWhoseHeadOpcodeIsZero()
    {
        var env = new EnemyWorld(0, 100) { Table = Table() };
        var turret = env.NewOwner();
        turret.Queue = Queue((0x00, 0x7F), (0x21, 0x33));
        var slot = new AttackSlot { Definition = env.Table.Entries[0], AmmoGate20 = 1 };

        EnemyAttackScheduler.Step(slot, 1, turret, null, 1, env);

        Assert.Equal(new byte[] { 0x00, 0x21, 0x00, 0x00 }, turret.Queue.Ops);
        Assert.Equal((byte)0, slot.TargetClass06);
        Assert.Equal((ushort)0, slot.Value08);
    }
}
