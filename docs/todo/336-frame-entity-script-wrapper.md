Status: OPEN — pkg 1227 delivered the frame entity script runner (task/1227-336, merge 0c92339) and wired its production producer in both cull passes (task/1227-f3 fe6faf3, merge ad454d2), with the residuals recorded below; the Acceptance items not named above stay open.

## Status (pkg 1227)

Delivered on `task/1227-336` (merge `0c92339`): frame entity script runner. The production producer
landed afterwards on pkg/1227: `task/1227-f3` (`fe6faf3`, merge `ad454d2`) wires the runner into
both cull passes — `gInitEntityBase.c:105-115`, solo `gCullActiveEntitiesSolo.c:104-108,118-148,201-203`,
split `gCullActiveEntitiesSplit.c:95-97,105-146,190`, clock `gStepGameplayFrameTime.c:67-71` — with
the third script field loaded in the record-backed `LiveEntity` loaders; tests in
`FrameScriptProducerTests.cs`. Census: 7059 records, 190 carry the flag plus a non-empty third
script, 164 of those are type 0x24 excluded by the cull, 26 remain.

Residuals: the exact 300-tick production-frame regression is blocked by the unimplemented enemy
jitter-projectile path (the cooldown test covers suppression on a second zero-delta frame); cull
capacity/retry behaviour and non-`EntityWorld` registry representations are unmodelled; the
PRNG-stream effect was not audited. Any Task or Acceptance item not named above stays open.

## Problem

The port executes RPNS scripts for several explicit events, but the per-frame `gRunEntityScript` wrapper and its cull-path call are not reproduced. That wrapper has distinct null/empty-script and health-argument behavior.

## Evidence

- Audit base: `8e01ee034052e67ad08fae648d2911ea24845d9c`. The only `gRunEntityScript` match is the private helper `src/FutureCop.View/LevelScene.cs:1839`; `func_8004DEE0` occurs only in a C host stub, not managed production code.
- Retail: `src/game/gameplay-ai/gRunEntityScript.c:37-42` (`func_8004DEE0`) requires a non-null script whose first byte is nonzero, then calls `gInterpretEntityScript(script, health < 0, -1, entity)`. `gCullActiveEntitiesSplit.c:33` declares the wrapper on the split-cull path.
- C test: `tests/host/leaf_entity_r8_harness.c:871`, `test_8004DEE0`. Existing `RpnsScriptVm` and `LevelScene.RunEntityScript` cover the VM and explicit damage/retire/capture calls, not this wrapper or its caller.

## Task

Add a reusable frame-script wrapper with the exact guard and arguments, and connect it only to verified cull/update producers. Reuse `RpnsScriptVm.Execute` and the existing session synchronization. Transfer null, empty-first-byte, live-health, dead-health and entity-context cases; do not rewrite VM opcode behavior in this entry.

## Acceptance

- Transfer the cited round-8 QEMU cases to the managed production path, preserving the original inputs, state transitions, ordering, signed arithmetic and boundary/negative cases. Expectations derived from the C must identify that evidence; do not bless the current port output as a golden.
- Prove each new regression by disabling or mutating the implementing arm, rebuilding to RED, then restoring byte-identically and rebuilding GREEN. Run the applicable full Retail Assets/Gpu suites at the delivery SHA and report Passed/Failed/Skipped; asset-free CI is separate.
- Keep external hardware callees as explicit adapters. Do not claim native PS1 hardware parity from recording stand-ins, and do not replace the production path with a test-only model.
