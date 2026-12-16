## Problem

RPNS op 46 tests the lower operand, not the proposed return value. A mistaken fall-through can execute the rest of a trigger even when the VM should have returned immediately.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:184-189,367-371` returns `a` if `b == 0`; otherwise both are consumed. `src/game/boot-frontend/gTickScriptTimers.c:55-56` gates the action on the result.
- `src/FutureCop.Game/RpnsScriptVm.cs:332-335,362-364` implements this in `Execute`; `src/FutureCop.Game/PurchasePadSystem.cs:1746-1754` consumes it. `git grep -inE '80872e8900' -- tests` exits 1. The timer fixture in `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:805-810` instead uses a constant true trigger.
- This is `gInterpretEntityScript` / `func_80069D68`, not a separate `@leaf`. PS1 `tests/host/leaf_thirty_harness.c:207-208` replaces the VM. The port's `tests/host/rpns-purchase/run.sh:26-44` links the original; both synthetic return probes below passed under QEMU.

## Task

Test `Execute` with default arguments and replay the pair in the C harness alongside its purchase cases. Also load a synthetic Cfun timer following the existing mission fixture: use zero instead of seven as the proposed return, keep the trailing nine and give the action an observable variable increment.

## Acceptance

- `80872e8900` returns 7 and `81872e8900` returns 9 in both engines.
- With the zero-return variant, advance each loaded timer until remaining goes negative. The first trigger suppresses the action; the second fires once. Assert both fired count and variable delta.
- Testing `a` instead of `b` must fail the pair. Restore and rerun.
