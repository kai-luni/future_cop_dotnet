## Problem

A wrong octant sign or reversed forward components can move a radar contact to the wrong side of the player without changing which contacts are drawn. Pin the emitted sprite coordinates at oblique headings, not the separate white heading line or TODO 343's list membership.

## Evidence

- PS1 `b0b3084d`: `tests/host/leaf_extra_harness.c:114-132` (`test_func_80018580`, `@leaf 80018580`, `gApproximateAngle256` / `func_80018580`) checks all octants, including `(100,50) -> 16` and `(-50,100) -> 80`. `src/game/utilities/gApproximateAngle256.c:30-49` uses integer division, not an exact arctangent.
- Under `src/game/gpu-2d-hud/`, `gDrawInGameHud.c:201-202` orders the two draws. `gDrawRadarBackgroundAndMarkers.c:123-124` passes Z then X, rotates by `-0x400 - (angle << 4)` and stores sine and cosine. Under `src/game/renderer-scene/`, `gDrawTargetMarkers.c:60-75` selects side 12 for mode zero; `gDrawRadarMarker.c:57-85` scales the rotated displacement and packs the sprite position.
- Port `f5a7e9bf`: `tools/FcMainMenu/MenuFlow.cs:1779-1783,1828-1830`, `src/FutureCop.View/LevelScene.cs:1785-1788,1797-1815,1825`, `src/FutureCop.View/HudDraw.cs:237-241` and `src/FutureCop.View/RadarMarkers.cs:166-167,236-249,281-288,305-321` connect body heading to the final packet.
- `git grep -nE 'ApproximateAngle256|80018580|Forward[ZX]:' -- 'tests/*.cs'` returns no matches. `tests/host/hud-draw/prepare.py:44` does bind the helper, but `tests/host/hud-draw/radar.c:86` and `tests/FutureCop.Assets.Tests/HudRadarDrawVectorTests.cs:32` use `(X,Z) = (0,65536)`. `HudRadarEntityListPathTests.cs:48-52,115-157` exercises live selection and command words; `RadarHeadingIndicatorTests.cs:8-20` covers a different primitive.

## Task

Add a production HUD packet regression using the live entity fixture and independent original-C projections. Leave entity filtering, map-screen rendering and the heading indicator unchanged.

## Acceptance

- Run `leaf_extra_test.sh` and extend the portable HUD draw vectors. Use the retail quarter wave `D_8009A234` (`SLUS_007.39`, 589,824 bytes, offset `0x8AA34`; `src/game/utilities/gSinCos.c:35-39`). Check the following C-formula results against the original draw before storing goldens.
- In a live side-zero scene, spawn one identifiable active type-9 contact with positive ID and clear flags at `(dx,dz) = (0x10000,0)` relative to the radar origin. Cull around the player. Set the walker heading before each `BuildHud`, not the frame's forward vector. For headings `0x100, 0x500, 0x900, 0xD00`, the angle codes are `13, 77, -115, -51`; `HudDraw.Draw` must emit the contact's 3x3 sprite at `(49,39), (34,31), (27,46), (42,54)` respectively. Check the packed position and stable contact identity, not just packet count. Retain the axial control.
- Swap only the two approximation arguments at the production call: the new test must fail. Restore byte-for-byte and rebuild green. No rendering change is presumed.

## Done

- The live CONFT fixture spawns one active, positive-ID type-9 contact at `(0x10000,0)` relative to the walker, culls around the player and rebuilds the HUD for each heading. It checks the unique contact, command, packed position and 3x3 size through `MenuFlow.BuildHud` -> `LevelScene.BuildRadarFrame` -> `HudDraw.Draw`. The axial control `(50,43)` is retained.
- `tests/host/hud-draw/oblique_oracle.py` independently computes the five cases using the 589,824-byte retail executable quarter wave at `0x8AA34`. The host-adapted original `gDrawRadarBackgroundAndMarkers` and `gDrawRadarMarker` check the angle and position before emitting 25 new packet rows; all previous rows remain. QEMU `leaf_extra_test.sh` at PS1 `b0b3084dbdc67f316ce746b6da90429d120397e7` passed all 511 checks (60 functions), including 14 for `func_80018580`.
- Swapping only `ApproximateAngle256(frame.ForwardZ, frame.ForwardX)` at the production call compiled and made the live regression fail (1 failed, 0 passed, 0 skipped). Restored `RadarMarkers.cs` SHA-256 `24a23414dc1173befcadedca6335700190f1324ce17e9d7dd8e158b80328b74f`, forced `--no-incremental` rebuild, and the focused live/vector suite passed (9 passed, 0 failed, 0 skipped).

## Open

- No production rendering correction was demonstrated. These cases pin packet coordinates, not raster output or an actual device playtest; other contact distances and headings are not a census.
