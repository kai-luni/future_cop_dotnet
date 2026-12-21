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

- The draw is still unported: gDrawCellWindowObjects (gDrawCellWindowObjects.c:71-98 - the 5x5
  cell window walk, the gLightGridLastCleanupTime + 0x4B0 reap trigger at :71-74 and the
  unk4/mask draw gate at :84-91) and gDrawMapCellNode (gDrawMapCellNode.c:176-352 - billboard and
  quad paths, the GTE transform/projection/frustum helpers func_8001010C/func_80019D90/
  func_80019E70/func_8001047C/func_80049F4C/func_80049EF8, the D_8009F77C animated-descriptor
  records that gBuildSpriteDescTable builds from the same Cpyr atlas, and the prim-pool packet
  emission). Their caller func_80066E98 and its 25-entry mask table are also unported. No raster
  digest moved because nothing draws yet; the acceptance "emits gDrawMapCellNode output while
  alive", the draw mutation witness and Kai's Square/Cross visible checks remain open.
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
- Lead-owned full Retail Assets/Gpu suites and asset-free CI are pending; Kai's Square/Cross
  visible check remains pending (nothing draws yet).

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
