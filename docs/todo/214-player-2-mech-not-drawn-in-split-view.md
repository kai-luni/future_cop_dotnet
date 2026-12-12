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
- The mech a split pass does not view is hidden while that player's info `+0x324` is positive: player
  1's pass sets entity `+0x24` bit `0x20` on player 2 (`src/game/boot-frontend/gRunSessionFrame.c:239-243`,
  cleared again at `:261-264`) and player 2's pass sets it on player 1 (`:278-282`, cleared at
  `:309-312`); the base handler skips the draw of an entity carrying that bit
  (`src/game/gameplay-ai/gEntityBaseHandler.c:83-87`). The viewed mech of a pass and the solo frame are
  never hidden. `+0x324` is the timer `gApplyPlayerResupply.c:179` sets to `0x34BC`
  (`gUpdatePlayerEntity.c`, decremented last).
- A solo frame stays byte-identical.

## Status

IN_PROGRESS (task/1212b-214)
