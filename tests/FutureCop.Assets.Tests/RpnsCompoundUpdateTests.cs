using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Compound script-variable updates of the retail RPNS VM (<see cref="RpnsScriptVm.Execute"/>): op 51
/// adds <c>b</c> to <c>gScriptVmVars[a]</c> and op 55 subtracts it, and both push the slot index
/// <c>a</c> afterwards, never the updated value
/// (<c>80069D68.c:228-230,276-278,288-290,408-415</c>). Op 19 reads through that index
/// (<c>80069D68.c:219-222</c>), so pushing the value instead would redirect the next read to
/// whatever slot the new value names.
/// </summary>
/// <remarks>
/// The same hex rows are replayed through the unchanged C by
/// <c>tests/host/rpns-purchase/run.sh</c> from <c>tests/golden/rpns-extra-284.vectors</c> with
/// <c>varIdx</c> 3 and <c>varVal</c> 5, i.e. the same starting slot word as here. The constants are
/// synthetic: nothing here claims that these rows occur on disc.
/// </remarks>
public sealed class RpnsCompoundUpdateTests
{
    private const int Slot = 3;
    private const int Initial = 5;
    private const int NeighbourBefore = -9;
    private const int NeighbourAfter = 9;

    // Default arguments throughout: arg1 = 0, arg2 = -1 (no initial push), entity null. `87` pushes
    // the 7-bit literal 7 and `83` pushes slot 3; `33` is op 51 (add assign) and `37` op 55
    // (subtract assign). The trailing `13` (op 19) reads back through the index the compound op
    // pushed, and 0x00 ends the script. 5 + 7 = 12 and 5 - 7 = -2 either way, so only the two
    // `...13...` rows distinguish the pushed index (12/-2) from a pushed value.
    [Theory]
    [InlineData("87833300", 3, 12)]
    [InlineData("87833700", 3, -2)]
    [InlineData("8783331300", 12, 12)]
    [InlineData("8783371300", -2, -2)]
    public void CompoundUpdatePushesSlotIndexNotUpdatedValue(string hex, int expected, int expectedSlot)
    {
        var state = new RpnsVmState();
        state.ScriptVars[Slot] = Initial;
        state.ScriptVars[Slot - 1] = NeighbourBefore;
        state.ScriptVars[Slot + 1] = NeighbourAfter;

        int result = RpnsScriptVm.Execute(Convert.FromHexString(hex), state);

        Assert.Equal(expected, result);
        Assert.Equal(expectedSlot, state.ScriptVars[Slot]);
        // Only the addressed slot may move; a stray write into a neighbouring slot would break the
        // following op 19 read as well.
        Assert.Equal(NeighbourBefore, state.ScriptVars[Slot - 1]);
        Assert.Equal(NeighbourAfter, state.ScriptVars[Slot + 1]);
    }
}
