## Problem

When two static nodes share an ID, RPNS op 62 can hide or retire the wrong one. The port searches in load order. Retail visits the highest numbered cell first and stops at the first matching node there. This is a duplicate-ID fixture boundary, not a reported defect on a shipped map.

## Evidence

- PS1 `b0b3084d`: `src/game/gameplay-ai/gInterpretEntityScript.c:401-403` calls `gSendSceneNodeCommandById` (`func_800841C4`, `src/game/boot-frontend/gSendSceneNodeCommandById.c:51-106`). It walks cells backwards and each list forwards. `src/game/memory-resources/gLoadDeferredSceneAsset.c:53-59` passes `-1` to `gSpawnSceneNode` (`func_80083A10`, `src/game/gpu-2d-hud/gSpawnSceneNode.c:426-441`): static nodes append within a cell indexed by Z column plus width times X row.
- `tests/host/leaf_core_harness.c:366-383,404-427`, `test_node_command`, `@leaf 800841C4`: ID 7 occurs in cells 3 and 1. Hide changes only the interior match in cell 3; unlink retains its predecessor and the lower match.
- Port `53e9b96e`: `src/FutureCop.Game/RpnsScriptVm.cs:475` and `src/FutureCop.View/LevelScene.cs:1315-1318,3393-3403,3425-3451` route to `SceneNodeStateOf`, which returns the first non-retired match in `ObjectRegistry.SceneProps`. `src/FutureCop.Game/MapObjectRegistry.cs:1296-1321` appends in input order; bucket coordinates are already computed at `src/FutureCop.Game/MapObjectRegistry.cs:512-514`.
- `git grep -nE '([Dd]uplicate|[Hh]ighest[Cc]ell).*(SceneNode|SceneProp|[Oo]p62)|(SceneNode|SceneProp|[Oo]p62).*([Dd]uplicate|[Hh]ighest[Cc]ell)' -- tests` exits 1. `tests/FutureCop.Assets.Tests/SceneNodeCommandTests.cs:149-182,193-203` covers a unique node and builds dictionaries keyed by ID.

## Task

Resolve op-62 targets by descending bucket index, keeping static insertion order inside ties. Do not reorder the stored prop list, restrict lookup to the camera window or change the render pass.

## Acceptance

- Use valid type-`0x60` input records with models through `PlaceDeferredSceneAssets` on a scene with the op-62 hook bound. Load the lower-cell ID 7 first; put an unrelated head before ID 7 in the higher cell. Assert the resulting bound-centre buckets before sending commands via `RpnsScriptVm.Execute` as in `SceneNodeCommandTests.cs:43-61`.
- Hide and show only the higher match. Retire it with `0x19/0`, then target the survivor with `0x1A/7` (timer 42). Check identities independently of the lookup under test, including the unrelated head and actual render eligibility. In a same-cell control the first inserted duplicate wins.
- Reverting lookup to archive order must fail the cross-cell witness; reversing the whole list must fail the tie. Restore exactly, rebuild and rerun green.
