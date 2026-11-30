using System.Buffers.Binary;

namespace FutureCop.Game;

/// <summary>
/// One D_800A7040 (gSpawnRecordMap) spawn record as the standalone <c>tACT</c> chunk stream of a
/// mission archive installs it: kind at payload +0x04 (the gSpawnObjectFromTable dispatch byte,
/// gSpawnObjectFromTable.c:315-341), column id at +0x14 and the child column at +0x15
/// (gInstallSpawnRecord, 8003C404.c:57-69). The port's <see cref="MapObjectRegistry"/> loads the
/// Csfx/Cact-embedded descriptors; this scan walks the standalone chunk stream that carries the
/// runtime spawn table (e.g. CONFT.MIS 0x61968.. row-0 bank), including the 0x56 chunks that
/// switch D_8009F310 (gSpawnTableRow).
/// </summary>
public sealed record SpawnTableEntry(byte Kind, byte Column, byte ChildColumn, int Row)
{
    /// <summary>gSpawnObjectFromTable.c:315-341 kind 0x5C: gSpawnDomeMeshEffect (procedural dome patch).</summary>
    public const byte KindDomeMeshEffect = 0x5C;
    /// <summary>kind 0x57: gCreateEmitterObject; kind 0x5B/default: no object (tmp = 0).</summary>
    public const byte KindEmitter = 0x57;
}

/// <summary>
/// Read-only lookup over a mission archive's D_800A7040 spawn table: the standalone <c>tACT</c>
/// chunk stream scanned in file order, with 0x56 chunks switching the active row exactly like
/// func_8003C404 installs them (8003C404.c:55-69, 8003BFD0.c:79).
/// </summary>
public static class EnemySpawnTable
{
    private const uint Tact = 0x74414354;   // "TCAt"

    /// <summary>
    /// Resolves D_800A7040[<paramref name="row"/>][<paramref name="column"/>], or null when no
    /// record of that column is installed in the bank - the gSpawnTypeAtOwner early return
    /// (gSpawnTypeAtOwner.c:88-90, func_800402DC returns 0).
    /// </summary>
    public static SpawnTableEntry? Resolve(ReadOnlySpan<byte> mission, int row, byte column)
    {
        foreach (var entry in ScanBank(mission, row))
            if (entry.Column == column) return entry;
        return null;
    }

    /// <summary>Every spawn record installed into bank <paramref name="row"/>, in file order.</summary>
    public static List<SpawnTableEntry> ScanBank(ReadOnlySpan<byte> mission, int row)
    {
        var entries = new List<SpawnTableEntry>();
        int activeRow = 0;
        for (int p = 0; p + 12 <= mission.Length; p += 4)
        {
            if (Word(mission, p) != Tact) continue;
            int length = (int)Word(mission, p + 4);
            if (length < 0x18 || p + length > mission.Length) continue;
            ReadOnlySpan<byte> data = mission.Slice(p + 8, length - 8);
            byte type = data[4];
            if (type == 0x56)
            {
                activeRow = (int)Word(data, 0x14);
                continue;
            }
            if (type is < 0x57 or > 0x5E) continue;
            if (activeRow == row)
                entries.Add(new SpawnTableEntry(type, data[0x14], data[0x15], activeRow));
        }
        return entries;
    }

    private static uint Word(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4));
}
