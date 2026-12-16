# Precinct Assault: some gun turrets are not built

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

- **.NET vs PS1 — no destroyed-state deviation; startup families identified below.** The message cases 9/11/14 of `gHandleLinkedPropEntity.c:150-169` run the linked prop's own handler first — for the damage messages 11/14 that subtracts the hit from `unk1C` (`gEntityBaseHandler.c:98-100`, `gApplyEntityBaseDamage.c:100-114`) — and then copy that life onto the linked parts (`gHandleLinkedPropEntity.c:160`, `:168`), so a lethal hit on the gun hands the base a negative life too. Message 4 only sets bit 8 on those parts (`gHandleLinkedPropEntity.c:171-177`); bit 8 is the distance-cull bypass marker of the active-list build, which keeps a flagged node in the list regardless of distance (`gCullActiveEntitiesSolo.c:142`, `gCullActiveEntitiesSplit.c:140`), not a draw permission, and it leaves the life untouched. The deferred pass sends message 4 to every active entity with negative life (`gProcessDeferredEntityUpdates.c:54-60`); the type-11 base forwards it to the shared base handler (`gHandleType11EntityMessages.c:97-98`) and that handler retires (`gEntityBaseHandler.c:88-89`, `gRetireEntity.c:59`). Gun and base therefore leave in the same pass, and retail keeps no bare base after a lethal kill. `gRecordSpawnedUnitRetirement.c:120-126` releases the slot; `gUpdateRegisteredSpawners.c:70-76` evaluates the next spawn. The port keeps gun and base in one unit, draws both from it (`LevelScene.cs:4319-4337`) and retires the unit on message 4 (`EntityLifecycle.cs:235`, `:353-382`), so it matches retail. It also decrements the spawn count (`CsacUnitSpawner.cs:1404-1409`) and gates the timer the same way (`CsacUnitSpawner.cs:1250`), so “no rebuild machinery” is too broad. The startup state itself is enumerated in *Startup family census* below: no loaded family can draw a base without its gun, so the destroyed state does not explain the report either.
- **Resolution.** Map each reported location to a retail record and compare the first spawn tick, base variant/flags and slot timer through death and replacement. Model the base lifecycle separately from the gun only where retail does (the type-0x24 outpost, which carries no gun), and reuse the real slot/script timing rather than adding an unconditional rebuild timer. Share any remaining destroyed-state question with Todo 68; leave activation diagnosis to Todo 120.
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
| Type-8 `Csac` gun, standing (`tSAC` +0x10 = 0) | 16: 14, 18-23, 25-31, 36, 38 | base Cobj 21 plus gun Cobj 20 of the same unit (`LevelScene.cs:4319-4337`) | no bare state: `gInitObjectFromDef.c:280-301` spawns the base as the child of the gun's own entity |
| Type-8 `Csac` gun, paused (`tSAC` +0x10 bit 0) | 16: 45, 85, 157, 158, 162, 176, 180, 182, 184, 198, 199, 202, 203, 217, 220, 224 | nothing | yes: `gUpdateRegisteredSpawners.c:70` skips the timer branch while flags bit 0 is set and only command 0x46 with a non-zero argument clears it (`gApplyRegisteredSpawnerCommand.c:47-56`), so retail creates no entity at all - gun and base both absent |
| `Cact` linked props, kinds 6/8/30/33/36 (the only records besides 8/0x21/0x24 that get a type-11 base child at `obj+0x104`, `gGetEntityHandlerForType.c:64-69`) | none in CONFT | - | not applicable: the family does not exist in this mission |
| Type-0x24 `Csac` outposts | 32: 13, 40, 41, 42, 44, 46, 61, 112, 113, 118, 119, 148, 165, 181, 209, 216, 265-280 | parent Cobj 31 plus child Cobj 32 (`LevelScene.cs:4219-4240`) | yes: an outpost carries no gun by design; `gInitObjectFromDef.c:280-301` gives it the type-11 part, `:326-336` the capture latch |
| `Cact` type-11 emplacement, animated (model 28) | 16: 245-248, 250-261 | `CactType11Entity` through the animated actor pass (`LevelScene.cs:4365-4376`) | yes: the handler spawns no child, the emplacement art is one model (`gEntityBaseHandler.c:83-87`) |
| `Cact` type-11 emplacement, clip-less sign (models 40/41 and 29) | 8: 10, 11, 17, 32, 147, 168, 190, 212 | static terrain signs (`LevelSceneTerrainSigns.cs:15-40`) | yes, the same single-model art |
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

**Verdict.** No loaded family can draw a base without its gun, so a bare base at startup is not a
port state at all and this todo's report is not reproducible from the loadout at this base. The
turret-shaped objects of the corner compounds are the type-11 emplacement art (retail-correct,
inert by design, Todo 120) and the capturable outposts; the paused type-8 slots contribute no
geometry in retail and in the port. The post-kill state does not show a bare base either: the gun's
negative life reaches the base (`gHandleLinkedPropEntity.c:150-169`) and both retire in one deferred
pass (`gProcessDeferredEntityUpdates.c:54-60`, `gEntityBaseHandler.c:88-89`).

