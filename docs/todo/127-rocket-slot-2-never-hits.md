IN_PROGRESS (task/1205-127)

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

## Implementation

- `LevelWeapons.TryFireSlot` (actions `1/2/3/0x12/0x13/0x15`) now aims a direct shot the way
  `gWeaponFireDispatch.c:141-151, :170-176` does: `posB` is the locked target's `+0x5C` centre,
  else `posA + owner axis`, and the launch vector is `normalize(posB - posA)`. The spawn passes
  the lock for every action but `1` (`t1`, `:205-212`), so `Shot` starts with `unkE0 = 1`
  (`gSpawnDirectShot.c:108-109`, `gProjectileInit.c:187`).
- `Shot.Tick` ports the pursuit block of `gGuidedProjectileUpdate.c:470-513` for states 1 and 3:
  the aim point is the spawn target `unkC4`'s `+0x5C`, re-read every tick; without a live target
  (`p1 = 0`, `:471-472`) the state drops to 0. Within the step the shot snaps onto the aim
  direction (`:488-497`, stops pursuing closer than 8), otherwise it eases a quarter toward it,
  lifts the residual by `0x2000` and re-normalises (`:501-509`). `LevelScene.EntityAimPoint`
  supplies that `+0x5C` for the block the lock held at the shot, whichever entity the player
  control's `+0x6C` handle names later.
- `SpawnedCsacUnit.CollisionCoordOf` takes the transformed frame centre for a standing unit too
  (identity basis): `gInitObjectFromDef.c:398` and `gTickActor.c:378-379` are the generic actor
  writers of `+0x5C` and do not depend on a mover. With the origin-only bounds of a standing unit
  the pursued shot misses the turret base (`TurretDamageTests`, `TurretLifecycleTests` and the
  pursuit rows of `RocketSlotHitTests` fail when the `IsMobile` gate is restored).
- Damage: no production change was needed. The hit is the message-11 contact, and
  `gApplyEntityBaseDamage.c:87-88` takes the amount from the projectile's `+0x1A`, which
  `gSpawnDirectShot.c:101` fills from def `+0x0C` = 25 (`ProjectileContact.Word1A` already
  carries it). The message-4 burst is off for this weapon: the dispatch passes `a9 = 0`
  (`gWeaponFireDispatch.c:230-232`), which `gSpawnDirectShot.c:83` stores as the strength word
  `+0xD8`, so the `strength > 0` gate of `gHandleDirectShotProjectile.c:164` fails. The zero
  damage word def `+0x0E` is retail-faithful; the `0x4F` of def `+0x1B` is the
  `gSpawnTypeAtOwner` effect column of `:279-286` and carries no damage.

## Open

- The identification "slot 2 = the rocket" still comes from the action family, not a name; confirm
  against the loadout art before closing.
- Personal playtest through `tools/FcMainMenu` (Csac tank, outpost, Sky Captain) is still
  required for the acceptance; it has not been done.
- `gSolveLeadDirection` (action `2`, `:198-205`) stays unported: `TryFireSlot` still maps action
  `2` to `1`. The retail remap at `:178-180` only applies without a lock.
- The target-velocity lead of `gGuidedProjectileUpdate.c:475-477` (serial newer than the shot's)
  and the "target complete" drop of `:478-486` (`+0x324` halfword of a type 1 / 0x12 target) are
  not ported; neither is reached by a lock on an existing unit.
- The lock is proven non-null in the menu level by `LockedRocketHitReducesTurretHealth`
  (`LockedEntity` is the spawned turret of record 21); `CycleTarget` is still untested.
- Mutation proof of the regression: reverting the aim to the facing axis fails both rows of
  `LockedRocketHitReducesTurretHealth`; zeroing the `ProjectileContact` amount word
  (`LevelScene.cs`, `shot.Definition.ObjWord00`) fails all six rows; not wiring `PursuitTarget`
  in `TryFireSlot`, or dropping the quarter ease in `Shot.Tick`, fails both rows of
  `PursuitTurnsShotOntoTargetMovedAfterLaunch`. A standing turret is reached by the launch vector
  alone, so only the moved-target rows prove the pursuit block.
- PR #51 (head `c4d0a75`) reworks the beam end of `LevelWeapons` and adds `LockedOrigin` next to
  `LockedEntity`, where this change adds `EntityAimPoint`: the two branches touch the same
  declaration block and need a manual merge. Neither branch was merged or modified here.
- A neutral outpost is never locked, in retail as in the port: the record flags of every outpost
  of this mission carry bit 0, which `gFindNearestOpposingEntity` rejects (`unk24 & 0x20005`).
  The outpost regression therefore fires along the facing axis. It observes 50 health lost per
  hit: the outpost and its child part both take message 11 and the child forwards it to its
  parent (`8002C584.c:86-87`). Retail's pair loop offers the projectile to every overlapping pair
  too (`gProcessCellCollisionPairs`), but the grid bucketing of `80062614.c` is not modelled, so
  the double amount is not confirmed against retail.
