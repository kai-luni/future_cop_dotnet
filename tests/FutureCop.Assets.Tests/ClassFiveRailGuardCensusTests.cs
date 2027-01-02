using FutureCop.Assets;
using FutureCop.Game;
using Xunit;
using Xunit.Abstractions;

namespace FutureCop.Assets.Tests;

public sealed class ClassFiveRailGuardCensusTests
{
    private readonly ITestOutputHelper _output;
    public ClassFiveRailGuardCensusTests(ITestOutputHelper output) => _output = output;

    [RetailFact]
    public void CensusInitialRailFlagAndSignedOffset()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var counts = new SortedDictionary<string, int>();
        var candidates = new List<string>();
        foreach (string dir in new[] { "CW", "PA" })
        foreach (string path in Directory.GetFiles(Path.Combine(disc, dir), "*.MIS").OrderBy(p => p))
        foreach (var record in MissionEntities.Load(new MisFile(path)))
        {
            if (record.Container is not (EntityContainer.Cact or EntityContainer.Csac) || record.Type is not (5 or 20 or 26 or 28)) continue;
            bool flag = (record.U16(0x34) & 0x2000) != 0;
            short offset = unchecked((short)record.U16(0x38));
            string key = $"{dir} {record.Container} type {record.Type} flag={flag} offset={(offset > 0 ? "positive" : offset < 0 ? "negative" : "zero")}";
            counts[key] = counts.GetValueOrDefault(key) + 1;
            if (flag && offset > 0) candidates.Add($"{dir}/{Path.GetFileName(path)} {record.Container} type {record.Type} id {record.Id} offset={offset}");
        }
        foreach (var (key, count) in counts) _output.WriteLine($"{key}: {count}");
        foreach (string candidate in candidates) _output.WriteLine(candidate);
        string[] expectedFlaggedGroups =
        {
            "CW Cact type 5 flag=True offset=positive",
            "CW Cact type 20 flag=True offset=positive",
            "CW Cact type 28 flag=True offset=positive",
            "CW Csac type 5 flag=True offset=positive",
            "CW Csac type 5 flag=True offset=zero",
            "CW Csac type 20 flag=True offset=positive",
            "CW Csac type 28 flag=True offset=positive",
        };
        Assert.Equal(expectedFlaggedGroups.OrderBy(x => x), counts.Keys.Where(x => x.Contains("flag=True")).OrderBy(x => x));
        Assert.Equal(682, counts.Values.Sum());
        Assert.Equal(50, candidates.Count);
        Assert.Equal(6, counts["CW Cact type 5 flag=True offset=positive"]);
        Assert.Equal(5, counts["CW Cact type 20 flag=True offset=positive"]);
        Assert.Equal(1, counts["CW Cact type 28 flag=True offset=positive"]);
        Assert.Equal(8, counts["CW Csac type 5 flag=True offset=positive"]);
        Assert.Equal(21, counts["CW Csac type 20 flag=True offset=positive"]);
        Assert.Equal(9, counts["CW Csac type 28 flag=True offset=positive"]);
        Assert.Equal(2, counts["CW Csac type 5 flag=True offset=zero"]);
        Assert.DoesNotContain(counts.Keys, key => key.Contains("type 26 flag=True"));
        Assert.DoesNotContain(counts.Keys, key => key.StartsWith("PA ") && key.Contains("flag=True"));
    }
}
