## Status (2026-12-20, base `408f4a3`, task/1223-274)

Adds the HK end-to-end kill-and-rearm regression (`tests/FutureCop.Assets.Tests/SkyCaptainRearmHkTests.cs`,
new file; no `src/` change, no production bug found). All earlier sections remain historical.

- With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files` and
  `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, the Assets test project build exited 0
  (26 warnings, 0 errors; `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj
  -m:1 --no-incremental -v q`). Filtered runs, each `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj
  --no-build -m:1 --filter "FullyQualifiedName~<class>"` with `rc=$?` captured immediately, never
  piped: `SkyCaptainRearmHkTests` exit 0, 0 failed / 1 passed / 0 skipped; `SkyCaptainRearm` (both
  rearm classes) exit 0, 0 / 3 / 0. No unfiltered suite was run.
- **What HK now proves:** the todo 309 negative-heading spawn port (package 1222) removed the
  `EnableMechMovement` blocker (`Actor 12 has no supported WALK spawn record`), so the real HK session
  runs end to end. The mission starts through the production menu as the 2P split session
  (`MenuFlowTests.NegativeHeadingShippedMissionsStartBothPlayersInRetailHoverState` setup, PA row 2
  "hk"), the load walk spawns HK's round-0 Captain record (id 64 at `0x1B39A8`) during the mission
  start with no frame needed, and `HkSplitSession_LethalHit_RetailCountdown_RearmsTheCaptain`
  (`SkyCaptainRearmHkTests.cs:71`) kills it with a lethal message 14 through the scene's base handler
  on the patrol and steps production split frames (`LevelScene.AdvanceSplitFrame`,
  `gRunSessionFrame.c:184-234`, retail frame delta 5) through the death tumble, ground impact and
  corpse countdown to the re-arm. Measured on this base and pinned in the test: impact 45 frames
  after the hit; corpse timer 1495 ticks at `FA = 5` ((10 - 4) * 150 + 600 = 1500 at the port's fixed
  strategy level 4, `gUpdateHoverEnemy.c:252-255`, minus the impact frame's own message-4 delta of 5,
  `gHandleStrategicDroneMessage.c:148-158`); 299 split frames of countdown; re-arm at health 750
  (record health 1000 at strategy level 4, `800331CC.c:184-190`), state back to the spawn word
  `u38 = 1` (`gRearmDroneWander.c:156`), home cell (978944, 28304, 1691136) (`:154`), attack target
  parked at mode 4 (`:139`), AI mode 0 with a fresh `+0xDC` (`:142-143`), session `+0xE0 = 9`
  (`:157-160`), and the drone flies off home again. The chain matches the C
  (`gHandleStrategicDroneMessage.c:148-161` -> `gRearmDroneWander.c:128-161`); no divergence, no
  production change.
- Witness (mutation proof): removed the `RearmDrone()` call of `StepDeadDrone`
  (`LevelSceneSkyCaptain.cs:730`); the forced `--no-incremental -m:1` build exited 0 (26 warnings,
  0 errors) and the `SkyCaptainRearmHkTests` filter exited 1, 1 failed / 0 passed / 0 skipped - the
  body still in state 5 after 2000 frames (`Assert.NotEqual` expected not 5, actual 5), i.e. the
  reported symptom. `git checkout --` restored the source; SHA-256 before and after:
  `52ea6e762a6823731390a8a931d065a7edba4424aa0f7e613946e0ba1cc02d0c` /
  `52ea6e762a6823731390a8a931d065a7edba4424aa0f7e613946e0ba1cc02d0c`. A second forced build exited 0
  and the same filter exited 0, 0 / 1 / 0.
- Citations re-pinned by content at this base; no drift found in the previously pinned arms:
  `AdvanceCore` `LevelSceneSkyCaptain.cs:622-663` (health sync :627 and :634, deferred delivery
  :640-644), dispatch :671-707 (dead case :680-683), `StepDeadDrone` :725-731 (re-arm call :730),
  re-arm bridge :740-749, `StrategicDrone.cs:185-210` (`RearmDroneWander`), death state
  `HoverEnemyTick.cs:184`, visibility `LevelSceneSkyCaptain.cs:227`, selection
  `LevelSceneSkyCaptain.cs:279-308` (selector :292-294), session seed `LevelScene.cs:967`, load hook
  `LevelScene.cs:988-997`. Test methods: `SkyCaptainRearmHkTests.cs:71`,
  `SkyCaptainRearmSceneTests.cs:17,79`.
