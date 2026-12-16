## Problem

A zero divisor exercises the managed guard, not signed quotient rounding or the sign of a nonzero remainder. Swapping the two stack operands can also go unnoticed with symmetric values.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:151-152,184-189,198-201,355-360`: signed `b / a` and `b % a`, with the divisor popped first. `src/game/boot-frontend/gTickScriptTimers.c:55-56` calls the VM for trigger and action.
- Port `src/FutureCop.Game/PurchasePadSystem.cs:1749-1751` calls `RpnsScriptVm.Execute` (`src/FutureCop.Game/RpnsScriptVm.cs:332-335,458-459`). `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:888-890` expects zero for both managed zero-divisor cases. `git grep -inE '0106832[ab]00' -- tests` exits 1.
- `gInterpretEntityScript` (`func_80069D68`) has no dedicated `@leaf`; PS1 `tests/host/leaf_thirty_harness.c:207-208` is a stub. The port's `tests/host/rpns-purchase/harness.c:261-279` checked the following synthetic returns under QEMU against the original C linked by `run.sh:26-44`.

## Task

Add isolated nonzero-divisor cases through `Execute` with default arguments, retaining the original symbol in the test. Replay them with the C harness alongside the existing purchase rows. Do not change zero-divisor handling or include the signed overflow trap.

## Acceptance

- `0106832a00` and `0106832b00` (-7 and 3) yield -2 and -1 respectively. `8701022a00` and `8701022b00` (7 and -3) yield -2 and 1. Check exact integers, not truthiness.
- Both engines agree on all four. An operand swap or forcing a nonnegative remainder fails the relevant test; restore and rerun.
