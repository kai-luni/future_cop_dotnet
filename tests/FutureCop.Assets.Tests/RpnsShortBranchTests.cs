using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Short forward branches of the retail RPNS VM (<see cref="RpnsScriptVm.Execute"/>): op 8 and
/// op 20 when the popped condition is zero add an unsigned byte to the operand position itself;
/// otherwise op 20 skips the operand (<c>gInterpretEntityScript.c:148,179-186,320-327</c>).
/// </summary>
/// <remarks>
/// The same hex rows are replayed through the unchanged C by
/// <c>tests/host/rpns-purchase/run.sh</c> from <c>tests/golden/rpns-extra-290.vectors</c>. The
/// bytecode is synthetic: nothing here claims that it occurs on disc.
/// </remarks>
public sealed class RpnsShortBranchTests
{
    // Default arguments: arg1 = 0, arg2 = -1 (no initial push), entity null. A displacement of
    // 0x80 jumps forward from the operand over 127 filler bytes to `87 00` (push 7, end). For the
    // nonzero op 20 condition, the operand is skipped and `86 00` (push 6, end) runs instead.
    [Theory]
    [InlineData("0880000000000000000000000000000000000000000000000000000000000000" +
        "0000000000000000000000000000000000000000000000000000000000000000" +
        "0000000000000000000000000000000000000000000000000000000000000000" +
        "0000000000000000000000000000000000000000000000000000000000000000" +
        "008700", 7)]
    [InlineData("8014800000000000000000000000000000000000000000000000000000000000" +
        "0000000000000000000000000000000000000000000000000000000000000000" +
        "0000000000000000000000000000000000000000000000000000000000000000" +
        "0000000000000000000000000000000000000000000000000000000000000000" +
        "00008700", 7)]
    [InlineData("8114808600000000000000000000000000000000000000000000000000000000" +
        "0000000000000000000000000000000000000000000000000000000000000000" +
        "0000000000000000000000000000000000000000000000000000000000000000" +
        "0000000000000000000000000000000000000000000000000000000000000000" +
        "00008700", 6)]
    public void ShortForwardBranchesMatchGInterpretEntityScript(string hex, int expected)
    {
        var state = new RpnsVmState();

        int result = RpnsScriptVm.Execute(Convert.FromHexString(hex), state);

        Assert.Equal(expected, result);
    }
}
