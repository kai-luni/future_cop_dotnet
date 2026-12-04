## Problem

Weapon slot 2 (registry id `0x10`) fires and draws a projectile, but never lands a
hit: neither the Csac tanks and outposts it is aimed at nor the Sky Captain show any
reaction. Slot 2 is the slot the menu fills for every player
(`MenuFlow.cs` default loadout `0x00, 0x10, 0x20`), so the report is about the second
weapon of the default loadout, not an exotic pick.

## Evidence

- Shipped record of id `0x10` is at `0x17BE54` in `PA/CONFT.MIS`
  (`tACT` payload type `0x63`, section `0x1B`). Both halves are verified from the raw
  bytes:
  - a half `@0x17BE58`: action `0x03`, flags `0x01`, damage word `+0x0E` = **0**,
    obj word `+0x0C` = `0x19` (Cobj 25), arc `+0x16` = `8192`, secondary column
    `+0x1B` = `0x4F`, sound `+0x1C` = `0x2D`.
  - b half `@0x17BE78`: action `0x12`, damage word `+0x0E` = **0**, same obj word,
    arc and secondary column, sound `0x2F`.
- Retail routes both halves through the same branch: `gWeaponFireDispatch.c:183-232`
  (`case 2/3/0x12/0x13/0x15`) calls `gSpawnDirectShot(def + 0x0C, …, t1, s4, action, …)`
  with `t1 = *(u8**)(state + 0x6C)` — the locked target block — and
  `t2 = *(u8*)(def + 0x1B)`, the secondary column.
- The port spawns those halves as a straight ray along the walker facing:
  `src/FutureCop.View/LevelWeapons.cs:369-386` builds
  `new Shot(half, model, muzzle.X, …, direction: Facing(body))`, and
  `LevelWeapons.cs:377-380` states in the comment that the trajectory rules stay
  unported "until their target/lead state is ported". `LevelWeapons.cs:313-315`
  remaps action `2` to `1` for the same reason.
- Damage is read from the same zero word: `LevelWeapons.cs:620-623` and `:696-698`
  pass `shot.Definition.DamageWord << 4` as the radial blast strength, which is `0`
  for both halves of id `0x10`.
- The secondary column is spawned but carries no damage argument:
  `LevelWeapons.cs:390-393` calls `SpawnEffect(0x4F, …, paramWord: 0, …)`.

## Task

1. Port the target/lead state the direct-shot branch reads at `state + 0x6C` so
   actions `2/3/0x12/0x13/0x15` fly at the locked target instead of along the raw
   facing axis (`gSolveLeadDirection`, `gWeaponFireDispatch.c:189-205`).
2. Decide from the C whether id `0x10` carries its damage in the projectile impact or
   in the `0x4F` secondary spawn (`gHandleDirectShotProjectile.c` applies
   `self->pos, amount, self->strength << 8`, with `amount` from
   `gSpawnDirectShot.c:106` `args.unk4C = obj->unk0E` and
   `gProjectileInit.c:180` `self->unk20 = data->unk4C`), and wire that path so a
   rocket hit has an effect.
3. Cover the whole family: a test per action byte `3` and `0x12` that a hit reduces the
   target's state through the production shot path.

## Acceptance

- Firing slot 2 at a Csac tank, an outpost and the Sky Captain through
  `tools/FcMainMenu` produces a visible hit reaction.
- Regression test drives the production `LevelWeapons` path (not a hand-built
  `ProjectileContact`) and fails when the aim or the damage word is reverted.
- Full retail suite green.

## Open

- The identification "slot 2 = the rocket" comes from the action family, not a name: the
  record carries none. Id `0x10` is the only default-loadout pick whose halves use the
  direct-shot actions `3`/`0x12` (`0x00` is the beam, `0x20` uses the lob actions
  `4`/`0x14`). Confirm against the loadout art before closing.
- Whether the zero damage word is retail-faithful (i.e. the rocket only ever damages
  through its `0x4F` spawn) is not settled: `gHandleDirectShotProjectile.c` was read
  only for the `amount > 0` gate, not for the spawn-table tail that the secondary
  column starts.
- `LockedTarget`/`CycleTarget` are wired in the port, but no test proves the lock ever
  becomes non-null in the menu level.
