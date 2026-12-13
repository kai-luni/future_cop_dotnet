## Problem

Residuals of delivered todos that were outside their acceptance. They stay open here.

### Periodic emitter draw path (from todo 180)

Todo 180 (kind-`0x5E` periodic particle emitter) was delivered by 49c01bd, 59c298a, eecf570,
b16e270 and closed in package 1214. Its draw-path gaps:

- Ordering table bucket quantization and inherited blend mode: point-tile keys now match retail's
  `(SZ3 - 0x100) & 0xFFFF` masking (`gDrawObjectPointTiles.c:224-232`), so tile-vs-tile order
  matches inside `SZ3` `[0x41, 0xFF]`, but `LevelScene.Render` still sorts a flat list rather than
  quantizing into a retail ordering table (`gSubmitRenderFrame.c:207-249, 362`). That remaining
  OT difference bounds the inherited blend mode of a bare `0x62` tile: it follows the preceding
  packet of the port's painter's pass, not of the retail ordering table. The port's flat faces
  (beam quads and model faces without a texture record) have no retail texture-page word, so they
  leave the mode unchanged; on the hardware their retail packets would set it.
- Projection uses the port's viewer camera (`ViewTransform.Turn`, `ProjectWorldVertex` placement),
  like every other effect in these goldens. It does not use the retail `gCamera` eye/rotation
  two-step (`func_80010820` + `func_8001006C` + `func_80010750`). Tile positions are therefore
  port-camera positions, not retail-captured ones.
- No shipped weapon reaches a `flags1A & 0x100` record. The disc's only such record (M4A1, bank 1,
  column `0x61`) is not the secondary column, the `+0x1A` impact column or the muzzle effect column
  of any weapon half of `M4A1.MIS`: that mission's kind-`0x5E` effect columns are `0x15`, `0x1B`,
  `0x20` and `0x35`, each with `+0x32` without `0x100`, and `0x61` appears in no seam. The
  `LevelWeapons` owner-block wiring is therefore pinned by
  `WeaponEffectSpawnCarriesTheShotBasisAndTheSyncFollowsTheLiveShot` at the shipped owned secondary
  column `0x6E` with that record's shape installed there; the renderer half stays covered by the
  M4A1 tests. A shipped path that spawns column `0x61` with an owner would close the gap.
- Review of the reserved wiring in `LevelScene.cs` (`OnPeriodicEmitterSpawned`,
  `AdvancePeriodicEmitters`, `QueuePeriodicParticles`) and `LevelWeapons.cs`
  (`SyncPeriodicEmitters`), plus a personal playtest.

## Evidence

- C: `gDrawObjectPointTiles.c:159-178` (packet choice by `flags8D`), `:182-200` (the `0xE1` word
  before the tile's), `:224-232` (the delivered key masking); `gSubmitRenderFrame.c:146-147,
  198-201, 207-249, 362` (retail ordering-table bucketing and reverse link order, not ported);
  `gGetObjectTransform.c:54-63` (`func_8003D9C4`, the owner block read through live pointers).
- Port: `LevelScene.Render` sorts the flat `_drawQueue`; `LevelSceneParticles.QueuePeriodicParticles`
  composes the owner block with the port camera; `PeriodicParticleEmitter.OwnerBlock` /
  `UpdateOwnerBlock` keep the block current via `SpawnTableFactory.SpawnTypeAtOwner` and
  `LevelWeapons.SyncPeriodicEmitters`.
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
  `EveryShippedKind5ERecordSpawnsStepsAndRetiresThroughTheFactory`.
- Shipped census (todo 180's Done): 431 kind-`0x5E` records, `flags8D` 0x00/0x02/0x08/0x10/0x16/
  0x18/0x19/0x1A, none 0x20; one `flags1A & 0x100` record (M4A1 bank 1 column `0x61`). Every
  shipped CONFT point tile is opaque (`flags8D` 0) with `SZ3 >= 0x100`, outside the
  `[0x41, 0xFF]` inversion window; the seven frame-120 digests, frame-0 and OVMP are pinned.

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

## Acceptance

- Any order/projection change is proven against the C or a retail capture with a production-path
  regression (red without the change, green after restore and rebuild); the CONFT frame-0 /
  frame-120 and OVMP digests stay pinned, or are re-pinned with the exact delta attributed to the
  change. No assertion is weakened.
- The inherited blend mode of a bare `0x62` tile follows the retail packet order, or the remaining
  difference is measured and recorded as a labelled deviation.
- The `flags1A & 0x100` owner-block path is exercised by a shipped record through the production
  seam, or the absence of such a seam is documented with the census.
- Full retail Assets suite green on the delivery SHA (0 failed, 0 skipped); asset-free CI green.

## Open

- Latent for the shipped goldens today: all seven CONFT frame-120 configurations stay outside the
  `[0x41, 0xFF]` inversion window and every shipped CONFT tile is opaque, so no current digest
  depends on the OT bucketing or the inherited blend mode.
- The composed block `func_8003D9F8` writes at spawn time is not modelled (no verified
  decompilation in the reference); the port keeps `Matrix[0..8]` identity and composes the owner
  rotation once, in the draw. Revisit only with a verified decompilation or retail capture.