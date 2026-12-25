using System.Buffers.Binary;
using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// The type-80 dispatcher arm exists in retail, but no Cact, Csac, or standalone tACT chunk in
/// the extracted retail MIS files supplies that type. The independent request-header and raw tACT
/// counts prevent the production parser's omissions from turning the negative into a vacuous result.
/// </summary>
public sealed class CameraOverrideRetailCensusTests
{
    private static readonly (string Path, int Cact, int Csac, int Tact)[] Missions =
    {
        ("CW/FE.MIS", 0, 0, 0),
        ("CW/LAX1.MIS", 378, 34, 692),
        ("CW/LAX2.MIS", 368, 11, 659),
        ("CW/M1A1.MIS", 363, 118, 761),
        ("CW/M2C.MIS", 766, 54, 1100),
        ("CW/M3A.MIS", 321, 53, 654),
        ("CW/M3B.MIS", 441, 33, 754),
        ("CW/M4A1.MIS", 596, 72, 948),
        ("CW/OV.MIS", 865, 46, 1191),
        ("CW/UN.MIS", 466, 80, 826),
        ("PA/CONFT.MIS", 263, 111, 654),
        ("PA/HK.MIS", 484, 108, 872),
        ("PA/JOKE.MIS", 276, 102, 656),
        ("PA/OVMP.MIS", 146, 119, 545),
        ("PA/SLIM.MIS", 283, 102, 665),
    };

    [RetailFact]
    public void AllRetailMissionEntityRequestsResolveWithoutType80()
    {
        // gLoadActorChunk.c:103-105,157 and gRegisterUnitSpawner.c:142-144,157 take the
        // type from the matching tACT; gGetEntityHandlerForType.c:53-55 maps 80 to 80039C58,
        // which is the only reference to func_80039C58 and the only non-zero writer to D_8009F9A0.
        // Asm census (asm/us/main.s): that writer is gp-relative and carries no symbol annotation -
        // $gp = 0x8009F214 (set at 0x8009659C), so func_80039C58 takes with sw $s0, 0x78C($gp) at
        // 0x80039D7C and drops with sw $zero, 0x78C($gp) at 0x80039E38/0x80039E54, while the only
        // symbol-annotated store is the init clear sw $zero at 0x80024B1C. A symbol-name grep
        // therefore misses the take (cross-check: D_8009FA24 appears both as %lo(D_8009FA24) and
        // as 0x810($gp)). The type-80 dispatch arm is jtbl_80010E6C entry 0x4F (word at 0x80010FA8)
        // in func_8002AE54, whose code at 0x8002AE80 returns func_80039C58.
        string disc = LevelTerrainTests.FindDisc()
            ?? throw new InvalidOperationException("Retail disc tree is absent");
        string[] actualFiles = Directory.EnumerateFiles(disc, "*", SearchOption.AllDirectories)
            .Where(path => string.Equals(Path.GetExtension(path), ".MIS", StringComparison.OrdinalIgnoreCase))
            .Select(path => Path.GetRelativePath(disc, path).Replace('\\', '/'))
            .OrderBy(path => path, StringComparer.Ordinal).ToArray();
        Assert.Equal(Missions.Select(m => m.Path), actualFiles);

        int totalCact = 0, totalCsac = 0, totalTact = 0;
        foreach (var (path, expectedCact, expectedCsac, expectedTact) in Missions)
        {
            byte[] data = File.ReadAllBytes(Path.Combine(disc, path));
            var records = MissionEntities.Parse(data);
            var headers = new Dictionary<int, EntityContainer>();
            int missionTact = 0;
            uint Word(int at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
            for (int offset = 0; offset + 16 <= data.Length; offset += 4)
            {
                if (Word(offset) == 0x74414354u) // tACT
                {
                    missionTact++;
                    Assert.NotEqual(80, data[offset + 12]);
                }

                // Tags in files are byte-reversed (ChunkReader.TagValue).
                if (offset + 0x30 > data.Length) continue;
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
            Assert.Equal(expectedTact, missionTact);
            Assert.Equal(headers.Keys.Order(), records.Select(r => r.HeaderOffset).Order());
            foreach (var record in records)
            {
                Assert.Equal(headers[record.HeaderOffset], record.Container);
                Assert.Equal(0x74414354u, Word(record.ChunkOffset)); // tACT
                Assert.Equal(Word(record.HeaderOffset + 0x1C), Word(record.ChunkOffset + 8));
                Assert.Equal(data[record.ChunkOffset + 12], record.Type);
                Assert.NotEqual(80, record.Type);
                Assert.NotEqual(EntityHandlerKind.CameraOverride, EntityTypeDispatch.ResolveHandler(record.Type));
            }
            totalCact += headersCact;
            totalCsac += headersCsac;
            totalTact += missionTact;
        }

        Assert.Equal(6016, totalCact);
        Assert.Equal(1043, totalCsac);
        Assert.Equal(10977, totalTact);
        Assert.Equal(EntityHandlerKind.CameraOverride, EntityTypeDispatch.ResolveHandler(80));
    }

    [RetailFact]
    public void AllShippedGameplayMissionsLoadWithoutType80SpawnersOrFocusOverride()
    {
        string disc = LevelTerrainTests.FindDisc()
            ?? throw new InvalidOperationException("Retail disc tree is absent");
        foreach (var (path, expectedCact, expectedCsac, _) in Missions)
        {
            if (expectedCact == 0 && expectedCsac == 0) continue; // CW/FE.MIS is the frontend archive.
            var scene = new FutureCop.View.LevelScene(Path.Combine(disc, path)) { EnableCsacSpawner = true };
            scene.EnableObjectives();
            var spawner = scene.CsacSpawner!;
            Assert.Equal(expectedCsac, spawner.Slots.Count);
            foreach (var slot in spawner.Slots)
            {
                Assert.NotEqual(80, slot.Record.Type);
                Assert.NotEqual(EntityHandlerKind.CameraOverride, slot.Handler);
            }
            Assert.Null(scene.CameraOverrideFocus);
        }
    }
}
