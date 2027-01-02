using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Unsigned short-literal decoding of the retail RPNS VM (<see cref="RpnsScriptVm.Execute"/>):
/// op 2 pushes <c>script[pc++] + 0x80</c> from an unsigned byte and op 3 pushes
/// <c>(script[pc++] &lt;&lt; 8) | script[pc++]</c> (<c>80069D68.c:202-209</c>). Both operands are
/// unsigned, so values above <c>0x7F</c> and <c>0x7FFF</c> remain positive.
/// </summary>
/// <remarks>
/// The same hex rows are replayed through the unchanged C by
/// <c>tests/host/rpns-purchase/run.sh</c> from <c>tests/golden/rpns-extra-289.vectors</c>. The
/// operands are synthetic: nothing here claims that these constants occur on disc.
/// </remarks>
public sealed class RpnsShortLiteralTests
{
    // Default arguments throughout: arg1 = 0, arg2 = -1 (no initial push), entity null. `02 ff`
    // decodes unsigned 255 + 128 = 383 and `03 ff 80` decodes (0xFF << 8) | 0x80 = 65408. The
    // trailing 0x00 ends the script without touching any variable bank or engine callback.
    [Theory]
    [InlineData("02ff00", 383)]
    [InlineData("03ff8000", 65408)]
    public void Ops2And3DecodeUnsignedShortLiteralsAndLeaveStateUntouched(string hex, int expected)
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
