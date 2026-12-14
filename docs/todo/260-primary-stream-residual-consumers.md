## Problem

Todo 246 put every modelled `func_80019668` consumer of a level on one primary stream, in retail frame
phase and chain order. A few consumers and orderings stay outside that stream or that order. None of them
is reached by the scenarios whose goldens 246 re-derived, but each one shifts the shared sequence for
every later consumer once a scenario reaches it.

## Evidence

- Ribbon beams: `gBuildRibbonBeamStrip.c:354-356` draws three primary values per interior strip point,
  inside the shot's own `gBeamPartUpdate` call (`gBeamPartUpdate.c:389-402`). That call runs once per
  firing cycle, not per frame: `gWeaponSlotUpdate.c:178` returns while the `+0x78` reload timer is
  positive, and `gUpdatePlayerTargetLock.c:56-72` is what ticks that timer down. The port drew one seed
  per fired beam (`LevelWeapons.cs:1114`, `beam.WobbleSeed`, an invented draw for every action) and
  replayed the strip on every frame of the beam from a private `RetailRandom` (`LevelWeapons.cs:1363`).
- Scene nodes: `gSpawnSceneNode.c:301-323` draws for negative type-0x60 angles, once per spawned node, in
  the order first angle (`+0x14`), third angle (`+0x18`), second angle (`+0x16`, skipped to 0 on the
  positional-sound form). HK reaches it with 44 of its 151 records, all of them on `+0x14 < 0`
  (`DeferredScenePropTests.HkHasFortyFourNegativeYawsAndFiftyNonUniformQ6ScaleRecords`). The port kept the
  record value (`MapObjectRegistry.cs`, `SceneProp.Basis` remarks).
- Storage split: `LevelScene.BroadcastMessage6` walks the `EntityWorld` half before the whole
  `LiveObjectRegistry`, not interleaved in `D_8009FA40` chain order (labelled deviation in the code). No
  probed `EntityWorld` member draws during message 6: `PlayerUnit.cs:264` returns 0 (the viewer ticks the
  players), `Type35MarkerEntity.cs:191-200` only sets the target and steps commands, and
  `CaptureObjective.cs:110` plus the base handler (`EntityLifecycle.cs:236`) return 0. The two message-6
  consumers that do step state - the Csac wrapper (`CsacUnitSpawner.cs:421-431`) and the type-37 Sky
  Captain - live in the registry half, whose order the split does not change.
- Load placement: in JOKE and SLIM the type-10 lift 249 follows the selected Captain record in the
  archive, but `PlaceMissionObjects` registers it before the Captain's chain ordinal is taken, so it
  ticks before the Captain. The lift draws nothing (`Elevator.cs` has no `Random` call at all) and reads
  no Captain state: message 6 is `TickCore(arg2, null, null, ReadRider)` (`Elevator.cs:181-183`), whose
  only external binding is the player rider.
- Seed: retail seeds from `gGlobalTick` (`gInitializeMissionModule.c:180,193`); the port keeps `0x457`.
- Legacy drivers: `LevelScene.AdvanceWalker` + `AdvanceSkyCaptain` run the spawners before the map-zone
  and timer phases and step the player outside `:183`. 37 test files still call them; their draws are not
  in retail order (the per-draw probe of todo 246 classifies them as legacy). No test value depends on
  the strip or scene-node draws of that path: the suite is green with both moves in place.
- Turret trajectory: `TurretSkyCaptainDamageTests` pins the coarse-gate-only frame 99 and the first
  contact at 100 on the shared-stream trajectory. The todo-183 QEMU case covered the earlier trajectory
  (175/176); the new frames came from the ported pair code and had not been re-run in QEMU when this
  todo was written (re-run result in `## Implementation`).
- Split-frame player order: `LevelScene.StepSecondPlayer` (`LevelScene.cs:3175-3176`, body at `:3321`)
  runs P2's locomotion (`MechPlayer.Update`) before P1's weapon input (`_weapons?.Advance`, `:3257`) and
  P1's chase-camera update and shake draws (`:3286-3299`). Retail runs P1's whole func_800588D4 before
  P2's update: gRunEntityWorldTick walks the entity lists in order (`gRunEntityWorldTick.c:58-101`), and
  func_800588D4 runs gWeaponSlotInput
  (`gUpdatePlayerEntity.c:290`) and gUpdateChaseCamera (`:292`) before the next entity starts. The order
  only shifts the shared sequence when P2's locomotion draws, which needs a clip with the 0x40/0x20 flag
  bits (`MechAnimation.cs:79,85`).

## Task

