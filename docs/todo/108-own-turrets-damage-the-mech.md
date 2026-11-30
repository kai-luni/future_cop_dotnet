## Problem

The player's own turrets damage the player mech. Standing next to a freshly built turret that is
firing at an enemy can cost the player health, so the shot is credited to the wrong side.

## Evidence

- Playtest finding: own turrets deal damage to the mech (Precinct Assault, turret built near the
  walker).
- The retail damage entry point has no team filter of its own:
  `gApplyPlayerHitDamage.c` (`func_80058378`) subtracts from `+0x1C` and stores the packed source in
  `+0x8C` whatever the attacker is; the caller decides who may hit the player.
  `gResolvePlayerContactHit.c:98` passes `other->id` as the source for contact hits.
- Port: the turret projectile damage path is in `src/FutureCop.Game/` (turret fire plus the shared
  damage application used by `PlayerUnit`); the team/owner check that should stop own projectiles is
  missing or inverted there.

## Task

Find the retail check that keeps a turret's own projectiles from hitting the side that built it
(candidate places: the projectile/beam collision test, the team word of the spawning unit, or a
`source` comparison in the caller of `gApplyPlayerHitDamage`). Reproduce the mis-attribution in the
port first, then apply the same gate.

Use these search forms before claiming a negative: grep for `func_80058378` callers, for the packed
`source` masking (`& 0x3FFFFFFF`, `+0x8C`), for the turret's team/owner word, and for computed
offsets (`addiu`/`lui`+`addu`) instead of the literal offset only.

## Acceptance

- Retail-side proof with file and line for the gate that decides whose shot may hit the player, or a
  documented negative with every address and search form tried.
- With an own turret firing beside the walker for a full enemy wave, the player's health word stays
  unchanged; an enemy turret still damages the player.
- Regression test drives the production path (turret fires, projectile resolves) and fails if the
  gate is removed.
