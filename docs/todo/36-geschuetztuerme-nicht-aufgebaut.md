## Precinct Assault: some gun turrets are not built

## Goal

Make Precinct Assault playable in 1-player mode with the Sky Captain. This task is checked in exactly that mode.

## Problem

Some gun turrets are not standing; only grey remains are visible. The grey remains may be correct (e.g. destroyed or not yet erected state). The turrets must however exist at the start of the game and be reliably (re)built after some time.

## Evidence

Observation by Kai during the playtest of PR #22 (Precinct Assault, 1 player, Sky Captain). Affected turrets and positions have not been recorded yet; neither the cause nor the deviation from the PS1 original is proven. Related: Todo 24 (turrets too low).

Playtest after PR #45 (2026-12-01, head `6e2ab3d`, Precinct Assault, 1 player): "es gibt noch andere
geschuetze auf der map (precinct assault), die sehen irgendwie komisch aus und koennen nicht
aktiviert werden". So the grey/odd-looking turrets still exist after the early-spawn fix of Todo 112
(the first type-8 turret now appears on the retail tick) and they additionally cannot be activated at
all. Not yet recorded: which map, which turret positions, whether "activate" means the purchase /
arm action or the built state, and whether these turrets are the same family as the ones Todo 112
made appear early. The activation half of that report is tracked separately as Todo 120.

That report predates the animated type-11 actor path (`2fcc018`, 2026-12-12, Todo 228): the corner
compound emplacements it would have shown were neither loaded nor drawn at `6e2ab3d`. The *Startup
family census* below enumerates what the base `2274245` draws instead.

## Task

Compare the initial state and the build/rebuild logic of the turrets in the port with the PS1 original; clarify what the grey remains represent. Fix only proven deviations.

## Parity audit

- **.NET vs PS1 — lethal retirement path; startup families identified below.** The message cases 9/11/14 of `gHandleLinkedPropEntity.c:150-169` run the linked prop's own handler first — for the damage messages 11/14 that subtracts the hit from `unk1C` (`gEntityBaseHandler.c:98-100`, `gApplyEntityBaseDamage.c:100-114`) — and then copy that life onto the linked parts (`gHandleLinkedPropEntity.c:160`, `:168`), so a lethal hit on the gun hands the base a negative life too. Message 4 only sets bit 8 on those parts (`gHandleLinkedPropEntity.c:171-177`); bit 8 is the distance-cull bypass marker of the active-list build, which keeps a flagged node in the list regardless of distance (`gCullActiveEntitiesSolo.c:142`, `gCullActiveEntitiesSplit.c:140`), not a draw permission, and it leaves the life untouched. The deferred pass sends message 4 to every active entity with negative life (`gProcessDeferredEntityUpdates.c:54-60`); the type-11 base forwards it to the shared base handler (`gHandleType11EntityMessages.c:97-98`) and that handler retires (`gEntityBaseHandler.c:88-89`, `gRetireEntity.c:59`). Gun and base therefore leave in the same pass, and retail keeps no bare base after a lethal kill. `gRecordSpawnedUnitRetirement.c:120-126` releases the slot; `gUpdateRegisteredSpawners.c:70-76` evaluates the next spawn. The port has a separate linked base entity (`CsacUnitSpawner.cs:1498-1512`, `:1569-1583`), mirrors health to it (`CsacUnitSpawner.cs:372-402`), draws it and the gun in the unit pass (`LevelScene.cs:4996-5030`), and handles negative health in the deferred pass (`EntityLifecycle.cs:787-809`, `:243`, `:361-391`). It decrements the spawn count (`CsacUnitSpawner.cs:1611-1627`) and gates the timer (`CsacUnitSpawner.cs:1432-1439`), so “no rebuild machinery” is too broad. The earlier startup census below did not find a bare gun base; it is a measurement at `2274245`, not a fresh visual comparison.
- **Resolution.** Map each reported location to a retail record and compare the first spawn tick, base variant/flags and slot timer through death and replacement. Preserve retail's linked base lifecycle and real slot/script timing rather than adding an unconditional rebuild timer. Share any remaining destroyed-state question with Todo 68; leave activation diagnosis to Todo 120.
- **Reuse.** `leaf_scene_harness.c` (`80061020`) for retirement counters, `spawner_path_harness.c` and `csac-spawner.vectors` for slot timing, and `TurretDamageTests.PlayerProjectileHittingStandingTurretBaseDamagesTheTurret` as the entry point.
- **New tests.** Start a real CONFT frame sequence, damage the gun below zero, then assert deferred death of gun and base in one pass (`gProcessDeferredEntityUpdates.c:54-60`), released slot, no early spawn and exactly one replacement on the retail tick. Compare rendered frames of the same location in the standing and destroyed states; a draw counter alone cannot explain the reported grey geometry.

