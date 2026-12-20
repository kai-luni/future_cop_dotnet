## Status (2026-12-20, base `408f4a3`, task/1223-278)

Docs-only re-verification at base `408f4a35b098e9dec046a80763ac8a29359723c0` (`408f4a3`) on
`task/1223-278`; `src/`, `tests/`, and `tools/` are unchanged from base. Evidence checkout
`future-cop-lapd-ps1` was inspected at `76bbd148d7ffcbe195079bd9cd1d5aed738f094f`.

- **Verdict unchanged (settled — cone branch unreachable in shipped retail data; port stays
  intentionally omitted at `src/FutureCop.View/LevelSceneEnemyVisuals.cs:269`).** Across all 15
  shipped `.MIS` archives (`28` `Csfx` and `6,016` `Cact` streams), `0 / 604` reassembled
  kind-`0x5C` records carry `+0x52 & 0x400`. The loader-stream bugs exposed by the `e02c542`
  investigation are split out into
  `docs/todo/314-spawn-table-shoc-reassembly-and-row-restore.md`.
- **Port citations re-read at `408f4a3` (`f572915` only added lines at `LevelScene.cs:3286-3296`,
  below `:568`; live `## Evidence` pins unchanged, 1 historical `MisFile.cs` pin corrected):**
  - `src/FutureCop.View/LevelSceneEnemyVisuals.cs:257-275` (`DrawGroundMarker`), `:269`
    (`if ((effect.Flags & 0x400) != 0) return;`), `:272-274` (`ApplyBandedRadialDamage`),
    `:228-233` (`AddCellEventNode`), `:183-217` (`AdvanceEnemyMuzzleEffects`) — hold.
  - `src/FutureCop.View/LevelScene.cs:568` (`OnCellEventNode = AddCellEventNode`) — holds.
  - `src/FutureCop.View/LevelWeapons.cs:485-489` (`case 0x0F:` -> `SpawnCellEvent`), `:863-899`
    (`SpawnCellEvent`), `:894` (`OnCellEventNode?.Invoke`) — hold.
  - `src/FutureCop.View/BeamGeometry.cs:737-931` (`DomeMuzzleEffect`), `:748-779` (ctor) — hold.
  - `src/FutureCop.Game/EnemySpawnTable.cs:72-93` (`ScanBankRecords`) — holds.
  - `src/FutureCop.Game/RadialContactDamage.cs:212-220`, `:223-231` (`ApplyConeContactDamage`, 0
    callers in `src/`) — hold.
  - `src/FutureCop.Assets/MisFile.cs:112-144` (`ReassembleStreamedPayload`): the
    `if (length < 12 || length > data.Length - packet) return null;` gate sits at `:128` before
    `if (tag == fillTag)` at `:129` (historical `e02c542` block cited `:135`, which is
    `uint subtype` at `408f4a3`).
  - `tests/FutureCop.Assets.Tests/RadialContactDamageTests.cs:132`, `:390` — hold.
- **Retail-required build and filtered tests (`FC_REQUIRE_RETAIL=1`,
  `FC_RETAIL_DISC=$PWD/build/disc/files`, `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`):**
  `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-restore
  --no-incremental` exited `0` (26 warnings, 0 errors). Each class was run separately with
  `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter
  "FullyQualifiedName~<Class>"` (green baseline and post-restore):
  - `GroundMarkerConeCensusTests`: exit `0` — Failed `0`, Passed `4`, Skipped `0`, Total `4`
  - `CellEventConsumptionTests`: exit `0` — Failed `0`, Passed `9`, Skipped `0`, Total `9`
  - `RadialContactDamageTests`: exit `0` — Failed `0`, Passed `11`, Skipped `0`, Total `11`
  - `RadialContactDamageGoldenTests`: exit `0` — Failed `0`, Passed `58`, Skipped `0`, Total `58`
  - `MuzzleEffectGeometryTests`: exit `0` — Failed `0`, Passed `8`, Skipped `0`, Total `8`
  - `DomePatchShadedDrawTests`: exit `0` — Failed `0`, Passed `1`, Skipped `0`, Total `1`
- **Restored-file witness (`src/FutureCop.View/LevelSceneEnemyVisuals.cs` draw-suppression
  mutation):** flipped `:269` (`DrawGroundMarker`) from
  `if ((effect.Flags & 0x400) != 0) return;` to `if ((effect.Flags & 0x400) == 0) return;` to
  suppress the flat ground-marker contact-damage branch.
  - Original / restored SHA-256:
    `e7480dfed91f5c1d908245f2a6359504cc06bdb29d1411415f3caea7936f8ad7`
  - Mutant SHA-256:
    `742d94bad96240e0cec0b7c62ae88f409313170a80f7855aae6149488ce17dfd`
  - Mutant `--no-restore --no-incremental` build: exit `0` (26 warnings, 0 errors); mutant
    `CellEventConsumptionTests`: exit `1` — Failed `1`, Passed `8`, Skipped `0`, Total `9`
    (`ThePlayerCellNodeFiresTheGroundMarkerEveryFourthFrame` failed at
    `CellEventConsumptionTests.cs:201` with `Assert.Single(insideBand.AreaHits)` empty).
  - Restored byte-identically via `git checkout -- src/FutureCop.View/LevelSceneEnemyVisuals.cs`,
    verified SHA-256 `e7480dfed91f5c1d908245f2a6359504cc06bdb29d1411415f3caea7936f8ad7`, rebuilt
    `--no-restore --no-incremental` (exit `0`, 26 warnings, 0 errors), and reran all six filtered
    classes green with the counts above. The unfiltered Retail suite and asset-free CI remain
    lead-owned.

