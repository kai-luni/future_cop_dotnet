Status: OPEN — pkg 1225 delivered (pkg/1225; task/1225-255b); the Open items below stay open.

## Problem

Residuals of delivered todos that were outside their acceptance. They stay open here.

### Periodic emitter draw path (from todo 180)

Todo 180 (kind-`0x5E` periodic particle emitter) was delivered by 49c01bd, 59c298a, eecf570,
b16e270 and closed in package 1214. Its draw-path gaps:

- Ordering table bucket quantization and inherited blend mode: point-tile keys now match retail's
  `(SZ3 - 0x100) & 0xFFFF` masking (`gDrawObjectPointTiles.c:226-232`), including the key wrap
  inside `SZ3` `[0x41, 0xFF]`, but `LevelScene.Render` still sorts a flat list rather than
  quantizing into a retail ordering table (`gSubmitRenderFrame.c:181-196, 207-249, 362`). The
  remaining structural difference is bucket grouping plus the reverse link order inside one
  bucket; see the sampled `## Implementation` item 1 measurements and limits.
- Projection: the tile path composes the identity object rotation with the pass view
  (`LevelSceneParticles.cs:231-307`); its unowned branch places each point with the pass view,
  while the flagged branch composes the owner block (`ScriptRender.Compose`, `ScriptRender.cs:74-84`).
  This corresponds to `func_80010820` + `func_8001006C` + `func_80010750` over the ported `gCamera`
  record whose eye is `e = -A^T T/16` (`LevelScene.cs:4552-4568`). It is not a separate viewer
  camera; no divergence was established.
- No shipped weapon reaches a `flags1A & 0x100` record. The disc's only such record (M4A1, bank 1,
  column `0x61`) is named by no weapon half: the census of `## Implementation` item 3 covers all
  644 shipped half definitions and every kind-`0x5E` column of the same mission. The
  `LevelWeapons` owner-block wiring is therefore pinned by
  `WeaponEffectSpawnCarriesTheShotBasisAndTheSyncFollowsTheLiveShot` at the shipped owned column
  `0x6E` with that record's shape installed there; the renderer half stays covered by the
  M4A1 tests. A shipped path that spawns column `0x61` with an owner would close the gap.
- Review of the reserved wiring in `LevelScene.cs` (`OnPeriodicEmitterSpawned`,
  `AdvancePeriodicEmitters`, `QueuePeriodicParticles`) and `LevelWeapons.cs`
  (`SyncPeriodicEmitters`), plus a personal playtest.

### Effect pool accounting (from todo 192)

Todo 192 (unsigned effect-pool guard) was delivered by d0c2cdd and closed in package 1214. The
guard comparison is faithful, but nothing in production writes `PrimPoolFreeSlots` /
`PacketPoolFreeSlots` (`src/FutureCop.Game/PeriodicParticleEmitter.cs:68`, `:71`, both default to
`int.MaxValue / 2`), so the wrapped unsigned admission is unreachable in production until a real
pool accounting path is wired. Item 1 of todo 192's Task — how `func_80044610` (the only caller of
`gGuardEffectPoolMessage`) drives the free count below the 50-slot margin — is established in
`## Implementation` item 5: the C has no free-slot word at all, the guard divides the live pool
cursor headroom, and no shipped effect load reaches the margin.

## Evidence

- C packet path: `gDrawObjectPointTiles.c:159-177` (packet choice by `flags8D`), `:173-177` (the
  `& 0x08` branch: delay slot `lui $t2, 0x6000` survives the taken branch, `lui $t2, 0x6200` is the
  fall-through, so `0x08` is the semi-transparent `0x62` tile and its absence the opaque `0x60`),
  `:184-201` (the two `gPacketCursor` advances), `:226-232` (the `SZ3 < 0x41` reject and the
  `(SZ3 - 0x100) & 0xFFFF` tag key), `:233-237` (the `0xE1` draw-mode word is written into the
  packet right before its tile), `:240-245` (cursor rollback by 0x1C/0x38).
- C ordering table: `gSubmitRenderFrame.c:137-140` (both pools walked backwards at 0x34 / 0x1C),
  `:146-179` (min/max over the 24-bit depth word, zero words skipped), `:181-188` (bucket shift
  `0x20 - clz((gNodeTableLength + max - 1 - min) / gNodeTableLength)`, default 1), `:190-196`
  (`count = ((max - min) >> shift) + 1`), `:198-205` (table = `gOrderingTableBuffers[gNodeTableIndex]`,
  mask `0xFF00FFFF`), `:207-227` (packet pool insert at `((depth - min) >> shift) + 1`, the new
  packet linked in front of the bucket head), `:229-249` (the same for the 0x34 prim pool), `:362`
  (`gDrawOTag(table + ((count + 1) << 2))`, i.e. walked from the deepest bucket downwards).
- C pool owners: `gAllocateRenderBuffers.c:73-76` (`gFrameBlockCount = arg0`, `gNodeCapacity = 0x400`,
  `gNodeTableLength = arg1`), `:86-101` (bounds `base + n * size - size`),
  `gInitializeMissionModule.c:198` (`func_8001B2C8(0x898, 0x400)` = 2200 prim slots, 1024 packet
  slots in mission), `gSubmitRenderFrame.c:383-398` (base/next/end reset once per submitted frame),
  `gGuardEffectPoolMessage.c:43-45` (the headroom divisions), `gHandlePeriodicEffect.c:64` (the guard
  is the first statement of every `func_80044610` message).
- C camera two-step: `gDrawObjectPointTiles.c:108-121` (translation = position minus the `gCamera`
  eye at `+0x7C`/`+0x80`/`+0x84`), `:149-157` (`func_80010820(gCamera + 0x28)`,
  `func_8001006C(translation, 1)`, `func_80010750(matrix)`), `:210-215` (`rtps` per node).
- Port: `LevelScene.Render` sorts the flat `_drawQueue` (`LevelScene.cs:5155`, `:5272-5291`, descending
  key, submission-order ties); `LevelSceneParticles.QueuePeriodicParticles` composes the owner block with
  the pass view (`LevelSceneParticles.cs:231-307`); `PeriodicParticleEmitter.OwnerBlock` / `UpdateOwnerBlock`
  keep the block current via `SpawnTableFactory.SpawnTypeAtOwner` and `LevelWeapons.SyncPeriodicEmitters`;
  `PointTileStyle` (`LevelSceneParticles.cs:121-127`) reproduces the `flags8D` choice;
  `DrawPointTile` (`LevelSceneParticles.cs:317-402`) applies an `0xE1` word before its tile and otherwise inherits
  `_gpuAbr`, which only `Tri` (`LevelScene.cs:5357-5467`, a texture-page word) and that word write.
  A flat face (`FlatFace`, `LevelScene.cs:6011-6055`) carries no texture-page word and leaves the
  mode alone, like retail's untextured `POLY_F3/F4` codes `0x20`/`0x28`
  (`gEmitFlatShadedPoly.c:38-45`), so the earlier reading that retail's flat packets "would set"
  the mode is wrong.