## Acceptance

- At the start of the game all turrets that stand in the original are standing.
- A turret in the grey state is rebuilt after the time proven in the original.
- A regression test covers initial state and rebuild and fails without the fix.

## Status

Code acceptance met (`InitialSceneSpawnsTheSixteenRetailGunRecords`, `860bd6f`, pins the sixteen
retail gun records and the two positions the earlier count of 14 omitted;
`LethalPlayerFireRetiresGunAndShellAndRebuildsAfterThePausedTimer` and
`PurchaseInputOnTheConftSignEnablesTheRecord85TurretAndItRebuilds` pin the retirement, the slot
release and the replacement on the timer wrap of `gUpdateRegisteredSpawners.c:70-75`; the first goes
red when record 14 is suppressed in the production `TrySpawn`, the latter two when the retirement
decrement of `gRecordSpawnedUnitRetirement` is removed); only Kai's personal playtest remains.

Re-proved one mutation at a time on base `2274245` (`src/FutureCop.Game/CsacUnitSpawner.cs`,
sha256 `a99d2d26…93834b` before and after every run): suppressing record 14 in the production
`TrySpawn` (`e2938aae…b37a74c`) fails `InitialSceneSpawnsTheSixteenRetailGunRecords` (0 passed, 1
failed); removing the retirement decrement (`03fc19ff…122e3bcf`) fails the lethal-fire and the
purchase test (3 passed, 2 failed); making the command-0x46 enable path a no-op (`602d1a22…fbbd76a`)
fails the purchase test (4 passed, 1 failed). After each restore all five `TurretLifecycleTests`
pass.

Purchase input of record 85 (this round, base `ca2aa8d`): the paused slot holds flags `0x0001` and
timer 7500 for 2000 frames, and only P2's L1 press on the CONFT sign Cact 152 makes the record-85
turret appear. The chain is measured, not inferred: the sign's pool block 0x147 (pad 152 slot 0)
sends `gSendCommandByTag(149, 0x7A, 1)` (`gInterpretEntityScript.c:379-384`), message 6 of pad 149
consumes the pair (`gProcessTriggerEntityCommands.c:65-78`), clears its `tACT +0x28` bit 0x10 and
runs its slot-2 block 0x172, which hands 0x7A to pad 153, whose slot-2 block 0x1B2 - the shared tail
of pad 149's slot-0 block 0x197 - runs `gApplySpawnerCommandById(85, 0x46, 1)`
(`gInterpretEntityScript.c:395-397`, `gApplyRegisteredSpawnerCommand.c:47-56`). The pause bit and
the timer are cleared, the next drain of `gUpdateRegisteredSpawners.c:70-76` spawns the unit in mode
1 at the authored pose, and the test then pins the deferred death of gun and shell, the draw drop of
exactly this unit's two `QueueModel` submissions, and the replacement on the timer wrap at the same
pose. The earlier note that "script 1450" carries this command was wrong: 1450 (0x5AA) is pad 215's
slot-2 block, which enables records 220 and 224; record 85's enable is the 0x1B2/0x197 block above.

Mutations of this round, one at a time, each restored byte-identically and re-run green afterwards:
making the command-0x46 enable path a no-op in `CsacUnitSpawner.ApplyCommand`
(`CsacUnitSpawner.cs` sha256 `c1f82042…7dfb017b` before and after) fails the purchase-input test
(4 passed, 1 failed, 696 ms); making the enable arm of `ApplyPadCommand7A` a no-op
(`PurchasePadSystem.cs` sha256 `1292e9d6…5df902` before and after) fails it (4 passed, 1 failed);
dropping the `case 0x7A` consumer of `ProcessPadCommands` (`PurchasePadSystem.cs` mutated
`c2ea4546…b381b5a1`) fails it (4 passed, 1 failed).

The report's grey objects are covered by the *Startup family census* above: no family drawn at
level load can show a base without its gun, so the visible turret-like objects are retail-correct
emplacement art (Todo 120) and outposts, and the paused type-8 slots draw nothing by design. What
stays open is Kai's playtest.

In the running game (`tools/FcMainMenu`, Precinct Assault, 1 player, Sky Captain):

- At mission start, drive past every turret emplacement of the base: each turret that stands in the
  PS1 original must stand here, base plus gun. A bare grey base is not a retail state at all, at
  startup or after a kill (*Open*); note it if one appears.
- Check `(605680, 761904)` and `(605680, 721456)` (CSAC records 14 and 23): both must carry a gun,
  not a base alone.
- Shoot one turret until base and gun disappear, then wait its authored respawn delay: it must come
  back standing at the same pose.
- For every grey or odd-looking object that stays inert, note map, position and whether it accepts
  fire: the two objects inspected near spawn so far are type-`0x24` outposts with their linked
  parts, not this todo's type-8 guns.

