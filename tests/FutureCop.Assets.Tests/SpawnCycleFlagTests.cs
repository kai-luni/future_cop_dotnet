using System.Buffers.Binary;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Load-path parity tests for the spawn-cycle flag helper reached from
/// <see cref="MapObjectRegistry.FinishLevelLoad"/> (func_8003FAD4, 8003FAD4.c:81-82 runs the
/// chain walk on banks 0 and 1). <c>gMarkSpawnRecordChains</c> (func_8003C590,
/// 8003C590.c:49-162) walks the D_800A7040[row][1..255] chains and, when a chain revisits a
/// column tagged with the current chain id, calls <c>gMarkSpawnCycleFlags</c> (func_8003C500,
/// 8003C500.c:37-56). func_8003C500 ORs bit 2 (<c>0x4</c>) into D_800A6578 for the successor
/// (<c>columnValue = cell-&gt;next</c>, 8003C500.c:53-54) BEFORE comparing the current record's
/// id against the stop id (8003C500.c:55), so the closing record's successor — the cycle head —
/// earns its flag from the helper's final write only.
/// The installed records use type 0x5A with a non-zero unk20 and normalized unk28/unk2A, so they
/// cannot earn flag 0x4 through the per-record predicate in func_8003C590 (8003C590.c:106-133:
/// unk28 == 0 &amp;&amp; unk2A &gt; 0, or type 0x57..0x59/0x5C with unk20 == 0); every observed 0x4 bit
/// therefore comes from the cycle helper. Moving the stop check ahead of the final write in
/// MapObjectRegistry.MarkSpawnCycleFlags must fail the self-loop case below.
/// </summary>
public sealed class SpawnCycleFlagTests
{
    /// <summary>Builds a 0x50-byte spawn record like the golden chain_mark_cycle_type5A vector.</summary>
    private static byte[] Record(byte type, byte id, byte next, int unk20)
    {
        var rec = new byte[0x50];
        rec[0x04] = type;          // 0x5A: default case of the func_8003C590 type switch.
        rec[0x14] = id;            // cell id (+0x14), the stop-id byte in func_8003C500.
        rec[0x15] = next;          // cell next (+0x15), the successor column.
        BinaryPrimitives.WriteInt32LittleEndian(rec.AsSpan(0x20), unk20);
        // unk28/unk2A stay 0; InstallSpawnRecord normalizes them to -1/0 (8003C404.c:61-67),
        // which keeps the per-record predicate (unk28 == 0 && unk2A > 0) false.
        return rec;
    }

    private static void Install(MapObjectRegistry registry, int row, byte type, byte id, byte next)
    {
        registry.SpawnTableRow = row;
        // unk20 = 1 keeps the type-based predicate false even if the type ever qualified.
        Assert.NotNull(registry.InstallSpawnRecord(Record(type, id, next, unk20: 1)));
    }

    /// <summary>Collects columns 1..255 (the func_8003C590 scan range) whose flag word carries bit 0x4.</summary>
    private static List<byte> FlaggedColumns(MapObjectRegistry registry, int row)
    {
        var flagged = new List<byte>();
        for (int col = 1; col < MapObjectRegistry.SlotTableSize; col++)
        {
            if ((registry.GetCellFlags(row, (byte)col) & 4) != 0) flagged.Add((byte)col);
        }
        return flagged;
    }

    [Fact]
    public void FinishLevelLoad_TwoNodeCycleInBank0_FlagsEveryCycleColumn_AndLeavesBank1ControlUnflagged()
    {
        var registry = new MapObjectRegistry();
        registry.InitMissionSpawnState();

        // Closed two-node cycle in bank 0: column 10 -> 11 -> 10.
        Install(registry, row: 0, type: 0x5A, id: 10, next: 11);
        Install(registry, row: 0, type: 0x5A, id: 11, next: 10);
        // Non-cyclic control in the other bank at the same column; the sentinel high byte makes
        // an untouched flag word observable.
        Install(registry, row: 1, type: 0x5A, id: 10, next: 0);
        registry.SetCellFlags(row: 1, column: 10, flags: 0x0100);

        Assert.Equal(0, registry.FinishLevelLoad());

        // func_8003C500(10, 11, 0) flags successor 11 first, then — on the closing record 11 —
        // flags successor 10 (the cycle head) before the stop check ends the loop
        // (8003C500.c:53-55). Both columns must carry flag 0x4.
        Assert.Equal(new byte[] { 10, 11 }, FlaggedColumns(registry, row: 0));
        // Bank isolation: each MarkSpawnRecordChains call owns its visited table (8003C590.c:66-68),
        // so the bank-1 pass never flags bank-0 columns and the control stays untouched.
        Assert.Equal(Array.Empty<byte>(), FlaggedColumns(registry, row: 1));
        Assert.Equal((ushort)0x0100, registry.GetCellFlags(row: 1, column: 10));
    }

    [Fact]
    public void FinishLevelLoad_SelfLoopInBank1_FlagsColumnViaFinalSuccessorWrite_AndLeavesBank0ControlUnflagged()
    {
        var registry = new MapObjectRegistry();
        registry.InitMissionSpawnState();

        // Self-loop in bank 1: column 10 -> 10. The walk tags column 10 itself, then detects the
        // revisit (table[10] == i, 8003C590.c:143) and calls func_8003C500(10, 10, 1). The helper
        // writes the successor (column 10) before the stop check (8003C500.c:53-55), so this one
        // column is the mutation witness: skipping the write when id == stop leaves it unflagged.
        Install(registry, row: 1, type: 0x5A, id: 10, next: 10);
        // Non-cyclic control in the other bank at the same column.
        Install(registry, row: 0, type: 0x5A, id: 10, next: 0);
        registry.SetCellFlags(row: 0, column: 10, flags: 0x0100);

        Assert.Equal(0, registry.FinishLevelLoad());

        Assert.Equal(new byte[] { 10 }, FlaggedColumns(registry, row: 1));
        Assert.Equal(Array.Empty<byte>(), FlaggedColumns(registry, row: 0));
        Assert.Equal((ushort)0x0100, registry.GetCellFlags(row: 0, column: 10));
    }
}