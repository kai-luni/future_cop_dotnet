Status: OPEN — pkg 1226 delivered (pkg/1226; task/1226-260: dome lobe arc colour drain and the per-world-tick frame-delta clock (task/1226-260b, 5afcc85)); the Open items below stay open.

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
- Split-frame player order: `LevelScene.StepSecondPlayer` (`LevelScene.cs:3729`, called at `:3544`)
  runs P2's locomotion (`MechPlayer.Update`, `:3751`) before P1's weapon input (`_weapons?.Advance`,
  `:3635`) and P1's chase-camera update and shake draws (`ChaseCamera.Step`, `:3682`; `ShakeJitter`
  draws two func_80019668 values, `ChaseCameraState.cs:682-690`, called at `:445`). Retail runs P1's
  whole func_800588D4 before P2's update: the message-6 broadcast (`gRunSoloSessionFrame.c:180`,
  `gRunSessionFrame.c:228`) walks the active entity table D_800A8F90 in order
  (`gBroadcastEntityMessage.c:47-53`), the player handler dispatches message 6 to gUpdatePlayerEntity
  (`gHandlePlayerEntityMsg.c:94-95`), and func_800588D4 runs gWeaponSlotInput
  (`gUpdatePlayerEntity.c:290`) and gUpdateChaseCamera (`:292`) before the next entity starts. The
  order only shifts the shared sequence when P2's locomotion draws, which needs a clip with the
  0x40/0x20 flag bits (`MechAnimation.cs:79,85`).
- Frame phase order: the port runs the player update at the `:183` equivalent - `RunEntityWorldTick`
  called from `AdvanceFrame` (`LevelScene.cs:1722`, call at `:1779`) - after the message-6 broadcast
  (`:1766`), the map-zone triggers (`:1768`) and the deferred entity updates (`:1776`);
  `BroadcastMessage6` (body `:2084-2094`) walks only the EntityWorld and the registry, not the
  player. Retail runs the player inside the `:180` message-6 broadcast, before both:
  `gRunSoloSessionFrame.c:180-183` and `gRunSessionFrame.c:228-231` order broadcast, map-zone,
  deferred, world tick. The port's note (`LevelScene.cs:1756-1757`) records `:183` after `:180`, so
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

Probe round at base `4a190bb1b1a9cc3c43110d746c24c04f0d130178` (branch `task/1222-260`), docs-only:
the frame-phase-order Open bullet was probed with a temporary production mutation that was restored
byte-identically before this docs commit. Environment as in the entry below (`PATH` with
`/home/kai-luni/.dotnet`, `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"`,
`FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`); `dotnet build -m:1` then
`dotnet test --no-build -m:1 --filter "FullyQualifiedName~<Class>"` on
`tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj`; the unfiltered full suite was not run,
the lead runs it at the integrated head.

- **Baseline, unmutated** (build exit `0`, 0 errors, 27 warnings). Nine filtered classes: the two
  this item names plus the classes that exercise the player tick against the `:180` broadcast, the
  `:181` map-zone triggers and the `:182` deferred updates. `LevelSceneRasterGoldenTests` exit `0` -
  Failed `0`, Passed `39`, Skipped `0`; `BeamRibbonTracerTests` exit `0` - `0`/`13`/`0`;
  `PadMessage6ActiveSetTests` exit `0` - `0`/`3`/`0`; `PadEnableFrameDelayTests` exit `0` - `0`/`3`/`0`;
  `HeavyUnitPurchaseEnableTests` exit `0` - `0`/`9`/`0`; `ConftPlayerCaptureTests` exit `0` -
  `0`/`12`/`0`; `EnemyFireSceneTests` exit `0` - `0`/`4`/`0`; `DeferredScenePropTests` exit `0` -
  `0`/`18`/`0`; `ChaseCameraShakeStreamTests` exit `0` - `0`/`4`/`0` (105 passed in total).
