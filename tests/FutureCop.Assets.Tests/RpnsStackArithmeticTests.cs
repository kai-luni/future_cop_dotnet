using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Binary stack arithmetic in the retail RPNS VM (<see cref="RpnsScriptVm.Execute"/>): op 40
/// pushes <c>b - a</c> and op 41 pushes the low word of <c>a * b</c>, after popping a first
/// (<c>gInterpretEntityScript.c:184-189,349-354</c>).
/// </summary>
/// <remarks>
/// The same synthetic bytecode rows are replayed through unchanged C by
/// <c>tests/host/rpns-purchase/run.sh</c> from <c>tests/golden/rpns-extra-293.vectors</c>;
/// these constants are not claimed to occur in shipped scripts.
/// </remarks>
public sealed class RpnsStackArithmeticTests
{
    // Default arguments: arg1 = 0, arg2 = -1 (no initial push), entity null. The first row
    // multiplies 0x40000001 by 3; the second subtracts ~3 (-4) from 1.
    [Theory]
    [InlineData("0440000001832900", -1073741821)]
    [InlineData("8101032800", 5)]
    public void BinaryStackArithmeticMatchesGInterpretEntityScript(string hex, int expected)
    {
        var state = new RpnsVmState();

        int result = RpnsScriptVm.Execute(Convert.FromHexString(hex), state);

        Assert.Equal(expected, result);
    }
}