- Tests pinning the delivered state (all green at 79cb223, 67 cases in the filtered run):
  `PointTileOrderKeyMasksSz3Minus0x100To16Bits`,
  `PointTileAtSz30x80DrawsBefore0x200InBothSubmissionOrdersLikeRetail`,
  `BareFlags8D08TileBlendsWithTheModeOfThePrecedingPacket`,
  `ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone`,
  `ConftFrame120DeltaIsExactlyTheQueuedPointTiles`,
  `ShippedM4A1Column61RecordDrawsItsNodesAtTheOwnerBlockThroughTheFramePath`,
  `NodesRotateByTheOwnerBlockOnlyWithFlags1A0x100`,
  `OwnedSpawnWithoutAnOwnerBlockCullsOnTheOwnerPosition`,
  `WeaponEffectSpawnCarriesTheShotBasisAndTheSyncFollowsTheLiveShot`,
  `ConftReplaySpawnsShippedKind5EEmittersQueuesPointTilesAndRetiresThem`,
  `EveryShippedKind5ERecordSpawnsStepsAndRetiresThroughTheFactory`. Added by this todo:
  `ConftFrame120PointTilesAreAllOpaqueSoTheRetailBucketOrderCannotChangeThem`,
  `ShippedFlags1A0x100EmitterRecordIsTheM4A1Column61AndNoWeaponHalfNamesIt`. Added by package 1219:
  `MissionFrameStartHeadroomIs2199PrimAnd1023PacketSlots`,
  `EveryShippedKind5ERequestIsAdmittedAtTheRetailFrameStartHeadroom`,
  `ConftReplayNeverWritesTheFramePoolFreeSlots`.
- Guard window (package 1219): `gHandlePeriodicEffect.c:64` (the guard is the update-side first
  statement of every message), the cursor writers `gEmitFlatQuad.c:49`, `gEmitFlatQuadRect.c:57`,
  `gEmitTexturedQuadPacket.c:62`, `gEmitShadedPart.c:71`, `gEmitCellPolygon.c:212`,
  `gEmitScreenFadeBar.c:53`, `gEmitFontGlyphSprite.c:91`, `gEmitSolidTileRect.c:45`,
  `gEmitSplitScreenBlit.c:76`, `gDrawTargetMarker.c:133`, `gDrawOtherPlayerArrow.c:186`,
  `gDrawRadarBackgroundAndMarkers.c:150`, `gDrawObjectPointTiles.c:184-201, 240-245`, the
  allocator at `gAllocateRenderBuffers.c:93-95, 100-112` and the per-frame reset at
  `gSubmitRenderFrame.c:383-398`; the request of a burst from `gSetupParticleEmitter.c:123-145` and
  `gAllocPeriodicParticleEmitter.c:57-62`.
- Shipped census of the requests (package 1219, production `Allocate` + `OnMessage`): 431 kind-`0x5E`
  records, 90 `flags8D & 0x30`, max base period 310, max doubled period 620 (`M2C.MIS` bank 1 column
  `0xFF`), phase 0 everywhere, 0 of 431 refused at the 2199/1023 frame-start window and 0 verdicts
  differing from a fresh `PeriodicParticlePoolState`.
