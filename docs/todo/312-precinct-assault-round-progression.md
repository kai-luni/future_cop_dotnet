## Problem

The port has no Precinct Assault round progression. At base `4a190bb1` it seeds
the session round word `GameSession[19]` (`D_8009FA94 + 0x4C`) at 0 and never
advances it (`LevelScene.cs:967` seeds only `GameSession[3] = 1`), fixes the
Captain strategy level at 4 (`LevelSceneSkyCaptain.cs:59`,
`Economy = new() { S4C = 4 }`), and selects the first type-0x25 Cact record
(`LevelSceneSkyCaptain.cs:292-294`) instead of the record the load walk built
for the current round. Retail 1P Precinct Assault advances the round word after
every finished match and loads the next round, so the Captain ladder record and
the round-dependent scaling follow the round word. Todo 274 settled at this
base that retail round progression exists and is reachable in the shipped PA
path (evidence below); this todo owns the port gap. The HK kill-and-rearm frame
path stays with todos 274/309.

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
  decompressed (unverified). Therefore at every 1P PA results screen
  `+0x40` (0) != `+0x44` (1): the round word increments after each finished match
  and the next round loads with the word incremented.
- **Round-dependent Captain behavior (what the port misses).** The ladder bands on
  `GameSession[19]` (script-1 hex verified): CONFT/HK/OVMP/SLIM `< 3`, `3..5`,
  `6..8`, `> 8`; JOKE `< 9`, `== 9` - 18 records, exactly one per round 0..9 per
  map (todo 274 census). `gInitStrategicDrone.c:134-139` clamps the word to 0..9;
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
  lines and the disc gate-word evidence above; todo 274's round-2 record already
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
   census tests. Recheck HK when its spawn blocker (todo 309) is addressed.

## Acceptance

- A production-path test drives two consecutive 1P PA rounds on one map and
  asserts the round word, the selected ladder record (per the band table above)
  and the round-scaled Captain words match the cited C lines; mutating the
  increment or the selection turns it red.
- The round-10 exit leaves the round loop without loading an eleventh round.
- `SkyCaptainSpawnCensusTests` and `SkyCaptainRearmSceneTests` stay green on the
  filtered runs; the full retail Assets/Gpu suites and any device playtest remain
  lead-owned checks.
