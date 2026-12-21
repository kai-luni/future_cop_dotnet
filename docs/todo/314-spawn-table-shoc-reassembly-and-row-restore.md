## Problem

Two live loader-stream bugs corrupt the port's `D_800A7040` spawn-table bank and drop streamed
`Cact` payloads when reading retail `.MIS` archives:

1. `EnemySpawnTable.ScanBankRecords` scans raw archive bytes for `tACT` chunks without reassembling
   `SHOC`/`SHDR`/`SDAT`/`FILL` packets and never restores `activeRow` when a `Csfx` resource ends.
   That splices 20-byte `SHOC`/`SDAT` packet headers into boundary-straddling spawn records
   (producing 28 false `+0x52 & 0x400` cone-flagged kind-`0x5C` records across the 14 gameplay
   missions) and bleeds standalone `Cact` `tACT` records into row `1` instead of row `0`
   (overwriting row-1 action-`0x11` columns `0x64`/`0x69` with `0x59`/`0x5A`/`0x5B` records).
2. `MisFile.ReassembleStreamedPayload` validates `length < 12 || length > data.Length - packet`
   before checking `tag == fillTag`, rejecting 2 shipped `Cact` streams where `FILL` sits 4 or 8
   bytes before a `0x6000` read-block boundary.

Split out from the ground-marker cone contact-damage branch (`e02c542`
investigation, re-verified at base `408f4a3`). Fixing these bugs is a prerequisite for the
action-`0x11` / kind-`0x57` beam-sweep follow-up (**todo 315**, owned by the weapon-pass worker), which
is blocked while leaked `Cact` records mask row-1 columns `0x64` and `0x69`.

## Evidence

Re-verified at port base `408f4a35b098e9dec046a80763ac8a29359723c0` (`408f4a3`) and C evidence
checkout `future-cop-lapd-ps1` at `76bbd148d7ffcbe195079bd9cd1d5aed738f094f` over all 15 shipped
retail `.MIS` archives under `build/disc/files/{CW,PA}/*.MIS` (`28` `Csfx` streams, `6,016` `Cact`
streams).

- **Port — raw byte scan and missing `Csfx` row restore:**
  - `src/FutureCop.Game/EnemySpawnTable.cs:72-93` (`ScanBankRecords`): walks raw archive bytes in
    4-byte steps for `'TCAt'` (`0x74414354`), slices `mission.Slice(p + 8, length - 8)` directly
    without `SHOC`/`SDAT` reassembly (`:81`), updates `activeRow = (int)Word(data, 0x14)` on
    type `0x56` (`:83-87`), and never resets `activeRow` when a `Csfx` block ends.
  - Runtime callers fed by `EnemySpawnTable.ScanBankRecords` / `ScanBank` / `Resolve`:
    `src/FutureCop.Game/SpawnTableFactory.cs:134-140` (`FromMission`),
    `src/FutureCop.View/LevelSceneEnemyVisuals.cs:169-179` (`ResolveEffectRecord`),
    `src/FutureCop.View/LevelWeapons.cs:313`,
    `src/FutureCop.View/LevelEnemyFire.cs:150`, and
    `src/FutureCop.View/LevelScene.cs:3279`.
  - Existing reference in the port: `src/FutureCop.Game/MapObjectRegistry.cs:1614-1643`
    (`ParseCsfxChunks`) already saves and restores `SpawnTableRow` (`:1616,:1641`) and
    `LoadFromMission` (`:1651-1716`) reassembles multi-packet `Csfx` streams (`:1685-1695`), while
    `EnemySpawnTable` still performs the raw byte scan.
- **Port — `MisFile.ReassembleStreamedPayload` `FILL` gate:**
  - `src/FutureCop.Assets/MisFile.cs:112-144`: the loop guard requires `packet + 20 <= data.Length`
    (`:124`), reads `length` at `:127`, and returns `null` at `:128`
    (`if (length < 12 || length > data.Length - packet) return null;`) **before** checking
    `if (tag == fillTag)` at `:129`.
  - The private copy `SoundBank.ReassembleStreamedPayload`
    (`src/FutureCop.Audio/SoundBank.cs:241-271`) has the same `length < 12 || length > data.Length
    - packet` check at `:255` before `if (tag == FillTag)` at `:256`.
