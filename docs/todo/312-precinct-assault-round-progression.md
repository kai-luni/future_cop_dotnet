Status: OPEN — pkg 1227 delivered (gameplay screen countdown transfer — more than a parity test: b3cbb93 also moved the stream service behind the suspension and state-4 gates; task/1227-312 b3cbb93, merge 07cbb58); the Open items below stay open.

## Status (pkg 1227)

Delivered on `task/1227-312` (commit `b3cbb93`, merge `07cbb58`): gameplay screen countdown parity
test (`GameplayScreenCountdownTests.cs`). More than a parity test: `b3cbb93` also moved the stream
service (`ServiceScriptEvents`, `gServiceStreamRequestQueue`/`func_80029C34`) from the frame close
into the gated body behind the suspension (`gWasSuspended`) and screen-state-4 gates
(`LevelScene.cs`).

## Problem

The port has no Precinct Assault round progression. At base `4a190bb1` it seeds
the session round word `GameSession[19]` (`D_8009FA94 + 0x4C`) at 0 and never
advances it (`LevelScene.cs:967` seeds only `GameSession[3] = 1`), fixes the
Captain strategy level at 4 (`LevelSceneSkyCaptain.cs:59`,
`Economy = new() { S4C = 4 }`), and selects the first type-0x25 Cact record
(`LevelSceneSkyCaptain.cs:292-294`) instead of the record the load walk built
for the current round. Retail 1P Precinct Assault advances the round word after
every finished match and loads the next round, so the Captain ladder record and
the round-dependent scaling follow the round word. The sky-captain census settled at this
base that retail round progression exists and is reachable in the shipped PA
path (evidence below); this todo owns the port gap. The HK kill-and-rearm frame
path stays with the sky-captain census and the negative-heading start.

## Evidence

- **The round word and the loop (C).** `gGameSession + 0x4C` (word 19) is the PA
  round word: cleared at boot (`gGameMain.c:207`); the 1P results screen formats
  `+0x4C + 1` as the round and increments it when the gate words differ
  (`gDrawPlayerResultsScreen.c:111-117`: `gScratchBlockPtr[2] = gGameSession->unk40 == gGameSession->unk44;`
  then under `gPlayerCount == 1`, `if (gScratchBlockPtr[2] == 0) gGameSession->unk4C++;`;
  asm `func_80028164` @ `0x800281A8-0x800281C0` loads `0x40`/`0x44`, xors, and the
  increment arm follows). The screen-module finish maps the same comparison to the
  next state (`gFinishScreenModule.c:116-120`, state 9: `unk10 = 0` when
  `+0x40 == +0x44`, else `1`; asm `func_80025B7C` @ `0x80025C68-0x80025C90`).
  The main loop ends the round loop at 10 in 1P PA (`gGameMain.c:274-276`:
  `unk4C == 10 && unk5C == 1 && unkC == 1` -> `unk10 = 0`; `unkC`/`unk5C` are the
  mode words `gSelectPrecinctAssault1P` sets: players = 1 at `+0x0C`, split = 1 at
  `+0x5C`). The shipped loop is therefore 10 rounds (round word 0..9), exiting to
  the front end when the word reaches 10.
- **Reachability: the shipped disc data holds the increment gate open at every 1P
  load.** Both gate words are zeroed at boot (`gInitRuntime` zeroes session words
  0..0x38; `gGameMain.c:190-213` touches neither `+0x40` nor `+0x44`). The second
  inline load script of every Sky Captain ladder record then stores
  `session[17] (+0x44) = 1` and `session[16] (+0x40) = 0` (op 29 stores;
  `gCreateModuleAssetFromHeader.c:77-83` runs script 2 only when script 1 passed).
  CONFT.MIS Cact 287 (header `0x18AA98`): script 2 at header `+0x38 + 0x0A`
  (length `0x37`), bytes at script offsets `0x0C-0x11`: `81 91 1D 80 90 1D`
  (push 1; push 17; storeSession; push 0; push 16; storeSession). The same
  55-byte script 2 (byte-identical within each map) sits in all 18 ladder records:
  CONFT 287/295/296/297 (`0x18AA98`/`0x18AE64`/`0x18AF94`/`0x18B0C4`), HK
  64/31/46/66 (`0x1B39A8`/`0x1B3CB8`/`0x1B3DE8`/`0x1B3F18`), JOKE 164/292
  (`0x1B635C`/`0x1B7594`), OVMP 98/116/117/120 (`0x1B60E0`/`0x1B64AC`/`0x1B65DC`/
  `0x1B670C`), SLIM 164/347/348/349 (`0x1A6690`/`0x1A689C`/`0x1A69CC`/`0x1A6AFC`).
  Each map's 2P-gated Cact 16 (CONFT `0x182050`, HK `0x1AB3A0`, JOKE `0x1AE190`,
  OVMP `0x1AD128`, SLIM `0x19E4BC`; script 1 = `GameSession[3] == 2`) carries a
  43-byte variant with the same two stores. Script 2 also zeroes countdowns 1/8,
  script vars 15/24 and session words 27..34, and stores 1/2/3/4 to session words
  40..43 (transient: `gInitStrategicDrone.c:206-209` zeroes `+0xA0[0..3]` at spawn).