- Not independently re-verified here: the C arms themselves (read-only evidence, unchanged since the
  earlier rounds), any device/window playtest, and the full retail Assets and Gpu suites (lead-owned
  delivery gates). Kai's playtest and todo 312 (round progression) remain open; see `## Open`.

## Status (2026-12-20, base `4a190bb1`, task/1222-274)

Docs-only settlement of the round-progression and Captain-respawn verdicts at base
`4a190bb1b1a9cc3c43110d746c24c04f0d130178` on `task/1222-274`; no source mutation, no new fix or
playtest. All earlier sections remain historical.

- With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files` and
  `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, the Assets test project build exited 0
  (27 warnings, 0 errors on the full build). Filtered runs, each
  `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter
  "FullyQualifiedName~<class>"`: `SkyCaptainSpawnCensusTests` exit 0, 0 failed / 3 passed /
  0 skipped; `SkyCaptainRearmSceneTests` exit 0, 0 failed / 2 passed / 0 skipped. No unfiltered
  suite was run.
- **Round-progression verdict: retail 1P PA round progression exists and is reachable in the
  shipped path.** The results-screen increment gate is `+0x40 != +0x44`
  (`gDrawPlayerResultsScreen.c:111-117`; same comparison in `gFinishScreenModule.c:116-120`;
  round-10 exit `gGameMain.c:274-276`). Both words are zeroed at boot, and the second inline load
  script of every Sky Captain ladder record sets them unequal at every 1P load - CONFT.MIS Cact 287
  (header `0x18AA98`) script 2 stores `session[17] = 1` / `session[16] = 0` (bytes `81 91 1D 80 90 1D`
  at script offsets `0x0C-0x11`); the same 55-byte script sits in all 18 ladder records across the
  five maps. Nothing rewrites the words during a match: a full `asm/us/main.s` scan finds only the
  two readers and the cheat handler `func_80060A0C` touching `+0x40` and no writer of `+0x44`, and
  symbolic disassembly of the RPNS pools and inline load scripts of all five PA .MIS files shows no
  other session-word-16/17 access. The port gap (no round loop, fixed strategy level 4,
  first-record selection) is filed as new todo 312; `## Open` is narrowed to a pointer.
- **Captain-respawn verdict: unchanged - no divergence.** The re-arm production path
  (`LevelSceneSkyCaptain.cs:622-663,671-707,725-749`) and its regressions are green at this base
  (`SkyCaptainRearmSceneTests` 2/2 above); Kai's report and playtest remain open.
- Not independently re-verified here: the screen-state routing from match end into the results
  screen and out through finish-module state 9 (no writer of screen state 9 found in `main.s`;
  mission overlay code inside the .MIS files not disassembled), the `*PO.LSC` file content (not
  decompressed; `*LD.LSC` identified as loading-screen assets via `func_80025370`/
  `D_8009B42C`), and any device playtest.

## Status (2026-12-20)

Docs-only re-verification at base `87727b4efbb3f2eccd36a5d46d38321bb657c2e1` on
`task/1220-274`; no new fix or playtest. The earlier scratch trace and broad C comparison remain
historical, not independently repeated here.

- With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files` and
  `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, the Assets test project build exited 0
  (27 warnings, 0 errors). Each class was run separately using `dotnet test
  tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter
  "FullyQualifiedName~<class>"`; counts are failed / passed / skipped:
  `SkyCaptainRearmSceneTests` exit 0, 0 / 2 / 0; `UnitHitAndDeathAnimationTests` exit 0,
  0 / 3 / 0; `SkyCaptainDroneTests` exit 0, 0 / 29 / 0; `SkyCaptainSpawnCensusTests` exit 0,
  0 / 3 / 0. The census drives five archives over rounds 0..9 and the 2P load gate, not playable
  round progression.
- Witness: removed `RearmDrone()` from `LevelSceneSkyCaptain.cs:725-731`; a forced
  `--no-incremental -m:1` build exited 0 and the `SkyCaptainRearmSceneTests` filter exited 1,
  2 / 0 / 0. `LethalHit_RetailCountdown_RearmsAtHome_AndTheDroneFliesAgain` failed with the body
  still in state 5; `CountdownRearm_ParksAttackTarget_AndRefreshesStrategicPosition` failed with
  health -1 instead of 750. `git checkout --` restored the source; SHA-256 before and after:
  `52ea6e762a6823731390a8a931d065a7edba4424aa0f7e613946e0ba1cc02d0c` /
  `52ea6e762a6823731390a8a931d065a7edba4424aa0f7e613946e0ba1cc02d0c`.
  A second forced build exited 0, and the same filter exited 0, 0 / 2 / 0.