- **Retail C — `SHOC`/`FILL` reassembly, `Csfx` row restore, and `Cact` dispatch:**
  - `src/game/memory-resources/gParseStreamedModuleChunks.c:88-197` (`func_8002902C`): switches on
    chunk `tag` directly (`:94-104`). `SHOC` (`0x53484F43`) handles `SHDR` (`:106-107`) and copies
    `SDAT` payload bytes into the reassembled buffer (`:108-124`); `FILL` (`0x46494C4C`) jumps to
    `fill:` (`:188-190`) and sets `file->pos = state->limit` (`0x6000` read block boundary) without
    validating `size`.
  - `src/game/memory-resources/gLoadQueuedAssets.c:191-193,223-225` (`func_80024EC8`): dispatches
    completed `Cact` (`0x43616374`) assets to `gLoadActorChunk` and `Csfx` (`0x43736678`) assets to
    `gLoadCsfxResource`.
  - `src/game/boot-frontend/gInitMissionSpawnState.c:60`: initializes `gSpawnTableRow` (`D_8009F310`)
    to `0`.
  - `src/game/memory-resources/gLoadCsfxResource.c:38-42` (`func_8003C110`) ->
    `src/game/memory-resources/gParseCsfxChunks.c:44-117` (`func_8003BFD0`): saves
    `old = gSpawnTableRow` at `:60`, resets `gSpawnTableRow = 0` at `:62`, updates `gSpawnTableRow =
    ptr[5]` on type `0x56` at `:79`, and restores `gSpawnTableRow = old` at `:115`.
  - `src/game/memory-resources/gLoadActorChunk.c:88-167` (`func_8004D6D4`): dispatches standalone
    `Cact` `tACT` definitions `0x57..0x5E` (`:121-144`) while `gSpawnTableRow == 0`, so standalone
    `Cact` spawn records install into row `0` rather than inheriting row `1` from `Csfx #2`.
  - `src/game/gameplay-ai/gInstallSpawnRecord.c:55-69` (`func_8003C404`) installs `0x57..0x5A`,
    `0x5C..0x5E` into `gSpawnRecordMap[gSpawnTableRow][arg0->unk14]` (`D_800A7040`) behind the
    `gQueueDeferredGroundSpawn.c:80-83` (`func_8003C2A4`) occupancy gate (an existing `+0x32 & 1`
    entry is not replaced by a later `+0x32 & 1` entry). Type `0x5B` instead calls
    `gSetSlotSpawnDescriptor` (`gParseCsfxChunks.c:93-95`, `gLoadActorDef5B.c:39-44`), writing
    `D_800A0C70` rather than `D_800A7040`.