- Shipped census (todo 180's Done plus this todo): 431 kind-`0x5E` records, `flags8D`
  0x00/0x02/0x08/0x10/0x16/0x18/0x19/0x1A, none 0x20; one `flags1A & 0x100` record (M4A1 bank 1
  column `0x61`). Every shipped CONFT point tile is opaque (`flags8D` 0) with `SZ3 >= 0x100`,
  outside the `[0x41, 0xFF]` inversion window; the seven frame-120 digests, frame-0 and OVMP pinned.
- Pool guard: C `gGuardEffectPoolMessage.c:44-45` — the `/ 52 - 50` and `/ 4 / 7 - 50` headroom
  results are `u32`, compared `sltu` against the sign-extended `s16` request (asm `@leaf 8003C7B8`:
  `lh $v1,0xA($a2)` 0x8003C810, `srl $v0,$a3,4` 0x8003C818, `addiu $v0,$v0,-0x32` 0x8003C81C,
  `sltu` 0x8003C820; packet side `lh $v1,0x8($a2)` 0x8003C880 / `sltu` 0x8003C88C; host marker
  `tests/host/leaf_century_a_harness.c:411`). Port delivered by d0c2cdd:
  `PeriodicParticleEmitter.cs:675`, `:677` reinterpret `free - GuardMargin` as `uint` and
  sign-extend the request (`(uint)(int)Phase`, `(uint)(int)(short)Period`).
  `EffectPoolGuardTests` (37 cases green at 79cb223) pins the wrap admission
  (`MessageZeroAdmitsWhenTheMarginSubtractionWrapsNegative`,
  `OnMessageZeroBurstsWhenTheMarginSubtractionWrapsNegative`), the negative-request refusal
  (`MessageZeroRefusesANegativeRequest`) and the headroom boundary
  (`MessageZeroPinsTheUnsignedHeadroomBoundary`); the signed-compare mutation was red-proven at
  delivery (6 red) and restored byte-identically. The free-slot properties have no production
  writer: `git grep PrimPoolFreeSlots/PacketPoolFreeSlots -- src` finds only the declarations and
  the guard reads.

## Task

1. Establish from the C and the shipped scenes whether the flat-list sort produces a visible
   order or blend divergence against the retail ordering-table bucketing
   (`gSubmitRenderFrame.c:207-249, 362`). Only a demonstrated divergence justifies porting the
   bucket quantization; then the inherited blend mode of a bare `0x62` tile must follow the
   retail packet order, including the texture-page words of flat faces.
2. Compare the port-camera tile projection against the retail `gCamera` eye/rotation two-step
   (`func_80010820` + `func_8001006C` + `func_80010750`) on a captured retail frame before
   changing it; keep the port-camera placement unless a distinct divergence is demonstrated.
3. Find a shipped seam that spawns the M4A1 column-`0x61` record with an owner, or document with
   the census that none exists, so the `flags1A & 0x100` weapon wiring is exercised by shipped
   data rather than an installed shape.
4. Review the reserved wiring (`OnPeriodicEmitterSpawned`, `AdvancePeriodicEmitters`,
   `QueuePeriodicParticles`, `SyncPeriodicEmitters`); Kai's personal playtest of the emitter
   visuals is his bullet, not a worker's.
5. Establish how `func_80044610` drives the retail free count below the 50-slot margin: trace the
   retail pool owners (`gPrimPoolNext` D_8009F9F0 / `gPrimPoolEnd` D_8009FA28, `gPacketCursor`
   D_8009FA90 / `gPacketLimit` D_8009F9C0) and their writers in the C, and whether any shipped
   effect load reaches the margin.
6. Only if a shipped production path needs it, port the pool accounting that writes
   `PrimPoolFreeSlots` / `PacketPoolFreeSlots`; do not wire one just to reach the wrap.

## Acceptance

- Any order/projection change is proven against the C or a retail capture with a production-path
  regression (red without the change, green after restore and rebuild); the CONFT frame-0 /
  frame-120 and OVMP digests stay pinned, or are re-pinned with the exact delta attributed to the
  change. No assertion is weakened.
- The inherited blend mode of a bare `0x62` tile follows the retail packet order, or the remaining
  difference is measured and recorded as a labelled deviation.
- The `flags1A & 0x100` owner-block path is exercised by a shipped record through the production
  seam, or the absence of such a seam is documented with the census.
- The retail mechanism that drives the pool free count below the margin is documented with C
  file:line, or shown unreachable for shipped data.
- If pool accounting is ported: a production-path test drives the free slots below the margin and
  pins the wrapped admission through `OnMessage`; the existing `EffectPoolGuardTests` cases stay
  unchanged and green; a mutation reverting the accounting is red-proven and restored
  byte-identically.
- Full retail Assets suite green on the delivery SHA (0 failed, 0 skipped); asset-free CI green.

## Status (2026-12-20, package 1222 — owner-block producer/consumer verdict)

Re-verified docs-only at base `4a190bb1b1a9cc3c43110d746c24c04f0d130178`, branch
`task/1222-255` (package 1222). No `src/` or `tests/` change and no mutation was made, so no
sha256 witness pair applies. With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`
and `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, the test-project build exited 0
(27 warnings, 0 errors). Separate `--no-build -m:1 --filter FullyQualifiedName~<class>` runs:

| Class | Exit | Failed | Passed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| `PeriodicParticleEmitterTests` | 0 | 0 | 71 | 0 |
| `EffectPoolGuardTests` | 0 | 0 | 37 | 0 |
| `LevelSceneRasterGoldenTests` | 0 | 0 | 39 | 0 |

The owner-block Open item is answered by the producer/consumer verdict in `## Implementation`
(package 1222 paragraph): the `func_8003D9F8` call at `gSpawnEmitterParticles.c:130-131` is
provably dead for spawn placement (asm-confirmed), so the port models no missing resolved
transform; against the actual producer (`gBuildNodePlacement` → `self->mat34`) the port's
representation matches the consumer structure with one named collapse (two retail position
words into one synced value, identity-only basis) that no shipped emitter owner is proven to
exercise. No divergence is proven, so no production change, no new test file and no new todo
file were made; the narrowed residual stays in `## Open`. Citations re-pinned at this base:
`SortDrawQueue` call `LevelScene.cs:5155`, method `:5272-5291` (was `:5174`, `:5291-5313`);
`Tri` `:5357-5467` (was `:5376-5486`); `FlatFace` `:6011-6055` (was `:6030-6074`); camera eye
`e = -A^T T/16` `:4552-4568` (was `:4572-4588`); emitter matrix init
`PeriodicParticleEmitter.cs:505-509` within `InitSpawnMotionState` `:500-524`. Exact as cited:
`ScriptRender.Compose` `src/FutureCop.Render/ScriptRender.cs:74-84`, `QueuePeriodicParticles`
`LevelSceneParticles.cs:231-307` (flagged draw branch `:249-263`, unflagged placement
`:275-277`), `DrawPointTile` `:317-402`, `PointTileStyle` `:121`, `UpdateOwnerPosition`
`PeriodicParticleEmitter.cs:580-591`, spawn offsets `:890-900`, `LevelWeapons.cs:1964, 1978`,
`GuardMargin` `:59`, free-slot words `:68`, `:71`, guard reads `:675`, `:677`. The full
unfiltered suite was deliberately not run here; the lead owns it at the integrated head.

## Status (2026-12-20)

Re-verified docs-only at base `87727b4efbb3f2eccd36a5d46d38321bb657c2e1`, branch
`task/1220-255` (package 1220). With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`
and `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, the test-project build exited 0
(27 warnings, 0 errors). Separate `--no-build -m:1 --filter FullyQualifiedName~<class>` runs:

| Class | Exit | Failed | Passed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| `PeriodicParticleEmitterTests` | 0 | 0 | 71 | 0 |
| `EffectPoolGuardTests` | 0 | 0 | 37 | 0 |
| `LevelSceneRasterGoldenTests` | 0 | 0 | 39 | 0 |

Witness: changed `GuardMargin` 50 to 51 (`PeriodicParticleEmitter.cs:59`) and rebuilt
`--no-incremental -m:1` (exit 0). Separate filtered runs: `EffectPoolGuardTests` exit 1,
12 failed / 25 passed / 0 skipped; `PeriodicParticleEmitterTests` exit 1, 1 failed / 70 passed /
0 skipped. The guard failures were `OnMessageZeroBurstsOnlyWhenTheGuardAdmits`,
`MessageZeroRefusesWhenEitherPoolLacksTheRequestedSlots`,
`MessageZeroChecksThePrimitiveAndPacketPoolsIndependently`, `MessageZeroMirrorsUnk16IntoUnk0C`,
`MessageZeroPinsTheUnsignedHeadroomBoundary`, `MessageZeroFillsTheDefinitionDerivedWordsAtTheGuardBoundary`
and `GuardReservesFiftyFreeSlotsOfEachPool` (theories account for 12 cases). The periodic failure was
`MissionFrameStartHeadroomIs2199PrimAnd1023PacketSlots`. Restored with `git checkout --`, sha256 before
and after both `59f0be86e107200f968b32cf976051304edb941b4e774f707aa4cc5ddf09f427`, forced the same
non-incremental rebuild (exit 0), then re-ran the two filters green: guard 0 / 37 / 0 and periodic
0 / 71 / 0 (failed / passed / skipped), both exit 0.

At the same base, detailed single-test filtered re-runs (each exit 0, 1 passed / 0 failed / 0 skipped)
reported 431 records and 644 weapon halves, 182 seam halves, with only M4A1 bank 1 column `0x61`
flagged; the 431-request guard census reported 90 doubled, maximum 620, zero refused and zero differing
verdicts. CONFT frame 120 reported 28 emitters and both untouched free-slot words `1073741823`.
These are observations of the named tests, not a full gameplay or packet-stream census.

The older implementation narrative has three stale claims. A detailed re-run of
`ConftFrame120PointTilesAreAllOpaqueSoTheRetailBucketOrderCannotChangeThem` exited 0 (1 passed,
0 failed, 0 skipped) and printed 66 tiles, 65 distinct keys, one tie pair `0x17A1`; it supersedes
the prior frame-120 count of three tie pairs. Frame counter advancement is now
`LevelScene.cs:2045-2050`, called at `:1728` and `:3455`, not in
`AdvancePeriodicEmitters` (`LevelSceneParticles.cs:62-87`). Also the emitter matrix translation is
initialized to zero (`PeriodicParticleEmitter.cs:500-524`), but `UpdateOwnerPosition`
(`:580-591`) writes it to the owner world position, called for live shot and near-player sync
(`LevelWeapons.cs:1950-2005`); particle offsets subtract `PosX/Y/Z` (`PeriodicParticleEmitter.cs:890-900`).
Thus the old claim that no writer sets those matrix words is superseded; the effect of the representation
on spawn-time composition remains a residual, not a proven divergence. The filtered tests do not replace
retail-frame capture, personal visual playtest, full Retail on the delivery SHA, or asset-free CI. The
full unfiltered suite was deliberately not run here; the lead owns it at the integrated head.

## Status (2026-12-18)

Re-verified at base 57aec567601781c6632155bc98def38c4e918e5c (branch `task/1222-255v`, package 1222),
docs-only; no `src/` or `tests/` change committed. Filtered runs in `tests/FutureCop.Assets.Tests`
(`FC_REQUIRE_RETAIL=1` against `build/disc/files`), each exit 0:
`PeriodicParticleEmitterTests` 71 passed / 0 failed / 0 skipped; `EffectPoolGuardTests` 37 / 0 / 0;
`LevelSceneRasterGoldenTests` 39 / 0 / 0 (holds
`ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone`); combined
`PeriodicParticleEmitterTests|EffectPoolGuardTests` 108 passed. The older counts quoted below
("67 cases" in `## Evidence`, "106 cases" in `## Implementation`) are stale — the classes grew in
later packages; the measured counts at this base are the ones above.

Witness mutation, the one `## Implementation` quotes: `GuardMargin` 50 → 51 at
`src/FutureCop.Game/PeriodicParticleEmitter.cs:59`. sha256 before
`59f0be86e107200f968b32cf976051304edb941b4e774f707aa4cc5ddf09f427`; forced `--no-incremental`
rebuild, combined filtered run red: 13 failed / 95 passed / 0 skipped, exit 1 — the 12
`EffectPoolGuardTests` cases plus `MissionFrameStartHeadroomIs2199PrimAnd1023PacketSlots`, exactly
the claimed 13. Restored with `git checkout`; sha256 after identical
(`59f0be86e107200f968b32cf976051304edb941b4e774f707aa4cc5ddf09f427`); `touch` + forced
`--no-incremental` rebuild; green rerun 108 passed / 0 failed / 0 skipped, exit 0. Worktree clean at
commit time.

Citations re-pinned at this base (the files grew since package 1219; the code they name is
unchanged in kind): `PeriodicParticleEmitter.cs:59` (`GuardMargin`), `:68`, `:71`, `:675`, `:677`
are exact; the flat-list sort is now `LevelScene.cs:5286-5308` (was 4588-4592);
`SyncPeriodicEmitters` `LevelWeapons.cs:1950` (was 1603-1666); `QueuePeriodicParticles`
`LevelSceneParticles.cs:231` (was 218-296); `DrawPointTile` `:317` (was 305-320); `PointTileStyle`
`:121` (was 118-126); `Tri` `LevelScene.cs:5376` (was 4657-4662); `FlatFace` `:6030` (was
5250-5263); `ScriptRender.Compose` `ScriptRender.cs:74` (was 68-108); the camera eye
`e = -A^T T/16` `LevelScene.cs:4571-4588` (was 4044-4061). Every cited test method still exists in
the cited class. The delivery stands at this base: no order/projection divergence demonstrated, no
ordering-table, projection or pool-accounting code ported; the settlements of items 1, 2, 3, 5 and
the item-4 review are unchanged in substance. Unverified claims are unchanged: no retail-frame
pixel comparison (no emulator or capture harness in this checkout) and no playtest was run here.

## Status

Investigation resolution (package 1216, no production change): items 1, 2, 3, 5 are settled with the
C and shipped-data evidence under `## Implementation`, two measurement pins were added, and item 4's
review found no defect. No divergence was demonstrated, so no ordering-table, projection or pool
accounting code was ported (item 6 not taken). Open: Kai's playtest of the emitter visuals
(`tools/FcMainMenu`, map "Conft" — the muzzle and impact emitters must show as small square
particles that fade out), and the retail-capture comparison of item 2.

Item 5 re-verified in package 1219 with the retail pool geometry and a shipped census (three
measurement pins added, `src/` unchanged apart from one corrected port comment): the guard always
sees the frame-start window of both pools (2199 prim / 1023 packet slots), so a message-0 burst may
request at most 2149 / 973 slots and the wrap needs fewer than 50 free slots — a state no shipped
frame reaches and no update-side code can leave behind, because only draw commands move the cursors
and the submitter resets them after every frame. The largest shipped request is 620, so the port's
unwritten placeholder is indistinguishable from the retail headroom for every shipped record, and no
production path needs the accounting (item 6 retaken and again not implemented).

## Implementation

Package 1216 (base `641a717`, branch `task/1216-255`). Nothing in `src/` changed; only the two
measurement tests below were added to `tests/FutureCop.Assets.Tests/PeriodicParticleEmitterTests.cs`.

**Item 1 — flat sort vs the retail ordering table: no demonstrated divergence, deviation labelled.**
The retail depth field of a point tile is exactly the port's order key: `gDrawObjectPointTiles.c:226-232`
rejects `SZ3 < 0x41` and writes `0x03000000 | ((SZ3 - 0x100) & 0xFFFF)`, and `gSubmitRenderFrame.c:151-153,
169-171` read the depth as `word & 0xFFFFFF`, i.e. the same 16-bit key for a `TILE` packet. The port
sorts by descending key with submission-order ties (`LevelScene.cs:5291-5313`), but bucket quantization
can group unequal keys and need not preserve that order. What is not ported is (a) the per-frame
bucket quantization `((depth - min) >> shift) + 1`
with `shift` from the frame-wide 24-bit span and `gNodeTableLength` buckets (`gSubmitRenderFrame.c:181-196`)
and (b) the reverse link order inside one bucket (`:207-227`, `:229-249`: the new packet is drawn before
the bucket head it was linked to, so equal depths draw in reverse submission order). Measured on the
shipped CONFT frame 120 through the production replay (`Replay` + `LevelScene.Render`): 66 point tiles,
all `flags8D` 0 — the opaque `0x60` packet of `:173-177` — none semi-transparent, all `Abr` 0, so no tile
of the frame inherits a blend mode; at base 87727b4 65 of the 66 keys
are distinct and the single equal-key pair (`0x17A1`) lands on distinct 1x1 pixels, so its tie-break
reversal moves no pixel either. Pinned by
`ConftFrame120PointTilesAreAllOpaqueSoTheRetailBucketOrderCannotChangeThem`. The bare-`0x62` inheritance
mechanism itself is already faithful and stays pinned by
`BareFlags8D08TileBlendsWithTheModeOfThePrecedingPacket` through an installed `flags8D` 0x08/0x10
alternation, because no shipped CONFT tile is a `0x62`. Flat faces need no texture-page word: retail's
untextured codes carry none either (`gEmitFlatShadedPoly.c:38-45`, port `FlatFace`, `LevelScene.cs:6011-6055`),
so leaving `_gpuAbr` alone is the faithful behaviour, not a gap. Labelled deviation: bucket grouping and
in-bucket reversal are not ported. The sample rules out inherited blend for these tiles and a pixel change
from reversal of their equal-key pair, but it does not compare the full bucketed packet stream or rule out
order changes among distinct keys or other primitives; modelling that needs both pools and every primitive
kind of the frame.

**Item 2 — projection: the port already is the retail two-step; no retail capture to differ against.**
Retail translates the placement by the `gCamera` eye (`+0x7C`/`+0x80`/`+0x84`, `gDrawObjectPointTiles.c:108-121,
:149-153`), loads the camera rotation `gCamera + 0x28` (`func_80010820`, `:150`), rotates the translation
into view space (`func_8001006C(…, 1)`, `:155-156`), uploads rotation + translation (`func_80010750`, `:157-158`)
and projects each node with `rtps` (`:210-215`). The port does the same with the identity object rotation:
`ScriptRender.Compose(identity, view)` is `func_8001006C` (`ScriptRender.cs:74-84`), the composed matrix
goes through `Gte.Rtps` (`LevelSceneParticles.cs:156-164`) with the pass `OFX`/`OFY` and the `sx < 0x140`,
`sy < 0xF0`, `SZ3 >= 0x41` gate (`gDrawObjectPointTiles.c:216-227`), and the `view` matrix is the ported
`gCamera` record — rotation from the chase camera's yaw/elevation (`LevelScene.cs:4319-4337`,
`ViewTransform.cs:21-50`) with the eye `e = -A^T T/16` (`LevelScene.cs:4572-4588`), the
`gComputeCameraEye` relation. The premise "port viewer camera, not retail `gCamera`" is therefore stale.
Unverified: a pixel comparison against a captured retail frame; this checkout has no emulator or capture
harness, so item 2's "captured retail frame" check could not be run and no evidence contradicts the
current placement.

