using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Signed ordering of the four ordered retail RPNS comparisons (<see cref="RpnsScriptVm.Execute"/>):
/// op 35 (0x23) pushes <c>b &gt; a</c>, op 36 (0x24) <c>b &gt;= a</c>, op 37 (0x25) <c>b &lt; a</c>
/// and op 38 (0x26) <c>b &lt;= a</c> (<c>80069D68.c:334-345</c>). The operands are read as signed
/// words, so a negative left operand is below any positive one.
/// </summary>
/// <remarks>
/// The same hex rows are replayed through the unchanged C by
/// <c>tests/host/rpns-purchase/run.sh</c> from <c>tests/golden/rpns-extra-285.vectors</c>. The
/// operands are synthetic: nothing here claims that these constants occur on disc.
/// </remarks>
public sealed class RpnsSignedOrderTests
{
    // Default arguments throughout: arg1 = 0, arg2 = -1 (no initial push), entity null. `01 00`
    // pushes ~0x00 (-1) and the 7-bit literal `0x81` pushes 1, so b = -1 and a = 1. Unsigned
    // ordering would answer 1 on the first two rows instead of 0.
    [Theory]
    [InlineData("0100812300", 0)]
    [InlineData("0100812400", 0)]
    [InlineData("0100812500", 1)]
    [InlineData("0100812600", 1)]
    public void MixedSignOrderedPredicatesMatchGInterpretEntityScript(string hex, int expected)
    {
        var state = new RpnsVmState();

        int result = RpnsScriptVm.Execute(Convert.FromHexString(hex), state);

        Assert.Equal(expected, result);
    }

    // Two negative operands: `01 00` twice pushes -1 twice, so b = a = -1 and only the two
    // non-strict rows answer 1. Dropping equality from either comparison turns its 1 into 0.
    [Theory]
    [InlineData("010001002300", 0)]
    [InlineData("010001002400", 1)]
    [InlineData("010001002500", 0)]
    [InlineData("010001002600", 1)]
    public void TiedNegativeOperandsMatchGInterpretEntityScript(string hex, int expected)
    {
        var state = new RpnsVmState();

        int result = RpnsScriptVm.Execute(Convert.FromHexString(hex), state);

        Assert.Equal(expected, result);
    }

    // Both prefixes as complete opcode-order matrices: each script is the prefix followed by one
    // 0x23..0x26 byte and the terminating 0x00, and every answer is compared exactly, so 0 and 1
    // cannot collapse into a single truth value.
    [Fact]
    public void OrderedPredicatesAnswerInOpcodeOrderForEachPrefix()
    {
        Assert.Equal(new[] { 0, 0, 1, 1 }, RunAll(0x01, 0x00, 0x81));
        Assert.Equal(new[] { 0, 1, 0, 1 }, RunAll(0x01, 0x00, 0x01, 0x00));
    }

    private static int[] RunAll(params byte[] prefix)
    {
        var results = new int[4];
        for (int i = 0; i < results.Length; i++)
        {
            var script = new byte[prefix.Length + 2];
            prefix.CopyTo(script, 0);
            script[prefix.Length] = (byte)(0x23 + i);
            results[i] = RpnsScriptVm.Execute(script, new RpnsVmState());
        }
        return results;
    }
}
