## Problem

A gun turret that fires shows no muzzle flash, and its shot leaves from the hull
pivot instead of the barrel. The turret models carry no animation clip (see
`82`-adjacent note below), so this effect is the only visual feedback a firing
turret has in retail.

## Evidence

- Retail muzzle flash: `gFireEntityWeapon.c:202` (`s7 = s2->unk1B != 0`) and
  `:431-441` `gSpawnTypeAtOwner(owner, s2->unk1B, ...)` (`func_800402DC`), which calls
  `gSpawnObjectFromTable` (`gSpawnTypeAtOwner.c:87-95`). The shipped turret def is
  CONFT.MIS tACT request id 4, key 3, type `0x02`, `W1B = 0xDC`, `W1C = 0x50`,
  aRSL id 4 to Cobj 14.
- Retail muzzle origin: `gFireEntityWeapon.c:191` `gTransformPartVertex(obj + 0x28,
  slot + 0x23)`, i.e. the gun model's part vertex in world space.
- Port: `EnemyWeaponFire.cs:253,258` records `TypeAtOwnerSpawn(Column = 0xDC, Kind = 4)`
  into `env.TypeAtOwnerSpawns` (`EnemyEntities.cs:245`); `git grep -n "TypeAtOwnerSpawns"
  src tests` shows the declaration, the two `Add` sites and test asserts - no renderer
  or spawner consumes it.
- Port origin: `LevelSceneArmy.cs:60` returns the actor position and ignores the part
  argument; `LevelEnemyFire.cs:89-90` adds a flat `+0x400` offset.

## Task

1. Resolve what CONFT column `0xDC`, row 0 is (effect/spawn object) and draw it at the
   muzzle for its retail lifetime.
2. Implement the part-vertex transform (`slot + 0x23`, with the burst part-index toggle
   when slot flags carry `0x20`) instead of the hull pivot plus flat offset.

## Acceptance

- A firing CONFT turret (record 26) shows the muzzle effect at the barrel end, not at
  the base attachment point.
- Regression test fails when the `TypeAtOwnerSpawn` is dropped or the part transform is
  replaced by the actor position again.
- Full retail suite green.

## Open

- Turret gun/base models (CONFT Cobj 20/21) have no `AnmD` chunk, so there is no firing
  animation clip to port; `gUpdatePropTick.c:293-296` is a no-op for them. Do not add a
  synthetic clip.
- Related but separate: entry `77` covers the `+0xC` opcodes `0x29..0x2D` (target class
  and steering only), entry `81` covers drawing the bolt itself.
