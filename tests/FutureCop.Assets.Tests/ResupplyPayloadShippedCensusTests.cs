using System.Buffers.Binary;
using FutureCop.Assets;
using FutureCop.Game;
using Xunit;
using Xunit.Abstractions;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Resupply 0x80000 invulnerability binding: permanent census of the shipped resupply payload words - both producers
/// gApplyPlayerResupply.c:64 names, the type-32 pad record and the type-0x10 pickup placement -
/// pinned against the retail disc so the 0x80000 invulnerability bit (func_8002FC90:181-182,
/// which writes 0x1770 into the supplied player's info +0x326) can never silently gain a
/// shipped producer.
/// </summary>
/// <remarks>
/// The dispatch field both producers are found by is the tACT type byte at chunk + 0x0C (the
/// record source + 0x04): func_8004D6D4 (gLoadActorChunk.c:103-105) steps the func_80019C38
/// result (chunk + 0x0C) four bytes back and switches on that byte, and its default arm
/// (gLoadActorChunk.c:145-164, cited as 8004D6D4.c:150-164) routes type 32 through
/// gGetEntityHandlerForType plus gSpawnQueuedEntityAndGetId. The pad's payload word is the u32
/// at source + 0x2C (tACT + 0x34), which func_800302E8:139 copies into obj+0xB4
/// (gInitTerrainEntity.c:141) and the port reads at ResupplyActorEntity.cs:151; the pickup's
/// payload word is the u32 at descriptor + 0x34 (func_8002FA20), read by
/// WeaponPickups.FromMission.
/// </remarks>
public sealed class ResupplyPayloadShippedCensusTests
{
    private readonly ITestOutputHelper _output;
    public ResupplyPayloadShippedCensusTests(ITestOutputHelper output) => _output = output;

    /// <summary>Payload bit func_8002FC90:181-182 turns into the +0x326 invulnerability word.</summary>
    private const uint InvulnerabilityBit = WeaponPickups.TimerB;

    [RetailFact]
    public void ShippedType32PadRecordsCarryNoInvulnerabilityPayload()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var counts = new SortedDictionary<string, int>();
        void Count(string key) => counts[key] = counts.GetValueOrDefault(key) + 1;
        var payloads = new SortedDictionary<uint, int>();
        foreach (string dir in new[] { "CW", "PA" })
        foreach (string path in Directory.GetFiles(Path.Combine(disc, dir), "*.MIS").OrderBy(p => p))
        {
            string mission = Path.GetFileNameWithoutExtension(path);
            Count("missions " + dir);
            var file = new MisFile(path);
            foreach (var r in MissionEntities.Load(file))
            {
                if (r.Container is not (EntityContainer.Cact or EntityContainer.Csac) ||
                    r.Type != ResupplyActorEntity.EntityType) continue;
                Count($"{dir} {mission} {r.Container} type 32");
                Count($"{dir} {r.Container} type 32");
                Count($"{dir} type 32");
                Count("type 32 total");
                // The payload word func_800302E8:139 copies into obj+0xB4 (gInitTerrainEntity.c:141).
                uint payload = r.Source.Length >= 0x30
                    ? BinaryPrimitives.ReadUInt32LittleEndian(r.Source.AsSpan(0x2C))
                    : 0;
                payloads[payload] = payloads.GetValueOrDefault(payload) + 1;
                if ((payload & InvulnerabilityBit) != 0) Count("type 32 with 0x80000");
            }
        }
        foreach (var (key, value) in counts) _output.WriteLine($"{key}={value}");
        foreach (var (key, value) in payloads) _output.WriteLine($"payload 0x{key:X8}={value}");