- **Nothing else writes `+0x40`/`+0x44` in the shipped path.** A full scan of
  `asm/us/main.s` finds only the two readers (`func_80025B7C`, `func_80028164`)
  and the cheat handler `func_80060A0C` (`gApplyPlayerCheatCode.c:118-121`, cheat
  hash `0x01ADCFED`) touching `+0x40`; nothing writes `+0x44`. Symbolic
  disassembly of the RPNS pools of all five PA .MIS files (68-70 zero-terminated
  scripts each) shows zero accesses to session words 16/17, and the inline load
  scripts of all 57-59 request headers per map contain no other word-16/17 stores.
  The per-map `*LD.LSC` files are loading-screen assets (name table `D_8009B42C`
  indexed by `gModuleLoadState` in `gShowLoadingScreen`, `func_80025370` @
  `0x80025370`), not match-time scripts; the `*PO.LSC` content was not
  decompressed (unverified). Therefore a won 1P PA round reaches the results
  screen with `+0x40` (0) != `+0x44` (1): the round word increments and the next
  round loads with the word incremented. Correction (task/1223-312c): the "nothing
  else writes `+0x40`" scan above is refuted for the lost round - the shipped red
  goal path stores `+0x40 = 1` (the production run of
  `PrecinctAssaultMatchEndTests.cs:88-89` observes `GameSession[16] == 1` after the
  red dreadnought reaches pad 5; the writing script was not identified), so a lost
  round has `+0x40 == +0x44`: no increment (`gDrawPlayerResultsScreen.c:115-117`)
  and finish state 9 returns to the front end (`gFinishScreenModule.c:115-121`).
- **Round-dependent Captain behavior (what the port misses).** The ladder bands on
  `GameSession[19]` (script-1 hex verified): CONFT/HK/OVMP/SLIM `< 3`, `3..5`,
  `6..8`, `> 8`; JOKE `< 9`, `== 9` - 18 records, exactly one per round 0..9 per
  map (sky-captain census). `gInitStrategicDrone.c:134-139` clamps the word to 0..9;
  `:143-148` and `:155-163` set record flags by round; `:166-172` scales `obj+0xF4`
  (`-= (3 - w) << 11` for w < 3, `+= (w - 3) * 1056` otherwise); `:175-181` reduces
  health for w < 6; `:183-189` raises it for w >= 8; `:216-225` seeds session target
  counts for w > 0. `gUpdateStrategicDrone.c:176,220` reads the word live, and
  `gUpdateDroneStrategy.c` uses `+0x4C` as the strategy level (score bias
  `(9 - s4C) << 12` at `:487`, build batches `:326-344`, mode gates `:686`).
- **Port state at base `4a190bb1`.** `LevelScene.cs:967` seeds `GameSession[3] = 1`
  and leaves `+0x4C` at 0; no results screen or round loop exists;
  `LevelSceneSkyCaptain.cs:59` fixes `Economy.S4C = 4`; the selector
  `LevelSceneSkyCaptain.cs:292-294` takes the first type-0x25 Cact record (the
  round-0 record in all five archives); load hook `LevelScene.cs:988-997` and the
  labelled non-retail fallback `:1000-1004`. The port does run both inline load
  scripts (`PurchasePadSystem.cs:621-631`), so its VM state also receives
  `+0x44 = 1` / `+0x40 = 0` - but nothing reads them.
- **Verification limits.** The exact screen-state routing from match end into the
  results screen and out through finish-module state 9 was not independently
  re-traced (no writer of screen state 9 was found in `main.s`; mission overlay
  code inside the .MIS files was not disassembled). This settlement rests on the C
  lines and the disc gate-word evidence above; the sky-captain census round-2 record already
  cites the same results-screen increment and round-10 exit as established C
  behavior. Filtered runs at this base: `SkyCaptainSpawnCensusTests` exit 0,
  0 failed / 3 passed / 0 skipped; `SkyCaptainRearmSceneTests` exit 0,
  0 failed / 2 passed / 0 skipped.

## Task

1. Port the 1P PA round loop with the C order: increment `GameSession[19]` on the
   results screen when `+0x40 != +0x44` under 1P (`gDrawPlayerResultsScreen.c:111-117`),
   map the finish-module exit on the same comparison (`gFinishScreenModule.c:116-120`),
   reload the mission for the next round, and terminate at round word 10
   (`gGameMain.c:274-276`).
2. Route the Captain selection through the walk-built record for the current round
   word instead of the first type-0x25 record (`LevelSceneSkyCaptain.cs:292-294`),
   and drive the strategy level from the live round word instead of the fixed
   `S4C = 4` (`LevelSceneSkyCaptain.cs:59`), matching `gInitStrategicDrone.c:134-225`
   and `gUpdateDroneStrategy.c`.
3. Keep the C function boundaries, rounding, overflow behaviour and state order;
   reuse the existing load-script gate (`PurchasePadSystem.cs:621-631`) and the
   census tests. Recheck HK when its spawn blocker (the negative-heading start) is addressed.

## Acceptance

- A production-path test drives two consecutive 1P PA rounds on one map and
  asserts the round word, the selected ladder record (per the band table above)
  and the round-scaled Captain words match the cited C lines; mutating the
  increment or the selection turns it red.
