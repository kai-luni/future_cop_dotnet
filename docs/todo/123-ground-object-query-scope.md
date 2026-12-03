## Problem

The port's dynamic ground-object query only knows elevators. `MapObjectRegistry.ProbeGroundObjects`
walks `_groundObjects`, but the only production registration is `GroundObjectEntry.ForElevator`
(`MapObjectRegistry.cs:860`), so every other object that retail's `gFindGroundObjectAtPosition`
(`func_8006320C`) would test — the Cact objects in `D_800A31A0` whose flag carries `0x20000000` — is
invisible to the mech's ground probe. Walking onto such an object therefore falls through to the
terrain height instead of standing on its box.

## Evidence

- PS1: `src/game/gameplay-ai/gFindGroundObjectAtPosition.c:39` (`__asm__("func_8006320C")`). For each
  entry of `gObjectKeyTable` (`D_800A31A0`, count `D_8009F838`): require `obj->flags & 0x20000000`,
  reject when `func_8001A750(matrix + 0x30, pos) >= (radius << 4)`, build the view matrix
  (`gBuildViewMatrix`, `func_80018860`: transpose the 3x3 through `func_80019470`, set the
  translation to `-(R^T t)` through `func_8001A81C`), transform `pos` into local space with
  `func_8001A970` (`src/game/utilities/gTransformPointQ16.c`), then walk the model's strided box
  table (`count`, `stride`, skipping the first box when `count >= 2`), and return the first hit with
  a rounded world height and the entry id. The hit height is mapped back with the **original**
  matrix, not with the view matrix.
- C suite: `tests/host/leaf_ai_r4_harness.c:600`, marker `@leaf 8006320C`. It asserts: flag-less
  entries are skipped, the radius test is strict, boxes are indexed with the bank stride, the first
  hit wins, the height is the affine round of the matrix `y`, and the optional `out` vector stays
  untouched on a miss. Every fixture there uses the identity matrix, so the transform is not covered.
- Retail callers of `gRegisterGroundObject` (`func_8006314C`): `gHandlePlacedPropMsg.c:86`,
  `gInitElevator.c:120`, `gStepElevator.c:87`, `gInitObjectFromDef.c:400`,
  `gInitRailMoverEntity.c:125`, and `gInitMoverObject.c:195` (only when `obj->flags & 4`).
- Port, done: `src/FutureCop.Game/GroundObjectEntry.cs` implements the flag gate, the strict radius
  test, the strided box walk with the first-box skip, first hit wins, the rounded height, and the
  inverse view matrix `[R^T | -(R^T t)]` with the hit mapped back through the original matrix.
  `MapObjectRegistry.ProbeGroundObjects` walks the registered list and `GroundObjectEntry.ForElevator`
  keeps the elevator path as one registration with its existing numbers.
- Port, missing: `git grep -n 'RegisterGroundObject\|new GroundObjectEntry' -- src` finds no
  production caller besides `ForElevator`. Only `tests/FutureCop.Assets.Tests/GroundObjectQueryTests.cs`
  fills the list, which proves the consumer, not the wiring.

## Task

Register the remaining retail ground-object sources in the port so a non-elevator object with
`0x20000000` actually reaches the query instead of only being constructible from a test: the
placed-prop message path (`gHandlePlacedPropMsg.c:86`), the mover object path
(`gInitMoverObject.c:195`, flag `4`) and the rail-mover entity (`gInitRailMoverEntity.c:125`).
Keep the elevator registration as it is.

## Acceptance

- A production path (scene load of a CONFT map that carries such a prop) puts a non-elevator entry
  into the registry, and a mech standing on its box gets the box height instead of the terrain
  height — proven through the real load plus a real hover tick, not by calling
  `RegisterGroundObject` from the test.
- A regression test fails when the new registration is removed.
- `GroundObjectQueryTests` and `ElevatorTests` stay green, and the retail suite stays green.

## Open

- The query is C-faithful and pinned by `GroundObjectQueryTests`: the inverse view matrix, the
  strict radius test, the first-box skip, and the hit mapped back through the original matrix are
  covered by a rotated pose and a rotated-plus-translated pose with hand-derived heights.
- What remains is the wiring described under `## Task`; the symptom in `## Problem` is unchanged,
  which is why this file stays on the board.