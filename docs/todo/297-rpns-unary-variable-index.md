## Problem

A script can update the right variable yet leave the wrong word on the stack. Returning the old or new value instead of the slot index changes what the next instruction consumes.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:252-254,264-266,408-411` (`func_80069D68`) updates `gScriptVmVars[a]` and pushes `a`. `src/game/boot-frontend/gTickScriptTimers.c:55-56` calls the VM. Timer `@leaf 80049564` in `tests/host/leaf_thirty_harness.c:207-208,229` stubs the VM. The port's `tests/host/rpns-purchase/harness.c:258,261,263,270` verified both outputs under QEMU with the original VM.
- `src/FutureCop.Game/PurchasePadSystem.cs:1749-1751` calls `RpnsScriptVm.Execute`; `src/FutureCop.Game/RpnsScriptVm.cs:426,430,495` updates and pushes. `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:810` uses increments as actions; `tests/golden/rpns-extra-284.vectors` covers binary assignments, not these unary arms. `git grep -iwE '871800|871c00' -- tests` exits 1.

## Task

Add `tests/golden/rpns-extra-297.vectors` and matching asset-free production `Execute` tests. Use fresh state, default arguments and variable slot 7. Check the return and the stored value independently.

## Acceptance

- In .NET and `tests/host/rpns-purchase/run.sh`, `871800` with slot 7 initially -1 returns 7 and stores 0. `871c00` with slot 7 initially 0 returns 7 and stores -1.
- Pushing the updated value in either opcode breaks its row even when the write succeeds. Restore and rerun.