## Startup family census

Base `2274245`: every turret-like object of CONFT that is drawn at level load was enumerated from the
disc through the production loaders (`MissionEntities.Load`, `LevelScene` with `EnableCsacSpawner`)
and through the production draw pass (`LevelScene.Render`), then matched against the handler the C
routes its type to. The rule that decides the whole question: the C spawns a separate type-11 base
child only for the types `8`, `0x21` and `0x24` (`gInitObjectFromDef.c:280-301`), always together
with the parent that carries the gun model, and it never spawns a gun child for a bare type-11
record (`gHandleType11EntityMessages.c:60-100`, draw in `gEntityBaseHandler.c:83-87`).

| Family | CONFT records | Drawn at level load | Bare base retail-correct? |
| --- | --- | --- | --- |
| Type-8 `Csac` gun, standing (`tSAC` +0x10 = 0) | 16: 14, 18-23, 25-31, 36, 38 | base Cobj 21 plus gun Cobj 20 in the unit draw pass (`LevelScene.cs:4996-5030`) | no bare state in the census: `gInitObjectFromDef.c:280-301` spawns the base as the child of the gun's own entity |
| Type-8 `Csac` gun, paused (`tSAC` +0x10 bit 0) | 16: 45, 85, 157, 158, 162, 176, 180, 182, 184, 198, 199, 202, 203, 217, 220, 224 | nothing | yes: `gUpdateRegisteredSpawners.c:70` skips the timer branch while flags bit 0 is set and only command 0x46 with a non-zero argument clears it (`gApplyRegisteredSpawnerCommand.c:47-56`), so retail creates no entity at all - gun and base both absent |
| `Cact` linked props, kinds 6/8/30/33/36 (the only records besides 8/0x21/0x24 that get a type-11 base child at `obj+0x104`, `gGetEntityHandlerForType.c:64-69`) | none in CONFT | - | not applicable: the family does not exist in this mission |
| Type-0x24 `Csac` outposts | 32: 13, 40, 41, 42, 44, 46, 61, 112, 113, 118, 119, 148, 165, 181, 209, 216, 265-280 | parent Cobj 31 plus child Cobj 32 (`LevelScene.cs:4905-4924`) | yes: an outpost carries no gun by design; `gInitObjectFromDef.c:280-301` gives it the type-11 part, `:326-336` the capture latch |
| `Cact` type-11 emplacement, animated (model 28) | 16: 245-248, 250-261 | `CactType11Entity` through the animated actor pass (`LevelScene.cs:5073-5081`) | yes: the handler spawns no child, the emplacement art is one model (`gEntityBaseHandler.c:83-87`) |
| `Cact` type-11 emplacement, clip-less sign (models 40/41 and 29) | 8: 10, 11, 17, 32, 147, 168, 190, 212 | static terrain signs (`LevelSceneTerrainSigns.cs:15-39`, `:44-55`) | yes, the same single-model art |
| Destroyed-state base | none at level load | not drawn separately | no separate state: the lethal case copies the gun's negative life onto the base (`gHandleLinkedPropEntity.c:150-169`), so gun and base retire in the same deferred pass (`gProcessDeferredEntityUpdates.c:54-60`, `gEntityBaseHandler.c:88-89`) |

