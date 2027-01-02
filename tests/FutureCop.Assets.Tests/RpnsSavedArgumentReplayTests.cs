using FutureCop.Game;
using Xunit;

namespace FutureCop.Assets.Tests;

public sealed class RpnsSavedArgumentReplayTests
{
    // 05 83 20 05 00: op 5 pushes the saved caller word, 83 pushes variable index 3, op 32 stores
    // the word at gScriptVmVars[3], and a second op 5 reads the saved word again as the result.
    private static readonly byte[] Replay = Convert.FromHexString("0583200500");

    // Synthetic wide word that only detects a narrowed saved argument; gRetireEntity.c:54 never
    // supplies it, retirement passes ((flags >> 26) ^ 1) & 1.
    private const int SyntheticWideWord = -65537;

    private static RpnsVmState StateWithDistinctVars()
    {
        var state = new RpnsVmState();
        state.ScriptVars[2] = 111;
        state.ScriptVars[3] = 222;
        state.ScriptVars[4] = 333;
        return state;
    }

    // gRetireEntity.c:54 passes the flag-derived bit; EntityLifecycle.cs:389 forwards it through
    // LevelScene.cs:879,1592 to RpnsScriptVm.Execute as arg1. Opcode 5 must read the same saved
    // word on both pushes (80069D68.c:160,216-218), so the op-32 store (80069D68.c:240-242) and
    // the final result both equal the caller bit. The same script runs in the C probe
    // check_saved_argument_replay() (tests/host/rpns-purchase/harness.c).
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void RetirementBitLandsInVariable3AndResult(int callerBit)
    {
        var state = StateWithDistinctVars();

        Assert.Equal(callerBit, RpnsScriptVm.Execute(Replay, state, arg1: callerBit, arg2: -1));
        Assert.Equal(callerBit, state.ScriptVars[3]);
        Assert.Equal(111, state.ScriptVars[2]);
        Assert.Equal(333, state.ScriptVars[4]);
    }

    [Fact]
    public void SyntheticWideWordSurvivesBothReads()
    {
        var state = StateWithDistinctVars();

        Assert.Equal(SyntheticWideWord,
            RpnsScriptVm.Execute(Replay, state, arg1: SyntheticWideWord, arg2: -1));
        Assert.Equal(SyntheticWideWord, state.ScriptVars[3]);
        Assert.Equal(111, state.ScriptVars[2]);
        Assert.Equal(333, state.ScriptVars[4]);
    }

    // The saved word is per call, not latched in the VM state: replaying the same script on the
    // same state with a different caller word stores and returns the new word each time.
    [Fact]
    public void SameStateDifferentCallerWordTracksNewArgument()
    {
        var state = StateWithDistinctVars();

        Assert.Equal(1, RpnsScriptVm.Execute(Replay, state, arg1: 1, arg2: -1));
        Assert.Equal(1, state.ScriptVars[3]);

        Assert.Equal(SyntheticWideWord,
            RpnsScriptVm.Execute(Replay, state, arg1: SyntheticWideWord, arg2: -1));
        Assert.Equal(SyntheticWideWord, state.ScriptVars[3]);

        Assert.Equal(7, RpnsScriptVm.Execute(Replay, state, arg1: 7, arg2: -1));
        Assert.Equal(7, state.ScriptVars[3]);
        Assert.Equal(111, state.ScriptVars[2]);
        Assert.Equal(333, state.ScriptVars[4]);
    }
}
