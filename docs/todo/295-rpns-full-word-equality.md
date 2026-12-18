## Problem

Comparing only the low halfwords makes distinct script values equal. The signed ordering tests exercise other opcodes, and matching a small message reply does not distinguish these widths.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:184-189,328-333` (`func_80069D68`) compares two full operands for equality or inequality. `src/game/boot-frontend/gTickScriptTimers.c:55-56` calls the VM. Timer `@leaf 80049564` in `tests/host/leaf_thirty_harness.c:207-208,229` substitutes the VM; the port's `tests/host/rpns-purchase/harness.c:261` ran the original under QEMU for these cases.
- `src/FutureCop.Game/PurchasePadSystem.cs:1749-1751` calls `RpnsScriptVm.Execute`; `src/FutureCop.Game/RpnsScriptVm.cs:446-447` returns 0 or 1. `tests/FutureCop.Assets.Tests/RpnsOp47MessageQueryTests.cs:76` compares against -91; `tests/golden/rpns-extra-285.vectors` tests ordered comparisons. `git grep -iwE '0400010001812[12]00|010004ffffffff2[12]00' -- tests` exits 1.

## Task

Add `tests/golden/rpns-extra-295.vectors` and matching asset-free production `Execute` tests with fresh state and default arguments.

## Acceptance

- In .NET and `tests/host/rpns-purchase/run.sh`, `0400010001812100` and `0400010001812200` compare 65537 with 1 and return 0 and 1 respectively.
- `010004ffffffff2100` and `010004ffffffff2200` compare two encodings of -1 and return 1 and 0 respectively. Narrowing both operands to 16 bits fails the first pair; restore and rerun.
