## Problem

Gun turrets cannot be damaged. Player fire passes through them in the playtest of PR #32
(Precinct Assault, one player, Sky Captain).

## Status

OPEN. The damage bullet of the acceptance list is delivered and verified at `87ddbeb` (merged
into `todo/integration` as PR #37, merge commit `bd70abd`): a player projectile now reaches a
standing turret through the production hit walk and its health drops (see Done). The
destroyed-state bullet is not addressed yet; the question is recorded precisely in Open below and
stays open, partly because it belongs to Todo 36.

## Evidence

- Turrets exist as spawned Csac units carrying a `LinkedTurret` placement and are drawn from
  `src/FutureCop.View/LevelScene.cs:1915` and `:2279`; the spawner keeps `Health`
  (`src/FutureCop.Game/CsacUnitSpawner.cs:167`), but no damage path is proven to reach them.
- The shot-contact walk `LevelScene.DeliverShotContact` (`src/FutureCop.View/LevelScene.cs:1385-1410`)
  iterates `world.Active` plus an optional extras list. A turret is not registered there, so
  `PartHitMask` never runs against it and message 11 is never delivered.
- Not yet checked against the original: how a type-8 prop's health is stored and which message or
  hit path lowers it.

## Task

Establish from the original sources how a standing turret takes damage (health field, hit message,
destroyed/rebuild transition) and wire the port's hit walk so a player projectile reaches it. Fix
only proven deviations.

## Parity audit

- **.NET vs PS1 — direct damage delivered; death still differs.** `LevelScene.cs:2027-2036` and `LevelSceneShotCollision.cs:12-19` route part hits on the standing base to the live gun, corresponding to `gHandleType11EntityMessages.c:84-90`. At retirement the base disappears with the gun (`LevelScene.cs:2590-2601`), unlike the flagged base left by retail message 4. The old finding that the hit walk cannot reach this turret no longer describes the branch.
- **Resolution.** Do not rewrite ordinary damage. Deliver the linked-base death transition with Todo 36 and preserve damage forwarding only while the appropriate live child exists.
- **Reuse.** `model-part-contact.vectors` for the overlap predicate; retain `TurretDamageTests.PlayerProjectileHittingStandingTurretBaseDamagesTheTurret` for the production 500-to-475 result. `leaf_scene_harness.c` (`80061020`) supplies retirement-count cases, not a base-lifecycle oracle.
- **New tests.** Extend the Todo 36 lifecycle fixture with a lethal projectile and a follow-up hit on the surviving base; verify one death transition and no damage forwarded to the retired gun. Keep the nonlethal guard and cover fixture positioning separately in Todo 80.

## Acceptance

- A regression fires at a standing CONFT turret through the production path and observes its health
  drop; it fails when the turret is not part of the hit walk.
- Destroyed-state behaviour matches the original (and interacts with Todo 36's rebuild state).
- Full Retail suite green.

## Done

- `src/FutureCop.View/LevelScene.cs:1405-1407`: the shot-contact walk now falls back to the linked
  turret base when the body test misses (`hitsBody` else `ShotHitsLinkedTurretBase`), so the base
  is part of the hit walk.
- `src/FutureCop.View/LevelSceneShotCollision.cs:8-20`: `ShotHitsLinkedTurretBase` tests the base
  model at `BasePose`; the contact then delivers message 11 to the gun through the existing base
  handler (`gHandleLinkedPropEntity.c:150-153` -> `gEntityBaseHandler.c:98-100`), matching retail's
  type-11 base forwarding (`gHandleType11EntityMessages.c:84-90`).
- `tests/FutureCop.Assets.Tests/TurretDamageTests.cs:11`:
  `PlayerProjectileHittingStandingTurretBaseDamagesTheTurret` fires a player projectile at a standing
  CONFT turret (record 21) through the production path and asserts the health drops 500 -> 475; the
  test goes red when the base is removed from the hit walk.

## Open

Destroyed-state behaviour is not yet matching the original, and this rework deliberately does not
implement it:

- Retail: on message 4 the linked-prop handler sets the base's flag bit 8 and keeps the base object
  alive (`gHandleLinkedPropEntity.c` case 4). A gun whose health goes negative is retired through the
  deferred update (`gProcessDeferredEntityUpdates.c:54-63`); the spawn slot is freed and a replacement
  may come from the registered-spawner timer (`gRecordSpawnedUnitRetirement.c:120-126`,
  `gUpdateRegisteredSpawners.c:62-75`). So in the original the destroyed gun leaves a surviving,
  flagged base behind, and a rebuilt turret can appear later.
- Port at this head: the base is only a pose plus a model (`LinkedTurretPlacement.BasePose` /
  `BaseModel`), not an object that can carry flags, and the draw loop skips the whole unit - base
  included - as soon as the gun retires (`unit.RuntimeId == 0` skip at
  `src/FutureCop.View/LevelScene.cs:1916`; the base itself is drawn at `LevelScene.cs:1920-1925`).
  So the port stops drawing the base the moment the gun retires, and nothing carries the destroyed
  state or triggers a rebuild.
- Belongs to Todo 36 (`docs/todo/36-geschuetztuerme-nicht-aufgebaut.md`): the surviving base object
  with flag bit 8, the grey remains, and the rebuild from the registered-spawner timer. Implementing
  any of that here would mean inventing a base object the port does not have, which is Todo 36's
  scope; until then this todo stays open on the destroyed-state bullet.