- Re-pinned production path: `LevelSceneSkyCaptain.cs:622-663` (health sync :627 and :634,
  deferred delivery :640-644), dispatch :671-707 (dead case :680-683), countdown :725-731,
  rearm bridge :740-749, `StrategicDrone.cs:185-210`, `HoverEnemyTick.cs:158-199`, and visibility
  `LevelSceneSkyCaptain.cs:227`. Selection is `LevelSceneSkyCaptain.cs:279-308` (selector :292-294);
  session setup `LevelScene.cs:960-967` (`RpnsScriptVm.cs:246-255` creates the zeroed session bank),
  load hook `LevelScene.cs:988-997`, non-retail fallback :1000-1004,
  and load-script gate `PurchasePadSystem.cs:621-631`. Test methods are
  `SkyCaptainRearmSceneTests.cs:17-68,79-134`, `UnitHitAndDeathAnimationTests.cs:149-248`, and
  `SkyCaptainSpawnCensusTests.cs:97-121,128-137,145-167`.
  Spot checks: `gHandleStrategicDroneMessage.c:148-161`, `gRearmDroneWander.c:120-162`, and
  `gCreateModuleAssetFromHeader.c:77-83` match the cited C arms.
- Kai's specific report, actual playtest, later-round progression/scaling, the HK kill-and-rearm
  path and the full retail and asset-free delivery gates remain open; see `## Open`. No unfiltered
  suite was run in this re-verification.

## Status (2026-12-18)

Re-verified at base `57aec567601781c6632155bc98def38c4e918e5c`; this is a docs-only
re-verification, not a new fix or playtest. The earlier settlement and trace below are historical;
this run does not independently repeat the scratch trace or all original C comparisons.

- With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files` and
  `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, the Assets test project build exited 0
  (27 warnings). For `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj
  --no-build -m:1 --filter "FullyQualifiedName~<class>"`, all four classes are in that project:
  `SkyCaptainRearmSceneTests` 0 failed / 2 passed / 0 skipped; `UnitHitAndDeathAnimationTests`
  0 / 3 / 0; `SkyCaptainDroneTests` 0 / 29 / 0; `SkyCaptainSpawnCensusTests` 0 / 3 / 0.
  Each exited 0. The census exercises the five archives, ten round values and 2P load gate;
  the ten-round walk is not a playtest of the port's round progression.
- Reproduced the quoted `StepDeadDrone` mutation: remove `RearmDrone()` from
  `src/FutureCop.View/LevelSceneSkyCaptain.cs:725-730`. After a successful forced
  `--no-incremental` build, `SkyCaptainRearmSceneTests` exited 1 with 2 failed / 0 passed /
  0 skipped; after restoring, touching the source and forcing another successful rebuild, it
  exited 0 with 0 failed / 2 passed / 0 skipped. SHA-256 before and after restoration, respectively:
  `52ea6e762a6823731390a8a931d065a7edba4424aa0f7e613946e0ba1cc02d0c` and
  `52ea6e762a6823731390a8a931d065a7edba4424aa0f7e613946e0ba1cc02d0c`.
  The old `d966066c…` source hash is stale for this base, not the hash of the restored file.
- The older port line references moved: `AdvanceCore` is `LevelSceneSkyCaptain.cs:622-645`
  (health sync `:627,634`, deferred delivery `:640-643`); message 4 and countdown are
  `:671-683` and `:725-730`; `RearmDroneWander` is `StrategicDrone.cs:185-207`.
  `Visible` remains `LevelSceneSkyCaptain.cs:227`, death state remains `HoverEnemyTick.cs:184`,
  and selection remains `LevelSceneSkyCaptain.cs:279-294`; session seeding and load hook are now
  `LevelScene.cs:958-967,980-996`, and the first-script gate is `PurchasePadSystem.cs:625-626`.
  The older test name `LethalHit_RetailCountdown_RearmsAtHome_And_TheDroneFliesAgain` is stale:
  the actual method is `SkyCaptainRearmSceneTests.cs:79`,
  `LethalHit_RetailCountdown_RearmsAtHome_AndTheDroneFliesAgain`; the beam test is
  `UnitHitAndDeathAnimationTests.cs:149`, and census methods are `SkyCaptainSpawnCensusTests.cs:97,128,145`.
  The C references `gHandleStrategicDroneMessage.c:141-161`, `gRearmDroneWander.c:128-161`,
  and `gCreateModuleAssetFromHeader.c:77-81` still match the cited arms. The other historical
  mutations and the original scratch measurements were not repeated.
