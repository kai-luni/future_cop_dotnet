using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Unary script-variable updates of the retail RPNS VM (<see cref="RpnsScriptVm.Execute"/>):
/// op 24 (<c>0x18</c>) increments <c>gScriptVmVars[a]</c> and op 28 (<c>0x1C</c>) decrements it,
/// and both push the slot index <c>a</c> back onto the operand stack rather than the updated
/// value (<c>gInterpretEntityScript.c:252-254,264-266,408-411</c>).
/// </summary>
/// <remarks>
/// The same hex rows are replayed through the unchanged C by
/// <c>tests/host/rpns-purchase/run.sh</c> from <c>tests/golden/rpns-extra-297.vectors</c> with
/// <c>varIdx</c> 7 and matching starting <c>varVal</c>. The constants are synthetic: nothing here
/// claims that these rows occur on disc.
/// </remarks>
public sealed class RpnsUnaryVariableIndexTests
{
    private const int Slot = 7;

    // Default arguments throughout: arg1 = 0, arg2 = -1 (no initial push), entity null. `87` pushes
    // the 7-bit literal 7; `18` is op 24 (increment) and `1c` is op 28 (decrement). The trailing
    // 0x00 ends the script, returning the pushed slot index 7 while slot 7 holds the updated word.
    [Theory]
    [InlineData("871800", -1, 7, 0)]
    [InlineData("871c00", 0, 7, -1)]
    public void Ops24And28UpdateScriptVarAndPushSlotIndex(
        string hex,
        int initialValue,
        int expectedReturn,
        int expectedStored)
    {
        var state = new RpnsVmState();
        int spawnerCommands = 0, events = 0;
        state.OnSpawnerCommandById = (_, _, _) => spawnerCommands++;
        state.OnAppendEvent = _ => events++;
        var session = state.GameSession.ToArray();
        var vars = state.ScriptVars.ToArray();
        var countdowns = state.Countdowns.ToArray();
        var pointerBank = state.SessionPointerBank.ToArray();
        var opcodeTable = state.OpcodeTable.ToArray();
        var missionTable = state.MissionTable.ToArray();
        state.ScriptVars[Slot] = initialValue;

        int result = RpnsScriptVm.Execute(Convert.FromHexString(hex), state);

        Assert.Equal(expectedReturn, result);
        Assert.Equal(expectedStored, state.ScriptVars[Slot]);
        vars[Slot] = expectedStored;
        Assert.Equal(vars, state.ScriptVars);
        Assert.False(state.Disabled);
        Assert.Equal(0, spawnerCommands);
        Assert.Equal(0, events);
        Assert.Equal(session, state.GameSession);
        Assert.Equal(countdowns, state.Countdowns);
        Assert.Equal(pointerBank, state.SessionPointerBank);
        Assert.Equal(opcodeTable, state.OpcodeTable);
        Assert.Equal(missionTable, state.MissionTable);
    }
}
