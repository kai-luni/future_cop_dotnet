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

## Status (2026-12-21, base 08901699d26d921e6b7a754535eb52aca56e602c, task/1224-317)

Added the asset-free signed 32-bit word-wrap boundary test `EaseWrapsSigned32BitWeightedSumBeforeArithmeticShift` in `tests/FutureCop.Assets.Tests/FixedPointLeafParityTests.cs:86-103`, directly exercising production `MechMath.EaseVectorQuarter` (`src/FutureCop.Game/Mech/MechMath.cs:58,61-65`, reached by `HoverEnemyTick.cs:290,352-353`).

- **PS1 C and QEMU verification (read-only evidence repo `76bbd14`):** `src/game/utilities/gEaseVectorQuarter.c:37-42` (`func_8001A6F8`, `tests/host/leaf_a1_harness.c:175`, caller `src/game/gameplay-ai/gUpdateHoverEnemy.c:344`) emits `sll`/`addu`/`addu`/`sra` per component (88 bytes at `SLUS_007.39` offset `0xAEF8`, sha256 `0875b0ca8308524e09938c93671250537b38125019eba84a1ae29dbaa204e09d`, exact 22/22 words). Linking the original `tests/host/build-leaf-a1/8001A6F8.o` into a standalone probe under `qemu-mipsel` with `src = (1, -1, 0)` and `dst = (1073741824, -1073741824, -1)` produced `dst = (-268435456, 268435455, -1)` in place and `src = (1, -1, 0)` unchanged (6/6 checks pass). Production `MechMath.EaseQuarter` (`unchecked(dst * 3 + src) >> 2`) already matches retail; no production code change was needed.
- **Digests:** no digest moved.
- **Mutation witness:** widening `src/FutureCop.Game/Mech/MechMath.cs:58` to `unchecked((int)((dst * 3L + src) >> 2))` and rebuilding `--no-incremental` (`rc=0`) turned `FixedPointLeafParityTests` RED (`Failed: 1, Passed: 34, Skipped: 0, Total: 35`, `rc=1`): only `EaseWrapsSigned32BitWeightedSumBeforeArithmeticShift` failed (`Expected: [-268435456, 268435455, -1]`, `Actual: [805306368, -805306369, -1]`), while the two portable cases in `EaseUpdatesOnlyDestination` remained green. Restoring `src/FutureCop.Game/Mech/MechMath.cs` gave byte-identical sha256 `d663a30ec7ce48ca4e7c46eb648503db7506b8e0325b130a223164f5a30dcfd3` before and after, and rebuilding `--no-incremental` (`rc=0`) returned green.
- **Filtered retail runs** (`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"`, `FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`, unpiped; full suite not run here):
  - `FixedPointLeafParityTests`: Failed 0, Passed 35, Skipped 0, Total 35 (`rc=0`)
  - `MechHoverFormPlatformTests`: Failed 0, Passed 17, Skipped 0, Total 17 (`rc=0`)
  - `HoverQuartileLatchTests`: Failed 0, Passed 16, Skipped 0, Total 16 (`rc=0`)

## Open

None for the acceptance criteria in this todo; board closure and full-suite integration verification happen at the package head.
