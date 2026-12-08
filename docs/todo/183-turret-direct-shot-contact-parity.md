## Problem

In the CONFT record-26 → Sky Captain scenario of todo 182, the port damaged the drone on a bolt
trajectory that the original pair code rejects. Two divergences combined:

1. **Aim point.** The type-2 fire path aims at the target's `obj+0x5C`; the port published the body
   position `obj+0x50` there, so the bolt flew about 2600–2900 units above the drone's pair centre.
2. **Contact gate.** `LevelEnemyFire` accepted an enemy-shot contact on the coarse pair gate alone,
   with a fixed `0x400/0x400/0x400` bolt box; the original then runs the two-sided part test with
   the bolt model's own 3DBB box.

## Status

DELIVERED on `task/eight-1208-183` (commits `d38c232` aim, then the contact commit below). The
port's first contact frame on the unadjusted trajectory now equals the first frame the original pair
code accepts. One audit finding remains open (below); the todo file is kept for it.

- `d38c232`: `SyncArmySkyCaptainCandidate` publishes `SkyCaptainTarget.PairCoord` as the candidate's
  `Vec5C` and keeps `Position` at the body position (`gFireEntityWeapon.c:241-256`,
  `gUpdateHoverEnemy.c:381-384`). Regression: `TurretSkyCaptainDamageTests.OwnTurretAimsItsDirectShotAtTheSkyCaptainPairCentre`.
  The six turret-26 tests are isolated or attributed (ambient spawns gated to record 26, the muzzle
  compared with the pose at the fire tick, the bolt flight test follows a bolt that contacts).
  Measured at `d38c232` alone: 4491 passed, 0 failed.
- Contact commit: `LevelEnemyFire.AdvanceShots` builds the bolt coordinate from the bolt model's 3DBB
  at the shot position with the flight basis (`CollisionCoord.FromModel` + `ShotMotion.FlightBasis`,
  the construction `LevelScene.DeliverShotContacts` already uses), resolved through the new
  `ResolveModel` hook (`LevelScene` passes `ModelById`; an unresolved model pairs as radius 0, the
  null-model branch of func_80013AF0). `DeliverContacts` requires a non-zero
  `EntityPairCollision.PartHitMask` after `ReachesPartTest` for entity targets
  (`gTestEntityPairCollision.c:91-95`).

## Evidence

- Matched original run (QEMU, unchanged PS1 units at `76bbd148`, `obj/todo182-qemu/` in the task
  worktree, `run_probe.sh`; inputs regenerated from the delivered port by `extract/`, scenario and
  loop of `OwnTurretDirectShotDamagesTheSkyCaptainItTargets`, `inputs_provenance.txt`):
  - Port: `NET_HIT_FRAME=176`, 750 → 650; `PRE_HIT_FRAME=175` is the bolt's last in-flight position.
  - Original, unadjusted trajectory: frame 175 passes the coarse gate with part mask 0 and exchanges
    no message 11 (probe case F, hp 750); frames 176–184 `partMask=0x80004000`, message 11, 750 → 650
    (`+0x24 = 0x02092348`); frames 185–190 pass the coarse gate with mask 0 (hp stays 750); from 191
    the coarse gate fails. `ALL_CASES_PASS`, COP2 traps 6400.
  - Port and original therefore agree on every sampled frame: reject 175, accept from 176.
- Mutations (full retail suite, `FC_REQUIRE_RETAIL=1`): aim reverted (`Vec5C = body Pos`) → 3 red
  (the three `TurretSkyCaptainDamageTests`); part test reverted → 3 red
  (`OwnTurretShotThatPassesTheCoarseGateBetweenTheDronePartsDoesNotDamageIt`,
  `OwnTurretDirectShotDamagesTheSkyCaptainItTargets`, and the existing
  `TurretLifecycleTests.LethalProjectileHitRunsTheGunRetireScriptOnceAndNoScriptForTheShell`).
- Drone's attack-world view (`LevelSceneSkyCaptain.cs`, `Vec5C = o.Pos`): not changed. Its LOS
  endpoint is the same `+0x5C` word in the original, but the drone's own slots and search were not
  exercised against the original here, so there is no evidence either way.

## Tests repaired with the contact change (not weakened)

- `MovingCollisionCenterTests.EnemyDirectShotAgainstTheFlyerIsDecidedByTheTransformedCenter`: the
  old shot sat on the coarse sphere's edge, above every flyer part, a position the original rejects
  (model-less shot, `gTestPartPairHit` mode 1). The shot now sits in the upper part of the height
  slab (`(Height + shot height) << 4`), which passes for the transformed centre, fails for the origin
  record and is inside the flyer's single part box; a part-mask assertion was added.
- `TurretTargetingTests.OwnArmyTankDirectShotUsesTheSamePlayerContactRule` (red with the part
  gate): in the old arrangement the tank's slot never held the parked enemy (the map ray from the
  tank's `+0x5C` to the enemy's `+0x5C`, `gFindTargetEntity.c:157`, is blocked 0x8000 along +X) and
  only fired at the free-roaming drone late (target 287, frame 2662, measured with base
  production). With the part gate the drone's own bolt, which the coarse gate alone used to consume
  on an entity one frame earlier, reaches the walker first (frame 2022, 25 damage) and ends the loop
  before the tank fires. The parked enemy now stands 0x8000 along +Z, where the world's own probe
  shows the ray clear at ground level (eight directions, three ranges); the tank holds that enemy
  (asserted), fires at frame 121 and the walker takes the slot's 50 once. The shooter stays the
  tank; all three original assertions are kept.

## Acceptance

- Candidate `Vec5C` = pair centre, bolt line through it, 750 → 650, first port contact frame (176)
  equal to the first original-accepted frame; red when the aim or the part test is reverted. — Met
  (`OwnTurretAimsItsDirectShotAtTheSkyCaptainPairCentre`, `OwnTurretDirectShotDamagesTheSkyCaptainItTargets`
  pins frames 175/176 from the probe).
- Production rejection control (coarse pass, part miss) and the grounded-corpse control. — Met
  (`OwnTurretShotThatPassesTheCoarseGateBetweenTheDronePartsDoesNotDamageIt`, drone 3000 units beside
  the forward row; `OwnTurretShotInFlightDoesNotDamageAGroundedCorpse`).
- Turret damage on the player walker, the player-hit tests and the six turret-26 tests pass; full
  retail suite green at the delivery SHA. — Met: 4492 passed, 0 failed, 0 skipped.

## Open

- **Player pair of the enemy-shot contact pass (audit, no change).** The original runs the same
  coarse gate and `gTestPartPairHit` for the player pair; the walker's model carries collision parts,
  so the part test there needs the walker's animated part pose, which `LevelEnemyFire` does not
  receive (`LevelScene` hands it `CoordOf`, a box without a pose). The player branch therefore keeps
  its previous `0x400` shot box and coarse-only gate. Measured side effect of the model box alone:
  the drone's model-44 shot at the walker hits for 25 with the model box where the `0x400` box
  missed; without the walker's part test neither input can be checked against the original. With
  the player branch on its `0x400` box, the part gate still changes which bolts reach it: the
  drone's model-44 bolt that the base consumed on an entity at frame 2021 now passes that part miss
  and hits the walker at frame 2022 for 25 (measured, `TurretTargetingTests` tank fixture). Needs a
  probe with the walker's pose (as for the drone) before any change.
- Todo 182 stays open for the unidentified live playtest occurrence; its CONFT scenario now matches.
