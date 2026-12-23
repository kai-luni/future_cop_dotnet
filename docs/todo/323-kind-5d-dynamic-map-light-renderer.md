Status: OPEN — pkg 1227 delivered (kind-0x5D light frame order, placement size and motion integration, draw residuals, the D_8009FAA4 frame clock and parent-following lights; pkg 1227; task/1227-323b 5836843 merge 011b5d9, task/1227-323c 8aecc20 merge f9396b1); the Open items below stay open.

## Status (pkg 1227)

Delivered on `task/1227-323b` (`5836843`, merge `011b5d9`) and `task/1227-323c` (`8aecc20`, merge
`f9396b1`): kind-0x5D lights — frame order, placement size and motion integration
(`gRunEntityWorldTick.c:103,109-112`, `gUpdateObjectLights.c:97`, `gBuildNodePlacement.c:254-255`,
`gCreateModelNode.c:214-236`, `gSetModelFrame.c:74`, `gCreateLightObject.c:75-77,131-132`); draw
residuals: negative-period animation (`gDrawMapCellNode.c:192,281`) reads the loader's heap layout
(`gAllocMemory.c:132-146`), `PrimPoolCursor` (0x898 slots, exhausted pool does not draw the reused
last slot per `gSubmitRenderFrame.c:137`), unchecked out-of-grid bucket index
(`gDrawCellWindowObjects.c:84`, `gUpdateDynamicLightNode.c:104-132`); frame clock `D_8009FAA4` steps
once at the top of the frame (`gStepGameplayFrameTime.c:67-110`); `flags1a & 0x100` parent-following
lights (`gUpdateObjectLights.c:99-119`) for weapons 0x14, 0x21 and the weapon 0x01 reserve light.

Reach on the shipped disc: 1135 kind-0x5D records, 140 with bit 0x100; 0 negative-period multi-frame
records; 0 colour-drain records; window never leaves the grid in a 14-mission position sweep;
terrain packets per view at most 1050 (exhaustion needs 2199). The visible change is that missile
and arm lights follow their parent. No existing golden pin moved; PRNG stream unchanged. 12 mutation
witnesses.

Residuals: the projectile-impact parent-light arm has no test; `D_8009F778` sprite-region path still
throws; the window test now excludes cell index -1 from its "unlinked means freed" check because -1
is the unlinked marker in C; random rotation difference stays documented.

## Problem

The laser muzzle (Precinct Assault Square, slot 0, weapon id `0x00`, spawn column `0x14`) spawns a
kind-`0x5D` light object whose only retail effect is a dynamic map light: it brightens the terrain
around the muzzle for a few frames. The port builds the node and retires its debug cross (todo 313)
but never draws it, so the laser muzzle still looks dark. Kai asked after the pkg 1224 handover
(2026-12-21): "the muzzle light itself is still missing".

## Evidence