- **Probe mutation (not kept).** In `AdvanceFrame` the `RunEntityWorldTick(steps, flags, pad,
  soloFrameDelta: dt, secondFlags, secondPad)` call moved from its `:183` position (after
  `RunDeferredUpdates()`, `LevelScene.cs:1779` at this base) to immediately before
  `int message6 = BroadcastMessage6(dt);` (`:1766`) - the port equivalent of retail running
  func_800588D4 inside the `:180` broadcast through the player entity's message-6 handler
  (`gHandlePlayerEntityMsg.c:94-95` -> `gUpdatePlayerEntity.c:290,292`). The
  `UpdatePlayerTargets()`/`_enemyFire?.Sync(...)` pre-publish block (`:1758-1764`) stayed in place,
  so the only changed variable is the tick's phase position. Rebuilt with
  `dotnet build --no-incremental -m:1` (exit `0`, 0 errors) and re-ran the same nine classes.
- **Measured outcome: the order is observable, not latent - 33 of the 105 filtered outcomes shift.**
  `LevelSceneRasterGoldenTests` exit `1` - Failed `24`, Passed `15`, Skipped `0` (all 24 failures are
  CONFT frame-digest goldens: `ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone`
  x14, `WithoutTheSemiBlendTheSameReplayReproducesThePreBlendDigests` x2,
  `LevelSceneRgbMatchesBaselineSha256AcrossDeterministicPlay` x2,
  `WithoutTextureAnimationsTheSameReplayReproducesTheIntegrationDigests` x2,
  `WithoutTheScenePropsAndTerrainSignsTheConftFrameIsThePreTodo50Frame` x4);
  `PadEnableFrameDelayTests` exit `1` - Failed `1`, Passed `2`, Skipped `0`
  (`ConftFiringFrameRefusesTheL1PressAndOpensOnTheNextFrame`); `HeavyUnitPurchaseEnableTests`
  exit `1` - Failed `7`, Passed `2`, Skipped `0` (all seven purchase-through-frame cases:
  `HeavyTankAndAircraftAreBoughtThroughTheSplitFrameOnEachSplitMission` x2 on SLIM/JOKE,
  `PlayerTwoHeavyTankAndAircraftAreDebitedOnceAndLaunchedThroughTheSplitFrame` x2 on JOKE/SLIM,
  `HeavyTankAndAircraftAreBoughtThroughTheSoloFrameOnEachSoloMission` x2 on HK/OVMP,
  `ConftHeavyTankAndAircraftAreDebitedOnceAndLaunchedThroughTheSoloFrame`); `ConftPlayerCaptureTests`
  exit `1` - Failed `1`, Passed `11`, Skipped `0`
  (`AiUnitStandingOnAnOutpostCapturesWithoutSpecialPress`). Unchanged, all exit `0`:
  `BeamRibbonTracerTests` `0`/`13`/`0`, `PadMessage6ActiveSetTests` `0`/`3`/`0`,
  `EnemyFireSceneTests` `0`/`4`/`0`, `DeferredScenePropTests` `0`/`18`/`0`,
  `ChaseCameraShakeStreamTests` `0`/`4`/`0`. The per-assertion divergence inside the failing tests
  was not attributed in this round.
- **Restored byte-identically, post-restore green.** `git checkout -- src/FutureCop.View/LevelScene.cs`;
  `sha256sum` before and after identical
  (`ea008e5c2017157a5e65b1ecc71744e929330402103de5c5cf4b8245b483b76b`; the mutated file hashed
  `1b675e6acfd663071ac81ad3e80649eb0957f7b4748c7fb8059d988328642155`), rebuilt with
  `--no-incremental -m:1` (exit `0`, 0 errors) and re-ran the nine classes: all exit `0`,
  105 passed, 0 failed - identical to the baseline. No src or tests change is committed; the
  worktree was clean at commit time.
