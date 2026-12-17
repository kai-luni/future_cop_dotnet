## Problem

Binary stack arithmetic can regress independently of compound assignments. Checked multiplication can reject a valid low-word product, while reversing the two popped operands negates a difference.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:184-189,349-354` (`func_80069D68`) pops `a` before `b`, computes `b - a` or `a * b` and pushes the result. `src/game/boot-frontend/gTickScriptTimers.c:55-56` runs the interpreter.
- `src/FutureCop.Game/PurchasePadSystem.cs:1749-1751` calls `RpnsScriptVm.Execute`; `src/FutureCop.Game/RpnsScriptVm.cs:332-335,453-454` implements the operand order and arithmetic. `tests/golden/rpns-extra-282.vectors` covers division and remainder instead. `git grep -inE '0440000001832900|8101032800' -- tests` exits 1.
- PS1 `tests/host/leaf_thirty_harness.c:207-208,229` substitutes the interpreter for timer `@leaf 80049564`. The results below come from running the original MIPS VM under QEMU via the port's `tests/host/rpns-purchase/harness.c:261`, not from native host overflow assumptions.

## Task

Add `tests/golden/rpns-extra-293.vectors` and matching asset-free production `Execute` tests with fresh state and default arguments. Compare exact signed return words.

## Acceptance

- In .NET and `tests/host/rpns-purchase/run.sh`, `0440000001832900` multiplies `0x40000001` by 3 and returns -1073741821 without throwing.
- `8101032800` computes 1 minus -4 and returns 5. Reversing subtraction fails this row; checked multiplication fails the product row. Restore and rerun.