- The full Assets and Gpu counts in the historical Acceptance section were not re-run at this
  base or this docs delivery; full retail and asset-free CI remain lead-owned checks. Kai's report,
  playtest and the deviations and limits in `## Open` remain open.

## Status

Settled against the C, now including `## Open` items 2 and 3 (round 2 on `task/1219-274`, base
`851de50`): **no divergence found, no production change needed** - in either round.

Round 1 (`task/1217-274`, base `dd437d7`): the port re-arms the Captain on the production frame path
on all five Precinct Assault maps (three deaths in a row each), and the corpse timer, the message-4
delivery gate and the re-arm words match the C word for word (`gHandleStrategicDroneMessage.c:141-161`,
`gProcessDeferredEntityUpdates.c:54-63`, `gUpdateHoverEnemy.c:249-274`,
`gRearmDroneWander.c:128-161`).

Round 2 (`task/1219-274`): the two to four type-0x25 records per map are **not** several Captains.
They are the round ladder of the one Captain - every record's inlined first load script is
`GameSession[3] == 1` plus a band on the session round word `+0x4C`, a request whose script returns 0
is never built (`gCreateModuleAssetFromHeader.c:77-81`), so exactly one record becomes an entity at
any round and none in 2P. C lines, the per-map census, the ten-round walk and the mutation proof are
in `## Implementation`; the port already builds the round-0 record through the production walk. What
stays open is the report itself (which weapon, how long Kai waited, where he was standing) and the
port's missing round progression - see `## Open`.

## Problem

