Status: OPEN — delivered in package 1224 (pkg/1224; task/1224-315b); the Open items below stay open.

## Problem

The kind-0x57 action-0x11 beam-sweep effect — the `gHandleBeamSweepEffect` handler (installed as
`D_8005CA04`), the `gSweepBeamSegments` segment sweep and the `gSpawnBeamContactImpact`
contact-impact arm it spawns — is unported in the .NET port, and the shipped disc data reaches it:
once the mission spawn streams are correctly reassembled, every armed mission installs the
kind-0x57 emitter on the action-0x11 attachment columns, so the C gate
`obj->unk20->type == 0x57` passes on the shipped loadout. **BLOCKED on the spawn-table SHOC reassembly**: the port's spawn-table scanner
must first reassemble the SHOC-streamed Csfx/Cact records and restore `D_8009F310` after each Csfx
walk, because every existing census of these columns rests on the buggy raw scan.

## Evidence

- Port: `grep -rn "BeamSweep\|SweepBeam\|BeamContactImpact\|8005CA04" src/` returns nothing — no
  port of the handler, the sweep or the contact impact. What happens instead: the action-0x11
  dispatch at `src/FutureCop.View/LevelWeapons.cs:490-494` calls `AttachPartEffect`
  (`src/FutureCop.View/LevelWeapons.cs:901-924`), which spawns the column record through
  `CreateFromTable` and records a `WeaponEffectSpawn`; its row-1 table `_weaponActionRow1` is
  filled from the raw scan `EnemySpawnTable.ScanBankRecords(file.Bytes, 1)`
  (`src/FutureCop.View/LevelWeapons.cs:313-321`), so it currently holds the wrong kinds at the
  action-0x11 columns (that reassembly's fix).
- Retail C: `gWeaponFireDispatch.c:271-274` (case 0x11 → `gAttachPartEffect(..., def + 0x0C)`);
  `gAttachPartEffect.c:234-247` (column `arg5->unk0F` = `def + 0x1B`, cell-flag writes :236-241,
  `node->callback = D_8005CA04` at :244, `gSpawnTypeAtOwner` at :246-247; `node->unk1E =
  arg5->unk0E` = `def + 0x1A`, the impact column, at :256); `gHandleBeamSweepEffect.c:92-129`
  (msg-3 gate `obj->unk20->type == 0x57` at :99-101; msg-1 gate at :105, target-lifetime tick
  :106-120, `gSweepBeamSegments` call at :121; msg-2 arm :124-126); `gSweepBeamSegments.c:190`
  with the `gSpawnBeamContactImpact` calls at :253, :268, :280; `gSpawnBeamContactImpact.c:80-128`
  (rate limit :89-93, `gSpawnTypeAtOwner(0, node->unk1E, ...)` at :101, kind 1/0x12 team-flag
  tagging :102-125).
- Disc census (measured 2026-12-20 at base `408f4a3` with a read-only Python re-implementation of
  `MapObjectRegistry.LoadFromMission`/`ParseCsfxChunks` semantics — SHOC/SDAT packet-payload
  reassembly with FILL skips plus the `D_8009F310` save/restore of `gParseCsfxChunks.c:44-117`
  (save :60, restore :115; `D_8009F310` cleared at mission start by `gInitMissionSpawnState.c:44`) —
  over the 15 shipped `.MIS` archives in `build/disc/files`): 14 armed missions (CW/FE.MIS carries
  no weapon registry), 28 action-0x11 halves (weapon id 0x12, halves 0/1 in every armed mission).
  Reassembled, row-1 column 0x64 (half 0) and column 0x69 (half 1) install **kind 0x57 in all 14
  missions (28/28 halves)**. The raw scanner (`EnemySpawnTable.ScanBankRecords`,
  `src/FutureCop.Game/EnemySpawnTable.cs:72-93`, via `SpawnTableFactory.FromMission`,
  `src/FutureCop.Game/SpawnTableFactory.cs:134-140`) instead installs, per mission — PA (all five):
  0x59 at 0x64 and 0x5A at 0x69; CW LAX1/LAX2/M4A1/OV: 0x59/0x59; CW M2C/M3A: 0x5B/0x59; CW M1A1:
  0x59/0x57; CW M3B/UN: 0x57/0x57.
- Mechanism (measured on PA/CONFT.MIS): the Csfx stream installs the kind-0x57 records at row 1
  columns 0x64/0x69; the later Cact chunks carry a kind-0x59 record (column 0x64) and a kind-0x5A
  record (column 0x69) that retail installs at **row 0** (the row is restored after each Csfx walk),
  while the raw scanner never restores the row and so attributes those Cact records to row 1, where
  they overwrite the 0x57 records in file order. Separately, chunks split across the 0x1000-byte
  SHOC/SDAT packet boundaries are read through the packet headers by the raw scan: the CONFT
  column-0x6B chunk at file offset 0x66fc8 (length 0x5C) is split by the packet header at 0x67000,
  and the raw scan reads +0x30 = 20291 (0x4F43, packet-tag bytes) and +0x52 = 0x400 where the
  reassembled record carries +0x30 = 2048 and +0x52 = 0x1C.
- Impact columns (`def + 0x1A`, spawned by the contact-impact arm through `node->unk1E`): column
  0x66 (half 0) and column 0x6B (half 1) install **kind 0x5C at row 1 in all 14 missions**;
  measured words — 0x66: +0x2E = 0, +0x30 = 0, +0x52 = 0x0E, +0x32 flags = 0x4000; 0x6B: +0x2E =
  50, +0x30 = 2048, +0x52 = 0x1C, +0x32 flags = 0x4. The `+0x52 & 0x400` cone select of
  `gDrawGroundMarker` (ground-marker cone branch) is clear in both, so these records take the flat branch.
- Tests encoding the wrong expectation (both read the raw scan): `NoShippedAttachmentColumnSpawnsTheEmitterKind`
  (`tests/FutureCop.Assets.Tests/CellEventConsumptionTests.cs:303-333`) asserts that no shipped PA
  action-0x11 column is kind 0x57 and that CONFT row-1 column 0x64 installs `[0x57, 0x59]` with
  0x59 winning; `ShippedPlayerBeamImpactCandidatesIncludeFlaggedConeColumns`
  (`tests/FutureCop.Assets.Tests/GroundMarkerConeCensusTests.cs:16-57`) builds its installed table
  from `ScanBankRecords` and asserts the candidate list `CW/M1A1.MIS:12:6B`, `CW/M3B.MIS:12:6B`,
  `CW/UN.MIS:12:6B` with counts `(590, 28, 6, 28)`. The action-0x0F columns 0xAA/0xAF agree between
  the raw and reassembled parses (kind 0x5C, 28/28 lookups), so
  `EveryShippedWeaponCellEventReachesTheGroundMarkerField`'s kind gate is not contradicted by this
  census.
- Superseded claim: the old "latent/unreachable" premise — the weapon-pass Open item 4 and its Evidence
  bullet ("no shipped action-0x11 column installs the kind-0x57 emitter the sweep gate requires",
  "`gHandleBeamSweepEffect` never runs for the shipped loadout") — is superseded by the census
  above: with the streams reassembled the gate passes on the shipped loadout, so the C arm is
  reachable in retail and its absence in the port is an unported divergence, not a data-latent
  family.

## Task

BLOCKED on the spawn-table SHOC reassembly: its
reassembly and row-restore must land first, and the two census tests named in Evidence must be
re-pinned to the reassembled table in that change or a following one. Then port, driven from the
shipped action-0x11 weapon (id 0x12) through the production attach path
(`LevelWeapons.AttachPartEffect`, `src/FutureCop.View/LevelWeapons.cs:901-924`), reusing the
existing `CreateFromTable`/`SpawnTypeAtOwner` transport and the `BeamGeometry` ribbon helpers:

- `gHandleBeamSweepEffect` (`gHandleBeamSweepEffect.c:92-129`): the msg-3 flag arm (:99-102), the
  msg-1 target-lifetime tick and `gSweepBeamSegments` call (:105-122) behind the
  `unk20->type == 0x57` gate, and the msg-2 arm (:124-126).
- `gSweepBeamSegments` (`gSweepBeamSegments.c:190` on): the segment-chain walk and the candidate
  scan, with the contact-impact spawns at :253/:268/:280.
- `gSpawnBeamContactImpact` (`gSpawnBeamContactImpact.c:80-128`): the +0x29 rate limit, the
  impact-column spawn at :101 and the kind 1/0x12 team-flag tagging (:102-125).

Excludes: the scanner fix itself (the reassembly), the `gDrawGroundMarker` cone branch (settled unreachable), the
action-0x0F message-9 chain (weapon-pass item 5).

## Acceptance

- Production-path evidence: firing the shipped id-0x12 action-0x11 half in a production frame
  (`LevelScene.AdvanceSoloFrame`, pad → `LevelWeapons`) runs the ported sweep handler on the
  attached kind-0x57 node, naming the file:line it comes from.
- A regression test on the production path with the mutation proof (handler disabled → RED,
  restored byte-identically, rebuilt green); the census assertions re-pinned to the reassembled
  table (kind 0x57 at row-1 columns 0x64/0x69 across the 14 armed missions).
- The full retail Assets suite stays green with no skips; Kai's visual/gameplay check of the beam
  sweep on screen.

## Open

- Whether the contact-impact spawn's kind-0x5C node (columns 0x66/0x6B, of which 0x6B carries
  +0x2E = 50 and +0x30 = 2048) propagates its tagged `res->flags` team bit (`0x08`/`0x10`) all
  the way through `gDrawGroundMarker` (`LevelSceneEnemyVisuals.DrawGroundMarker` currently passes
  source `0`/`null`) stays with the weapon-pass item 6 / ground-marker follow-up.
