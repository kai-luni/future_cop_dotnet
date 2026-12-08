## Problem

In the CONFT record-26 → Sky Captain scenario of todo 182, the port damages the drone on a bolt
trajectory that the original pair code rejects. Two port divergences combine:

1. **Aim point.** The type-2 fire path aims at the target's `obj+0x5C`, but the port publishes the
   drone's body position `obj+0x50` as that word, so the bolt flies about 2600–2900 units above the
   drone's pair centre.
2. **Contact gate.** `LevelEnemyFire` accepts an enemy-shot contact on the coarse pair gate alone
   (`EntityPairCollision.ReachesPartTest`) with a fixed `0x400/0x400/0x400` bolt box. The original
   also runs the two-sided part test (`gTestPartPairHit`) with the bolt model's own 3DBB box.

The two hide each other: with the wrong aim the coarse-only gate still accepts (frame 21), so the
port ends 750 → 650 where the original stays at 750.

## Evidence

- Original aim: `gFireEntityWeapon.c:241-256` (type 2 → `gSolveLeadDirection(pos, vec, …, s1 + 0x5C,
  s1 + 0x78, s1->unk84)`); the target search's line-of-sight ray also ends at `+0x5C`
  (`gFindTargetEntity.c:157`). The drone's `+0x5C` is written last in every drone tick:
  `gUpdateStrategicDrone.c:233` → `gUpdateHoverEnemy.c:381-384`
  (`gGteTransformVerticesWide(f70 frame centre, o + 0x5C)`), which the port already computes as
  `SkyCaptainTarget.PairCoord` (`LevelSceneSkyCaptain.cs`, `PairCoord` getter).
- Port aim: `LevelSceneArmy.SyncArmySkyCaptainCandidate` (`src/FutureCop.View/LevelSceneArmy.cs:179-185`)
  copies `drone.Body.Pos` into both `Position` and `Vec5C`; `EnemyWeaponFire` type 2
  (`src/FutureCop.Game/EnemyWeaponFire.cs:112-118`) and `LinkedTurretPlacement` (`:373-383`) read `Vec5C`.
- Port contact: `src/FutureCop.View/LevelEnemyFire.cs` (`shotCoord = new CollisionCoord(…, 0x400,
  0x400, 0x400)`; `DeliverContacts` gates the player and every entity with `ReachesPartTest` only).
  The player-weapon path already adds `EntityPairCollision.PartHitMask` (`LevelScene.cs`, the
  `hitsBody` check). Original: `gTestEntityPairCollision.c:91-95` (coarse distance, height slab
  `|dy| < (ha + hb) << 4`, then `gTestPartPairHit`). CONFT bolt model 14 3DBB: radius 280 << 4 = 4480,
  `H = 0`, `W = 280`.
- Matched original runs (QEMU, unchanged PS1 units at `76bbd148`, details in todo 182):
  - Current port trajectory (`obj/todo182-qemu/`): port contact frame 21; original rejects frames
    21–39 (frame 21 part mask 0; frames 24–31 height slab, `|dy| = 2912 >= 2896` at frame 27).
  - With an experimental aim fix (candidate `Vec5C = PairCoord`; private copy
    `obj/todo182-qemu-postfix/`, regenerated from the unchanged `TurretSkyCaptainDamageTests`
    positive scenario): port contact frame 175, 750 → 650; the original on the same unadjusted
    trajectory rejects frame 175 (part mask 0) and accepts frames 176–184 (`0x80004000`, message 11,
    750 → 650, `+0x24 = 0x02092348`). The remaining one-frame difference is divergence 2.