- **Base counts re-measured at `4a190bb1`, unchanged.** `git grep -c gGlobalTick -- src`: 2 hits,
  both in `src/FutureCop.View/LevelScene.cs` (`:465`, `:965`, the seed comments) - the seed item
  stays a Kai decision and unchanged in Open. `git grep -l "AdvanceWalker\|AdvanceSkyCaptain" --
  tests`: **41** files; `git grep -c` finds **13** references in `src/FutureCop.View/LevelScene.cs`.
  114 test files call `AdvanceSoloFrame`/`AdvanceSplitFrame`; the nine classes above are the
  frame-order sample actually run, not that full set.
- **What the probe does not establish.** It moved the port's tick; it did not re-derive retail
  goldens, so whether retail's inside-broadcast placement would produce different retail-side
  digests is unanswered (no QEMU or device run in this round). What is now measured: the pinned port
  goldens assume the current `:183` placement, and any move towards the retail phase must re-derive
  them. The frame-phase citations in Evidence drifted at this base and are re-pinned there
  (`AdvanceFrame` `:1722`, broadcast call `:1766`, map-zone `:1768`, deferred `:1776`, tick call
  `:1779`, `BroadcastMessage6` body `:2084-2094`, the pre-publish note `:1756-1757`).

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
  `d0d2324` later brought the weapon-pass (b,c) node-width change (`93bbf7c`) into both files, which is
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

Settled at base `736bd3c1f3f0ac1b48f9fce0d3e62c9c0f9ef6dc` (`task/1220-260`), with the tracer-beam
delivery, the HUD partner line and objective label and todos 275/276 already in the base. All four original acceptance bullets stay met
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
- Per-frame geometry rebuild (todo-84 model), settled for 0x0B node order/persistence/endpoints at
  `293bd3d` (`task/1224-260b`): `FireBeam` now stores each 0x0B beam's created `RibbonBeam` and
  `ChainArcBeam` nodes once in `_beamRibbonNodes` in retail `D_8009F38C` head-first order
  (`gCreateRibbonBeam.c:190-191`, `gSpawnChainBeamArcs.c:187-212`) and `UpdateBeamFrame` re-emits
  those stored nodes via `BeamPrimitives.InsertRange(0, nodes)` (`gDrawBeamNodeList.c:47-57`,
  `gRunViewScenePasses.c:86-87`), matching the 0x0C tracer model (`_beamTracers`). The earlier claim
  that retail moves a chain arc's endpoints when a locked target moves mid-beam was refuted from the C:
  both the main ribbon (`gBeamPartUpdate.c:394-401`) and chain arcs (`gSpawnChainBeamArcs.c:192-194,211-212`)
  pass `flagsArg = 1` (`flags = 0x2001`, bits `0x02` and `0x08` clear, `gCreateRibbonBeam.c:125-133`),
  so `gStepBeamNode.c:84-115` only checks `obj->id->id != obj->saved` on owner death without writing
  `part->pos`, `:120-126` never sets `0x8000` (`gStepBeamEntryTimers.c:118` never re-calls
  `gBuildRibbonBeamStrip`), `:129-136` steps only interior vertices `j = 1..count-1`, and
  `gDrawBeamNode.c:158-231` projects the creation-time world vertices directly (reading `node->a`/
  `node->b` only for half-width `+0x1C`). The temporal RGB fade/auto-retire lifetime
  (`gStepBeamNode.c:117-119,139-142`, `gStepBeamEntryTimers.c:69-115` vs fixed `Beam.LifeFrames = 4`)
  and the interior-vertex velocity drift (`gBuildRibbonBeamStrip.c:377-384`, `gStepBeamNode.c:129-136`
  for `arg10 != 0`) **landed at `task/1225-260b`** (base `bed40557de5e5f8b40eb3b9725e6be2fe75d8a26`,
  counts and mutation witnesses in the Status block below): `AdvanceBeams` runs one
  `gTickBeamNodeList` pass per call over the stored 0x0B shot nodes - activation pass without a step
  (`gTickBeamNodeList.c:66-73`), entry-colour drain by the node's gradient steps, interior-vertex
  integration from the s16 side buffer, the 0x1000 retire raise and the unlink on the next pass
  (`:58-63`) - and a 0x0B beam lives until its last node is unlinked. What stays open inside this
  bullet:
  - Dome lobe arcs (`AppendDomeArcs`, fixed `DomeArcFrames = 3`): the comment there claims the entry
    timers "+0x0C..+0x0F are never initialised by gCreateRibbonBeam", but `gBuildRibbonBeamStrip.c:184-186`
    copies the node colour into the entry bytes on every build (creation included) at this base, so
    dome nodes likely drain and retire by colour exactly like the 0x0B shot nodes now do. Left
    untouched: outside this task's paths, and dome arcs appear in goldens, so the change needs its
    own attribution round.
  - The 0x0C tracer pool lifetime (`gTickTracerPool`) is still modelled by the fixed
    `Beam.LifeFrames = 4` segment tail; the tracer list pass was not in this task's citations.
  - The list-pass step uses `RetailClock.TicksPerFrame` (5) per `AdvanceBeams` call as dt; the exact
    `gFrameDelta` smoothing of `gStepGameplayFrameTime.c:59-110` is unported (same note as
    `UpdateMapLights`).
  - The port's along-strip gradient (`RibbonParams.ChannelAt`) has no counterpart in
    `gDrawBeamNode.c:300-360`, which draws the flat entry colour; the fade drains the base the
    gradient is computed from (at entry colour 0 the drawn colour is exactly 0, matching the flat-0
    retire frame). The residual gradient shape is the pre-existing pinned deviation, not introduced
    by the fade.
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
- Frame phase order, probed at `4a190bb1` (verdict and counts in Status): the order is observable,
  not latent - moving the player tick from its `:183` position (`RunEntityWorldTick` from
  `AdvanceFrame`, `LevelScene.cs:1779`) to immediately before the `:180` broadcast (`:1766`) shifts
  33 of the 105 filtered outcomes (24 CONFT frame-digest goldens, 7 purchase-through-frame cases,
  1 pad frame-delay case, 1 capture case), while retail runs the player inside the `:180` broadcast
  before the map-zone triggers and the deferred updates (`gRunSoloSessionFrame.c:180-183`,
  `gRunSessionFrame.c:228-231`). What stays open is the decision, not the fact: whether to move the
  port towards the retail phase, which would re-derive the affected goldens and needs a retail-side
  (QEMU/device) confirmation this probe did not perform; the pinned goldens assume the current
  `:183` placement.

