## Problem

Player weapons spawn their projectile or beam and nothing else. Retail attaches a
secondary effect object to every shot and to every beam muzzle/impact; the port
parses the column but never spawns anything, so firing looks bare.

## Evidence

- Retail projectile shot: `gWeaponFireDispatch.c:287-297` - if `*(u8 *)(def + 0x1B) != 0`
  it calls `gSpawnTypeAtOwner` with that column and row `1`, attached to the spawned
  projectile when `result != 0`, otherwise through a `t60` block with
  `ptr = state + 0x178 + offset * 76`, `a = 0`, `b = 0x64` on the firing arm.
- Retail beam: `gBeamPartUpdate.c:424-438` spawns an impact effect (`s3->unk1A`,
  `unk49 = 5`, `unk00 = 0x800`) and a muzzle effect (`s1->unk15` or `s3->unk1B`,
  `unk49 = 0x60`, `unk44 = instance` of the firing arm).
- Shipped data: in all 5 PA missions the secondary column is non-zero in 130 of 150
  weapon-def halves, including every projectile weapon in the boot loadout
  (ids `0x10`, `0x20`).
- Port: `src/FutureCop.Game/WeaponCatalog.cs:251` parses `s[0x1B]` into
  `ShotDefinition.SecondaryColumn`; `git grep -n "SecondaryColumn" -- src tools tests`
  finds only the declaration (`:38`), that parse (`:251`) and test literals. No consumer,
  and `src/FutureCop.View/LevelWeapons.cs:199-296` (projectiles) plus `:308-333` (beams)
  call no spawn function.

## Task

1. Resolve what the shipped columns produce (spawn table lookup as in
   `gSpawnTypeAtOwner`) for the PA weapon defs.
2. Spawn and draw the secondary object on projectile shots, anchored to the shot or to
   the firing arm as retail does.
3. Spawn the beam muzzle and impact effects in the beam path.

## Acceptance

- Firing a shipped PA weapon with a non-zero `SecondaryColumn` produces a visible effect
  at the muzzle, and a beam produces both muzzle and impact effects.
- Regression test fails if the spawn is removed; full retail suite green.

## Open

- Do not confuse this with `EnemyEntities.W1B` (`EnemyEntities.cs:45`), which is byte
  `+0x1B` of the *attack* def - a different record that is not a consumer of
  `SecondaryColumn`. A grep for `0x1B` alone will report a false consumer.
