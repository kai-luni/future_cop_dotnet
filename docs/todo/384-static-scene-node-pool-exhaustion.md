## Problem

An overfull mission can admit a 251st static scene prop and consume random angles for it. Retail fails allocation before placing that prop. This is a controlled capacity case, not a claim that CONFT exhausts the pool.

## Evidence

- PS1 `b0b3084d`: `src/game/renderer-scene/gInitSceneNodeAndVoicePools.c:50-60` (`func_8008347C`) requests `0xFA` slots of `0x5C` bytes. `tests/host/leaf_flow_harness.c:1043-1064`, `test_scene_init`, `@leaf 8008347C`, checks the allocation arguments. `src/game/memory-resources/gCreateFixedPool.c:51-66` links all slots; `src/game/memory-resources/gTakeFixedPoolSlot.c:40-48` returns null on exhaustion.
- `src/game/memory-resources/gLoadActorChunk.c:109-110` routes type `0x60` to `src/game/memory-resources/gLoadDeferredSceneAsset.c:48-59`, which passes lifetime -1. `src/game/gpu-2d-hud/gSpawnSceneNode.c:236-243,266-272,293-326` (`func_80083A10`) tries once more after `gReclaimStaleSceneNodes(frameTime - 0x5DC, 1)` and returns zero before ground or random work if still full. Static nodes carry `0x80`.
- `src/game/platform/gReclaimStaleSceneNodes.c:55-94` (`func_80083834`) stops a cell at that flag. `tests/host/leaf_render_harness.c:1451-1510`, `test_80083834`, `@leaf 80083834`, distinguishes protected nodes from expiring ones.
- Port `53e9b96e`: `src/FutureCop.View/LevelScene.cs:1118-1120,5701-5724` places and visits the props. `src/FutureCop.Game/MapObjectRegistry.cs:1290-1321` appends every eligible record; `:500-518` resolves random angles. `git grep -nE 'gInitSceneNodeAndVoicePools|8008347C|gReclaimStaleSceneNodes|80083834' -- tests` exits 1. `tests/FutureCop.Assets.Tests/DeferredScenePropTests.cs:41,213,256` checks smaller lists. Disc `PA/CONFT.MIS`, tACT `0x17C7D0`: ID 83, type `0x60`, Cobj 55.

## Task

Bound static placement at the mission pool's admission point, before constructing a `SceneProp`. Preserve input order and reset capacity on reload. For a static-only load the retry cannot evict a protected node. Keep timed-node reclamation and channel cleanup as C-only cases here; do not implement a second animation or voice pass.

## Acceptance

- Feed valid, uniquely identified variants of the disc record through `PlaceDeferredSceneAssets` with a resolvable model. Exercise 249, 250 and 251 eligible records with unrelated records interleaved. At capacity retain the first 250, including the first in a shared cell; no eviction and no scene-node lookup result or render entry for the rejected ID.
- Use a negative yaw and normal ground alignment on the extra request. Compare height-query count and the next primary random word to the 250-record control. The rejected record must affect neither. A fresh placement after reload admits records again.
- Check the real scene draw list, not just the method result. Bypassing admission or moving it after angle selection must turn a regression red; restore exactly, rebuild and rerun. Keep the existing CONFT count of 89.
