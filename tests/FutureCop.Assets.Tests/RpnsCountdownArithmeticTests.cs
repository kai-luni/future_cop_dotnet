using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class RpnsCountdownArithmeticTests
{
    // Cases verified with func_80069D68 on QEMU MIPS, using the rpns-purchase host
    // harness with countdown[3] as its raw input/output. 17 represents an elapsed
    // positive timer, not an integral script time (gStepScriptVmCountdowns).
    [Theory]
    [InlineData("831700", -10, -5)]
    [InlineData("831700", 17, 22)]
    [InlineData("831700", 2147483646, -2147483645)]
    [InlineData("831b00", -10, -15)]
    [InlineData("831b00", 17, 12)]
    [InlineData("831b00", 2147483646, 2147483641)]
    [InlineData("84833200", -10, 10)]
    [InlineData("84833200", 17, 37)]
    [InlineData("0102833200", 17, 2)]
    [InlineData("047fffffff833200", 2147483646, -7)]
    [InlineData("84833600", -10, -30)]
    [InlineData("84833600", 17, -3)]
    [InlineData("0102833600", 17, 32)]
    [InlineData("047fffffff833600", 2147483646, 3)]
    public void ArithmeticUpdatesRawCountdownAndReturnsIndex(string code, int initial, int expected)
    {
        var state = new RpnsVmState();
        state.Countdowns[3] = initial;

        int result = RpnsScriptVm.Execute(Convert.FromHexString(code), state);

        Assert.Equal(3, result);
        Assert.Equal(expected, state.Countdowns[3]);
        Assert.Equal(-10, state.Countdowns[4]);
    }

    [Theory]
    [InlineData("83171200", -1, -5)]
    [InlineData("831b1200", -3, -15)]
    [InlineData("8483321200", 2, 10)]
    [InlineData("8483361200", -6, -30)]
    public void ArithmeticPushesIndexForFollowingCountdownLoad(string code, int expected, int raw)
    {
        var state = new RpnsVmState();

        int result = RpnsScriptVm.Execute(Convert.FromHexString(code), state);

        Assert.Equal(expected, result);
        Assert.Equal(raw, state.Countdowns[3]);
    }
}
