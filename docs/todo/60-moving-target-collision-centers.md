# Todo 60: Track model-space collision centers on moving targets

## Problem

The port stores the model origin as the coarse collision center for moving CSAC targets. A nonzero 3DBB frame center therefore does not move with the model's pose, so a shot near the edge can reach (or fail to reach) the model-part test at the wrong point. The outpost correction in Todo 54 does not update moving targets.

## Evidence

- PS1 `27d24db`: `src/game/gameplay-ai/gInitActorFromSpawn.c:243-244` and `gUpdateHoverEnemy.c:383-384` transform the selected frame's center by the live matrix into `obj+0x5C`. `gTestEntityPairCollision.c:91-100` uses the resulting coordinate before the model-part test.
- Port `79480ad`: `src/FutureCop.View/LevelScene.cs:382` initializes a CSAC unit's coordinate with `CoordOf` at its world origin. `src/FutureCop.Game/CsacUnitSpawner.cs:476-487` resets it to that origin during synchronization. `src/FutureCop.View/LevelSceneShotCollision.cs` binds live pose separately but does not move the coarse center for these units.
- `src/FutureCop.View/LevelSceneSkyCaptain.cs:991-999` makes the same origin assignment for the Sky Captain. Trace the retail drone lifecycle separately before applying the CSAC correction to that target.
- Playtest after PR #45 (`6e2ab3d`): player fire lands no hit on the Sky Captain at all. That is broader than this todo's edge-offset scope and is tracked as Todo 119.

## Task

Use the retail frame center and live pose to refresh the coarse center for moving targets at the matching lifecycle point. Keep the world origin available separately for movement and for the part pose. Scope is projectile pair collision, not radial recipient selection (Todo 59) or the model-part predicate itself (Todo 54).

## Parity audit

- **.NET vs PS1 — confirmed for moving CSAC targets.** `CsacUnitSpawner.cs:538-549` overwrites `Coord` with the world origin, and `LevelSceneShotCollision.cs:32-33,43-46` binds only the part pose. Retail writes the transformed selected-frame centre (`gInitActorFromSpawn.c:243-244`, `gUpdateHoverEnemy.c:383-384`) before the coarse and part checks in `gTestEntityPairCollision.c:91-100`. `SkyCaptainTarget.RefreshCoord` currently uses frame-zero bounds at the origin (`LevelSceneSkyCaptain.cs:1061-1069`), but a drone-specific retail writer must be traced before calling that the same defect.
- **Resolution.** Pair the actual frame and GTE basis with the live model origin at spawn and mover update; keep the part transform translated by the origin, not by the coarse centre. Check hover, rail and linked objects independently instead of assuming they share the same C writer.
- **Reuse.** `model-part-contact.vectors` for the pair predicate; `ModelPartContactTests.FromModelSeparatesTransformedCoarseCenterFromPoseOrigin` and `RetailOutpostCoarsePassPartMissLeavesHealthAndShotIntact` for the static case. None exercises the moving centre writer.
- **New tests.** Export a C/GTE spawn-and-update vector using a retail frame with a nonzero offset. In the .NET scene check both transforms after movement and rotation, then fire one boundary shot that changes coarse eligibility under the origin-only mutation and one coarse-pass/part-miss control.

## Acceptance

- In a production scene with a retail moving CSAC model and a nonzero frame-center offset, verify the coarse center against the PS1 transform after spawn and after movement or rotation. Assert the model-part pose translation remains the model origin.
- Test a shot near a coarse boundary where substituting the world origin changes the result, and verify the production contact decision. If the retail Sky Captain follows the same rule, add its own regression and replace the existing origin-equality assertion with the verified contract.