**Item 3 — no shipped seam spawns the `flags1A & 0x100` record.** Census over every shipped `*.MIS`
(`ShippedFlags1A0x100EmitterRecordIsTheM4A1Column61AndNoWeaponHalfNamesIt`): 431 kind-`0x5E` records,
exactly one with `flags32 & 0x100` — `M4A1.MIS` bank 1 column `0x61` (`flags32 = 0x0100`). Of the 644
shipped weapon-half definitions (`WeaponCatalog.LoadRegistry` halves plus `WeaponCatalog.Load` shots) the
columns that resolve to a kind-`0x5E` record of their own mission are `0x15, 0x1B, 0x20, 0x2D, 0x35, 0x8E,
0x9E` (182 halves); `0x61` is named by no half's `def + 0x1B` (`SecondaryColumn`) and no half's
`def + 0x1A` (`ObjWord0E`, the beam impact column of `gBeamPartUpdate.c:424-429`, `LevelWeapons.cs:1687-1692`).
So the shipped owner seam is real but never carries the `0x100` bit, and the owner-block branch stays
pinned by the installed shape of `WeaponEffectSpawnCarriesTheShotBasisAndTheSyncFollowsTheLiveShot`.

**Item 4 — review of the reserved wiring: no defect found.** `OnPeriodicEmitterSpawned` is
`RegisterPeriodicEmitter` (`LevelScene.cs:193`, `LevelSceneParticles.cs:54-60`); an emitter registered while
`_inEntityWorldTick` is set is held in `_pendingPeriodicEmitters`, skipped by the step loop of the same tick
and released by the `finally` of `RunEntityWorldTick` (`LevelScene.cs:3728-3733`), which matches
`gRunEntityWorldTick.c:103-112` (step the active list, then admit the pending spawns).
`AdvancePeriodicEmitters` (`LevelSceneParticles.cs:62-87`) runs
`SyncPeriodicEmitters(dt, advanceStandalone: false, Map)` before the steps so the owner block is refreshed
from the live shot, drops the emitters whose `AdvanceFrame` returns false, and re-synchronizes with step 0
afterwards (idempotent: it re-reads the same shot state and cannot double-age an effect). The frame
counter is advanced separately at frame start (`LevelScene.cs:1728, 2045-2050, 3455`), not in this method.
`QueuePeriodicParticles` (`LevelSceneParticles.cs:231-307`) is draw-only and per-frame
(`LastPointTiles.Clear()`, the `Flags0F & 8` skip, the `0x1FFFF` block cull, `PointTileStyle`,
`PointTileOrderKey`). `SyncPeriodicEmitters` (`LevelWeapons.cs:1950-2005`) follows the anchored shot,
retires it when the shot dies, follows the arm muzzle for the near-player attachments and drops
retired/freed entries. The pending set is only cleared wholesale, which is the intended whole-tick
deferral. The visual playtest stays Kai's bullet.

