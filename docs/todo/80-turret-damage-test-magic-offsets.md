## Problem

`TurretDamageTests` places the walker with three hand-picked offsets, so the regression bites today
but breaks whenever the turret geometry or the scene layout changes for an unrelated reason. A test
that fails for the wrong reason gets weakened instead of fixed.

## Evidence

- `tests/FutureCop.Assets.Tests/TurretDamageTests.cs:29`:
  `(walker.X, walker.Y, walker.Z) = (turret.X + 0x6C0, linked.BasePose.Ty - 0x11D0, turret.Z - 0x4C00);`
  — three magic constants that encode "in front of the base, below its centre".
- The test itself is sound: it goes through the real hit walk, asserts `500 -> 475`, and review
  mutation "base hit-test on the turret pose instead of the base pose" turns it red at `:41`.
- Found in the PR #37 review at `87ddbeb` (non-blocking, "fragile but bites").

## Task

Derive the placement from data the scene already exposes — the turret's base pose, its model bounds,
or the same helper other shot tests use — so the shot starts inside the base's hit volume without
literal offsets. Keep the assertions identical and keep the test failing when the base hit-test is
removed.

## Parity audit

- **.NET vs PS1 — test maintenance only.** `TurretDamageTests.cs:29` picks a shot pose with three constants; production instead tests the model at `BasePose` (`LevelSceneShotCollision.cs:12-19`), preserving the separate base path of `gHandleType11EntityMessages.c:84-90`.
- **Resolution.** Derive a firing position from the retail base part bounds/basis plus the actual player muzzle transform. Verify the fixture hits the base and misses the gun so it cannot pass when base contact is absent.
- **Reuse.** Keep the existing `PlayerProjectileHittingStandingTurretBaseDamagesTheTurret` assertions. `model-part-contact.vectors` helps validate the geometric predicate but does not prescribe where the test should place the walker.
- **New tests.** No separate gameplay test. Make the revised test fail again with only the base-hit fallback removed (and preferably the wrong-pose mutation), then run the retail suite with the original 500-to-475 assertion intact.

## Acceptance

- No magic offsets remain in the test; the shot origin comes from the record or the pose.
- The red proof still holds: removing the base hit-test fails the same assertion at the same
  behaviour.
- Full retail suite green, no skips, no weakened assertions.
