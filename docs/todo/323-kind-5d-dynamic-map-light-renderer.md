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
