## Problem

Narrowing the third spawner command operand to 16 bits aliases distinct payloads. A purchase burst with argument zero cannot expose this. This is a VM dispatch test, not a claim that the disc uses these synthetic payloads.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:184-195,395-397,414-415` (`func_80069D68`) pops three words, calls `gApplySpawnerCommandById(c, b, a)` and leaves the lower stack intact. `src/game/boot-frontend/gTickScriptTimers.c:55-56` calls the VM. Timer `@leaf 80049564` in `tests/host/leaf_thirty_harness.c:207-208,229` stubs the VM. The port's `tests/host/rpns-purchase/harness.c:87,261,272-275` ran the original VM under QEMU and recorded the call at `func_8006158C`, not its gameplay effects.
- `src/FutureCop.Game/PurchasePadSystem.cs:429,432,1749-1751` wires the callback and executes scripts. `src/FutureCop.Game/RpnsScriptVm.cs:473,502` dispatches opcode 60 and returns the remaining top word. `tests/golden/rpns-purchase.vectors` includes `a2c7803c` with argument zero. `git grep -iwE '87a2c704(ffff|0001)00013c00' -- tests` exits 1.

## Task

Add `tests/golden/rpns-extra-298.vectors` and asset-free tests calling production `RpnsScriptVm.Execute` with default arguments and a fresh `OnSpawnerCommandById` recorder per row. Do not invoke the recorder directly.

## Acceptance

- In .NET and `tests/host/rpns-purchase/run.sh`, `87a2c704ffff00013c00` dispatches exactly `(34, 71, -65535)` once; `87a2c704000100013c00` dispatches exactly `(34, 71, 65537)` once. Both return the untouched sentinel 7.
- Narrowing the payload to 16 bits fails both rows. Restore and rerun.