- Port: `LevelWeapons.LightObjectNodes` (`src/FutureCop.View/LevelWeapons.cs:241-248`) holds the
  `D_8009F784` nodes of the kind-`0x5D` objects `func_80040E60` creates (`:2370-2392`, `:2436`,
  retired `:2590`). `git grep -n 'LightObjectNodes' -- 'src/FutureCop.View/*.cs'` returns only
  `LevelWeapons.cs` plus the comment at `LevelScene.cs:6572` ("renderer is still unported so
  LightObjectNodes is data coverage"): no draw, no update, no grid.
- Port constructor: `src/FutureCop.Game/LightObjectEffect.cs:77-96` (`gCreateLightObject`,
  `func_80040E60`; class `:42-116`, `BuildLightRequest` `:104-109`).
- Retail chain: `gRunSceneListPasses.c:47` calls `gUpdateObjectLights(gListHeads[0], arg)`
  (`gameplay-ai/gUpdateObjectLights.c:57`, `func_80040A00`), which puts the node into the map cell
  grid through `gUpdateDynamicLightNode` (`renderer-scene/gUpdateDynamicLightNode.c:35`,
  `func_80049980`): cell `(z >> 17) + gLightGridWidth * (x >> 17)` relink, five corner points via
  `gBuildRotationMatrix`, 4x4 subcell mask via `gBuildSubcellMask` (`func_80083764`). The grid
  (`gLightGrid`, `D_8009F780`) is allocated by `gAllocLightGrid` (`gAllocLightGrid.c:46`), expired
  nodes are reaped by `gReapExpiredLightNodes` (`func_800497A8`, called from
  `gDrawCellWindowObjects.c:71-74`), and each 5x5 cell window draws its matching nodes through
  `gDrawCellWindowObjects.c:84-91` -> `gDrawMapCellNode` (`gDrawMapCellNode.c:41`, `func_8004A048`).
- Unported siblings of the same path: `gSpawnLightForEffect` (`gSpawnLightForEffect.c:104`,
  `func_80040734`), `gSpawnDynamicLightEffect` (`gSpawnDynamicLightEffect.c:20`, `func_8005A6A4`,
  descriptor rate `gFindTexDescriptorIndex`, `func_8005A654`), `gSpawnDynamicLightNode`
  (`gSpawnDynamicLightNode.c:61`, `func_80049C38`, snapping `gQuerySurfaceHeight`, `func_80067684`),
  `gTrySpawnDynamicLight` (`func_80049E88`), `gFreeLightGridNode` (`func_800498F0`), pool init
  `gInitMapLighting.c:44`.
- Columns that spawn kind `0x5D` (todo 313 Evidence): `0x14` @ `0x66424` (laser muzzle, no child),
  `0x19` @ `0x664EC`, MG child `0x4E`, MG impact child `0x54`, weapon `0x14` child `0x79`, weapon
  `0x15` column `0xBE`.
- Deliberately out: the negative-angle `func_80019668` draws of `gSpawnDynamicLightNode.c:170-181`
  (they shift the shared mission PRNG stream; the raw request word is kept on the port node).

## Task

Port the kind-`0x5D` light node as a real map-lighting renderer: the grid (`gAllocLightGrid`), the
lifecycle (`gSpawnLightForEffect` / `gSpawnDynamicLightEffect` / `gSpawnDynamicLightNode`,
`gTrySpawnDynamicLight`, `gFreeLightGridNode`, `gReapExpiredLightNodes`), the update
(`gUpdateObjectLights` -> `gUpdateDynamicLightNode`) and the draw
(`gDrawCellWindowObjects` -> `gDrawMapCellNode`), fed by the node the port already builds. Where the
existing `LightObjectNodes` bookkeeping keeps a word the renderer needs, it must survive; the PRNG
stream must stay unchanged (the negative-angle `func_80019668` draws of
`gSpawnDynamicLightNode.c:170-181` stay excluded). Shared grid/update/draw helpers are to be
reusable by emitter particle lights (`gSpawnParticleLight` / `gUpdateParticleLight`,
`LevelWeapons.ParticleLights`) and static/actor map lights (`gTrySpawnDynamicLight`), which stay
outside this entry's scope.

## Acceptance

- A production-path test fires Square (slot 0, id `0x00`) in CONFT and asserts the column-`0x14`
  kind-`0x5D` node enters the grid and emits `gDrawMapCellNode` output while alive and is gone after
  expiry; mutating the column, the kind gate, the grid insertion or the draw turns it red.
- A host C harness transfers the cell placement, corner points and subcell mask of
  `gUpdateDynamicLightNode` against the original C.
- Raster goldens re-recorded only for frames whose pixels change because the light now draws, each
  listed old -> new with that cause; unrelated pins untouched; the PRNG stream unchanged.
- Kai's visible check: the laser muzzle (Square) brightens the ground around the muzzle for the
  flash's life; the MG impact (Cross) glows on the terrain.

## Open

- Draw residuals (the draw itself landed, see the task/1225-323c Status): gDrawMapCellNode's
  static D_8009F778 sprite-region texture path (slot marker >= 0, gDrawMapCellNode.c:302-304, and
  the stale s4[7] read of :311-321) throws NotSupportedException - no ported producer stores a
  non-negative marker; an animated frame index below zero (negative period with a multi-frame
  record, :192/:281) throws instead of reading before the D_8009F77C frame records - every shipped
  kind-0x5D record uses the 1-frame record 5; the prim-pool exhaustion rule (reuse the last slot,
  :196/:283) is not modelled; a bucket index outside the allocated grid (gDrawCellWindowObjects.c:84
  has no bounds check) is treated as empty. The billboard path (:181-255) is ported and pinned by
  the host harness but no ported producer reaches it yet (flat-record lights are the out-of-scope
  particle/static callers).
- Visible difference caused by the PRNG exclusion: retail replaces the negative request angle
  0xF001 by a func_80019668 draw (gSpawnDynamicLightNode.c:170-181), so the drawn diamond has a
  random in-plane rotation; the port keeps the raw word (s16 -4095, about one 4096th of a turn), so
  the Square light quad is drawn almost axis-aligned. Its size and colour are unaffected.
- gUpdateObjectLights.c:64-119 is only partially ported: LevelWeapons.UpdateMapLights re-places
  each live node per frame with the direct-path arguments (:116-117) computed from the retained
  request words, but the velocity/size/angle integration (:64-95), the flags0f bit-3 skip gate,
  the colour drain/step (func_80040550/func_80040600) and the flags1a & 0x100 parent-transform
  path are not ported, so positions and angle words stay at their spawn values. The
  gCreateLightObject.c:75-77 motion vector (dest->unk70/72/74) also stays unported. The grid
  frame stamp advances by the retail tick delta; the exact D_8009FAA4 game-clock smoothing of
  gStepGameplayFrameTime.c:59-110 is unported.
- gQuerySurfaceHeight (func_80067684) is not ported beyond its mode -3 and out-of-range early
  returns (gQuerySurfaceHeight.c:118-120,223-233). The kind-0x5D request surface is always -1,
  which maps to call argument -3 and returns 0, so no shipped request needs the tile sampler;
  MapLightGrid.SpawnFromRequest throws NotSupportedException for the ranks that would.
- The D_8009F778 sprite-region id list (gSpawnDynamicLightNode.c:118-133) is not ported; it is
  only read when the request slot byte is non-negative, which cannot happen on the
  gSpawnDynamicLightEffect path (slot = ~index, always negative for a resolved descriptor).
- Shared particle/static/actor light callers (gSpawnParticleLight/gUpdateParticleLight,
  gTrySpawnDynamicLight) remain out of scope; the grid helpers are reusable by them.
- Observation, not changed here: LevelWeapons.UpdateMapLights steps grid.FrameTime once per
  weapon block (both blocks run AdvanceBeams each frame, LevelScene.cs:3955,3960), so a
  two-player session advances the shared D_8009FAA4 stand-in twice per frame.
  Latent for kind-0x5D (key -1 is never gated by the clock, record 5 has one frame); it would
  matter for clock-keyed or animated nodes.
- Lead-owned full Retail Assets/Gpu suites and asset-free CI are pending at the integrated head.
- Kai's visible check is pending: the laser muzzle (Square) light now draws as an additive,
  red-tinted (127/32/32) textured quad of the Cpyr record-5 glow at muzzle height (y = position
  & ~0xF, the request height); at the default CONFT camera it covers about 9 x 4 pixels. The MG
  impact (Cross) child light takes the same production path (SpawnProjectileImpact ->
  SpawnFromRequest -> the same draw) but has no dedicated draw test; check both on a real window.

## Status (2026-12-21, base cd239d69c22711c6c4d7119d9b3da73d3b042e10, task/1225-323)

Partial prerequisite only: retain each kind-0x5D node's unmodified spawn-time `LightRequest`,
including descriptor id, both extents, surface and both raw angle words, on the weapon and impact
paths. This follows `gSpawnLightForEffect.c:138-156`, `gSpawnDynamicLightEffect.c:54-60`, and
`gSpawnDynamicLightNode.c:142-185`; it does not draw, update or allocate a retail grid and makes
no additional PRNG calls. The existing node data fields and lifetime are unchanged. Square CONFT
and live MG impact tests exercise both production paths. No pixel or digest changes.

Retail Assets build: rc 0. Filtered tests (Failed/Passed/Skipped, rc): `MapLightRequestTests`
0/1/0, 0; `Kind59GlowActorTests` 0/5/0, 0; `LaserMuzzleBeamTests` 0/9/0, 0;
`MuzzleEffectGeometryTests` 0/8/0, 0; `EnemyBoltAndMuzzleTests` 0/8/0, 0;
`LevelSceneRasterGoldenTests` 0/49/0, 0. No GPU class affected by the retained-only field.

Mutation: replacing the weapon request assignment with null yielded 1/0/0, rc 1;
replacing the impact request assignment with null yielded 1/4/0, rc 1. Each was rebuilt
`--no-incremental`, restored and rebuilt. `LevelWeapons.cs` SHA-256 before and after each:
`b8ab90e73f193b2c854547489b40c729b4b67e29bc58f2811b3dfb0efffb644f` ->
`b8ab90e73f193b2c854547489b40c729b4b67e29bc58f2811b3dfb0efffb644f`. Host harness is not
implemented or run; all renderer acceptance remains open.

## Status (2026-12-21, base 45ac0ed63287a8c0e3ac549b999469b4c07c3a1c, task/1225-323b)

Attempt 2 landed the map-light grid, the spawn chain and the per-frame update for the kind-0x5D
lights; the draw is still unported (## Open). New src/FutureCop.View/MapLightGrid.cs:
- MapLightGrid.Allocate follows gAllocLightGrid.c:46-59, sized from the GRDB header the way
  func_80063DC8 calls it (header words +0x04/+0x08 minus one, asm/us/main.s 0x80063FB8-0x80063FC8;
  CONFT 13 x 15); one D_8009F780 grid per scene, shared by both weapon blocks
  (LevelScene.CreateMapLightGrid, wired in ConfigureWeapons).
- SpawnFromRequest ports gSpawnDynamicLightEffect.c:48-64 and gSpawnDynamicLightNode.c:108-186
  fed by the retained LightRequest: the extent/grid/descriptor gates, the D_8009F7D8 descriptor
  table (10 entries extracted from the shared Cpyr atlas blob every shipped MIS carries
  byte-identically, SHOC header at MIS offset 0x50a40, 0x107C4-byte payload; pool id 6 -> index 5,
  rate 1), the slot marker ~index, the key = rate * scale = -1 for every shipped kind-0x5D record
  (all six columns have src+0x4C == 0 -> scale -1), surface mode -1 -> call argument -3 ->
  gQuerySurfaceHeight returns 0 (gQuerySurfaceHeight.c:118-120), and the gUpdateDynamicLightNode
  call of :182-185. The negative-angle func_80019668 draws of :170-181 stay excluded; the raw
  request words are kept, so the mission PRNG stream is untouched.
- UpdateNode ports gUpdateDynamicLightNode.c:93-176 exactly (relink :104-133, depth key :135-136,
  which selects the LARGER extent, flat record :138-152, rotated diamond via gBuildRotationMatrix
  + func_8001AF84 :153-172, subcell mask :175), with TransformS16Points
  (gTransformS16PointArray.c:48-95) and BuildSubcellMask (gBuildSubcellMask.c:40-69).
- FreeNode (gFreeLightGridNode.c:38-59) runs on effect retirement (gHandleLightObjectMsg.c:77-83,
  LevelWeapons.RemoveEffectSpawnAt); ReapExpired ports gReapExpiredLightNodes.c:40-79. Kind-0x5D
  nodes always carry flag 0x40 (request kind | 0x40), which stops the reap walk
  (gReapExpiredLightNodes.c:51), so they are released only at message 10.
- LevelWeapons.UpdateMapLights re-places every live node per frame with the gUpdateObjectLights
  direct-path arguments (gUpdateObjectLights.c:116-117); the motion/angle integration of :64-119
  is not ported, so the arguments are static (## Open). ParticleLight gained the internal
  MapLightNode back-reference (BeamGeometry.cs); LevelWeapons.SpawnEffect and
  SpawnProjectileImpact materialize the grid node from the same retained request.

Host harness tests/host/map-light-grid (prepare.py, grid.c, run.sh) compiles the unchanged C
units (gUpdateDynamicLightNode.c, gBuildSubcellMask.c, gBuildRotationMatrix.c,
gTransformS16PointArray.c, gSinCos.c with the retail D_8009A234 sine table) and matches
tests/golden/map-light-grid.vectors (34 vectors PASS); MapLightGridTests replays all 34 against
the port and fires the CONFT Square production path, whose observed spawn position
(583664, 13360, 741382) is the square-spawn vector input, so the production node state equals
the host-C output (cell 57, depth 0x500, mask 0x0200, five corner points).

Retail Assets build: rc 0. Gpu build: rc 0. Filtered tests (Failed/Passed/Skipped, rc):
MapLightGridTests 0/5/0, 0; MapLightRequestTests 0/1/0, 0; LaserMuzzleBeamTests 0/9/0, 0;
MuzzleEffectGeometryTests 0/8/0, 0; Kind59GlowActorTests 0/5/0, 0; EmitterParticleLightTests
0/5/0, 0; PlayerSecondaryEffectTests 0/10/0, 0; EnemyBoltAndMuzzleTests 0/8/0, 0;
LevelSceneRasterGoldenTests 0/49/0, 0. No raster digest moved (nothing draws yet); no GPU pin
touched. Host harness: map-light-grid 34 vectors PASS.

Mutations (each rebuilt --no-incremental, run filtered, restored byte-identically, rebuilt
green 0/5/0 rc 0):
- kind gate (LevelWeapons.cs SpawnEffect kind check mutated to 0x5E): MapLightGridTests 1/4/0,
  rc 1 (production test red). LevelWeapons.cs SHA-256 before/after:
  04e2de937929c0157ae3b181efed05e5f6dba0a4c1327339103c2109a31f5961 ->
  04e2de937929c0157ae3b181efed05e5f6dba0a4c1327339103c2109a31f5961.
- grid insertion (MapLightGrid.cs cell index axes swapped): MapLightGridTests 4/1/0, rc 1.
  MapLightGrid.cs SHA-256 before/after:
  5a42cd88f16506b7f27b42fd91044ad57ed9dff9b9c32f4621c39378453f1d0d ->
  5a42cd88f16506b7f27b42fd91044ad57ed9dff9b9c32f4621c39378453f1d0d.
- draw mutation: not applicable yet (draw unported, ## Open).

Additional seams beyond the brief's expected files: tests/FutureCop.Assets.Tests.csproj (copy
entry for the new golden vectors) and tests/golden/map-light-grid.vectors (host-C golden data,
mirroring the muzzle-draw/ribbon-beam harness pattern).

## Status (2026-12-21, base bed40557de5e5f8b40eb3b9725e6be2fe75d8a26, task/1225-323c)

Expert attempt 3 landed the draw: the kind-0x5D map lights now render through the environment pass
in retail order. Not done: Kai's visible check, the lead-owned full suites and the ## Open
residuals.

- Atlas source (the draw's colour/texture input, previously not loaded): new
  src/FutureCop.View/SpriteDescriptorTable.cs ports gLoadTextureChunksToVram
  (gLoadTextureChunksToVram.c:100-159: blocks :109-120, CLUT lines 16 x 1 at (0x140 + x, 0x1E0 + y)
  :122-142, the 0x40 x 0x1E0 4-bit pixel block at (0x140, 0) :144-149), gBuildSpriteDescTable
  (gBuildSpriteDescTable.c:68-113: count, gCountTrailingZeros shift, frame pointer; frame byte 6
  += 0x80 and byte 7 = (col << 6) | row :89-108) and gCountTrailingZeros (gCountTrailingZeros.c:
  35-64). Every shipped level MIS has exactly one Cpyr record (SHOC at 0x50A40, tag 0x50A58; FE.MIS
  none). LevelScene loads it into the mission VRAM after the font bank (no Cbmp page, CLUT row or
  font cell overlaps those regions) and keeps D_8009F77C as LevelScene.SpriteDescriptors. Record 5
  (descriptor id 6, the kind-0x5D slot ~5): 1 frame, shift 5, frame bytes 00 D4 00 00 20 20 80 CA.
- Draw: new src/FutureCop.View/MapCellNodeDraw.cs. DrawCellWindowObjects/WalkCellWindow port
  gDrawCellWindowObjects (gDrawCellWindowObjects.c:59-98: no-grid return :67-69, the
  D_8009F794 + 0x4B0 < D_8009FAA4 reap :71-74, the 5x5 walk in entry order :76-87, the key gate
  key < 0 || key > clock and the s16 mask test :89-93, the draw call with absolute cells :91).
  DrawMapCellNode ports gDrawMapCellNode (gDrawMapCellNode.c:160-354): camera-relative cell offset
  :176-179, the billboard path :181-255 (func_8001010C, gTestFrustumFixedNear, the D_8009F77C frame
  :190-193, gProjectWorldPointAndExtent, rotated/axis-aligned corners for both layouts), the quad
  path :256-292 (gTestFrustumMargin, func_8001047C clip-byte OR rule m & 1 / m != 0xC0, the
  gIsTriangleFrontFacing backface test unless flag bit 0, depth (rot0.z + 3 SZ3) / 4 - 0x100) and
  the texture/colour/header words :294-353 (texture id < 10 vs atlas page, ABR from flag bits 4/5,
  POLY_GT4 0x3E with the node colour word for flags & 0x30, else POLY_FT4 0x2C/0x2E 0x808080).
  Helpers ported in the same file: gTestFrustumMargin (gTestFrustumMargin.c:46-77),
  gIsTriangleFrontFacing (gIsTriangleFrontFacing.c:27-31), gProjectWorldPointAndExtent
  (gProjectWorldPointAndExtent.c:32-84, the inline-asm FMUL); the GTE steps reuse Gte.Mvmva and
  Gte.Rtps.
- Hook: LevelScene runs the layer right after the terrain layer and before the cell-model layer,
  as gDrawViewLayers.c:68-71 orders them, with the same window origin, 25 mask words, camera
  translation (gDrawRegionTiles.c:53-54 reads the same D_8009F9E4 words) and the zero-translation
  rotation of gGteLoadRotation (gDrawViewLayers.c:69). Packets enter the same depth-keyed draw
  queue as the terrain packets. LevelScene.MapCellNodePackets exposes the pass output;
  MapCellNodesDisabledForTests is a test-only control switch (production never sets it).
- Production result (CONFT, Square slot 0 id 0x00 column 0x14, default camera): the light node in
  cell 57 emits one POLY_GT4 per rendered frame while it lives:
  0C00127B 3E20207F 00A900A8 7A97D400 3E20207F 00A900B1 0025D41F 3E20207F 00AD00A8 0000F300
  3E20207F 00AD00B1 0000F31F (depth 0x127B, colour 127/32/32, ABR 1 additive, tpage 0x0025 = atlas
  page (0x140, 0), CLUT 0x7A97 = (0x170, 0x1EA), UV (0, 0xD4)-(0x1F, 0xF3)); nothing after expiry.

Host harness (new tests/host/map-cell-node: prepare.py, draw.c, window.c, run.sh) compiles the
unchanged gDrawMapCellNode.c, gDrawCellWindowObjects.c, gReapExpiredLightNodes.c,
gTestFrustumMargin.c, gTestFrustumFixedNear.c, gIsTriangleFrontFacing.c, gLoadTextureChunksToVram.c,
gBuildSpriteDescTable.c, gCountTrailingZeros.c, gSinCos.c and the gUpdateDynamicLightNode chain, runs
the loader on the CONFT Cpyr payload and writes tests/golden/map-cell-node.vectors (144 lines PASS).
Host models, not original code: func_8001010C/func_8001047C (psx-spx GTE semantics, the same model
as Gte.cs) and a C transcription of the func_80049F4C inline asm. Transferred to the port by the new
MapCellNodeDrawTests: 72 draw scenarios (42 packets, 30 culled: quad/billboard, POLY_GT4/FT4,
ABR 1/2, backface on/off, near cull, split width, camera sweeps, animated 20-frame record), 5 window
scenarios (walk order, key gate, mask gate, reap trigger and reaped node) and the Cpyr records plus
the FNV-1a hashes of both VRAM regions. C-only: none of the listed cases. square-draw is exactly the
production frame (eye, rotation, cell, clock, node), so the production packet above equals the
original C output.

Tests (Retail Assets build --no-incremental rc 0; Gpu build --no-incremental rc 0; filtered,
Failed/Passed/Skipped, rc): MapLightGridTests 0/6/0, 0; MapCellNodeDrawTests 0/3/0, 0;
MapLightRequestTests 0/1/0, 0; LaserMuzzleBeamTests 0/9/0, 0; MuzzleEffectGeometryTests 0/8/0, 0;
EnemyBoltAndMuzzleTests 0/8/0, 0; LevelSceneRasterGoldenTests 0/53/0, 0 (49 + the new 4-case
attribution theory); PeriodicParticleEmitterTests 0/71/0, 0; Kind59GlowActorTests 0/5/0, 0;
EmitterParticleLightTests 0/5/0, 0; PlayerSecondaryEffectTests 0/10/0, 0; filter Beam 0/71/0, 0;
LevelSceneTests 0/5/0, 0; LevelSceneGapTests 0/7/0, 0; LevelSceneRetirementTests 0/5/0, 0;
SecondPlayerWeaponTests 0/9/0, 0; DomePatchShadedDrawTests 0/1/0, 0; ResupplyDrawPassTests 0/4/0, 0;
NearPlayerArmSpriteTests 0/2/0, 0; EnemyWeaponRayMuzzleTests 0/3/0, 0; SkyCaptainPrimaryBeamTests
0/1/0, 0; filter TextureBank 0/10/0, 0; filter Vram 0/6/0, 0; RpnsShortBranchTests 0/3/0, 0;
SplitScreenViewTests 0/20/0, 0. Gpu: SceneCommandEmitterTests 0/3/0, 0; GpuLevelSessionTests
0/18/0, 0; VramTextureCacheTests 0/5/0, 0; ReferenceRasterizerTests 0/10/0, 0. No GPU pin moved.

Test adjustments: Kind59GlowActorTests classified every 13-word 0x3E packet as a gDrawRibbonList
ribbon; the map-cell POLY_GT4 light packets share that code, so the ribbon order check now excludes
LevelScene.MapCellNodePackets (it was red 1/4/0 before). LaserMuzzleBeamTests: comment only.

Goldens: with only the map-cell layer switched off (Cpyr upload kept) the unchanged
LevelSceneRasterGoldenTests passed 0/49/0 rc 0 and PeriodicParticleEmitterTests 0/71/0 rc 0, so the
atlas upload moves nothing and every moved digest is the drawn light. All moved pins are frame-120
renders of the deterministic replay whose Square presses leave muzzle lights alive in the view; no
frame-0 digest moved (CONFT 70826077..., OVMP 82DE32DF.../DE8B5203... unchanged), and the CONFT orbit
frame 120 (6089F4B0...) does not move because no light pixel lands in that view. The new theory
TheMapCellLightLayerAloneMovesTheFrame120Digests pins old (layer off) and new (layer on) for the
four primary frames. old -> new (34 distinct values; the first test that pins each):
- `A81B74AAB6188F19523BFA9822A59E630EF7D818DCBD56EB857B0BAF2BA520C0` -> `3DD82C463E4032024EAC52CB38243CA21C9BCA85D360A5767B6C667C45305658` (ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone(orbit:False,configuration:default); also PeriodicParticleEmitterTests)
- `389407E7EA6400D2767177D509F9F92410C36E23089710889567C88EB4AC42FC` -> `7105B3554AD9923663AFAEF8DCF0FCB33D00D5557B2E42105043D67D4DF26358` (ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone(orbit:False,configuration:default); also PeriodicParticleEmitterTests)
- `0F2596E4F3F0441C557190FCB5983E53D77FEB2DFC7D5B8199AEDBD44EA809BB` -> `29FE7159CC68FE073864E679AEF733A08EE80DA733B685CD3AF0B254F68C74A0` (ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone(orbit:False,configuration:no-props-animated))
- `784116A76DE05856F286ADBA9EC32970EEA15B8DDC77F27137E29F6967E2CDEC` -> `74DAC3AD5670E28EABF92E1EE113100EA9EF6B5817081E494B3C4B2D1774B4A1` (ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone(orbit:False,configuration:no-props-animated))
- `DD95ECF11D3604D4ED2869C8CABAA8B1FF94DFFBD725345FB66697508A5E2EB2` -> `DDA91743BAA4C46D13673F5040BABCB05BEB72F66E140713C3C79B4E67A60025` (ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone(orbit:False,configuration:no-props-animated-blend-on))
- `8688506E4428AEB9BEAA573743337383D3ABE99128BA5EF4A8F5F07073A710DF` -> `11A4D3A3D8B971688FC05233C961489535F3DB98F979E61B5859F0E6F3949CFD` (ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone(orbit:False,configuration:no-props-animated-blend-on))
- `929E249736CACF449D366B2F3BA6B4489F3E8FEF098522D30C21536D102906D0` -> `39C100F168BFB604D69DDD210F9A4FE2030C35C59E307027927016BFFA625472` (ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone(orbit:False,configuration:no-props-frozen))
- `56135B39AE97F1D007EA7F17B430D804A28FA93F1E28D0D7EDD13A62FB047C45` -> `E627A9267A389655051246293ACA0963E2B460C85BEAEB45BA715E979052653B` (ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone(orbit:False,configuration:no-props-frozen))
- `FACBC6FFB570A8F5FA32852519824C26905646048503980AFA768D7D1CDBF511` -> `C9EFBA0A9919E45A4C72BC80A0857671488FFAB8A7C29E7480C213C5DE370C93` (ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone(orbit:False,configuration:no-props-frozen-blend-on))
- `9E8A0CBBAD29D15C503489A992F0DC86C5C3AB33E5B5A12C802FEEE272E2A741` -> `9739D903DB73467A0CDC09B67B1646FDADD1DDA6407AC82E47BF622FDC5032DA` (ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone(orbit:False,configuration:no-props-frozen-blend-on))
- `75E133A296F507963DBB92B074957F22819B45AFB0BA94204374D34345F46429` -> `13820B0860C4975F92FBB8E5ED7791AD68D277F02B3278F905017FA863452BAE` (ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone(orbit:False,configuration:no-semi-blend))
- `024D0B8DD6BC857CF779EF3DD96DED28AC214B2BBB64C10CABEDD802F75662DE` -> `A95B7326C2BC7ABB6C1E011266201D42A3F3E3935FE78510B5015A45C292E791` (ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone(orbit:False,configuration:no-semi-blend))
- `708E777CDDD43C8062E18650BAFAA074AC7D780FD93E324912B43C18B79076A6` -> `AE882AFA5C4820BC304172AF73A8A90D76860DEA5D938C6626762AE7379D2612` (ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone(orbit:False,configuration:no-texture-animations))
- `9F4FE9CEA42BA7862E585EDDD54D94FCE8FF1B8A49806BD01B50FECE812F45B0` -> `17D3896AD19D3F828704CE5354D18889C7010FD46266B9AD408EA9A8BD87A1B2` (ConftFrame120DigestsDifferFromThePreTodo180DigestsByThePointTilesAlone(orbit:False,configuration:no-texture-animations))
- `B279330ED80B394C6D8177978B15D577D89B3E1B47755087F855B9EB30AAC6BD` -> `36B7EE85C98E31900D89B0830C529C31269D7B911D28772F288E0AD36174B13D` (LevelSceneRgbMatchesBaselineSha256AcrossDeterministicPlay(orbit:False,zone:3,expectedMission:OVMP.MIS))
- `D39F6EDC9385EAC0EE30E48BAD0CC9D0FC069BE07B55141F8D5D7AD3A0DAD352` -> `51C9203AF2096B63403B0F28020DCD56C47615E6F21822A46CD4591DC14FF8DC` (LevelSceneRgbMatchesBaselineSha256AcrossDeterministicPlay(orbit:True,zone:3,expectedMission:OVMP.MIS); also PeriodicParticleEmitterTests)
- `045ADCE43415D1DC0DAB16CFC5E624067DB5B9E5B217A4854E804DC3E2E15F41` -> `933A16A0BA78C5C3FB27DC74CEE0B9A04B973D076AF0F1EDE3DF4CF0FDC74799` (RetiringKind5DLightObjectMarkersAloneMovesTheFrame120Digests(orbit:False,zone:0,expectedMission:CONFT.MIS,expectedChangedPixels:23))
- `BC598F02E4057BC23725C77B2E11DFD105CCD83CC22B01A20C6C00EA2B52A0F9` -> `DE9BBC82F3E35971F50A0BB38DAA8A1A1AEABC3AF588F6D9C333179A0C0AB15B` (RetiringKind5DLightObjectMarkersAloneMovesTheFrame120Digests(orbit:False,zone:3,expectedMission:OVMP.MIS,expectedChangedPixels:196))
- `8056B35931923B7AB631F1B11DE45367726D314EF74E3E860B1D986E71B1E19B` -> `7095E5683433F04E280EC2CFC335EC84E40E87D9E9F9E08DFA97E1F6DEFDCD8F` (RetiringKind5DLightObjectMarkersAloneMovesTheFrame120Digests(orbit:True,zone:3,expectedMission:OVMP.MIS,expectedChangedPixels:216))
- `829490BD7CACD691F256154F52EF32DDF50C70205811CE0EDB3B8B24DA6BDF17` -> `471253E93CB2C3A3AFAAB3977EF3D2E58F794ADC789F46E632AB4767AD0AEE73` (TheOvpmpFrame120DigestDeltaIsTheUvOffsetSpawnSeedOfTheLiveCsacUnitsAlone(orbit:False))
- `1443E44286414570EB3E700C29BBA93A5BA0E0F98FD3F146F0B9E8B4D68E8B70` -> `C87B66B88B3543A90E1B4B52F0C02534FD36DAFCB4713796E03A669E30183A82` (TheOvpmpFrame120DigestDeltaIsTheUvOffsetSpawnSeedOfTheLiveCsacUnitsAlone(orbit:True))
- `FD33AD08B42A8AF46379579529F54A771257989D8F3F0E519586A46A39DEEFB8` -> `C66A48C5891317BC01610803C108F880B0358CF2F5EA8128080C843AA658D752` (TheRecordDrivenPitchAndBoomAloneMoveTheChaseDigests(zone:0,expectedMission:CONFT.MIS))
- `1E50EF310C6DCF58983BBB341722274B3A6A837D145B5247C34E92277F00E560` -> `8AB0A8FF9166C9E0913C0438274F09E0B137C2B9E10927AA2774EAC18FC4E571` (TheRecordDrivenPitchAndBoomAloneMoveTheChaseDigests(zone:0,expectedMission:CONFT.MIS))
- `6A0C0FA04CA2CB5E67A6AD21240EB5CDE36BE6949DBBECA59F98E19C7FF841E1` -> `276B12D5AD9EB2AE026552D7F1895A82777D7CA1D957CAFF69D2E2256BBE98C0` (TheRecordDrivenPitchAndBoomAloneMoveTheChaseDigests(zone:0,expectedMission:CONFT.MIS))
- `CFBC843B133DB1AE310A2863ADF99C02772AB73609D724D2EEE8DA26A0BB3C1A` -> `2194FCA26CAAACF8CDFB92FC56BB2F4E7F5747AE4F03A4326BC43B1BCD3C25A2` (TheRecordDrivenPitchAndBoomAloneMoveTheChaseDigests(zone:3,expectedMission:OVMP.MIS))
- `D755431F3F76E6063436FBEB7AE8726AD3845CD90FCF39E89B371657EC0A66B2` -> `CD1F457E4071C0911D6F1DF8A1127BBDE6ECCE417BAAE260AFDAFC80EE43ADA9` (TheRecordDrivenPitchAndBoomAloneMoveTheChaseDigests(zone:3,expectedMission:OVMP.MIS))
- `4BF5A3EB1AC28A617F6CE84DB81FD537BBDBCF7F100706FACF98B380FCFAD336` -> `3834D526A6A379CF7D9A5C8E1654C583EA39DF12FC2DEB2DFE41B7B653572005` (TheRecordDrivenPitchAndBoomAloneMoveTheChaseDigests(zone:3,expectedMission:OVMP.MIS))
- `BBFC5F9577F5857C91B9DCC29382B952C92BD011F85AB0025B44E571F8A7D7A4` -> `7876213B0BC70340DD180D5761E4F9A386BDDC30A3CFBF2D198595D279D6D0E6` (TheRoundWordStrategyLevelAloneMovesTheFrame120Digests(orbit:False,zone:0,expectedMission:CONFT.MIS))
- `1C286E09D258704D656B30ACA64BDFEF1A7DF193926DA6A50A263DD3578B395F` -> `CE0BFA79C44F5102BAF86E467412B629005C4932A909329A8B416D5209CFCA33` (TheRoundWordStrategyLevelAloneMovesTheFrame120Digests(orbit:False,zone:3,expectedMission:OVMP.MIS))
- `DB5F05FB0F8357624119183E276340A4617506686F50312B55D5DB6487D2E837` -> `DA1DDF0A5A391D283C7AC16F2E199A932D0536C4B9A759B839C48261E1E2D0F9` (WithoutTextureAnimationsTheSameReplayReproducesTheIntegrationDigests(orbit:False,zone:3,expectedMission:OVMP.MIS))
- `8E2AB503EF1E3C91B35C6DB55F3BAFA937993CA5E2C54075027DC8B75342B9E5` -> `F47366259008B26ADC5F6DDE1324D5F3ED6533729C71A0A436CA494FEF66DB37` (WithoutTextureAnimationsTheSameReplayReproducesTheIntegrationDigests(orbit:True,zone:3,expectedMission:OVMP.MIS))
- `3C3A4D6B1D9CAFD9C501DA1E79E6DD9C7E007CDCFE9E1123DFE6E36784F926F3` -> `6617E2FB31757EC0A0CE4065662642658917BD31B5935CE6B15B74D6CB8158C9` (WithoutTheSemiBlendTheSameReplayReproducesThePreBlendDigests(orbit:False,zone:3,expectedMission:OVMP.MIS))
- `626AA6EE8B5A760EA73346F56DC5FCB3C776F946692C692D6D4E2287538E1D4D` -> `5AB300C58E95D1547D8232F34DA511DFF6311322ABB639DA50AE1D684A737CAA` (WithoutTheSemiBlendTheSameReplayReproducesThePreBlendDigests(orbit:True,zone:3,expectedMission:OVMP.MIS))
- `CEBD7E119BC3941851F69AF24D49880A67CB41736934D9BFA57BBDA140A52DF8` -> `A23DD41424466290787BFA11FB31ED4E1D70F9D343FDADBD195618C455746DE2` (PeriodicParticleEmitterTests)

Mutations (each rebuilt --no-incremental, filtered run red, file restored byte-identically,
rebuilt --no-incremental, green MapLightGridTests 0/6/0 rc 0 and MapCellNodeDrawTests 0/3/0 rc 0):
- kind gate (LevelWeapons.cs:2400 SpawnKind -> 0x5E): MapLightGridTests 2/4/0 rc 1 (both
  production tests, the new draw test included); MapCellNodeDrawTests 0/3/0 rc 0 (asset-free
  replays, no spawn involved). LevelWeapons.cs SHA-256
  1addc29c96e323213eabe5f20692b2c5935e58d29794838b5c2bf4efe937b4da ->
  1addc29c96e323213eabe5f20692b2c5935e58d29794838b5c2bf4efe937b4da.
- grid insertion (MapLightGrid.cs:253 cell axes swapped): MapLightGridTests 5/1/0 rc 1;
  MapCellNodeDrawTests 1/2/0 rc 1 (window walk). MapLightGrid.cs SHA-256
  d6d861dc97c2490661e3010487cc098b1fec51777d1beb2bcfc5cf69be101d22 ->
  d6d861dc97c2490661e3010487cc098b1fec51777d1beb2bcfc5cf69be101d22.
- draw hook (LevelScene.cs:5247 DrawCellWindowObjects(lightGrid -> null): MapLightGridTests 1/5/0
  rc 1 (the draw test); MapCellNodeDrawTests 0/3/0 rc 0. LevelScene.cs SHA-256
  49902aa29596bf16b038ea53ffc4ab44e9f927ce9f0fe52f643eaf4c43a2634f ->
  49902aa29596bf16b038ea53ffc4ab44e9f927ce9f0fe52f643eaf4c43a2634f.
- gDrawMapCellNode packet (MapCellNodeDraw.cs:294 code 0x3E000000 -> 0x3C000000):
  MapLightGridTests 1/5/0 rc 1; MapCellNodeDrawTests 1/2/0 rc 1 (draw replay).
- gDrawCellWindowObjects mask gate (MapCellNodeDraw.cs:83 != 0 -> == 0): MapLightGridTests 1/5/0
  rc 1; MapCellNodeDrawTests 1/2/0 rc 1 (window walk). MapCellNodeDraw.cs SHA-256 for both
  7c661389aeedda9be2d83a4cf8cb3b3e4e0cb261f58b1ef2b22574cb1e22b910 ->
  7c661389aeedda9be2d83a4cf8cb3b3e4e0cb261f58b1ef2b22574cb1e22b910.
- Cpyr stamp (SpriteDescriptorTable.cs:144 col << 6 -> col << 5): MapLightGridTests 1/5/0 rc 1;
  MapCellNodeDrawTests 1/2/0 rc 1 (CpyrAtlasLoadMatchesTheOriginalC). SpriteDescriptorTable.cs
  SHA-256 89d081b2374ea7b0426040735440bdfc82329910a1c8f572a6f375be8e7891dd ->
  89d081b2374ea7b0426040735440bdfc82329910a1c8f572a6f375be8e7891dd.

Not attempted: the gUpdateObjectLights motion integration (gUpdateObjectLights.c:64-119) stays
in ## Open. The PRNG stream is unchanged (no new func_80019668 call).

Additional seams beyond the brief's expected files: tests/FutureCop.Assets.Tests.csproj (copy
entry for map-cell-node.vectors), tests/golden/map-cell-node.vectors and tests/host/map-cell-node/
(host harness), tests/FutureCop.Assets.Tests/MapCellNodeDrawTests.cs (new class),
Kind59GlowActorTests.cs and PeriodicParticleEmitterTests.cs (classification fix and the four
moved digests above), src/FutureCop.View/SpriteDescriptorTable.cs and MapCellNodeDraw.cs (new).
