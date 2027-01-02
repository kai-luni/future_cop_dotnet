Status: OPEN — pkg 1227 delivered (gWaitForInteractiveFrameTicks pacing boundary; task/1227-341b 3ccebf5, merge ea3ac06); the Acceptance items not named above stay open.

## Status (pkg 1227)

Delivered on `task/1227-341b` (commit `3ccebf5`, merge `ea3ac06`): `gWaitForInteractiveFrameTicks`
pacing boundary. Any Task or Acceptance item not named above stays open.

Note (review correction): merge `597f205` (task/1227-f1) added a desktop pacing wiring check,
`tests/FutureCop.Assets.Tests/InteractiveFramePacingTests.cs` (`DesktopHostWaitsForInteractiveFrameTicksInItsFrameLoop`);
the check is source-based (it reads `tools/FcMainMenu/Program.cs` and asserts the frame loop calls
the pacing wait), not a desktop playtest.

## Problem

The host advances frames with its own clock, but retail's interactive-loop pacing function is absent. Its repeated input poll, five-tick wait, full current-tick publication and capped delta are not pinned in the port.

## Evidence

- Audit base: `8e01ee034052e67ad08fae648d2911ea24845d9c`. `git grep -nE 'func_80027E68|gWaitForInteractiveFrameTicks' -- src tests` returns nothing. Existing `RetailClock`/frame-delta consumers do not implement this loop.
- Retail: `src/game/boot-frontend/gWaitForInteractiveFrameTicks.c:37-55` polls mapped pads until `current - base >= 5`, publishes `gFrameTime = current` on every poll, caps only the stored delta at `0x12C`, and advances the base to the full current tick. Caller: `gRunInteractiveScreenLoop` (`func_80027EE4`).
- C test: `tests/host/leaf_queue_r8_harness.c:985`, `test_80027E68`, including sub-five polling and the `0x12C/0x12D` boundary.

## Task

Add a small injectable-clock/input implementation of this pacing boundary and use it in the interactive host loop where that loop represents the retail screen loop. Preserve poll count, published frame time, base update and delta cap. Transfer the C cases without changing gameplay frame-delta consumers or audio's separate clamp.

## Acceptance

- Transfer the cited round-8 QEMU cases to the managed production path, preserving the original inputs, state transitions, ordering, signed arithmetic and boundary/negative cases. Expectations derived from the C must identify that evidence; do not bless the current port output as a golden.
- Prove each new regression by disabling or mutating the implementing arm, rebuilding to RED, then restoring byte-identically and rebuilding GREEN. Run the applicable full Retail Assets/Gpu suites at the delivery SHA and report Passed/Failed/Skipped; asset-free CI is separate.
- Keep external hardware callees as explicit adapters. Do not claim native PS1 hardware parity from recording stand-ins, and do not replace the production path with a test-only model.