## Status (2026-12-21, base 293bd3d, task/1224-260b)

Settled both 0x0B ribbon/chain-arc questions directly from the C at base `293bd3d`
(`293bd3d7ca56272c4812a9edfa879c733a499c76`, branch `task/1224-260b`):

- **C verdict (a) — arc node list position and draw order (verified divergence, fixed):**
  `gBeamPartUpdate.c:389-405` creates the main 0x0B ribbon first (`:394-401`) and then calls
  `gSpawnChainBeamArcs` (`:403-405`), which creates up to two arcs in candidate-walk order
  (`gSpawnChainBeamArcs.c:151,181-194,209-213`). Every `gCreateRibbonBeam` prepends its node to the
  HEAD of `gBeamNodeList` (`D_8009F38C`, `gCreateRibbonBeam.c:190-191`), `gDrawBeamNodeList.c:47-57`
  walks head-to-tail first in `gRunViewScenePasses.c:86` (ahead of `gDrawTracerList` at `:87`), and
  `gSubmitRenderFrame.c:236-253` walks the packet pool backwards while prepending into each OT bucket,
  preserving head-first draw order within equal-depth buckets (matching `LevelScene.SortDrawQueue`).
  Retail therefore draws a second-half 0x0B shot in LIFO head-first order (`[arc1, arc0, mainRibbon]`,
  with newer concurrent shots ahead of older ones), whereas the port previously appended
  `[mainRibbon, arc0, arc1]`.
