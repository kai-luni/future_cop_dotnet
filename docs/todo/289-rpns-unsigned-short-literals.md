## Problem

Reading a compact operand as signed would turn a large positive script constant into a smaller or negative value. The four-byte literal tests exercise a different decoder.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:202-209` (`func_80069D68`) adds 128 to an unsigned byte for op 2 and combines two bytes high first for op 3. `src/game/boot-frontend/gTickScriptTimers.c:55-56` runs trigger and action scripts.
- `src/FutureCop.Game/PurchasePadSystem.cs:1749-1751` calls `RpnsScriptVm.Execute`; `src/FutureCop.Game/RpnsScriptVm.cs:348-349` decodes these operands. `tests/golden/rpns-purchase.vectors:21` uses `02 11`, below the sign boundary. `git grep -inE '02ff00|03ff8000' -- tests` exits 1.
- PS1 `tests/host/leaf_thirty_harness.c:207-208,229` stubs the VM for timer `@leaf 80049564`, not a VM leaf. Both synthetic rows passed the real interpreter under QEMU via the port's `tests/host/rpns-purchase/harness.c:261`.

## Task

Add `tests/golden/rpns-extra-289.vectors` and asset-free tests through production `Execute` with fresh state and default arguments. Keep op 4 out of scope.

## Acceptance

- `02ff00` returns 383 and `03ff8000` returns 65408 in both `tests/host/rpns-purchase/run.sh` and .NET. Assert the entire return word.
- Sign-extending the byte or swapping the two bytes breaks the corresponding case. Restore and rerun.