**Item 5 — the retail free count is live cursor headroom, not an accounting word.** `func_80044610`
guards every message first (`gHandlePeriodicEffect.c:64`). `gGuardEffectPoolMessage.c:43-45` divides the
cursors themselves: `(gPrimPoolEnd - gPrimPoolNext) / 52 - 50` against `obj + 0x0A` and
`(gPacketLimit - gPacketCursor) / 4 / 7 - 50` against `obj + 0x08`, both results `u32`. The cursors are the
only accounting: `gAllocateRenderBuffers.c:73-76` takes the block counts (`gFrameBlockCount = arg0`,
`gNodeCapacity = 0x400`, `gNodeTableLength = arg1`) and sets the end bounds at `:86-101`;
`gInitializeMissionModule.c:198` calls `func_8001B2C8(0x898, 0x400)`, so a mission frame starts with 2199
free prim blocks (0x34 bytes) and 1023 free packet blocks (0x1C bytes); `gSubmitRenderFrame.c:383-398`
resets base/next/end once per submitted frame; every emitter advances a cursor per allocation
(`gDrawObjectPointTiles.c:184-201`, `gEmitFlatShadedPoly.c`, `gEmitFontGlyphSprite.c:87-91`, …). The
margin is therefore reached only by a frame that allocates 2150+ prim blocks or 974+ packet blocks before
the guard call, and once fewer than 50 slots remain the subtraction wraps to a huge `u32` and the guard
admits — the comparison the port already has. For shipped data the port cannot measure the retail cursor
load (it models no packet pool); its own painter's pass queues 543 primitives for CONFT frame 120, so the
shipped effect load is far from the 50-slot margin of a 2199/1023-slot pool.

**Item 6 — not taken.** No shipped production path needs the accounting: `git grep
PrimPoolFreeSlots/PacketPoolFreeSlots -- src` still finds only the declarations
(`PeriodicParticleEmitter.cs:68`, `:71`) and the two guard reads (`:675`, `:677`), so the wrapped admission
stays a test-only path and `EffectPoolGuardTests` is unchanged.

Package 1219 (base `851de50`, branch `task/1219-255`). `src/` unchanged except the corrected
`LevelSceneParticles.cs:219-229` comment; three measurement pins added to
`tests/FutureCop.Assets.Tests/PeriodicParticleEmitterTests.cs`.

**Item 5 re-verified — the guard window is the frame-start pool, and shipped data cannot reach the
margin.** The guard is the first statement of every `func_80044610` message
(`gHandlePeriodicEffect.c:64`) and that handler is an update handler, run from the entity tick (port:
`AdvancePeriodicEmitters` call at `LevelScene.cs:3650`), not from a draw pass. Every writer of the two
cursors is a draw-side command — `gPrimPoolNext`: `gEmitFlatQuad.c:49`, `gEmitFlatQuadRect.c:57`,
`gEmitTexturedQuadPacket.c:62`, `gEmitShadedPart.c:71`, `gEmitCellPolygon.c:212`; `gPacketCursor`:
`gEmitScreenFadeBar.c:53`, `gEmitFontGlyphSprite.c:91`, `gEmitSolidTileRect.c:45`,
`gEmitSplitScreenBlit.c:76`, `gDrawTargetMarker.c:133`, `gDrawOtherPlayerArrow.c:186`,
`gDrawRadarBackgroundAndMarkers.c:150`, `gDrawObjectPointTiles.c:184-201` (two `+0x1C` per tile, the
`0x1C`/`0x38` rollbacks at `:240-245`) — beside the allocator (`gAllocateRenderBuffers.c:93-95`) and
the per-frame reset (`gSubmitRenderFrame.c:383-398`). At the moment the guard divides, both cursors
therefore stand at the window `gAllocateRenderBuffers` installed: mission `func_8001B2C8(0x898, 0x400)`
(`gInitializeMissionModule.c:198`) gives `(0x898 - 1) * 0x34 / 52 = 2199` prim and
`(0x400 - 1) * 0x1C / 4 / 7 = 1023` packet slots, so one message-0 burst may request at most 2149 /
973 and the 50-slot subtraction wraps only when fewer than 50 slots are free, i.e. after 2150 / 974
live allocations in the same frame before the guard. Pinned by
`MissionFrameStartHeadroomIs2199PrimAnd1023PacketSlots`.

