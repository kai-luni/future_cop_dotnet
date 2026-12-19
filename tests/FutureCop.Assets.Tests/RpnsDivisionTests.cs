using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Signed division and remainder of the retail RPNS VM (<see cref="RpnsScriptVm.Execute"/>): op 42
/// pushes <c>b / a</c> and op 43 pushes <c>b % a</c> after the divisor has been popped first
/// (<c>80069D68.c:184-189,355-360</c>). Both truncate toward zero, so the quotient rounds toward zero
/// and the remainder carries the dividend's sign. The divisor is nonzero in every case; the
/// zero-divisor guard and the signed overflow trap are not under test.
/// </summary>
/// <remarks>
/// The same hex rows are replayed through the unchanged C by
/// <c>tests/host/rpns-purchase/run.sh</c> from <c>tests/golden/rpns-extra-282.vectors</c>. The
/// operands are synthetic: nothing here claims that these constants occur on disc.
/// </remarks>
public sealed class RpnsDivisionTests
{
    // Default arguments throughout: arg1 = 0, arg2 = -1 (no initial push), entity null. `01 06`
    // pushes the complement of 0x06 (-7) and the 7-bit literal `0x83` pushes 3; `87` pushes 7 and
    // `01 02` then pushes -3. The trailing 0x00 ends the script and the return is the top word.
    [Theory]
    [InlineData("0106832a00", -2)]
    [InlineData("8701022a00", -2)]
    public void Op42SignedDivideMatchesGInterpretEntityScript(string hex, int expected)
    {
        var state = new RpnsVmState();

        int result = RpnsScriptVm.Execute(Convert.FromHexString(hex), state);

        Assert.Equal(expected, result);
    }

    // Both quotient rows are -2, so op 43 is what pins the sign rule: truncation gives -1 for
    // -7 % 3 and 1 for 7 % -3, while a remainder forced nonnegative would give 2 and -2.
    [Theory]
    [InlineData("0106832b00", -1)]
    [InlineData("8701022b00", 1)]
    public void Op43SignedRemainderMatchesGInterpretEntityScript(string hex, int expected)
    {
        var state = new RpnsVmState();

        int result = RpnsScriptVm.Execute(Convert.FromHexString(hex), state);

        Assert.Equal(expected, result);
    }
}
