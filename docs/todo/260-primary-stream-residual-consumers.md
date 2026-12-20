## Problem

Todo 246 put every modelled `func_80019668` consumer of a level on one primary stream, in retail frame
phase and chain order. A few consumers and orderings stay outside that stream or that order. None of them
is reached by the scenarios whose goldens 246 re-derived, but each one shifts the shared sequence for
every later consumer once a scenario reaches it.

## Evidence

- Ribbon beams: `gBuildRibbonBeamStrip.c:354-356` draws three primary values per interior strip point,
  inside the shot's own `gBeamPartUpdate` call (`gBeamPartUpdate.c:389-402`). That call runs once per
  firing cycle, not per frame: `gWeaponSlotUpdate.c:173-175` returns while the `+0x78` reload timer is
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
  probed `EntityWorld` member draws during message 6: `PlayerUnit.cs:286` returns 0 (the viewer ticks the
  players), `Type35MarkerEntity.cs:191-199` only sets the target and steps commands, and
  `CaptureObjective.cs:113-114` plus the base handler (`EntityLifecycle.cs:244`) return 0. The two message-6
  consumers that do step state - the Csac wrapper (`CsacUnitSpawner.cs:490-496`) and the type-37 Sky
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
- Split-frame player order: `LevelScene.StepSecondPlayer` (`LevelScene.cs:3748`, called at `:3563`)
  runs P2's locomotion (`MechPlayer.Update`, `:3770`) before P1's weapon input (`_weapons?.Advance`,
  `:3654`) and P1's chase-camera update and shake draws (`ChaseCamera.Step`, `:3701`; `ShakeJitter`
  draws two func_80019668 values, `ChaseCameraState.cs:682-690`, called at `:445`). Retail runs P1's
  whole func_800588D4 before P2's update: the message-6 broadcast (`gRunSoloSessionFrame.c:180`,
  `gRunSessionFrame.c:228`) walks the active entity table D_800A8F90 in order
  (`gBroadcastEntityMessage.c:47-53`), the player handler dispatches message 6 to gUpdatePlayerEntity
  (`gHandlePlayerEntityMsg.c:94-95`), and func_800588D4 runs gWeaponSlotInput
  (`gUpdatePlayerEntity.c:290`) and gUpdateChaseCamera (`:292`) before the next entity starts. The
  order only shifts the shared sequence when P2's locomotion draws, which needs a clip with the
  0x40/0x20 flag bits (`MechAnimation.cs:79,85`).
- Frame phase order: the port runs the player update at the `:183` equivalent - `RunEntityWorldTick`
  called from `AdvanceFrame` (`LevelScene.cs:1717`, call at `:1774`) - after the message-6 broadcast
  (`:1761`), the map-zone triggers (`:1763`) and the deferred entity updates (`:1771`);
  `BroadcastMessage6` (body `:2079-2089`) walks only the EntityWorld and the registry, not the
  player. Retail runs the player inside the `:180` message-6 broadcast, before both:
  `gRunSoloSessionFrame.c:180-183` and `gRunSessionFrame.c:228-231` order broadcast, map-zone,
  deferred, world tick. The port's note (`LevelScene.cs:1751-1752`) records `:183` after `:180`, so
  message 6's army handlers see the previous frame's player positions.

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

Re-verified at base `87727b4efbb3f2eccd36a5d46d38321bb657c2e1` (branch `task/1220-260`): the delivery
is intact and green, the quoted mutation witness reproduces red and restores byte-identically, and
every residual `## Open` bullet below still stands.

- **Filtered evidence re-measured at this head** (`PATH` with `/home/kai-luni/.dotnet`,
  `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"`,
  `FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`; `dotnet build -m:1` then
  `dotnet test --no-build -m:1 --filter "FullyQualifiedName~<Class>"` on
  `tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj`; the unfiltered full suite was not run,
  the lead runs it at the integrated head):
  - `BeamRibbonTracerTests`: exit `0` - Failed `0`, Passed `13`, Skipped `0`
  - `DeferredScenePropTests`: exit `0` - Failed `0`, Passed `18`, Skipped `0`
  - `TurretSkyCaptainDamageTests`: exit `0` - Failed `0`, Passed `4`, Skipped `0`