Measured on the production path at this base:

- 900 solo frames after load: the 16 standing records are live, each with `LinkedTurret` base Cobj 21
  and gun Cobj 20 and vertices on both. The 16 paused slots still carry flags `0x0001`, timer 7500 and
  `TotalSpawned` 0, and no unit of those ids exists at any frame.
- View from `(683520, 1078264)` (paused slot 157 beside outpost 113): `SpawnedCsacUnitPrimitives` 0,
  `CactType11Primitives` 29, `ScenePropPrimitives` 12 - the compound shows its emplacement art and
  neither a gun nor a base.
- View from `(605680, 761904)` (record 14): `SpawnedCsacUnitPrimitives` 119 - the standing guns draw
  base and gun.
- 16 live `CactType11Entity` (model 28), 8 clip-less type-11 sign records, 32 objectives with a
  `ChildPart` and model 31/32, and zero `Cact` records of the linked-prop kinds 6/8/30/33/36.
- The todo-120 readings hold here unchanged: the type-8 corner half is paused by the `tSAC` flag, and
  the compound emplacements are drawn through the animated actor pass.

**Verdict at `2274245`.** The census found no loaded family drawing a base without its gun; it did not identify the reported objects or establish what a later interactive playtest will show. The
turret-shaped objects of the corner compounds are the type-11 emplacement art (retail-correct,
inert by design, Todo 120) and the capturable outposts; the paused type-8 slots contribute no
geometry in retail and in the port. The post-kill state does not show a bare base either: the gun's
negative life reaches the base (`gHandleLinkedPropEntity.c:150-169`) and both retire in one deferred
pass (`gProcessDeferredEntityUpdates.c:54-60`, `gEntityBaseHandler.c:88-89`).

## Acceptance

- At the start of the game all turrets that stand in the original are standing.
- A turret in the grey state is rebuilt after the time proven in the original.
- A regression test covers initial state and rebuild and fails without the fix.

## Status (2026-12-20, base `408f4a3`, task/1223-36)

Re-verified on branch `task/1223-36` at package base `408f4a35b098e9dec046a80763ac8a29359723c0` (docs-only; `src/` and `tests/` byte-identical to the base at commit time). The behaviour evidence is unchanged from `7bcba6b`: the startup test from commit `860bd6f` still checks all 16 retail gun records including records 14 and 23, and the lifecycle tests still exercise retirement, slot release and replacement on the retail timer. This is targeted code evidence, not a new visual census or playtest; the reported objects remain unidentified and only Kai's personal playtest and the direct PS1 timing replay remain open (see `## Open`). The full retail suite is an integrated-head check owned by the orchestrator, not run here.

Built `tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj` with `-m:1 --no-incremental` (exit 0, 26 warnings, 0 errors) under `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`, `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`. Each class was run separately with `dotnet test ... --no-build -m:1 --filter "FullyQualifiedName~<ClassName>"`, the exit code captured on the line immediately after the command:

