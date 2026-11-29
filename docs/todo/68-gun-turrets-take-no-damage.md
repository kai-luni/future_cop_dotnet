## Problem

Gun turrets cannot be damaged. Player fire passes through them in the playtest of PR #32
(Precinct Assault, one player, Sky Captain).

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