- **Mutation witness reproduced.** The `arcCreated` argument of the `BeamGeometry.Arcs` call in
  `FireBeam` (`LevelWeapons.cs:1379-1380`) replaced by `null`, rebuilt with
  `dotnet build --no-incremental -m:1` and re-run filtered: `BeamRibbonTracerTests` exit `1` -
  Failed `1`, Passed `12`, Skipped `0`, the one failure
  `EveryArcCandidateTakesTheChainBeamHitMessageAtTheShot` with
  `Assert.Single() Failure: The collection was empty`, exactly as Implementation quotes. Restored with
  `git checkout --`; `sha256sum` before and after identical (`LevelWeapons.cs`
  `d6e397ac821bff1a835ef11b2fd9b52d4af3f122d6bab26632bfd5eab3cf3780`, `BeamGeometry.cs`
  `75177f1a981f8df4d3eb220d1a93b061fc5d1cb05e7af44dd891390e742ec631`), rebuilt with
  `--no-incremental -m:1`, re-run green (13/13, exit `0`). The sha256 pair Implementation quotes
  (`9b06b1b4...`, `5579ef0f...`) is the pair at the delivery commit `d050bfd`; the package merge
  `d0d2324` later brought the todo-252(b,c) node-width change (`93bbf7c`) into both files, which is
  why this head hashes differently - the arc delivery itself is unchanged at this head.
- **Citations re-pinned at this head.** Port citations verified in place: `LevelScene.cs:1717` (call
  `:1774`), `:1761`, `:1763`, `:1771`, the note `:1751-1752`, `BroadcastMessage6` body `:2079-2089`,
  `StepSecondPlayer` `:3748` (call `:3563`), `MechPlayer.Update` `:3770`, `_weapons?.Advance` `:3654`,
  `ChaseCamera.Step` `:3701`, `ChaseCameraState.cs:682-690` (call `:445`), `MechAnimation.cs:79,85`,
  `Elevator.cs:181-183` (no `Random` call in the file), the seed comments at `LevelScene.cs:465` and
  `:965`, `SecondaryPrng.DefaultSeed` = `0x457` and `MechWorld.RetailRandom`'s default; the Open grep
  counts re-measured and unchanged (2 hits for the unported seed in `LevelScene.cs`, 41 test files
  calling the legacy pair, 13 references in `LevelScene.cs`). Drifted numbers corrected in Evidence
  and Implementation above: `PlayerUnit.cs:264` -> `:286`, `Type35MarkerEntity.cs:191-200` ->
  `:191-199`, `CaptureObjective.cs:110` -> `:113-114`, `EntityLifecycle.cs:236` -> `:244`,
  `CsacUnitSpawner.cs:421-431` -> `:490-496`, `gWeaponSlotUpdate.c:178` -> `:173-175`,
  `gSpawnChainBeamArcs.c` lock skip `:166-168` -> `:158-160`, direct callback `:383-385` -> `:380-385`.
  C references spot-checked read-only in `future-cop-lapd-ps1` and otherwise matching
  (`gBuildRibbonBeamStrip.c:354-356`, `gBeamPartUpdate.c:358,385,389-402,403-405`,
  `gSpawnChainBeamArcs.c:200-205` with `:201`-`:204`, `gSpawnSceneNode.c:301-323`,
  `gInitializeMissionModule.c:180,193`, `gRunSoloSessionFrame.c:180-183`,
  `gRunSessionFrame.c:228-231`, `gBroadcastEntityMessage.c:47-53`, `gHandlePlayerEntityMsg.c:94-95`,
  `gUpdatePlayerEntity.c:290,292`, `gCreateRibbonBeam.c:186-188`, `gUpdatePlayerTargetLock.c:56-72`,
  `8002AA1C.c:91-134` with `:100` and `:129`).
- **What stays open** is unchanged: the seed source (playtest-visible only), the legacy
  `AdvanceWalker`/`AdvanceSkyCaptain` driver pair (41 test files at this head), the per-frame geometry
  rebuild of the todo-84 model, the lock-damage/arc ordering latent case, the frame phase order, and
  the two documented deviations with no shipped difference (lift-249 order, message-6 storage split).
  No running-window playtest and no audible or visual check was performed in this re-verification.

### Earlier status (736bd3c)

