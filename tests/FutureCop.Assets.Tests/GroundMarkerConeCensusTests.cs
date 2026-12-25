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
    public void StreamedCactFillFourBytesBeforeBlockBoundaryIsReassembled()
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "M2C.MIS"));
        var payload = MisFile.ReassembleStreamedPayload(bytes, 0x1d9fc0, 120);
        Assert.NotNull(payload);
        Assert.Equal(ChunkReader.TagValue("tACT"), BinaryPrimitives.ReadUInt32LittleEndian(payload));
        Assert.Equal(0x181, BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(8)));
        Assert.Equal(ChunkReader.TagValue("aRSL"), BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(84)));
    }

    [RetailFact]
    public void StreamedCactFillEightBytesBeforeBlockBoundaryIsReassembled()
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "M3A.MIS"));
        var payload = MisFile.ReassembleStreamedPayload(bytes, 0x1affbc, 80);
        Assert.NotNull(payload);
        Assert.Equal(ChunkReader.TagValue("tACT"), BinaryPrimitives.ReadUInt32LittleEndian(payload));
        Assert.Equal(0x71, BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(8)));
        Assert.Equal(ChunkReader.TagValue("aRSL"), BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(52)));
    }

    [RetailFact]
    public void RetailSpawnBankRestoresRowAfterCsfx()
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(LevelTerrainTests.FindDisc()!, "PA", "CONFT.MIS"));
        var factory = SpawnTableFactory.FromMission(bytes);
        Assert.Equal(0x57, factory.GetCell(1, 0x64)!.Type);
        Assert.Equal(0x57, factory.GetCell(1, 0x69)!.Type);
    }

    [RetailFact]
    public void RetailSpawnBankReassemblesSplitCsfxRecords()
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(LevelTerrainTests.FindDisc()!, "PA", "CONFT.MIS"));
        var row1 = EnemySpawnTable.ScanBankRecords(bytes, 1);
        var split = row1.Single(r => r.Column == 0x6B && r.Kind == 0x5C);
        Assert.Equal(0x1C, BinaryPrimitives.ReadUInt16LittleEndian(split.Payload.AsSpan(0x52)));
    }

    [RetailFact]
    public void RetailSlotDescriptorsDoNotOverwriteSpawnBank()
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(LevelTerrainTests.FindDisc()!, "PA", "CONFT.MIS"));
        var row0 = EnemySpawnTable.ScanBankRecords(bytes, 0);
        Assert.DoesNotContain(row0, r => r.Kind == 0x5B);
        var factory = SpawnTableFactory.FromMission(bytes);
        Assert.Equal(0x5C, factory.GetCell(0, 0xDC)!.Type);
        Assert.Null(factory.GetCell(1, 0xDC));
    }

    [RetailFact]
    public void RetailResolveReturnsInstalledRecordAfterOccupancyGate()
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(LevelTerrainTests.FindDisc()!, "CW", "LAX1.MIS"));
        var factory = SpawnTableFactory.FromMission(bytes);
        var resolved = EnemySpawnTable.ResolveRecord(bytes, 0, 0x3D);
        Assert.NotNull(resolved);
        Assert.Equal(0x59, resolved!.Kind);
        Assert.Equal(0x105, BinaryPrimitives.ReadInt32LittleEndian(resolved.Payload));
        Assert.Equal(factory.Resolve(0, 0x3D)!.Payload, resolved.Payload);
    }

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
            var factory = SpawnTableFactory.FromMission(bytes);
            var installed = new Dictionary<(int Row, byte Column), SpawnTableRecord>();
            foreach (int row in new[] { 0, 1 })
            foreach (var r in EnemySpawnTable.ScanBankRecords(bytes, row))
            {
                installed[(row, r.Column)] = factory.Resolve(row, r.Column)!;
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
        Assert.Equal((604, 0, 0, 28), (raw, flaggedRaw, flaggedInstalled, action11));
        Assert.Empty(candidates);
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
            var factory = SpawnTableFactory.FromMission(bytes);
            var installed = new Dictionary<(int Row, byte Column), SpawnTableRecord>();
            foreach (int row in new[] { 0, 1 })
            foreach (var r in EnemySpawnTable.ScanBankRecords(bytes, row))
            {
                installed[(row, r.Column)] = factory.Resolve(row, r.Column)!;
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
        Assert.Equal(449, installedFractures);
        Assert.Equal(new[] { (0,301), (4,29), (9,1), (17,14), (78,14), (85,14), (91,14),
            (138,28), (139,14), (154,14), (185,14), (187,14), (231,1), (233,1) },
            fractureColumns.Select(kv => (kv.Key, kv.Value)).ToArray());
        Assert.Equal(new[] { (0,0,84), (5,0,14), (123,0,14), (125,0,14), (133,0,14),
            (135,0,14), (201,0,14) },
            ribbonFields.Select(kv => (kv.Key.Child, kv.Key.Field1A, kv.Value)).ToArray());
    }

    [RetailFact]
    public void ReassembledRetailStreamsHaveZeroConeFlaggedRecordsAndExactCensusCounts()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var paths = new[] { "CW", "PA" }
            .SelectMany(d => Directory.GetFiles(Path.Combine(disc, d), "*.MIS"))
            .OrderBy(p => p).ToArray();
        Assert.Equal(15, paths.Length);

        uint shoc = ChunkReader.TagValue("SHOC");
        uint shdr = ChunkReader.TagValue("SHDR");
        uint sdat = ChunkReader.TagValue("SDAT");
        uint fill = ChunkReader.TagValue("FILL");
        uint csfxTag = ChunkReader.TagValue("Csfx");
        uint cactTag = ChunkReader.TagValue("Cact");
        uint tact = ChunkReader.TagValue("tACT");

        byte[]? ReassembleShocPayload(byte[] data, int headerStart, int payloadSize)
        {
            int headerLength = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(headerStart + 4));
            if (headerLength < 60 || headerLength > data.Length - headerStart) return null;
            int packet = headerStart + headerLength;
            var payload = new byte[payloadSize];
            int copied = 0;
            while (copied < payloadSize && packet + 4 <= data.Length)
            {
                uint tag = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(packet));
                if (tag == fill)
                {
                    packet = (int)(((long)packet / 0x6000 + 1) * 0x6000);
                    continue;
                }
                if (packet + 20 > data.Length) return null;
                int length = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(packet + 4));
                uint subtype = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(packet + 16));
                if (tag != shoc || subtype != sdat || length < 20 || length - 20 > payloadSize - copied)
                    return null;
                Buffer.BlockCopy(data, packet + 20, payload, copied, length - 20);
                copied += length - 20;
                packet += length;
            }
            return copied == payloadSize ? payload : null;
        }

        int csfxCount = 0, cactCount = 0;
        int raw5cRow0 = 0, raw5cRow1 = 0, flagged5c = 0;
        int raw5aRow0 = 0, raw5aRow1 = 0, inst5aRow0 = 0, inst5aRow1 = 0;
        int row1Kind69Count = 0, row1Col6BNonFlaggedCount = 0;
        var flags52Hist = new SortedDictionary<int, int>();
        var row0DebrisCol34 = new SortedDictionary<int, int>();
        var row1DebrisCol34 = new SortedDictionary<int, int>();
        var row1DebrisCol35 = new SortedDictionary<int, int>();
        var row1RibbonPairs = new SortedDictionary<(int Child, int Field1A), int>();

        foreach (string path in paths)
        {
            byte[] bytes = File.ReadAllBytes(path);
            var csfxStreams = new List<byte[]>();
            var cactStreams = new List<byte[]>();

            for (int p = 0; p + 0x3C <= bytes.Length; p += 4)
            {
                if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(p)) != shoc ||
                    BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(p + 16)) != shdr)
                    continue;
                uint resTag = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(p + 24));
                if (resTag != csfxTag && resTag != cactTag) continue;
                int payloadSize = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(p + 32));
                byte[]? buf = ReassembleShocPayload(bytes, p, payloadSize);
                Assert.NotNull(buf);
                Assert.Equal(buf, MisFile.ReassembleStreamedPayload(bytes, p, payloadSize));
                if (resTag == csfxTag)
                {
                    csfxCount++;
                    csfxStreams.Add(buf!);
                }
                else
                {
                    cactCount++;
                    cactStreams.Add(buf!);
                }
            }

            var installed = new Dictionary<(int Row, byte Column), (byte Kind, byte[] Payload)>();
            void Install(int row, byte kind, byte[] payload)
            {
                if (kind == 0x5B) return;
                byte col = payload[0x14];
                ushort flags32 = payload.Length >= 0x34
                    ? BinaryPrimitives.ReadUInt16LittleEndian(payload.AsSpan(0x32)) : (ushort)0;
                if (installed.TryGetValue((row, col), out var prev) && (flags32 & 1) != 0)
                {
                    ushort prevFlags = prev.Payload.Length >= 0x34
                        ? BinaryPrimitives.ReadUInt16LittleEndian(prev.Payload.AsSpan(0x32)) : (ushort)0;
                    if ((prevFlags & 1) != 0) return;
                }
                installed[(row, col)] = (kind, payload);
            }

            foreach (byte[] buf in csfxStreams)
            {
                int q = 0, row = 0;
                while (q + 8 <= buf.Length)
                {
                    int sz = BinaryPrimitives.ReadInt32LittleEndian(buf.AsSpan(q + 4));
                    if (sz < 8 || q + sz > buf.Length) break;
                    byte[] rec = buf.AsSpan(q + 8, sz - 8).ToArray();
                    byte kind = rec[4];
                    if (kind == 0x56) row = BinaryPrimitives.ReadInt32LittleEndian(rec.AsSpan(0x14));
                    else if (kind is >= 0x57 and <= 0x5E)
                    {
                        if (kind == 0x5C)
                        {
                            if (row == 0) raw5cRow0++; else if (row == 1) raw5cRow1++;
                            ushort f52 = BinaryPrimitives.ReadUInt16LittleEndian(rec.AsSpan(0x52));
                            flags52Hist[f52] = flags52Hist.GetValueOrDefault(f52) + 1;
                            if ((f52 & 0x400) != 0) flagged5c++;
                        }
                        else if (kind == 0x5A)
                        {
                            if (row == 0) raw5aRow0++; else if (row == 1) raw5aRow1++;
                        }
                        Install(row, kind, rec);
                    }
                    q += sz;
                }
            }

            // gParseCsfxChunks restores gSpawnTableRow; Cact records install into row 0.
            foreach (byte[] buf in cactStreams)
            {
                int q = 0;
                while (q + 8 <= buf.Length)
                {
                    uint tag = BinaryPrimitives.ReadUInt32LittleEndian(buf.AsSpan(q));
                    int sz = BinaryPrimitives.ReadInt32LittleEndian(buf.AsSpan(q + 4));
                    if (sz < 8 || q + sz > buf.Length) break;
                    if (tag == tact)
                    {
                        byte[] rec = buf.AsSpan(q + 8, sz - 8).ToArray();
                        byte kind = rec[4];
                        if (kind is >= 0x57 and <= 0x5E)
                        {
                            if (kind == 0x5C)
                            {
                                raw5cRow0++;
                                ushort f52 = BinaryPrimitives.ReadUInt16LittleEndian(rec.AsSpan(0x52));
                                flags52Hist[f52] = flags52Hist.GetValueOrDefault(f52) + 1;
                                if ((f52 & 0x400) != 0) flagged5c++;
                            }
                            else if (kind == 0x5A)
                            {
                                raw5aRow0++;
                            }
                            Install(0, kind, rec);
                        }
                    }
                    q += sz;
                }
            }

            if (installed.TryGetValue((1, 0x69), out var r69) && r69.Kind == 0x57) row1Kind69Count++;
            if (installed.TryGetValue((1, 0x6B), out var r6B) && r6B.Kind == 0x5C &&
                BinaryPrimitives.ReadUInt16LittleEndian(r6B.Payload.AsSpan(0x52)) == 0x1C)
                row1Col6BNonFlaggedCount++;

            foreach (var ((r, _), (kind, rec)) in installed)
            {
                if (kind == 0x5A)
                {
                    if (r == 0)
                    {
                        inst5aRow0++;
                        row0DebrisCol34[rec[0x34]] = row0DebrisCol34.GetValueOrDefault(rec[0x34]) + 1;
                    }
                    else if (r == 1)
                    {
                        inst5aRow1++;
                        row1DebrisCol34[rec[0x34]] = row1DebrisCol34.GetValueOrDefault(rec[0x34]) + 1;
                        row1DebrisCol35[rec[0x35]] = row1DebrisCol35.GetValueOrDefault(rec[0x35]) + 1;
                    }
                }
                else if (r == 1 && kind == 0x58)
                {
                    var key = ((int)rec[0x15], (int)rec[0x1A]);
                    row1RibbonPairs[key] = row1RibbonPairs.GetValueOrDefault(key) + 1;
                }
            }
        }

        Assert.Equal((28, 6016), (csfxCount, cactCount));
        Assert.Equal((283, 321, 0), (raw5cRow0, raw5cRow1, flagged5c));
        Assert.Equal(new[] { (0x4,70), (0xC,131), (0xE,14), (0x14,13), (0x1C,191),
            (0x2C,1), (0x4C,40), (0x4E,14), (0x1C2,29), (0x1CC,70), (0x20C,31) },
            flags52Hist.Select(kv => (kv.Key, kv.Value)).ToArray());
        Assert.Equal((14, 14), (row1Kind69Count, row1Col6BNonFlaggedCount));
        Assert.Equal((445, 28, 421, 28), (raw5aRow0, raw5aRow1, inst5aRow0, inst5aRow1));
        Assert.Equal(new[] { (0,28) }, row1DebrisCol34.Select(kv => (kv.Key, kv.Value)).ToArray());
        Assert.Equal(new[] { (0,28) }, row1DebrisCol35.Select(kv => (kv.Key, kv.Value)).ToArray());
        Assert.Equal(new[] { (0,261), (4,29), (9,1), (17,14), (78,14), (85,2), (91,14),
            (138,28), (139,14), (154,14), (185,14), (187,14), (231,1), (233,1) },
            row0DebrisCol34.Select(kv => (kv.Key, kv.Value)).ToArray());
        Assert.Equal(new[] { (0,0,84), (5,0,14), (123,0,14), (125,0,14), (133,0,14),
            (135,0,14), (201,0,14) },
            row1RibbonPairs.Select(kv => (kv.Key.Child, kv.Key.Field1A, kv.Value)).ToArray());
    }

    [RetailFact]
    public void ShippedWeaponHalvesMatchExhaustiveProducerColumns()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var paths = new[] { "CW", "PA" }
            .SelectMany(d => Directory.GetFiles(Path.Combine(disc, d), "*.MIS"))
            .OrderBy(p => p).ToArray();

        var action0E = new SortedDictionary<(int Id, int Half, int Impact, int Attachment), int>();
        var action11 = new SortedDictionary<(int Id, int Half, int Impact, int Attachment), int>();
        var action14 = new SortedDictionary<(int Id, int Half, int Impact, int Attachment), int>();

        foreach (string path in paths)
        {
            byte[] bytes = File.ReadAllBytes(path);
            foreach (var record in WeaponCatalog.BuildRegistry(bytes, Array.Empty<int>()).Values)
            foreach (var half in new[] { record.HalfA, record.HalfB })
            {
                if (half is null) continue;
                var key = ((int)record.Id, half.Half, half.ObjWord0E, half.SecondaryColumn);
                if (half.Action == 0x0E) action0E[key] = action0E.GetValueOrDefault(key) + 1;
                else if (half.Action == 0x11) action11[key] = action11.GetValueOrDefault(key) + 1;
                else if (half.Action == 0x14) action14[key] = action14.GetValueOrDefault(key) + 1;
            }
        }

        Assert.Equal(new[] { (0x02, 0, 0x2A, 0x28, 14), (0x02, 1, 0x2F, 0x2D, 14) },
            action0E.Select(kv => (kv.Key.Id, kv.Key.Half, kv.Key.Impact, kv.Key.Attachment, kv.Value)).ToArray());
        Assert.Equal(new[] { (0x12, 0, 0x66, 0x64, 14), (0x12, 1, 0x6B, 0x69, 14) },
            action11.Select(kv => (kv.Key.Id, kv.Key.Half, kv.Key.Impact, kv.Key.Attachment, kv.Value)).ToArray());
        Assert.Equal(new[] { (0x20, 1, 0x8E, 0x8C, 14), (0x21, 1, 0x9E, 0x9B, 14) },
            action14.Select(kv => (kv.Key.Id, kv.Key.Half, kv.Key.Impact, kv.Key.Attachment, kv.Value)).ToArray());
    }
}