- **C verdict (b) — stored strip endpoints on ordinary target motion (already faithful, Open corrected):**
  Both `gBeamPartUpdate.c:394-401` and `gSpawnChainBeamArcs.c:192-194,211-212` pass `flagsArg = 1`,
  setting `node->flags = 0x2001` (`gCreateRibbonBeam.c:125-133`, bits `0x02` and `0x08` clear).
  `gBuildRibbonBeamStrip` runs once at creation (`gCreateRibbonBeam.c:186-188`), baking world endpoints
  via `gComputeEffectEndPoint` (`gBuildRibbonBeamStrip.c:200,214`). On subsequent frames
  (`gRunSceneListPasses.c:43` -> `gTickBeamNodeList.c:47-74` -> `gStepBeamNode.c:71-145`):
  `gStepBeamNode.c:84-115` guards on `obj->id->id != obj->saved` (owner death/ID change only, never
  ordinary motion, and never writes `part->pos`); `:120-126` never sets `0x8000` (`flags & 2 == 0`), so
  `gStepBeamEntryTimers.c:118` never re-calls `gBuildRibbonBeamStrip`; `:129-136` steps strictly interior
  vertices `j = 1..part->count-1`; and `gDrawBeamNode.c:158-231` projects stored world vertices directly
  (`flags & 8 == 0`), reading `node->a`/`node->b` only for constant half-width `+0x1C` (`:230-231`).
  Target motion mid-beam does not move stored 0x0B ribbon or arc endpoints in retail.
- **Changes landed:**
  - `src/FutureCop.View/LevelWeapons.cs`: added `_beamRibbonNodes` (`Dictionary<Beam, List<BeamPrimitive>>`)
    populated once in `FireBeam` with the main `RibbonBeam` and each created `ChainArcBeam` prepended
    at index `0` (`gCreateRibbonBeam.c:190-191`, `gSpawnChainBeamArcs.c:187-212`), re-emitted unchanged
    by `UpdateBeamFrame` via `BeamPrimitives.InsertRange(0, nodes)` (preserving head-first order within
    a shot, across concurrent live 0x0B shots, and ahead of 0x0C tracers), and cleaned up on expiry.
  - `tests/FutureCop.Assets.Tests/BeamRibbonTracerTests.cs`: re-pinned the two order assertions moved by
    this verified fix (`TheSecondHalf0x0BHitSpawnsChainArcsButTheFirstHalfDoesNot` old `BeamPrimitives[0]=RibbonBeam`
    -> new second-half `BeamPrimitives[0]=ChainArcBeam, BeamPrimitives[1]=RibbonBeam`;
    `ALockedSecondHalf0x0BBeamDrawsTheArcsOnceAtTheShotAndNeverAgain` old `BeamPrimitives[0]=RibbonBeam`
    -> new `BeamPrimitives[0]=ChainArcBeam, BeamPrimitives[1]=RibbonBeam`), and added
    `ChainArcsPrependHeadFirstAheadOfRibbonAndKeepCreationEndpointsOnTargetMotion` covering two-arc
    `[arc1, arc0, mainRibbon]` order, stored-instance persistence, creation-endpoint immutability on
    mid-beam target/candidate motion, and newer-shot head prepend. No raster or split-screen golden
    digest moved.
