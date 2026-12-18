using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Full-word equality and inequality in the retail RPNS VM (<see cref="RpnsScriptVm.Execute"/>):
/// op 33 and op 34 compare two s32 operands and push 0 or 1 (gInterpretEntityScript.c:184-189,
/// 328-333).
/// </summary>
/// <remarks>
/// The same synthetic hex rows are replayed through the unchanged C by
/// <c>tests/host/rpns-purchase/run.sh</c> from <c>tests/golden/rpns-extra-295.vectors</c>;
/// no claim is made that these constants occur on disc.
/// </remarks>
public sealed class RpnsWordEqualityTests
{
    // Default arguments: arg1 = 0, arg2 = -1 (no initial push), entity null. Op 4 pushes 65537
    // and the inline literal pushes 1; op 1 and op 4 push -1 via different encodings. The trailing
    // 0x00 ends the script without touching a variable bank or engine callback.
    [Theory]
    [InlineData("0400010001812100", 0)]
    [InlineData("0400010001812200", 1)]
    [InlineData("010004ffffffff2100", 1)]
    [InlineData("010004ffffffff2200", 0)]
    public void Ops33And34CompareFullWords(string hex, int expected)
    {
        var state = new RpnsVmState();

        int result = RpnsScriptVm.Execute(Convert.FromHexString(hex), state);

        Assert.Equal(expected, result);
    }
}
