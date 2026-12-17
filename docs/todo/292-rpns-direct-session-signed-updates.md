## Problem

A debit with a positive cost does not check whether negative deltas are preserved. Direct session updates must also leave the slot index, not its new balance, on the stack.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:267-269,279-281,408-415` (`func_80069D68`) modifies `gGameSession[a]` by `b` and pushes `a`. `src/game/boot-frontend/gTickScriptTimers.c:55-56` executes scripts against shared state.
- `src/FutureCop.Game/PurchasePadSystem.cs:1749-1751` invokes `RpnsScriptVm.Execute`; `src/FutureCop.Game/RpnsScriptVm.cs:433,438` updates the direct bank. `tests/golden/rpns-purchase.vectors:34` subtracts positive 50; `tests/FutureCop.Assets.Tests/RpnsCompoundUpdateTests.cs:33-36` targets script variables instead. `git grep -inE '0100993000|0100993400' -- tests` exits 1.
- PS1 `tests/host/leaf_thirty_harness.c:207-208,229` stubs the VM for timer `@leaf 80049564`. Both synthetic rows passed under QEMU using the port's `tests/host/rpns-purchase/harness.c:261`, which calls the real VM.

## Task

Add `tests/golden/rpns-extra-292.vectors` and asset-free `Execute` tests. Start each row with session slots 25 through 30 zeroed and default arguments. Do not use the pointer or script-variable banks.

## Acceptance

- Both .NET and `tests/host/rpns-purchase/run.sh` return 25 for both rows. `0100993000` leaves slot 25 at -1; `0100993400` leaves it at 1. Slots 26 through 30 stay zero.
- Replacing the pushed index with the updated balance must fail even if the writes remain correct. Restore and rerun.