## Problem

The `+0x98 & 0x400` (cone) branch of `gDrawGroundMarker` is not ported: retail applies cone contact
damage from the node's placement basis instead of drawing the flat marker. Carried from todo 252
item 6 `## Open` (a); this entry takes that branch out of 252 so it can be delivered alone.

## Evidence

- C: `src/game/renderer-scene/gDrawGroundMarker.c:95-107` — `if (e->unk98 & 0x400)` resolves
  `base = gResolveNodeTransform(...)`, picks `gSinCos(0x100)` when `+0x98 & 0x200` else
  `gSinCos(0x200)`, and calls `gApplyConeContactDamage(base + 0x24, e->unk20->unk2E,
  (unk12 + unk70 [*2 if +0x98 & 0x10]) << 4, unk12 << 4, base + 0x18 (axis), cosine, owner)`. The flat
  branch is `:108-137`.
- The axis `base + 0x18` comes from the node placement built in `gBuildNodePlacement.c:283-303`
  (record `+0x3C`/`+0x3E` from `rot_b` at `:90-123` rotated by the owner block); the port's node
  does not keep that row (todo 252 `## Open` (a)).
- Port: `src/FutureCop.View/LevelSceneEnemyVisuals.cs:257-275` (`DrawGroundMarker`) is the flat
  branch only; it returns early on `Flags & 0x400` at `:269` (`:95` of the C), based on the
  historical unreachability assumption, which is not established by the evidence below.
- Census (from 252, re-measured below): 28 of 590 shipped kind-0x5C records set `+0x52` bit `0x400`,
  e.g. row-1 `0x6B` (`+0x2E = 50`); 252 states no weapon-reachable column takes the branch.
  Reachability through non-weapon owners (enemy/scripted cell events) is the unpinned part.

## Task

Re-measure the census and find a shipped producer that reaches a `0x400` node. If one exists, keep the
placement row `base+0x18` on the node and port the cone branch with `gApplyConeContactDamage` through
the existing contact-damage path. If none exists, record the negative census with its command and stop.

## Status

### Investigation at base `e02c542` (package `pkg/1222`)

**Settled (cone branch unreachable in shipped retail data; port remains intentionally omitted at `src/FutureCop.View/LevelSceneEnemyVisuals.cs:269`).** No production code changed; evidence checkout `future-cop-lapd-ps1` was inspected at `76bbd148d7ffcbe195079bd9cd1d5aed738f094f`.

#### Loader-stream root cause (why earlier raw scans showed 28 `0x400` records)

In all 15 shipped retail `.MIS` archives (`CW/*` and `PA/*`), `EnemySpawnTable.ScanBankRecords` (`src/FutureCop.Game/EnemySpawnTable.cs:72-93`) scans raw file bytes for `tACT` without reassembling `SHOC`/`SHDR`/`SDAT`/`FILL` streams and does not reset `activeRow` when `Csfx` ends. Retail loads `Csfx` (`gLoadCsfxResource`, `gParseCsfxChunks.c`) and `Cact` (`gLoadActorChunk`) via `SHOC` packet reassembly, and `gParseCsfxChunks.c:60,115` saves and restores `gSpawnTableRow` around each `Csfx` block, so standalone `Cact` `tACT` records install into row `0` rather than inheriting the last `0x56` row (`1`) from `Csfx #2`.

Reassembling all `28` `Csfx` streams and `6,016` `Cact` streams across all 15 archives yields **604** kind-`0x5C` records (`283` row 0, `321` row 1) instead of `590`, and **0 of 604** (`0`) carry `+0x52 & 0x400`. The exact `+0x52` histogram is `0x004:70, 0x00C:131, 0x00E:14, 0x014:13, 0x01C:191, 0x02C:1, 0x04C:40, 0x04E:14, 0x1C2:29, 0x1CC:70, 0x20C:31`. Every one of the earlier 28 raw `0x400` hits (`0x66fc8..0x67024` col `0x6B` straddling `0x67000`, and `0x67fe4..0x68040` col `0x43` straddling `0x68000` in `Csfx #2` across 14 gameplay archives) crosses a 20-byte `SHOC`/`SDAT` packet boundary: in `0x66fc8`, `+0x52` reads reassembled `+0x3E` (`0x0400`) instead of real `+0x52 = 0x001C`; in `0x67fe4`, `+0x14` reads `'C'` (`0x43`) of little-endian `'SHOC'` at `0x68000` while the real reassembled record is col `0xA4`, `+0x52 = 0x01CC`. (Note also that `MisFile.ReassembleStreamedPayload` at `src/FutureCop.Assets/MisFile.cs:135` checks `length < 12` before checking `tag == fillTag`, rejecting 2 `Cact` streams in `CW/M2C.MIS@0x1d9fc0` and `CW/M3A.MIS@0x1affbc` where `FILL` sits 4/8 bytes before `0x6000` alignment; `GroundMarkerConeCensusTests.ReassembledRetailStreamsHaveZeroConeFlaggedRecordsAndExactCensusCounts` handles `FILL` first and asserts byte-equality with `MisFile.ReassembleStreamedPayload` on all `28` `Csfx` streams.)

