## Problem

The existing map HUD vector uses equal axis scales. It cannot catch exchanging the two GRDB scale words. Pin the retail half-cell rounding and clipping on the map blip path, without assuming the current implementation is wrong.

## Evidence

- PS1 `b0b3084dbdc67f316ce746b6da90429d120397e7`: `tests/host/leaf_more_harness.c:161-171,198-213`, `test_map`, `@leaf 800694C8` (`gWorldToMinimapCell`). `src/game/gpu-2d-hud/gWorldToMinimapCell.c:46-78` subtracts each origin, multiplies by its scale shifted right 8, adds `0x800000`, shifts right 24 and clips to 0–53. No grid clears both results.
- `src/game/gpu-2d-hud/gDrawRadarBackgroundAndMarkers.c:257-274,321-349` (`func_8005AB8C`) feeds player Z then X, or shifted marker coordinates. `src/game/memory-resources/gInitMapFromGrdb.c:136-159` publishes the axis bounds and independent scales.
- Port `53e9b96eb008485dc19e452cbb73029c1f5f2f16`: `src/FutureCop.Assets/LevelMap.cs:47-60` builds `WorldClipRect`; `src/FutureCop.View/LevelScene.cs:1867-1874,1909-1912` supplies players and bounds. `src/FutureCop.View/HudDraw.cs:225-241` reaches `src/FutureCop.View/RadarMarkers.cs:163-171,190-233` with a visible state-4 HUD, radar origin and map frame.
- `git grep -nE '800694C8|gWorldToMinimapCell' -- tests` returns only `tests/host/hud-draw/prepare.py:22`. `tests/FutureCop.Assets.Tests/HudRadarDrawVectorTests.cs:29-47` and `tests/host/hud-draw/radar.c:20` use `0x400000` twice. `HudVectorTests.cs:97-100` calls `HudMath.RadarCell` (`src/FutureCop.View/HudMath.cs:183-187`, `func_80065744`), a different fold.

## Task

Extend the existing C-backed HUD packet tests for the map branch. Reuse the packet recorder and the production cell conversion. Keep synthetic leaf inputs separate from the mission-backed check. No change to ring projection, entity-list selection or the scrolling map window.

## Acceptance

- Transfer the leaf origins `(0x10000,-0x30000)` and scales `(0x10000,0x20000)`. In C argument order, `(0x17fff,-0x24000)` gives `(0,2)` and `(0x18000,-0x24001)` gives `(1,1)`. Cover both opposite clip pairs `(0,53)` and `(53,0)` and the absent-grid `(0,0)` at the packet boundary. Compare the actual blip after the side and `+13,+17` offsets, not just a helper return.
- Open the map through `MenuFlow.Advance` and `BuildHud` (`tools/FcMainMenu/MenuFlow.cs:1641-1648,1879-1881`) on `PA/CONFT.MIS` (5,013,504 bytes; GRDB at `0x8447C`, width 14, height 16, border 4). Verify unequal loaded scales and a non-hidden player. Compare a real HUD packet to the original C for that position; choose a position that distinguishes the scales. Do not substitute synthetic bounds for the scene's.
- Swap only the scale indices in `MinimapCell` and require red; separately remove the rounding bias and require red. Restore byte-identically, rebuild and rerun green. Change production code only for a demonstrated mismatch.
