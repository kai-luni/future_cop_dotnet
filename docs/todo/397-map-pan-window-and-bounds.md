## Problem

Opening the solo map stops world updates but also discards directional input for the map itself. Retail moves a saved view centre while the world is suspended, clamps it to the level and marks the visible window on the minimap.

## Evidence

- PS1 `b0b3084dbdc67f316ce746b6da90429d120397e7`: `src/game/gameplay-ai/gRunSoloSessionFrame.c:135-155,168-188` saves the player's position and clears both pan rates on toggle. The map call is outside the active-world block. `src/game/boot-frontend/gRunMapScreenOnScratch.c:54` calls `gUpdateMapScreenView` (`func_800267C8`); `src/game/boot-frontend/gUpdateMapScreenView.c:288-352` recentres before translation, integrates signed rates only with panel selection negative, then draws using `+0x304`.
- `src/game/gpu-2d-hud/gDrawMapView.c:93-108,137-154` (`func_8006680C`) clamps the saved vector in place with half-width `0x20000` for one player or `0x10000` for two, then emits a `0x7fff` window rectangle. `src/game/gameplay-ai/gClampMapViewToBounds.c:41-80` uses half-width minus `0x4000` for Z but fixed `0x14000` for X. `tests/host/leaf_more_harness.c:161-171,184-196`, `test_map`, `@leaf 800665E8` covers this exact helper.
- Port `53e9b96eb008485dc19e452cbb73029c1f5f2f16`: `tools/FcMainMenu/MenuFlow.cs:1641-1666` returns for a suspended map before sampling the frame delta, or clears movement input for an active map. `src/FutureCop.View/RadarMarkers.cs:180-210` draws the static panel and blips, not a panned window. `src/FutureCop.View/LevelScene.cs:5007` notes the missing viewer rebuild.
- `git grep -nE 'gClampMapViewToBounds|800665E8|gDrawMapView|8006680C|MapPan' -- tests` has no matches. `tests/FutureCop.Assets.Tests/ClampToWorldBoundsParityTests.cs:19-55` supplies suitable GRDB bounds but tests the entity clamp. `MenuFlowTests.cs:1379-1400` checks map visibility and the clock only.

## Task

Implement the saved map centre, rate integration and clamped viewport rectangle for the existing map display. Use the existing player-one toggle so this can be tested without second-pad support. Keep the state per view, use `Map.Header.WorldClipRect`, reuse the minimap conversion and `src/FutureCop.View/InGameHud.cs:468` rectangle path. Do not advance the paused world to get a delta. Exclude terrain subtiles, map entity blips, options and audio.

## Acceptance

- Transfer `test_map` with the original bounds: exact limits return 0; high Z alone returns 1 and writes `0x48000`; low X alone returns 2 and writes `-0x1c000`; the combined case returns 3 and leaves `(X,Y,Z) = (0x5c000,123,0x11000)`. Also exercise both production widths, not just the custom harness widths.
- Enter solo CONFT through the menu, open the map and pan from the actual player position. Verify acceleration to the signed `0x200` limit, reversal through a cleared rate, release, recentering and repeated edge frames. Check the clamped centre persists and the rendered rectangle follows the C start, scale, edge correction and offsets. Player position and simulation clock stay frozen. Closing and reopening starts at the player again.
- Replacing the view inset with the entity margin must fail the boundary test; bypassing the pan update must fail the rendered-window test. Restore byte-identically, rebuild and rerun green. Kai's check: the window moves to the edges without moving the mech.
