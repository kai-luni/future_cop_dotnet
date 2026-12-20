using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class RpnsTeamCommandSignedPayloadTests
{
    // The same scripts run through unchanged func_80069D68 in check_team_command_signed_payload().
    // Op 58 consumes team, kind and value without pushing a result.
    [Theory]
    [InlineData("9781CC01013A00", 23)]
    [InlineData("C781CC04000001023A00", 71)]
    public void TeamCommandLeavesUnderlyingSentinel(string code, int sentinel)
    {
        var state = new RpnsVmState();

        Assert.Equal(sentinel, RpnsScriptVm.Execute(Convert.FromHexString(code), state));
    }

    [Theory]
    [InlineData("9781CC01013A00", -2)]
    [InlineData("C781CC04000001023A00", 258)]
    public void TeamCommandDispatchesFullSignedWordsOnlyToTeam(string code, int value)
    {
        var teams = new List<(int Team, int Kind, int Value)>();
        var groups = new List<(int Group, int Kind, int Value)>();
        var tags = new List<(int Tag, int Kind, int Value)>();
        var spawnerIds = new List<(int Id, int Kind, int Value)>();
        var spawnerGroups = new List<(int Group, int Kind, int Value)>();
        var state = new RpnsVmState
        {
            OnCommandByTeam = (team, kind, payload) => teams.Add((team, kind, payload)),
            OnCommandByGroup = (group, kind, payload) => groups.Add((group, kind, payload)),
            OnCommandByTag = (tag, kind, payload) => tags.Add((tag, kind, payload)),
            OnSpawnerCommandById = (id, kind, payload) => spawnerIds.Add((id, kind, payload)),
            OnSpawnerCommandByGroup = (group, kind, payload) => spawnerGroups.Add((group, kind, payload)),
        };

        RpnsScriptVm.Execute(Convert.FromHexString(code), state);

        Assert.Equal((1, 0x4c, value), Assert.Single(teams));
        Assert.Empty(groups);
        Assert.Empty(tags);
        Assert.Empty(spawnerIds);
        Assert.Empty(spawnerGroups);
    }
}