Settled at base `736bd3c1f3f0ac1b48f9fce0d3e62c9c0f9ef6dc` (`task/1220-260`), with the todo-279 tracer
delivery, todo 96 and todos 275/276 already in the base. All four original acceptance bullets stay met
from `task/1216-260`; this round settles the residual `## Open` bullets with evidence taken at this head
and closes one of them with code: the chain-arc hit callback (`gSpawnChainBeamArcs.c:200-205`), which the
port now sends at the shot, in C order, for every accepted arc candidate.

Nothing in the todo is a stream-draw residual any more: the strip, the negative type-0x60 angles, the
0x0C tracer flags word and the chain arcs all draw once per firing cycle from the level's primary
stream. What stays open is the seed source (`gGlobalTick`, playtest-visible only), the legacy
`AdvanceWalker`/`AdvanceSkyCaptain` driver pair (41 test files at this head), the per-frame geometry
rebuild of the todo-84 model, and the two documented deviations with no shipped difference (lift-249
order, message-6 storage split).

## Implementation

- This round, `src/FutureCop.View/LevelWeapons.cs` + `src/FutureCop.View/BeamGeometry.cs`: the arc hit
  callback of `gSpawnChainBeamArcs.c:200-205`. `FindArcTargets` now returns the accepted candidates
  themselves; `FireBeam` builds each arc's ribbon and then sends message 0x0E to that candidate, before
  the next arc is built (`BeamGeometry.Arcs` gained the `arcCreated` index callback for exactly that
  interleaving). `DeliverArcHit` mirrors the original's hit record: `call.unk00 = ctx->unk14` (:201,
  `BeamSourceWord`), `call.unk04 = *arg3` (:203, the u16 at `s3 + 0x0C` = `def + 0x0C` = `ObjWord00`,
  the same word the direct callback of :380-385 sends), `call.unk06 = 8` (:202) and `call.ctx = ctx`
  (:204, the attacker slot). The receiver is the port's existing base handler
  `EntityLifecycle.ApplyBaseDamage` (8002AA1C.c:91-134, message 14), reached through the same
  `HandleMessage` the dome contact already uses (`UpdateDomeContact`, `DirectHit(..., 8, ...)`).
  - Regression: `BeamRibbonTracerTests.EveryArcCandidateTakesTheChainBeamHitMessageAtTheShot` fires
    shipped CONFT id 0x03 through `TryFireSlot` with the lock on one `BlastProbe` and one accepted
    candidate inside the 0x7FFF window: the second half gives the candidate exactly one `DirectHit`
    (`SourceWord` 0x1234, `Damage` = `def + 0x0C`, `Kind` 8, attacker = `BeamAttacker`) at the shot
    that built its arc, the first half gives none, and the lock itself (`current`, skipped by
    :158-160) never gets one.
  - Mutation: the `arcCreated` argument replaced by `null` (delivery removed) reddens it with
    `Assert.Single() Failure: The collection was empty`. Both files restored byte-identically
    (`sha256sum`: `LevelWeapons.cs` `9b06b1b4bf80d50dc07889133820276bfb15ae102c7cf4ff7680348864079ada`,
    `BeamGeometry.cs` `5579ef0fb01d5b573d4e1567012280cb98d8992d85b6627221bb9610a33b0835` before and
    after), rebuilt without `--no-build`, `BeamRibbonTracerTests` 13/13 green.
- Strips census (check test, no behaviour change):
  `BeamRibbonTracerTests.ShippedRibbonBeamsResolveToSingleStripRecords` walks the 15 CW/PA missions,
  scans row 1 with the same `EnemySpawnTable.ScanBankRecords` the weapons use and counts 2329 row-1
  records, 183 of them kind 0x58, 152 of those with `+0x38 > 1`. None of them is reachable from a
  shipped beam: the 28 `0x0B` halves whose `def + 0x1B` names a kind-0x58 row-1 record all resolve a
  single-strip record, so `gCreateRibbonBeam.c:186-188`'s one-strip-per-entry loop and the port's one
  strip per beam/arc cannot differ on shipped data. The raw count of 152 is asserted next to the empty
  reachable set so the negative cannot pass vacuously.
