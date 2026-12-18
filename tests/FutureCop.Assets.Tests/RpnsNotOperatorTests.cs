using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Complemented byte-literal decoding of the retail RPNS VM (<see cref="RpnsScriptVm.Execute"/>):
/// op 1 reads an unsigned byte <c>script[pc++]</c> and pushes its 32-bit bitwise complement
/// <c>~a</c> (<c>gInterpretEntityScript.c:198-201</c>). Because the operand is zero-extended before
/// complementing, values above <c>0x7F</c> yield negative words (<c>~0x80 == -129</c>,
/// <c>~0xFF == -256</c>) rather than being sign-extended first.
/// </summary>
/// <remarks>
/// The same hex rows are replayed through the unchanged C by
/// <c>tests/host/rpns-purchase/run.sh</c> from <c>tests/golden/rpns-extra-294.vectors</c>. The
/// operands are synthetic: nothing here claims that these constants occur on disc.
/// </remarks>
public sealed class RpnsNotOperatorTests
{
    // Default arguments throughout: arg1 = 0, arg2 = -1 (no initial push), entity null. `01 80`
    // complements unsigned 128 to -129 and `01 ff` complements unsigned 255 to -256. The trailing
    // 0x00 ends the script without touching any variable bank or engine callback.
    [Theory]
    [InlineData("018000", -129)]
    [InlineData("01ff00", -256)]
    public void Op1ComplementsUnsignedByteAsWordAndLeavesStateUntouched(string hex, int expected)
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

        int result = RpnsScriptVm.Execute(Convert.FromHexString(hex), state);

        Assert.Equal(expected, result);
        Assert.False(state.Disabled);
        Assert.Equal(0, spawnerCommands);
        Assert.Equal(0, events);
        Assert.Equal(session, state.GameSession);
        Assert.Equal(vars, state.ScriptVars);
        Assert.Equal(countdowns, state.Countdowns);
        Assert.Equal(pointerBank, state.SessionPointerBank);
        Assert.Equal(opcodeTable, state.OpcodeTable);
        Assert.Equal(missionTable, state.MissionTable);
    }
}