Shipped census through the production path (`PeriodicParticleEmitter.Allocate` +
`OnMessage(0, …)`, `EveryShippedKind5ERequestIsAdmittedAtTheRetailFrameStartHeadroom`): 431
kind-`0x5E` records, 90 of them `flags8D & 0x30` (period doubled, `gAllocPeriodicParticleEmitter.c:57-62`),
largest clamped base period 310 and largest doubled period 620 (`M2C.MIS` bank 1 column `0xFF`), phase
0 on every record (`gHandlePeriodicEffect.c:80-81`). Against the retail window 0 of 431 bursts are
refused and 0 verdicts differ from a fresh `PeriodicParticlePoolState` (the unwritten
`int.MaxValue / 2` placeholder), so the placeholder is observationally equivalent for shipped data and
no shipped call can reach the margin. `ConftReplayNeverWritesTheFramePoolFreeSlots` pins the other
half on the shipped CONFT frame 120: after 28 live emitters have been registered, stepped and drawn,
both words still equal a fresh state's, i.e. nothing in production writes them.

**Item 6 retaken and again not taken — the wrap is test-only in retail too.** Carrying the headroom on
the production path would mean modelling the two packet pools of `gAllocateRenderBuffers.c:78-112` and
every draw command of the frame that moves their cursors for every primitive kind; the port keeps no
packet stream at all (`git grep PacketCursor|PrimPoolNext|PacketLimit|PrimPoolEnd|FrameBlockCount|
NodeCapacity -- src` finds only a documentation mention, `RadarMarkers.cs:350`). A count wired without
that stream would be invented, and Task item 6 forbids wiring one just to reach the wrap: with the
frame-start window of a 2199/1023-slot pool the wrap is unreachable for shipped data in retail as well,
not merely in the port. The port comment that called `func_8003D9F8` "not decompiled in the reference"
was wrong — the function is registered as `gResolveNodeTransform.c:51-101` — and now names the C and
the one term that keeps the port's draw-time composition equivalent (see `## Open`).

**Items 1, 2, 4 re-checked at this base, reasons unchanged.** The ordering-table deviation still needs
"the whole packet stream of a frame", now backed by the same grep above; the item-2 pixel comparison
still has no emulator or capture harness in this checkout; the item-4 review found no new defect in
`OnPeriodicEmitterSpawned` / `AdvancePeriodicEmitters` / `QueuePeriodicParticles` /
`SyncPeriodicEmitters`. `EffectPoolGuardTests` (37 cases) is unchanged and green.

Mutation proof of the three pins, each restored byte-identically and rebuilt before the green re-run
(filtered run `PeriodicParticleEmitterTests|EffectPoolGuardTests`, 106 cases green at the restored
tree): `GuardMargin` 50 → 51 reddens 13 (`MissionFrameStartHeadroomIs2199PrimAnd1023PacketSlots`
among them, plus 12 `EffectPoolGuardTests` cases; `sha256sum` back to `59f0be8…`); the guard's packet
test `- GuardMargin` → `- 700` reddens 9 (`EveryShippedKind5ERequestIsAdmittedAtTheRetailFrameStartHeadroom`
among them, 8 of them guard cases) and is restored to the same sha; a
`pool.PrimPoolFreeSlots = 2199;` writer added to `AdvancePeriodicEmitters` reddens exactly 1
(`ConftReplayNeverWritesTheFramePoolFreeSlots`), and `LevelSceneParticles.cs` returns to
`20aa73e…`.

Package 1222 (base `4a190bb1`, branch `task/1222-255`) — owner-block producer/consumer
verdict, docs-only. The Open question was whether the port's owner-block representation
matches retail `func_8003D9F8` (`gResolveNodeTransform.c:51-101`) and the
`gSpawnEmitterParticles.c:130-131` call. Both sides were read and the C side was confirmed
against the disc asm (`build/us/main_extra.s` in the evidence repo).

**Retail producer.** The block consumed at spawn is `self->mat34`, and its writer is not
`func_8003D9F8`: `func_80044610` message 1 calls `gBuildNodePlacement(obj->unk20, 0,
obj->parent, 0, &obj->unk34, &obj->unk12, &obj->unk0e)` (`gHandlePeriodicEffect.c:84`), and
`&obj->unk34` is `obj+0x34` = `&self->mat34` in the `gSpawnEmitterParticles.c` Ent layout;
`gBuildNodePlacement` writes the 12-word block there (nine-word basis `out[0..8]`, world
position `out[9..11]` — its Environment path: position from the parent through `func_8003D0F0`
plus an optional `func_800188D0` offset and the parent translation, basis from the parent
rows, a built rotation, or `gIdentityMatrix`). Message 0 (`gHandlePeriodicEffect.c:72-79`)
copies the parent node position into `obj->pos` (`+0x28..+0x30` = `self->unk28/2C/30`) and
leaves `mat34` untouched; `gSetupParticleEmitter.c` writes no `+0x34` word (its only matrix
use is a local for `unk76/78/7A`, `:185-188`).

**Resolver.** `func_8003D9F8` only reads `arg5` (= `&self->mat34` at the
`gSpawnEmitterParticles.c:130-131` call) and writes the shared scratch at `D_800A10B4`; it
returns the scratch block only when `flags & 0x100` with a parent (`gResolveNodeTransform.c:58`,
`:77` primary; `:79`, `:98` secondary) and returns `arg5` unchanged otherwise (`:100`). Asm
(`func_8003D9F8`, `0x8003D9F8-0x8003DB68`): every store targets `D_800A10B4`; the flag-clear
exit (`.L8003DB44`) and both no-parent exits load `v0 = s1` (`arg5`).

**Consumer.** `gSpawnEmitterParticles.c:234-246` branches on the same `flags1A & 0x100` bit:
the flagged branch (`:234-239`) rotates the node triples by `&self->mat34` and adds
`self->mat34.x/y/z >> 4`; the unflagged branch (`:240-246`) rotates by `mat` and adds
`(mat->x - self->unk28) >> 4` — and `mat == &self->mat34` in that branch, because the resolver
diverges only under flag `0x100`. Asm (`func_80042AF4`, `0x80043088-0x80043170`): the flagged
fall-through sets `s0 = s2 + 0x34` in the `beqz` delay slot (`0x80043098`) and reads the
translation from `0x58/0x5C/0x60($s2)` (= `mat34.x/y/z`); the unflagged `.L80043104` passes
`s5` — the resolver's return captured at `0x80042B70` — to `func_8001B148`. Verdict: the
resolved node transform returned at `:130-131` is never applied to a spawned node in
`func_80042AF4`; the call is dead for spawn placement and the effective spawn transform is
always `self->mat34`. The resolver's scratch result matters only to its other callers (the
scene-node walkers). The draw side re-reads the block every draw under `flags1A & 0x100`
through `func_8003D9C4` (`gGetObjectTransform`): asm `func_80044260` calls it and reads
`0x24/0x28/0x2C($s0)` for the `0x1FFFF` cull and the camera-relative translation;
`gGetObjectTransform.c` returns the owner's block through the `+0x1C` chain when an owner
exists, else the object's own `+0x34` block.

**Port.** `Matrix` is initialized to identity with zero position
(`PeriodicParticleEmitter.cs:505-509`, `InitSpawnMotionState` `:500-524`); the only writers of
`Matrix[9..11]` are `SpawnTableFactory.cs:400-402` (the spawn position, the same value as
`WorldPosition` at `:399`) and `UpdateOwnerPosition` `:585-587` (the owner position, the same
value as `PosX/Y/Z` at `:582-584`); `Matrix[0..8]` has no writer after init. The invariant
`Matrix[9..11] == (PosX, PosY, PosZ)` therefore holds on every production path, so the spawn
consumer `RotateShortTriple(Matrix, n)` (`:890`) is an identity no-op and the translation term
(`:898-900`) is identically zero; placement is deferred to the draw, which composes
`OwnerBlock` under `Flags1A & 0x100` (`LevelSceneParticles.cs:249-263`) — structurally the
retail draw consumer — and places unflagged nodes at `PosX/Y/Z + offset<<4` (`:275-277`).

