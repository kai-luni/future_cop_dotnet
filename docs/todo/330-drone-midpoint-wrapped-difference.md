## Problem

A widened midpoint calculation can pass ordinary drone strategy tests while moving the strategic point to the other side of the signed word range. Mode 0 wraps the difference before halving it. This is a synthetic parity boundary, not a claim about shipped coordinates.

## Evidence

- PS1 `76bbd148`: `tests/host/leaf_hundred_a_harness.c:495-512` (`@leaf 800330E8`, `gUpdateDroneStrategicPosition` / `func_800330E8`) checks rounding, endpoints and session state. `src/game/gameplay-ai/gRearmDroneWander.c:142-143` selects mode 0; `gUpdateDroneStrategicPosition.c:65-83` computes `B + ((A - B) >> 1)` separately on three axes. Only mode 1 writes session `+0xE0`.
- Port `b0779b5a`: `src/FutureCop.View/LevelSceneSkyCaptain.cs:855-864,952` commits the result to body `+0xDC` and the economy. `src/FutureCop.Game/DroneStrategicPosition.cs:12-25` currently uses unchecked int differences.
- `git grep -nE 'gUpdateDroneStrategicPosition|2000000000|1000000001' -- tests/golden/drone* 'tests/*/*Drone*' 'tests/*/*SkyCaptain*'` returns no matches. `tests/golden/drone-position.vectors:3-6` has one small midpoint. `DroneStrategyGoldenTests.cs:81-82,175-176` in `tests/FutureCop.Assets.Tests` uses the A point at `tests/golden/drone-strategy.vectors:11` and B.x in 0..12582913. `SkyCaptainRearmSceneTests.cs:63,118` computes expectations with the same helper.

## Task

Add one shared mode-0 vector to the existing C and managed production-function replay. Preserve all four old rows. Update the exact counts at `tests/host/drone-position/harness.c:67`, `run.sh:25` and `tests/FutureCop.Assets.Tests/DronePositionTests.cs:29`. The runner at line 20 expects the old address filename: resolve it with the reference `tests/host/unit_path.sh` or provide a scratch `DECOMP` with `src/game/800330E8.c` linked to the named unit plus `include`, `tests` and `.toolchain` links. Do not edit the reference checkout.

## Acceptance

- Use A `(2000000000,-2000000000,8)`, B `(-1000000000,1000000001,-1)`, previous `(0,0,0)`, session 55. The unchanged MIPS function under QEMU returned `(-1647483648,1647483648,3)` and kept 55. Assert every word, including the odd negative delta control.
- Run `leaf_hundred_a_test.sh` and both shared-vector readers; require exactly five rows in each reader. Widening the subtraction to `long` before the shift must fail the new row. Restore byte-identically and rebuild green.
