## Problem

Checking the disable latch before the first byte would turn an empty, successful script into a failed condition. Checking it after dispatch could allow a write during shutdown. This is a VM boundary regression risk, not a reported gameplay defect.

## Evidence

- PS1 `src/game/gameplay-ai/gInterpretEntityScript.c:163-168` (`gInterpretEntityScript`, `func_80069D68`) returns 1 for a leading zero before checking `gScriptVmDisabled`. Otherwise a set latch returns 0. Lines 240-242 store a script variable. `src/game/boot-frontend/gResetMissionSubsystems.c:79` calls `gDisableScriptVm`; `tests/host/leaf_hundred_a_harness.c:860-866` (`@leaf 80069D58`) checks the latch, not interpreter entry.
- Port `src/FutureCop.Game/RpnsScriptVm.cs:305-308,419` implements both guards and the store. `src/FutureCop.Game/PurchasePadSystem.cs:1749` consumes the trigger result. Test `Execute` directly: `src/FutureCop.View/LevelScene.cs:1588` filters leading zeros before that call.
- `git grep -nE '\bDisabled\s*=\s*true' -- tests` exits 1. `tests/FutureCop.Assets.Tests/RpnsNotOperatorTests.cs:42` checks the default false state; `tests/host/rpns-purchase/harness.c:238` clears the latch for corpus rows.

## Task

Add an asset-free entry-order test and compare with unchanged `func_80069D68` under the `tests/host/rpns-purchase/run.sh` QEMU setup. Use a separate controlled probe for the latch; do not infer a live shutdown script or alter teardown wiring.

## Acceptance

- With the latch set, `00` returns 1; `87 83 20 00` returns 0 and leaves variable 3 at its preloaded non-seven value. Neither invocation clears the latch.
- Clear the latch and replay the store with default arguments: variable 3 becomes 7 and the initial stack word 1 is returned. Compare both engines and restore probe state.
- Moving the disable check above the leading-zero check fails the first assertion; removing it fails the write guard. Restore and rerun.