**Verdict.** Match in structure, one named collapse, no proven divergence. Against the actual
producer (`gBuildNodePlacement` → `mat34`) the port keeps the consumer algebra (offsets
expressed inside the block, draw composes the block) but collapses retail's two position words
— `mat34.x/y/z` (message 1) and `unk28/2C/30` (message 0) — into one continuously synced
value, and never models a non-identity `mat34` basis; the port comment at
`PeriodicParticleEmitter.cs:892-897` already labels the `gBuildNodePlacement` placement offset
as not modelled. No shipped emitter owner is proven to exercise a differing case: the only
`flags1A & 0x100` record (M4A1 bank 1 column `0x61`) is named by no weapon half (item 3
census), and the owned columns take the unflagged branch, where the retail term
`(mat34.x - unk28) >> 4` cannot be evaluated without `func_8003D0F0`
(`gResolveModelEffectPoint`), which is not decompiled in the reference (only attempt answers
under `build/us/fcq`). So no `src/` change, no new test file, no new todo file; the residual
stays open in narrowed form in `## Open`.

## Open

Open items at base 5cc369d (see `## Status (2026-12-21, base 5cc369d, task/1225-255b)` below for
what attempt 2 landed and the measured numbers):

- Labelled deviation: the ordering-table bucket grouping and the in-bucket reverse link order stay
  unported; modelling them needs the whole packet stream of a frame (both pools, all primitive
  kinds), which the port does not keep. Every tile in the sampled CONFT frame 120 is opaque and
  outside the `[0x41, 0xFF]` inversion window, and the one equal-key pair (key `0x10E2` since
  todo 255b) sits on distinct pixels, so its tie reversal moves no pixel; this does not rule out a
  change from quantizing distinct keys into the same bucket or changing order relative to other
  primitives. Opacity and the tie measurement are pinned by
  `ConftFrame120PointTilesAreAllOpaqueSoTheRetailBucketOrderCannotChangeThem`; its name is not
  evidence for the full quantized ordering. The earlier broad invisibility claim is superseded.
- Owner-block residual, narrowed by todo 255b attempt 2 (the no-holder placement basis is now
  ported; see the status block below). What remains unported or unproven:
  - The holder path of `gBuildNodePlacement` (`gBuildNodePlacement.c:263-298`) and
    `gResolveModelEffectPoint` (func_8003D0F0, `gResolveModelEffectPoint.c:65-95`, not decompiled
    in the reference). No ported call site takes it: the opted-in `LevelWeapons` paths are the
    no-holder ones, and `AttachPartEffect` passes an arm basis with `local.flag = 0xC`.
  - The periodic emitter's own `Unk0E` (+0x0E) and `Unk12` (+0x12) words are parsed but have no
    readers anywhere in `src/` (grep-verified; the `.Unk12` hits in `LevelScene.cs:6511` and
    `BeamGeometry.cs:1648` are `Kind59GlowActor` glow nodes, a different object).
  - The flagged-no-holder draw still uses `Matrix` instead of the anchor `+0x04` block; unreachable
    in shipped data (the only `flags1A & 0x100` record, M4A1 bank 0 column `0x61`, is named by no
    weapon half).
  - RNG-stream caveat: the two negative-angle records (LAX2 bank 0 column `0xF1`, M2C bank 0 column
    `0xFF`) take the `BuildPlacementOffset` negative arm, whose retail draw order against the
    primary stream is not pinned by a shipped replay.
  - Pre-existing, noted not fixed: `SpawnTableFactory.RawNodeWidth` reads `S16` at payload `+0x50`
    for kind `0x5E` where the reference asm shows `lbu 0x50` (unsigned byte).
- The pool wrap is reachable only through tests, and in retail data it is unreachable too: the guard
  divides the frame-start window of the two pools (2199 prim / 1023 packet slots), so the wrap needs
  fewer than 50 free slots at an update-time guard call, i.e. 2150 prim / 974 packet live allocations
  before it; the largest shipped request is 620. Porting item 5 would mean porting the two packet
  pools of `gAllocateRenderBuffers.c:78-112` and the whole per-frame packet stream, not a counter,
  and would change no shipped behaviour. Re-pinned green at this base by
  `MissionFrameStartHeadroomIs2199PrimAnd1023PacketSlots`,
  `EveryShippedKind5ERequestIsAdmittedAtTheRetailFrameStartHeadroom` and
  `ConftReplayNeverWritesTheFramePoolFreeSlots`.
- Unverified: the item 2 pixel comparison against a captured retail frame (no emulator or capture
  harness in this checkout); no audible or visual claim was observed in this re-verification.
- Kai's playtest of the emitter visuals in `tools/FcMainMenu` (map "Conft" — the muzzle and impact
  emitters must show as small square particles that fade out) remains his bullet; not run here.
- Full Retail Assets suite on the delivery SHA and asset-free CI remain pending; these filtered
  runs are not a substitute. The lead runs the full suite at the integrated head.

## Status (2026-12-21, base 5cc369d, task/1225-255b)

Attempt 2 of the owner-block placement basis port (attempt 1 evidence, read-only:
`/home/kai-luni/.hermes/cache/scratch/pkg1225/census255/`). Root cause: the port kept
`Matrix[0..8]` identity forever and collapsed retail's two position words — `mat34.x/y/z` from
`gBuildNodePlacement` on message 1 vs `obj->pos +0x28..+0x30` from message 0 — into one synced
value. Retail `gBuildNodePlacement` (func_8003DB70) writes a non-identity basis for the CONFT
laser impact record (bank 1 column `0x15`: flags32 `0x0406`, v48 `0x800` @ +0x48, v4A `0` @ +0x4A,
rot_a scale `0` @ +0x1C, id `0xFF` @ +0x1E), namely
`[-65536,0,0, 0,0,-65536, 0,-65536,0]` = `gBuildRotationMatrix(0x800, 0x400, 0)`
(`MechWalker.RotationMatrix` = func_800188D0, verified against the same triple).

What landed:

- `src/FutureCop.Game/PeriodicParticleEmitter.cs`: `Kind` (payload +0x04) and the rot_a words
  `Unk18/Unk1A/Unk1C` parsed into `PeriodicEmitterDefinition`; new
  `PeriodicPlacementAnchor(int[] Basis, int X, int Y, int Z)` record and `PlacementAnchor`
  property; `OnMessage(0)` writes `PosX/Y/Z` from the anchor (`gHandlePeriodicEffect.c:72-79`);
  `OnMessage(1)` resolves the node placement (`:84`); the `SpawnParticles` consumer branches:
  flagged + anchor → `n.X4 += Matrix[9] >> 4` (`gSpawnEmitterParticles.c:234-239`), else
  `(Matrix[9] - PosX) >> 4` (`:240-246`).
