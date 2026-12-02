## Problem

The player's own turrets damage the player mech. Standing next to a freshly built turret that is
firing at an enemy can cost the player health, so the shot is credited to the wrong side.

## Status

NOT_A_DEFECT — the original game lets a friendly turret's shot damage the player mech, so the port
keeps that behaviour (decision 2026-12-01: stay close to the original for every todo). The invented
turret-only veto was removed.

## Evidence

- Playtest: an own turret can damage the player mech in Precinct Assault. The direct-shot
  collision path in the retail executable does not treat an overlapping shot as harmless
  based on which side fired it.
- CONFT.MIS tACT offsets `0x182770` (own turret, record 26) and `0x182188` (enemy turret,
  record 18) both have flags `0x148` and an attack descriptor with key 3 and flags `0x4246`.
  Key 3 is attack type 2 (`0x17A72C`). The side differs in the team byte and target class
  value, not in the shot's collision flags.
- `gSpawnDirectShot.c:73` names its first request word `args.flags`, but it is the **record
  ID**: `ent->unk14 | 0x8000` becomes live `+0x14` (`0x801A` and `0x8012` respectively).
  The separate word at request `+0x14` becomes live collision flags at `+0x24`
  (`gInitEntityBase.c:119,133–135`). `gFireEntityWeapon.c:193–199,414–416`,
  `gSpawnDirectShot.c:85–87` and `gProjectileInit.c:181,239` produce `0x0084030B`
  for both shots at spawn. Only the shooter's live flag bit `0x100` is promoted here.
- `gInitPlayerUnit.c:204` sets player bits `0x40000000` and `0x200` and clears `0x40`.
  `gProcessCellCollisionPairs.c:48–52` / `gProcessAdjacentCellCollisionPairs.c:53–57`
  OR the two live flag words. In `gTestEntityPairCollision.c:73–90`, both bits of
  `0x40000040` are needed to record a player contact candidate. Neither turret shot
  supplies `0x40`, so neither goes to `gCheckPlayerContactHits.c:123–132` /
  `gResolvePlayerContactHit.c:98`. This mask does **not** disable ordinary part collision:
  `gTestEntityPairCollision.c:91–100` still sends message 11 on a part hit.
- `gHandleDirectShotProjectile.c:127–143` rejects matching owner records, checks the
  indirect owner for types `0x12` and `0x15`, and compares kind only for two type-2
  projectiles. Player message 10 only excludes linked entities
  (`gHandlePlayerEntityMsg.c:88–93`). Message 11 forwards to the damage handler
  (`:117–119`), whose `0x40` veto does not match these shots
  (`gHandlePlayerHitMessage.c:82–95`). The packed source lookup
  (`gApplyPlayerHitDamage.c:82–96`, `& 0x3FFFFFFF`, live `+0x8C`) follows damage
  and is not an eligibility check.
- `gStepProjectileMotion.c:182` checks teams for kind-15 motion;
  `gHandleProjectileMsg.c:190` filters a forwarded message 9 by its linked payload.
  Neither filter is on the kind-2 player contact path.
- Compared the checked-in disassembly to the U.S. retail executable bytes for the spawn
  packing (`0x8005F754–0x8005F780`, `0x8005FDFC–0x8005FE20`,
  `0x8005E4D0–0x8005E550`), base-init ID and flag copies
  (`0x8002A688–0x8002A730`), projectile flag tail (`0x80035B44–0x80035B60`),
  pair ORs (`0x80062430–0x80062450`, `0x80062544–0x8006255C`), bucket
  mask (`0x80062238–0x80062258`), player init flags (`0x80057BE4–0x80057C00`),
  projectile message 10 (`0x800366BC–0x8003673C`), message-11 flag veto
  (`0x8005853C–0x80058554`), the two damage calls (`0x8005858C`, `0x800521C8`), and
  the post-damage source handling (`0x80058398–0x800583FC`).

## Task

Find the retail check that keeps a turret's own projectiles from hitting the side that built it
(candidate places: the projectile/beam collision test, the team word of the spawning unit, or a
`source` comparison in the caller of `gApplyPlayerHitDamage`). Reproduce the mis-attribution in the
port first, then apply the same gate.

Use these search forms before claiming a negative: grep for `func_80058378` callers, for the packed
`source` masking (`& 0x3FFFFFFF`, `+0x8C`), for the turret's team/owner word, and for computed
offsets (`addiu`/`lui`+`addu`) instead of the literal offset only.

## Parity audit

- **.NET vs PS1 — not a defect for CONFT kind-2 direct shots.** Retail checks owner identity and contact in `gHandleDirectShotProjectile.c:127-163` and applies player damage via `gHandlePlayerHitMessage.c:82-95`; the retail byte trace above finds no turret-specific team veto. The scene tests reach the same direct-shot outcome for friendly and enemy turrets. This does not decide the rules of another projectile kind or damage attribution after contact.
- **Resolution.** Keep the current collision rules; discard the proposed friendly-turret veto and the obsolete “no damage” acceptance when closing this entry.
- **Reuse.** `model-part-contact.vectors` is useful for contact eligibility only. Keep the three established `TurretTargetingTests` production regressions listed below rather than importing a generic team filter from the kind-15 path.
- **New tests.** None for the reported kind-2 overlap: the existing test already caught the veto mutation. If a repeatable PS1 playtest disagrees, record the map, weapon kind, shooter and hit geometry before adding a separate family-specific test.

## Acceptance

- Retail-side proof with file and line for the gate that decides whose shot may hit the player, or a
  documented negative with every address and search form tried.
- With an own turret firing beside the walker for a full enemy wave, the player's health word stays
  unchanged; an enemy turret still damages the player.
- Regression test drives the production path (turret fires, projectile resolves) and fails if the
  gate is removed.

## Open

- The first acceptance line is met: the negative is documented above with every address and search
  form tried. The second and third lines are obsolete — they assume a rule the original does not have.
- The port now lets an overlapping friendly direct shot take the same message-11 path as an enemy
  shot. The production-frame tests are
  `OwnTurretDirectShotHitsTheWalkerInItsLineOfFire`,
  `EnemyTurretFiringAtTheWalkerStillDamagesThePlayer`, and
  `OwnArmyTankDirectShotUsesTheSamePlayerContactRule`. Restoring the turret-only veto
  makes the first test fail after the turret fires, so the tests pin the retail behaviour.
- This is a static retail trace checked against the U.S. executable bytes, not a PS1 playtest.
- Reopen only if a retail playtest shows the mech surviving an own turret burst: then the difference
  would have to come from a collision or projectile family not covered by this trace.
