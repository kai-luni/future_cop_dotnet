## Problem

Scene nodes (`Cact` type `0x60`) that the original keeps hidden are drawn by the port: the draw pass
tests only the cell mask, never the node's hide bit.

## Evidence

- Original: `src/game/renderer-scene/gDrawCellWindowModels.c:150` opens the node body with
  `if (!(o->flags & 0x10)) {`, so a node with bit `0x10` set is skipped. The byte is copied from the
  record's `+0x1D` by `gSpawnSceneNode.c:246` (`node->flags4C = req->unk1D`) and toggled by script
  command `0x1B` (`gSendSceneNodeCommandById.c`).
- Port: `src/FutureCop.View/LevelScene.cs:3183-3208` tests `window[...].Mask == 0` only; the byte is
  available as `SceneProp.Flags` (`(byte)Record.U8(0x1D)`) but never consulted.
- Data: OV nodes 534-543 ship with the hide bit set.

## Task

Skip a scene node whose hide bit is set in the production draw pass, keeping the bit readable so the
script command can flip it.

## Acceptance

- Rendering OV does not draw nodes 534-543; a neighbouring node without the bit is still drawn.
- Removing the bit test turns the regression RED.
- The placed-prop and mover branches are unchanged and their tests stay green.

## Status

DONE: delivered by commit `ee712e0`; the acceptance is proven by
`tests/FutureCop.Assets.Tests/SceneNodeVisibilityTests.cs`.