- The round-10 exit leaves the round loop without loading an eleventh round.
- `SkyCaptainSpawnCensusTests` and `SkyCaptainRearmSceneTests` stay green on the
  filtered runs; the full retail Assets/Gpu suites and any device playtest remain
  lead-owned checks.

## Status (2026-12-20, base 394f3ee, task/1223-312c)
Delivered in pkg 1223 (task/1223-312c); the residual criteria in Open remain open.

Implemented (author: Claude Opus expert, one commit on `task/1223-312c`):

- **One round word.** `DroneStrategy.Glob.S4C` (`DroneStrategy.cs:23`) is bound to
  session word 19 like `F74`/`F78`; `SkyCaptainSystem.Economy` starts at 0
  (`LevelSceneSkyCaptain.cs:63`, `gGameMain.c:207`) instead of the fixed `S4C = 4`.
  `LevelScene.SessionRoundWord` (`LevelSceneMatchResults.cs:72`) replaces the
  isolated `SoloResultsRoundCounter`; `EnableFiring` copies
  `PrecinctAssaultSession.LevelRow` (`LevelScene.cs:598`), the walk is seeded with it
  (`LevelScene.cs:974`) and the bank stays authoritative after the bind (`:1026`).
- **Walk-built ladder record.** The `loadActor` hook selects the type-0x25 Cact record
  whose load scripts passed (`LevelScene.cs:1008`, `SkyCaptainSystem.SelectWalkRecord`
  `LevelSceneSkyCaptain.cs:324`), spawns it with the live word, stores the clamp back
  (`CompleteSkyCaptainSpawn`, `LevelScene.cs:772-779`, `gInitStrategicDrone.c:134-139`)
  and publishes it as gSinglePlayerEntity (`:781`, `gInitStrategicDrone.c:243`,
  `MatchScore.PublishSinglePlayerEntity`).
- **Results and loop.** The first 1P results draw increments the bank word when the
  result words differ (`LevelSceneMatchResults.cs:268`,
  `gDrawPlayerResultsScreen.c:111-117`); `MenuFlow.FinishResults` (`MenuFlow.cs:869`)
  maps finish state 9 (`PrecinctAssaultRoundLoop.FinishResultsState`,
  `gFinishScreenModule.c:115-121`), writes the word back to `LevelRow`, applies the
  round-10 override (`ApplyRoundLimit`, `gGameMain.c:274-276`) and on state 1 reloads
  the same mission without the front end (`gGameMain.c:280-298 -> :263`); otherwise it
  returns to the front end as before. The state-9 mapping is player-count independent
  in the C and is ported that way.
- **HK verdict: 2095 is faithful.** The impact countdown is
  `(10 - gGameSession[0x13]) * 150 + 600` (`gUpdateHoverEnemy.c:252-255`): 2100 at the
  2P session's round word 0, minus the same frame's delta 5; the old 1495 was the
  fixed level 4 (`(10 - 4) * 150 + 600 - 5`). The 600-tick shift is `4 * 150`; dead
  frames 299 -> 419, re-armed health 750 -> 250 (`gInitStrategicDrone.c:184-187`).

Re-derived pins (each attributed to the strategy level / round word the C reads):

