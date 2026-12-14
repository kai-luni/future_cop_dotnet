using System.Buffers.Binary;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The type-80 dispatcher arm exists in retail, but no Cact or Csac request in the extracted
/// retail MIS files supplies that type. The independent request-header count prevents the
/// production parser's omissions from turning the negative into a vacuous result.
/// </summary>
public sealed class CameraOverrideRetailCensusTests
{
    [RetailFact]
    public void AllRetailMissionEntityRequestsResolveWithoutType80()
    {
        // gLoadActorChunk.c:103-105,157 and gRegisterUnitSpawner.c:142-144,157 take the
        // type from the matching tACT; gGetEntityHandlerForType.c:53-55 maps 80 to 80039C58.
        (string Path, int Cact, int Csac)[] missions =
        {
            ("CW/FE.MIS", 0, 0),
            ("CW/LAX1.MIS", 378, 34),
            ("CW/LAX2.MIS", 368, 11),
            ("CW/M1A1.MIS", 363, 118),
            ("CW/M2C.MIS", 766, 54),
            ("CW/M3A.MIS", 321, 53),
            ("CW/M3B.MIS", 441, 33),
            ("CW/M4A1.MIS", 596, 72),
            ("CW/OV.MIS", 865, 46),
            ("CW/UN.MIS", 466, 80),
            ("PA/CONFT.MIS", 263, 111),
            ("PA/HK.MIS", 484, 108),
            ("PA/JOKE.MIS", 276, 102),
            ("PA/OVMP.MIS", 146, 119),
            ("PA/SLIM.MIS", 283, 102),
        };

        string disc = LevelTerrainTests.FindDisc()
            ?? throw new InvalidOperationException("Retail disc tree is absent");
        string[] actualFiles = Directory.EnumerateFiles(disc, "*", SearchOption.AllDirectories)
            .Where(path => string.Equals(Path.GetExtension(path), ".MIS", StringComparison.OrdinalIgnoreCase))
            .Select(path => Path.GetRelativePath(disc, path).Replace('\\', '/'))
            .OrderBy(path => path, StringComparer.Ordinal).ToArray();
        Assert.Equal(missions.Select(m => m.Path), actualFiles);

        int totalCact = 0, totalCsac = 0;
        foreach (var (path, expectedCact, expectedCsac) in missions)
        {
            byte[] data = File.ReadAllBytes(Path.Combine(disc, path));
            var records = MissionEntities.Parse(data);
            var headers = new Dictionary<int, EntityContainer>();
            uint Word(int at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
            for (int offset = 0; offset + 0x30 <= data.Length; offset += 4)
            {
                // Tags in files are byte-reversed (ChunkReader.TagValue).
                if (Word(offset) != 0x53484F43 || Word(offset + 0x10) != 0x53484452) continue;
                switch (Word(offset + 0x18))
                {
                    case 0x43616374: headers.Add(offset, EntityContainer.Cact); break;
                    case 0x43736163: headers.Add(offset, EntityContainer.Csac); break;
                }
            }

            int headersCact = headers.Count(h => h.Value == EntityContainer.Cact);
            int headersCsac = headers.Count(h => h.Value == EntityContainer.Csac);
            Assert.Equal(expectedCact, headersCact);
            Assert.Equal(expectedCsac, headersCsac);
            Assert.Equal(headers.Keys.Order(), records.Select(r => r.HeaderOffset).Order());
            foreach (var record in records)
            {
                Assert.Equal(headers[record.HeaderOffset], record.Container);
                Assert.Equal(0x74414354u, Word(record.ChunkOffset)); // tACT
                Assert.Equal(Word(record.HeaderOffset + 0x1C), Word(record.ChunkOffset + 8));
                Assert.Equal(data[record.ChunkOffset + 12], record.Type);
                Assert.NotEqual(80, record.Type);
            }
            totalCact += headersCact;
            totalCsac += headersCsac;
        }

        Assert.Equal(6016, totalCact);
        Assert.Equal(1043, totalCsac);
        Assert.Equal(EntityHandlerKind.CameraOverride, EntityTypeDispatch.ResolveHandler(80));
    }
}
