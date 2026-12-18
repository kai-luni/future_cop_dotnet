using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Word-literal boundaries of the retail RPNS VM (<see cref="RpnsScriptVm.Execute"/>): op 4 consumes
/// four bytes most significant first (<c>80069D68.c:207-214</c>), so an embedded zero inside the
/// constant is data rather than the end of the script, and the next instruction starts at the fifth
/// byte (<c>80069D68.c:346-348</c>).
/// </summary>
/// <remarks>
/// The same hex rows are replayed through the unchanged C by
/// <c>tests/host/rpns-purchase/run.sh</c> from <c>tests/golden/rpns-extra-281.vectors</c>. The
/// constants are synthetic: nothing here claims that <c>0xFF00817E</c> occurs on disc.
/// </remarks>
public sealed class RpnsWordLiteralTests
{
    // Default arguments throughout: arg1 = 0, arg2 = -1 (no initial push), entity null. The scripts
    // touch no variable, session slot, countdown or callback, so only the operand stack carries the
    // word and the row after it pins where decoding resumed.
    [Theory]
    [InlineData("04ff00817e00", -16744066)]
    [InlineData("04ff00817e812700", -16744065)]
    public void ExecuteDecodesWordWithEmbeddedZeroAndResumesAfterIt(string hex, int expected)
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

        Assert.Equal(expected, RpnsScriptVm.Execute(Convert.FromHexString(hex), state));

        Assert.Equal(0, spawnerCommands);
        Assert.Equal(0, events);
        Assert.Equal(session, state.GameSession);
        Assert.Equal(vars, state.ScriptVars);
        Assert.Equal(countdowns, state.Countdowns);
        Assert.Equal(pointerBank, state.SessionPointerBank);
        Assert.Equal(opcodeTable, state.OpcodeTable);
        Assert.Equal(missionTable, state.MissionTable);
    }

    // A zero byte ends the script only where an opcode would be read (80069D68.c:163-165). The same
    // byte inside the four-byte constant stays data and the following byte is a real opcode.
    [Fact]
    public void LeadingZeroEndsScriptWhileEmbeddedZeroDoesNot()
    {
        var state = new RpnsVmState();
        Assert.Equal(1, RpnsScriptVm.Execute(new byte[] { 0x00, 0x04, 0xFF, 0x00, 0x81, 0x7E, 0x00 }, state));
        Assert.Equal(-16744066, RpnsScriptVm.Execute(new byte[] { 0x04, 0xFF, 0x00, 0x81, 0x7E, 0x00 }, state));
    }
}