| File | Pin | Old -> new | Attribution |
|---|---|---|---|
| `LevelSceneRasterGoldenTests` | 17 distinct digests in 29 cases: CONFT frame 120 with point tiles (orbit/chase x default, no-texture-animations, no-semi-blend, 4x no-props) and OVMP chase frame 120 + unseeded chase | e.g. `ADA4CE1D`->`5CAD7146`, `FEDD4FFE`->`6AA96169`, `453C4898`->`AFCBA34D`, `1B05ED71`->`1BA14E20`, `A2A6D3A2`->`2663DCEE`, `4BCC1D33`->`8EE29B1C`, `79A8EB7E`->`958B5F79`, `76562882`->`4D657705`, `84FED0F3`->`4ED366DA`, `C488ACC6`->`5BA6533D`, `E691BD5D`->`F4730360`, `BEA052BA`->`75F1D2FE`, `55D70D03`->`E0BFB38B`, `1F0FE8F1`->`F335CF34`, `EF57AA83`->`810F1069`, `950CF6F7`->`4B946BB0`, `4370E098`->`6EC8C54E` | round word 0 skips the `(rng & 3)` draw (`gInitStrategicDrone.c:216-217`) and seeds no Captain stock (`:228-233`); every frame-0, tile-suppressed and orbit-unseeded digest unchanged |
| same | point-tile changed pixels; OVMP UV-seed census | 45/49 -> 52/54; 19 -> 16 units (Captain-side type-5 id 77 and two type-9s not built) | same |
| `PeriodicParticleEmitterTests` | changed pixels, frame-120 digests, distinct keys | 45/49 -> 52/54, `FEDD4FFE`/`ADA4CE1D` as above, 60 keys + 5 ties -> 65 keys + 1 pair | same |
| `SplitScreenViewTests` | solo 30-frame digests | `9CA4215F`->`620B3788`, `E855DAA2`->`29758818`, `BC03252F`->`1D961187`, `59FE3EA0`->`4217B2C2`; counts unchanged | same |
| `LevelSceneMapZoneTargetTests` | next primary draw after load | #164 `-100260823` -> #163 `720049936` (C PRNG arithmetic recomputed from `gSeedPrng.c`/`gNextLcgRand.c`/`gAdvancePrimaryPrng.c`, seed 0x457) | three Captain spawn draws at round 0 |
| `SkyCaptainRearmHkTests` | countdown / dead frames / health | 1495 -> 2095, 299 -> 419, 750 -> 250 | `gUpdateHoverEnemy.c:252-255`, `gInitStrategicDrone.c:184-187` |
| `TurretSkyCaptainDamageTests`, `ConftPlayerCaptureTests` | Captain start health | 750 -> 250 | `gInitStrategicDrone.c:184-187` |
| `SkyCaptainSceneTests` | fresh-system spawn words; organic air build | `F4 = 65536 + 1056` -> `65536 - 6144`, `F1E 0xC0 -> 0x40`; organic scenario now starts at round word 4 (record 295) | `:171-174`, `:184-187`; level 0's mode-2 bias buys no aircraft there (`gUpdateDroneStrategy.c:697-708`) |
| `HoverQuartileLatchTests` | non-lethal quartile hit | 100 dmg on 192 -> 20 dmg on 64 | `:184-187` |
| `SoloResultsRoundTests`, `PrecinctAssaultMatchEndTests` | round word / level / exit | strategy word no longer isolated (0 -> 1 after a win, level follows); won round reloads CONFT at word 1 with Cact 287, lost round returns to the loadout | `gDrawPlayerResultsScreen.c:111-117`, `gFinishScreenModule.c:115-121` |
| `ScoreSessionTests`, `LevelSceneGapTests`, `SkyCaptainUnitCountTests`, `MovingCollisionCenterTests` (one control) | native stock / flyer trajectory | start at round word 4 (round 0 seeds no stock; the flyer's RNG trajectory at round 0 enters the parts the frame after the coarse-only position) | `:216-233` |

Attribution controls: head production with only the spawn's strategy level forced to 4
(`LevelScene.CaptainStrategyLevelOverride`, test-visible, no retail path sets it)
passes the **base** versions of the 11 pin-moving retail classes 192/0/0 and the
base raster class + HK 40/0/0; the committed theory
`TheRoundWordStrategyLevelAloneMovesTheFrame120Digests` shows both digests in one replay.

New test `PrecinctAssaultRoundProgressionTests` (5): two consecutive won rounds from
level-select row 2 (word 2 / Cact 287 / level 2 -> "Round 03" -> reload at word 3 /
Cact 295 / level 3 with C-derived `BaseF4`, health and stock -> word 4); round-10 exit
from row 9 (Cact 297) to the front end without a reload; `ApplyRoundLimit`/state-9
table; fresh round 0 (Cact 287, level 0, zero stock); every CONFT round word 0..9 builds
its ladder record with its scaling and publishes it to the score.

Mutations (each `dotnet build --no-incremental`, filter run, `git checkout --`, sha256
identical, rebuilt green): (a) spawn reads fixed 4 -> 42 F / 13 P of 55 (raster 33 =
29 re-pins + 4 attribution cases, new class 4, HK 1, match-end 2, solo 2); (b) no
results increment -> 4 F / 7 P; (c) no walk selection -> 3/2; (d) no round seed -> 3/2;
(e) no reload -> 2/5; (f) no round limit -> 2/3; (g) no `LevelRow` copy -> 3/4;
(h) no gSinglePlayerEntity publish -> 1/4; (i) no `LevelRow` write-back -> 3/4;
(j) inverted state 9 -> 5/2; (k) `S4C` unbound from the bank -> 3/8. sha256 pairs:
`LevelScene.cs` cd28b012baf78c3df6fe9d4a26e422f42a977a5ee8e90b3ba0dfbfaf7f06ccee,
`LevelSceneMatchResults.cs` 4fa429479004df81f0f3fa96f77484d976a2370647cfa01b51b851f6e81b26b5,
`MenuFlow.cs` 23b93e8707fbfd4a134340392bfd68bfe36bf33ca94c0177dfc7e749593fa7ca,
`PrecinctAssaultRoundLoop.cs` c4f2f58b3e1f822e60a9e488d469427d6a4e24859c54340556c9d59122ebb3d5,
`DroneStrategy.cs` 50ba8646f32204f2505e33984096f073a79c79144975bef9b442639723b4e693
(before = after for every mutant).

Filtered runs on the delivery code (exit 0, Failed/Passed/Skipped):
LevelSceneRasterGoldenTests 0/43/0, SkyCaptainSceneTests 0/18/0,
SkyCaptainSpawnCensusTests 0/3/0, SkyCaptainRearmSceneTests 0/2/0,
SkyCaptainRearmHkTests 0/1/0, SoloResultsRoundTests 0/4/0,
PrecinctAssaultMatchEndTests 0/2/0, MenuFlowTests 0/76/0, HeavyUnitPurchaseP2Tests
0/3/0, CactArchiveOrderTests 0/6/0, ResupplyShippedPlacementTests 0/3/0,
PadPairTestBoundaryTests 0/1/0, MuzzleEffectGeometryTests 0/8/0,
MountedCarrierClassFiveTests 0/4/0, PrecinctAssaultRoundProgressionTests 0/5/0.
A diagnostic filter over the 195 classes that load a scene, the Captain or the score
(not the full suite): 2 failed / 1622 passed - `CactClassFiveResidualTests` (27 vs 33)
and `LinkedPropTickResidualTests` (55 vs 69), both failing identically at base 394f3ee
with the same filter.

## Open

- Screen-state routing: round-8 parity addition (audit base `8e01ee034052e67ad08fae648d2911ea24845d9c`): transfer `tests/host/leaf_entity_r8_harness.c:1042` (`test_80027D9C`) for `gAdvanceGameplayScreenCountdown` (`func_80027D9C`, `src/game/gameplay-ai/gAdvanceGameplayScreenCountdown.c:50-95`). The existing `LevelSceneMatchResults.AdvanceMatchResults` (`src/FutureCop.View/LevelSceneMatchResults.cs:240-270`) covers only the solo Sky Captain countdown/result subset; pin the suspension and screen-state-4 gates, stream service, positive-countdown decrement, `-1` expiry store, split-mode sound calls, `0xD` versus `0xB` transition, and unconditional queued-asset tail on the real frame path. Keep this with the unresolved retail finish-module trace below rather than creating a duplicate todo.
- Screen-state routing: settled negative for the main executable (asm census in the
  `## Status (2026-12-21, base 66313b18f12501835207e6d3e6cbfebdc4ce93ff, task/1225-312)`
  block below) - no writer of screen state 9 exists among the 11 retail writers of
  `D_8009FA00`, and the results-panel confirm writes 5 or 14; the confirm path stays as
  ported. Newly recorded and unresolved: the retail finish-module jump table wires the
  `unk40`/`unk44` compare arm to current states 11/12, not 9 (current state 9 maps to
  `unk10 = 4`), which contradicts the C reconstruction the port's routing comment cites;
  which current state the retail results panel actually runs under, and whether the
  compare arm is reachable from the results confirm, still needs a trace of
  `gRunGameFrameLoop` (func_80028618) / `gRunScreenModule` (func_800287F4) and possibly
  the .MIS overlay code (not disassembled). Lead-owned.
- Lead-owned: full retail Assets/Gpu suites and asset-free CI on the delivery SHA, and
  Kai's playtest (win a CONFT round, confirm the next round loads - its results read "Round 02" - with a
  stronger Captain; lose one and land in the front end).

