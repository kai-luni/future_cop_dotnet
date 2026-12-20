## Problem

The default VM allocates 64 script variables. Retail allocates and clears 100. A valid store to slot 64 or 99 indexes past the managed array. This is a latent interpreter divergence, not a claim that a shipped mission crashes.

## Evidence

- PS1 `src/game/platform/gInitRuntime.c:87` allocates 0x190 bytes. `src/game/boot-frontend/gInitScriptVmState.c:56-58` clears indices 99 through 0. `tests/host/leaf_hw_free_b_harness.c:1065,1103-1107` (`@leaf 80069B58`, `gInitScriptVmState`) checks slots 0, 49 and 99 and both canaries.
- `src/game/gameplay-ai/gInterpretEntityScript.c:228-230,240-242` (`gInterpretEntityScript`, `func_80069D68`) loads and stores by word index without a six-bit mask.
- Port `src/FutureCop.View/LevelScene.cs:960` constructs the default state. `src/FutureCop.Game/RpnsScriptVm.cs:246,251,410,419` uses `varsSize = 64` and direct indexing. `git grep -nE 'ScriptVars\[(64|99)\]|varsSize' -- tests` exits 1. The port's `tests/host/rpns-purchase/harness.c:93,248,258,270` also assumes 64; it is unsafe for the upper range as written.

## Task

Give the production default state the retail variable capacity without changing explicit test sizes or the other banks. Add an asset-free boundary test and compare with unchanged `func_80069D68` under QEMU using a dedicated guarded 100-word buffer, not the 64-word purchase fixture.

## Acceptance

- A fresh default state exposes 100 zeroed variables. Through `Execute`, store distinct values at 63, 64 and 99 in one state, then read each independently. For example `87 E3 20 E3 13 00` must return 7 at slot 99.
- Compare returns and final words against C. Check unaffected neighbours and C canaries; never access slot 100. The original default must fail the upper-slot regression without any enlarged constructor argument.