- Baseline, unmutated: `TurretDamageTests` exit 0 — Failed 0, Passed 1, Skipped 0, Total 1; `TurretLifecycleTests` exit 0 — Failed 0, Passed 5, Skipped 0, Total 5; `EntityCommandEntryPassTests` exit 0 — Failed 0, Passed 16, Skipped 0, Total 16.
- Witness mutation: removed the matching-slot `TotalSpawned--` decrement loop (with its `targetId` local) from `CsacUnitSpawner.RecordSpawnedUnitRetirement` (`src/FutureCop.Game/CsacUnitSpawner.cs:1621-1626`). Sha256 pair: pre-mutation `e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76`, mutant `5bf3195228f6c1f7ab7df9168dc4c0b25a9bbb3d8354f2acb50d65f4af54ed53` (byte-identical to the `b4207f1a` witness mutant). After a successful `--no-incremental -m:1` rebuild (exit 0), the filtered `TurretLifecycleTests` run exited 1 — Failed 2, Passed 3, Skipped 0, Total 5: `LethalPlayerFireRetiresGunAndShellAndRebuildsAfterThePausedTimer` (`TurretLifecycleTests.cs:67`) and `PurchaseInputOnTheConftSignEnablesTheRecord85TurretAndItRebuilds` (`TurretLifecycleTests.cs:192`) both failed with `Assert.Equal` Expected 0, Actual 1 on `slot.TotalSpawned`.
- Restore: `git checkout -- src/FutureCop.Game/CsacUnitSpawner.cs` returned the sha256 to `e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76`, identical to the pre-mutation value; a forced `--no-incremental -m:1` rebuild exited 0 and the same filters exited 0 — `TurretLifecycleTests` Failed 0, Passed 5, Skipped 0, Total 5; `TurretDamageTests` Failed 0, Passed 1, Skipped 0, Total 1; `EntityCommandEntryPassTests` Failed 0, Passed 16, Skipped 0, Total 16. Other historical mutations were not repeated.

Citations re-read at this base and surviving unchanged: all `CsacUnitSpawner.cs` pins (`:372-402`, `:1367-1404`, `:1412-1443`, `:1432-1439`, `:1451-1594`, `:1498-1512`, `:1569-1583`, `:1611-1627`, witness `:1621-1626`), `PurchasePadSystem.cs:901-918` and `:929-954`, `EntityLifecycle.cs:237-249`, `:243`, `:361-391`, `:787-809`, `:842-857`, `LevelSceneTerrainSigns.cs:15-39` and `:44-55`, the test pins (`TurretLifecycleTests.cs:25-228`, `:325-335`; `TurretDamageTests.cs:14-58`; `EntityCommandEntryPassTests.cs:371-418`) and every cited PS1 C `file:line` (`gHandleLinkedPropEntity.c:150-169`, `:160`, `:168`, `:171-177`; `gEntityBaseHandler.c:83-87`, `:88-89`, `:98-100`; `gApplyEntityBaseDamage.c:100-114`; `gCullActiveEntitiesSolo.c:142`; `gCullActiveEntitiesSplit.c:140`; `gProcessDeferredEntityUpdates.c:54-60`; `gHandleType11EntityMessages.c:60-100`, `:97-98`; `gRetireEntity.c:59`; `gRecordSpawnedUnitRetirement.c:120-126`; `gUpdateRegisteredSpawners.c:70-76`; `gInitObjectFromDef.c:280-301`, `:326-336`; `gApplyRegisteredSpawnerCommand.c:47-56`; `gGetEntityHandlerForType.c:64-69`; `gInterpretEntityScript.c:379-384`, `:395-397`; `gProcessTriggerEntityCommands.c:65-78`; `gTestMapZoneTrigger.c:110-113`; `gDispatchQueuedEntityCommands.c:106-110`).

Re-pinned at this base — the only cited file that changed since `7bcba6b` is `src/FutureCop.View/LevelScene.cs` (net -19 lines, all diff hunks above the draw pass), so the three LevelScene pins moved up by exactly 19 lines; the living citations in the parity audit, the startup family census table and `## Open` now carry the new numbers (the census measurement base stays `2274245`; the dated Status blocks below keep their own-base pins):

