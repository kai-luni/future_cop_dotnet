using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class RpnsSessionAddressWordTests
{
    private const int Slot = 3;
    private const int Address = 0x0012_3400;
    private const int Target = 1234;

    // 04 0000003C 10: pushes session index 0x3C (= PointerBankBase + 3) and loads it (op 16).
    private static readonly byte[] LoadSlotAddress = Convert.FromHexString("040000003C1000");

    // 83 11 00: dereferences slot 3 through its session address word (op 17).
    private static readonly byte[] DerefSlot = { 0x83, 0x11, 0x00 };

    private static byte[] Script(string hex) => Convert.FromHexString(hex);

    private static RpnsVmState StateWithSlot()
    {
        var state = new RpnsVmState();
        state.GameSession[RpnsVmState.PointerBankBase + Slot] = Address;
        state.SessionPointerBank[Slot] = Target;
        return state;
    }

    // The same scripts run through unchanged func_80069D68 in the C probe check_pointer_arithmetic()
    // (tests/host/rpns-purchase/harness.c), which compares the session load of the address word
    // before and after each script instead of absolute host addresses.
    [Theory]
    [InlineData("831600", 1)]
    [InlineData("831a00", -1)]
    [InlineData("82833100", 2)]
    [InlineData("82833500", -2)]
    public void AddressArithmeticReturnsSlotAndLeavesTarget(string code, int delta)
    {
        var state = StateWithSlot();

        Assert.Equal(Slot, RpnsScriptVm.Execute(Script(code), state));
        Assert.Equal(Address + delta, state.GameSession[RpnsVmState.PointerBankBase + Slot]);
        Assert.Equal(Target, state.SessionPointerBank[Slot]);
    }

    [Theory]
    [InlineData("831600", 1)]
    [InlineData("831a00", -1)]
    [InlineData("82833100", 2)]
    [InlineData("82833500", -2)]
    public void FollowingSessionLoadSeesAddressDelta(string code, int delta)
    {
        var state = StateWithSlot();
        int before = RpnsScriptVm.Execute(LoadSlotAddress, state);
        Assert.Equal(Address, before);

        RpnsScriptVm.Execute(Script(code), state);

        Assert.Equal(delta, RpnsScriptVm.Execute(LoadSlotAddress, state) - before);
        Assert.Equal(Target, state.SessionPointerBank[Slot]);
    }

    [Theory]
    [InlineData("831600", "831a00", 1)]
    [InlineData("82833100", "82833500", 2)]
    public void ReversedUpdateKeepsOriginalTargetReachable(string forward, string backward, int delta)
    {
        var state = StateWithSlot();

        Assert.Equal(Slot, RpnsScriptVm.Execute(Script(forward), state));
        Assert.Equal(Address + delta, state.GameSession[RpnsVmState.PointerBankBase + Slot]);
        Assert.Equal(Slot, RpnsScriptVm.Execute(Script(backward), state));
        Assert.Equal(Address, state.GameSession[RpnsVmState.PointerBankBase + Slot]);
        Assert.Equal(Target, RpnsScriptVm.Execute(DerefSlot, state));
    }

    [Fact]
    public void AddressArithmeticDoesNotSignalPointerWrite()
    {
        var writes = new List<(int Slot, int Value)>();
        var state = StateWithSlot();
        state.OnSessionPointerWrite = (slot, value) => writes.Add((slot, value));

        foreach (string code in new[] { "831600", "831a00", "82833100", "82833500" })
            Assert.Equal(Slot, RpnsScriptVm.Execute(Script(code), state));
        Assert.Empty(writes);
        Assert.Equal(Address, state.GameSession[RpnsVmState.PointerBankBase + Slot]);

        // 85 83 1e 00: op 30 (the write through gGameSession[a + 0x39]) is the only slot writer that
        // reports and the only one that changes the target. It pushes nothing, so the return is the
        // stack word below the two consumed operands.
        Assert.Equal(1, RpnsScriptVm.Execute(new byte[] { 0x85, 0x83, 0x1E, 0x00 }, state));
        Assert.Equal((Slot, 5), Assert.Single(writes));
        Assert.Equal(5, state.SessionPointerBank[Slot]);
        Assert.Equal(Address, state.GameSession[RpnsVmState.PointerBankBase + Slot]);
    }

    [Fact]
    public void AddressWordWrapsAs32BitSessionWord()
    {
        var state = new RpnsVmState();
        state.GameSession[RpnsVmState.PointerBankBase + Slot] = int.MaxValue;

        Assert.Equal(Slot, RpnsScriptVm.Execute(new byte[] { 0x83, 0x16, 0x00 }, state));
        Assert.Equal(int.MinValue, state.GameSession[RpnsVmState.PointerBankBase + Slot]);
        Assert.Equal(Slot, RpnsScriptVm.Execute(new byte[] { 0x83, 0x1A, 0x00 }, state));
        Assert.Equal(int.MaxValue, state.GameSession[RpnsVmState.PointerBankBase + Slot]);
    }

    [Fact]
    public void PurchasePadTimerAdvancesAddressWordThroughLevelVmState()
    {
        // Trigger at 0: slot 3's address word ++, then the session load of that word decides the
        // branch. Action at 9: gScriptVmVars[3]++ so the fired timer is visible.
        byte[] timerBytecode = Script("8316040000003C1000" + "831800");
        byte[] mission = PurchasePathTests.BuildSyntheticCfunMission(
            new[] { (count: -1, period: -40, rawRem: 0, trig: 0, act: 9) },
            timerBytecode);

        var pads = PurchasePadSystem.LoadFromMission(mission)!;
        Assert.Single(pads.Timers);
        pads.VmState.GameSession[RpnsVmState.PointerBankBase + Slot] = Address;

        Assert.Equal(0, pads.TickTimers(200)); // 80049564.c:51: remaining == 0 does not fire
        Assert.Equal(Address, pads.VmState.GameSession[RpnsVmState.PointerBankBase + Slot]);
        Assert.Equal(0, pads.VmState.ScriptVars[3]);

        Assert.Equal(1, pads.TickTimers(1)); // remaining -1 < 0 runs trigger, then action
        Assert.Equal(Address + 1, pads.VmState.GameSession[RpnsVmState.PointerBankBase + Slot]);
        Assert.Equal(1, pads.VmState.ScriptVars[3]);
        Assert.Equal(0, pads.VmState.SessionPointerBank[Slot]);
    }
}
