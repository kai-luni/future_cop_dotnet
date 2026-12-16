## Problem

The four ordered RPNS comparisons differ in both operand direction and equality handling. Positive purchase thresholds alone cannot distinguish signed from unsigned ordering across zero.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:151-152,184-189,334-345` implements ops 35 through 38 as `b > a`, `b >= a`, `b < a`, `b <= a`. `src/game/boot-frontend/gTickScriptTimers.c:55-56` consumes trigger truth.
- `src/FutureCop.Game/PurchasePadSystem.cs:1749-1751` calls `RpnsScriptVm.Execute` in `src/FutureCop.Game/RpnsScriptVm.cs:448-451`. `git grep -inE '0100812600' -- tests` exits 1. `tests/golden/rpns-purchase.vectors:9-12` does exercise comparisons via purchases, but with nonnegative score and cap inputs.
- `gInterpretEntityScript` (`func_80069D68`) has no dedicated `@leaf`; PS1 `tests/host/leaf_thirty_harness.c:207-208` substitutes it. The port's `tests/host/rpns-purchase/run.sh:26-44` links the real VM. Both synthetic predicate sets below passed the original C harness under QEMU.

## Task

Add an asset-free predicate matrix through production `Execute` with default arguments. For each hex prefix append one opcode byte from `23 24 25 26` and then `00`. Replay each complete script alongside the normal C harness rows.

## Acceptance

- Prefix `010081` (-1 versus 1) returns exactly `0, 0, 1, 1` in opcode order in both engines.
- Prefix `01000100` (-1 versus -1) returns `0, 1, 0, 1`. Do not reduce the checks to nonzero truth.
- Unsigned ordering fails the mixed-sign row; dropping equality fails the tied row. Restore and rerun.