- Pre-existing stale kind pins in `tests/FutureCop.Assets.Tests/PlayerLockAndWeaponActionTests.cs`
  lines 84 and 248 still assert the pre-reassembly raw-scan kind `0x59` instead of reassembled `0x57`
  for action-0x11 column `0x64` (out of `task/1224-315b` allowed paths; left untouched here).
- Kai's visual/gameplay check of the rendered flag-4 untextured `POLY_G4` beam-sweep ribbon on
  screen remains before board closure.

## Status (2026-12-21, base c8a623123969c0ef4bdc5c998f1b01417a31929c, task/1224-315b)

Ported the kind-0x57 action-0x11 beam-sweep effect end-to-end on the production fire/attach/tick
and draw path:

- **`src/FutureCop.View/BeamGeometry.cs`**:
  - `BeamGeometry.BuildBasisFromAxis` (`:386-399`, `gBuildBasisFromAxis.c:53-59` / `func_800193F8`);
  - `BeamSweepNode` (`:1176-1244`, 10-node `D_800A22B0` pool layout per `gInitEffectPools.c:45`,
    `gAttachPartEffect.c:30-47`, `gHandleBeamSweepEffect.c:30-43`, `gSweepBeamSegments.c:83-96`,
    and `InsertSweepHitTarget` per `gInsertSweepHitTarget.c:34-49` / `func_8005C2C8`);
  - `WeaponRibbonEmitter` (`:1246-1315`): `onBeforeSeed` callback (`gInitEmitterParticle.c:344-346`),
    `ApplyBeamSweepInitFlags` / `SetRuntimeFlag10` (`gHandleBeamSweepEffect.c:99-102`),
    `StopEmission` (`gInitEmitterParticle.c:391-393` msg 8), `RetireRequested`,
    `SetParticlePosition` / `MarkParticleClipped`, and `ReleaseAllLights`.
