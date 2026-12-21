## Problem

The two branches of the planar approximation agree at (100,50). That equality example cannot reject an inclusive comparison. For an odd major axis the wrong branch can lose one unit, and the game and sound copies can drift independently.

## Evidence

- PS1 `tests/host/leaf_extra_harness.c:171-180` (`@leaf 8001A074`, `gApproximateLength2`) expects 112 for both (100,50) and (100,51). `src/game/utilities/gApproximateLength2.c:33-59` sorts magnitudes and branches only if `(a >> 1) < b`. `src/game/platform/gComputeSpatialSoundAttenuation.c:101` calls it.
- `src/FutureCop.Game/Mech/MechMath.cs:68-84` serves `src/FutureCop.View/RadarMarkers.cs:288`; `src/FutureCop.Audio/SpatialSound.cs:27,35,87` has its own comparison. `tests/FutureCop.Assets.Tests/FixedPointLeafParityTests.cs:53-64` transfers the eight leaf cases; `tests/FutureCop.Assets.Tests/PositionalWorldSoundTests.cs:101-105` includes signs and axes. `git grep -nE '101, 50, 113' -- tests` exits 1.

## Task

Add an asset-free theory calling both production ApproxLength2 implementations against the same original `func_8001A074` QEMU outputs. Do not use one copy as the oracle for the other.

## Acceptance

- Require 113 for each of `(101,50)`, `(-50,101)` and `(-51,101)` in both copies. Retain the original even boundary cases.
- Changing `<` to `<=` in either copy separately must fail the odd equality case (112 instead of 113). Restore both comparisons and rerun.

## Status (2026-12-21, base b73da84e4cf50fdf72ada624900443ddde534a87, task/1224-320)

Added the asset-free dual-copy theory `ApproximateLengthHalfThresholdMatchesRetailInBothCopies` in `tests/FutureCop.Assets.Tests/FixedPointLeafParityTests.cs:1,66-85`, calling both production `ApproxLength2` implementations (`src/FutureCop.Game/Mech/MechMath.cs:68-84`, caller `src/FutureCop.View/RadarMarkers.cs:288`; and `src/FutureCop.Audio/SpatialSound.cs:27-43,87`) independently against the same QEMU `func_8001A074` outputs (without using one copy as the oracle for the other). The original eight-case leaf theory `ApproximateLengthMatchesRetail` (`FixedPointLeafParityTests.cs:54-64`) and `PositionalWorldSoundTests.ApproxLength2MatchesTheRetailPiecewiseFormula` (`PositionalWorldSoundTests.cs:98-105`) are retained untouched; the new theory also covers the even boundary cases `(100, 50, 112)` and `(100, 51, 112)` alongside the three odd cases `(101, 50, 113)`, `(-50, 101, 113)`, and `(-51, 101, 113)` in both copies.

- **PS1 C and QEMU verification (read-only evidence repo `76bbd14`):** `src/game/utilities/gApproximateLength2.c:33-59` (`func_8001A074`), harness `tests/host/leaf_extra_harness.c:171-180` (`@leaf 8001A074`), caller `src/game/platform/gComputeSpatialSoundAttenuation.c:101`. Linked both `tests/host/build-leaf-extra/8001A074.o` (differs from retail only by a `-O1` register-allocation swap between `$a2` and `$v0`/`$v1` at `+0x60..+0x6c` plus trailing alignment nop) and the exact 140-byte (35-word) retail `SLUS_007.39` slice at offset `0xA874` (sha256 `50c74a2a1eaf4e0873a4aea2d1df25fa104cc7891cf8bf5d8afbc9a5a824e769`) into a standalone `qemu-mipsel` probe: all 30 checks (15 input pairs x 2 binaries) passed (`rc=0`), returning `112` for `(100, 50)` and `(100, 51)` and `113` for `(101, 50)`, `(-50, 101)`, and `(-51, 101)`. Both production copies already match retail; no production code edit was required.
- **Digests:** no digest moved.
- **Mutation witnesses (two separate `<` -> `<=` mutants, each rebuilt `--no-incremental`, `rc=0`):**
  1. `src/FutureCop.Game/Mech/MechMath.cs:76` (`<` -> `<=`, mutated sha256 `b632ba821c979ec4f38e30795066b8a116bbb2a9032de5edbb2e057bf0ec79b6`): `FixedPointLeafParityTests` RED (`Failed: 2, Passed: 41, Skipped: 0, Total: 43, rc=1`), failing only on `(101, 50, 113)` and `(-50, 101, 113)` at `FixedPointLeafParityTests.cs:82` (`Expected: 113, Actual: 112`) while all even boundary cases and `(-51, 101, 113)` passed. Restored byte-identically: sha256 before/after `d663a30ec7ce48ca4e7c46eb648503db7506b8e0325b130a223164f5a30dcfd3`.
  2. `src/FutureCop.Audio/SpatialSound.cs:35` (`<` -> `<=`, mutated sha256 `82aa913af40fc001647695ed9fc109e13ac5f1a4f05755a8963849b8ca394a46`): `FixedPointLeafParityTests` RED (`Failed: 2, Passed: 41, Skipped: 0, Total: 43, rc=1`), failing only on `(101, 50, 113)` and `(-50, 101, 113)` at `FixedPointLeafParityTests.cs:83` (`Expected: 113, Actual: 112`) while all even boundary cases and `(-51, 101, 113)` passed. Restored byte-identically: sha256 before/after `45029011913fd989a31317d9238391ba79a6d806e156e09870a5b424db9da954`.
- **Post-restore verification** (`--no-incremental` rebuild `rc=0`, unpiped; full suite not run here):
  - Asset-free (no retail env vars) `ApproximateLengthHalfThresholdMatchesRetailInBothCopies`: Failed 0, Passed 5, Skipped 0, Total 5 (`rc=0`)
  - Retail (`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"`, `FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`):
    - `FixedPointLeafParityTests`: Failed 0, Passed 43, Skipped 0, Total 43 (`rc=0`)
    - `PositionalWorldSoundTests`: Failed 0, Passed 16, Skipped 0, Total 16 (`rc=0`)
    - `MechHoverFormPlatformTests`: Failed 0, Passed 17, Skipped 0, Total 17 (`rc=0`)
    - `HoverQuartileLatchTests`: Failed 0, Passed 16, Skipped 0, Total 16 (`rc=0`)

## Open

None for the acceptance criteria in this todo; package integration, full retail and asset-free CI, independent review, and board closure remain lead-owned.