## Gpu pin re-derivation (2026-12-20, task/1223-gpu)

`TvMenuFocusTests` (tests/FutureCop.Gpu.Tests) still asserted the pre-312 approximation
(`MenuScreen.Loadout` after a results confirm) and failed 3/6 at 19c8c04. Re-derived
from the C with the live session state captured at each confirm (all three tests:
result words `+0x40 = 0` != `+0x44 = 1`, round word already incremented 0 -> 1,
`Players = 1`, `Split = 1`, screen Results): a won 1P round increments the word
(`gDrawPlayerResultsScreen.c:111-117`), finish state 9 maps the differing words to
state 1 (`gFinishScreenModule.c:115-121`), the round-10 override does not apply at
word 1 (`gGameMain.c:274-276`), and state 1 reruns the same mission
(`gGameMain.c:280-298 -> :263`), so all three confirms reload into `MenuScreen.Scene`.
None of the three is a lost round (red goal stores `+0x40 = 1`, words equal -> state 0
-> front end/`Loadout`) or a round-word-10 exit; those stay pinned by
`PrecinctAssaultRoundProgressionTests`/`SoloResultsRoundTests`. Lines 95/127/185
`Loadout` -> `Scene`; every suppression/reconciliation assert unchanged. Filtered run
0/6/0, full Gpu project 0/179/0; mutation (line 127 back to `Loadout`) went red
1/5/0 and was restored via patch.

## Status (2026-12-21, base 5a52da98e78fc92090cdc7c3f4b5944b9a6e1821, task/1224-312)

Closed the three open residuals of this todo (one commit on `task/1224-312`; the
screen-state routing is untouched, the results-panel confirm path stays as ported):

- **Fire-owner facing `+0x44`.** `TickWorld.StepSlot` now builds the owner with
  `FacingX/Y/Z = o.BasisRows[2][...]` (`LevelSceneSkyCaptain.cs:1106`): entity `+0x44`
  is the third body-basis row (rows at `+0x2C/+0x38/+0x44`, `gInitHoverEnemy.c:267`
  `gBuildBasisFromAxis(&obj->unk78, obj->unk2C)`), the word `func_8005F6E8` reads at
  `gFireEntityWeapon.c:238` (actor vector) and dots at `:303` in the angle gate
  (`:302-320`). It was zero before, so every target classified as "side".
- **Round-dependent angle-gate descriptor rewrites enabled.**
  `RewriteBodyGateFlags` (`LevelSceneSkyCaptain.cs:552`, `gInitStrategicDrone.c:141-147`:
  `(src->unk26 | 0x20) & 0xFFF8`, then `|2` above round 0, `|6` at round 0) and
  `RewriteSlot0GateFlags` (`:560`, `:155-162`: `(src->unk5A | 0x20) & 0xFFF8`, `|6`
  below round 3, `|2` below round 7, masked word alone from round 7) are applied in
  `Create` before each slot init reads its descriptor (`:452` body `+0x26` before the
  body-slot init, `:455` slot-0 `+0x5A`); slot 1's `+0x6A` keeps the record's own flags
  (`:164-165` inits from `src+0x68`). The C mutates the record in place; the port
  rewrites the descriptor copy - idempotent, since `(x|0x20)&0xFFF8` clears bits 0-2
  before the round bits are OR-ed back.