| Citation | Old pin (`7bcba6b`) | New pin (`408f4a3`) | Symbol now named |
| --- | --- | --- | --- |
| Outpost parent+child draw | `LevelScene.cs:4924-4943` | `LevelScene.cs:4905-4924` | `if (_objectives is { } objectives)` loop queueing the parent model and the `ChildPart` model |
| `SpawnedCsacUnit` base+gun unit pass | `LevelScene.cs:5015-5049` | `LevelScene.cs:4996-5030` | `if (_entities is { Units.Count: > 0 } entities)` loop drawing `unit.LinkedBase` and the gun |
| `CactType11Entity` animated actor draw | `LevelScene.cs:5092-5100` | `LevelScene.cs:5073-5081` | `int cactType11 = 0;` loop through `CactType11Primitives = cactType11;` |

No cited symbol is gone and no citation names a different function at this base; no factual contradiction with the entry was found. Remaining Open criteria: only Kai's personal playtest / live visual check in the running game and the direct PS1 emulator replay of the rebuild timing.

## Status

Re-verified on branch `task/1219-36` at package base `7bcba6b137c1bcf2be8a763082ce01bca64359d2` (docs-only). The existing startup test from commit `860bd6f` checks all 16 retail gun records including records 14 and 23, while the lifecycle tests exercise retirement and replacement. This is targeted code evidence, not a new visual census or playtest. The reported objects remain unidentified; the personal playtest and direct PS1 timing replay remain open below. The full retail suite is an integrated-head check owned by the orchestrator, not run here.

Built `tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj` with `-m:1` (exit 0, 27 warnings, 0 errors), with `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`, and `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`. Each class was run separately with `dotnet test ... --no-build -m:1 --filter "FullyQualifiedName~<ClassName>"`:

- `TurretDamageTests`: exit 0 — Failed 0, Passed 1, Skipped 0, Total 1.
- `TurretLifecycleTests`: exit 0 — Failed 0, Passed 5, Skipped 0, Total 5.
- `EntityCommandEntryPassTests`: exit 0 — Failed 0, Passed 16, Skipped 0, Total 16.

Witness at this base: remove the matching-slot `TotalSpawned--` loop in `CsacUnitSpawner.RecordSpawnedUnitRetirement` (`src/FutureCop.Game/CsacUnitSpawner.cs:1621-1626`). After a successful `--no-incremental -m:1` build, the filtered `TurretLifecycleTests` run exited 1 — Failed 2, Passed 3, Skipped 0, Total 5: `LethalPlayerFireRetiresGunAndShellAndRebuildsAfterThePausedTimer` and `PurchaseInputOnTheConftSignEnablesTheRecord85TurretAndItRebuilds` failed at `TurretLifecycleTests.cs:67` and `:192` respectively (slot count expected 0, actual 1). The mutant sha256 was `7de8bf4a46483a69919d509ceafc91aaf930a692136fd06acac9dac6f53d145e`. After `git checkout --` the source sha256 before and after matched: `e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76`; a forced `--no-incremental -m:1` rebuild exited 0 and the same filter exited 0 — Failed 0, Passed 5, Skipped 0, Total 5. Other historical mutations were not repeated.

Port citations checked at this base: `CsacUnitSpawner.cs:372-402`, `:1367-1404`, `:1412-1443`, `:1451-1594`, `:1611-1627`; `PurchasePadSystem.cs:901-918`, `:929-954`; `EntityLifecycle.cs:237-249`, `:361-391`, `:787-809`, `:842-857`; `LevelScene.cs:4924-4943`, `:5015-5049`, `:5092-5100`; `LevelSceneTerrainSigns.cs:15-39`, `:44-55`; tests `TurretLifecycleTests.cs:24-228`, `:325-335`, `TurretDamageTests.cs:13-58`, `EntityCommandEntryPassTests.cs:370-418`. The older statement that gun and base are one entity is superseded: the current port creates a separate linked base, even though both are submitted from the unit draw pass.

## Earlier status: base `b4207f1a`

