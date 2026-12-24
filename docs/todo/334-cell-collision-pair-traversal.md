Status: OPEN — pkg 1227 delivered (CollisionGridPairs.cs cell collision pair traversals with traversal-boundary vectors, 20 tests, 12 mutation arms; task/1227-334b e9287db, merge 13f0eb8); the Acceptance items not named above stay open.

## Status (pkg 1227)

Delivered on `task/1227-334b` (commit `e9287db`, merge `13f0eb8`): `CollisionGridPairs.cs` — cell
collision pair traversals with traversal-boundary vectors; 20 tests, 12 mutation arms. Any Task or
Acceptance item not named above stays open.

Note (review correction): `CollisionGridPairs.TestEntityPairCollision` (`CollisionGridPairs.cs:277`),
described as the production adapter, has no production caller; the traversals themselves are live
through `PlayerCollisionCandidates` (`PlayerCollisionCandidates.cs:163` calls
`CollisionGridPairs.SweepCollisionGridPairs`, which dispatches to `ProcessCellCollisionPairs`/
`ProcessAdjacentCellCollisionPairs`).

## Problem

The round-8 C tests pin both collision-list traversals, but the .NET port only has selected pair/contact paths. Same-cell unordered pairs and adjacent-cell Cartesian pairs are not reproduced as production traversals.

## Evidence

- Audit base: `8e01ee034052e67ad08fae648d2911ea24845d9c`. `git grep -nE 'func_800623FC|gProcessCellCollisionPairs' -- src tests` finds comments/call-site approximations, not the traversal; `func_80062504|gProcessAdjacentCellCollisionPairs` returns nothing.
- Retail: `src/game/gameplay-ai/gProcessCellCollisionPairs.c:34-59` (`func_800623FC`) visits each unordered pair once, tests combined flags `0x2200`, then the two `0x800000` message-10 vetoes in A/B order. `gProcessAdjacentCellCollisionPairs.c:38-64` (`func_80062504`) visits the Cartesian product and resets the second-list cursor for each first-list object.
- C tests: `tests/host/leaf_entity_r8_harness.c`, `test_800623FC` and `test_80062504`, including flag gates, veto order and list-order cases. Existing `EntityPairCollision` and `PadPairTestBoundaryTests` cover the narrow pair test, not these list walks.

## Task

Port both traversals behind a reusable production collision-grid service, then connect the real cell producer/consumer path. Preserve list order, combined-flag tests, callback short-circuiting and duplicate suppression. Reuse `EntityPairCollision` for the narrow phase; do not duplicate its math. Exclude changes to the narrow phase itself unless a transferred case demonstrates a divergence.

## Acceptance

- Transfer the cited round-8 QEMU cases to the managed production path, preserving the original inputs, state transitions, ordering, signed arithmetic and boundary/negative cases. Expectations derived from the C must identify that evidence; do not bless the current port output as a golden.
- Prove each new regression by disabling or mutating the implementing arm, rebuilding to RED, then restoring byte-identically and rebuilding GREEN. Run the applicable full Retail Assets/Gpu suites at the delivery SHA and report Passed/Failed/Skipped; asset-free CI is separate.
- Keep external hardware callees as explicit adapters. Do not claim native PS1 hardware parity from recording stand-ins, and do not replace the production path with a test-only model.