- **Clamp write-back pinned.** `TheSpawnClampsAnOutOfRangeRoundWordAndWritesItBack`
  drives the production load walk with session word 10 (loads the >8 band's Cact 297,
  spawn clamps the bank word to 9 and scales at 9) and -1 (Cact 287, clamps to 0),
  asserting the write-back through `LevelScene.SessionRoundWord`
  (`gInitStrategicDrone.c:134-139`; write-back at `LevelScene.cs:776`).

New tests in `PrecinctAssaultRoundProgressionTests` (class now 8):
`EveryRoundWordRewritesTheAngleGateDescriptorFlags` (:302, every round word 0..9 through
the production walk, flags derived from the record bytes and the C formulas alone),
`TheFireOwnerFacingDrivesTheAngleGateAtRoundZeroAndRoundFive` (:333, production
`TickWorld.StepSlot` -> scheduler -> `func_8005F6E8` gate with the target placed
front/behind/beside a +X facing built by the production basis builder; round 0 `|6`
refuses back and side, round 5 `|2` refuses back only) and
`TheSpawnClampsAnOutOfRangeRoundWordAndWritesItBack` (:394).

`SkyCaptainProjectileTests` re-parked its walker: fixed `+X` parking -> the live front
cone of the basis row `+0x44`, re-parking every frame (`ParkInFrontCone`, :73), and the
shot assert became `aimDot > 0` (shot flies at the parked player) instead of `DirX > 0`.
Load-bearing: with the facing live, a fixed world-direction parking can fall outside
the front cone and the round-0 `|6` bits refuse it (mutation M1 below turns this test
red). No digest moved: `LevelSceneRasterGoldenTests` and `SplitScreenViewTests` pass
unmodified, no screen pin moved (`MenuFlowTests` green), so the `TvMenuFocusTests`
(Gpu) condition did not trigger. A scratch probe file from the working session
(`TempProbe312Tests.cs`) was deleted uncommitted.

Mutations (each `dotnet build --no-incremental`, filtered run unpiped, restore
byte-identical, rebuild green; sha256 before == after for every mutant):
(a) owner facing zeroed (`LevelSceneSkyCaptain.cs:1106`) -> 2 F / 10 P / 0 S, rc 1
(`TheFireOwnerFacingDrivesTheAngleGateAtRoundZeroAndRoundFive`,
`SkyCaptainProjectileTests.ProductionPath_CaptainAcquiresPlayerAndFiresWithinBoundedFrames`);
(b) both gate rewrites skipped (`:452/:455`) -> 2 F / 10 P / 0 S, rc 1
(`EveryRoundWordRewritesTheAngleGateDescriptorFlags`,
`TheFireOwnerFacingDrivesTheAngleGateAtRoundZeroAndRoundFive`);
(c) clamp skipped (`:441`) -> 1 F / 7 P / 0 S, rc 1
(`TheSpawnClampsAnOutOfRangeRoundWordAndWritesItBack`).
sha256 pair `LevelSceneSkyCaptain.cs`
`e642448d215faebc8e3f3fbdf22785430ce5385c2244fedb248214c2e8a8c127` (before = after for
every mutant; test files `PrecinctAssaultRoundProgressionTests.cs`
`d6dfb3271854691cd854ad6320219bf2c95b229d32cca5188654fbffa06b1cfb`,
`SkyCaptainProjectileTests.cs`
`e468f865f69c5806a1fa7402dbfec818f17c2db4c2e83ba46cef2cfc099ca78b` unchanged throughout).

Filtered runs on the delivery code (exit 0, Failed/Passed/Skipped):
PrecinctAssaultRoundProgressionTests 0/8/0, SkyCaptainProjectileTests 0/4/0,
SkyCaptainSceneTests 0/18/0, SkyCaptainSpawnCensusTests 0/3/0,
SkyCaptainRearmSceneTests 0/2/0, SkyCaptainRearmHkTests 0/1/0,
SkyCaptainUnitCountTests 0/1/0, SkyCaptainBodySlotParkingTests 0/4/0,
SkyCaptainAircraftMovementTests 0/5/0, SkyCaptainHudTests 0/2/0,
TurretSkyCaptainDamageTests 0/4/0, HoverQuartileLatchTests 0/16/0,
ConftPlayerCaptureTests 0/12/0, PrecinctAssaultParityTests 0/3/0,
LevelSceneRasterGoldenTests 0/49/0, SplitScreenViewTests 0/20/0,
PrecinctAssaultMatchEndTests 0/2/0, SoloResultsRoundTests 0/4/0, MenuFlowTests 0/76/0;
combined re-run after the mutation restores: 0/190/0. All `SkyCaptain*` classes
together: 0/110/0.