Move the ribbon strip and negative-angle scene-node draws onto the level's primary stream in C order,
decide whether the lift-249 order and the storage split need a fix, and migrate the remaining tests off
the legacy driver pair where their values depend on draw order. Also decide whether the split frame
must run P1's whole func_800588D4 (weapon input and chase camera included) before P2's locomotion, as
retail does; probe a CONFT split scenario first, because the order only shifts the shared sequence
when P2's locomotion actually draws.

## Acceptance

- The ribbon strip draws its three values per interior point from the primary stream
  (`gBuildRibbonBeamStrip.c:354-356`); a production-path regression fails with the private generator
  restored.
- The negative type-0x60 angle branch draws from the primary stream on HK; regression as above.
- The todo-183 QEMU pair case is re-run on the shared-stream turret trajectory and confirms frames 99/100,
  or the test is re-pinned from that run.
- Full retail suite green; every changed golden attributed with the per-draw probe and a separate-stream
  mutation, as in todo 246.

## Status

All four acceptance bullets are met on `task/1216-260`: both stream moves are delivered with red/green
regressions, every changed golden is attributed by the per-draw probe and a separate-stream mutation, and
the turret pair case was re-run in QEMU on the shared-stream trajectory, where it confirms frames 99/100.
The lift-249 order, the message-6 storage split and the split-frame P1/P2 order need no code change; each
`## Open`: the `gGlobalTick` seed source, the legacy driver pair that 37 test files still call, and the
per-frame geometry rebuild of the todo-84 model.

The review of the first delivery found the chain arcs still drawing on every frame; the rework below moves
them to the shot the way the ribbon rings already were, and the per-frame draw count of a locked
second-half 0x0B beam is now 0 after the fire (`BeamRibbonTracerTests.ALockedSecondHalf0x0BBeamDrawsThe
ArcsOnceAtTheShotAndNeverAgain`).

## Implementation

- Ribbon strip, `src/FutureCop.View/LevelWeapons.cs`: `FireBeam` traces the fired segment
  (`gBeamPartUpdate.c:346-350`) and tessellates the strip from the level's `Random` at the shot
  (`:389-402`), storing it on `Beam.Rings`; `UpdateBeamFrame` rebuilds `RibbonBeam` from those rings and
  draws nothing. `Beam.WobbleSeed` and its invented per-beam draw are gone. `BeamGeometry.Ribbon` no
  longer takes a generator, and `TessellateStrip`/`Arcs` take the level's `Func<uint>` draw.
  - Regression: `BeamRibbonTracerTests.FiringA0x0BBeamDrawsThreeStripValuesPerInteriorPointFromTheLevelStream`
    fires record 0x03 and asserts the fire took exactly `3 * (segments - 1)` = 42 values, that the rings
    are the ones an identical scene's cursor produces, and that `AdvanceBeams` adds no draw. Red with the
    private generator restored at the shot (`new RetailRandom(seed)` again): `Expected: 42, Actual: 1`.
