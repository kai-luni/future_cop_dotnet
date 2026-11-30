## Problem

Enemy units and gun turrets fire, and the shots damage the player, but no bolt is
ever drawn. In a mission the player is hit by invisible fire. Retail spawns a
kind-2 projectile with its own model and animates it in flight.

## Evidence

- Retail: `gFireEntityWeapon` (`func_8006ACB0` neighbours) `gFireEntityWeapon.c:414-416`
  routes attack type `0x02` to `gSpawnDirectShot` (`func_800614...`); the projectile is a
  kind-2 entity carrying the model from the attack def `+0x20` aRSL entry and is drawn
  every frame while it flies.
- Shipped data (5 PA missions CONFT/HK/JOKE/OVMP/SLIM): 9 attack defs each; keys
  `1/3/4/6` are types `0x02`/`0x03` and are referenced by 86-90 of 102-119 Csac records
  per mission (types 5 tanks, 9 flyers, 28 multi-turret tanks, 8/36 linked gun props).
  Bolt models are Cobj 12/13/14 and 42-59 depending on mission.
- Port: `EnemyWeaponFire.cs:262-280` drains the fire result into `LevelEnemyFire.Shots`;
  `LevelEnemyFire.Tick` uses it only for `DeliverContacts` (damage). No render consumer:
  `git grep -n "fire.Shots" -- src tools` yields `LevelScene.cs:1291,1293` (Sync/Tick)
  and `tests/.../TurretFireDeliveryTests.cs:84` only. The one projectile draw loop is
  `LevelScene.cs:1789`, which iterates the player's `weapons.Shots`.
- `LevelSceneArmy.cs:78` binds `world.OnSpawnDirectShot = _ => 0`, discarding the slot id.

## Task

1. Carry the spawned direct shot's model (attack def `+0x20` aRSL entry, resolved like
   the player path resolves `ShotDefinition`) into the port's enemy shot record.
2. Draw `LevelEnemyFire.Shots` in the scene entity pass with the same matrix path as the
   player's shots, including the per-frame position update already produced by
   `LevelEnemyFire.Tick`.
3. Keep the existing damage delivery untouched; this is a render-only change.

## Acceptance

- A firing type-9 flyer or type-8 gun prop in a golden/headless scene produces a moving
  bolt model in the draw queue for the whole flight time.
- A regression test fails when the draw pass for enemy shots is removed.
- `TurretFireDeliveryTests` and `TurretDamageTests` stay green; full retail suite green.
