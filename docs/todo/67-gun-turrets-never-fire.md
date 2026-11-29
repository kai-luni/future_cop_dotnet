## Problem

Gun turrets acquire a target and aim, but never fire. No projectile or beam ever leaves a turret in
the playtest of PR #32 (Precinct Assault, one player, Sky Captain).

## Evidence

- `src/FutureCop.View/LevelSceneArmy.cs:74-76` installs `world.OnSpawnDirectShot = _ => 0` and
  `world.OnPlaySound = (_, _, _, _) => { };` with the comment that the requests stay observable
  through `ArmyShots`/`ArmySounds`. Nothing in the scene consumes `ArmyShots`, so the requests are
  dropped instead of becoming shots.
- The enemy-fire path does deliver: `src/FutureCop.View/LevelEnemyFire.cs:92` sets
  `World.OnSpawnDirectShot = _ => 1` and `:212` turns the requests into real projectiles.
- Retail: the linked-prop tick runs the same scheduler step (`0x8002CC84-94`, fire argument
  confirmed at `0x8002CC7C-80`) and `gFireEntityWeapon` fires from the turret's forward matrix row
  at `+0x44`; the reviewer of PR #32 named the missing delivery as the reason turret fire is latent.
- Observed by Kai in the playtest of PR #32.

## Task

Deliver the linked-turret shot requests through the existing projectile path (`ArmyShots` →
scene projectile spawn, as `LevelEnemyFire` does), with the turret's live facing as the fire
direction. Port only what the original does; do not invent a muzzle position where the port still
uses the entity origin.

## Acceptance

- A turret with an acquired target spawns a shot through the production tick; a regression fails
  when the delivery is removed.
- The fired direction follows the turret pose, not the spawn direction.
- Full Retail suite green.
