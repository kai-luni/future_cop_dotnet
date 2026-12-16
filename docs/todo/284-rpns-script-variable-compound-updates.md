## Problem

A script variable compound assignment leaves its index on the stack. Checking only the updated value misses a regression that pushes that value instead, redirecting the next variable read.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:228-230,276-278,288-290,408-415`: ops 51/55 update `gScriptVmVars[a]` by `b`, then push `a`; op 19 reads through it. `src/game/boot-frontend/gTickScriptTimers.c:55-56` executes scripts on shared state.
- Port `src/FutureCop.Game/RpnsScriptVm.cs:410,437,441,495` (`Execute`), called at `src/FutureCop.Game/PurchasePadSystem.cs:1749-1751`. `git grep -inE '8783331300' -- tests` exits 1. `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:805-810` uses increment, not a compound update followed by a read. This is neither the countdown nor the session address bank.
- `gInterpretEntityScript` / `func_80069D68` is not a dedicated `@leaf`; PS1 `tests/host/leaf_thirty_harness.c:207-208` stubs it. Port `tests/host/rpns-purchase/harness.c:258-270` captures both outputs from the original C. The following synthetic rows passed under QEMU.

## Task

Add a separate theory running the real `Execute` with default arguments. Start each row with `ScriptVars[3] = 5`. Recheck with the C harness using varIdx 3 and varVal 5 alongside existing rows.

## Acceptance

- `87833300` and `87833700` both return 3, leaving slot 3 at 12 and -2 respectively.
- `8783331300` returns 12 and `8783371300` returns -2, with the same respective writes. Check neighboring slots remain intact in the port.
- Pushing the updated value instead of the index fails the regression. Restore and rerun.