- **`src/FutureCop.View/LevelWeapons.cs`**:
  - `AttachPartEffect` (`:976-1087`, `gAttachPartEffect.c:175-270` / `func_8005CBCC`,
    `asm/us/main.s:89718-89911`): `FindActivePartEffectByOwner` (`:1094-1103`,
    `gFindActivePartEffectByOwner.c:41-50` / `func_8005CB80`, matching `!(flags & 2)`), locked lead
    basis (`half.SpeedWord << 4`, `half.ArcWord << 4`) vs arm basis, cell-flag writes
    (`&= 0xFB`, `|= 1`), callback `D_8005CA04` install, `gSpawnTypeAtOwner`, msg 3 before first
    particle seed, and node payload population (`unk2B/unk1C/second/unk1E/flags/unk2A/unk14/unk29/unk18/first/unk10`);
  - `SweepSpritePool` (`:1110-1126`, `gSweepSpritePool.c:51-72` / `func_8005C0C0`);
  - `HandleBeamSweepEffect` (`:1137-1173`, `gHandleBeamSweepEffect.c:92-129` / `D_8005CA04`,
    `asm/us/main.s:89582-89687`): msg-3 `type == 0x57` flag arm, msg-1 `unk18` countdown + msg-8
    emission stop + missing-owner `unk0F |= 1` + `SweepBeamSegments`, msg-2 `flags |= 1`;
  - `SweepBeamSegments` (`:1183-1337`, `gSweepBeamSegments.c:190-390` / `func_8005C344`,
    `asm/us/main.s:89125-89579`): multi- and single-segment `gTraceMapRay` clipping (`s1` slack
    walk by `owner->step` = `Parameters.Limit`, `gSpawnBeamContactImpact` at :253/:268/:280) and
    `D_800A8F90` candidate scan (`0x14000` delta guard, `gNormalizeVector`/`gVectorDot` projection,
    `gSquaredLength3Q16 < ((cand+0x6E + tail+0x10)^2 >> 8)`, `gInsertSweepHitTarget`, msg-0x0E
    delivery, and un-throttled impact spawn with `D_8009F374` and team tagging);
  - `SpawnBeamContactImpact` / `SpawnBeamImpactAtPoint` / `GetEntitySpawnBank` /
    `ComputeImpactTeamFlag` (`:1345-1425`, `gSpawnBeamContactImpact.c:80-128` / `func_8005C184`,
    `gGetEntitySpawnBank.c:41-69` / `func_8003BF50`): `+0x29` 1-in-6 rate limit (reloading `5`),
    `D_8009F374` bind/clear, `gSpawnTypeAtOwner(0, node->unk1E, ...)`, and kind 1 / 0x12 team-flag
    tagging (`0x08` P1 / `0x10` P2);
  - `AdvanceRibbonEmitters` (`:2530-2600`) ordered per `gRunEntityWorldTick.c:78-105`:
    `SweepSpritePool` -> lifecycle msg-10/msg-2 teardown -> `gRunPolygonPass` ->
    `gDispatchSpawnSlotTicks` msg 1.
