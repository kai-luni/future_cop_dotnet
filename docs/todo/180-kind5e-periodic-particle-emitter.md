## Problem

Kind `0x5E` of the `D_800A7040` table is the periodic particle emitter. The port's spawn gate
accepts the kind and then produces only a sound: no emitter object is allocated, nothing ticks it,
and no particles appear. The disc has 431 such records, 30-33 in every mission archive.

## Evidence

- C: `src/game/gameplay-ai/gSpawnObjectFromTable.c:325-326` dispatches kind `0x5E` to
  `gAllocPeriodicParticleEmitter` (`func_800447F0`),
  `src/game/renderer-scene/gAllocPeriodicParticleEmitter.c:48-66`: `gAllocMemory(0xAC, 1)`, free
  and return 0 when `gSetupParticleEmitter` fails, otherwise set `update = D_80044610`,
  `period = basePeriod` (doubled while `flags8D & 0x30`), `phase = 0`. The setup half is
  `gSetupParticleEmitter` (`func_80043430`), `gSetupParticleEmitter.c:115-130` onward: the
  `0x2BC` limit, `unk36 = -1` mapping to `unk34`, the `0x1C`-stride free list and the matrix
  fields.
- C host: `tests/host/leaf_hud_r3_harness.c:219`, marker `@leaf 800447F0`, pins the allocation
  failure, the setup-failure free-and-return-0 and the success initialisation.
  `tests/host/leaf_runtime_harness.c:1753`, marker `@leaf 80043430`, pins the clamping and pool
  layout of the setup half.