Re-verified at package base `b4207f1a9496e15ad40f157aca92b670111e00ef` (2026-12-18, docs-only verification, no `src/` or `tests/` changes): code acceptance still holds (`InitialSceneSpawnsTheSixteenRetailGunRecords`, commit `860bd6f`, pins the 16 retail gun records and the two positions at `(605680, 761904)` and `(605680, 721456)` omitted by the earlier count of 14; `LethalPlayerFireRetiresGunAndShellAndRebuildsAfterThePausedTimer` and `PurchaseInputOnTheConftSignEnablesTheRecord85TurretAndItRebuilds` pin retirement, slot release, and replacement on the timer wrap of `gUpdateRegisteredSpawners.c:70-76`). Only Kai's personal playtest in the running game remains open.

Filtered test runs at base `b4207f1a9496e15ad40f157aca92b670111e00ef` (`FC_REQUIRE_RETAIL=1`, `tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj` built with `-m:1`, then `dotnet test --no-build -m:1 --filter FullyQualifiedName~<ClassName>`):

- `TurretDamageTests`: exit 0 — Failed: 0, Passed: 1, Skipped: 0, Total: 1 (`455 ms`)
- `TurretLifecycleTests`: exit 0 — Failed: 0, Passed: 5, Skipped: 0, Total: 5 (`59 s`)
- `EntityCommandEntryPassTests`: exit 0 — Failed: 0, Passed: 16, Skipped: 0, Total: 16 (`1 s`)

Mutation witness reproduced at base `b4207f1a9496e15ad40f157aca92b670111e00ef` on `src/FutureCop.Game/CsacUnitSpawner.cs`:

- Pre-mutation `src/FutureCop.Game/CsacUnitSpawner.cs` sha256: `e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76`. Earlier `Status` hashes for this file (`a99d2d26…93834b` at `2274245` and `c1f82042…7dfb017b` at `ca2aa8d`) are stale at `b4207f1a` (already superseded by `e84662bd…74da76` at `4fd6bf67`). `src/FutureCop.Game/PurchasePadSystem.cs` sha256 is `1292e9d6b17e6c620a6518f54c10396a40712805162ea07b074b093c1a5df902`, matching the `ca2aa8d` hash, though its mutations were not re-run in this pass.
- Temporary mutation: removing the `TotalSpawned--` decrement loop from `CsacUnitSpawner.RecordSpawnedUnitRetirement` (`src/FutureCop.Game/CsacUnitSpawner.cs:1611-1627`, mutated sha256 `5bf3195228f6c1f7ab7df9168dc4c0b25a9bbb3d8354f2acb50d65f4af54ed53`), rebuilt with `--no-incremental -m:1`, and re-tested on `TurretLifecycleTests`: exit 1 — Failed: 2, Passed: 3, Skipped: 0, Total: 5 (`13 s`). Both `LethalPlayerFireRetiresGunAndShellAndRebuildsAfterThePausedTimer` (`TurretLifecycleTests.cs:67`) and `PurchaseInputOnTheConftSignEnablesTheRecord85TurretAndItRebuilds` (`TurretLifecycleTests.cs:192`) failed with `Assert.Equal` `Expected: 0, Actual: 1` on `slot.TotalSpawned`.
- Restore and green re-run: restored `src/FutureCop.Game/CsacUnitSpawner.cs` via `git checkout --`, `touch`ed it, rebuilt with `--no-incremental -m:1`, and re-ran `TurretLifecycleTests`: exit 0 — Failed: 0, Passed: 5, Skipped: 0, Total: 5 (`39 s`). Post-restore sha256: `e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76` (byte-identical to pre-mutation).
- Earlier mutations quoted at prior bases (`2274245` / `ca2aa8d` / `4fd6bf67` — suppressing record 14 in `TrySpawn`, no-op `0x46` in `CsacUnitSpawner.ApplyCommand`, no-op enable arm in `PurchasePadSystem.ApplyPadCommand7A`, dropping `case 0x7A` in `PurchasePadSystem.ProcessPadCommands`) were not re-run at `b4207f1a`.

