using FutureCop.Assets;
using FutureCop.Game;
using Xunit;
using Xunit.Abstractions;

namespace FutureCop.Assets.Tests;

public sealed class CactClassFiveCensusTests
{
    private readonly ITestOutputHelper _output;
    public CactClassFiveCensusTests(ITestOutputHelper output) => _output = output;

    [RetailFact]
    public void CensusShippedClassFiveRecordsAndType26InitialStates()
    {
        string disc = LevelTerrainTests.FindDisc()!;
        var counts = new SortedDictionary<string, int>();
        void Count(string key) => counts[key] = counts.GetValueOrDefault(key) + 1;
        foreach (string dir in new[] { "CW", "PA" })
        foreach (string path in Directory.GetFiles(Path.Combine(disc, dir), "*.MIS").OrderBy(p => p))
        {
            Count("missions " + dir);
            var file = new MisFile(path);
            var models = file.Models.ToDictionary(m => m.Id);
            foreach (var r in MissionEntities.Load(file))
            {
                if (r.Container is not (EntityContainer.Cact or EntityContainer.Csac) || r.Type is not (5 or 20 or 26 or 28)) continue;
                string label = $"{dir} {r.Container} type {r.Type}";
                Count(label);
                if (r.Type == 26) Count($"{dir} {r.Container} type26 state {r.U8(0x48)}");
                if (r.Type is 5 or 28 && models.TryGetValue(r.Model(), out var model) && model.AnimationClips.Count > 0)
                {
                    int clip = r.Type == 5 ? r.U8(0x48) : 0;
                    Count(label + " animated");
                    if (clip < model.AnimationClips.Count) Count(label + $" initial clip type {model.AnimationClips[clip].Type}");
                    else Count(label + " invalid initial clip");
                }
                else if (r.Type is 5 or 28)
                {
                    Count(label + (models.ContainsKey(r.Model()) ? " without clips" : " model missing"));
                }
            }
        }
        foreach (var (key, value) in counts) _output.WriteLine($"{key}={value}");
        Assert.Equal(10, counts["missions CW"]);
        Assert.Equal(5, counts["missions PA"]);
        Assert.Equal(94, counts["CW Cact type 26"]);
        Assert.Equal(176, counts["CW Csac type 26"]);
        Assert.Equal(31, counts["CW Cact type 5 initial clip type 2"]);
        Assert.Equal(3, counts["CW Cact type 5 initial clip type 1"]);
        Assert.Equal(37, counts["CW Cact type26 state 0"]);
        Assert.Equal(57, counts["CW Cact type26 state 1"]);
        Assert.Equal(61, counts["CW Csac type26 state 0"]);
        Assert.Equal(99, counts["CW Csac type26 state 1"]);
        Assert.Equal(8, counts["CW Csac type26 state 3"]);
        Assert.Equal(4, counts["CW Csac type26 state 4"]);
        Assert.Equal(4, counts["CW Csac type26 state 5"]);
    }
}
