## Problem

A linked turret published into the army attack world hands the fire path the fixed spawn
direction `(0x10000, 0, 0)` as its facing, not the direction the turret currently points.

## Evidence

- `src/FutureCop.Game/CsacUnitSpawner.cs:445-450` (`SyncAttackOwner`) writes the spawn direction.
- Retail reads the turret's forward matrix row at `+0x44` in the fire angle check
  (`gFireEntityWeapon.c:302-303`), and `gUpdatePropTick` rebuilds that matrix every tick.
- The shipped CONFT type-8 slot flags are `0x4246`, so the angle check is active for these turrets.
- Found by the independent review of PR #32 (`fc-opus-expert`), finding 1.
- Latent today: turret shots do not reach a target yet (`src/FutureCop.View/LevelSceneArmy.cs:77`),
  so nothing visible changes; the first working turret shot would be aimed against `+X`.

## Task

Publish `TurretPose.W[6..8]` as the turret's facing in `SyncAttackOwner` instead of the constant
spawn direction, keeping the existing owner/aim-vector publication unchanged.

## Acceptance

- A regression asserts one real fire decision for a turret whose pose was turned away from `+X`,
  and fails when the facing is published as the spawn direction again.
- Full Retail suite green.
