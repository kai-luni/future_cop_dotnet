using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Data census only, not an executed beam sweep or cone-damage test. The action-0x11 definition
/// gives gAttachPartEffect a descriptor at def+0x0C; its +0x0E impact column is def+0x1A.
/// gHandleBeamSweepEffect requires the installed attachment to be kind 0x57.
/// </summary>
public sealed class GroundMarkerConeCensusTests
{
    [RetailFact]
    public void ShippedPlayerBeamImpactCandidatesIncludeFlaggedConeColumns()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var paths = new[] { "CW", "PA" }
            .SelectMany(d => Directory.GetFiles(Path.Combine(disc, d), "*.MIS"))
            .OrderBy(p => p).ToArray();
        Assert.Equal(15, paths.Length);

        var candidates = new List<string>();
        int action11 = 0, flaggedRaw = 0, raw = 0, flaggedInstalled = 0;
        foreach (string path in paths)
        {
            byte[] bytes = File.ReadAllBytes(path);
            var installed = new Dictionary<(int Row, byte Column), SpawnTableRecord>();
            foreach (int row in new[] { 0, 1 })
            foreach (var r in EnemySpawnTable.ScanBankRecords(bytes, row))
            {
                installed[(row, r.Column)] = r;
                if (r.Kind != 0x5C) continue;
                raw++;
                if ((BinaryPrimitives.ReadUInt16LittleEndian(r.Payload.AsSpan(0x52)) & 0x400) != 0)
                    flaggedRaw++;
            }
            bool IsFlagged(SpawnTableRecord r) => r.Kind == 0x5C &&
                (BinaryPrimitives.ReadUInt16LittleEndian(r.Payload.AsSpan(0x52)) & 0x400) != 0;
            flaggedInstalled += installed.Values.Count(IsFlagged);

            foreach (var record in WeaponCatalog.BuildRegistry(bytes, Array.Empty<int>()).Values)
            foreach (var half in new[] { record.HalfA, record.HalfB })
            {
                if (half is null || half.Action != 0x11) continue;
                action11++;
                if (!installed.TryGetValue((1, (byte)half.SecondaryColumn), out var attachment) ||
                    attachment.Kind != 0x57 ||
                    !installed.TryGetValue((1, (byte)half.ObjWord0E), out var impact) || !IsFlagged(impact))
                    continue;
                candidates.Add($"{Path.GetFileName(Path.GetDirectoryName(path))}/{Path.GetFileName(path)}:{record.Id:X2}:{half.ObjWord0E:X2}");
            }
        }
        Assert.Equal((590, 28, 6, 28), (raw, flaggedRaw, flaggedInstalled, action11));
        Assert.Equal(new[] { "CW/M1A1.MIS:12:6B", "CW/M3B.MIS:12:6B", "CW/UN.MIS:12:6B" }, candidates.OrderBy(x => x).ToArray());
    }

    [RetailFact]
    public void ShippedFractureAndRowOneRibbonRecordFieldsAreMeasured()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var fractureColumns = new SortedDictionary<int, int>();
        var ribbonFields = new SortedDictionary<(int Child, int Field1A), int>();
        int installedFractures = 0;
        foreach (string dir in new[] { "CW", "PA" })
        foreach (string path in Directory.GetFiles(Path.Combine(disc, dir), "*.MIS"))
        {
            byte[] bytes = File.ReadAllBytes(path);
            var installed = new Dictionary<(int Row, byte Column), SpawnTableRecord>();
            foreach (int row in new[] { 0, 1 })
            foreach (var r in EnemySpawnTable.ScanBankRecords(bytes, row))
            {
                installed[(row, r.Column)] = r;
                if (r.Kind == 0x5A)
                    fractureColumns[r.Payload[0x34]] = fractureColumns.GetValueOrDefault(r.Payload[0x34]) + 1;
            }
            foreach (var ((row, _), r) in installed)
            {
                if (r.Kind == 0x5A) installedFractures++;
                if (row == 1 && r.Kind == 0x58)
                {
                    var key = ((int)r.Payload[0x15], (int)r.Payload[0x1A]);
                    ribbonFields[key] = ribbonFields.GetValueOrDefault(key) + 1;
                }
            }
        }
        Assert.Equal(473, installedFractures);
        Assert.Equal(new[] { (0,301), (4,29), (9,1), (17,14), (78,14), (85,14), (91,14),
            (138,28), (139,14), (154,14), (185,14), (187,14), (231,1), (233,1) },
            fractureColumns.Select(kv => (kv.Key, kv.Value)).ToArray());
        Assert.Equal(new[] { (0,0,93), (5,0,14), (123,0,14), (125,0,14), (133,0,14),
            (135,0,14), (201,0,10), (236,0,1), (255,0,1) },
            ribbonFields.Select(kv => (kv.Key.Child, kv.Key.Field1A, kv.Value)).ToArray());
    }
}
