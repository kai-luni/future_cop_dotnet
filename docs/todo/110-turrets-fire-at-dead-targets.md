## Problem

Turrets keep firing after the enemy they were aiming at is destroyed, so shots fly at a freed
target and the turrets never fall silent.

## Evidence

- Playtest finding: turrets do not stop shooting when the target is destroyed.
- The turret fire path resolves its target through a stored entity reference/id and a busy gate; in
  the port the fire loop is `LevelTurretFire`/`EnemyWeaponFire` plus the army update in
  `src/FutureCop.View/` and `src/FutureCop.Game/`, where a dead or retired unit leaves the target
  field intact.
- The retail damage/kill path stores the attacker in `+0x8C` and runs the on-hit script from
  `+0x94` (`gApplyPlayerHitDamage.c` header); the owner of a shot is not notified when its target
  disappears, so the clearing must happen where entities are removed.

## Task

Find where retail invalidates a turret's target when that entity is destroyed or retired (candidates:
the removal path that clears references, the busy/target word on the turret body, or the fire
caller re-checking the found unit). Reproduce in the port: kill an enemy that a turret is engaging
and watch the turret keep firing. Then apply the same invalidation.

Search forms before claiming a negative: callers of the unit lookup by id (`func_8004D664`), every
writer of the turret target word, and the entity-removal routine's pointer clearing; check computed
offsets, not only literal ones.

## Acceptance

- Retail proof with file and line for the invalidation, or a documented negative listing all
  addresses and search forms.
- With a turret engaged on an enemy that is then destroyed, no further shot is fired from that
  turret in the same engagement, and it re-acquires a new target normally.
- Regression test drives the production path (turret fires, target dies, frame advances) and fails
  if the invalidation is removed.