Re-pinned citations at `b4207f1a` (historical record; the audit and census citations above are now re-pinned to `7bcba6b`):

- `src/FutureCop.Game/CsacUnitSpawner.cs`: `ApplyCommand` `:1367-1404` (`CommandSetEnabled` / `0x46` at `:1372-1385`), `Drain` `:1412-1443` (timer gate `:1432`), `TrySpawn` `:1451-1594`, `RecordSpawnedUnitRetirement` `:1611-1627` (re-pins stale `:1404-1409` and `:1250`).
- `src/FutureCop.Game/PurchasePadSystem.cs`: `ApplyPadCommand7A` `:901-918`, `ProcessPadCommands` `:929-954`.
- `src/FutureCop.Game/EntityLifecycle.cs`: `BaseHandler` case 4 `:243`, `RetireBase`/`Retire` `:361-391` (re-pins stale `:235` and `:353-382`).
- `src/FutureCop.View/LevelScene.cs`: `SpawnedCsacUnit` base+gun draw `:5023-5049`, outpost parent+child draw `:4924-4943`, `CactType11Entity` draw `:5092-5100` (re-pins stale `:4319-4337`, `:4219-4240`, `:4365-4376`; `src/FutureCop.View/LevelSceneTerrainSigns.cs:15-39` survives).
- PS1 C citations in `/home/kai-luni/git/future-cop-lapd-ps1` verified unchanged: `gUpdateRegisteredSpawners.c:70-76`, `gRecordSpawnedUnitRetirement.c:120-126`, `gInterpretEntityScript.c:379-384` and `:395-397`, `gProcessTriggerEntityCommands.c:65-78`, `gApplyRegisteredSpawnerCommand.c:47-56`, `gHandleLinkedPropEntity.c:150-169` and `:171-177`, `gCullActiveEntitiesSolo.c:142`, `gCullActiveEntitiesSplit.c:140`, `gProcessDeferredEntityUpdates.c:54-60`, `gHandleType11EntityMessages.c:97-98`, `gEntityBaseHandler.c:88-89`, `gRetireEntity.c:59`, `gTestMapZoneTrigger.c:110-113`, `gDispatchQueuedEntityCommands.c:106-110`.