Re-verified at base `4fd6bf67` on 2026-12-16 (independent evidence run, no production change):
`TurretLifecycleTests` 5 passed, 0 failed, 0 skipped (exit 0), and the three delivering tests of the
paragraph above - `InitialSceneSpawnsTheSixteenRetailGunRecords`,
`LethalPlayerFireRetiresGunAndShellAndRebuildsAfterThePausedTimer` and
`PurchaseInputOnTheConftSignEnablesTheRecord85TurretAndItRebuilds` - 3 passed, 0 failed, 0 skipped
(exit 0). Two recorded mutations were re-run one at a time on
`src/FutureCop.Game/CsacUnitSpawner.cs` (sha256 `e84662bd…74da76` before and after both, byte-identical
restore, rebuild, 5 passed again): suppressing record 14 in the production `TrySpawn` fails
`InitialSceneSpawnsTheSixteenRetailGunRecords` (1 failed, 4 passed); removing the retirement decrement
of `RecordSpawnedUnitRetirement` (`gRecordSpawnedUnitRetirement`) fails the lethal-fire and the
purchase test (2 failed, 3 passed). Code acceptance still holds at this base; only Kai's personal
playtest remains.

## Open

- `TurretLifecycleTests` covers CONFT record 21 from the real load actions and player fire to
  removal of the gun and base, release of the slot, and replacement at the authored pose, and its
  record 85 test enters through the purchase input of the running frame (P2's press on the sign Cact
  152 -> 0x7A chain -> `gApplySpawnerCommandById(85, 0x46, 1)`), not through an explicit spawner
  call.
- The post-kill bare base is not a retail state and not a port deviation. Message 4 does not carry a
  draw permission: `gHandleLinkedPropEntity.c:171-177` sets only bit 8 on the linked parts, the
  distance-cull bypass marker the active-list build honours together with its distance test
  (`gCullActiveEntitiesSolo.c:142`, `gCullActiveEntitiesSplit.c:140`), and leaves their life alone.
  The lethal hit reaches the base through the life copy of `gHandleLinkedPropEntity.c:150-169`, so
  both parts are negative and take message 4 in the same deferred pass
  (`gProcessDeferredEntityUpdates.c:54-60` -> `gHandleType11EntityMessages.c:97-98` ->
  `gEntityBaseHandler.c:88-89` -> `gRetireEntity.c:59`). The port draws base and gun from one unit
  (`LevelScene.cs:4319-4337`) and retires that unit (`EntityLifecycle.cs:235`, `:353-382`), which is
  the same outcome. A base left standing would need a retire of the gun alone, and neither non-lethal
  path reaches this family in CONFT: the map-zone trigger retires a live non-player target only with
  node flag 1 (`gTestMapZoneTrigger.c:110-113`) and no loaded CONFT pad carries it, and command 0x3D
  retires a single entity (`gDispatchQueuedEntityCommands.c:106-110`) only from the slot-2 scripts of
  sixteen compound trigger attachments (149, 150, 151, 153, 166, 167, 170, 171, 188, 189, 192, 193,
  210, 211, 214, 215): 36 tagged sends over 18 distinct targets (113, 119, 152, 156, 159, 169, 191,
  194, 195, 213, 219, 223, 265, 267, 271, 274, 277, 279), sent as `gSendCommandByTag` with the
  target record as tag (`gInterpretEntityScript.c:379-384`, op 0x38). Records 149 and 150 send to
  152, records 151 and 153 to 156, 113, 159 and 119 (record 151's four tagged 0x3D commands are
  exercised in `EntityCommandEntryPassTests`). No target is one of the sixteen standing or sixteen
  paused type-8 guns of the census above, and pad 152's own slot-2 offset 1807 is the pool's last
  byte and zero, so it sends nothing; the type-11 emplacement records 245 and 253-255 are not
  purchase pads and carry no 0x3D script.
  Nothing to implement here; do not add a persistent base on inference.
- A replay from the original CONFT loadout shows 16 standing guns at the first sampled live tick
  (8371), matching records 14, 18–23, 25–31, 36 and 38 in the port's first scene frame with guns.
  The original frame 8623 also contains all 16; the earlier count of 14 omitted retail gun IDs 81
  and 83 at `(605680, 761904)` and `(605680, 721456)` respectively (records 14 and 23).
  `InitialSceneSpawnsTheSixteenRetailGunRecords` pins the set and the two positions; suppressing
  record 14 in the production `TrySpawn` path in a scratch export fails the record-set assertion.
- The two inspected objects near spawn are Type `0x24` outposts and their linked parts, not Type 8
  turrets. No playtest recorded map positions or a matching original frame, so the exact objects of
  the report still cannot be named; the census above bounds them to the families it lists and shows
  that none of them can draw a bare base at startup. Rebuild timing is currently evidenced by the C
  lifecycle comparison and the port test, not by an emulator replay.
