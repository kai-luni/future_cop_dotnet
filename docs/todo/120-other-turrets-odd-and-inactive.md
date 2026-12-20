## Problem

Precinct Assault still has turrets that look wrong and cannot be activated. Kai's playtest after PR
#45 (1 player): besides the turret family that Todo 112 made appear on the retail tick, there are
other gun positions on the map that render oddly and never become usable.

Related but distinct: Todo 36 covers grey remains / not-yet-erected turret state and the rebuild
timing; Todo 68 covers damage reaching a standing turret. Neither acceptance covers "renders oddly
*and* cannot be activated", so this todo carries that report on its own.
Whether shots from a firing turret damage Sky Captain is settled by `TurretSkyCaptainDamageTests` (shots do damage); this todo tracks whether the turret can be activated, not that damage question.

## Evidence

- Playtest report by Kai, 2026-12-01, after head `6e2ab3d` (PR #45): "es gibt noch andere geschuetze
  auf der map (precinct assault), die sehen irgendwie komisch aus und koennen nicht aktiviert
  werden".
- PR #52 playtest (`ff3104f`): Kai reports that the neutral ("wild") turrets are missing from the
  map. In the original he expects to select them and take ownership. It is not yet known whether
  these are the same records as the earlier report, or whether the missing representation is in
  the scene or the map interface.
- Todo 112 (merged in PR #45) fixed the startup countdown so Cfun T27/T29 arm the type-8 turret
  spawner on the retail tick; that family is therefore early and functional. The reported turrets are
  a different family or a different state.
- At the time of the report, not yet recorded (resolved in `## Implementation` and `## Status`): which map, which positions, which turret family (type byte / RPNS record), what
  "odd looking" means (grey remains, wrong model, wrong frame, missing parts), and whether
  "activate" is the purchase/arm action, the build state, or the attack arming that Todo 102 shows is
  never installed for type 11.

## Task

Identify the turret family at the reported positions from the disc data (CONFT records, spawner
commands) and compare its port rendering and activation path with the PS1 original. Fix only proven
deviations; if the odd look turns out to be a legitimate destroyed/erected state, say so and close the
todo instead of changing art.

## Parity audit

- **.NET vs PS1 — affected instance not identified; not safe to assume a missing activation.** `tests/FutureCop.Assets.Tests/Type11AttackKeyTests.cs:41-62` identifies 12 CONFT type-11 spawner records and 24 map records; the live-spawn case (`:65-103`) confirms no attack slot. `gHandleType11EntityMessages.c:60-100` also does not install one. This can explain inactivity **if** the reported object is type 11, but does not explain an odd-looking model or rule out a different type/state.
- **Resolution.** Locate one reported object in a matched PS1 and port scene (map, world cell, team and screenshot). Decode the record offset/type and separate base/child pose, variant, build state and scheduler or input event. Compare type 11 to `gHandleType11EntityMessages`, type 8 to `gUpdatePropTick.c:170-195` and destroyed bases to Todo 36. If the record is only a stand, do not add an activation action it never had. Carried out in `451f043` for the type-8 half (see `## Implementation`); the type-11 emplacement half of the same compounds is Todo 102 (no attack slot) plus Todo 228/229/230 (load, tick, draw, UV offset).
- **Reuse.** `Type11AttackKeyTests` for non-firing props, `TurretFireDeliveryTests.ConftType8Turret26_FireRequestBecomesSceneShot_DirectionFollowsTurretPose` for the working linked family, and `csac-spawner.vectors` for slot timing only. None identifies the reported object.
- **New tests.** Once identified, lock the exact record/model/pose in a real rendered frame and test its original activation input/script and expected follow-up state. Use a nearby different family as a control, or assert no activation if the matched retail object is inert. Until then keep both symptoms unconfirmed.

## Acceptance

- The reported family is named with its record offset and C evidence.
- Each visible deviation is either fixed with a production-path test or proven to match the original.
- A turret of that family can be activated in the same way as in the original, verified through the
  production input path.
- Identify the original representation and takeover input for the reported neutral turrets. At a
  verified retail location the turret is visible, can be selected as in the original, and changes
  to the correct team when taken over. Verify through live input and the actual renderer.

## Status

Open (code acceptance met since `451f043`; Kai's personal playtest still unexecuted).

**Status (2026-12-20, base `408f4a3`, task/1223-120).** Re-verified 2026-12-20 on base
`408f4a35b098e9dec046a80763ac8a29359723c0` (`task/1223-120`) with `FC_REQUIRE_RETAIL=1`,
`FC_RETAIL_DISC=$PWD/build/disc/files`, `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`. All six
test classes named in this todo pass when run filtered and separately with `--no-build -m:1`:
- `Type11AttackKeyTests`: Failed: 0, Passed: 2, Skipped: 0, Total: 2 (exit 0)
- `TurretFireDeliveryTests`: Failed: 0, Passed: 1, Skipped: 0, Total: 1 (exit 0)
- `CornerTurretActivationTests`: Failed: 0, Passed: 2, Skipped: 0, Total: 2 (exit 0)
- `ConftPlayerCaptureTests`: Failed: 0, Passed: 12, Skipped: 0, Total: 12 (exit 0)
- `EntityUvOffsetTests`: Failed: 0, Passed: 11, Skipped: 0, Total: 11 (exit 0)
- `AnimatedType11ActorTests`: Failed: 0, Passed: 5, Skipped: 0, Total: 5 (exit 0)

Total across the six named classes: 33 passed, 0 failed, 0 skipped. The full
`FutureCop.Assets.Tests` and `FutureCop.Gpu.Tests` suites were **not** run at `408f4a3`.

Mutation witness at `408f4a3`: a temporary no-op `return;` as the first statement of
`PurchasePadSystem.ApplyPadCommand7A` (`src/FutureCop.Game/PurchasePadSystem.cs:901-918`), rebuilt
with `--no-incremental -m:1`, turned `CornerTurretActivationTests` RED:
`CornerGunIsBoughtAtTheCompoundPadAndThenStands` failed at
`tests/FutureCop.Assets.Tests/CornerTurretActivationTests.cs:148` (`Failed: 1, Passed: 1,
Skipped: 0, Total: 2`, exit 1). Restoring `src/FutureCop.Game/PurchasePadSystem.cs` via
`git checkout --` (sha256 `1292e9d6b17e6c620a6518f54c10396a40712805162ea07b074b093c1a5df902`
before mutation and `1292e9d6b17e6c620a6518f54c10396a40712805162ea07b074b093c1a5df902` after
restore), rebuilding `--no-incremental -m:1`, and re-running `CornerTurretActivationTests`
restored GREEN (`Failed: 0, Passed: 2, Skipped: 0, Total: 2`, exit 0). The earlier `4fd6bf67` /
`a5971b4` mutations on `ModelRender.ApplyUvOffset`
(`src/FutureCop.Render/ModelRender.cs:184-185`) and the inverted status clear in
`CsacUnitSpawner.ApplyCommand` (`src/FutureCop.Game/CsacUnitSpawner.cs:1367-1385`) were not
re-executed at `408f4a3`.

Citations re-read by content at `408f4a3` (this worktree and the C evidence repo):
- **Survived.** `PurchasePadSystem.cs:901-918`, `CornerTurretActivationTests.cs:148` (pad-enabled
  assert; test method at `:122`), `ModelRender.cs:184-185`, `CsacUnitSpawner.cs:1367-1385`
  (`ApplyCommand` signature through the `CommandSetEnabled` arm; method ends at `:1404`),
  `LevelSceneTerrainSigns.cs:25`, `AnimatedType11ActorTests.cs:241`, `LevelScene.cs:777-792`
  (type-0x24 outpost placement), `ConftPlayerCaptureTests.cs:12`, `EntityUvOffsetTests.cs:666`,
  `Type11AttackKeyTests.cs:41-62` and `:65-103`; C side `gProcessTriggerEntityCommands.c:65-78`
  (case 0x7A), `gUpdateRegisteredSpawners.c:68-73` (pause-bit gate at `:70`),
  `gApplyRegisteredSpawnerCommand.c:47-56` (case 0x46), `gHandleType11EntityMessages.c:60-100`
  and `:91-96` (case 6), `gUpdatePropTick.c:170-195`, `gTryCaptureObjective.c:137-152`
  (`+0x40 == 0` at `:147`) and `:207`, `gLoadActorChunk.c:157,163`, `gInitType11Entity.c:182-184`,
  `gEntityBaseHandler.c:83-87` (case 3), `gSubmitModelWithUvOffset.c:54-72`,
  `gDispatchTriggerAttachmentEntity.c:104-110` (m10).
- **Re-pinned** (both in `src/FutureCop.View/LevelScene.cs`, 19 lines higher than at `7bcba6b1`):
  the `CactType11Entity` draw loop `LevelScene.cs:5093-5099` -> `LevelScene.cs:5074-5080`
  (re-pinned in place in `## Implementation` below), and the outpost parent/child draw
  `LevelScene.cs:4924-4943` -> `LevelScene.cs:4905-4924`. Contradiction recorded: the stale
  `5093-5099` pin now lands on the separate `CactClassFiveEntity` class-5 Cact draw loop
  (`LevelScene.cs:5092-5101`), a different loop than the citation names.
- **Corrected sub-pin** (file byte-identical to `7bcba6b1`; pre-existing imprecision, not drift):
  `LevelScenePlayerCapture.cs:21-41` still spans `AdvancePlayerCapture` (`:22-44`), but the
  "special-phase gate and `objectives.Touch` at `:31-36`" sub-pin in the `7bcba6b1` block below is
  wrong — the `IsSpecialActionBlocked` gate sits at `:33` and `objectives.Touch(player)` at `:38`.
- **C file renames** (noted; historical pins not churned): `## Implementation` still cites
  `80060E74.c:124-136`, `800616A0.c:62-73`, `800614BC.c:44-52`, `8006158C.c:41-52`,
  `80069D68.c:394-396` and `8002D1A0.c`; those file names no longer exist in the evidence repo.
  The content now lives in `gRegisterUnitSpawner.c` (tSAC read at `:124`),
  `gUpdateRegisteredSpawners.c`, `gApplyRegisteredSpawnerCommand.c`,
  `gApplySpawnerCommandById.c` (function now at `:50`), `gInterpretEntityScript.c` (VM `case 60:`
  at `:395`) and `gTryCaptureObjective.c` with shifted lines; the current pins are the ones listed
  above.

Remaining Open criteria: only Kai's personal in-game playtest (checklist below); see `## Open`.

Re-verified 2026-12-19 on base `7bcba6b137c1bcf2be8a763082ce01bca64359d2` (`task/1219-120`) with
`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`. All six test classes named in this todo pass
when run filtered and separately with `--no-build -m:1`:
- `Type11AttackKeyTests`: Failed: 0, Passed: 2, Skipped: 0, Total: 2 (exit 0)
- `TurretFireDeliveryTests`: Failed: 0, Passed: 1, Skipped: 0, Total: 1 (exit 0)
- `CornerTurretActivationTests`: Failed: 0, Passed: 2, Skipped: 0, Total: 2 (exit 0)
- `ConftPlayerCaptureTests`: Failed: 0, Passed: 12, Skipped: 0, Total: 12 (exit 0)
- `EntityUvOffsetTests`: Failed: 0, Passed: 11, Skipped: 0, Total: 11 (exit 0)
- `AnimatedType11ActorTests`: Failed: 0, Passed: 5, Skipped: 0, Total: 5 (exit 0)
Total across the six named classes: 33 passed, 0 failed, 0 skipped. The full
`FutureCop.Assets.Tests` and `FutureCop.Gpu.Tests` suites were **not** run at `7bcba6b1`.

Mutation witness at `7bcba6b1`: a temporary no-op `return;` in `PurchasePadSystem.ApplyPadCommand7A`
(`src/FutureCop.Game/PurchasePadSystem.cs:901-918`), rebuilt with `--no-incremental -m:1`, turned
`CornerTurretActivationTests` RED: `CornerGunIsBoughtAtTheCompoundPadAndThenStands` failed at
`tests/FutureCop.Assets.Tests/CornerTurretActivationTests.cs:148` (`Failed: 1, Passed: 1, Skipped: 0, Total: 2`, exit 1).
Restoring `src/FutureCop.Game/PurchasePadSystem.cs` via `git checkout --` (sha256
`1292e9d6b17e6c620a6518f54c10396a40712805162ea07b074b093c1a5df902` before mutation and
`1292e9d6b17e6c620a6518f54c10396a40712805162ea07b074b093c1a5df902` after restore), rebuilding
`--no-incremental -m:1`, and re-running `CornerTurretActivationTests` restored GREEN
(`Failed: 0, Passed: 2, Skipped: 0, Total: 2`, exit 0). Earlier `4fd6bf67` / `a5971b4` mutations on
`ModelRender.ApplyUvOffset` (`src/FutureCop.Render/ModelRender.cs:184-185`) and the inverted status
clear in `CsacUnitSpawner.ApplyCommand` (`src/FutureCop.Game/CsacUnitSpawner.cs:1367-1385`) were
not re-executed at `7bcba6b1`.

Re-pinned citations at `7bcba6b1` (`LevelScene*` files moved from `src/FutureCop.Game/` to
`src/FutureCop.View/`):
- **Bullet 1 — met.** `451f043` and `## Implementation`: the paused half of the type-8 `Csac` family,
  `tSAC` +0x10 bit 0 (`gRegisterUnitSpawner.c`, `gUpdateRegisteredSpawners.c:68-73`,
  `gApplyRegisteredSpawnerCommand.c:47-56`, formerly `80060E74.c` / `800616A0.c` / `800614BC.c`),
  records 45, 85, 157, 158, 162, 176, 180, 182, 184, 198, 199, 202, 203, 217, 220, 224 at the four
  corner compounds, two slots per cell.
- **Bullet 2 — met.** No gun of that half stands at level load, in retail and in the port
  (`CornerGunIsBoughtAtTheCompoundPadAndThenStands`: nothing spawned in 120 frames, all 16 slots
  flagged). The animated type-11 emplacements of the same compounds are loaded, ticked and drawn as
  `CactType11Entity` since `2fcc018` and their team UV offset is applied since `af25f89` (Todo 230);
  the `src/FutureCop.View/LevelSceneTerrainSigns.cs:25` split that leaves them to the actor path is
  retail-faithful, not a port gap, and is pinned by
  `AnimatedType11ActorTests.ConftCornerCompoundType11Emplacements_DrawThroughTheAnimatedActorPassOnly`
  (`tests/FutureCop.Assets.Tests/AnimatedType11ActorTests.cs:241`; `CactType11Entity` draw loop sits
  at `src/FutureCop.View/LevelScene.cs:5093-5099`).
- **Bullet 3 — met.** `CornerGunIsBoughtAtTheCompoundPadAndThenStands`: pad 152 → command 0x7A
  (`src/FutureCop.Game/PurchasePadSystem.cs:901-918`) → pad 150 → script `SPAWNERCMD(157/158, 0x46, 1)` →
  `CsacUnitSpawner.ApplyCommand` (`src/FutureCop.Game/CsacUnitSpawner.cs:1367-1385`) emits both as
  `LinkedTurretPlacement` (Cobj 20/21, attack key 3), all through `AdvanceSoloFrame`.
- **Bullet 4 — met.** The takeable neutral objects are the type-0x24 outposts (32 in `CONFT.MIS`,
  `src/FutureCop.View/LevelScene.cs:777-792`), drawn with parent model and child part
  (`src/FutureCop.View/LevelScene.cs:4924-4943`). The original takeover input is *not* a selection
  UI: it is proximity plus a fresh L1 special press (`control +0x40 == 0`,
  `gTryCaptureObjective.c:137-152` formerly `8002D1A0.c:137-152`;
  `src/FutureCop.View/LevelScenePlayerCapture.cs:21-41`, special-phase gate and `objectives.Touch` at
  `:31-36`). `ConftPlayerCaptureTests.OutpostRequiresFreshSpecialPressWhileInRange`
  (`tests/FutureCop.Assets.Tests/ConftPlayerCaptureTests.cs:12`) claims CONFT outpost 113 through
  the pad path (team 1, score 1, latch one-shot), and
  `EntityUvOffsetTests.ConftOutpostCapture_ThroughAdvanceSoloFrame_ShiftsOutpostAndChildTexturedUvs_AndSoftwareRaster`
  (`tests/FutureCop.Assets.Tests/EntityUvOffsetTests.cs:666`) asserts that outpost and its child in
  the production `Render` stream before the press and the +0x92/+0x93 UV shift after it.

### Earlier status history (2026-12-18 on `b4207f1a`, `task/1218-120v`)

Re-verified 2026-12-18 on base `b4207f1a9496e15ad40f157aca92b670111e00ef` (`task/1218-120v`) with
`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`. All six test classes named in this todo pass
when run filtered with `--no-build -m:1`:
- `Type11AttackKeyTests`: 2 passed, 0 failed, 0 skipped (exit 0)
- `TurretFireDeliveryTests`: 1 passed, 0 failed, 0 skipped (exit 0)
- `CornerTurretActivationTests`: 2 passed, 0 failed, 0 skipped (exit 0)
- `ConftPlayerCaptureTests`: 12 passed, 0 failed, 0 skipped (exit 0)
- `EntityUvOffsetTests`: 11 passed, 0 failed, 0 skipped (exit 0)
- `AnimatedType11ActorTests`: 5 passed, 0 failed, 0 skipped (exit 0)
Total across the four delivering classes: 30 passed / 0 failed / 0 skipped (33 passed across all six
classes). The full `FutureCop.Assets.Tests` and `FutureCop.Gpu.Tests` suites were **not** re-run at
`b4207f1a` (earlier `a5971b4` counts of `4948/0/0` and `144/0/0` are unverified on this base).

Mutation witness at `b4207f1a`: a temporary no-op `return;` in `PurchasePadSystem.ApplyPadCommand7A`
(`src/FutureCop.Game/PurchasePadSystem.cs:901-918`), rebuilt with `--no-incremental -m:1`, turned
`CornerTurretActivationTests` RED: `CornerGunIsBoughtAtTheCompoundPadAndThenStands` failed at
`CornerTurretActivationTests.cs:148` (`Failed: 1, Passed: 1, Skipped: 0, Total: 2`, exit 1).
Restoring `src/FutureCop.Game/PurchasePadSystem.cs` (sha256
`1292e9d6b17e6c620a6518f54c10396a40712805162ea07b074b093c1a5df902` before mutation and
`1292e9d6b17e6c620a6518f54c10396a40712805162ea07b074b093c1a5df902` after restore), touching the file,
rebuilding `--no-incremental -m:1`, and re-running `CornerTurretActivationTests` restored green
(`Failed: 0, Passed: 2, Skipped: 0, Total: 2`, exit 0). Earlier `4fd6bf67` / `a5971b4` mutations on
`ModelRender.ApplyUvOffset` (`src/FutureCop.Render/ModelRender.cs:184-185`, previously 9/11 red) and
the inverted status clear in `CsacUnitSpawner.ApplyCommand`
(`src/FutureCop.Game/CsacUnitSpawner.cs:1367-1385`) were not re-executed at `b4207f1a`.

Re-pinned citations at `b4207f1a`:
- **Bullet 1 — met.** `451f043` and `## Implementation`: the paused half of the type-8 `Csac` family,
  `tSAC` +0x10 bit 0 (`gRegisterUnitSpawner.c`, `gUpdateRegisteredSpawners.c:68-70`,
  `gApplyRegisteredSpawnerCommand.c:47-56`, formerly `80060E74.c` / `800616A0.c` / `800614BC.c`),
  records 45, 85, 157, 158, 162, 176, 180, 182, 184, 198, 199, 202, 203, 217, 220, 224 at the four
  corner compounds, two slots per cell.
- **Bullet 2 — met.** No gun of that half stands at level load, in retail and in the port
  (`CornerGunIsBoughtAtTheCompoundPadAndThenStands`: nothing spawned in 120 frames, all 16 slots
  flagged). The animated type-11 emplacements of the same compounds are loaded, ticked and drawn as
  `CactType11Entity` since `2fcc018` and their team UV offset is applied since `af25f89` (Todo 230);
  the `LevelSceneTerrainSigns.cs:25` split that leaves them to the actor path is retail-faithful,
  not a port gap, and is pinned by
  `AnimatedType11ActorTests.ConftCornerCompoundType11Emplacements_DrawThroughTheAnimatedActorPassOnly`
  (note: in `## Implementation` below, the `LevelScene.cs:4271` citation for the `CactType11Entity`
  draw loop is stale and now sits at `LevelScene.cs:5093-5099`).
- **Bullet 3 — met.** `CornerGunIsBoughtAtTheCompoundPadAndThenStands`: pad 152 → command 0x7A
  (`PurchasePadSystem.cs:901-918`) → pad 150 → script `SPAWNERCMD(157/158, 0x46, 1)` →
  `CsacUnitSpawner.ApplyCommand` (`CsacUnitSpawner.cs:1367-1385`) emits both as
  `LinkedTurretPlacement` (Cobj 20/21, attack key 3), all through `AdvanceSoloFrame`.
- **Bullet 4 — met.** The takeable neutral objects are the type-0x24 outposts (32 in `CONFT.MIS`,
  re-pinned from stale `LevelScene.cs:557` to `LevelScene.cs:777-792`), drawn with parent model and
  child part (re-pinned from stale `LevelScene.cs:3857-3877` to `LevelScene.cs:4924-4943`). The
  original takeover input is *not* a selection UI: it is proximity plus a fresh L1 special press
  (`control +0x40 == 0`, `gTryCaptureObjective.c:137-152` formerly `8002D1A0.c:137-152`; re-pinned
  from `LevelScenePlayerCapture.cs:36-45` to `LevelScenePlayerCapture.cs:33-44`).
  `ConftPlayerCaptureTests.OutpostRequiresFreshSpecialPressWhileInRange` claims CONFT outpost 113
  through the pad path (team 1, score 1, latch one-shot), and
  `EntityUvOffsetTests.ConftOutpostCapture_ThroughAdvanceSoloFrame_ShiftsOutpostAndChildTexturedUvs_AndSoftwareRaster`
  asserts that outpost and its child in the production `Render` stream before the press and the
  +0x92/+0x93 UV shift after it.

### In-game checklist (Kai)

- Map CONFT, Precinct Assault, 1 player, Sky Captain.
- Neutral turrets: walk into the reach of an unclaimed outpost (the corner compounds at cells
  (10..11, 16), (10..11, 9), (18..19, 9) and (18..19, 16)) and press L1 once with the tower in front
  of you. Must be seen: the tower visible with its own team colour, one press turns it to your team,
  the HUD score rises by 1, a second press books nothing, and the radar blip follows the claimed
  team (`gTryCaptureObjective.c:207`, formerly `8002D1A0.c:207`).
- Paused corner guns: hold at least 30 credits, step onto the one pad of a compound that is already
  enabled (CONFT pad 152), then onto the gun pad beside it (pad 150). Must be seen: two linked
  gun/base turrets stand on that compound for your team and turn and fire; the other team's twins
  stay absent until that side pays.
- If a standing bought corner gun still looks wrong or stays inert, report the compound cell: that
  look is Todo 250's subject, the activation chain above is not.

## Open

- **Kai's personal in-game playtest (checklist above) remains untested** — no interactive visual,
  audible, or live controller playtest was run in this verification. This is the only remaining
  acceptance criterion at `408f4a3`.
- **Full-suite runs at `408f4a3`:** only the six named filtered test classes in
  `FutureCop.Assets.Tests` (33/33 passed) and one mutation witness (`PurchasePadSystem.ApplyPadCommand7A`,
  1/2 failed red, 2/2 passed green after restore) were run on `408f4a3`. Full `FutureCop.Assets.Tests`,
  `FutureCop.Gpu.Tests`, and re-execution of the `CsacUnitSpawner.ApplyCommand` /
  `ModelRender.ApplyUvOffset` mutations were not run on this base.
- The type-11 emplacement half is closed as retail-faithful (see `## Implementation` and
  `AnimatedType11ActorTests` 5/5 at `408f4a3`); no shipped record falls out of the sign/actor split.
- The captured-tower look and the inert captured tower of the 2026-12-13 playtest are tracked
  separately in Todo 250, not here.

## Implementation

Identified: the reported guns are the paused half of the CONFT type-8 family, and their
inactivity is the original's paid, script-gated activation. No port behaviour changed — the port
already runs the whole chain end to end; the two tests of
`tests/FutureCop.Assets.Tests/CornerTurretActivationTests.cs` pin the reading.

- **Records.** CONFT carries 32 type-8 `Csac` records, all with the linked gun/base pair Cobj 20/21.
  Sixteen are the standing "base defender" turrets of the two home pads (tSAC +0x10 = 0). The other
  sixteen ship with tSAC +0x10 bit 0 set, i.e. a paused spawner (`80060E74.c:124-136`,
  `800616A0.c:62-73`): ids 45, 85, 157, 158, 162, 176, 180, 182, 184, 198, 199, 202, 203, 217, 220,
  224 at cells (10,16)/(11,16), (10,9)/(11,9), (18,9)/(19,9), (18,16)/(19,16) — the four neutral
  corner compounds, two slots per cell, one per team. No gun stands there at level load.
- **Activation is original.** The pause is cleared only by `gApplyRegisteredSpawnerCommand` command
  0x46 with a non-zero argument (`800614BC.c:44-52`), whose only caller is script VM opcode 60
  (`gApplySpawnerCommandById`, `8006158C.c:41-52`, `80069D68.c:394-396`). In CONFT the only bytecode
  that issues `SPAWNERCMD(157, 0x46, 1)`/`(158, 0x46, 1)` is the slot-0 script of type-14 pad 150
  (RPNS offset 215, obj+0x94), the "buy the corner gun for 2 credits" action (debits `S[25]`, bumps
  `S[27]`, cap 20). That pad loads disabled (`tACT` +0x28 = 0x36, obj+0xA0 bit 0x10 set), and message
  10 rejects every pair while the bit is set (`gDispatchTriggerAttachmentEntity.c:104-110`); bit 0x10
  is cleared by command 0x7A(1) (`gProcessTriggerEntityCommands.c:65-78`), which the compound's own
  pad 152 (A0 = 0x06, RPNS offset 327) issues once the payer's `S[25]` exceeds 29.
- **Port parity.** All three links are ported and were exercised through the production path
  (`AdvanceSoloFrame` → pad walk → `TryTriggerPad` → `RpnsScriptVm.Execute` → `ApplyPadCommand7A` /
  `CsacUnitSpawner.ApplyCommand` → `gUpdateRegisteredSpawners` drain). With `S[25]` above the gate the
  compound purchase enables pads 150/151 (0x36 → 0x26), the gun pad's script unpauses 157 and 158,
  and the spawner emits both as `LinkedTurretPlacement` (gun 20 on base 21, key 3) — rendered standing
  on their pads in the same frame set. The other team's twins (85, 162) stay paused and emit nothing.
  A player who never holds 30 credits at the compound sees exactly the reported "odd and unusable"
  state; that is the original gate, not a missing path.
- **Type-11 emplacement verdict — retail-faithful, not a port gap.** The four neutral corner
  compounds carry 8 `Cact` type-11 records on model 28 — 248, 250, 251, 253, 254, 256, 260, 261 at
  cells (18,16)/(19,16), (10,9)/(11,9), (18,9)/(19,9), (10,16)/(11,16) — and model 28 owns one `AnmD`
  clip (frames 0..5, duration 20), which is why `src/FutureCop.View/LevelSceneTerrainSigns.cs:25`
  leaves them to the actor path. Retail has no static sign path for this type at all: `gLoadActorChunk.c:157,163` hands
  every `Cact` actor to `gGetEntityHandlerForType` / `gSpawnQueuedEntityAndGetId`, message 6 advances
  the clip only while `model->unk10 != 0` (`gHandleType11EntityMessages.c:91-96`, track started by
  `gInitType11Entity.c:182-184`), and message 3 draws that tracked frame through
  `gSubmitModelWithUvOffset` unless flag 0x20 is set (`gEntityBaseHandler.c:83-87`,
  `gSubmitModelWithUvOffset.c:54-72`). The split loses no record: no shipped `Cact` type-11 record
  sets `+0x25` bit 0 (slope), every clip-less one is a different model (CONFT 29 on the home pads,
  40/41 at cells (8,13)/(21,12)), and the type-8 half of the compounds is the separate paused family
  above.
- **Type-11 proof.**
  `AnimatedType11ActorTests.ConftCornerCompoundType11Emplacements_DrawThroughTheAnimatedActorPassOnly`
  renders corner record 253 (cell (11,16)) out of the production scene: faces are emitted at frame 0
  and at frame 2 after nine `AdvanceSoloFrame` ticks of 5, retiring it removes exactly the
  `QueueModel` count of the tracked frame with every changed pixel inside its footprint, and
  suppressing the static signs leaves that footprint untouched both with the actor alive and after
  its retirement — so the emplacement is drawn once, by the actor pass, and never statically. The
  test is RED under two scratch mutations: skipping the `CactType11Entity` draw loop
  (`src/FutureCop.View/LevelScene.cs:5074-5080`) and admitting animated models into `LoadTerrainSigns`
  (`src/FutureCop.View/LevelSceneTerrainSigns.cs:25`).
- **Proof.** `CornerTurretActivationTests` (2 tests, both RED under a scratch mutation: a no-op
  `ApplyPadCommand7A` and an inverted status clear in `CsacUnitSpawner.ApplyCommand`).
