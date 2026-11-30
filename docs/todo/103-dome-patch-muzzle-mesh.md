## Problem

A muzzle effect spawned from the D_800A7040 table is a *mesh* in retail, not a sprite: `gSpawnDomeMeshEffect`
(`func_8006EB80`) builds a dome patch from the effect record and the object then ages itself and disappears.
The port records the effect with a constant lifetime (`EnemyMuzzleEffectLifetime = 0x14`,
`src/FutureCop.View/LevelEnemyFire.cs:57`) and draws a flat marker
(`DrawWeaponEffectMarkers`, `src/FutureCop.View/LevelScene.cs:2674`), so the visible flash neither has the
retail shape nor the retail timing.

## Evidence

- `src/game/gameplay-ai/gSpawnObjectFromTable.c:117,323` — column resolution calls `gSpawnDomeMeshEffect`
  (`func_8006EB80`) for dome kinds; the object is not a billboard.
- `src/game/gpu-2d-hud/gBuildDomePatchMesh.c` — the mesh builder (segment count, radii) the object uses.
- `src/game/gameplay-ai/gSpawnDomeMeshEffect.c` — the per-frame countdown that frees the object; its lifetime
  comes from the record, not from a port constant.
- Port: `src/FutureCop.View/LevelEnemyFire.cs:41,57,193,318` (fixed `Age`/`MuzzleEffectLifetime`),
  `src/FutureCop.View/LevelSceneEnemyVisuals.cs` (drawn as a marker), `src/FutureCop.View/LevelScene.cs:2674`.

## Task

Port the dome patch mesh and its countdown: build the geometry from the record the muzzle lookup already
resolves (`FutureCop.Game/EnemySpawnTable`), age it from the record instead of `0x14`, and draw it with the
depth/blend state the original uses. Keep the existing marker path as the fallback for records that carry no
mesh.

## Acceptance

- A port test drives the shipped CONFT turret muzzle record and asserts the generated patch geometry
  (segment/radii values from `gBuildDomePatchMesh`) rather than a marker position.
- The effect disappears at the record's tick, proven by a test that advances one tick past it.
- Removing the mesh build makes the geometry test fail; the existing enemy-bolt and muzzle tests stay green.