## Status (2026-12-21, base 470ad4388dfb1b0bcfe145d874d9809ee21c8a4f, task/1224-pins2b)

Case (a): stale fixture, not a production defect. `EnemyWeaponRayMuzzleTests.CaptainType12_UsesMuzzleVerdictForTargetMessage`
failed at `EnemyWeaponRayMuzzleTests.cs:232` (`Assert.Single(samples)` empty) because the fixture
predates the live fire-owner facing: todo 312 made entity +0x44 the third body-basis row
(`LevelSceneSkyCaptain.cs:1106`, gInitHoverEnemy.c:267 `gBuildBasisFromAxis`, rebuilt each tick at
800324E0.c:382) and the round-0 descriptor rewrite (`RewriteBodyGateFlags`, gInitStrategicDrone.c:141-147,
`|6`) arms the angle gate of func_8005F6E8 (8005F6E8.c:302-320, dot at :303). Probing the old
arrangement showed the slot acquiring the player and calling func_8005F6E8 7-15 times per 100 frames,
but every fire refused at the gate: the old park (walker due +Z at body.Z+0x2000) sat outside the live
front cone - the spawn heading on this seed is -X/+Z (gInitHoverEnemy.c:262-267) and, inside the
8192-unit turn-away radius (800324E0.c:325-329, F10A=512), the steering spine (800324E0.c:300-356)
even converged pointing away - so the aim classified side/back and flags `|6` refused it. 312/315/316
match the C; nothing in the production path was wrong.

Fix (test-only, `tests/FutureCop.Assets.Tests/EnemyWeaponRayMuzzleTests.cs`,
`CaptainType12_UsesMuzzleVerdictForTargetMessage`): re-derived placement found by searching the real
retail map/setup - walker parked along the spawn heading at (526336, 14500, 538720), beyond the CONFT
plateau cliff whose +Z face sits at z=532480 (face spans y 5024..~13400, plateau top 13056), body
pinned at (538624, 12000, 529504) 2976 units in front of that face, walker held at its park point on
every frame (unheld it falls to the plateau top and leaves the cone). The live basis row points down
the front cone at the walker from the first frame; the model-vertex muzzle (func_80017668) swings with
the live basis and the model animation, so the first fire's muzzle ray clears the face to the target's
+0x5C (Result 0) while the body-start ray is blocked by the face, and the second fire's muzzle ray is
blocked with no extra TargetMessage. Every assertion is unchanged (no weakening, no deleted
`Assert.Single`); the other two tests of the class are untouched.

No digest moved: the change is test-fixture-only, no production file touched;
`LevelSceneRasterGoldenTests` and `SplitScreenViewTests` pass unmodified.

Filtered runs on the delivery code (exit 0, Failed/Passed/Skipped): EnemyWeaponRayMuzzleTests 0/3/0
(four consecutive runs, deterministic); PrecinctAssaultRoundProgressionTests +
SkyCaptainProjectileTests + BeamSweepEffectTests + LevelSceneRasterGoldenTests + SplitScreenViewTests
combined 0/87/0.

Mutation witness (rebuild `--no-incremental`, unpiped filter run): walkerX 526336 -> 558944 (park
moved out of the live front cone) turns the class red - Failed 1 / Passed 2 / Skipped 0, rc 1,
`Assert.Single() Failure: The collection was empty` at EnemyWeaponRayMuzzleTests.cs:244 (the angle
gate refuses the out-of-cone walker, no muzzle ray observed). Restored byte-identically, sha256
`bbffb9817b7777988f3e12d416881a704fa1d8d3a98cd9bcf7f4afdbf3bbbca2` before == after, rebuilt green
0/3/0 rc 0.

## Open (unchanged by task/1224-pins2b)

The `## Open` items above (screen-state routing; lead-owned full retail Assets/Gpu suites and Kai's
playtest) still remain; this task touched no production code and closed no board item.
(Superseded by the task/1225-312 Status block below, which rewrote `## Open`.)

## Status (2026-12-21, base 66313b18f12501835207e6d3e6cbfebdc4ce93ff, task/1225-312)

Asm census of the retail screen-state word: **settled negative, docs-only** (one commit on
`task/1225-312`; no production or test file touched - src/ and tests/ stay byte-identical;
the confirm path stays as ported).

- **Target word.** `gScreenState` = `D_8009FA00` = 0x8009FA00 (C externs; confirmed in
  `config/us/matching_units.json`). In `asm/us/main.s` it is addressed both symbolically
  (`%hi/%lo(D_8009FA00)`) and gp-relative as `0x7EC($gp)`: `$gp` = 0x8009F214, installed
  once in `entrypoint` @ 0x8009659C-0x800965A0 and never changed. Cross-validation:
  `D_8009FA70` = `0x85C($gp)` appears in both addressing forms in different functions.
  Faithfulness check: all 146,927 instruction words commented in main.s match the retail
  `SLUS_007.39` disc image byte-for-byte (little-endian normalized), and the jump table
  bytes below were read directly from the disc.
