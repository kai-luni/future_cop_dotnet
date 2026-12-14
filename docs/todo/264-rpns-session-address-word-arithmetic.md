## Problem

The VM ignores arithmetic on the address words behind the session pointer bank. Changing a pointed-to value instead would also be incorrect. This is a latent interpreter difference; no shipped mission symptom is claimed.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c` (`func_80069D68`), 222-224,234-236 dereference the address for 17/30; 246-248,258-260,270-272,282-284 modify `gGameSession[a + 0x39]` itself. Lines 178-194 pop operands; 408-415 implement push and return.
- `RpnsScriptVm.cs:133-137,371,377-380,384-394` represents dereferenced targets and signals writes on 30. The host harness sets up real pointer words at lines 165-168 and observes target 3 at line 192.
- Port `src/FutureCop.View/LevelScene.cs:706,1292-1300` runs entity scripts through `src/FutureCop.Game/RpnsScriptVm.cs:266,287-305`. Operands are popped before dispatch; lines 428-436 explicitly leave this operation unimplemented and fall through without pushing.
- `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:32,84` executes shared vectors. `git grep -niE '831600|831a00|82833100|82833500' -- tests/golden/rpns-purchase.vectors` returns no matches for these encodings. This does not exclude other bytecode. The C probes below used the port's `tests/host/rpns-purchase/harness.c:158-184` with the original interpreter under QEMU, not a standalone VM leaf.

## Task

Model the 32-bit session address word separately from its target. Apply +1, -1, +b and -b for 22, 26, 49 and 53; keep direct session reads and indirect access coherent without exposing native pointers.

## Acceptance

- C returns index 3 and leaves target 3 unchanged for `831600`, `831a00`, `82833100`, `82833500` respectively. Compare address deltas with C via session loads before/after, not absolute host addresses.
- Verify no op-30 callback on arithmetic. Reverse each update before dereferencing and verify the original target is still accessible.
- Exercise the production interpreter, not a helper in isolation. Restoring the default fall-through must fail the regression.

## Status

Code acceptance met on `task/1216-264`. `RpnsVmState.PointerBankBase` (0x39) names the session word
that holds a slot's address; ops 16/29 read and write it directly, ops 22/26/49/53 apply +1/-1/+b/-b
to it and push the slot index, and the pointed-to word stays in `SessionPointerBank`.

Bullet 1 and 2: the new C probe `check_pointer_arithmetic` in `tests/host/rpns-purchase/harness.c`
runs the four scripts through unchanged `func_80069D68` under qemu-mipsel and compares the session
load of `0x3C` before/after: `831600` -> index 3, +1; `831a00` -> index 3, -1; `82833100` -> index 3,
+2; `82833500` -> index 3, -2. Target 3 stays 1234 through all four, op 30 writes it to 5 and leaves the
address word, and `0x7FFFFFFF` + 1 wraps to `0x80000000`. The managed mirror
`RpnsSessionAddressWordTests` checks the same scripts, no `OnSessionPointerWrite` callback on
arithmetic, the dereference after each reversed update, and one `PurchasePadSystem` `Cfun` timer that
runs the trigger and action through the level `VmState`.

Bullet 3: `RpnsSessionAddressWordTests` 13/13, `FutureCop.Assets.Tests` 5006/0/0 and
`FutureCop.Gpu.Tests` 144/0/0 with `FC_REQUIRE_RETAIL=1`; with the four opcodes moved back to the
default fall-through all 13 fail.