Purchase input of record 85 (established at `ca2aa8d`, still pinned by `PurchaseInputOnTheConftSignEnablesTheRecord85TurretAndItRebuilds` at `b4207f1a`): the paused slot holds flags `0x0001` and timer 7500 while inactive, and P2's L1 press on the CONFT sign Cact 152 triggers pool block `0x147`, sending `gSendCommandByTag(149, 0x7A, 1)` (`gInterpretEntityScript.c:379-384`), which pad 149 consumes via message 6 (`gProcessTriggerEntityCommands.c:65-78`) to run its slot-2 block `0x172` -> `0x7A` on pad 153 -> slot-2 block `0x1B2` (shared tail of pad 149's `0x197`) -> `gApplySpawnerCommandById(85, 0x46, 1)` (`gInterpretEntityScript.c:395-397`, `gApplyRegisteredSpawnerCommand.c:47-56`). That clears the pause bit and timer so the next drain spawns the unit at the authored pose; lethal fire retires both gun and shell in one deferred pass and rebuilds on the timer wrap at the same pose. (Earlier note attributing this command to script 1450 was stale: `1450`/`0x5AA` is pad 215's slot-2 block for records 220 and 224.)

Manual playtest items still open for Kai in the running game (`tools/FcMainMenu`, Precinct Assault, 1 player, Sky Captain):

- At mission start, drive past every turret emplacement of the base: each turret that stands in the PS1 original must stand here, base plus gun. Record any bare grey base and compare its location and state with retail (*Open*).
- Check `(605680, 761904)` and `(605680, 721456)` (CSAC records 14 and 23): both must carry a gun, not a base alone.
- Shoot one turret until base and gun disappear, then wait its authored respawn delay: it must come back standing at the same pose.
- For every grey or odd-looking object that stays inert, note map, position and whether it accepts fire: the two objects inspected near spawn so far are type-`0x24` outposts with their linked parts, not this todo's type-8 guns.

## Open

- **Personal playtest / live visual check (untested):** No interactive `tools/FcMainMenu` playtest or visual comparison was run at `408f4a3`. Neither the PR #22 nor the PR #45 playtest recorded map positions or a matching PS1 original frame, so the exact reported objects still cannot be named; the two inspected objects near spawn are `Type 0x24` outposts and their linked parts, not `Type 8` turrets, and the *Startup family census* above (from `2274245`) is historical evidence, not a new visual comparison.
- **Emulator replay of rebuild timing (untested):** Rebuild delay and replacement timing are evidenced by the PS1 C lifecycle comparison (`gUpdateRegisteredSpawners.c:70-76`, `gRecordSpawnedUnitRetirement.c:120-126`) and the port's `TurretLifecycleTests`, not by a direct PS1 emulator replay of the death-to-rebuild interval.
- **Scope covered by automated tests at `408f4a3`:**
  - `TurretLifecycleTests` (`TurretLifecycleTests.cs:25-228`, `:325-335`) checks the 16 standing retail gun records at startup, record 21 from load actions and player fire through gun retirement, slot release and replacement at the authored pose, plus record 85 via a constructed P2 purchase input on sign Cact 152 through lethal fire, a primitive draw drop and timer-wrap rebuild. This P2-assisted fixture is not a Sky Captain solo-input playtest, and its draw counts are not a visual comparison.
  - `TurretDamageTests` (`TurretDamageTests.cs:14-58`) covers slot-1 player projectile damage against record 21's standing base hit volume.
  - `EntityCommandEntryPassTests` (`EntityCommandEntryPassTests.cs:371-418`) covers `gDispatchQueuedEntityCommands` including CONFT Cact 151's slot-2 script and its four tagged `0x3D` retires.
- **Post-kill bare base (no demonstrated deviation in the tested lethal path):** Message 4 does not carry a draw permission (`gHandleLinkedPropEntity.c:171-177` sets only bit 8, the distance-cull bypass marker of `gCullActiveEntitiesSolo.c:142` and `gCullActiveEntitiesSplit.c:140`). A lethal hit copies the gun's negative life onto the base (`gHandleLinkedPropEntity.c:150-169`), so both take message 4 in the same deferred pass (`gProcessDeferredEntityUpdates.c:54-60` -> `gHandleType11EntityMessages.c:97-98` -> `gEntityBaseHandler.c:88-89` -> `gRetireEntity.c:59`). The port mirrors health to its separate base (`src/FutureCop.Game/CsacUnitSpawner.cs:372-402`), draws base and gun in the unit pass (`src/FutureCop.View/LevelScene.cs:4996-5030`) and retires negative-health entities (`src/FutureCop.Game/EntityLifecycle.cs:787-809`, `:243`, `:361-391`). Earlier analysis found neither non-lethal retire path (`gTestMapZoneTrigger.c:110-113` node flag 1; command `0x3D` in `gDispatchQueuedEntityCommands.c:106-110` from the 16 compound trigger attachments) targets any standing or paused type-8 gun in CONFT, and pad 152's slot-2 offset 1807 is the pool's final zero byte. Do not add a persistent base on inference.
- **Startup gun count context:** An earlier replay from the original CONFT loadout at the first sampled live tick (8371) and frame 8623 showed all 16 standing guns (records 14, 18–23, 25–31, 36, 38), correcting the earlier count of 14 that omitted retail gun IDs 81 and 83 at `(605680, 761904)` and `(605680, 721456)` (records 14 and 23); `InitialSceneSpawnsTheSixteenRetailGunRecords` pins this set and both positions in the port.
