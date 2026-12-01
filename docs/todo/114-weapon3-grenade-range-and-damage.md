## Problem

Weapon slot 3 of the default loadout (the grenade-like weapon) throws its projectile far past the
target and it never damages anything, so the weapon is useless in the port.

## Evidence

- Playtest finding: "guck dir mal waffe 3 an (standardaufwahl), das sind irgendwie granaten oder so,
  die fliegen aber einfach sehr weit weg und mache nie schaden".
- Weapons resolve their shots through `src/FutureCop.View/LevelWeapons.cs` and the fire dispatch in
  `src/FutureCop.Game/EnemyWeaponFire.cs` / the player shot path; a grenade that flies too far points
  at the launch speed/lifetime pair or the ground/contact test, and "never damages" points at the
  contact handler not being reached at all.
- Retail anchors: the weapon definition record for that slot (speed, lifetime, gravity, kind), the
  projectile step (`gStepProjectileMotion.c`), and the contact/damage resolution for its kind.

## Task

Identify the slot-3 definition in the retail table and port its speed, lifetime and gravity exactly,
then check the contact path for its projectile kind. Decide which of the two defects is real: a wrong
launch parameter, a missing ground/entity test, or a projectile kind that never reaches the damage
handler.

Search forms: the weapon id in the player loadout table and in the pad scripts that equip it, the
kind value in the spawn table, every writer of the projectile's speed/lifetime fields, and computed
offsets rather than the literal offset alone.

## Acceptance

- Retail proof with file and line for the slot-3 parameters and for the code that resolves its
  impact into damage.
- In the port the projectile travels the same distance for the same launch and, on impact with an
  enemy, removes the same amount of health as in the C.
- Regression test drives the production fire path (launch, travel, impact) and fails if the speed,
  the lifetime or the impact handling is removed or changed back.

## Open

- The current lob path omits the launch-position height adjustment in
  `gSpawnLobShot.c:110-113`; identify the corresponding owner model field and prove its value
  before implementing it. The unsupported minimum-distance assertion was removed; replace it with
  C-backed launch height, apex and impact checks once the field and retail trajectory are established.
- Verify the retail descriptor words and damage along the production path against the C, and run
  the complete retail suite. The current impact-only blast differs from the per-frame message-6
  behavior documented in `LevelWeapons.AdvanceKind15`.
