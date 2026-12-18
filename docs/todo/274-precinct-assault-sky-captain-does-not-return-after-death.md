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
  was standing are not recorded; the flight recorder below shows what the port does in every one of
  those cases.
- C chain: the drone body is a HoverEnemy of type 0x25 (`gInitStrategicDrone.c`); message 4 of a
  live body reaches `gHandleTumblingFlyer` (80032F3C.c:74-99), a dead body (`+0xFA == 5`) is counted
  by `func_800357C0` case 4 (`gHandleStrategicDroneMessage.c:148-161`): `+0x100 -= gFrameDelta`,
  and when the s16 result is not positive `gRearmDroneWander` (`gRearmDroneWander.c:128-161`)
  re-arms the drone: health `+0x1C = +0x1E`, state `+0xFA` back to the spawn's initial state
  (`+0x134->+0x1D`, `:156`; transient 4 at `:136`), home `+0xD0` to `+0x50`, new random heading,
  `D_8009FA94->unkE0 = 9`. The per-frame message 4 driver is `gProcessDeferredEntityUpdates`
  (`gProcessDeferredEntityUpdates.c:54-63`) for every active table entry with runtime id > 0 and
  health < 0.
- Port: `SkyCaptainSystem.AdvanceCore` (`LevelSceneSkyCaptain.cs:608-632`) pulls `Target.Health`
  into the body, ticks the drone only while `FA != 5`, writes the tick result back to
  `Target.Health` (`:620`) and then calls `world.ProcessDeferredUpdate(deferred)` (`:626-630`) -
  the dead body's message 4 only arrives through that deferred call because the drone is not in
  `EntityWorld.Units`. `HandleDroneMessage` case 4 when `body.FA == 5` calls
  `StepDeadDrone(Drone!, _frameDelta)` (`:666-669`, `:711-718`), which subtracts `_frameDelta` from
  `Body.F100` and calls `RearmDrone` (`:726-735`) -> `StrategicDroneHandler.RearmDroneWander`
  (`StrategicDrone.cs:181-194`). `FA = 5` is set in `HoverEnemyTick.cs:184`; `Visible` is
  `FA != 5` (`LevelSceneSkyCaptain.cs:227`).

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
  (LevelScene.cs:953), the production walk builds one record per map (287 / 64 / 164 / 98 / 164),
  and `SkyCaptainSystem.PrepareFromRecords` (LevelSceneSkyCaptain.cs:279-294) picks the first
  type-0x25 Cact record, which is that same round-0 record in all five archives; the scene's
  `loadActor` hook (LevelScene.cs:974-984) completes the spawn at exactly that request's archive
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
   back to visible with the tick running; mutation-proof it. - already delivered by todo 160/182:
   `SkyCaptainRearmSceneTests.LethalHit_RetailCountdown_RearmsAtHome_And_TheDroneFliesAgain` and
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
- The full retail Assets and Gpu suites pass. - measured on this delivery head: Assets 5268/0/0
  (exit 0), Gpu 144/0/0 (exit 0).

## Open

- The report itself: which weapon killed the Captain, how long Kai waited for its return and where
  he stood. On the delivered head the Captain is invisible for the dive plus
  `ceil(((10 - difficulty) * 150 + 600) / gFrameDelta)` frames (300 frames = 5 s at difficulty 4)
  and re-arms at its spawn cell (`gRearmDroneWander.c:154`). If his "doesn't come back" means it
  never reappeared at all, the run needs a flight recorder of `+0xFA`, `+0x100`,
  `Target.Health` and `MatchResult` (`AdvanceFrame` stops the level once the match result is set) to
  pin it.
- The port spawns exactly one type-0x25 body while every shipped PA map carries two to four records.
  - **Settled (`task/1219-274`)**: retail also spawns exactly one. The records are the round ladder
    of that Captain (`GameSession[3] == 1` plus a band on the round word `+0x4C`), a record whose
    first load script returns 0 is dropped before any entity exists
    (`gCreateModuleAssetFromHeader.c:77-81`, `gLoadQueuedAssets.c:191-192`), and the bands partition
    0..9 - see the `## Implementation` subsection with the per-map census, the ten-round walk and
    the two mutation proofs. No production change was needed; the port already builds the round-0
    record through the production walk.
- The port has no Precinct Assault round progression: `D_8009FA94 + 0x4C` stays at the value
  `GameSession[19]` has at load (0, `gGameMain.c:207`) for the load-time selection while
  `SkyCaptainSystem.Difficulty` keeps the fixed strategy level 4, and
  `SkyCaptainSystem.PrepareFromRecords` picks the first type-0x25 `Cact` record instead of the record
  the walk built. Round 0 is the only reachable round, and there the two agree on all five archives,
  so this is not a reachable divergence today; a round-progression todo has to route the offset the
  `loadActor` hook receives to the matching prepared record. The same word also scales the Captain
  itself (`gInitStrategicDrone.c:134-139`, `:169-203`): retail's round 0 is 0, the port keeps its
  fixed level 4 (the value every drone test pins, e.g. the 750 spawn health of the trace above), so
  that round-dependent scaling is a second thing such a todo would have to settle. The second load
  script of each ladder record also writes round-specific countdowns/script vars, which the port
  stores at load but that no round progression consumes yet.
- HK's own mission cannot be stepped in the port (`EnableMechMovement` throws
  `Actor 12 has no supported WALK spawn record`), so HK's Captain could not be exercised end to end.
  Its load-time census and its round ladder are covered by `SkyCaptainSpawnCensusTests` (record 64
  at round 0, and the four bands), but nothing steps its body.
