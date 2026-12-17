## Problem

The VM ignores arithmetic on the address words behind the session pointer bank. Changing a pointed-to value instead would also be incorrect. This is a latent interpreter difference; no shipped mission symptom is claimed.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c` (`func_80069D68`), 222-224,234-236 dereference the address for 17/30; 246-248,258-260,270-272,282-284 modify `gGameSession[a + 0x39]` itself. Lines 178-194 pop operands; 408-415 implement push and return.
- `src/FutureCop.Game/RpnsScriptVm.cs:130-147,243-244,406-417` represents address words and dereferenced targets separately and signals writes on 30. The host harness sets up real pointer words at `tests/host/rpns-purchase/harness.c:243-247` and observes target 3 at line 271.
- Port `src/FutureCop.View/LevelScene.cs:1584-1593` runs entity scripts through `RpnsScriptVm.Execute`. Operands are popped before dispatch (`RpnsScriptVm.cs:329-344`); ops 22/26/49/53 update the address word and push the index (`RpnsScriptVm.cs:421-440`).
- `tests/FutureCop.Assets.Tests/PurchasePathTests.cs:32,84` executes shared vectors. `git grep -niE '831600|831a00|82833100|82833500' -- tests/golden/rpns-purchase.vectors` returns no matches for these encodings. This does not exclude other bytecode. The C probe below uses `tests/host/rpns-purchase/harness.c:127-172` with the original interpreter under QEMU, not a standalone VM leaf.

## Task

Model the 32-bit session address word separately from its target. Apply +1, -1, +b and -b for 22, 26, 49 and 53; keep direct session reads and indirect access coherent without exposing native pointers.

## Acceptance

- C returns index 3 and leaves target 3 unchanged for `831600`, `831a00`, `82833100`, `82833500` respectively. Compare address deltas with C via session loads before/after, not absolute host addresses.
- Verify no op-30 callback on arithmetic. Reverse each update before dereferencing and verify the original target is still accessible.
- Exercise the production interpreter, not a helper in isolation. Restoring the default fall-through must fail the regression.

## Status

The code delivery from `task/1216-264` was re-verified at base `74b83c2`.
`RpnsVmState.PointerBankBase` (0x39) names the session address-word bank. Ops 16/29 load/store
those words; ops 22/26/49/53 apply +1/-1/+b/-b and push the slot index without changing the
separate `SessionPointerBank` target. This is a latent interpreter difference; no shipped mission
symptom is claimed.

At `74b83c2`, `bash tests/host/rpns-purchase/run.sh` exited 0 with unchanged C under qemu-mipsel:

`rpns bp-arithmetic: index 3, deltas 1/-1/+2/-2, target intact, op30 target 5, wrap 0x80000000/0x7fffffff`

`check_pointer_arithmetic` compares the session load of 0x3C before/after the four scripts, reverses
updates before dereference, and checks op 30 and 32-bit wrap. The managed
`RpnsSessionAddressWordTests` exercises the same scripts, callback and reversal checks, and a
synthetic `PurchasePadSystem` Cfun timer through its `VmState`.

At `74b83c2`, the test-project build exited 0 and the filtered `RpnsSessionAddressWordTests` run
exited 0: Failed 0, Passed 13, Skipped 0. With all four opcodes restored to default fall-through,
the rebuilt filter exited 1: Failed 13, Passed 0, Skipped 0. Independent fall-through mutations
also failed: op 22 Failed 6/Passed 7, op 26 Failed 5/Passed 8, op 49 Failed 4/Passed 9 and op 53
Failed 4/Passed 9 (all Skipped 0). The source was restored byte-identically, rebuilt, and the filter
again exited 0: Failed 0, Passed 13, Skipped 0.

The previously reported retail full-suite counts, `FutureCop.Assets.Tests` 5006/0/0 and
`FutureCop.Gpu.Tests` 144/0/0 (Passed/Failed/Skipped), were measured at the older delivery base,
not `74b83c2`; full suites were not rerun in this verification.

The only remaining item for this todo is Kai's personal playtest; no playtest result is claimed.
The board entry remains open pending that verdict.