- **`src/FutureCop.View/LevelScene.cs`**:
  - Wired `_spawnMotionContext` (`D_8009F374`) into `SpawnFactory.OnRadialContact` (`:180,:197-205`)
    and `CreateWeapons` (`:580`);
  - Added untextured flag-4 `DR_TPAGE` (`0xE10006A0`) + paired `POLY_G4` (`0x3A`) ribbon emission
    in `QueueWeaponRibbonEmitters` (`:6139-6176`, `gDrawRibbonList.c:395-471`) and `DrawPacket`
    `0xE1`/`0x38` + `GouraudTri` rasterization (`:5587-5609,:6393-6449`).
- **Verification (retail env, `FC_REQUIRE_RETAIL=1`, no digest moved)**:
  - `BeamSweepEffectTests` (production `PA/CONFT.MIS` `AdvanceSoloFrame` path): 6 passed, 0 failed, 0 skipped, rc=0;
  - `LevelWeapon*`: 0 matched, rc=0 (plus `SecondPlayerWeaponTests`/`LobAndBeamTests`/`BeamRadialSpreadTests`/`BeamGroundClipSpreadTests`/`BeamProductPathTests`/`BeamRibbonTessellationTests`/`LockedBeamBranchTests`: 39 passed, 0 failed, 0 skipped, rc=0; `WeaponSoundTests`/`WeaponSlotTimerTests`/`WeaponRecoilTests`/`WeaponInputTests`: 22 passed, 0 failed, 0 skipped, rc=0);
  - `BeamRibbonTracerTests`: 13 passed, 0 failed, 0 skipped, rc=0;
  - `EnemyBoltAndMuzzleTests`: 8 passed, 0 failed, 0 skipped, rc=0;
  - `CellEventConsumptionTests`: 9 passed, 0 failed, 0 skipped, rc=0;
  - `GroundMarkerConeCensusTests`: 10 passed, 0 failed, 0 skipped, rc=0;
  - `LevelSceneRasterGoldenTests`: 49 passed, 0 failed, 0 skipped, rc=0 (0 digests moved);
  - `SplitScreenViewTests`: 20 passed, 0 failed, 0 skipped, rc=0 (0 digests moved);
  - `FutureCop.Gpu` build: 0 errors, 0 warnings.
- **Mutation proof**:
  - Pre-mutation `src/FutureCop.View/LevelWeapons.cs` sha256: `c217ae488e856dd5981615bd9fa910646362a16ff5e12656b1dfd18d5831c7e8`;
  - Mutated (`return 0;` at top of `HandleBeamSweepEffect`, sha256 `b43765da920a87d20924a4441847417e5aa1e2a88183b93429033b85661a2418`), rebuilt `--no-incremental`: `BeamSweepEffectTests` turned RED (`Failed: 6, Passed: 0, Skipped: 0, rc=1`);
  - Restored byte-identically (sha256 `c217ae488e856dd5981615bd9fa910646362a16ff5e12656b1dfd18d5831c7e8`), rebuilt `--no-incremental`: `BeamSweepEffectTests` GREEN (`Failed: 0, Passed: 6, Skipped: 0, rc=0`).