1. **Verdict — Beam gate reachability (`gAttachPartEffect` / `gSweepBeamSegments` / `gSpawnBeamContactImpact`): Unreachable in retail (`0 / 604` `0x5C` records carry `0x400`).**
   Runtime C gates are all reachable up to the spawn table lookup (`gWeaponFireDispatch.c:153-156,271-274` -> `gAttachPartEffect.c:234-262` -> `gDispatchSpawnSlotTicks.c:47-54` -> `gHandleBeamSweepEffect.c:101-121` -> `gSweepBeamSegments.c:220-280,289-325` and `gSpawnBeamContactImpact.c:89-128` -> `gSpawnTypeAtOwner.c:80-94` -> `gSpawnObjectFromTable.c:297-380`, with weapon `0x12` reserve refilled via `type 32` pads `bits & 0x20` in `CW/M1A1.MIS` / `CW/M3B.MIS` / `CW/UN.MIS`). However, across all 15 reassembled archives, **all 14** gameplay missions install row-1 col `0x69` (`kind 0x57`) and row-1 col `0x6B` (`kind 0x5C`) with `+0x52 = 0x001C` (`0x400` clear). The previously reported `CW/M1A1.MIS`, `CW/M3B.MIS`, and `CW/UN.MIS` `0x6B` cone candidates were raw packet-header artifacts; neither player-beam path reaches `gDrawGroundMarker.c:95-107`.

2. **Verdict — Debris owner column (`owner->unk64`) and bank (`(owner->unk10 >> 1) & 1`): Unreachable in retail (`28 / 28` row-1 `0x5A` have `+0x34 == 0, +0x35 == 0`, no dynamic bit-1 writer).**
   - Creator & consumers: `gSpawnObjectFromTable.c:328-330` dispatches kind `0x5A` to `gCreateMeshFractureEntity.c:97-113`, which copies `dest->unk64 = src->unk34` and `dest->unk65 = src->unk35` (`:110-111`), while `gInitSpawnMotionState.c:117-119` sets `dest->unk10 = 0` and `gSpawnObjectFromTable.c:347-350` applies `gApplySpawnTypeFlags.c:38-43` (`D_800A6578`) and ORs bit 1 (`|= 2`) iff `arg4 == 1`. Consumers are `gRemoveExpiredDebrisNodes.c:110,119` (`owner->unk64`, bank `(owner->unk10 >> 1) & 1`), `gLaunchDebrisObject.c:228`, and `gSpawnDebrisExpiryEffect.c:83` (`+0x65` / `kind`, bank `(unk10 >> 1) & 1`).
   - Exhaustive writer/alias audit (`future-cop-lapd-ps1` at `76bbd148`): `git grep -n -E 'D_800A6578|gSpawnTypeFlags' -- src` (`37` lines; `rg -c 'D_800A6578' asm/us/main.s` -> `8`), `git grep -n 'gOrGridCellFlags' -- src` (`6` lines; `rg -c 'jal\s+func_8003C4C4' asm/us/main.s` -> `2`), `git grep -n 'gGetSpawnTypeFlagPtr' -- src` (`14` lines; `rg -c 'jal\s+func_8003B3D8' asm/us/main.s` -> `6`), plus `git grep -n 'unk64' -- src/game/gameplay-ai/*Debris*.c src/game/gameplay-ai/*Fracture*.c` (`5` lines) and `git grep -n -E 'unk10|flags10' -- ...` (`12` lines across debris files) show no writer sets bit 1 (`0x02`) of `D_800A6578` (`gInstallSpawnRecord.c:57` writes `0`; `gOrGridCellFlags.c:35` writes `4`; `gAttachPartEffect.c` / `gAttachNearPlayerEffect.c` manipulate bits `0`/`2` only) and nothing else writes `owner->unk64` or `owner->unk10` bit 1 on `0x88`-byte debris owners.
   - Reassembled retail census: `473` raw (`445` row 0, `28` row 1) / `449` installed (`421` row 0, `28` row 1) kind-`0x5A` records. **All 28 row-1 installed `0x5A` records have `+0x34 == 0` and `+0x35 == 0`**. Row-0 `0x5A` (`421` installed, bank bit `0`) has `+0x34` `{0x00:261, 0x04:29, 0x09:1, 0x11:14, 0x4E:14, 0x55:2, 0x5B:14, 0x8A:28, 0x8B:14, 0x9A:14, 0xB9:14, 0xBB:14, 0xE7:1, 0xE9:1}` (no `0x43`/`0x6B`), and `0 / 604` kind-`0x5C` records set `0x400`.