- **Filtered test runs** (retail env `FC_REQUIRE_RETAIL=1`, `dotnet build -m:1 --no-incremental -v q`
  exit `0` with 0 errors, unpiped `dotnet test --no-build -m:1`):
  - `BeamRibbonTracerTests`: Failed `0`, Passed `14`, Skipped `0` (`rc=0`)
  - `BeamSweepEffectTests`: Failed `0`, Passed `6`, Skipped `0` (`rc=0`)
  - `LaserMuzzleBeamTests`: Failed `0`, Passed `8`, Skipped `0` (`rc=0`)
  - `EnemyBoltAndMuzzleTests`: Failed `0`, Passed `8`, Skipped `0` (`rc=0`)
  - `LevelSceneRasterGoldenTests`: Failed `0`, Passed `49`, Skipped `0` (`rc=0`)
  - `SplitScreenViewTests`: Failed `0`, Passed `20`, Skipped `0` (`rc=0`)
  - `PeriodicParticleEmitterTests`: Failed `0`, Passed `71`, Skipped `0` (`rc=0`)
  - `RocketSlotHitTests`: Failed `0`, Passed `19`, Skipped `0` (`rc=0`)
  - `SecondPlayerWeaponTests`: Failed `0`, Passed `8`, Skipped `0` (`rc=0`)
- **Mutation proof:** mutated `nodes.Insert(0, arcs[i]);` to `nodes.Add(arcs[i]);` in
  `src/FutureCop.View/LevelWeapons.cs` (sha256 `40b3e46407374e55d9f221c1fcc6d9ff7cccdd46a7c928c836a15c03a4c95892`),
  rebuilt `--no-incremental -m:1` (exit `0`), ran `BeamRibbonTracerTests` -> Failed `3`, Passed `11`,
  Skipped `0` (`rc=1`; failing `TheSecondHalf0x0BHitSpawnsChainArcsButTheFirstHalfDoesNot`,
  `ALockedSecondHalf0x0BBeamDrawsTheArcsOnceAtTheShotAndNeverAgain`, and
  `ChainArcsPrependHeadFirstAheadOfRibbonAndKeepCreationEndpointsOnTargetMotion`). Restored
  byte-identically (`sha256sum` `src/FutureCop.View/LevelWeapons.cs` before == after
  `6331f2e27cfe3508ef725c3a1dbadab3d4a1328ac1d0476114db0814edcefc81`), rebuilt `--no-incremental -m:1`
  (exit `0`), and re-ran all nine filtered classes green (`rc=0`).

## Status (2026-12-21, base bed40557de5e5f8b40eb3b9725e6be2fe75d8a26, task/1225-260b)

Attempt 2 of todo 260b landed the temporal RGB fade/auto-retire lifetime and the interior-vertex
drift of the stored 0x0B shot nodes on the production advance path. Environment as in the earlier
entries (`PATH` with `/home/kai-luni/.dotnet`, `FC_REQUIRE_RETAIL=1`,
`FC_RETAIL_DISC="$PWD/build/disc/files"`, `FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`);
`dotnet build -m:1 --no-incremental -v q` (exit 0, 0 errors) then unpiped
`dotnet test --no-build -m:1 --filter "FullyQualifiedName~<Class>"` on
`tests/FutureCop.Assets.Tests`; the unfiltered full suite was not run, the lead runs it at the
integrated head.