- Chain arcs, `src/FutureCop.View/LevelWeapons.cs` + `Beam.cs` (rework of the review finding): the
  gSpawnChainBeamArcs (func_8006A524) set is part of the shot's own gBeamPartUpdate call, so it is now
  built in `FireBeam` right after the strip and stored on the new `Beam.ChainArcs`; `UpdateBeamFrame`
  re-emits the stored `ChainArcBeam` primitives and calls no generator. `FindArcTargets` takes the arc
  source `current` explicitly instead of reading `Beam.LastHitEntity`, whose per-frame write
  (`DeliverLockedBeamHit`) is unchanged.
  - C call-site trace: `gBeamPartUpdate.c:403-405` runs the arc arm as
    `gSpawnChainBeamArcs(self, (s5 & 0xFF) ? 0 : c, &v38, (u8 *)s3 + 0x0C, s1)` inside `if (flag)`,
    where `flag = b->unk8A[index] > 0` (:240-241) is the second-half selector, `s5 & 0xFF` the map-trace
    result of :346-350 and `c = b->unk6C` the lock of :236. `gWeaponSlotUpdate` is its only caller
    (gBeamPartUpdate.c `@par Callers`), at `gWeaponSlotUpdate.c:192` inside the type 10..12/14 arm, and
    that function returns at `:178` while the `+0x78` reload timer is positive
    (gUpdatePlayerTargetLock.c:56-72 ticks it down), so the arm runs once per firing cycle - the same
    once-per-cycle call whose gBuildRibbonBeamStrip the strip draw already used. `func_8006A524:152`
    draws the start index and each arc's `gCreateRibbonBeam` tessellates at three draws per interior
    point, so the old placement took 1 + 3 * (7 - 1) = 19 shared values on every one of the beam's four
    frames (the reviewer's probe: 19,19,19,19) where retail takes them once. With `current == 0` (map
    hit, or no lock) func_8006A524 returns before its index draw, which the port now mirrors by gating
    the shot-time build on `!ClippedToGround` and a locked target.
  - Regressions: `BeamRibbonTracerTests.ALockedSecondHalf0x0BBeamDrawsTheArcsOnceAtTheShotAndNeverAgain`
    fires slot 0 (id 0x03) second half against a locked target with one accepted candidate and pins the
    whole shot cost - 2 scatter angles of func_8006B23C:294-317 + 42 strip values + 1 arc index + 18 arc
    values = 63 - then asserts that each of the `Beam.LifeFrames` frames adds no draw and that every
    frame re-emits the stored arc and ring sets. The old
    `TheSecondHalf0x0BHitSpawnsChainArcsButTheFirstHalfDoesNot` moved from a hand-built beam to the same
    production path (`TryFireSlot`) and keeps its half-1/half-0 assertions; its fixture clears
    `BeamGroundMap` because the arc arm needs the clear trace of :346-350.
  - Mutation proof, each site independently: (1) the per-frame `BeamGeometry.Arcs` call restored in
    `UpdateBeamFrame` reddens the new test with `Expected: 63, Actual: 82` (19 draws on the first frame);
    (2) the shot-time build removed reddens it with `Expected: 63, Actual: 44` and the half-1 test with
    `Assert.Single() Failure: The collection was empty`. `LevelWeapons.cs` restored byte-identically
    (`sha256sum` `67f17026635cbe52a19c8bc14ed9d6b5c48e01dd985ded177e4690a7760957e2` before and after), then
    rebuilt: `BeamRibbonTracerTests` 10/10 green.
