## Problem

The Sky Captain's approach can choose between two equally near type-16 points. The existing scene example has a unique winner on one axis. It cannot catch a change to last-on-tie, a height-dependent ranking, or rounding the smaller horizontal delta up.

## Evidence

- PS1 `b0b3084d`: `tests/host/leaf_final_harness.c:96-141`, `test_nearest_flagged_unit`, `@leaf 80035184` (`gFindNearestFlaggedType16Unit`). From X/Z `(-50,100)` the eligible offsets `(-5,+7)` and `(+7,-5)` both score 10 despite different heights. `src/game/gameplay-ai/gFindNearestFlaggedType16Unit.c:49-71` subtracts `min / 2` and replaces only on strict improvement. `src/game/gameplay-ai/gUpdateStrategicDrone.c:134-200` consumes the result in approach state 1.
- Port `53e9b96e`: `src/FutureCop.View/LevelScene.cs:1026,2593` prepares and advances the system. `src/FutureCop.View/LevelSceneSkyCaptain.cs:286-297,675-685,892-913,935-936,1117-1126` builds the list, searches from the body and copies the selected target. `src/FutureCop.Game/StrategicDroneTick.cs:63-119` distinguishes reset from target copy.
- `git grep -nE 'gFindNearestFlaggedType16Unit|80035184' -- tests` exits 1. `git grep -n 'FindNearestType16' -- tests` finds only `tests/FutureCop.Assets.Tests/SkyCaptainSceneTests.cs:124` (fixture at 114-127). `tests/FutureCop.Assets.Tests/StrategicDroneTests.cs:18-21,127-152` supplies the winner and distance via a test world instead of ranking candidates.

## Task

Add a ranking regression using ordered records through `SkyCaptainSystem.SpawnFromRecords`, not a supplied winner. Transfer the eligible subset of the C fixture. The port currently treats every listed type-16 record as eligible; do not claim coverage of live `+0xC8` flag production or C's untouched miss pointer.

## Acceptance

- Reproduce the leaf's distance 10 and first winner, including the high Y, opposite octant and farther `(10,4)` control. Reverse the tied records and check the new first identity. A non-type-16 decoy must not enter the list.
- Also exercise `Advance` with a C-checked larger tie. The AI destination starts at the body (`LevelSceneSkyCaptain.cs:527`); allow movement before triggering approach. Reach state 1 with live target health below the mode-adjusted limit and AI destination distance at least `0x4000`; require `0x1000 <= winner distance < AI distance`. Show the chosen XYZ reaches `Body.DC` through `PushToBody` (`:847-851,1123-1127`), not the close-range reset. The tiny leaf pair alone cannot prove this branch.
- Changing `< bestDist` to `<= bestDist` must fail the ordered case; restore exactly, rebuild and rerun green.