- **What landed** (all inside the task's allowed paths; no additional seams):
  - `src/FutureCop.View/BeamGeometry.cs`: `TessellateStrip` gained the out-parameter overload that
    also returns the s16 side buffer of `gBuildRibbonBeamStrip.c:377-384`
    (`shorts[i] = ((wobble >> 4) * arg10) >> 12`, interior vertices only, allocated only when
    arg10 != 0 per `gCreateRibbonBeam.c:158-163`); `RibbonBeam`/`ChainArcBeam` carry the mutable
    node state - `EntryColour` (the entry bytes +0x0C/+0x0D/+0x0E initialised from the node colour
    by `gBuildRibbonBeamStrip.c:184-186`), `Velocities`, `Retiring` (flags 0x1000) - and
    `DrawParams`, the creation record with the drained entry colour as its base.
  - `src/FutureCop.View/LevelWeapons.cs`: `FireBeam` stores the side buffer on the beam
    (`Beam.RingVelocities`) and marks the beam `NodeListLifetime`; `AdvanceBeams` runs one
    `gTickBeamNodeList` pass per call over the stored nodes - the `beam.Age == 0` call is the
    activation pass (`gTickBeamNodeList.c:66-73`, no step), later calls unlink nodes whose 0x1000
    was raised on the previous pass (`:58-63`) and step the rest via the new `StepBeamListNode`
    (`gStepBeamNode.c:117-145` with dt = `RetailClock.TicksPerFrame`): drain deltas `:118-120`
    (gradient steps stored s16 by `gCreateRibbonBeam.c:142-152`, read back as u16, times dt,
    >> 8), entry drain `gStepBeamEntryTimers.c:69-92` clamped at 0, activity `:100-117` (a channel
    counts only while its delta and its drained byte are non-zero), interior drift `:130-136`
    (`pos[j] += (vel[j] * dt) >> 3`, j = 1..count-1, ends never move), retire raise `:139-142`
    (flags 0x2001 bit 0 always set). A beam whose last node is unlinked takes the latched
    `Beam.Retire()`.
  - `src/FutureCop.View/Beam.cs`: `Expired` is now the fixed `LifeFrames` tail for the actions
    without beam-list nodes (0x0A/0x0C/0x0E) or the latched retire for a 0x0B shot.
  - `src/FutureCop.View/LevelScene.cs` (`QueueBeamGeometry`): ribbons and arcs are coloured from
    `DrawParams`, so the drained entry colour is what rasters; at creation it equals the node
    colour, so the first frame of a beam is byte-identical to before.
- **Stale pin updated (cause: the fixed tail this task replaces)**:
  `BeamRibbonTracerTests.ALockedSecondHalf0x0BBeamDrawsTheArcsOnceAtTheShotAndNeverAgain` looped
  `Beam.LifeFrames` (4) passes and then asserted `Assert.Empty(weapons.Beams)`. The drain life of
  the shipped column 0x32 record (colour 0x60, divisor 0x198 -> step 963 -> 18 per pass at dt 5) is
  the activation pass plus six steps (96, 78, 60, 42, 24, 6, 0) plus the unlink pass, so the loop
  now runs 7 emit passes and one final pass asserting empty primitives and empty beams. No
  assertion was weakened; the per-pass invariants (no new PRNG draws, stored arc ahead of stored
  ribbon) are unchanged.
- **LockedBeamBranch**: no test fails at this base with this implementation (5/5, rc 0). Attempt
  1's single failure came from its own `LevelScene` plumbing (it skipped the per-frame
  `AdvanceBeams` loop on solo frames and added one later call with the frame delta), which changed
  how often beams age per rendered frame; attempt 2 deliberately did not reproduce that plumbing,
  so there was no failing LockedBeamBranch pin to fix.
- **New production-path regressions** (`BeamRibbonTracerTests`, driving `TryFireSlot` +
  `AdvanceBeams`, the production firing/advance entries):
  - `ShippedRibbonFadesByTheGradientStepEachListPassAndRetiresWhenDrained`: the drawn base colour
    of the stored ribbon runs 96, 78, 60, 42, 24, 6, 0 over seven passes (18 per pass), the same
    node instance throughout, `beam.Age > Beam.LifeFrames` while alive, then empty primitives and
    empty beams on the unlink pass.
  - `ShippedRibbonInteriorVerticesDriftByTheirSideBufferWhileTheEndsStayPut`: after the activation
    pass the creation strip is unchanged; the first step moves every interior vertex by exactly
    `(vel * 5) >> 3` per component from the node's side buffer while both end vertices stay put.