After the Sky Captain is destroyed it does not come back in Precinct Assault. Kai's playtest of
package 1216 (PR #72), 2026-12-15: "sky captain doesnt come back after death".

Retail brings the strategic drone back: death sets the body state `+0xFA` to 5, each frame's
negative health sends message 4, the corpse timer `+0x100` counts down by the frame delta and
`gRearmDroneWander` (func_80035698) restores health, home position and heading and puts `+0xFA`
back to the spawn's initial state (`+0x134->+0x1D`, `:156`; transient 4 at `:136`). The port has
that path, so the report points at the delivery or the timer running dry.

## Evidence

- Report above. Which weapon/model killed the drone, how long Kai waited for its return and where he
  was standing are not recorded; the historical flight trace below does not reproduce those unknown
  conditions and did not measure HK.
- C chain: the drone body is a HoverEnemy of type 0x25 (`gInitStrategicDrone.c`); message 4 of a
  live body reaches `gHandleTumblingFlyer` (80032F3C.c:74-99), a dead body (`+0xFA == 5`) is counted
  by `func_800357C0` case 4 (`gHandleStrategicDroneMessage.c:148-161`): `+0x100 -= gFrameDelta`,
  and when the s16 result is not positive `gRearmDroneWander` (`gRearmDroneWander.c:128-161`)
  re-arms the drone: health `+0x1C = +0x1E`, state `+0xFA` back to the spawn's initial state
  (`+0x134->+0x1D`, `:156`; transient 4 at `:136`), home `+0xD0` to `+0x50`, new random heading,
  `D_8009FA94->unkE0 = 9`. The per-frame message 4 driver is `gProcessDeferredEntityUpdates`
  (`gProcessDeferredEntityUpdates.c:54-63`) for every active table entry with runtime id > 0 and
  health < 0.
- Port: `SkyCaptainSystem.AdvanceCore` (`LevelSceneSkyCaptain.cs:622-663`) pulls `Target.Health`
  into the body, ticks the drone only while `FA != 5`, writes the tick result back to
  `Target.Health` (`:634`) and then calls `world.ProcessDeferredUpdate(deferred)` (`:640-644`) -
  the dead body's message 4 only arrives through that deferred call because the drone is not in
  `EntityWorld.Units`. `HandleDroneMessage` case 4 when `body.FA == 5` calls
  `StepDeadDrone(Drone!, _frameDelta)` (`:680-683`), which subtracts `_frameDelta` from
  `Body.F100` and calls `RearmDrone` (`:725-731`, bridge `:740-749`) ->
  `StrategicDroneHandler.RearmDroneWander` (`StrategicDrone.cs:185-210`). `FA = 5` is set in
  `HoverEnemyTick.cs:184`; `Visible` is `FA != 5` (`LevelSceneSkyCaptain.cs:227`).

## Implementation

### Frame-by-frame trace (CONFT.MIS, record 287, `scene.AdvanceSoloFrame(RetailClock.TicksPerFrame,
0, 0, default)`, lethal `DirectHit` through `SkyCaptainTarget.HandleMessage`, scratch probe deleted)

Record 287: `u38 = 1` (spawn `+0xFA`), `u39 = 0` (no placement bits), `u4C = 7680`, `u4E = 1280`,
health 1000, difficulty 4 -> `+0x1E = 750`, `+0x100 = +0xFE = (1280 * 75) >> 6 = 1500`.

| frame | `+0xFA` | `+0x100` | `Target.Health` | what the port did (C) |
| --- | --- | --- | --- | --- |
| spawn | 1 | 1500 | 750 | `gInitHoverEnemy` (`+0x100 = +0xFE`, `+0xFC/+0xFE` from `+0x4C/+0x4E`, gInitHoverEnemy.c:214-216) + `gInitStrategicDrone` (`ai+0x1D = +0xFA`, gInitStrategicDrone.c:200) |
| 0 (hit) | 1 | 1500 | -1 | lethal hit through `gApplyEntityBaseDamage` (gApplyEntityBaseDamage.c:101-103), `+0x1C = -1` |
| 1 | 3 | 1500 | -1 | deferred arm: `+0x1C < 0` -> message 4 (8004CE04.c:59-60) -> `gHandleStrategicDroneMessage` case 4 falls to `gHandleTumblingFlyer` case 4: `+0xFA = 3`, `+0xDC = +0x78` scaled by `+0xF4` (gHandleTumblingFlyer.c:84-90) |
| 2-45 | 3 | 1500 | -1 | `case 3` dive, `+0x100` untouched (gUpdateHoverEnemy.c:278-291) |
| 46 (impact) | 5 | 1495 | -1 | ground impact: `+0x1C = +0x1E` then `= -1`, `+0x24 \|= 0x35`, `+0x100 = (10-4)*150+600 = 1500`, then that same frame's message 4 subtracts `gFrameDelta = 5` (gUpdateHoverEnemy.c:249-274 + gHandleStrategicDroneMessage.c:148-158) |
| 47-344 | 5 | -5 per frame | -1 | one deferred message 4 per frame, no tick (`FA == 5` returns 0 at 800357C0.c:141-144) |
| 345 | 1 | 0 | 750 | s16 timer not positive -> `gRearmDroneWander`: `+0x1C = +0x1E`, `+0x50 = +0xD0`, `+0xFA = ai+0x1D = 1`, `unkE0 = 9` (80035698.c:128-161) |
| 346+ | 1 | 0 | 750 | message 6 ticks again, the body flies off its home cell |

Three deaths per map, measured relative to each hit: CONFT impact 46/45/45, re-arm 345/344/344;
JOKE (spawns `+0xFA = 4` because `u39 = 12` has bit 2) impact 53/49/54, re-arm 352/348/353; OVMP
impact 58/59/41, re-arm 357/358/340; SLIM impact 53/49/50, re-arm 352/348/349. `Visible` is true
and `Target.Health` back at 750 after every re-arm; JOKE/OVMP/SLIM re-arm into state 4 (descent)
and land into 0. HK is not measurable in the port: `EnableMechMovement` throws
`Actor 12 has no supported WALK spawn record` (pre-existing, unrelated to this todo).

### What bounds "does it come back", with the C lines

1. **Delivery needs a negative health word at the deferred pass** (`gProcessDeferredEntityUpdates.c:59`).
   The port's `AdvanceCore` writes `Target.Health = +0x1C` right before that call, so the corpse is
   always counted down while `+0xFA == 5`; the `+0x100` decrement is 5 ticks per frame
   (`_frameDelta` = the frame's `gFrameDelta`), never stale.
2. **The corpse timer is `(10 - difficulty) * 150 + 600`** (`gUpdateHoverEnemy.c:252-255`,
   `k = gGameSession[0x13]`), i.e. 600..2100 ticks = 2..7 s at 300 ticks/s - 300 frames at
   difficulty 4 - plus the 40..60 frames of dive, roughly 6 s of game time before the Captain is
   back.
3. **The re-armed body returns to its home cell, not to the fight**: `gRearmDroneWander.c:154`
   `self->unk50 = self->unkD0`, i.e. the spawn position of the record (CONFT record 287:
   `1470974, 15344, 853502`). A player who killed it at the other end of the map sees it reappear
   out of sight at its own base about six seconds later - the same in retail.
4. **A lethal hit inside the approach radius is healed away before the deferred pass**:
   `gUpdateStrategicDrone.c:143-168` runs `gResetDroneApproach` when `+0x1C < limit` (the halved
   `ai+0x1E`) and the planar octagonal distance to the strategic node is below `0x4000`, and
   `gResetDroneApproach.c:64-75` restores `+0x1C = +0x1E` and `+0xFA = 0`. Measured in the port
   (scratch probe): a lethal hit inside that radius leaves `Target.Health = -1` for exactly one
   frame, then the message-6 tick restores it to 750 and `+0xFA` stays 1 for 4000 frames - the drone
   does not die. This is retail's own rule, not a port deviation; it is the only state in which the
   port keeps a killed Captain alive.
5. The retail active table cannot drop the drone: CONFT/HK/JOKE/OVMP/SLIM type-0x25 records all
   carry flag word `0x92348`, bit 3 = `0x8` (`node->flags & 8`, gCullActiveEntitiesSolo.c:142), so
   `gProcessDeferredEntityUpdates` reaches it at any distance - the port's unconditional deferred
   arm matches.

### Mutation proof (production-path regressions, restored byte-identically)

`sha256 d966066c…` (`LevelSceneSkyCaptain.cs`) and `4186afdf…` (`StrategicDrone.cs`) before and after
every mutation, each rebuilt without `--no-build`:

- `StepDeadDrone`: drop the `RearmDrone()` call -> `SkyCaptainRearmSceneTests` 0/2, both red.
- `StepDeadDrone`: `if ((short)diff > 0)` -> `>= 0` (one frame early) -> 1/2 red,
  `Assert.Equal` expected 299, actual 300.
- `RearmDroneWander`: `o.FA = ai.InitialFA` -> `o.FA = 5` (the reported symptom: the re-arm runs but
  the body stays dead) -> the 34-test filter is 7 failed / 27 passed:
  `SkyCaptainRearmSceneTests` 2/2 red, `UnitHitAndDeathAnimationTests.APlayerBeamHitsTheSkyCaptain…`
  red, 4 `SkyCaptainDroneTests` red. Restored: 34/34 green.
- `if ((short)diff > 4)` is an equivalent mutation for this data (the timer lands on the same
  frame): no test change, reported for completeness.

### The two to four type-0x25 records per map are the round ladder of one Captain (`## Open` item 2)

