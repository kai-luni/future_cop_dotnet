## Problem

A pointer-bank implementation hardwired to the sound slot could pass a single-slot write/read check. The auxiliary word must remain independent of the sound word across interleaved script accesses.

## Evidence

- PS1 `src/game/boot-frontend/gBindGameSessionPointers.c:45-48` binds auxiliary slot 1 and effect slot 3 to distinct targets. `tests/host/leaf_thirty_harness.c:363-378` (`@leaf 80069B1C`, `gBindGameSessionPointers`) checks all four bindings and unchanged target bytes.
- `src/game/gameplay-ai/gInterpretEntityScript.c:222-224,234-236` (`gInterpretEntityScript`, `func_80069D68`) dereferences the selected address for ops 17 and 30. Port `src/FutureCop.Game/RpnsScriptVm.cs:408,414-417` indexes the managed target bank. `src/FutureCop.Game/PurchasePadSystem.cs:1390-1392` clears and reads the sound slot around script execution.
- `git grep -nE 'SessionPointerBank\[1\]' -- tests` exits 1. `tests/FutureCop.Assets.Tests/RpnsSessionAddressWordTests.cs:83-94` checks address arithmetic and a write of 5 to slot 3, not interleaved targets. This concerns dereferenced values, not #264's address updates.

## Task

Compare an asset-free managed VM with unchanged `func_80069D68` under QEMU using separate aligned writable words at the two session bindings. Exercise only op 30 stores and op 17 reads with literals. Never dereference synthetic numeric addresses on C.

## Acceptance

- In one state, run `01 01 81 1E 81 11 00` then `85 83 1E 83 11 00`. Compare returns -2 and 5, then reread slot 1 (`81 11 00`) and require -2. Repeat in reverse order on fresh state.
- Check both targets after each store, unchanged address words, and exactly one managed `(slot,value)` notification per store, none per read. Do not compare host pointer numbers across engines.
- Aliasing either access to slot 3 must fail. Restore and rerun. No claim about a particular mission using slot 1 is required.