3. **Verdict — Earlier row-1 producer censuses: Re-verified, exhaustively bounded, and corrected.**
   - Call-site inventory (`src` text lines / `asm/us/main.s` `jal`/sym counts): `gSpawnTypeAtOwner` (`63` / `30` `jal func_800402DC`), `gSpawnObjectFromTable` (`19` / `7` `jal func_8003E984`), `gGetEntitySpawnBank` (`25` / `14` `jal func_8003BF50`), `D_800A0C70|gSlotSpawnDescs` (`58` / `23`), `gInitLinkedProjectile|func_80036940` (`10` / `1` `jal func_80036940`), `D_80036E6C|gKind7ProjectileHandler` (`12`).
   - Weapon-half producer census (`ShippedWeaponHalvesMatchExhaustiveProducerColumns` across all 15 archives): action `0x0E` -> `(id 0x02, half 0: 0x28/0x2A x14, half 1: 0x2D/0x2F x14)`, action `0x11` -> `(id 0x12, half 0: 0x64/0x66 x14, half 1: 0x69/0x6B x14)`, action `0x14` -> `(id 0x20 half 1: 0x8C/0x8E x14, id 0x21 half 1: 0x9B/0x9E x14)`. Refutes the historical zero-`+0x0F` assertion: `gAttachPartEffect.c:246` receives `def+0x1B` in `{0x64, 0x69}` and `gAttachNearPlayerEffect.c:247` (`gBeamPartUpdate.c:419`) receives `{0x28, 0x2D}`.
   - Projectile template corrections: `gInitLinkedProjectile.c:125-126` (`gStepBurstProjectileMotion.c:174`) receives `unk49`/`unk4A` from `gSpawnLobShot` via adjacent stack sub-struct (`action 0x14`: `0x63` `{0x8C, 0x9B}`, `0x62` `{0xDD, 0xE2}`), while `gGuidedProjectileUpdate.c:424` (`self->mi.unk4B` / `unk73`) is populated by `gProjectileInit.c:188` from `data->unk51` (not `gSpawnSceneNode.c:245`, which is a `Node3A10` initializer).
   - Corrected row-1 kind-`0x58` and kind-`0x5B`: reassembled `Csfx #2` contains **168** (`12 * 14`) row-1 kind-`0x58` records (`(00,00):84, (05,00):14, (7B,00):14, (7D,00):14, (85,00):14, (87,00):14, (C9,00):14`; the earlier `175` count with `EC/FF` came from `Cact` row-1 bleed). All `0x5B` records reside in row `0` (`CW/LAX2`, `CW/M3A`, `PA/*`), not row `1`. Every shipped producer terminates in `0 / 604` cone-flagged `0x5C` records.

Restored-file verification in `tests/FutureCop.Assets.Tests/GroundMarkerConeCensusTests.cs` (`SHA-256` original/restored `63010e6717181e049bc0e1bf711061178503c22321554e4a70badf1a430606d6`, mutant `(283, 321, 0)` -> `(283, 321, 1)` `0c5d2bcd5c33451e6403b6adcb6d75f7c0f58e8e946d1f2c0f17e077e9ec9e6e`):

- `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-restore --no-incremental` -> exit `0`
- `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~GroundMarkerConeCensusTests"` -> exit `0` (`Failed: 0, Passed: 4, Skipped: 0, Total: 4`)
- Mutant rebuild `--no-restore --no-incremental` -> exit `0`; filtered `GroundMarkerConeCensusTests` -> exit `1` (`Failed: 1, Passed: 3, Skipped: 0, Total: 4` on `ReassembledRetailStreamsHaveZeroConeFlaggedRecordsAndExactCensusCounts`)
- Byte-identical restoration (`sha256` `63010e6717181e049bc0e1bf711061178503c22321554e4a70badf1a430606d6`) + rebuild `--no-restore --no-incremental` -> exit `0`; filtered `GroundMarkerConeCensusTests` -> exit `0` (`Failed: 0, Passed: 4, Skipped: 0, Total: 4`)
- `RadialContactDamageTests` -> exit `0` (`Failed: 0, Passed: 11, Skipped: 0, Total: 11`); `RadialContactDamage` -> exit `0` (`Failed: 0, Passed: 69, Skipped: 0, Total: 69`); `CellEventConsumptionTests` -> exit `0` (`Failed: 0, Passed: 9, Skipped: 0, Total: 9`)

### Investigation at base `4a190bb1` (package `pkg/1222`)

**Open; historical global dead-code and exclusivity conclusions are not established.** No
production change is claimed. The evidence checkout was clean at
`76bbd148d7ffcbe195079bd9cd1d5aed738f094f`. The following are three separate verdicts, not a
claim that a live cone hit was observed:

1. **Player beam impact: positive shipped-data candidates, live reachability unproved.**
   `gWeaponFireDispatch.c:271-274` passes `def+0x0C` to `gAttachPartEffect`;
   `gAttachPartEffect.c:239-256` selects the bank, spawns descriptor `+0x0F` and stores `+0x0E`
   in node `+0x1E`. `gGetEntitySpawnBank.c:42-51` selects row 1 for a player kind 1 or 0x12.
   The 28 action-0x11 weapon halves in 14 archives split evenly between `(impact, attachment)`
   `(0x66,0x64)` and `(0x6B,0x69)`. For weapon id `0x12`, `CW/M1A1.MIS`, `CW/M3B.MIS` and
   `CW/UN.MIS` each have row-1 `0x69` installed as kind `0x57` and row-1 `0x6B` installed as a
   flagged kind `0x5C`. `CW/M4A1.MIS` has flagged `0x6B`, but `0x69` is kind `0x59`, not `0x57`.
   `gHandleBeamSweepEffect.c:97-121` invokes the sweep only for kind `0x57`;
   `gSweepBeamSegments.c:220-280,289-325` requires segment/raycast or collision conditions, and
   `gSpawnBeamContactImpact.c:89-101` also has a countdown. Both consumers pass `+0x1E` and the
   selected row into `gSpawnTypeAtOwner`; `gSpawnTypeAtOwner.c:79-94` can reject/defer a spawn.
   The scan does **not** establish weapon selection, successful attachment, a hit, successful
   impact spawn, marker update or cone damage. `gFireEntityWeapon.c:346-358` and
   `gAttachNearPlayerEffect.c:247-255` are another descriptor path, not evidence that all callers
   are covered. Thus the old statement that weapon-reachable columns cannot select the cone must
   not be used as a settled verdict.

