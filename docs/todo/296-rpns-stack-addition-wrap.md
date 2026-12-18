## Problem

A checked or saturating stack addition changes script results at either signed boundary. Ordinary sums and tests of compound writes do not isolate this operation.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:346-348` (`func_80069D68`) adds the popped words. `src/game/boot-frontend/gTickScriptTimers.c:55-56` calls the VM. `tests/host/leaf_thirty_harness.c:207-208,229` stubs it for timer `@leaf 80049564`. The wrap results below were measured with the original MIPS build via the port's `tests/host/rpns-purchase/harness.c:261` under QEMU, not inferred from native C overflow.
- `src/FutureCop.Game/PurchasePadSystem.cs:1749-1751` calls `RpnsScriptVm.Execute`; `src/FutureCop.Game/RpnsScriptVm.cs:452` adds the words. `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:794` expects -119 for an in-range sum; #293 targets subtraction and multiplication. `git grep -iwE '047fffffff812700|048000000001002700' -- tests` exits 1.

## Task

Add `tests/golden/rpns-extra-296.vectors` and matching asset-free production `Execute` cases on fresh state with default arguments. Assert the exact returned word.

## Acceptance

- `tests/host/rpns-purchase/run.sh` and .NET agree: `047fffffff812700` returns -2147483648 for MAX + 1; `048000000001002700` returns 2147483647 for MIN + (-1).
- A checked addition in opcode 39 fails the regression. Restore and rerun.
