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
/// One resolved spawn record with its raw payload: D_800A7040[row][column] as installed by
/// func_8003C404 is the chunk payload (chunk + 8), so the kind byte sits at payload + 0x04 and
/// every field the effect code reads (e.g. the s1 ribbon parameters of gBeamPartUpdate) is a
/// payload offset.
/// </summary>
public sealed record SpawnTableRecord(byte Kind, byte Column, byte ChildColumn, int Row, byte[] Payload)
{
    /// <summary>
    /// soundId11 at payload +0x11 (gSpawnObjectFromTable.c:34): the creation-sound effect id the
    /// spawner emits when non-zero (:424). Zero past a short payload.
    /// </summary>
    public byte SoundId11 => Payload.Length > 0x11 ? Payload[0x11] : (byte)0;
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
    /// gSpawnObjectFromTable.c:431: the creation-sound split. The spawn <c>type</c> is the column
    /// index gSpawnRecordMap[bank][type] is addressed with (:285, the record's column byte +0x14);
    /// types 0x3D..0x44 and 0x64..0x76 take the non-positional entry gPlayNonpositionalSoundEffect
    /// for the nearest player within 0x1FFFF (:198, :451-468), all other types take
    /// gPlayPositionalSoundEffect(id, x, z, -1) at the spawn point (:473-475).
    /// </summary>
    public static bool IsNonpositionalSpawnSoundType(byte type) =>
        (type >= 0x3D && type < 0x45) || (type >= 0x64 && type < 0x77);

    /// <summary>
    /// Resolves D_800A7040[<paramref name="row"/>][<paramref name="column"/>], or null when no
    /// record of that column is installed in the bank - the gSpawnTypeAtOwner early return
    /// (gSpawnTypeAtOwner.c:88-90, func_800402DC returns 0).
    /// </summary>
    public static SpawnTableEntry? Resolve(ReadOnlySpan<byte> mission, int row, byte column)
    {
        var record = ResolveRecord(mission, row, column);
        return record is null ? null : new SpawnTableEntry(record.Kind, record.Column, record.ChildColumn, record.Row);
    }

    /// <summary>
    /// Like <see cref="Resolve"/>, but keeps the raw record payload so callers can read the
    /// effect fields past the header (kind +0x04, column +0x14, child +0x15): gBeamPartUpdate
    /// reads its s1 ribbon parameters at payload +0x15..+0x4A of a kind-0x58 record.
    /// </summary>
    public static SpawnTableRecord? ResolveRecord(ReadOnlySpan<byte> mission, int row, byte column)
    {
        foreach (var record in ScanBankRecords(mission, row))
            if (record.Column == column) return record;
        return null;
    }

    /// <summary>Every spawn record installed into bank <paramref name="row"/>, in file order.</summary>
    public static List<SpawnTableEntry> ScanBank(ReadOnlySpan<byte> mission, int row)
    {
        var entries = new List<SpawnTableEntry>();
        foreach (var record in ScanBankRecords(mission, row))
            entries.Add(new SpawnTableEntry(record.Kind, record.Column, record.ChildColumn, record.Row));
        return entries;
    }

    /// <summary>Every spawn record of bank <paramref name="row"/> with its raw payload, in file order.</summary>
    public static List<SpawnTableRecord> ScanBankRecords(ReadOnlySpan<byte> mission, int row)
    {
        var entries = new List<SpawnTableRecord>();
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
                entries.Add(new SpawnTableRecord(type, data[0x14], data[0x15], activeRow, data.ToArray()));
        }
        return entries;
    }

    private static uint Word(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4));
}
