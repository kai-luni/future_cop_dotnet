using System.Buffers.Binary;
using FutureCop.Assets;

namespace FutureCop.Game;

/// <summary>
/// One D_800A7040 (gSpawnRecordMap) spawn record from a reassembled Csfx or Cact resource:
/// kind at payload +0x04 (gSpawnObjectFromTable.c:315-341), column at +0x14 and child at +0x15
/// (gInstallSpawnRecord.c:55-69). Csfx row switches are local to each resource
/// (gParseCsfxChunks.c:60-62,79,115).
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
public sealed record SpawnTableRecord(byte Kind, byte Column, byte ChildColumn, int Row, byte[] Payload);

/// <summary>
/// Read-only lookup over a mission archive's D_800A7040 spawn table. Reassembles Csfx and Cact
/// resources in archive order; Csfx row switches are scoped to each resource.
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
        SpawnTableRecord? installed = null;
        foreach (var record in ScanBankRecords(mission, row))
        {
            if (record.Column != column) continue;
            // gQueueDeferredGroundSpawn.c:68,80-83 retains an occupied flagged slot.
            if (installed is not null && (Flags(installed) & Flags(record) & 1) != 0) continue;
            installed = record;
        }
        return installed;
    }

    /// <summary>Every spawn-record candidate for bank <paramref name="row"/>, in file order.</summary>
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
        uint shoc = ChunkReader.TagValue("SHOC"), shdr = ChunkReader.TagValue("SHDR");
        uint csfx = ChunkReader.TagValue("Csfx"), cact = ChunkReader.TagValue("Cact");
        for (int p = 0; p <= mission.Length - 0x3C; p += 4)
        {
            if (Word(mission, p) != shoc || Word(mission, p + 16) != shdr) continue;
            uint resource = Word(mission, p + 24);
            if (resource != csfx && resource != cact) continue;
            uint requestId = Word(mission, p + 28);
            var payload = MisFile.ReassembleStreamedPayload(mission, p, (int)Word(mission, p + 32));
            if (payload is null) continue;
            int savedRow = activeRow;
            // gParseCsfxChunks.c:60-62,79,115 resets and restores the row.
            if (resource == csfx) activeRow = 0;
            for (int q = 0; q <= payload.Length - 8;)
            {
                int length = (int)Word(payload, q + 4);
                if (length < 8 || length > payload.Length - q) break;
                ReadOnlySpan<byte> data = payload.AsSpan(q + 8, length - 8);
                if (data.Length < 0x18) { q += length; continue; }
                if (resource == cact &&
                    (requestId == 0 || Word(payload, q) != Tact || Word(data, 0) != requestId))
                {
                    q += length;
                    continue;
                }
                // gLoadActorChunk.c:102-105 and gFindSectionPayload.c:46-60 select one matching tACT.
                byte type = data[4];
                if (resource == csfx && type == 0x56)
                    activeRow = (int)Word(data, 0x14);
                else if (type is >= 0x57 and <= 0x5E && type != 0x5B && activeRow == row)
                {
                    // gParseCsfxChunks.c:93-95 and gLoadActorDef5B.c:39-44 use the slot table.
                    entries.Add(new SpawnTableRecord(type, data[0x14], data[0x15], activeRow, data.ToArray()));
                }
                if (resource == cact) break;
                q += length;
            }
            if (resource == csfx) activeRow = savedRow;
        }
        return entries;
    }

    private static ushort Flags(SpawnTableRecord record) => record.Payload.Length < 0x34 ? (ushort)0 :
        BinaryPrimitives.ReadUInt16LittleEndian(record.Payload.AsSpan(0x32));

    private static uint Word(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4));
}
