## Problem

Widening the smoothing numerator to 64 bits changes the direction of a step when the signed word wraps. The ordinary easing examples do not distinguish these implementations.

## Evidence

- PS1 `tests/host/leaf_a1_harness.c:175` (`@leaf 8001A6F8`, `gEaseVectorQuarter`); `src/game/utilities/gEaseVectorQuarter.c:37-42` shifts the three weighted sums in place. `src/game/gameplay-ai/gUpdateHoverEnemy.c:344` supplies the target and persistent destination.
- `src/FutureCop.Game/HoverEnemyTick.cs:290,352-353` calls `src/FutureCop.Game/Mech/MechMath.cs:58,61-65`. `tests/FutureCop.Assets.Tests/FixedPointLeafParityTests.cs:74-84` already checks two small vectors and source preservation. `git grep -nE '0x40000000, -0x40000000|1073741824, -1073741824' -- tests` exits 1.

## Task

Add an asset-free boundary test of the production vector helper, not a change to hover tuning. Reproduce the synthetic inputs with the original `func_8001A6F8` object from leaf_a1 under QEMU. This tests instruction width, not the frequency of extreme positions in missions.

## Acceptance

- For source `(1,-1,0)` and destination `(1073741824,-1073741824,-1)`, require the QEMU result `(-268435456,268435455,-1)` in the same destination and an unchanged source.
- Widening the multiply and add before the arithmetic shift must fail the new test. Restore and rerun alongside the portable cases.
