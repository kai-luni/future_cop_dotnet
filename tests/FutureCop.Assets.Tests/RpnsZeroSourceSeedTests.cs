using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class RpnsZeroSourceSeedTests
{
    // These same terminated scripts and source values run against unchanged func_80069D68 in
    // check_zero_source_seed (tests/host/rpns-purchase/harness.c). The inputs are synthetic.
    // Op 9 logically negates the initial top word; negative sources leave the fallback 1 on top.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(-1, 0)]
    [InlineData(-23, 0)]
    [InlineData(0x12345678, 0)]
    public void LogicalNotDistinguishesZeroSourceFromMissingSource(int source, int expected)
    {
        byte[] script = { 0x09, 0x00 };

        Assert.Equal(expected, RpnsScriptVm.Execute(script, new RpnsVmState(), arg1: 0, arg2: source));
    }

    // Push 7 and add it to the initial top word, retaining the full positive source value.
    [Theory]
    [InlineData(0, 7)]
    [InlineData(-1, 8)]
    [InlineData(-23, 8)]
    [InlineData(0x12345678, 0x1234567f)]
    public void AdditionUsesFullSourceOrFallbackWord(int source, int expected)
    {
        byte[] script = { 0x87, 0x27, 0x00 };

        Assert.Equal(expected, RpnsScriptVm.Execute(script, new RpnsVmState(), arg1: 0, arg2: source));
    }
}
