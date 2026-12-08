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
code accepts. The player-pair audit finding was closed in the `task/eight-1208-183-player` worktree
(player-pair commit below); the todo file is kept for the remaining notes in Open.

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
- Player-pair commit: `LevelScene` hands `LevelEnemyFire` the walker's instance coordinate
  (`CollisionCoord.FromModel` on the body model at `MechBody.InstanceFrame` with `MechBody.Basis`:
  obj+0x5C and the part pose; then radius/height/width from the frame record,
  `gSetModelFrame.c:98-104`), and the player branch of `DeliverContacts` runs `ReachesPartTest` and a
  non-zero `PartHitMask` against the bolt model's box like the entity branch. The fixed `0x400` shot
  box is gone.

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
- Player pair (retail binary, `obj/todo183-player/` in the player worktree): `retail_harness.c` +
  `run_retail_probe.sh` map the SLUS text (`sha256 892f8482...`) at 0x70010000 under qemu-mipsel
  (qemu-user cannot map above 0x7FFFFFFF; only `lui` immediates 0x8009-0x800B are rewritten, bit-mask
  constants such as `lui s5,0x8000` at 0x80061FA8 stay) and enter `func_800623FC` on the retail
  machine code; obj+0x5C comes from the retail `gGteLoadMatrix` (0x80010750) and
  `gGteTransformVerticesWide` (0x80010234); only COP2 is emulated. Inputs (`extract/`): the walker's
  instance (model 15, basis, position, `InstanceFrame`, frame record) and the bolt's model box at its
  flight position, from the delivered port's run of the record-26 tank and turret fixtures.
  - Retail chain confirmed against the C: pair gate `andi 0x2200` (gProcessCellCollisionPairs.c:49,
    0x80062450); coarse gate on +0x5C/+0x68/+0x6C/+0x6E (gTestEntityPairCollision.c:45-94,
    0x80062100-0x8006231C); `flags & 0x200` (:75, 0x80062238); part test (:91-95, jal 0x80061CAC at
    0x80062324); message 11 (:98-100). Decomp slip: the candidate bucket is D_800B8DC0 (`lui v0,0x800b`
    at 0x8006229C), not D_800A8DC0; the pair never reaches it (needs flags 0x40000040).
  - Both models carry bit 27 (walker 0x8A010173, bolts 12/14 0x08010001), so the pair takes the
    case-3 path of gTestPartPairHit (80061CAC.c:126-162); mask 0x80008000 on every accepted sample.
  - Base production inputs (`retail_stdout_v1.txt`): the retail accepts the bolt one frame before
    the port's `0x400` coarse gate in six of seven sampled fixtures (tank+0x2000 121 vs 122,
    +0x3000 124 vs 125, +0x4000 126 vs 127, +0x6000 131 vs 132; turret26+0x4000 51 vs 52, +0x6000 56
    vs 57; turret26+0x3000 both 49) and one frame after it at the tail.
  - Delivered inputs (`retail_stdout_v2.txt`): every in-flight position of the consuming bolt is
    rejected by the retail chain and its contact position is accepted (mask 0x80008000) in all six
    sampled fixtures; the port's first contact frame equals the retail's first accepted frame in all
    seven (121, 124, 126, 131 and 49, 51, 56). The port's obj+0x5C equals the retail GTE result on
    every sample; a frame-record radius/height/width variant changes no decision.
  - Not covered: tank+0x400/+0x1000/+0x2000 and turret26+0x400/+0x1000/+0x2000 consume the bolt on
    its spawn frame (no in-flight sample exists); their frames did not change except tank+0x2000
    (122 -> 121, retail accepts 121 in the v1 run).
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
- Player-pair commit, bolt-flight fixtures (`EnemyBoltAndMuzzleTests.SpawnTurretScene`,
  `LineQuadGeometryTests`, `MuzzleEffectGeometryTests.SpawnTurretScene`,
  `PositionalWorldSoundTests.TurretFirePlaysTheFireSoundPositionallyAtTheShooter`): the walker stood
  on the turret's base. With the retail pair test the turret's first bolt (its model box extends
  4480 units back along the flight) overlaps the walker's frame record on its spawn frame, so the
  bolt was consumed before any flight and the helpers returned the drone's later shot. The walker now
  stands 0x2000 beside the turret; every assertion of those five tests is unchanged.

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
- Player pair (player-pair commit): a bolt that passes the coarse gate beside every walker part
  leaves health untouched
  (`TurretTargetingTests.OwnTankShotThatPassesTheCoarseGateBesideTheWalkerPartsLeavesThePlayerUntouched`,
  walker 0xBB8 beside the firing line; the test proves the coarse gate was reached) and a bolt inside
  a walker part damages on the retail's first accepted frame
  (`OwnTankShotInsideAWalkerPartDamagesThePlayerOnTheRetailsFirstAcceptedFrame`, frame 121). — Met;
  mutations: part gate removed -> 1 red; `0x400` box restored -> 3 red (both tests and
  `TurretLifecycleTests.LethalPlayerFireRetiresGunAndShellAndRebuildsAfterThePausedTimer`); scene back
  on `CoordOf` -> 1 red. Full retail suite at the player-pair commit: 4556 passed, 0 failed, 0 skipped.

## Open

- **Player pair of the enemy-shot contact pass: closed** by the player-pair commit (evidence above).
  Limits of that evidence: the walker's basis, position and frame fed to the retail chain are the
  port's (no original run of the scenario exists), the pair is entered directly at `func_800623FC`
  (the grid sweep `gSweepCollisionGridPairs` and the player's own message-11 handler are outside the
  probe), and the six spawn-frame fixtures have no in-flight sample.
- **Frame-record radius/height/width of other model instances.** `CollisionCoord.FromModel` binds the
  frame-0 triple for every member (`LiveEntity.PairCoord`, the Sky Captain drone, Csac units, linked
  props) while `gSetModelFrame.c:98-104` rewrites it from the current frame record on every frame
  change; the player pair now applies the frame record locally in `LevelScene`. No decision changed
  on the sampled player frames, and the drone side was not re-measured; left open rather than
  changing `FromModel` for every caller here.
- Todo 182 stays open for the unidentified live playtest occurrence; its CONFT scenario now matches.