2. **Debris: record-field census measured; runtime bank and exclusion unconfirmed.**
   `gSpawnObjectFromTable.c:328-330` dispatches kind `0x5A` to
   `gCreateMeshFractureEntity.c:97-113`, which copies source byte `+0x34` to owner byte `+0x64`.
   `gRemoveExpiredDebrisNodes.c:104-119` uses that column only after expiry, the live-node gate,
   and nonzero `+0x64`; bank is `(owner+0x10 >> 1) & 1`. `gInitSpawnMotionState.c:117-119`
   initializes `+0x10` to zero, while `gSpawnObjectFromTable.c:347-350` calls
   `gApplySpawnTypeFlags.c:38-43` to OR runtime cell flags, then ORs bit 1 for row 1. The cell
   flag is mutable (`gOrGridCellFlags.c:32-35`); source byte `+0x4A` instead initializes
   `owner+0x7B`, not the bank. `gUpdateDebrisOwners.c:99-109` further gates the consumer on
   owner flags. Across the 15 archives the scan measured 473 raw and 473 installed kind-0x5A
   records. Source `+0x34` histogram (hex value: count): `00:301, 04:29, 09:1, 11:14, 4E:14,
   55:14, 5B:14, 8A:28, 8B:14, 9A:14, B9:14, BB:14, E7:1, E9:1`; neither `43` nor `6B`
   appears. This is a static source-byte observation, **not** an exhaustive runtime-writer or
   dynamic-bank proof. The executable-byte alias/overlapping-store audit and an authorized
   independent disproof remain outstanding; no global debris exclusion is asserted.

3. **Earlier row-1 producer census: partially reproduced, not exhaustive.** The new census test
   remeasures 590 kind-0x5C records, 28 flagged and 6 last-record-wins flagged slots, matching
   the earlier result. It also measures 175 installed row-1 kind-0x58 records: their `(child,
   +0x1A)` pairs are `(00,00):93, (05,00):14, (7B,00):14, (7D,00):14, (85,00):14,
   (87,00):14, (C9,00):10, (EC,00):1, (FF,00):1`. For weapon halves, action `0x0F`
   attachment columns `AA/AF` and action `0x11` attachment columns `64/69` were reproduced in
   14 archives; the separate action `0x11` impact values above were missing from the historical
   list. The earlier `gStepBurstProjectileMotion.c:173-174` claim is **not** re-confirmed:
   `gInitLinkedProjectile.c:114-125` reads a runtime template byte, and the actual template
   producers/aliases need audit. The zero-`+0x0F` attachment assertion and the old global
   `gGetEntitySpawnBank` ownership/exclusivity assertions also remain unverified. The historical
   table below is retained for provenance, not as a complete list.

The new `GroundMarkerConeCensusTests` is a shipped-record/data cross-check using
`EnemySpawnTable.ScanBankRecords` and `WeaponCatalog.BuildRegistry`, not a production-path hit
fixture or independent verification of the retail loader. Both the C# scan and the separate
Python scan below use aligned `TCAt` candidate scans and last-record-wins; the real loader's
stream boundaries/runtime replacements remain to be verified. Test results on restored files:

```sh
export PATH=/home/kai-luni/.dotnet:$PATH
export FC_REQUIRE_RETAIL=1 FC_RETAIL_DISC="$PWD/build/disc/files" FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"
dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental
# exit 0
for class in GroundMarkerConeCensusTests RadialContactDamageTests CellEventConsumptionTests; do
    dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~$class"
    rc=$?
    printf '%s exit=%s\n' "$class" "$rc"
done
```

Exit / Failed / Passed / Skipped: `GroundMarkerConeCensusTests` `0 / 0 / 2 / 0`;
`RadialContactDamageTests` `0 / 0 / 11 / 0`; `CellEventConsumptionTests` `0 / 0 / 9 / 0`.
Mutation: change only expected `CW/UN.MIS:12:6B` to `:6A`; rebuild `--no-incremental` exit 0,
then the census filter exits 1 with Failed 1 / Passed 1 / Skipped 0 on the expected set.
Test-file SHA-256 original/restored `591003559f9e8a39dc69d5c657761295242856a1433c6a17e94f87012f28ae40`,
mutant `ff8a7b8b60890d4493615c80c86484a12eb9e2f30e19bb526cafe67567d916bd`.
Restoration was followed by the `--no-incremental` build and passing tests above. This tests
census sensitivity only, not a production cone fix. Full Retail and asset-free CI remain lead-owned.

### Previous partial re-verification (base `87727b4`)