- Experimental patch and evidence (private, git-ignored): `obj/todo182-aimfix/aim-fix.patch`
  (production change plus test `OwnTurretAimsItsDirectShotAtTheSkyCaptainPairCentre`). With it,
  the three `TurretSkyCaptainDamageTests` pass; reverting the production line fails the new test on
  both assertions (candidate `Vec5C` (638529, 17791, 832276) instead of the pair centre
  (639248, 15072, 834672); bolt line misses the centre by 4330). The full
  `FutureCop.Assets.Tests` run with the patch (`FC_REQUIRE_RETAIL=1`): 4446 passed, 6 failed,
  0 skipped (`obj/todo182-aimfix/full-assets-with-fix.txt`); unpatched base: the same filtered set passes.
  The six failures are existing turret-26 tests that pin the drone at `unit + (28000, 3000, 19000)`
  with ambient CONFT spawns enabled and take the first shot in the list:
  `TurretFireDeliveryTests.ConftType8Turret26_FireRequestBecomesSceneShot_DirectionFollowsTurretPose`,
  `TurretMuzzlePartTests.ConftTurret26ShotLeavesFromThePartVertexMuzzle_NotTheActorPosition`,
  `EnemyBoltAndMuzzleTests.ConftTurret26MuzzleEffectIsRecordedAtTheBarrelEndAndDrawn`,
  `MuzzleEffectGeometryTests.ConftTurretMuzzleRendersAnAdditiveRingThenRetiresOnSimulationTicks`,
  `PositionalWorldSoundTests.TurretFirePlaysTheFireSoundPositionallyAtTheShooter`,
  `LineQuadGeometryTests.ConftTurret26Bolt_EmitsType7LineQuadInSceneRenderPass`.
  Diagnosis: with the corrected aim, ambient record 28 (605680, 868912) fires at the drone first (tick 1),
  so `Shots[0]` is not turret 26's. A scratch run that only adds
  `spawner.GatePredicate = (slot, _) => slot.Record.Id == 26` fixes five of the six; two tests in
  `EnemyBoltAndMuzzleTests` then fail: `ConftTurret26MuzzleEffectIsRecordedAtTheBarrelEndAndDrawn`
  because turret 26 now fires while still turning (the muzzle is compared with the post-frame pose),
  and the previously passing `ConftTurret26BoltIsCarriedOnTheShotAndDrawnForTheWholeFlight` because
  its bolt now hits the drone and leaves the list (`ShotViews[0]` out of range). These are test assumptions tied to the old aim; they need a
  reviewed update, not weaker asserts.
- Test scenario note: `TurretSkyCaptainDamageTests` pins the drone along the turret's *current*
  forward row every frame. With the corrected aim the turret turns toward the off-axis pair
  centre, so the pinned drone moves with it; the hit then comes only at frame 175. A fixed world
  pin hits at frame 41 (diagnostic, not a test).

## Task

1. Publish the drone's `obj+0x5C` (`SkyCaptainTarget.PairCoord` centre) as the army candidate's
   `Vec5C`, keep `Position` at `obj+0x50`, and update the six turret-26 tests listed above. Each
   update needs evidence: isolate turret 26 or attribute the shot by shooter, compare the muzzle
   with the pose at the fire tick, and handle a bolt that legitimately hits the drone.
   Check whether the drone's own attack-world view (`LevelSceneSkyCaptain.cs`, `Vec5C = o.Pos`,
   commented as a stand-in) needs the same value for its LOS endpoint; change it only with evidence.
2. Bring `LevelEnemyFire` contact parity to `gTestEntityPairCollision.c:91-95`: a bolt coordinate
   from the bolt model's 3DBB (`CollisionCoord.FromModel` with `ShotMotion.FlightBasis`) and the
   two-sided part test (`PartHitMask`) after the coarse gate, for entity targets. Audit the player
   branch separately against the original pair, since the player walker's part data and pose
   source differ.
3. Rerun the todo 182 QEMU probe with inputs regenerated from the delivered port and record
   matching frames.

## Acceptance

- Normal CONFT record 26 → drone 287 through `AdvanceSoloFrame`: the candidate's `Vec5C` equals the
  pair centre, the fired bolt's line passes the pair centre, health goes 750 → 650, and the
  first port contact frame equals the first frame the original pair code accepts on that same,
  unadjusted trajectory (QEMU, unchanged units). Proof that the test fails when the aim and the
  part test are each reverted.
- Production rejection control: a bolt that passes the coarse gate but misses the parts (the
  original's case-F geometry) does not damage the drone; the grounded-corpse control still holds.
- Existing enemy-shot paths: turret damage on the player walker, the player-hit tests, and the six
  listed turret-26 tests pass without weakened assertions; full retail suite green at the delivery SHA.
