using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Entry-order boundary of the retail RPNS VM (<see cref="RpnsScriptVm.Execute"/>): unchanged
/// <c>gInterpretEntityScript</c> (<c>80069D68.c:163-168</c>) returns 1 for a leading zero byte
/// BEFORE it checks the <c>gScriptVmDisabled</c> latch, and a set latch returns 0 before any
/// opcode dispatch, so the variable store at <c>80069D68.c:240-242</c> never runs while disabled.
/// Checking the latch first would turn an empty, successful script into a failed condition;
/// checking it after dispatch could allow a write during shutdown.
/// </summary>
/// <remarks>
/// The same scripts run through unchanged <c>func_80069D68</c> under QEMU by the controlled probe
/// <c>check_entry_order()</c> in <c>tests/host/rpns-purchase/harness.c</c>. Default arguments
/// throughout: arg1 = 0, arg2 = -1 (no initial push), entity null. The latch is set directly on
/// <see cref="RpnsVmState.Disabled"/>; no live shutdown script or teardown wiring is inferred.
/// </remarks>
public sealed class RpnsEntryOrderTests
{
    private const int Slot = 3;
    private const int Preloaded = 42;

    // 00: leading zero byte, the empty successful script.
    private static readonly byte[] Empty = { 0x00 };

    // 87 83 20 00: push 7, push 3, op 32 stores gScriptVmVars[3] = 7 (80069D68.c:240-242), then the
    // trailing zero ends the script and the initial stack word 1 is returned (80069D68.c:414-415).
    private static readonly byte[] StoreVar3 = { 0x87, 0x83, 0x20, 0x00 };

    [Fact]
    public void LeadingZeroReturnsOneBeforeDisabledLatchIsChecked()
    {
        var state = new RpnsVmState();
        state.Disabled = true;

        Assert.Equal(1, RpnsScriptVm.Execute(Empty, state));
        Assert.True(state.Disabled);
    }

    [Fact]
    public void DisabledLatchReturnsZeroAndLeavesStoredVariableUntouched()
    {
        var state = new RpnsVmState();
        state.Disabled = true;
        state.ScriptVars[Slot] = Preloaded;

        Assert.Equal(0, RpnsScriptVm.Execute(StoreVar3, state));
        Assert.Equal(Preloaded, state.ScriptVars[Slot]);
        Assert.True(state.Disabled);
    }

    [Fact]
    public void ClearedLatchReplaysStoreAndReturnsInitialStackWord()
    {
        var state = new RpnsVmState();
        state.Disabled = true;
        state.ScriptVars[Slot] = Preloaded;
        Assert.Equal(0, RpnsScriptVm.Execute(StoreVar3, state));
        Assert.Equal(Preloaded, state.ScriptVars[Slot]);

        state.Disabled = false;

        Assert.Equal(1, RpnsScriptVm.Execute(StoreVar3, state));
        Assert.Equal(7, state.ScriptVars[Slot]);
    }
}
