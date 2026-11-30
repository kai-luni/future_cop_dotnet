## Problem

The mech's machine gun draws odd crosses at the muzzle instead of a muzzle flash, so every burst
leaves a flat cross hanging in the scene.

## Evidence

- Playtest finding: "maschinengewehr an meinem mech: komische kreuze".
- The viewer draws weapon effects as flat crosses in two places: `DrawWeaponEffectMarkers` for the
  generic effect list and `DrawEnemyMuzzleEffects` for the enemy muzzle path
  (`src/FutureCop.View/LevelScene.cs`); both are approximations, not the retail mesh/sprite.
- Related open todos describe the same class of shortcut for other effects: **103** (enemy dome
  muzzle is a mesh in retail, `gSpawnDomeMeshEffect`), **104** (ribbon tessellation),
  **105** (near-player arm sprite). This todo is the player-weapon muzzle case and stays separate
  because the retail source differs.

## Task

Identify what the retail player machine gun spawns at its muzzle (effect column of the firing
record in `gFireEntityWeapon.c` / `gWeaponFireDispatch.c`, then the spawned object's handler and its
draw routine) and replace the cross with the corresponding geometry in the port. If the cross comes
from the shared marker path, fix the player path without changing the enemy one.

## Acceptance

- Retail source named with file and line: which record column spawns the muzzle effect and which
  routine draws it.
- The muzzle of the player machine gun is drawn as that geometry; no flat cross remains in a
  rendered frame of the Precinct Assault scene with the machine gun firing.
- A test pins the produced effect/geometry for the player muzzle and fails if it falls back to the
  flat cross. Rendered-frame evidence is required; draw counters alone do not count.
