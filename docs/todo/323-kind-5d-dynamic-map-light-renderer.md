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

- This is only a request-retention slice: no grid or renderer has been ported. Implement allocation
  and pool/lifetime behavior (`gAllocLightGrid.c:46-59`, `gSpawnDynamicLightEffect.c:48-64`,
  `gSpawnDynamicLightNode.c:108-169,182-185`, `gFreeLightGridNode.c` and `gReapExpiredLightNodes.c`).
  The retained request is a spawn-time snapshot, not the evolving state of `gUpdateObjectLights.c:64-119`.
- Port per-frame relinking, five points and subcell mask (`gUpdateDynamicLightNode.c:104-175`,
  `gTransformS16PointArray.c:68-95`, `gBuildSubcellMask.c:40-69`), with a host C parity harness;
  preserve the explicitly excluded PRNG draws. The `unk14` expression at
  `gUpdateDynamicLightNode.c:135-136` selects the larger extent for ordinary non-overflowing
  inputs, despite that file's prose at :63 describing the smaller one.
- Port the cell-window and textured primitive draw (`gDrawCellWindowObjects.c:71-91`,
  `gDrawMapCellNode.c:176-352`), including descriptor lookup and real PS1 packet/texture behavior;
  add the requested production-path grid/draw/expiry regression and four mutation witnesses.
  Re-record only demonstrably affected raster pins and retain unrelated pins.
- Shared particle/static/actor light callers remain out of scope. Lead-owned full Retail Assets/Gpu
  suites and asset-free CI are pending; Kai's Square/Cross visible check remains pending.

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
