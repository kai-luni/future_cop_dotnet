## Problem

A periodic-emitter effect spawned by player 2's weapon block is created and drawn but never stepped by
the scene's periodic-emitter pass, so it does not follow its owner or expire like player 1's. Carried
from todo 258 `## Open`.

## Evidence

- Port: `src/FutureCop.View/LevelSceneParticles.cs:69` and `:80` call only
  `_weapons?.SyncPeriodicEmitters(...)` around the `_periodicEmitters` loop (`:72-79`).
  `SecondWeapons` (`src/FutureCop.View/LevelScene.cs:536`, wired by `AttachSecondPlayerWeapons` at
  `:693-697`) is never passed to `SyncPeriodicEmitters` (`git grep -n SyncPeriodicEmitters src` lists
  only `LevelSceneParticles.cs:69,80` and `LevelWeapons.cs:1605,1881`).
- `LevelWeapons.SyncPeriodicEmitters` (`src/FutureCop.View/LevelWeapons.cs:1881`) is what moves an
  emitter's owner block onto its live shot (`UpdateOwnerPosition`/`UpdateOwnerBlock`) for the block's
  own `EffectSpawns`.
- Retail: not yet pinned at a line. The port's own model is that effect nodes live in one scene-wide
  list ticked by `gTickEffectNodes` (`src/game/renderer-scene/gTickEffectNodes.c`), which carries no
  player-slot filter in the lines read for this entry (`:116`, `:144-146` are its ground-marker draw
  calls). The worker must cite the C line that steps a periodic emitter and show it is owner-agnostic.
- Not yet pinned: which shipped P2-reachable weapon column spawns a periodic emitter (the census of
  P2 weapon effect columns carrying an emitter) — the worker must name one from the disc before the
  regression is written.

## Task

Sync the second weapon block's periodic emitters in the same pass and order as the first (P1 then P2,
matching retail node-list order if it can be pinned), without duplicating the emitter loop.

## Acceptance

- A retail-disc regression fires a P2 weapon column that spawns a periodic emitter through the real
  split/coop frame (`AdvanceSplitFrame`) and asserts the emitter's owner position follows the shot and
  it retires like P1's; it fails with the P2 sync removed (mutation), restored byte-identically.
- Full retail Assets and Gpu suites green, no skips; no invented emitter mechanics.