- Earlier rounds (unchanged): the ribbon strip at the shot (`FireBeam`, `gBuildRibbonBeamStrip.c:354-356`),
  the chain-arc set at the shot (`Beam.ChainArcs`), the negative type-0x60 scene-node angles
  (`MapObjectRegistry.Random`, `gSpawnSceneNode.c:301-323`), the changed CONFT/OVMP goldens with their
  attribution and the separate-stream mutation, and the QEMU re-run of the todo-183 turret pair case
  (`obj/todo260-qemu`, `NET_HIT_FRAME 100`, `PRE_HIT_FRAME 99`, `ALL_CASES_PASS`).

## Open

- Seed source: retail seeds the level PRNG from `gGlobalTick`
  (`gInitializeMissionModule.c:180,193`); the port keeps `0x457` (`SecondaryPrng.DefaultSeed`,
  `MechWorld.RetailRandom`'s default). `git grep -c gGlobalTick` at this head: 2 hits in
  `src/FutureCop.View/LevelScene.cs` (`:465`, `:965`, both comments naming the unported seed) and the
  4 mentions in this file. The difference is playtest-visible only and the seed stays `0x457` for
  reproducible tests.
- Legacy drivers: `LevelScene.AdvanceWalker` + `AdvanceSkyCaptain` still step the spawners before the
  map-zone and timer phases and the player outside `:183`; `git grep -l "AdvanceWalker\|AdvanceSkyCaptain"
  -- tests` returns **41** files at this head (37 when the todo was written) and
  `git grep -c` finds **13** references in `src/FutureCop.View/LevelScene.cs`. Their draw order stays
  legacy; no test value depends on the ribbon-strip, arc or scene-node draws of that path, so no test
  was migrated. Retiring the pair is a follow-up of its own size.
- Per-frame geometry rebuild (todo-84 model): the port still rebuilds a 0x0B beam's ribbon and arc
  primitives every frame while retail transforms the strip and arc nodes it created at the shot. Only
  the draws were re-attributed here; the 0x0C tracer no longer draws per frame either (todo 279:
  `FireBeam` stores `BeamGeometry.Tracer(beam, Random())` and `UpdateBeamFrame` re-emits it -
  `BeamRibbonTracerTests.A0x0CTracerDrawsItsFlagsOnceAtTheShotAndTheFramesAddNone` pins 1 draw and the
  same tracer on all `Beam.LifeFrames` frames). The arcs of a locked beam also keep the shot's
  geometry while retail attaches their nodes to the two objects, so a target that moves mid-beam moves
  retail's arc and not the port's - a property of the same per-frame rebuild, not of the draws.
- Lock-damage/arc ordering, re-checked at this head and deliberately not changed: in the C the locked
  beam's radial contact damage (`gBeamPartUpdate.c:358`) and its direct callback (`:385`) run before
  the strip (`:389-402`) and the arcs (`:403-405`) of the same call, while the port delivers the lock
  damage on the next `AdvanceBeams` (`DeliverLockedBeamHit`) and the arc callbacks at the shot. What
  could make the order observable is a handler that draws from the primary stream or retires a
  candidate synchronously: the arc receiver `EntityLifecycle.ApplyBaseDamage` returns at :100 for a
  non-positive amount and its script arm (`gInterpretEntityScript`, :129-131) is the only spawn path,
  and the measured shot cost of the shipped CONFT id 0x03 (2 scatter angles + 42 strip + 1 arc index +
  18 arc values = 63, `ALockedSecondHalf0x0BBeamDrawsTheArcsOnceAtTheShotAndNeverAgain`) is unchanged
  with the arc delivery in place, so no draw happens on that path. Whether a *shipped* candidate dies
  inside the call (health below the `def + 0x0C` word) cannot be established statically: the port has
  no per-entity health table for the level's live entities at the shot, so the ordering stays as
  documented and its observable case stays latent.
- Frame phase order: the port runs the player update at the `:183` equivalent (`RunEntityWorldTick` from
  `AdvanceFrame`, `LevelScene.cs:1774`), after the `:180` message-6 broadcast (`:1761`), the map-zone
  triggers (`:1763`) and the deferred entity updates (`:1771`), while retail runs it inside the `:180`
  broadcast before all three (`gRunSoloSessionFrame.c:180-183`, `gRunSessionFrame.c:228-231`).
  Pre-existing and unreached by the probed goldens as far as is known; it must be probed before any
  claim of a golden shift or a fix.