- Negative type-0x60 angles, `src/FutureCop.Game/MapObjectRegistry.cs`: `MapObjectRegistry.Random`
  (`Func<uint>`, bound by `LevelScene` to the level's primary stream next to `PlacementHeight`) feeds the
  `SceneProp` constructor, which resolves `Yaw`/`Pitch`/`Roll` in C order
  (`gSpawnSceneNode.c:301-323`) and caches them; `Basis` and `SoundPosition` reuse them.
  - Regressions: `DeferredScenePropTests.HkNegativeYawNodesDrawTheirYawFromThePlacementStream` (44 draws,
    one per negative record, in archive order, each `& 0xFFF` becoming that node's yaw) and
    `DeferredScenePropTests.TheSceneNodeAngleBranchDrawsFromTheLevelPrimaryStream` (the level's own
    generator: a second placement continues the sequence instead of replaying it). Red with the record
    values restored: 44 draws -> `Expected: 44, Actual: 0` and all 44 yaws `-1`.
  - Changed expectation: `DeferredScenePropTests.HkNonPadType96Nodes_MatchRetailBasisAndComposedCameraSpace`
    pinned HK 163's basis from its record yaw `-1`, which is exactly the deviation this todo removes
    (`gSpawnSceneNode.c:301-307`). The exact matrix and composed-camera pin now uses HK 187 (record yaw
    `0x384`, no draw, `gSpawnSceneNode.c:316-349` + `func_800178DC`); HK 163 keeps its pitch, its Q6 rows
    and the derivation of its basis from the drawn 12-bit angle (the same mutation fails it with
    `Value not in range ... Actual: -1`).
- Changed goldens (all in `tests/FutureCop.Assets.Tests`), attributed by the tile-free control and one
  separate-stream mutation:
  - `LevelSceneRasterGoldenTests`: CONFT frame-120 `C66D6E7D...` -> `A88271B5...` (orbit) and
    `CEF139F5...` -> `B3DCD13D...` (chase), with the same substitution in the no-texture, no-blend and
    pre-todo-50 theories and in the 14 point-tile theory rows; the tile pixel counts 48/43 -> 45/47.
    The point-tile-free digests (`0BC2A5EA...`, `8A03CBCC...`, ...) and every frame-0 digest are
    unchanged, so the whole delta is the point tiles whose emitter particles draw from the shifted stream.
    OVMP chase `5D8FD3FF...` -> `453C4898...`, its no-blend `7E5F89D0...` -> `84FED0F3...` and the
    todo-241 unseeded chase digest `D9619BEF...` -> `1B05ED71...` (5850/2721 pixels unchanged). OVMP
    orbit and every other OVMP digest are untouched.
  - `PeriodicParticleEmitterTests`: the same CONFT values (`PostTodo180ConftFrame120`, the chase literal,
    the 45/47 counts) and the tile theory.
  - Mutation: restoring the per-beam seed draw (`_ = Random()` for every fired beam) reproduces every
    previous digest byte for byte - CONFT frame 120 back to `C66D6E7DDF719A1E...` / `CEF139F566073E75...`,
    OVMP chase back to `5D8FD3FF8DB0B7A6...` - and the 48/43 counts. The replay fires the 0x0A slot, so
    the shift is the removed seed draws alone; the strip itself is pinned by the two
    `BeamRibbonTracerTests` regressions.
- No fix for the lift-249 order (`Elevator.cs` draws nothing on message 6) and none for the message-6
  storage split (no `EntityWorld` member draws during message 6). Both stay as documented deviations.
- Split-frame P1/P2 order: probed, no fix. A temporary counter on the two draw sites of
  `MechAnimation.Advance` (func_80044B34, `MechAnimation.cs:79,85`) and on `RetailRandom.Next` measured a
  CONFT split frame over 9 P2 pad words (forward, reverse, both strafes, forward+L1, L1, both shoulder
  modifiers, the 0x80000|0x40000 mask bits) x 60 frames each, against the same frames with P2 parked:
  P2 moved (e.g. forward `(1384448,965074)` -> `(1383688,905631)`) and reached states 3, 4, 7, 8 and 17,
  yet both counters were 0/0 by animation and 37/37 by primary draw in every configuration. The player
  model's whole clip set explains it: 62 clips, flags `00,01,02,06,08,12`, types 0, 2, 3 - none carries
  the 0x20/0x40 bits that make func_80044B34 draw. `LevelScene.StepSecondPlayer` therefore cannot shift
  the shared sequence ahead of P1's weapon input and chase camera, and the deviation stays.
- Turret pair QEMU re-run (`obj/todo260-qemu`, git-ignored): the todo-183 harness was reproduced against
  this branch's production path (inputs regenerated from the test loop, unchanged PS1 units at
  `76bbd148`, CONFT `d0e32fdf...`, SLUS `892f8482...`), yielding `NET_HIT_FRAME 100`,
  `PRE_HIT_FRAME 99` and `ALL_CASES_PASS` (exit 0, 6400 COP2 traps). Case F at frame 99 reports
  `coarse=1 partMask=0x00000000`, no message 11 and hp 750; case U at the frame-100 sample reports
  `bolt_hit=0x80004000` and hp 750 -> 650. Both pins of `TurretSkyCaptainDamageTests` are therefore
  original-confirmed, not port-derived; the test comment records the run.

## Open

- The `gGlobalTick` seed is a playtest-visible difference only; keep `0x457` for reproducible tests unless
  a seed source is ported.
- `LevelScene.AdvanceWalker` + `AdvanceSkyCaptain` still step the spawners before the map-zone and timer
  phases and the player outside `:183`; 37 test files drive them. Their draw order stays legacy and no
  test value depends on the ribbon-strip or scene-node draws of that path (the whole suite is green with
  both moves in place), so no test was migrated. Retiring the pair is a follow-up of its own size.
- The port rebuilds a 0x0B beam's geometry every frame while retail transforms the strip and arc nodes it
  created at the shot; that per-frame rebuild is the todo-84 model and only the draws were re-attributed
  here - the strip's, and after the review rework the chain arcs' too (both are now stored on the `Beam`
  and re-emitted). The 0x0C tracer still draws one value per frame in that rebuild
  (`LevelWeapons.cs` `UpdateBeamFrame`), the same residual on the gSpawnTracerBeam arm of
  `gBeamPartUpdate.c:409-416`; the arcs of a locked beam also keep the shot's geometry while retail
  attaches their nodes to the two objects, so a target that moves mid-beam moves retail's arc and not
  the port's.
- Review round-2 notes, not fixed here (each already true at base): `gSpawnChainBeamArcs.c:200-205`
  sends message 0x0E to every accepted arc candidate (`ctx+0x14`, the `def+0x0C` word, byte 8); the
  port's `FindArcTargets` / `BeamGeometry.Arcs` build geometry only and send no message, so arc
  candidates take no hit callback. `FireBeam` now builds the arcs at the shot while the lock damage
  is still delivered on the next `AdvanceBeams` call; in the C (`gBeamPartUpdate.c:358`, `:385`) both
  come before the strip and arcs (`:389-405`). The deferred delivery is the strip's existing model and
  latent: it only matters if the damage synchronously retires a candidate or draws from the stream.
  `Arcs`/`TessellateStrip` build one strip per beam/arc; `gCreateRibbonBeam.c:186-188` builds one per
  entry (`s1->unk38`), which matters only if a shipped s1 record has `Strips > 1` (not checked).
