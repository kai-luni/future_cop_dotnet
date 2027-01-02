using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

/// <summary>
/// Opcode 60 of the retail RPNS VM (<see cref="RpnsScriptVm.Execute"/>) pops three words and
/// calls <c>gApplySpawnerCommandById(c, b, a)</c>, preserving the lower stack
/// (<c>gInterpretEntityScript.c:184-195,395-397,414-415</c>).
/// </summary>
/// <remarks>
/// The same hex rows are replayed through the unchanged C by
/// <c>tests/host/rpns-purchase/run.sh</c> from <c>tests/golden/rpns-extra-298.vectors</c>. The
/// operands are synthetic: nothing here claims that these constants occur on disc.
/// </remarks>
public sealed class RpnsSpawnerCommandArgumentTests
{
    // Default arguments: arg1 = 0, arg2 = -1 (no initial push), entity null. Push sentinel 7,
    // ID 34, command 71, then an op 4 word, and dispatch op 60 before ending with 0x00.
    [Theory]
    [InlineData("87a2c704ffff00013c00", -65535)]
    [InlineData("87a2c704000100013c00", 65537)]
    public void Op60DispatchesFullWordAndReturnsUntouchedSentinel(string hex, int expectedArgument)
    {
        var calls = new List<(int Id, int Command, int Argument)>();
        var state = new RpnsVmState
        {
            OnSpawnerCommandById = (id, command, argument) => calls.Add((id, command, argument)),
        };

        int result = RpnsScriptVm.Execute(Convert.FromHexString(hex), state);

        Assert.Equal(7, result);
        Assert.Equal((34, 71, expectedArgument), Assert.Single(calls));
    }
}
