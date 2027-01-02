using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Wrapping stack addition in the retail RPNS VM (<see cref="RpnsScriptVm.Execute"/>): op 39
/// pushes the low 32-bit word of <c>a + b</c> (<c>gInterpretEntityScript.c:346-348</c>), so
/// INT32_MAX + 1 wraps to INT32_MIN and INT32_MIN + (-1) wraps to INT32_MAX.
/// </summary>
/// <remarks>
/// The same hex rows are replayed through the unchanged C by
/// <c>tests/host/rpns-purchase/run.sh</c> from <c>tests/golden/rpns-extra-296.vectors</c>. The wrap
/// results were measured under qemu-mipsel, not inferred from native C overflow. The operands are
/// synthetic: nothing here claims that these constants occur on disc.
/// </remarks>
public sealed class RpnsStackAddWrapTests
{
    // Default arguments throughout: arg1 = 0, arg2 = -1 (no initial push), entity null. `04`
    // pushes a big-endian 32-bit literal, `81` pushes 1 and `01 00` pushes ~0 (-1); op 39 (`27`)
    // then adds the two popped words. The trailing 0x00 ends the script without touching any
    // variable bank or engine callback.
    [Theory]
    [InlineData("047fffffff812700", -2147483648)]
    [InlineData("048000000001002700", 2147483647)]
    public void Op39WrapsStackAdditionAtBothSignedBoundaries(string hex, int expected)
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
