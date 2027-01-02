using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Ops 44 and 45 push the normalized C logical results of <c>b &amp;&amp; a</c> and
/// <c>b || a</c> in func_80069D68 (gInterpretEntityScript.c:184-189,361-366,408-415).
/// </summary>
/// <remarks>
/// The same synthetic bytecode rows are replayed through the unchanged C by
/// <c>tests/host/rpns-purchase/run.sh</c> from <c>tests/golden/rpns-extra-291.vectors</c>;
/// they are not claimed to occur in shipped scripts.
/// </remarks>
public sealed class RpnsLogicalResultTests
{
    // `01 00` pushes -1, `82` pushes 2, and `80` pushes 0; a is popped before b.
    // Defaults: arg1 = 0, arg2 = -1 (no initial push), entity null. Assert the full result word.
    [Theory]
    [InlineData("0100822c00", 1)]
    [InlineData("0100802c00", 0)]
    [InlineData("0100802d00", 1)]
    [InlineData("80802d00", 0)]
    public void LogicalOperationsReturnNormalizedWords(string hex, int expected)
    {
        var state = new RpnsVmState();

        int result = RpnsScriptVm.Execute(Convert.FromHexString(hex), state);

        Assert.Equal(expected, result);
    }
}
