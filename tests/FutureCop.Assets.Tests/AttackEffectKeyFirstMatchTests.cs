using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Regressions for func_8005FF70 gFindEffectKeyIndex
/// (src/game/gameplay-ai/gFindEffectKeyIndex.c:32-42): a bounded linear scan of
/// D_800A2300 over D_8009F7F8 active entries. The FIRST row whose key byte
/// equals the request wins (the loop returns on the first hit), and the stored
/// u8 key is compared against the full s32 request with no truncation of the
/// request - so 0x104 never matches key 4, while byte 200 matches request 200.
/// Exercised through opcode 0x26 of func_8005FFB8 gApplyAttackCommands
/// (8005FFB8.c:95-101) and directly on EnemyAttackScheduler.FindEffectKeyIndex.
/// </summary>
public class AttackEffectKeyFirstMatchTests
{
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

    // Duplicate key 4 with distinguishable definitions: opcode 0x26 must install
    // the FIRST active row and copy its W02 into the +0x20 gate (8005FFB8.c:95-101).
    // A last-match search would pick Entries[1] (W02 0x2222) instead.
    [Fact]
    public void Opcode26SelectsTheFirstActiveRowOnDuplicateKeys()
    {
        var table = new AttackDefinitionTable(new[]
        {
            new AttackDefinition { Key = 0x04, W02 = 0x1111 },
            new AttackDefinition { Key = 0x04, W02 = 0x2222 },
        })
        { Count = 2 };
        var slot = new AttackSlot { Definition = table.Entries[1], AmmoGate20 = 0x3333 };
        EnemyAttackScheduler.ApplyCommands(slot, Queue((0x26, 0x04)), table);
        Assert.Same(table.Entries[0], slot.Definition);
        Assert.Equal((short)0x1111, slot.AmmoGate20);
    }

    // The request is a full s32: 0x104 must not match the stored byte 4
    // (gFindEffectKeyIndex.c:37 compares the u8 key against the whole int),
    // even though the only key-4 row is active.
    [Fact]
    public void FindEffectKeyIndexDoesNotTruncateTheRequestedKey()
    {
        var table = new AttackDefinitionTable(new[]
        {
            new AttackDefinition { Key = 0x04, W02 = 0x1111 },
        });
        Assert.Equal(-1, EnemyAttackScheduler.FindEffectKeyIndex(table, 0x104));
    }

    // Key byte 200 matches request 200 as an unsigned byte value, and the same
    // row is skipped once it lies beyond the active count D_8009F7F8.
    [Fact]
    public void UnsignedKeyByte200MatchesWhileActiveAndMissesBeyondCount()
    {
        var table = new AttackDefinitionTable(new[]
        {
            new AttackDefinition { Key = 200, W02 = 0x4242 },
        });
        Assert.Equal(0, EnemyAttackScheduler.FindEffectKeyIndex(table, 200));
        table.Count = 0;
        Assert.Equal(-1, EnemyAttackScheduler.FindEffectKeyIndex(table, 200));
    }
}