- **Filtered counts** (Failed/Passed/Skipped, rc): `BeamRibbonTracerTests` 0/16/0 rc 0;
  `LockedBeamBranchTests` 0/5/0 rc 0; `BeamProductPathTests` 0/3/0 rc 0;
  `BeamRibbonTessellationTests` 0/5/0 rc 0; `LaserMuzzleBeamTests` 0/9/0 rc 0;
  `LevelSceneRasterGoldenTests` 0/49/0 rc 0. Safety net beyond the brief's list (still
  class-filtered, unpiped, all rc 0): `EnemyWeaponFireTests` 0/25/0, `PlayerSecondaryEffectTests`
  0/10/0, `SecondPlayerWeaponTests` 0/9/0, `SkyCaptainProjectileTests` 0/4/0,
  `LevelSceneRetirementTests` 0/5/0, `BeamGroundClipSpreadTests` 0/2/0, `BeamRadialSpreadTests`
  0/1/0, `RetirementChainHookTests` 0/13/0, `LobAndBeamTests` 0/16/0,
  `UnitHitAndDeathAnimationTests` 0/3/0, `BeamSweepEffectTests` 0/6/0, `EnemyBoltAndMuzzleTests`
  0/8/0. `tests/FutureCop.Gpu.Tests` builds clean (0 errors) as the change reaches the render path.
- **Digest attribution: no digest moved.** All 49 `LevelSceneRasterGoldenTests` outcomes are
  byte-identical to the base pins (frame-0 and frame-120 digests, orbit and chase variants, the
  point-tile diff counts). Cause: the fade/drift/retire touch only the stored 0x0B shot nodes
  (`_beamRibbonNodes`); the golden replays fire the boot primary (id 0x00, action 0x0A, which
  carries no beam-list nodes) and no 0x0B shot node is rendered on any pinned frame - any live 0x0B
  node on a pinned frame would have moved its digest (drained colour, drifted interior, longer
  life), and none did. Frame-0 digests contain no beams at all. Nothing was re-recorded.
- **Mutation witnesses** (both in `StepBeamListNode`, `src/FutureCop.View/LevelWeapons.cs`;
  sha256 of the file before each mutation and after the byte-identical restore:
  `2d7482fd97819ccb2ab866960d5884f88eedf8efe1f755726336edfea507d455` both times):
  - Fade: the R-channel drain shift `>> 8` -> `>> 7`; rebuild `--no-incremental` (0 errors),
    `BeamRibbonTracerTests` Failed 1, Passed 15, Skipped 0, rc 1
    (`ShippedRibbonFadesByTheGradientStepEachListPassAndRetiresWhenDrained`); restored
    byte-identically, rebuilt, 16/16 rc 0.
  - Drift: the X-component integration shift `>> 3` -> `>> 2`; rebuild (0 errors),
    `BeamRibbonTracerTests` Failed 1, Passed 15, Skipped 0, rc 1
    (`ShippedRibbonInteriorVerticesDriftByTheirSideBufferWhileTheEndsStayPut`); restored
    byte-identically (same sha256), rebuilt, 16/16 rc 0.
- **Findings recorded in `## Open`**: the dome-arc comment's "entry timers never initialised"
  claim is contradicted by `gBuildRibbonBeamStrip.c:184-186` at this base (dome arcs likely
  drain/retire by colour too - follow-up outside this task's paths); the 0x0C tracer pool lifetime
  and the exact `gFrameDelta` smoothing stay unported; the port's along-strip gradient has no
  counterpart in `gDrawBeamNode.c` (pre-existing pinned deviation; the fade drains its base).

## Status (2026-12-24, pkg/1228)

Open — the beam-node slice needed no change: temporal RGB fade/auto-retire and interior-vertex
velocity drift were already in the base (`7a34762`, `038d353`, `5afcc85`, ancestors of `bc2b6ed`).
Re-verified line-by-line against `gStepBeamNode.c:117-142`, `gStepBeamEntryTimers.c:69-118`,
`gBuildRibbonBeamStrip.c:377-384`: BeamRibbonTracer 16/16, LockedBeamBranch 5/5, BeamProductPath
3/3, Tessellation 5/5, LaserMuzzle 9/9, raster goldens 90/90 unmoved. Still open: primary-stream
draw order, lift-249, storage split, split-frame P1/P2 order, PRNG seed, legacy driver retirement,
and the dome-arc/tracer-pool lifetime follow-ups.
