## Problem

The port's dynamic ground-object query only knows elevators. `MapObjectRegistry.ProbeGroundObjects`
walks `_groundElevators`, so every other object that retail's `gFindGroundObjectAtPosition`
(`func_8006320C`) would test - the Cact objects in `D_800A31A0` whose flag carries `0x20000000` -
is invisible to the mech's ground probe. Walking onto such an object therefore falls through to the
terrain height instead of standing on its box.

## Evidence

- PS1: `src/game/gameplay-ai/gFindGroundObjectAtPosition.c:39` (`__asm__("func_8006320C")`). For each
  entry of `gObjectKeyTable` (`D_800A31A0`, count `D_8009F838`): require `obj->flags & 0x20000000`,
  reject when `func_8001A750(matrix + 0x30, pos) >= (radius << 4)`, build the view matrix, transform
  `pos` into local space, then walk the model's strided box table (`count`, `stride`, skipping the
  first box when `count >= 2`), and return the first hit with a rounded world height and the entry id.
- C suite: `tests/host/leaf_ai_r4_harness.c:600`, marker `@leaf 8006320C`. It asserts: flag-less
  entries are skipped, the radius test is strict, boxes are indexed with the bank stride, the first
  hit wins, the height is the affine round of the matrix `y`, and the optional `out` vector stays
  untouched on a miss.
- Port: `src/FutureCop.Game/MapObjectRegistry.cs:765` `ProbeGroundObjects(Vec3)` iterates only
  `_groundElevators` and returns `lift.Probe(position)`. Consumer:
  `src/FutureCop.Game/Mech/MechGround.cs:74` through the `MechWorld.GroundObjects` hook
  `src/FutureCop.Game/Mech/MechWorld.cs:93`). The only test,
  `tests/FutureCop.Assets.Tests/ElevatorTests.cs:141-160` (`GroundQueryReturnsTheSameLiftAndRemovesItOnMessageFive`),
  registers a single lift.
- Model boxes are available to the port: the loader already reads the `3DBB` table at model `+0x34`
  (`src/FutureCop.Game/Elevator.cs:338` cites `8006320C.c:55-83`).

## Task

Generalize the query to a registered ground-object list that mirrors the C scan: object flag
`0x20000000`, the strict radius test, the strided box walk with the first-box skip, first hit wins,
affine height rounding and the optional normal output. Keep the elevator path as one registration
with its current numbers. Preserve the original symbol and address in the comment.

## Acceptance

- A new `GroundObjectQueryTests` registers a non-lift object with a real `3DBB` box table and
  asserts: flag clear -> miss, radius equal to `radius << 4` -> miss (strict), one box inside ->
  hit with the rounded height and the entry id, a miss leaves the output vector untouched.
- Changing the radius comparison to `<=`, dropping the first-box skip or returning the last instead
  of the first hit makes a case fail.
- `ElevatorTests` still passes unchanged, including the retirement case (message 5 clears the hit).
- `dotnet test ... --filter 'FullyQualifiedName~GroundObjectQueryTests'` runs without skips and the
  retail suite stays green.