Partial re-verification on branch `task/1220-278` at base
`87727b4efbb3f2eccd36a5d46d38321bb657c2e1` (2026-12-20): the port still returns before cone
contact damage at `src/FutureCop.View/LevelSceneEnemyVisuals.cs:257-275`, specifically `:269`;
no production change is claimed. The shipped-record census was initially not re-measured
(execution of its Python scan was blocked by the tool approval channel); it has since been
re-measured at this head on 2026-12-20 — see the dated census paragraph below, which reproduces
the earlier counts exactly. The global unreachability conclusion below remains historical and
only partially re-verified at this head. No mutation was armed because no production code is
claimed to change; red counts and restoration hashes do not apply.

Reachability searches performed at this head (the C evidence checkout was clean at
`76bbd148d7ffcbe195079bd9cd1d5aed738f094f`):

```sh
# In the port checkout:
git grep -n 'ApplyConeContactDamage' -- src
git grep -n -E 'DrawGroundMarker|AddCellEventNode|AdvanceEnemyMuzzleEffects|SpawnCellEvent|OnCellEventNode|ScanBankRecords' -- src/FutureCop.View/LevelSceneEnemyVisuals.cs src/FutureCop.View/LevelWeapons.cs src/FutureCop.View/LevelScene.cs src/FutureCop.Game/EnemySpawnTable.cs
git grep -n '0x400' -- src/FutureCop.View/LevelSceneEnemyVisuals.cs
# In the C evidence checkout:
git grep -n 'gSpawnTypeAtOwner(' -- src/game
git grep -n 'gGetEntitySpawnBank(' -- src/game
git grep -n -E '(node|tgt)->unk1E' -- src/game
```

The first grep returned 5 textual lines in 2 port files: 2 declarations at
`src/FutureCop.Game/RadialContactDamage.cs:212-220` and `:223-231`, 3 comments, and **0 call
sites**. The marker `0x400` grep returned 3 lines: 2 comments and the early return. The C greps
returned 58, 25, and 6 textual lines respectively, including declarations and comments. In particular,
the old row-1 site list is not exhaustive: `gSpawnBeamContactImpact.c:99-101` and
`gSweepBeamSegments.c:323-325` use `gGetEntitySpawnBank` and a data-driven `+0x1E` column;
`gAttachPartEffect.c:252-256` and `gAttachNearPlayerEffect.c:254-256` initialize that column from
effect `+0x0E`. The player-owned inputs and debris-owner lane need independent retail-data
reachability verification before claiming that **every** shipped producer is excluded.

The port path checked at this head is `src/FutureCop.View/LevelWeapons.cs:485-489`,
`:863-899` -> `src/FutureCop.View/LevelScene.cs:568` ->
`src/FutureCop.View/LevelSceneEnemyVisuals.cs:228-233`, `:183-217`, `:257-275`.
The effect constructor reads flags at `src/FutureCop.View/BeamGeometry.cs:748-779`; the class
ends at `:931` and does not retain the placement-basis row. The scan implementation is
`src/FutureCop.Game/EnemySpawnTable.cs:72-93`.

Build and filtered tests used the retail fixture with:

```sh
export PATH=/home/kai-luni/.dotnet:$PATH
export FC_REQUIRE_RETAIL=1 FC_RETAIL_DISC="$PWD/build/disc/files" FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"
dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1
for class in CellEventConsumptionTests RadialContactDamageTests RadialContactDamageGoldenTests MuzzleEffectGeometryTests DomePatchShadedDrawTests; do
    dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~$class"
    rc=$?
    printf '%s exit=%s\n' "$class" "$rc"
done
```

Build exit `0` (27 warnings, 0 errors). Results, exit / Failed / Passed / Skipped:

- `CellEventConsumptionTests`: `0 / 0 / 9 / 0`
- `RadialContactDamageTests`: `0 / 0 / 11 / 0`
- `RadialContactDamageGoldenTests`: `0 / 0 / 58 / 0`
- `MuzzleEffectGeometryTests`: `0 / 0 / 8 / 0`
- `DomePatchShadedDrawTests`: `0 / 0 / 1 / 0`

These filtered tests cover related paths, not a shipped cone producer; they do not replace the
census, the missing data-driven reachability proof, the lead-owned unfiltered Retail suite, or
asset-free CI. The census code and its prior output are retained below; the rerun at this head is
recorded in the dated census paragraph that follows.

### Census re-measurement (base `87727b4`, 2026-12-20 follow-up)

The shipped-record census was re-run at this head on 2026-12-20 with terminal `python3` (a heredoc
executing the exact scan script retained in the Census section below, run from the repository root
over the retail disc fixture `build/disc/files`). Measured output, identical to the historical
base-`57aec567` measurement:

`590 28 6 [('CW/M1A1.MIS', 1, '0x6b'), ('CW/M3B.MIS', 1, '0x6b'), ('CW/M4A1.MIS', 1, '0x43'), ('CW/M4A1.MIS', 1, '0x6b'), ('CW/UN.MIS', 1, '0x43'), ('CW/UN.MIS', 1, '0x6b')]`

A second scan at the same head re-confirmed the breakdown: 15 mission archives, 14 containing
spawn records; 590 kind-0x5C records (row 0: 182, 0 flagged; row 1: 408, 28 flagged); installed
flagged columns `0x6B` (`+0x2E = 50`, `+0x4C = 2048`, `+0x3A = 0`, `+0x52 = 0x0400`) and `0x43`
(`+0x2E = 0`, `+0x4C = 1228`, `+0x3A = 0`, `+0x52 = 0x0400`); player weapon columns `0xAA` and
`0xAF` both `+0x52 = 0x01C2`; `CW/M3A.MIS` row-1 `0x64` is kind `0x5B` with child `0x43`. The
census counts are therefore verified at this head; the reachability verdicts built on them remain
as stated in Open.

