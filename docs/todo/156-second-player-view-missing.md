## Problem

A two-player session updates both players but renders only player 1's view. Player 2 can move and buy units, but cannot see the level from their own camera. The two-player simulation from todo 100 is accepted separately; the second view is deferred to this todo.

## Evidence

- Retail `gRunSessionFrame.c:236-251,274-289` selects each player's view and draws its region pass and HUD separately.
- `src/FutureCop.View/LevelScene.cs`, `AdvanceSplitFrame`, runs both players' simulation without a second view pass. `tools/FcMainMenu/MenuFlow.cs`, `BuildHud(1)`, can assemble player 2's HUD data but does not draw it.
- `SplitScreenFrameDriverTests` covers player 2's movement and purchase in the real menu-driven session; this is not evidence that a second view is visible.

## Task

Render player 2's camera view and HUD alongside player 1's in the existing two-player host, following the retail viewport layout. Render both views from the same simulation frame without stepping either player twice.

## Acceptance

- A retail CONFT two-player session renders two visible views through the production renderer. With the players at different positions and headings, the two views follow their own players and show the corresponding HUD data.
- A regression fails if the second view is absent or reuses player 1's camera or HUD, and a solo session still renders one unchanged view. Verify the split layout in the running window.