Item 2 read the census (18 Cact type-0x25 records over the five PA archives) as "retail builds
several Captains at load". The C and the records' own inlined load scripts say the opposite: the
records are alternate variants of the one Captain, chosen by the Precinct Assault round word, and
exactly one of them ever becomes an entity. Nothing was changed in the port.

- **A failed first load script drops the request before it can become an entity.**
  gCreateModuleAssetFromHeader.c:77-81 runs the script inlined at header +0x38 and jumps to `done`
  (`:109`) when its low byte is 0 - before `gAllocMemory` builds the asset (`:86-108`).
  gLoadQueuedAssets.c:191-192 only hands an asset-bearing `Cact` request to gLoadActorChunk, so a
  rejected record never reaches `gGetEntityHandlerForType` / `gSpawnQueuedEntityAndGetId`
  (gLoadActorChunk.c:146-165).
- **One surviving request is exactly one entity.** gLoadActorChunk.c:158-164 calls
  `gSpawnQueuedEntityAndGetId` once; gSpawnQueuedEntity.c:54-59 allocates one block from the
  handler's message-1 size, assigns one id from `D_8009F7A0`, runs message 2 (gInitStrategicDrone,
  which allocates that entity's own 0xB4 AI record, gInitStrategicDrone.c:149) and links one entry
  into D_8009FA40. Per-Captain state is therefore per record; there is no second body to give one.
