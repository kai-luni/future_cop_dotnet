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