- Shipped data (this checkout's disc): kind `0x5E` appears 431 times across 14 PA/CW archives —
  `CONFT.MIS` 30, `HK.MIS` 30, `JOKE.MIS` 30, `OVMP.MIS` 30, `SLIM.MIS` 30, `LAX1.MIS` 31,
  `LAX2.MIS` 33, `M1A1.MIS` 31, `M2C.MIS` 31, `M3A.MIS` 31, `M3B.MIS` 31, `M4A1.MIS` 33,
  `OV.MIS` 30, `UN.MIS` 30.
- Port: `src/FutureCop.Game/SpawnTableFactory.cs:189` lists `0x5E` in the accepted kind set, and
  `:190` then only records a `SpawnedTableObject`; the creation sound is the sole consumer
  (`SpawnCreationSound.cs:14`, the only place `func_80043430` is even named).
  `git grep -nE '800447F0|80044610|PeriodicParticle' -- src tools tests` returns nothing, and
  `git grep -n '0x5E' -- src/FutureCop.View` finds no consumer either. The existing emitter code
  (`BeamGeometry.cs`) is the kind-`0x57` ribbon emitter, a different constructor.

## Task

Port `func_800447F0` and the setup half it depends on as a periodic emitter object with its own
update entry, allocate one per created `0x5E` object, drive it from the production per-frame step,
and retire it with its owner. Keep the creation-sound wiring untouched.

## Acceptance

- Reproduce the `@leaf 800447F0` cases (alloc failure, setup failure with the single free, success
  with and without `flags8D & 0x30`) and the `@leaf 80043430` clamping cases.
- Create a real `0x5E` record through the production spawn path and assert one emitter exists with
  `period` equal to the doubled or plain `basePeriod`, then step enough frames for one period and
  assert the emitter produced particles and eventually retired.
- The base fails: no emitter is allocated for any kind-`0x5E` spawn.

## Status

Acceptance evidence complete on `task/eight-1208-180` (expert run, local commits 49c01bd, 59c298a,
eecf570, b16e270 on top of 9deaaae); not reviewed, not playtested. Draw-path gaps outside the
acceptance are listed under `## Open`. They should become a separate follow-up todo before this
file is deleted.

## Implementation

- `src/FutureCop.Game/PeriodicParticleEmitter.cs`: `Allocate` (`func_800447F0`), `Setup`
  (`func_80043430`), `OnMessage` (`func_80044610`), `AdvanceFrame` (`func_8003F2AC` /
  `func_8003CAE4` / `func_800441DC`), `RetireOwner`, `FreeEmitter`.
- `src/FutureCop.Game/SpawnTableFactory.cs`: one emitter per created `0x5E` object. A failed
  constructor rejects the spawn (no object, no creation sound).
- `src/FutureCop.View/LevelSceneParticles.cs`: scene registration, the per-frame step, and the
  point-tile pass (`func_800445B0` / `func_80044260`):
  - `PointTileStyle` follows the `flags8D` packet choice at `gDrawObjectPointTiles.c:159-178`. A tile
    without the `0xE1` word (`flags8D & 0x08` alone) blends with the semi-transparency mode the
    preceding packet of the painter's pass left in the GPU (`_gpuAbr`: every `Tri` sets it from its
    texture-page word, a tile's own `0xE1` word sets it before the tile). The software raster applies
    the four GPU modes like `Tri` does; the GPU path draws the tile through the new
    `IPrimitiveSink.SemiTransparentFlatTriangle`, which the renderer blends by that mode.
  - `PointTileOrderKey` masks `(SZ3 - 0x100) & 0xFFFF` like the retail tag word
    (`gDrawObjectPointTiles.c:224-232`) so near tiles in `SZ3` `[0x41, 0xFF]` wrap to
    `[0xFF41, 0xFFFF]` and sort before `0x200` (`0x0100`) as in the retail reverse OT
    (`gSubmitRenderFrame.c:146-147, 198-201, 207-249, 362`). `LevelScene` still sorts its flat
    `_drawQueue` (`LevelScene.cs:3301, 3401-3405`) rather than bucketing into an ordering table.
  - `ProjectPointTile` rejects a tile only on the unsigned `SXY2` halves (`< 0x140`, `< 0xF0`)
    and signed `SZ3 < 0x41` (`mfc2 $19; slti 0x41`). It does not use the model batch's clip byte,
    which also drops `SZ3 < 0x400`.
  - The tile size is `node+0x18 >> 13`, with no minimum.
  - Emitters are skipped on `+0x0F` bit 3 only.
- Port-only switches: `PeriodicParticlesDisabled` turns off the whole feature.
  `PointTileRasterSuppressed` keeps everything running and writes no tile pixel.
- `flags1A & 0x100` owner block (`gDrawObjectPointTiles.c:55-106`): the C takes the transform block
  from `gGetObjectTransform` (`func_8003D9C4`, `gGetObjectTransform.c:54-63`) - the owner's `+0x04`
  block while the object has an owner node at `+0x1C` (the anchor node of
  `gCreateModelNode.c:175-181`, whose `+0x34` shadow block points at the owner's `+0x28`), otherwise
  the object's own block at `+0x34`. It culls the block position `+0x24..+0x2C` against the view
  anchor argument at `0x1FFFF` (`:62-83`), composes the camera rotation with the block basis and the
  block translation (`:84-105`; `func_8001006C(block, sp+0x10, 3)` rotates the three basis rows into
  `sp+0x10`, `func_80010820`/`func_8001006C`/`func_80010750` then load it) and keeps the node words
  `+0x04..+0x08` as the `rtps` vertex, so the block rotation turns each node about the block origin.
  - `PeriodicParticleEmitter.OwnerBlock` / `UpdateOwnerBlock`: the owner's block as a 12-word
    basis-plus-position copy. The C reads it through live pointers on every draw, so the wiring keeps
    it current instead: `SpawnTableFactory.SpawnTypeAtOwner` takes the owner basis and records it on
    the created emitter (the child chain shares it, `gSpawnObjectFromTable.c:353-356`), `LevelWeapons`
    passes the basis it already builds for the ribbon emitter - the arm instance `ArmMatrix` for a
    muzzle spawn, `ShotMotion.FlightBasis` for a shot owner - and re-syncs it with the live owner
    (`SyncPeriodicEmitters`).
  - `LevelSceneParticles.QueuePeriodicParticles`: block selection, the `0x1FFFF` cull on the block
    position and `ScriptRender.Compose` of the block matrix with the camera, the node words as the
    vertex (`ProjectPointTile` gained the vertex parameters).
  - `PeriodicParticleEmitter.SpawnParticles`: the node offsets are block-relative in both branches.
    The port's `Matrix[9..11]` is the block's world position, so the placement offset mat34 carries
    for the `0x100` branch reduces to `Matrix[9..11] - position` (0), the same quantity the flag-less
    branch already added (`gSpawnEmitterParticles.c:234-243`).
  - Not modelled: the composed block `func_8003D9F8` writes at spawn time (that function has no
    verified decompilation in the reference, only failing offline candidates), so the port keeps the
    object's own basis at `Matrix[0..8]` identity and composes the owner rotation once, in the draw.

## Done (evidence)

- `@leaf 800447F0` and `@leaf 80043430`: `PeriodicParticleEmitterTests` leaf cases (alloc
  failure, setup failure with the single free, period plain and doubled, `u16` store, clamping,
  pool layout). The leaf's callee-order check is not transferred because the port has no call log.
- Production path, shipped data: `EveryShippedKind5ERecordSpawnsStepsAndRetiresThroughTheFactory`
  spawns all 430 live `0x5E` cells of the disc through their own mission's
  `SpawnTableFactory.FromMission`. The disc has 431 records; one M3A bank-1 column-`0x15` record is
  shadowed by a later install. For each cell the test checks one emitter per created `0x5E`
  object, a period doubled exactly for the 90 cells with `flags8D & 0x30`, an initial burst, and
  retirement with zero live particles after the owner goes away.
- Scene path: `ConftReplaySpawnsShippedKind5EEmittersQueuesPointTilesAndRetiresThem`. The CONFT
  replay's beam impacts (`gBeamPartUpdate.c:424-429`) create the emitters through the scene's own
  factory. All of them are the shipped bank-1 column-`0x15` record. The scene steps and draws
  them, and they leave the scene once drained.
- Base fails: at `a86fb57` the emitter type does not exist. Mutations that cut registration, the
  per-frame step, the initial burst, freeing, or doubling each turn the matching tests red.
- Raster goldens: the seven CONFT frame-120 digests were re-pinned in 59c298a, a golden-only
  commit. `ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone` pins both the
  old and the new digest for every configuration:
  - With only the tile raster suppressed, each configuration reproduces its pre-180 digest.
  - With the raster on, the frame has 66 queued tiles, all opaque 1x1 `0x60` tiles: the record
    has `flags8D` 0 and size tier 1, and `flags1A` is `0x0406`, so the `0x100` path is not taken.
    43 pixels change. Each changed pixel lies on a tile and has the colour of the last tile drawn
    there.
  - The other 23 tile pixels are covered by nearer primitives or already had the tile colour.
  - Frame-0 and OVMP digests are unchanged.
- Shipped `flags8D` census (431 records): `0x00` 299, `0x02` 28, `0x08` 14, `0x10` 57,
  `0x16` 14, `0x18` 2, `0x19` 15, `0x1A` 2. No record uses `0x20`. One record uses
  `flags1A & 0x100` (M4A1, bank 1, column `0x61`, `flags8D 0x1A`).
- Inherited blend mode and GPU semi-transparency:
  - C: `gDrawObjectPointTiles.c:159-178` chooses the packet (`0x10` -> `0xE10006A0` + `0x62`,
    `0x20` -> `0xE1000680` + `0x62`, `0x08` -> bare `0x62`, else `0x60`); `:182-200` takes the
    `0xE1` packet before the tile's; `gSubmitRenderFrame.c:207-247` links the pools backwards, so the
    lower address (the `0xE1` word) draws before its tile. A `0x62` TILE carries no texture-page or
    draw-mode word, so a bare tile blends with the mode the preceding packet left.
  - `BareFlags8D08TileBlendsWithTheModeOfThePrecedingPacket`: the CONFT replay's live emitters are
    switched alternately to `0x10` and `0x08` (the `+0x8D` byte `func_80044260` reads at draw time).
    Through a recording sink every semi-transparent flat triangle of a bare tile carries the mode of
    the last texture-page or `0xE1` word before it: 0 after the terrain, 1 right after a `0x10`
    tile. Through the software raster every pixel a tile changes is that mode's blend over the
    frame with the tile raster suppressed (43 changed, 23 covered pixels, as for the opaque frame).
  - GPU: `TextureKey.FlatSemi(abr)` is a flat key that carries the mode in bits 5..6;
    `GlEs2Renderer` draws it in `Ps1AlphaMode.SemiFlat` (vertex colour, alpha 0.5, no sampling)
    under `BlendForAbr`; opaque flat polygons are unchanged. `SemiTransparentFlatPrimitive_BlendsByTheAbrItsKeyCarries`
    pins all four modes, `SceneCommandEmitterTests` the key translation.
  - CONFT frame-0, frame-120 and OVMP digests are unchanged: every CONFT tile is an opaque `0x60`
    tile (`flags8D` 0), which draws as before. No digest was re-pinned.
- Point-tile order key masking:
  - `LevelScene.PointTileOrderKey` masks `(SZ3 - 0x100) & 0xFFFF` (`gDrawObjectPointTiles.c:224-232`),
    matching the 16-bit key compared as an unsigned 24-bit index in `gSubmitRenderFrame.c:146-147,
    198-201, 207-249, 362`.
  - `PointTileOrderKeyMasksSz3Minus0x100To16Bits` and
    `PointTileAtSz30x80DrawsBefore0x200InBothSubmissionOrdersLikeRetail` pin the `[0x41, 0xFF]`
    inversion window (`SZ3 = 0x80` key `0xFF80` drawn before `SZ3 = 0x200` key `0x0100`) in both
    submission orders, through both the primitive sink and the software rasterizer.
  - `ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone`,
    `ConftFrame120DeltaIsExactlyTheQueuedPointTiles`, and
    `ConftReplaySpawnsShippedKind5EEmittersQueuesPointTilesAndRetiresThem` assert `SZ3 >= 0x100`
    on every shipped CONFT point tile; all 7 golden configurations stay outside the `[0x41, 0xFF]`
    window and all digests remain unchanged.
- `flags1A & 0x100` owner block, production frame path (`MissionFact("CW/M4A1.MIS")`, one `Render`
  per case, tiles read from `LevelScene.LastPointTiles`):
  - `ShippedM4A1Column61RecordDrawsItsNodesAtTheOwnerBlockThroughTheFramePath`: the shipped bank-1
    column-`0x61` record through `SpawnTableFactory.FromMission` with a 37-degree shot basis. All 80
    node offsets are 0 (the record's `+0x5C` burst radius is 0), so the block rotation turns them
    about themselves and all 80 tiles are at `(171,134)` with `SZ3 0x1C92`; only the block-relative
    node offset makes them appear at all. A second spawn `0x30000` units from the view anchor queues
    no tile although its own player-range gate passed, so the cut measures the block position.
  - `NodesRotateByTheOwnerBlockOnlyWithFlags1A0x100`: an authored `0x5E` record with a non-zero burst
    radius, all four block/flag combinations through the same path. Flagged + 37-degree basis: 5
    tiles at `(108,117)`, `SZ3 0x1DEE`. The same record with the identity block: 5 tiles at
    `(210,175)`, `SZ3 0x19B0`. The same record with `+0x32` cleared: `(210,175)` for both bases, i.e.
    the flag-less branch ignores the block basis.
  - `OwnedSpawnWithoutAnOwnerBlockCullsOnTheOwnerPosition`: the same shipped record through
    `SpawnTypeAtOwner` with owner plus block, with no owner, and with an owner whose request carries
    no block. All three queue the 80 tiles at `(171,134)`; the third keeps the spawn position at
    `OwnerBlock[9..11]` under the identity rotation instead of the world origin. The fallback lives
    once, in `SpawnTableFactory.SpawnPeriodicEmitter` (the place that records the owner), so the
    callers that pass their basis are unchanged. Removing it reddens the test
    (`OwnerBlock[9..12]` becomes `[0,0,0]`, 0 tiles); the file was restored byte-identically
    (`sha256sum` equal to the pre-mutation copy, empty `git status --porcelain` for it) and rebuilt
    between mutant and restore.
  - `WeaponEffectSpawnCarriesTheShotBasisAndTheSyncFollowsTheLiveShot`: the `LevelWeapons` wiring.
    CONFT weapon `0x13` spawns its owned secondary effect at column `0x6E`; with the shipped
    column-`0x61` record's shape installed at that cell (`0x5E`, `+0x32 = 0x0100`) the emitter's
    `OwnerBlock` is the shot's flight basis at the muzzle, and `SyncPeriodicEmitters` then moves the
    block translation to the live shot's new position. Passing `null` for the `ownerBlock` argument
    of `SpawnEffect`'s `CreateFromTable` call reddens it (the block stays the identity basis);
    restored byte-identically (`git checkout`, `sha256sum` equal to `git show HEAD:`) and rebuilt.
- `flags1A & 0x100` mutations: reverting the draw branch to the emitter-position cull with no block
  rotation reddens `NodesRotateByTheOwnerBlockOnlyWithFlags1A0x100` (rotated `(108,117)` becomes
  `(210,175)`); restoring the old `Matrix[9..11] >> 4` node offset reddens both new tests
  (`(108,117)` becomes `(96,38)`, the shipped nodes `(0,0,0)` become `(144,-608,-3952)`). Both files
  were restored byte-identically (`sha256sum -c` against the pre-mutation copies) and rebuilt between
  mutant and restore. Full suite after the restore: 4650 passed, 0 failed, 0 skipped.

## Open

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
  M4A1 tests above. A shipped path that spawns column `0x61` with an owner would close the gap.
- Review of the reserved wiring in `LevelScene.cs` (`OnPeriodicEmitterSpawned`,
  `AdvancePeriodicEmitters`, `QueuePeriodicParticles`) and `LevelWeapons.cs`
  (`SyncPeriodicEmitters`), plus a personal playtest.
