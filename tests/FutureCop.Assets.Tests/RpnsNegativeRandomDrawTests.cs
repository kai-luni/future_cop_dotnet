using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class RpnsNegativeRandomDrawTests
{
    // The same scripts and signed draws run through unchanged func_80069D68 in
    // check_negative_random_draw() (tests/host/rpns-purchase/harness.c).
    // Signed-minimum draws are excluded from this fixture: the sign fold overflows
    // there in both engines (80069D68.c:302-307).
    [Fact]
    public void NegativeBoundFoldsDrawSignBeforeRemainder()
    {
        int[] draws = { -27, 27, -43 };
        int drawIndex = 0;
        int randomCalls = 0;
        var state = new RpnsVmState
        {
            RandomSource = () =>
            {
                randomCalls++;
                return draws[drawIndex++];
            }
        };
        for (int i = 0; i < 32; i++)
            state.OpcodeTable[i] = 100 + 7 * i;
        int[] seeded = (int[])state.OpcodeTable.Clone();

        // Op 1 complements 9 to the bound -10; op 11 takes one draw and folds its
        // sign before the remainder: -27 -> 27 % 10, 27 -> 27 % 10, -43 -> 43 % 10.
        Assert.Equal(7, RpnsScriptVm.Execute(new byte[] { 0x01, 0x09, 0x0B, 0x00 }, state));
        Assert.Equal(1, randomCalls);
        Assert.Equal(7, RpnsScriptVm.Execute(new byte[] { 0x01, 0x09, 0x0B, 0x00 }, state));
        Assert.Equal(2, randomCalls);
        Assert.Equal(3, RpnsScriptVm.Execute(new byte[] { 0x01, 0x09, 0x0B, 0x00 }, state));
        Assert.Equal(3, randomCalls);
        Assert.Equal(seeded, state.OpcodeTable);
    }

    [Fact]
    public void BoundMinusOneStillConsumesOneDrawAndReturnsZero()
    {
        int randomCalls = 0;
        var state = new RpnsVmState
        {
            RandomSource = () =>
            {
                randomCalls++;
                return -27;
            }
        };

        // Op 1 complements 0 to the bound -1; the draw folds to 27 and 27 % 1 is 0.
        Assert.Equal(0, RpnsScriptVm.Execute(new byte[] { 0x01, 0x00, 0x0B, 0x00 }, state));
        Assert.Equal(1, randomCalls);
    }
}
