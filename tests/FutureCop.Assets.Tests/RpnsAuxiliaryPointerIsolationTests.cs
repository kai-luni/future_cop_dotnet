using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class RpnsAuxiliaryPointerIsolationTests
{
    // Same scripts and target observations as check_auxiliary_pointer_isolation in the C harness.
    private static readonly byte[] StoreAux = Convert.FromHexString("0101811E811100");
    private static readonly byte[] StoreEffect = Convert.FromHexString("85831E831100");
    private static readonly byte[] ReadAux = Convert.FromHexString("811100");
    private static readonly byte[] ReadEffect = Convert.FromHexString("831100");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InterleavedStoresKeepTargetsAndAddressWordsIndependent(bool effectFirst)
    {
        const int auxAddress = 0x123400;
        const int effectAddress = 0x567800;
        var state = new RpnsVmState();
        state.GameSession[RpnsVmState.PointerBankBase + 1] = auxAddress;
        state.GameSession[RpnsVmState.PointerBankBase + 3] = effectAddress;
        state.SessionPointerBank[1] = 111;
        state.SessionPointerBank[3] = 222;
        var writes = new List<(int Slot, int Value)>();
        state.OnSessionPointerWrite = (slot, value) => writes.Add((slot, value));

        for (int step = 0; step < 2; step++)
        {
            bool effect = effectFirst == (step == 0);
            Assert.Equal(effect ? 5 : -2, RpnsScriptVm.Execute(effect ? StoreEffect : StoreAux, state));
            Assert.Equal(step + 1, writes.Count);
            Assert.Equal(effect ? (3, 5) : (1, -2), writes[step]);

            int expectedAux = !effect || step == 1 ? -2 : 111;
            int expectedEffect = effect || step == 1 ? 5 : 222;
            Assert.Equal(expectedAux, state.SessionPointerBank[1]);
            Assert.Equal(expectedEffect, state.SessionPointerBank[3]);
            Assert.Equal(auxAddress, state.GameSession[RpnsVmState.PointerBankBase + 1]);
            Assert.Equal(effectAddress, state.GameSession[RpnsVmState.PointerBankBase + 3]);

            Assert.Equal(expectedAux, RpnsScriptVm.Execute(ReadAux, state));
            Assert.Equal(expectedEffect, RpnsScriptVm.Execute(ReadEffect, state));
            Assert.Equal(step + 1, writes.Count); // Reads never notify.
            Assert.Equal(auxAddress, state.GameSession[RpnsVmState.PointerBankBase + 1]);
            Assert.Equal(effectAddress, state.GameSession[RpnsVmState.PointerBankBase + 3]);
        }
    }
}
