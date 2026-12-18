using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class RpnsDirectSessionUpdateTests
{
    // Synthetic rows also replayed against func_80069D68 by the C harness. `01 00` pushes
    // -1 and `99` pushes slot 25; ops 48 and 52 update that slot and push its index, not
    // its new balance (gInterpretEntityScript.c:267-269,279-281,408-415). Execute uses
    // the default arguments: arg1 = 0, arg2 = -1, entity = null.
    [Theory]
    [InlineData("0100993000", -1)]
    [InlineData("0100993400", 1)]
    public void SignedDirectUpdatePushesSlotIndex(string hex, int expectedSlot)
    {
        var state = new RpnsVmState();

        int result = RpnsScriptVm.Execute(Convert.FromHexString(hex), state);

        Assert.Equal(25, result);
        Assert.Equal(expectedSlot, state.GameSession[25]);
        for (int i = 0; i < state.GameSession.Length; i++)
        {
            if (i != 25)
                Assert.Equal(0, state.GameSession[i]);
        }
        Assert.All(state.ScriptVars, value => Assert.Equal(0, value));
        Assert.All(state.Countdowns, value => Assert.Equal(-10, value));
        Assert.All(state.SessionPointerBank, value => Assert.Equal(0, value));
    }
}
