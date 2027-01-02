using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class RpnsScriptVariableCapacityTests
{
    [Fact]
    public void DefaultStateHasOneHundredZeroedScriptVariables()
    {
        var state = new RpnsVmState();

        Assert.Equal(100, state.ScriptVars.Length);
        Assert.All(state.ScriptVars, value => Assert.Equal(0, value));
    }

    [Fact]
    public void StoresAndIndependentLoadsCoverBothSidesOfOldBoundary()
    {
        var state = new RpnsVmState();

        // The same scripts run through unchanged func_80069D68 in the guarded C probe.
        // Each stores a value with op 32, then reads it back with op 19.
        Assert.Equal(5, RpnsScriptVm.Execute(Convert.FromHexString("85BF20BF1300"), state));
        Assert.Equal(6, RpnsScriptVm.Execute(Convert.FromHexString("86C020C01300"), state));
        Assert.Equal(7, RpnsScriptVm.Execute(Convert.FromHexString("87E320E31300"), state));

        Assert.Equal(5, RpnsScriptVm.Execute(Convert.FromHexString("BF1300"), state));
        Assert.Equal(6, RpnsScriptVm.Execute(Convert.FromHexString("C01300"), state));
        Assert.Equal(7, RpnsScriptVm.Execute(Convert.FromHexString("E31300"), state));

        for (int i = 0; i < state.ScriptVars.Length; i++)
        {
            int expected = i switch { 63 => 5, 64 => 6, 99 => 7, _ => 0 };
            Assert.Equal(expected, state.ScriptVars[i]);
        }
    }
}
