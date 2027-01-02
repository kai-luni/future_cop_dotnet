## Problem

Two visible ping-pong nodes can consume the right number of random words but receive each other's delays. The port steps static props in archive order; retail steps them in the order of the visible cells. A single-node or final-generator-state assertion cannot distinguish these orders.

## Evidence

- PS1 `b0b3084d`: `src/game/gpu-2d-hud/gDrawViewLayers.c:66-71` calls `gDrawCellWindowModels` (`func_80084398`, `src/game/renderer-scene/gDrawCellWindowModels.c:132-169,235-243`). The outer row and inner column walk follows bucket links; only visible, in-band, unfrozen ping-pong nodes with a nonzero timer can draw on reload. `src/game/gpu-2d-hud/gSpawnSceneNode.c:429-441` appends static nodes within their bucket.
- `gAdvanceSecondaryPrng` (`func_800196C4`, `src/game/utilities/gAdvanceSecondaryPrng.c:34-48`) supplies successive words. `tests/host/leaf_hundred_c_harness.c:138-146`, `main`, `@leaf 800196C4` pins the generator, not the order of its callers. `tests/FutureCop.Assets.Tests/SecondaryPrngTests.cs:15-18` already transfers the leaf.
- Port `53e9b96e`: `src/FutureCop.Game/MapObjectRegistry.cs:1200-1204,1299-1320` copies deferred props in load order. `src/FutureCop.View/LevelScene.cs:5710-5725,5736-5766` indexes a mask per prop but passes `_secondaryPrng.Next` to `src/FutureCop.View/SceneNodeState.cs:219-242` in that same order. `tools/FcMainMenu/MenuFlow.cs:1957` reaches the solo render pass.
- `git grep -nE 'SceneNodePasses.*(OrderBy|SequenceEqual)|[Pp]ing[Pp]ong.*([Bb]ucket|[Cc]ell[Oo]rder)' -- tests` exits 1. `tests/FutureCop.Assets.Tests/SceneNodePingPongTests.cs:57-97` exercises only OV 542. `tests/FutureCop.Assets.Tests/SceneNodeBandTests.cs:197` sorts IDs before comparison.

## Task

Step and submit static scene props in ascending window row, then column, preserving insertion order within each cell. Keep movers separate, leave the registry and command lookup order alone, and do not change either PRNG.

## Acceptance

- Build a controlled pair from the `CW/OV.MIS` node 542 pattern (type `0x60`, model 83, flags `0x30`). Give distinct IDs and place the later cell first in the input. Drive placement, show both and set delay 2 via op 62 (`0x1B/1`, `0x1A/127`). Prove different buckets, both mask intersections and both drawn passes in the same solo window before relying on the witness.
- Advance draw clocks 1 and 2 as in the existing test. With distinct low nibbles on the next two C-derived secondary words, assert each node's frame and `(word & 15) + 1` timer by identity, not just the next word. The earlier cell receives the first draw. Check stable same-cell order and that hiding one consumes no draw for it.
- Reverting to archive traversal must swap the observed timers and fail while the final stream cursor still agrees. Restore exactly, rebuild and rerun green. Distinguish this constructed pair from shipped single-node playback.
