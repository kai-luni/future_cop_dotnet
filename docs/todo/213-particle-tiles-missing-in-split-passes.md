## Problem

In a two-player split frame neither sub-screen draws the kind-`0x5E` periodic particle point tiles; the
emitters only show in a solo frame.

## Evidence

- Port: `LevelScene.QueuePeriodicParticles` and `LevelSceneParticles.ProjectPointTile`
  (`src/FutureCop.View/LevelSceneParticles.cs`) still project with the solo OFX `0xA0 << 16`, the full
  `0x140` width and `MechWorld` as the origin, and write without a sub-screen offset. `RenderPassBody`
  in `src/FutureCop.View/LevelScene.cs` therefore only queues them when `pass.PlayerCount == 1`, so both
  split passes skip them.
- Original: the split frame sets `gSetGeomOffsetAndH(0x50, ...)` when `gPlayerCount != 1`
  (`src/game/boot-frontend/gRunScreenModule.c:80`) and draws each player's region pass into its own
  `0xA0`-wide draw area (`src/game/gpu-2d-hud/gSubmitRenderFrame.c:251-289`); the particle tiles are part of that pass.

## Task

Project the point tiles with the pass OFX, width and origin, offset them once by `pass.OffsetX` and clip
them to the pass draw area, then drop the `PlayerCount == 1` guard.

## Acceptance

- In a two-player split frame live kind-`0x5E` emitters produce point tiles in both sub-screens: pass 0
  in the left half and pass 1 in the right half, each projected with its pass OFX/width, offset once by
  `pass.OffsetX` and clipped to its own draw area.
- A solo frame stays byte-identical.

## Status

BLOCKED: PR #62 owns src/FutureCop.View/LevelSceneParticles.cs.
