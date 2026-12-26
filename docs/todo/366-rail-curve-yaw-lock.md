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

## Implementation evidence

- `tests/host/unit-movers/harness.c` in the **port** checkout extends the existing QEMU MIPS harness, with the original mover C built and verified retail-identical by `tests/host/unit-movers/run.sh`. The four appended trace rows live in `tests/portable/rail-curve.vectors`; the original `tests/golden/unit-movers.vectors` is byte-for-byte unchanged. The new locked case is synthetic: only the low tuning flags change from 0 to `0x1000`, not the `0x1000` turn factor. No computed curve state is assigned.
- At tick 125 (8 units per message, RNG seed `0x457`) both variants have segment length 239, progress 53568 -> 54000, `CurveStep=36`, `YawDelta=-486`, coefficients `(5,0,2)`, mode 1, and `0x800` clear. Remaining before/after is 7616/7184, both inside `(0, 9216)`; node 1 has not been crossed. Position before/after is `(578342,10808,870095)` -> `(578366,10823,869672)`; the after-step linear X/Z would be `(578304,869648)`, so correction is `(62,0,24)`. Locked `OldYaw` is 2048 -> 2048; unlocked is 2005 -> 1994. Both are captured through C `func_8003802C` -> `func_8005027C` -> `func_8004FFD0` and checked via port spawner registration and registry message 6.
- The original `leaf_systems_test.sh` ran with output outside the reference checkout: 19 functions, 567 checks, 0 failures (including 27 checks on `func_8004FFD0`). The port-side unit-movers harness runs 30 retail-identical C units under QEMU and compares all original and new rows. The managed test transfers the two paired traces, not the whole leaf suite; no gameplay or device claim follows.
- Targeted mutations were built with `--no-incremental` and tested at the post-tick consumer. Vector-under-lock mutant SHA-256 `167864dd28567ab6f537ce02024417073764b08f4b1efb7d55f988156ebe9b35`: locked expected `(578366,10823,869672)`, got `(578304,10823,869648)` (1 failed, unlocked passed). Removing only the helper yaw guard mutant SHA-256 `abb2b6cb828e70fe392f96800637429c9b11d34b8c9e94f65670e18abc5ad896`: locked expected yaw pair `(2048,2048)`, got `(2048,1994)` (1 failed, unlocked passed). After each mutation the source was restored from the saved copy, `cmp` matched, SHA-256 `75025718619833682def40ee7001f9c1e89b069351eef2cedda6c7fc45810f9f`, rebuilt non-incrementally and the focused test returned 2 passed, 0 failed, 0 skipped.

## Residual

This is an isolated synthetic lock variant on a fixture route, not a shipped-lock census or a playtest. The original leaf checks and the port's two transferred trace cases are distinct coverage.
