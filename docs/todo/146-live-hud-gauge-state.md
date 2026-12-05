## Problem

The live armour bar gets its value and scale from health, but its colour flag is fed a constant gauge state of 2. It therefore cannot select the original below-threshold colour from the gameplay gauge transition.

## Evidence

- C: `src/game/gameplay-ai/gInitPlayerUnit.c:10,249` initializes the gauge at player-state `+0x54`. `src/game/gpu-2d-hud/gInitHudGauge.c:4-12,39-57` places the state at gauge `+0x10`, i.e. player-state `+0x64`. `gSetEntityGaugeValue.c:49-64` updates that byte, and `gDrawInGameHud.c:192-200` passes `value64 < 2` to both bar variants.
- C host: `tests/host/leaf_extra_harness.c:1111` (`@leaf 8005A0C4`) and `tests/host/leaf_fewmore_b_harness.c:597` (`@leaf 8005A190`) pin gauge initialization and transitions. Initialization and updating differ at the exact limit.
- Port: `src/FutureCop.View/LevelScene.cs:1855-1869` has an edge-sound state; `tools/FcMainMenu/MenuFlow.cs:527,561-567` sets `Value64` to 2 by default and does not replace it from the scene. The consumer already exists at `src/FutureCop.View/HudDraw.cs:244-245`. `git grep -nE 'Value64|BarFullFlag' -- tests` finds direct HUD fixtures, not a live feed assertion. `PlayerHitFeedbackSceneTests.cs:162` checks the sound edge, not the draw parameter.

## Task

Feed `Value64` from the live player gauge state through the existing menu/scene HUD assembly. Preserve the C initialization and update thresholds and do not duplicate or change the edge-sound behavior.

## Acceptance

- Drive the live HUD assembly through a health drop crossing the limit and a recovery. Assert the emitted bar flag flips and returns, without supplying `Value64` manually. Check the original equality boundary through the appropriate initialization and update paths.
- Preserve the existing HUD vectors and gauge-sound regression. Do not claim a visual playtest from recorded draw arguments alone.
