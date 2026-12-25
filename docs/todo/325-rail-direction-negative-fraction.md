## Problem

Replacing the signed shift in three-word direction scaling with division toward zero changes a descending rail segment's vertical direction by one. The direct scale tests use exact products, so they cannot distinguish these operations.

## Evidence

- PS1 `76bbd148`: `tests/host/leaf_hundred_a_harness.c:103-111` (`@leaf 8001AB78`, `gVectorScaleInPlace` / `func_8001AB78`, input at line 83) checks both signs of a half-unit remainder, the write extent and zero scale. `src/game/utilities/gVectorScaleInPlace.c:37-48` extracts bits 16..47 of each signed product. `src/game/gameplay-ai/gInitRailMoverEntity.c:104` calls `gInitRailSegment.c:243-264,297-301`, which scales the shifted node delta and stores its Y word at `+0x68`.
- Port `b0779b5a`: `src/FutureCop.Game/CsacUnitSpawner.cs:231-251` calls `RailPathMover.cs:138-165,193-196,218-241`. `EnemyMath.cs:33-37` uses `Mech/MechMath.cs:36` for all three words. This is not the two-word `Scale2` path.
- `git grep -nE 'EnemyMath\.ScaleInPlace\(' -- tests` finds only `tests/FutureCop.Assets.Tests/EnemyMathTests.cs:47,56` (double and unity). `SkyCaptainDroneTests.cs:159-170` also has exact products. `RocketSlotHitTests.cs:253` consumes the rail direction as an input. `git grep -nE '(-16579|24867|58023|200003|300005|EnemyMath\.ScaleInPlace\(0x18000)' -- 'tests/FutureCop.Assets.Tests/*.cs'` has no hits.

## Task

Add a rail-direction parity test using the real three-word scaler and `RailPathMover.Initialize`. Use a valid record with at least `0x47` source bytes, mode zero, X/Z matching the start cell, and a `PathNetwork` with one unblocked outgoing neighbor. Do not assign `Dir` after initialization.

## Acceptance

- Replay the leaf input `(200003,-200003,65536)` at `0x18000`: expect `(300004,-300005,98304)`. A trailing sentinel survives both this call and a zero scale clearing the first three words.
- For cell delta `(3,-2,7)`, confirm the selected neighbor. `gVectorLength3D.c:38-44` and `gApproximateLength2.c:33-59` give length `2024` before narrowing, hence quotient `2122019`. Check `Dir=(24867,-16579,58023)` and `SinPitch=-16579` against the original scale operation.
- Run `leaf_hundred_a_test.sh`. Truncating the negative product toward zero in `ScaleInPlace` must fail the regression. Restore byte-for-byte and rebuild green.
