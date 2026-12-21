## Problem

A square can exceed the Q16 extraction window even when every subsequent signed addition is safe. Treating a large square as a saturated distance would change the result before the square root.

## Evidence

- PS1 `tests/host/leaf_more_harness.c:32-40` covers the triangle and tiny values for `@leaf 80019FCC` (`gSquaredLength3Q16`) and `@leaf 8001A030` (`gSquaredLength2Q16`). `src/game/utilities/gSquaredLength3Q16.c:31-60` and `src/game/utilities/gSquaredLength2Q16.c:29-48` assemble the middle word per product before signed ADD. `src/game/gameplay-ai/gTickOnFootPhysics.c:825` consumes the three-axis sum.
- `src/FutureCop.Game/Mech/MechMath.cs:36,42,45` feeds `src/FutureCop.Game/PlayerAim.cs:100` and `src/FutureCop.Game/Mech/MechWalker.cs:764`. `tests/FutureCop.Assets.Tests/FixedPointLeafParityTests.cs:11-18` checks truncation but neither input crosses bit 47 of a square. `git grep -nE '16777217, -257|0x1000001, -257' -- tests` exits 1.

## Task

Add one asset-free paired test of both production sums against the two original leaf_more objects under QEMU. This is a synthetic product-width case, not a request to change overflow handling for trapping signed additions.

## Acceptance

- Use `(16777217,-257,511)` in that order. Require the QEMU results 513 for the first two words and 516 for all three, with no square root or shared managed calculation in the oracle.
- Saturating the first extracted square instead of taking its middle word must fail. Restore and rerun both dimensions and the existing small vectors.

## Open

- Package integration, full Retail and asset-free CI, independent review, and board closure remain lead-owned. This synthetic case does not establish behavior for signed ADD overflow traps.

## Status (2026-12-21, base c8a623123969c0ef4bdc5c998f1b01417a31929c, task/1224-319)

- Added an asset-free paired 2D/3D production-helper test for `(16777217,-257,511)`: QEMU execution of the existing leaf_more `8001A030.o` and `80019FCC.o` returned 513 and 516 (2 checks, 0 failures, rc 0). Their code bytes match `SLUS_007.39` at offsets `0xA830` (68 bytes) and `0xA7CC` (100 bytes). The leaf harness signatures/vectors are `tests/host/leaf_more_harness.c:10-11,19-40`; extraction and signed additions are `src/game/utilities/gSquaredLength2Q16.c:29-46` and `src/game/utilities/gSquaredLength3Q16.c:31-56`. No digest moved.
- At base, filtered FixedPointLeafParityTests / MechHoverFormPlatformTests / HoverQuartileLatchTests were respectively 0 failed, 36 / 17 / 16 passed, 0 skipped, all rc 0. After adding the two theory cases and restoring mutations in a scratch copy, the same classes were 0 failed, 38 / 17 / 16 passed, 0 skipped, all rc 0. The new two-case filter also passed without retail environment variables (0 failed, 2 passed, 0 skipped, rc 0).
- Saturating the first square separately in 3D and 2D, each with `--no-incremental` rebuild, made the corresponding theory row fail: each mutant run was 1 failed, 1 passed, 0 skipped, rc 1. After each byte-identical restoration and forced rebuild, the pair was 0 failed, 2 passed, 0 skipped, rc 0. `MechMath.cs` SHA-256 before and after both: `d663a30ec7ce48ca4e7c46eb648503db7506b8e0325b130a223164f5a30dcfd3`.
