## Problem

On a rail bend, flag `0x1000` suppresses the yaw write, not the position correction. Moving the vector update under the yaw guard would straighten the path while leaving the locked heading apparently correct. This is a regression test request, not a reported movement defect.

## Evidence

- PS1 `b0b3084d`: `tests/host/leaf_systems_harness.c:1445-1446,1498-1511,1525-1532` (`ls_test_path_curve`, `@leaf 8004FFD0`, `gApplyPathCurveOffsets` / `func_8004FFD0`). With size `0x100`, scale `0x10`, rate 8, X coefficient 3 and input zero, the locked case retains `0x7777` and still adds 48 to X. `src/game/boot-frontend/gApplyPathCurveOffsets.c:71-101` guards only the angle within the nonzero-rate arm.
- Under `src/game/gameplay-ai/`, `gInitRailSegment.c:234-237` takes the low flags from the tuning record. `gHandleType5Entity.c:295` calls `gUpdateFallMotion.c:92`, then `gUpdatePathMoverMotion.c:53-59` selects horizontal motion with `0x50` clear. `gStepPathMover.c:368-384` uses `gUpdatePathMoverSegment.c:258-262,283-312,455` to prepare a turn and calls the helper with negative remaining distance in mode 1.
- Port `f5a7e9bf`: `src/FutureCop.Game/CsacUnitSpawner.cs:866-878` steps the mover and publishes its coordinates. `src/FutureCop.Game/RailPathMover.cs:170-191,603-619,888-938,954-968` decodes the flags, builds the coefficients and applies translation independently of the `OldYaw` write.
- `git grep -nE 'ApplyPathCurveOffsets|8004FFD0|\.YawDelta\b|\.CurveV[xyz]\b' -- 'tests/*.cs'` returns no matches. There is indirect coverage: `tests/host/unit-movers/harness.c:390-445,469-474` and `tests/FutureCop.Assets.Tests/SkyCaptainAircraftMovementTests.cs:435-466,488-489` use low flags `0` and `8`. Their `0x1000` is the turn factor at +6, not the flag at +0. `CactClassFiveMessageActivationTests.cs:50` compares a message result with the mover's own yaw.

## Task

Extend the existing portable type-5 mover vectors with a paired locked and unlocked corner. Change only the tuning input for the lock; keep the original retail fixture intact and label the variant synthetic. No steering rewrite or new production hook.

## Acceptance

- Run `leaf_systems_test.sh`. Use the three-node `run_rail_csac75` setup, seed `0x457`, mode byte `0x04`, low flags `0x1000` versus zero and message-6 steps of 8. Generate expectations with the original C mover, not the isolated helper's sentinel values.
- Capture an interior mode-1 frame before node crossing with `0 < remaining < CurveStep << 8`, `0x800` clear, nonzero yaw delta and a nonzero vector correction. Prove these conditions from the trace. Compare pre/post yaw and exact XYZ at that tick through spawner registration and `BroadcastMessage6`; the locked yaw stays put while the unit moves off the linear interpolation. Confirm the unlocked case actually turns. Never assign the computed curve state in the test.
- Suppress just the vector addition under `0x1000`: the locked position assertion must fail. Remove just the yaw guard: the locked angle assertion must fail. Restore byte-for-byte and rebuild green after each mutation.
