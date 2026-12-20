## Problem

The kind-0x57 action-0x11 beam-sweep effect — the `gHandleBeamSweepEffect` handler (installed as
`D_8005CA04`), the `gSweepBeamSegments` segment sweep and the `gSpawnBeamContactImpact`
contact-impact arm it spawns — is unported in the .NET port, and the shipped disc data reaches it:
once the mission spawn streams are correctly reassembled, every armed mission installs the
kind-0x57 emitter on the action-0x11 attachment columns, so the C gate
`obj->unk20->type == 0x57` passes on the shipped loadout. **BLOCKED on todo 314**
(`docs/todo/314-spawn-table-shoc-reassembly-and-row-restore.md`): the port's spawn-table scanner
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
  action-0x11 columns (todo 314's fix).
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

BLOCKED on todo 314 (`docs/todo/314-spawn-table-shoc-reassembly-and-row-restore.md`): its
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

Excludes: the scanner fix itself (todo 314), the `gDrawGroundMarker` cone branch (settled unreachable), the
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

- The exact segment-chain node layout, the candidate scan and the message-0x0E block of
  `gSweepBeamSegments` are not yet pinned in the port; pin them from `gSweepBeamSegments.c` during
  the port.
- Whether the contact-impact spawn's kind-0x5C node (columns 0x66/0x6B, of which 0x6B carries
  +0x2E = 50) then reaches the ground-marker readers of weapon-pass item 6 in retail is recorded here
  as measured data only; that runtime reachability is not established here and stays with the weapon pass
  item 6 / the ground-marker cone branch.