- **Every shipped type-0x25 first script is the same two-term gate** - `GameSession[3] == 1` and a
  band on `GameSession[19]`, i.e. `D_8009FA94 + 0x4C`. Opcodes: `0x83 0x10 0x81 0x21` push 3, load
  `gGameSession[3]`, push 1, `==` (gInterpretEntityScript.c:180-182, :219-220, :328-330); the band
  is `0x93 0x10 <n> 0x23/0x25 0x2c` = load `gGameSession[19]`, compare `>`/`<` n, `&&`
  (gInterpretEntityScript.c:334-362). The measured bands and the record that passes them:

  | map | records (header offset) | band on `+0x4C` |
  | --- | --- | --- |
  | CONFT | 287 (`0x18AA98`), 295 (`0x18AE64`), 296 (`0x18AF94`), 297 (`0x18B0C4`) | `< 3`, `3..5`, `6..8`, `> 8` |
  | HK | 64 (`0x1B39A8`), 31 (`0x1B3CB8`), 46 (`0x1B3DE8`), 66 (`0x1B3F18`) | `< 3`, `3..5`, `6..8`, `> 8` |
  | JOKE | 164 (`0x1B635C`), 292 (`0x1B7594`) | `< 9`, `== 9` |
  | OVMP | 98 (`0x1B60E0`), 116 (`0x1B64AC`), 117 (`0x1B65DC`), 120 (`0x1B670C`) | `< 3`, `3..5`, `6..8`, `> 8` |
  | SLIM | 164 (`0x1A6690`), 347 (`0x1A689C`), 348 (`0x1A69CC`), 349 (`0x1A6AFC`) | `< 3`, `3..5`, `6..8`, `> 8` |

  The bands partition 0..9, so one record matches at any round, and the four variants stand within a
  few hundred units of the same base corner (CONFT 287 at `1470974, 0, 853502` vs 297 at
  `1470976, 0, 852480`; JOKE's two records at the identical `1433600, 0, 983040`).
- **The band word is the PA round index, not a difficulty.** gGameMain.c:207 clears `+0x4C` at boot,
  gDrawPlayerResultsScreen.c:114-116 formats `+0x4C + 1` as the 1P round and increments it after a
  finished match, gGameMain.c:273-276 ends the round loop at 10, and gInitStrategicDrone.c:134-139
  clamps the same word to 0..9 when the Captain's message 2 runs.
- **2P builds none of them**: `GameSession[3] == 1` is the first term of all 18 scripts, so a 2P
  Precinct Assault match has no Sky Captain record at all.
- **The port matches retail round 0.** LevelScene seeds `GameSession[3] = 1` and leaves `+0x4C` at 0
  (LevelScene.cs:960-967), the production walk builds one record per map (287 / 64 / 164 / 98 / 164),
  and `SkyCaptainSystem.PrepareFromRecords` (LevelSceneSkyCaptain.cs:279-308, selector :292-294) picks the first
  type-0x25 Cact record, which is that same round-0 record in all five archives; the scene's
  `loadActor` hook (LevelScene.cs:988-997) completes the spawn at exactly that request's archive
  position, so the Captain is placed by the load walk and not by the fallback.

Regressions: `tests/FutureCop.Assets.Tests/SkyCaptainSpawnCensusTests.cs`, three `[RetailFact]`s, all
through the production walk `PurchasePadSystem.LoadFromMission` with the `loadActor` hook the scene
uses and through a real `LevelScene`:

- `OnlyOneCaptainRecordPerRoundSurvivesItsLoadScriptOnEveryPaMap` - per archive: the type-0x25 census
  is the shipped id set and every one of them is a `Cact` request (all `Csac` containers excluded by
  the C's own gate), exactly one record per round of 0..9 survives, it is the record of the table
  above, and the ten rounds reach every ladder record. Measured: 5 archives x 10 rounds, all green.
- `TwoPlayerModeBuildsNoCaptainRecord` - `GameSession[3] = 2` leaves zero surviving type-0x25
  requests on all five archives at every round.
- `TheSceneBuildsTheRoundZeroRecordOfEveryPaMap` - `new LevelScene(path) { EnableCsacSpawner = true }
  .EnableObjectives()` on each archive gives a live `Drone` whose `Record.Id`/`HeaderOffset` are the
  walk-built record (287/64/164/98/164), i.e. one Captain, not four.
- Filtered run on the delivered tree: 3 passed / 0 failed / 0 skipped, exit 0.
- Mutations (each file restored byte-identically, `sha256sum -c` OK, rebuilt without `--no-build`):
  `PrepareFromRecords` `.FirstOrDefault()` -> `.LastOrDefault()` -> 1 failed / 2 passed, the scene
  test reporting `Expected: 287, Actual: 297`; dropping the `if ((status & 0xFF) == 0) continue;`
  gate of PurchasePadSystem (the `gCreateModuleAssetFromHeader.c:80-81` arm) -> 3 failed / 0 passed,
  every `Assert.Single` reporting "The collection contained 4 items".

## Task

1. Reproduce in the port with a retail PA/CONFT run (or the existing drone tests plus a scratch
   probe through the real frame path): kill the Sky Captain and step the frames until the corpse
   timer would expire in retail; record `FA`, `F100`, `Target.Health`, the deferred deliveries and
   whether `RearmDrone` runs. - done, see `## Implementation`.
2. Compare against the C chain above and fix the proven divergence on the production path. - no
   divergence; nothing to fix.
3. Add a production-path regression that kills the drone through the real damage path and drives it
   back to visible with the tick running; mutation-proof it. - already delivered:
   `SkyCaptainRearmSceneTests.LethalHit_RetailCountdown_RearmsAtHome_AndTheDroneFliesAgain` and
   `UnitHitAndDeathAnimationTests.APlayerBeamHitsTheSkyCaptainAndItsDeathScriptRuns` (beam kill ->
   impact -> countdown -> re-arm -> visible -> damaged again); the mutation proof above shows both
   are live on the re-arm words.
4. Settle how many Captains a shipped map spawns (the two to four type-0x25 records). - done: one,
   the round ladder of the same Captain, with the census, the ten-round production walk and the two
   mutation proofs in `## Implementation`; no production change needed.

## Acceptance

- The frame-by-frame trace of the kill and the rearm is recorded with the C lines it matches. -
  `## Implementation`.
- A proven divergence is fixed on the production path; removing the fix turns the new regression
  red. - no divergence exists; the existing production-path regressions are red under the
  re-arm mutations above and green on the delivered code.
- How many type-0x25 bodies a shipped map spawns is settled with the C lines and the census, and a
  production-path regression plus a mutation proof hold it. - one body per map, the round ladder of
  that Captain; see the `## Implementation` subsection and `SkyCaptainSpawnCensusTests` (3 red under
  the two mutations, 3 green on the delivered tree).
- The full retail Assets and Gpu suites pass. - historical delivery measurement only: Assets 5268/0/0
  (exit 0), Gpu 144/0/0 (exit 0); not re-run at the current base or docs delivery.

## Open

- **Kai's report and playtest:** the weapon, waiting time and player location were not recorded.
  No window/device playtest was performed in this re-verification; do not infer that Kai's reported
  symptom is resolved. If it recurs, record `+0xFA`, `+0x100`, `Target.Health` and `MatchResult`
  throughout the real run, including the wait and location. The earlier frame trace is historical,
  not a reproduction of Kai's particular run.
- **Round progression and labelled deviations:** settled at base `4a190bb1` as reachable in retail
  (the ladder records' second load scripts set the gate words `+0x44 = 1` / `+0x40 = 0` at every 1P
  load and nothing rewrites them in-match) - the port gap is owned by todo 312
  (`docs/todo/312-precinct-assault-round-progression.md`); the census here still proves only the
  round-0 selection and the load-script gate, not playable later rounds.
- **HK end-to-end:** settled at base `408f4a3` (task/1223-274) - the todo 309 negative-heading spawn
  port (package 1222) removed the `EnableMechMovement` blocker, and `SkyCaptainRearmHkTests` now runs
  the real HK 2P split session through kill, corpse countdown and re-arm with the retail words pinned
  (newest `## Status` block). What remains is Kai's actual playtest of the HK session and todo 312
  (round progression: the port still runs the fixed strategy level 4 and the round-0 record).
- **Delivery gates:** the lead must run the full retail Assets and Gpu suites on the exact delivery
  SHA and asset-free CI separately. The historical Acceptance counts above are not results for this SHA.
  Applicable device-only checks and Kai's actual playtest remain unverified.
