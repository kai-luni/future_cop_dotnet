## Problem

A lookup that clamps at slot 31 or draws fresh randomness after the first table period can pass small-index checks while changing later scripted decisions.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:297-307` (`gInterpretEntityScript`, `func_80069D68`) reduces nonnegative op-11 indices modulo 32; only the negative branch calls `func_80019668`. `src/game/boot-frontend/gInitScriptVmState.c:53` fills the table. `tests/host/leaf_hw_free_b_harness.c:1065` (`@leaf 80069B58`, `gInitScriptVmState`) covers initialization rather than wrapped reads.
- Port `src/FutureCop.Game/PurchasePadSystem.cs:1749` runs trigger bytecode through `src/FutureCop.Game/RpnsScriptVm.cs:253,371-384` (32 slots, length-based remainder, separate random callback).
- `git grep -nE 'OpcodeTable\[31\]' -- tests` exits 1. `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:795,874-875,882` exercises indices 3 and 5 and a negative draw. `tests/host/rpns-purchase/harness.c:104,110,116-117` checks slot 3 and zero draws, not the last-to-first transition.

## Task

Use distinct prefilled values for all 32 slots and a counting random source. Compare production `Execute` with unchanged `func_80069D68` in a controlled table probe using the `tests/host/rpns-purchase/run.sh` QEMU setup. Count calls after initialization only.

## Acceptance

- Run `9F 0B 00`, `A0 0B 00`, `BF 0B 00`, `C0 0B 00` in order. Both engines return the seeded values at 31, 0, 31, 0 respectively, with zero random calls and an unchanged table.
- Use a separate negative-operand control to prove the counter is connected. Keep fixtures asset-free and independent of the random seed.
- Clamping instead of taking the remainder fails the first wrap. Restore and rerun.