### Earlier Status (base `57aec567`, historical)

Re-verified at base `57aec567601781c6632155bc98def38c4e918e5c` (2026-12-18): **settled — no shipped
producer reaches a `0x400` node, and the cone branch stays unported (dead code). No code change
made.**

Because this is a settlement-only entry (no code change claimed needed), no witness mutation was
applied (`src/` and `tests/` are unchanged from `57aec567601781c6632155bc98def38c4e918e5c`); the
strongest quoted evidence (census, code-side citations, reachability, and covering asset tests) was
re-measured at this base.

### Census (re-measured at base `57aec567`, rows 0 and 1 of every shipped mission archive)

Command (python3 over the retail disc fixture `build/disc/files`, the same `tACT` scan as
`EnemySpawnTable.ScanBankRecords`, `0x56` chunks switching the row, record kind at payload `+0x04`,
column at `+0x14`, `+0x52` as a `u16`):

```python
import struct,glob,os
root='build/disc/files'
def allrecs(data):
    out=[];active=0
    for p in range(0,len(data)-12,4):
        if data[p:p+4]!=b'TCAt':continue
        ln=struct.unpack_from('<I',data,p+4)[0]
        if ln<0x18 or p+ln>len(data):continue
        d=data[p+8:p+ln]; t=d[4]
        if t==0x56: active=struct.unpack_from('<I',d,0x14)[0];continue
        if not (0x57<=t<=0x5E):continue
        out.append((active,d[0x14],t,d))
    return out
raw5c=raw400=0;inst400=[]
for f in sorted(glob.glob(root+'/*/*.MIS')):
    inst={}
    for row,col,t,d in allrecs(open(f,'rb').read()):
        inst[(row,col)]=(t,d)
        if t!=0x5C: continue
        raw5c+=1
        raw400+= 1 if len(d)>=0x54 and struct.unpack_from('<H',d,0x52)[0]&0x400 else 0
    for (row,col),(t,d) in sorted(inst.items()):
        if t==0x5C and len(d)>=0x54 and struct.unpack_from('<H',d,0x52)[0]&0x400:
            inst400.append((os.path.relpath(f,root),row,hex(col)))
print(raw5c,raw400,len(inst400),inst400)
```

Measured output:
`590 28 6 [('CW/M1A1.MIS', 1, '0x6b'), ('CW/M3B.MIS', 1, '0x6b'), ('CW/M4A1.MIS', 1, '0x43'), ('CW/M4A1.MIS', 1, '0x6b'), ('CW/UN.MIS', 1, '0x43'), ('CW/UN.MIS', 1, '0x6b')]`

Breakdown: 15 mission archives (`CW/FE.MIS` has 0 spawn records; 14 archives contain spawn records,
and all 14 contain flagged raw records), **590 kind-0x5C chunk records, 28 of them with
`+0x52 & 0x400`** (row 0: 182 records, 0 flagged; row 1: 408 records, 28 flagged). All 28 are row 1,
columns `0x6B` (`+0x2E = 50`, `+0x4C = 2048`, `+0x3A = 0`, `+0x52 = 0x0400`) and `0x43` (`+0x2E = 0`,
`+0x4C = 1228`, `+0x3A = 0`, `+0x52 = 0x0400`). Under the per-archive `gInstallSpawnRecord`
last-record-wins rule (`gInstallSpawnRecord.c:57-68`), the installed bank keeps **6** flagged
records: `('CW/M1A1.MIS', 1, '0x6b')`, `('CW/M3B.MIS', 1, '0x6b')`, `('CW/M4A1.MIS', 1, '0x43')`,
`('CW/M4A1.MIS', 1, '0x6b')`, `('CW/UN.MIS', 1, '0x43')`, `('CW/UN.MIS', 1, '0x6b')`. Installed
player weapon cell-event columns `0xAA` and `0xAF` both carry `+0x52 = 0x01C2`, and `CW/M3A.MIS`
row-1 `0x64` is kind `0x5B` with child `0x43`.

### Code-side confirmation (base `57aec567`)

- `src/FutureCop.View/LevelSceneEnemyVisuals.cs:257-275` (`DrawGroundMarker`): returns early at
  `:269` (`if ((effect.Flags & 0x400) != 0) return;`), and only calls
  `RadialContactDamage.ApplyBandedRadialDamage` (`:272-274`). No other `0x400` branch exists in
  `LevelSceneEnemyVisuals.cs`.
- `RadialContactDamage.ApplyConeContactDamage` (`src/FutureCop.Game/RadialContactDamage.cs:212`,
  `:223`) has 0 callers in `src/` (only test references in
  `tests/FutureCop.Assets.Tests/RadialContactDamageTests.cs:132`, `:390` and
  `tests/host/radial-blast/`).
