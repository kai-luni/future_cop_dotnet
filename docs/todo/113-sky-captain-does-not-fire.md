## Problem

Sky Captain (the flying boss of the later Precinct Assault missions) never fires in the port, so the
fight is a target that cannot hurt the player.

## Evidence

- Playtest finding: "Sky Captain schiesst nicht?"
- Related open todo **106** covers Sky Captain's second-player credits, so the entity is ported and
  spawns; the missing part is its weapon.
- The port routes entity fire through `src/FutureCop.Game/EnemyWeaponFire.cs` and
  `src/FutureCop.View/LevelEnemyFire.cs`; a boss that never fires can be missing a weapon definition,
  a slot that is never stepped, or a target/attack-key that never becomes valid.
- Retail anchors to check: the Sky Captain spawn record in the enemy spawn table, its weapon slots,
  the attack-name table the boss script selects, and `gFireEntityWeapon` / `gWeaponFireDispatch`
  reachable from its state machine.

## Task

Establish whether retail Sky Captain fires, and through which slot. Then find why the port never
issues a shot for that entity: missing definition, wrong slot index, target never set, or the boss
state never reaching the fire state. Quote the C that selects the weapon and the C that calls it.

Search forms: the entity id in the spawn table and in the mission scripts, every writer of the boss's
attack/state word, the weapon-slot step, and computed offsets into the entity struct.

## Acceptance

- Retail proof with file and line: Sky Captain's weapon, its slot, and the condition that fires it.
- In the port that entity fires at the player on the production path (its own state machine and the
  shared fire code), verified by a test that does not force the fire state from the outside.
- Regression test fails when the weapon link is removed.

## Open

- `gInitHoverEnemy` (func_80032180, gInitHoverEnemy.c:205) initializes the body slot from
  source +0x24; `gInitStrategicDrone` (func_800331CC, gInitStrategicDrone.c:164-165)
  initializes AI slots from +0x58 and +0x68. Their ticks are at gUpdateHoverEnemy.c:371-373
  and gUpdateStrategicDrone.c:231-233. The scene adapter currently initializes none of these
  definitions, and its body scheduler callback is empty.
- The retail descriptors, dispatch and scene-to-projectile wiring still need verification and
  implementation; no production-path shot or regression proof has been demonstrated.
- The added key-zero case from leaf_fifty_b_harness.c compiles, but its test execution was
  blocked by sandbox socket permissions. It is not evidence that the acceptance criteria pass.
