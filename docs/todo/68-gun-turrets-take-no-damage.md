## Problem

Gun turrets cannot be damaged. Player fire passes through them in the playtest of PR #32
(Precinct Assault, one player, Sky Captain).

## Status

Standing-turret damage shipped in PR #37 (`bd70abd`). The working branch adds destroyed-state
parity coverage in `652e9fc` and `5f85c25`; no new gameplay change was needed.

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

- `gHandleLinkedPropEntity.c` synchronizes the base's health on a hit. For a lethal projectile the
  deferred pass retires both entities, even though the gun's message 4 sets bit `0x08` on the base.
  `gInitObjectFromDef.c:284,297` creates the base with a null script definition and
  `gInitEntityBase.c:105-114` clears its script pointers; only the gun runs its retirement script
  (`gRetireEntity.c:50-54`). A harness that sets a base script manually is not evidence that the game
  runs it twice.
- `TurretLifecycleTests` drives player fire through a fresh CONFT scene, checks removal of both
  models, verifies script 1578 credits session words 25 and 31 exactly once, and checks slot release
  and timer-driven replacement. Removing the base from the real hit walk still makes the standing
  turret damage regression fail (500 HP instead of 475).

## Open

- The grey objects reported at the start of the game are a separate observation under Todo 36.