- `DomeMuzzleEffect` (`src/FutureCop.View/BeamGeometry.cs:748-779`, full class `:737-931`) and
  `LevelSceneEnemyVisuals.cs` (`AddCellEventNode` `:228-233`, `AdvanceEnemyMuzzleEffects` `:213-214`)
  do not keep placement row `base+0x18`. `OnCellEventNode`
  (`src/FutureCop.View/LevelWeapons.cs:894`) only receives player weapon `SpawnCellEvent` columns
  (`0xAA` and `0xAF`, both `+0x52 = 0x01C2`); no port path spawns row 1 with column `0x6B` or `0x43`.
- `EnemySpawnTable.ScanBankRecords` (`src/FutureCop.Game/EnemySpawnTable.cs:72-93`) matches the
  `tACT` scan used by the census above.

### Covering tests (base `57aec567`)

The todo text does not name test classes directly. Filtered runs in `tests/FutureCop.Assets.Tests`
covering the ground-marker, cell-event, dome-muzzle, and radial-contact-damage paths at base
`57aec567` (with `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"`,
`FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`):

- `CellEventConsumptionTests`: exit `0` — Failed `0`, Passed `9`, Skipped `0` (Total `9`)
- `RadialContactDamageTests`: exit `0` — Failed `0`, Passed `11`, Skipped `0` (Total `11`)
- `RadialContactDamageGoldenTests`: exit `0` — Failed `0`, Passed `58`, Skipped `0` (Total `58`)
- `MuzzleEffectGeometryTests`: exit `0` — Failed `0`, Passed `8`, Skipped `0` (Total `8`)
- `DomePatchShadedDrawTests`: exit `0` — Failed `0`, Passed `1`, Skipped `0` (Total `1`)

### Reachability: negative, per row-1 spawn site (historical base `57aec567`)

**Historical claim only; the alleged exhaustive site list and the conclusions in this section are
superseded by the `4a190bb1` investigation and Open above/below.**

The flagged records live only in bank 1, so a producer must spawn **row 1** with column `0x6B` or
`0x43`. Every `gSpawnTypeAtOwner` call site with a row-1 argument, and its measured column source:

| C site | column source | shipped values |
| --- | --- | --- |
| `gWeaponFireDispatch.c:289`, `:295` (also `gWriteCellEventValue.c:58` via `def+0x1B`) | fired half `+0x1B` | `0x64`, `0x69` (action `0x11`), `0xAA`, `0xAF` (action `0x0F`) — 14 archives |
| `gAttachPartEffect.c:246`, `gAttachNearPlayerEffect.c:247` | effect record `+0x0F` | `0x00` on every player-owned row-1 record |
| `gBeamPartUpdate.c:429`, `:437` | ribbon record `+0x1A` / `id` | `0x00` on every player-owned row-1 record |
| `gHandlePlayerHitMessage.c:80` | fixed | `0xCD` |
| `gStepBurstProjectileMotion.c:174` | `unkB5 = data->unk4A` (`gInitLinkedProjectile.c:125`) | no shipped record has `+0x4A` in `{0x43, 0x6B}` |
| `gGuidedProjectileUpdate.c:424` | `mi.unk4B`, always `-1` (`gSpawnSceneNode.c:245`) | `0xFF` |
| `gUpdatePlayerEntity.c:263`, `gRetirePlayerUnit.c:98`, `:99`, `gUpdateResupplyEntity.c:178` | fixed | `4`, `3`, `9`, `0xC8` |

The spawn record's child column (`+0x15`) does point at `0x43`: M3A.MIS row-1 `0x64` (kind `0x5B`,
child `0x43`). It cannot spawn it: the only reader is `gFireRayAttack.c:214` (`t2`), and both of its
`gSpawnTypeAtOwner` calls pass row 0 (`:446`, `:460`).

Enemy, placed-prop and scripted owners cannot reach bank 1 at all:
`gGetEntitySpawnBank` (`gGetEntitySpawnBank.c:42-70`) returns `1` only for kind `1` or `0x12`
(`:49-51`) or for kinds `7`/`2`/`0xF` linked via `+0xC0`/`+0xC8` to kind `0x12` (`:52-64`), and
`0` otherwise (`:65-69`). Thus `gSpawnEntityPrimaryType.c:57`, `gTraceWeaponSphereRays.c:122`,
`gRefreshEntitySlotSpawns.c:73`, `:83`, and `gSpawnEntitySlotTypes.c:80-101` all spawn enemy/prop
effects into row 0, and the scripted `gDispatchSpawnCommand.c:38` (`case 0x64`) passes row `0` too
(`gSpawnTypeAtOwner(object, kind, 0, 0, 0)`). Row 0 carries 0 of its 182 kind-0x5C records with
`0x400`.

The player-reachable kind-0x5C row-1 records are exactly columns `0xAA` and `0xAF`, both
`+0x52 = 0x01C2` — the `0x400` bit is clear. So the port's early return in `DrawGroundMarker`
(`Flags & 0x400` at `LevelSceneEnemyVisuals.cs:269`) stays and the placement row `base+0x18` is not
needed.

## Open

- Loader-stream root cause (SHOC reassembly, Csfx row restore, MisFile FILL gate): tracked in
  `docs/todo/314-spawn-table-shoc-reassembly-and-row-restore.md`.
- Run the lead-owned full Retail suite at the integrated delivery SHA and asset-free CI.
- Kai playtest / audible-visual verification remains unperformed; no visual or audible result is
  inferred from filtered tests.
