using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class RpnsGroupCommandStackTests
{
    // Both scripts run against unchanged func_80069D68 in check_group_command_stack().
    // Op 57 consumes group, kind and value without pushing a result; the sentinel remains.
    [Theory]
    [InlineData("97A0AD01013900", 23)]
    [InlineData("C7A0AD04000001023900", 71)]
    public void GroupCommandLeavesUnderlyingSentinel(string code, int sentinel)
    {
        var state = new RpnsVmState();

        Assert.Equal(sentinel, RpnsScriptVm.Execute(Convert.FromHexString(code), state));
    }

    [Theory]
    [InlineData("97A0AD01013900", -2)]
    [InlineData("C7A0AD04000001023900", 258)]
    public void GroupCommandDispatchesFullSignedWordsOnlyToGroup(string code, int value)
    {
        var groups = new List<(int Group, int Kind, int Value)>();
        var tags = new List<(int Tag, int Kind, int Value)>();
        var teams = new List<(int Team, int Kind, int Value)>();
        var spawnerIds = new List<(int Id, int Kind, int Value)>();
        var spawnerGroups = new List<(int Group, int Kind, int Value)>();
        var state = new RpnsVmState
        {
            OnCommandByGroup = (group, kind, payload) => groups.Add((group, kind, payload)),
            OnCommandByTag = (tag, kind, payload) => tags.Add((tag, kind, payload)),
            OnCommandByTeam = (team, kind, payload) => teams.Add((team, kind, payload)),
            OnSpawnerCommandById = (id, kind, payload) => spawnerIds.Add((id, kind, payload)),
            OnSpawnerCommandByGroup = (group, kind, payload) => spawnerGroups.Add((group, kind, payload)),
        };

        RpnsScriptVm.Execute(Convert.FromHexString(code), state);

        Assert.Equal((32, 45, value), Assert.Single(groups));
        Assert.Empty(tags);
        Assert.Empty(teams);
        Assert.Empty(spawnerIds);
        Assert.Empty(spawnerGroups);
    }
}
