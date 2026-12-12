## Problem

In a two-player split frame neither sub-screen shows player 2's mech: the port draws only player 1's mech
in both passes.

## Evidence

- Original: `src/game/boot-frontend/gRunSessionFrame.c:236-313` runs one region pass per player after
  `gSelectViewRecord`, and the other player's mech is one more entity of that view's region pass;
  `src/game/gpu-2d-hud/gPlacePlayerViews.c` places both players' view objects.
- Port: `LevelScene.RenderPassBody` (`src/FutureCop.View/LevelScene.cs`) places only player 1's mech,
  `MechWorld` relative to the pass origin; player 2's body is never queued in either pass.

## Task

Queue the other player's mech in each split pass at its own world position and heading, through the same
entity path as the rest of the view.

## Acceptance

- In a CONFT two-player split frame both sub-screens show both mechs at their own world positions and
  headings.
- A solo frame stays byte-identical.

## Status

TODO.
