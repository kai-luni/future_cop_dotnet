using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class RpnsOpcodeTableWrapTests
{
    private static RpnsVmState SeedState(Func<int> random)
    {
        var state = new RpnsVmState { RandomSource = random };
        for (int i = 0; i < 32; i++)
            state.OpcodeTable[i] = 100 + 7 * i;
        return state;
    }

    // The same scripts and seeded table run through unchanged func_80069D68 in
    // check_opcode_table_wrap() (tests/host/rpns-purchase/harness.c).
    [Fact]
    public void NonnegativeIndicesWrapWithoutDrawingOrChangingTable()
    {
        int randomCalls = 0;
        var state = SeedState(() => { randomCalls++; return 0; });
        int[] seeded = (int[])state.OpcodeTable.Clone();

        Assert.Equal(317, RpnsScriptVm.Execute(new byte[] { 0x9F, 0x0B, 0x00 }, state));
        Assert.Equal(100, RpnsScriptVm.Execute(new byte[] { 0xA0, 0x0B, 0x00 }, state));
        Assert.Equal(317, RpnsScriptVm.Execute(new byte[] { 0xBF, 0x0B, 0x00 }, state));
        Assert.Equal(100, RpnsScriptVm.Execute(new byte[] { 0xC0, 0x0B, 0x00 }, state));
        Assert.Equal(0, randomCalls);
        Assert.Equal(seeded, state.OpcodeTable);
    }

    [Fact]
    public void NegativeOperandUsesTheCountingRandomSource()
    {
        int randomCalls = 0;
        var state = SeedState(() => { randomCalls++; return 0; });
        int[] seeded = (int[])state.OpcodeTable.Clone();

        // Op 1 complements 4 to -5; op 11 draws 0 and returns 0 % 5.
        Assert.Equal(0, RpnsScriptVm.Execute(new byte[] { 0x01, 0x04, 0x0B, 0x00 }, state));
        Assert.Equal(1, randomCalls);
        Assert.Equal(seeded, state.OpcodeTable);
    }
}