- `src/FutureCop.Game/SpawnTableFactory.cs`: `BuildNodePlacementBlock` (no-holder path of
  `gBuildNodePlacement.c:176-191` template copy, `:300-325` position arms incl. flags&1 /
  flags&0x100 / rot_a, `:326-341` flags&0x104 basis compose via `ScriptRender.Compose` or
  anchor-basis copy, `:343-353` rot_b / identity), `BuildPlacementOffset` (rot_a `:90-122`),
  `BuildPlacementRotation` (rot_b `:124-153`); `placementAnchor` threaded
  `SpawnTypeAtOwner` → `SpawnObjectFromTable` → `SpawnPeriodicEmitter` (child recursion carries
  `link?.PeriodicEmitter?.Matrix ?? link?.GlowActor?.Matrix`); `SpawnPeriodicEmitter` copies the
  twelve-word block over `emitter.Matrix` when an anchor is set (`gSpawnObjectFromTable.c:368-381`),
  else keeps the previous identity-plus-position behaviour.
- `src/FutureCop.View/LevelWeapons.cs`: `CreateFromTable` / `SpawnEffect` gained a
  `placementAnchor` parameter; opted in exactly the no-holder retail paths —
  `SpawnBeamImpactAtPoint` (`gSpawnBeamContactImpact` / `gSweepBeamSegments`), the `SpawnEffect`
  call at the beam far-end impact (`gBeamPartUpdate.c:424-429`, the path the CONFT laser test
  hits), and `AttachPartEffect` (arm basis, `local.flag = 0xC`). Holder paths (fire tail, beam
  muzzle unk49=0x60, near-player, cell events, projectile impacts, enemy fire) deliberately not
  opted in.
- `tests/FutureCop.Assets.Tests/PeriodicParticleEmitterTests.cs`: new theory
  `ShippedLaserImpactUsesItsRetailPlacementBasisForTheInitialBurst` (2 rows: the shipped laser
  record asserts flags32 `0x0406`, a non-null anchor, the retail basis in `Matrix[0..8]` and both
  position words at the impact point; an installed unrotated record asserts the identity basis).

Census of the shipped spawn banks (attempt-1 evidence): 431 records; flags&8: 0, flags&1: 0,
flags&0x100: 1 (M4A1 bank 0 column `0x61`), rot_a active: 106, negative angles: 2 (LAX2 bank 0
column `0xF1`, M2C bank 0 column `0xFF`), rot_b→0: 218, rot_b non-identity: 142.

Re-pins (every moved pin attributed to the emitter relocation; frame-0 digests, tile-suppressed
/pre-todo-180 digests and the unseeded orbit control are byte-unchanged; OVMP orbit digests do not
move — that view never sees the relocated bursts):

| pin | old | new |
| --- | --- | --- |
| CONFT orbit live FN | `6089F4B0…29843A` | `9F66E937…E4679BD8` |
| CONFT chase live FN | `7105B355…F26358` | `F26D46A9…7383801` |
| OVMP chase live FN | `36B7EE85…74B13D` | `AFE04D85…F441E70` |
| csac chase zeroedFN | `471253E9…AEE73` | `0E6F1647…052575` |
| mapcell without-layer CONFT/OVMP chase | `389407E7…` / `B279330E…` | `D35FD90A…` / `0EB17CCA…` |
| roundword level-four CONFT orbit/chase, OVMP chase | `6CABF004…` / `7876213B…` / `CE0BFA79…` | `6F75F797…` / `5F2D26E2…` / `11AEA8DC…` |
| pitchboom FN CONFT pre/boom/lifted, OVMP pre/lifted | `C66A48C5…` / `8AB0A8FF…` / `276B12D5…` / `2194FCA2…` / `3834D526…` | `F7483EED…` / `9727DC78…` / `288623AF…` / `4DE8A201…` / `BB54AF9A…` |
| retire5D withCrosses CONFT orbit/chase, OVMP chase | `5CAD7146…` / `933A16A0…` / `DE9BBC82…` | `5C4BE2E4…` / `D8F1276E…` / `15C66413…` |
| notexanim FN CONFT orbit/chase, OVMP chase | `4279E9A1…` / `17D3896A…` / `DA1DDF0A…` | `04293A15…` / `4F614682…` / `05D138DB…` |
| nosemiblend FN CONFT orbit/chase, OVMP chase | `40A82252…` / `A95B7326…` / `6617E2FB…` | `5B802922…` / `818D8192…` / `9D33E40C…` |
| noprops + pre180 prop configs (8 digests) | `F5531AD4…` `74DAC3AD…` `A8F9A302…` `E627A926…` `52B286F7…` `11A4D3A3…` `9C04A317…` `9739D903…` | `B94FC0A7…` `89CE2365…` `5D897047…` `6BF81DA3…` `76663DC7…` `0913131C…` `331C7156…` `0012D1CD…` |

Unchanged controls: OVMP orbit live FN `51C9203A…`, OVMP boom-approx FN `CD1F457E…`, all
frame-0 digests, all suppressed digests, retire5D diff counts 190/23/216/196, csac whole counts
5850/2153, per-pixel cross colour `(0xFF, 0xD0, 0x50)`.

Count pins: pre180 tiles `66:64` → `66:65`, changed `52:54` → `54:57` (all seven configurations;
minSz3 5838 orbit / 4148 chase, both ≥ 0x100); delta covered 12 orbit / 8 chase, already 0,
lastTileCount 66/65; opaque tiles 64 → 65, distinct keys 61 → 64, tie groups three pairs → one
pair at key `0x10E2`.

Verification (retail env, `-m:1`, unpiped, `rc` captured): build
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental -v q`
0 errors; `PeriodicParticleEmitterTests` 73 passed / 0 failed rc=0; `EffectPoolGuardTests` 37/0
rc=0; `LevelSceneRasterGoldenTests` 53/0 rc=0; `LaserMuzzleBeamTests` 9/0 rc=0;
`MapLightGridTests` 6/0 rc=0.

Mutation proof: with `SpawnPeriodicEmitter`'s anchor write disabled
(`if (false && placementAnchor is { } anchor)`), the regression theory fails 2/2 (rc=1) and
`LevelSceneRasterGoldenTests` fails 39 with every actual digest equal to the pre-255b pin —
dropping the basis write reproduces the previous raster byte for byte. Restored byte-identically;
sha256 before == after: `PeriodicParticleEmitter.cs`
`179d761d573cc0c49cfd291d7fb531b30bb63c6edbbb0544c6ff99b310d1e509`, `SpawnTableFactory.cs`
`e8baf233d94e3d7a6f34c7e39d9a8dd91e0ff475f91b7daf12547471f1383358`, `LevelWeapons.cs`
`88b93ffb87265e856ebadc6f8ff1a8196e17bc5253d1821eeaf161113e3460f0`.

## Status (2026-12-24, pkg/1228)

Open — question (a) CLOSED as a proven negative (`8414893` census + `6d730e2` evidence pin
`ShippedEmitterLinkColumnsNeverReachThePlacementWordReads`). Retail trace at b0b3084 + asm: every
+0x0E/+0x12 load is dead (arg2 of `func_8003D9F8`, whose asm never reads incoming `$a2`) or
structurally unreachable (all 7 `func_8003E984` sites pass link=0 or arg3=0; 0/417 installed cells
and 0/172 declared children carry flags32&8). No production change: the port's parse-and-ignore is
faithful. Mutation of the child-column read red (2 failed), restored sha256-identical; full retail
at `6d730e2`: Assets 5792/0/0. Still open: the sort/projection/pool items listed under Open and
Kai's playtest.
