## Problem

The ping-pong animation mode of a scene node reloads its countdown from the primary PRNG instead of the
secondary one, which would also shift every later draw of the primary sequence.

## Evidence

- Original: `src/game/renderer-scene/gDrawCellWindowModels.c:163,166` reload the ping-pong delay from
  `func_800196C4` (the secondary stream, `src/game/utilities/gAdvanceSecondaryPrng.c`) with `& 0x7F` and `& 0xF`.
- Port: `LevelScene.RenderPassBody` passes `_csacSpawner.Random.Next` (the primary stream
  `func_80019668`) to `SceneNodeState.StepFrame`, although the port's own parameter comment in
  `src/FutureCop.View/SceneNodeState.cs` (`random`) names `func_800196C4`.
- Data: no shipped scene node reaches the mode. A scan of all 14 level missions on the retail disc
  (748 scene nodes) finds one node with flag `0x20`, OV node 542 (flags `0x30`, rate 0, so delay 0);
  the only command that could give it a delay is op 62 mode `0x1A` (`src/game/boot-frontend/gSendSceneNodeCommandById.c`), and
  all 22 op-62 calls in OV's RPNS pool use mode `0x1B` (show/hide), so its delay stays 0 and
  `StepFrame` returns before the ping-pong branch.

## Task

Give the scene-node pass a secondary PRNG stream matching `func_800196C4` and use it for the ping-pong
reload.

## Acceptance

- The ping-pong reload draws from a secondary stream separate from the primary one.
- The primary sequence is unchanged.

## Status

TODO.