        Assert.Equal(10, counts["missions CW"]);
        Assert.Equal(5, counts["missions PA"]);
        // 128 type-32 records, all of them in the Crime War missions; Precinct Assault carries none.
        Assert.Equal(128, counts["type 32 total"]);
        Assert.Equal(128, counts["CW type 32"]);
        Assert.Equal(0, counts.GetValueOrDefault("PA type 32"));
        Assert.Equal(119, counts["CW Cact type 32"]);
        Assert.Equal(9, counts["CW Csac type 32"]);
        // Per-mission split (Cact / Csac).
        Assert.Equal(11, counts["CW LAX1 Cact type 32"]);
        Assert.Equal(12, counts["CW LAX2 Cact type 32"]);
        Assert.Equal(11, counts["CW M1A1 Cact type 32"]);
        Assert.Equal(15, counts["CW M2C Cact type 32"]);
        Assert.Equal(15, counts["CW M3A Cact type 32"]);
        Assert.Equal(1, counts["CW M3A Csac type 32"]);
        Assert.Equal(16, counts["CW M3B Cact type 32"]);
        Assert.Equal(12, counts["CW M4A1 Cact type 32"]);
        Assert.Equal(3, counts["CW M4A1 Csac type 32"]);
        Assert.Equal(15, counts["CW OV Cact type 32"]);
        Assert.Equal(1, counts["CW OV Csac type 32"]);
        Assert.Equal(12, counts["CW UN Cact type 32"]);
        Assert.Equal(4, counts["CW UN Csac type 32"]);
        // The shipped payload words and their multiplicities; none carries the 0x80000 bit.
        Assert.Equal(9, payloads.Count);
        Assert.Equal(3, payloads[0x00000000]);
        Assert.Equal(3, payloads[0x00000001]);
        Assert.Equal(20, payloads[0x00000002]);
        Assert.Equal(15, payloads[0x00000004]);
        Assert.Equal(10, payloads[0x00000010]);
        Assert.Equal(15, payloads[0x00000020]);
        Assert.Equal(12, payloads[0x00000040]);
        Assert.Equal(49, payloads[0x00020000]);
        Assert.Equal(1, payloads[0x00020077]);
        Assert.Equal(0, counts.GetValueOrDefault("type 32 with 0x80000"));
    }

    [RetailFact]
    public void ShippedPickupPlacementsCarryNoInvulnerabilityPayload()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var counts = new SortedDictionary<string, int>();
        void Count(string key) => counts[key] = counts.GetValueOrDefault(key) + 1;
        var payloads = new SortedDictionary<uint, int>();
        foreach (string dir in new[] { "CW", "PA" })
        foreach (string path in Directory.GetFiles(Path.Combine(disc, dir), "*.MIS").OrderBy(p => p))
        {
            string mission = Path.GetFileNameWithoutExtension(path);
            var file = new MisFile(path);
            var field = WeaponPickups.FromMission(file.Bytes, WeaponCatalog.LoadRegistry(file), map: null);
            foreach (var pickup in field.Items)
            {
                Count($"{dir} {mission} pickups");
                Count($"{dir} pickups");
                Count("pickups total");
                if ((pickup.Payload & WeaponPickups.TimerA) != 0) Count("pickups with 0x40000");
                payloads[pickup.Payload] = payloads.GetValueOrDefault(pickup.Payload) + 1;
                if ((pickup.Payload & InvulnerabilityBit) != 0) Count("pickups with 0x80000");
            }
        }
        foreach (var (key, value) in counts) _output.WriteLine($"{key}={value}");
        foreach (var (key, value) in payloads) _output.WriteLine($"payload 0x{key:X8}={value}");

        // 50 type-0x10 placements, all of them in the Precinct Assault missions.
        Assert.Equal(50, counts["pickups total"]);
        Assert.Equal(0, counts.GetValueOrDefault("CW pickups"));
        Assert.Equal(50, counts["PA pickups"]);
        Assert.Equal(11, counts["PA CONFT pickups"]);
        Assert.Equal(9, counts["PA HK pickups"]);
        Assert.Equal(9, counts["PA JOKE pickups"]);
        Assert.Equal(12, counts["PA OVMP pickups"]);
        Assert.Equal(9, counts["PA SLIM pickups"]);
        // The 0x40000 timer bit of todo 242 is shipped (10 records, all 0x03040000); the
        // adjacent 0x80000 invulnerability bit of the resupply binding is not.
        Assert.Equal(10, counts["pickups with 0x40000"]);
        Assert.Equal(8, payloads.Count);
        Assert.Equal(5, payloads[0x03000001]);
        Assert.Equal(5, payloads[0x03000002]);
        Assert.Equal(5, payloads[0x03000004]);
        Assert.Equal(7, payloads[0x03000010]);
        Assert.Equal(6, payloads[0x03000020]);
        Assert.Equal(7, payloads[0x03000040]);
        Assert.Equal(5, payloads[0x03020000]);
        Assert.Equal(10, payloads[0x03040000]);
        Assert.Equal(0, counts.GetValueOrDefault("pickups with 0x80000"));
    }
}
