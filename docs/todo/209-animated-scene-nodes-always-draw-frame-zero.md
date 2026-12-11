## Problem

Animated scene nodes always draw their first vertex frame, because the port ignores the frame rate, the
ping-pong and triangle-wave modes and the frame clock.

## Evidence

- Original: `src/game/renderer-scene/gDrawCellWindowModels.c:154-183` picks `s` from `gFrameTime`,
  `o->unk4D` and the model's frame count, folding the triangle wave at `s >= n` with
  `k = n - 2; s = k - (s - n)`, and calls `gSetModelFrame(o, s)` only when `s` differs from `o->unk48`.
- Port: `src/FutureCop.View/LevelScene.cs:3197,3204` always use `propModel.Vertices[1]`.
- Data: HK 45 nodes with 9 frames each, M3A 12, JOKE and SLIM 6 each; the frame count is the model
  header's low 16 bits.

## Task

Implement the frame selection for the plain, ping-pong and triangle-wave modes and draw the selected
vertex set, tracking the current frame per node.

## Acceptance

- For an HK node with a known rate the drawn vertex set follows the C formula over the clock and equals
  frame 0 at `t = 0`.
- Forcing frame 0 turns the regression RED.
- Cases whose frame-to-vertex-set mapping is ambiguous (M3A model 42 has 6 vertex frames and 12 bound
  records) are implemented only where proven, and the rest are reported as open.
- No golden digest changes; a change is a finding, not a fixture update.

## Status

DONE: delivered by commit `cf2af7a`; the acceptance is proven by
`tests/FutureCop.Assets.Tests/SceneNodeAnimationTests.cs`.