- **Census: 11 writers, stored values {1, 2, 4, 5, 6, 10, 11, 13, 14} - no writer of 9.**

  | main.s line | vaddr | writer (C counterpart) | stored value |
  |---|---|---|---|
  | 25293 | 0x80024E5C | func_80024E3C (gStartModuleByName, gStartModuleByName.c:55) | 1 |
  | 25584 | 0x80025254 | func_80024EC8 (gLoadQueuedAssets "Cctr" case, gLoadQueuedAssets.c:175-186) | 2 if node+0x1C==0, else 4 |
  | 26286 | 0x80025C08 | func_80025B7C (gFinishScreenModule reset arm, gFinishScreenModule.c:102) | 10 |
  | 26814 | 0x8002636C | func_800260B8 (gDrawOptionsSubPanel, gDrawOptionsSubPanel.c:228) | 5 |
  | 27703 | 0x80026F98 | func_80026F68 (gTickPlayerTransitionFade, gTickPlayerTransitionFade.c:43) | 6 |
  | 27824 | 0x80027140 | func_8002703C (gStepGameplayFrameTime, gStepGameplayFrameTime.c:102) | 5 |
  | 28737 | 0x80027E44 | func_80027D9C (gAdvanceGameplayScreenCountdown, .c:88-90) | 13 if session+0x5C==1, else 11 |
  | 29281 | 0x800285E0 | func_80028164 (gDrawPlayerResultsScreen, .c:194/:198) - the results-panel confirm | 5 or 14 (0xE) |
  | 94217 | 0x80060C00 | func_80060A0C (gApplyPlayerCheatCode, .c:120) | 11 (0xB) |
  | 121515 | 0x80078D74 | func_80078C88 (gStartNextAttractDemo, .c:92) | 5 |
  | 127787 | 0x8007E5B4 | func_8007E3EC (gFinalizeMissionLoadout, .c:90) | 5 |

- **No indirect/pointer stores.** Every store writes an immediate (each value traced
  through all branch predecessors including delay slots; no jump table targets any store
  instruction). No address materialization of 0x8009FA00 exists anywhere in main.s: no
  `lui`+`addiu/ori` with the symbol or with raw constants, no `addiu reg,$gp,0x7EC`, no
  `.word` pointer in data; the session block is heap-allocated (`gInitRuntime` @
  0x80076EDC-0x80076EF4, `func_8001E240(0xF4,3)`), so no pointer store can alias the
  word. The C writer set (grep `gScreenState =`) matches the asm 1:1 - same 11 writers,
  same values, none writes 9.
- **Verdict: settled negative.** The shipped main executable never writes screen state 9;
  the results-panel confirm (func_80028164) writes 5 or 14. Per the task brief the
  confirm path stays as ported; no state-9 writer was invented.
- **Corollary recorded while tracing (not acted on).** The retail finish-module jump
  table `jtbl_80010DDC` @ 0x80010DDC (10 entries, bytes verified against the disc) wires
  the `unk40`/`unk44` compare arm @ 0x80025C68-0x80025C90 to current states **11 and 12**
  (table indices 6/7); current state **9** (index 4) targets 0x80025C94, i.e.
  `session->unk10 = 4`. Full retail table (current `D_8009FA00` -> `unk10` written):
  5->3, 6->2, 7->0 (after the state-10 wait loop when `D_8009FA70`==0), 8/9/10/13->4,
  11/12->0 if +0x40==+0x44 else 1, 14->2, out-of-range->4. This contradicts the C
  reconstruction `gFinishScreenModule.c` (its label table claims 5,6->2; 7->3; 8->reset
  arm; 9->compare; other->4) and therefore the "finish state 9" premise cited by
  `MenuFlow.FinishResults` (MenuFlow.cs:1047-1054) - both func_80025B7C and func_80028164
  are marked `nonmatching` in main.s, so the asm+disc bytes are ground truth here. Which
  current state the retail results panel runs under, and whether the compare arm is
  reachable from the results confirm, is **not** settled by this census (the frame loop
  func_80028618 draws the results screen and runs the countdown func_80027D9C, which
  writes 13/11; `gRunScreenModule` func_800287F4 then calls the finish module with
  whatever state is current) - flagged in `## Open` for the lead; no production change
  made (docs-only outcome class).
- **Line pins re-verified at this base (none drifted):** `gFinishScreenModule.c:115-121`
  (C `state_9` compare arm - accurate as a C citation; see the corollary for the retail
  wiring), `gGameMain.c:274-278` (round-10 override; the todo's "274-276" cites the
  condition, the `unk10 = 0` assignment is :277) and `:280-298` (pending-state copy +
  switch), `gDrawPlayerResultsScreen.c:111-117` (comparison flag + 1P increment), asm
  func_80028164 @ 0x800281A8-0x800281C0 (loads +0x40/+0x44, xors - verified).
- **Filtered runs (unpiped, `-m:1`, retail env, on the delivery tree):** 
  `SoloResultsRoundTests` 0 failed / 4 passed / 0 skipped, rc 0; 
  `PrecinctAssaultMatchEndTests` 0/2/0, rc 0; `TvMenuFocusTests` (Gpu project) 0/6/0,
  rc 0. No mutation witness (no code change); no digest moved.
- **Scope caveat:** the census covers the main executable (asm/us/main.s = SLUS_007.39
  text, 0x80010000-0x8009F800). Mission/front-end overlay code inside the .MIS archives
  was not disassembled (unverified) - a state-9 writer there cannot be excluded by this
  census.