- **Disc data (measured across all 15 shipped `.MIS` archives under `build/disc/files`):**
  - Packet-boundary corruption (`SHOC` missing): raw scanning finds `590` kind-`0x5C` records with
    `28` false `+0x52 & 0x400` hits across the 14 gameplay archives (`6` surviving
    last-record-wins; e.g. `PA/CONFT.MIS`, 5,013,504 bytes: raw `0x66fc8..0x67024` col `0x6B`
    straddles `0x67000` and raw `0x67fe4..0x68040` col `0x43` straddles `0x68000` across 20-byte
    `SHOC`/`SDAT` headers). Reassembling all `28` `Csfx` and `6,016` `Cact` streams yields `604`
    kind-`0x5C` records (`283` row 0, `321` row 1) with `0` `+0x52 & 0x400` hits.
  - Row-1 bleed (`Csfx` row restore missing): in `PA/CONFT.MIS` raw scan emits `165` row-0 / `173`
    row-1 records vs `227` row-0 / `112` row-1 reassembled. Across all 15 archives, raw scan gives
    `175` installed row-1 kind-`0x58` records vs `168` reassembled, and `473` installed kind-`0x5A`
    vs `449` installed (`421` row 0, `28` row 1). In 12 of the 14 gameplay archives — including all
    5 PA missions (`PA/CONFT.MIS` 5,013,504 bytes, `PA/HK.MIS` 5,406,720 bytes, `PA/JOKE.MIS`
    5,136,384 bytes, `PA/OVMP.MIS` 5,160,960 bytes, `PA/SLIM.MIS` 5,210,112 bytes) — leaked `Cact`
    records overwrite row-1 action-`0x11` attachment columns `0x64` (`0x57` -> `0x59`/`0x5B`, e.g.
    `PA/CONFT.MIS@0x18b924`) and/or `0x69` (`0x57` -> `0x5A`/`0x59`, e.g. `PA/CONFT.MIS@0x17f62c`).
    Under retail loading, **all 14** gameplay missions (`CW/LAX1`, `CW/LAX2`, `CW/M1A1`, `CW/M2C`,
    `CW/M3A`, `CW/M3B`, `CW/M4A1`, `CW/OV`, `CW/UN`, and all 5 `PA/*`; `CW/FE.MIS` has 0 spawn
    records) install **kind `0x57`** (`KindEmitter`) at both row-1 `0x64` and row-1 `0x69`, waking
    `gHandleBeamSweepEffect` (`src/game/gameplay-ai/gHandleBeamSweepEffect.c:99,105`) for todo 315.
  - `MisFile.cs:128` `FILL` drops (`2 / 6,016` `Cact` streams):
    - `build/disc/files/CW/M2C.MIS` (5,627,904 bytes), `Cact` `SHDR` at `0x1d9fc0` (payload size
      120): `FILL` sits at `0x1d9ffc`, 4 bytes before `0x1da000`, so `packet + 4` reads the next
      block's `'SHOC'` tag (`0x53484F43` = `1,397,247,811`) and trips `length > data.Length -
      packet` at `MisFile.cs:128`.
    - `build/disc/files/CW/M3A.MIS` (5,210,112 bytes), `Cact` `SHDR` at `0x1affbc` (payload size
      80): `FILL` sits at `0x1afff8`, 8 bytes before `0x1b0000`, so `length == 8` trips
      `length < 12` at `MisFile.cs:128`.
- **Existing tests encoding the buggy behaviour (expected to change when fixed):**
  - `tests/FutureCop.Assets.Tests/CellEventConsumptionTests.cs:303-333`
    (`NoShippedAttachmentColumnSpawnsTheEmitterKind`): asserts across the 5 PA missions that no
    action-`0x11` `SecondaryColumn` (`0x64`/`0x69`) resolves to `KindEmitter` (`0x57`) (`:318`),
    and asserts `PA/CONFT.MIS` row-1 `0x64` yields `[0x57, 0x59]` (`:331`) with installed kind
    `0x59` (`:332`). Under retail loading, both `0x64` and `0x69` install as `0x57`.
  - `tests/FutureCop.Assets.Tests/CellEventConsumptionTests.cs:284-292`
    (`CellEventStoreIgnoresNonDomeMeshRecords`): asserts `Assert.Equal(0x59, factory.GetCell(1,
    0x64)!.Type)` at `:287`; with `Csfx` row restore fixed, row-1 `0x64` is `0x57` (still
    non-`0x5C`, so `SetCellEventValue` still returns `false`).
  - `tests/FutureCop.Assets.Tests/GroundMarkerConeCensusTests.cs:16-57`
    (`ShippedPlayerBeamImpactCandidatesIncludeFlaggedConeColumns`) and `:60-95`
    (`ShippedFractureAndRowOneRibbonRecordFieldsAreMeasured`): call
    `EnemySpawnTable.ScanBankRecords` and assert the buggy raw-scan counts `(590, 28, 6, 28)` + 3
    false flagged candidates (`:55-56`), `473` installed fractures + raw `+0x34` histogram
    (`:88-91`), and `175` row-1 kind-`0x58` pairs (`:92-94`). Once fixed, `EnemySpawnTable` matches
    the retail reassembled counts already pinned in
    `ReassembledRetailStreamsHaveZeroConeFlaggedRecordsAndExactCensusCounts` (`:98-302`).
  - `tests/FutureCop.Assets.Tests/EnemyBoltAndMuzzleTests.cs:185-199`
    (`SpawnTableRow0ColumnDcResolvesToTheDomeEffectRecord`): asserts
    `EnemySpawnTable.Resolve(bytes, 1, 0xDC)!.Kind == 0x5B` at `:197-198`, which came from a `Cact`
    kind-`0x5B` record leaking into row `1`; under retail loading row `1` has no `0xDC` record (and
    kind `0x5B` targets `D_800A0C70`, not `D_800A7040`, so row-0 `0xDC` remains kind `0x5C`).

## Task

1. Fix `MisFile.ReassembleStreamedPayload` (`src/FutureCop.Assets/MisFile.cs:112-144`) to check
   `tag == fillTag` (guarding only `packet + 4 <= data.Length`) before reading and validating
   `length` / `packet + 20 <= data.Length` for `SHOC`/`SDAT`, matching
   `gParseStreamedModuleChunks.c:94-104,188-190`. Align `SoundBank.ReassembleStreamedPayload`
   (`src/FutureCop.Audio/SoundBank.cs:241-271`) with the same `FILL`-first ordering or share the
   helper.
2. Fix `EnemySpawnTable.ScanBankRecords` (`src/FutureCop.Game/EnemySpawnTable.cs:72-93`) to walk
   reassembled `Csfx` and `Cact` `SHOC`/`SHDR`/`SDAT` streams in archive order, saving and
   restoring `activeRow` around each `Csfx` stream per `gParseCsfxChunks.c:60,62,79,115` and
   routing standalone `Cact` `tACT` `0x57..0x5E` records into row `0` (while ensuring kind-`0x5B`
   slot descriptors do not overwrite `D_800A7040` spawn-table entries such as row-0 `0xDC`).
3. Update the tests that currently assert the raw-scan / row-bleed artefacts
   (`CellEventConsumptionTests.cs:284-292,303-333`, `GroundMarkerConeCensusTests.cs:16-57,60-95`,
   `EnemyBoltAndMuzzleTests.cs:185-199`) to assert retail reassembled behaviour, and keep the
   shared `MisFile.ReassembleStreamedPayload` / `EnemySpawnTable` path reusable for downstream
   consumers — specifically the action-`0x11` / kind-`0x57` beam-sweep follow-up (**todo 315**,
   owned by the weapon-pass worker).
4. Out of scope here: porting `gHandleBeamSweepEffect` / `gSweepBeamSegments` (todo 315) and the
   unreachable `0x400` ground-marker cone branch.

## Acceptance

- `MisFile.ReassembleStreamedPayload` reassembles all `28` `Csfx` and all `6,016` `Cact` streams
  across the 15 shipped `.MIS` archives with zero nulls, including `CW/M2C.MIS@0x1d9fc0` (`FILL`
  at `0x1d9ffc`, 4 bytes before `0x1da000`) and `CW/M3A.MIS@0x1affbc` (`FILL` at `0x1afff8`, 8
  bytes before `0x1b0000`).
- `EnemySpawnTable.ScanBankRecords` and `SpawnTableFactory.FromMission` produce the retail
  reassembled banks across all 15 shipped `.MIS` archives: `604` kind-`0x5C` records (`283` row 0,
  `321` row 1) with `0` `+0x52 & 0x400` hits, `168` installed row-1 kind-`0x58` records, and row-1
  columns `0x64` and `0x69` installed as kind `0x57` (`KindEmitter`) across all 14 gameplay
  missions (unblocking todo 315).
- Production-path regressions pin both fixes with mutation proofs (restoring the pre-fix `FILL`
  length gate fails on `CW/M2C.MIS@0x1d9fc0` and `CW/M3A.MIS@0x1affbc`; dropping `SHOC` reassembly
  or `Csfx` row restore fails on row-1 `0x64`/`0x69` and the boundary-straddling records; restored
  byte-identically and rebuilt `--no-incremental` green).
- Full Retail `FutureCop.Assets.Tests` suite (`FC_REQUIRE_RETAIL=1`) and asset-free CI both pass
  with 0 failures.

## Open

- Lead/package integration must run the full Retail suite on the exact combined delivery SHA and
  verify asset-free CI; this worker was explicitly restricted to filtered runs. Board closure and
  independent review remain separate. Todo 315 has since landed separately (merge `3dad756`).
- The 507 retail audio headers scanned contain no `FILL` within eight bytes of a read-block boundary;
  shared-helper boundary regressions prove the common gate, but no direct `SoundBank` boundary case
  can be witnessed from these retail sound streams without manufacturing input state.

## Status (2026-12-21, base 08901699d26d921e6b7a754535eb52aca56e602c, task/1224-314)

- The mission and audio loaders now share the `FILL`-first reassembler, retaining the audio loader's
  28-byte header and final-packet padding rules (`gParseStreamedModuleChunks.c:94-124,188-190`).
  The bank scan consumes reassembled streams in archive order, selects Cact by section ID and tag
  (`gLoadActorChunk.c:102-105`, `gFindSectionPayload.c:46-60`), scopes the Csfx row
  (`gParseCsfxChunks.c:60-62,79,115`), excludes slot descriptors (`gParseCsfxChunks.c:93-95`,
  `gLoadActorDef5B.c:39-44`), and resolves with the occupancy gate
  (`gQueueDeferredGroundSpawn.c:68,80-83`).
- Across 15 archives the independent stream comparison verifies all 28 Csfx and 6,016 Cact streams;
  the production scan gives 604 raw kind-0x5C records and zero `+0x52 & 0x400` hits. The flag and
  candidate negatives formerly attributed to raw packet headers are therefore settled for the shipped
  census. Row-1 0x64 and 0x69 are kind 0x57 in all 14 armed missions, and 168 installed row-1
  0x58 records remain. Census assertions now use installed factory records where appropriate.
- Numeric census pins changed: `(590,28,6,28)` -> `(604,0,0,28)`; installed fractures 473 -> 449;
  ribbon row-1/raw/multi 2329/183/152 -> 1566/168/140; installed ribbon histogram
  `(0,0,93),(5,0,14),(123,0,14),(125,0,14),(133,0,14),(135,0,14),(201,0,10),(236,0,1),(255,0,1)`
  -> `(0,0,84),(5,0,14),(123,0,14),(125,0,14),(133,0,14),(135,0,14),(201,0,14)`;
  old waking entries M1A1/M3B/M4A1/UN:6B plus UN:E8 -> 6B in all 14 armed missions. These changes
  reflect reassembled packets, restored rows, slot routing and the actual occupancy gate, not new
  fixture goldens. No raster digest moved: all 49 `LevelSceneRasterGoldenTests` passed unchanged.
- Retail filters, `Failed/Passed/Skipped`, rc: CellEvent 0/9/0, GroundMarker 0/10/0,
  EnemyBoltAndMuzzle 0/8/0, BeamRibbonTracer 0/13/0, LevelSceneRasterGolden 0/49/0,
  DeferredSpawnStreaming 0/8/0, RetailSound 0/5/0, SoundBankRouting 0/2/0 (each rc 0).
  Forced non-incremental build rc 0 (26 warnings, 0 errors); baseline six-class filter was
  0/91/0, rc 0.
- Forced-build mutations: old FILL gate 2/0/0, raw packet slicing 1/0/0, row leak 1/0/0,
  and inclusion of kind 0x5B 1/0/0 (each rc 1); restored regression filter 0/6/0, rc 0.
  SHA-256 before/after: `MisFile.cs` both
  `dc0db93d4f82128bce1defb99935e8eb3aa11f78f94fde5e5a51ab945c43c9cf`;
  `EnemySpawnTable.cs` both `d88b654597b873e950636080f79ff4cd82adaafcd49e8c4ca3f97a11bb9dd7fe`.

## Status (2026-12-21, base 7224576e72c1a23dc2bf7b701ab895cf41695333, task/1224-pins1)

- Re-derived the 11 stale pins this reassembly moved (10 listed by the package plus
  `OwnerCueSplitPanTests.PlayerOneSpawnCreationCuePansHardLeftOfTheSplitMix`). Every old pin described
  raw-scan artefacts: records the raw byte scan had bled from standalone `Cact` streams into row 1.
  Under retail loading those records install at row 0 (`gLoadActorChunk.c:121-144` dispatches
  standalone `Cact` while `gSpawnTableRow == 0`, after `gParseCsfxChunks.c:60-62,115` save/reset/
  restore), and kind-`0x5B` slot descriptors route to the slot table (`gParseCsfxChunks.c:93-95`).
  No production defect was found; no production file changed. Old -> new pins:
  - `PlayerFireCreationSoundTests.AttachedPartEffectPlaysItsChainNonPositionallyForTheNearPlayer`:
    CONFT bank-1 `0x64` head `(0x59, 0x68, 0x10)` -> `(0x57, 0x65, 0)`; child `0x68` sound `0x10` ->
    child `0x65` (kind `0x5C`) sound `0x19`; chain plays 2x `0x10` -> 1x `0x19` (the head's soundId11
    is 0, `gSpawnObjectFromTable.c:424`). Weapon `0x12` action `0x11` still spawns column `0x64` at
    bank 1 (`gAttachPartEffect.c:246-249`, row from `gGetEntitySpawnBank` = 1 for kind `0x12`).
  - `PlayerFireCreationSoundTests.DeferredShotSecondaryIsStreamedAtTheShotAndPlaysItsChildSound`
    (renamed `...OverASilentChildChain`): child `0x6F` sound `0x26` -> `0` (kind `0x5D`, child `0x70`
    sound `0`); the `0x26` record is the row-0 standalone-`Cact` one. The deferral gate
    (cell flags & 5 == 4) and the stream-at-the-shot spawn are unchanged; no creation cue plays.
  - `OwnerCueSplitPanTests.PlayerOneSpawnCreationCuePansHardLeftOfTheSplitMix`: same `0x64` chain
    re-derivation; 2 cues `0x10` -> 1 cue `0x19`, still panned hard left (owner `D_8009FA58[0]`,
    +0xC1 == 0). The neighbouring second-player-nearer test now checks `0x19` (was vacuously `0x10`).
  - `PlayerLockAndWeaponActionTests` (both action-`0x11` theories): attachment kind `0x59` -> `0x57`
    at column `0x64`, lifetime `0x96` unchanged.
  - `ResupplyPadInvulnerabilityTests.PayoutRequestsThePlayerBankCellAtTheCompanionsInstance`: cell
    chain 2 objects -> 3 (`0xC8` kind `0x58` -> `0xC9` kind `0x5C` -> `0xCA` kind `0x5C`); row-1 `0xC8`
    is kind `0x58` in all 14 gameplay missions (the old comment's kind-`0x5B` missions were raw-scan
    slot descriptors).
  - `PeriodicParticleEmitterTests.ShippedFlags1A0x100EmitterRecordIsTheM4A1Column61AndNoWeaponHalfNamesIt`:
    flagged record `M4A1.MIS bank 1 column 0x61` -> `bank 0 column 0x61`.
  - `PeriodicParticleEmitterTests.ShippedM4A1Column61RecordDrawsItsNodesAtTheOwnerBlockThroughTheFramePath`
    and `OwnedSpawnWithoutAnOwnerBlockCullsOnTheOwnerPosition`: record scan and spawn moved bank 1 ->
    bank 0 (bank 0 holds a second column-`0x61` record, so the scan selects the flags1A-`0x100` one);
    all numeric pins unchanged (80 nodes, tiles `(171, 134, 0x1C92)`, far cull empty).
  - `PeriodicParticleEmitterTests.ShippedCwPaWeaponHalvesNameTheKind5EColumnsOfTheirOwnMission`:
    row-1 kind-`0x5E` columns 95 -> 84 (6 per gameplay mission x 14; the standalone-`Cact` `0x5E`
    records moved to row 0). All other census pins unchanged (420 halves, 28 action-`0x0E`,
    0 secondary seams, 84 impact seams, 224 fired-shot halves, 0 fired seams).
  - `PeriodicParticleEmitterTests.EveryShippedKind5ERecordSpawnsStepsAndRetiresThroughTheFactory`:
    `(cells, shadowed)` `(430, 1)` -> `(417, 14)` (bank-0 column `0x41` in twelve missions plus M4A1
    bank-0 `0x45`/`0x61`, later install wins per `gInstallSpawnRecord.c:55-69` behind the
    `gQueueDeferredGroundSpawn.c:80-83` occupancy gate); doubled-period cells 90 -> 89;
    records 431 and missions 14 unchanged.
- Filtered Retail runs (`FC_REQUIRE_RETAIL=1`), Failed/Passed/Skipped, rc 0: the five repaired classes
  0/108/0 (PlayerFireCreationSound 3, PeriodicParticleEmitter 71, ResupplyPadInvulnerability 8,
  PlayerLockAndWeaponAction 14, OwnerCueSplitPan 6 + WeaponOwnerCueSplitPan 6); collateral classes
  0/62/0 (CellEventConsumption 9, GroundMarkerConeCensus 10, EnemyBoltAndMuzzle 8, BeamRibbonTracer 13,
  DeferredSpawnStreaming 8, RetailSound 5+1, SoundBankRouting 2, BeamSweepEffect 6). Combined filter
  0/170/0, rc 0. Forced non-incremental build rc 0 (0 errors).
- Mutation witness: reverted the re-pinned `M4A1.MIS bank 0 column 0x61` expectation to the old
  bank-1 string; `ShippedFlags1A0x100EmitterRecordIsTheM4A1Column61AndNoWeaponHalfNamesIt` went red
  (Failed 1 / Passed 0 / Skipped 0, rc 1, expected `bank 1` vs actual `bank 0`); restored
  byte-identically and the five-class filter returned 0/108/0, rc 0. SHA-256 of
  `PeriodicParticleEmitterTests.cs` before/after:
  `853e20a216520e52bce750616b5a818080b5eadcfaab74ee4bc71b58667b13ee` (identical).
- No raster or frame digest moved; no golden was re-recorded.
