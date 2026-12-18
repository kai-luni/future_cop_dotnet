## Problem

Sign-extending the operand before complementing it would turn negative constants into nonnegative values. Small operands in division fixtures cannot expose that change.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:198-201` (`func_80069D68`) complements the byte as a word. `src/game/boot-frontend/gTickScriptTimers.c:55-56` calls the VM. `tests/host/leaf_thirty_harness.c:207-208,229` stubs the VM for timer `@leaf 80049564`; the results below were verified separately with the original VM under QEMU via the port's `tests/host/rpns-purchase/harness.c:261`.
- `src/FutureCop.Game/PurchasePadSystem.cs:1749-1751` runs `RpnsScriptVm.Execute`; `src/FutureCop.Game/RpnsScriptVm.cs:347` complements the unsigned byte. `tests/golden/rpns-extra-282.vectors` uses operands 06 and 02; #289 concerns opcodes 2 and 3. `git grep -iwE '018000|01ff00' -- tests` exits 1.

## Task

Add `tests/golden/rpns-extra-294.vectors` and asset-free tests calling production `Execute` on fresh state with default arguments. Compare the signed return word, not just its truth value.

## Acceptance

- Both `tests/host/rpns-purchase/run.sh` and .NET confirm `018000` returns -129 and `01ff00` returns -256.
- Casting the operand to a signed byte before complementing breaks both cases. Restore and rerun.
