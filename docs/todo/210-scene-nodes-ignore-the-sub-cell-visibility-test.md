## Problem

The node pass draws every node in a cell whose mask is non-zero, while the original additionally requires
the node's own sub-cell band to intersect that mask. Nodes whose footprint falls in a masked-out corner of
the cell are drawn although the original skips them.

## Evidence

- Original: `src/game/renderer-scene/gDrawCellWindowModels.c:153` tests `mask & o->unk4E`; the band word is
  built at `src/game/gpu-2d-hud/gSpawnSceneNode.c:358-431` from the model's rotated extents with the
  `lo`/`hi` fold, and stored on the node.
- Port: `src/FutureCop.View/LevelScene.cs:3194` tests only `window[...].Mask == 0`.
- Measurement with the C formula applied to the port's cell windows: 1516 of 3760 in-window node visits
  fail the band test on CONFT and 3736 of 9992 on HK.

## Task

Build each node's band word from its model extents as the C does and add the intersection test to the
draw pass, keeping the existing visible-prop counter's meaning.

## Acceptance

- A node whose band misses the cell mask is not drawn; a neighbouring node with an intersecting band is.
- The existing `VisibleSceneProps` counter keeps its current meaning and a separate counter reports the
  nodes actually drawn.
- Removing the band test turns the regression RED.

## Status

DONE: delivered by commit `37686c6`; the acceptance is proven by
`tests/FutureCop.Assets.Tests/SceneNodeBandTests.cs`.
