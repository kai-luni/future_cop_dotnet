## Problem

A bitwise result can pass a nonzero trigger check while putting the wrong integer on the script stack. Logical AND and OR must produce exactly zero or one even for negative inputs.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:361-366,408-415` (`func_80069D68`) pushes C logical results. `src/game/boot-frontend/gTickScriptTimers.c:55-56` tests only nonzero truth.
- `src/FutureCop.Game/PurchasePadSystem.cs:1749-1751` runs `RpnsScriptVm.Execute`; `src/FutureCop.Game/RpnsScriptVm.cs:460-461` normalizes both operations. `tests/golden/rpns-purchase.vectors:9` combines comparison results with `2c`, already boolean inputs. `git grep -inE '0100822c00|0100802d00|0100802c00|80802d00' -- tests` exits 1.
- PS1 `tests/host/leaf_thirty_harness.c:207-208,229` stubs the interpreter for timer `@leaf 80049564`. The port's `tests/host/rpns-purchase/harness.c:261` ran these synthetic rows against the actual VM under QEMU.

## Task

Add `tests/golden/rpns-extra-291.vectors` and matching asset-free `Execute` assertions with fresh state and default arguments. Observe the returned integer before any caller converts it to a boolean.

## Acceptance

- In .NET and `tests/host/rpns-purchase/run.sh`, `0100822c00` returns 1 and `0100802c00` returns 0.
- `0100802d00` returns 1 and `80802d00` returns 0. Returning raw bitwise AND or OR fails the corresponding positive case. Restore and rerun.
