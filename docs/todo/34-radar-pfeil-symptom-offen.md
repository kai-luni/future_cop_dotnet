# Radar: direction and distance of the white arrow still unexplained

## Problem

In the playtest the white radar arrow points in the wrong direction and sits too
far away from the player's own mech. The cause is still open.

## Evidence

- Todo 22 checked the heading wiring against retail: `walker.Angle` corresponds to
  the angle `unkB0` that retail reads for the arrow (`8005A9C4.c:24,111`).
- The side selection is correct as well: `unkC1` corresponds to the player slot that
  retail sets on spawn and uses for the radar origin (`800579D4.c:176-190`,
  `8005A9C4.c:109`).
- The comparisons against the C vectors confirm both inputs but do not explain the
  deviation in the rendered HUD.

## Task

Reproduce the symptom in the game and capture, for the same frame, the walker angle,
the player slot and a screenshot showing arrow and mech. Then follow radar rotation and
HUD transformation up to the drawn arrow position and compare with retail.

## Parity audit

- **.NET vs PS1 — symptom not yet reproduced.** The current integration branch already feeds the heading and side through `InGameHud.cs:188-210`; retail selects the radar origin and emits the white heading line in `gDrawRadarMarkers.c:109-112`, reached via `gDrawInGameHud.c:202` and `gDrawTargetMarkers.c:60`. The background pass on the preceding line is separate. PR #19 contains the HUD packet/live-feed changes from `812a204`, but they do not establish that the screen-space symptom is gone. The line is a HUD-relative heading indicator, not a world-space marker expected to sit on the model.
- **Resolution.** Capture the same CONFT location, heading and side in both builds. Identify whether the reported white mark is the heading `LINE_F2` or a different primitive. Compare radar origin, vector endpoints, viewport offset and final pixels in that order. Change only the first differing stage; if the matched outputs agree, document the HUD-relative placement as retail behaviour.
- **Reuse.** `leaf_scene_harness.c` (`8005A9C4`) and `hud-radar.vectors`/`radar-markers.vectors` cover packet arithmetic and side selection. Keep the existing `RadarMarkerTests.DrawRadarMarkers_SelectsOriginHeadingAndTwoPlayerPartnerBearing` baseline.
- **New tests.** Pin the reported frame through `MenuFlow` and the real HUD painter, checking both origin and line endpoints/raster at non-cardinal headings. Add a matching retail capture and prove the test catches a wrong rotation or offset. The fixtures alone do not replace the game-window comparison.

## Acceptance

- The reproduction documents walker angle, player slot and screenshot of the same frame.
- The comparison attributes the deviations in direction and distance to a concrete step
  of the draw chain, or proves which of the checked steps match retail.

## Open

- Original CONFT gameplay (PCSX-ReARMed, retail SLUS-00739, 320×240, slot 0): the capture and
  RAM read at frame 8386 give heading 0 and walker X/Z `(581632, 739062)`. The white/grey line
  occupies `x=10..16, y=44`; the port's production radar drawer emits `(16,44) -> (10,44)` with
  those inputs. At frame 8623, heading 64 and X/Z `(586964, 793399)`, both move to `y=46`.
  These checks match the radar origin, distance from the centre, and rotation for both poses.
- Original `gRunSoloSessionFrame.c:183,198,206` ticks the player before emitting the HUD and
  submitting the frame. The port also advances simulation before rendering (`FcMainMenu/Program.cs:63,534`).
  The original flips its display on VBlank after GPU completion (`gFrameCallback.c:61-68`);
  this can pair a displayed earlier heading with newer RAM. Turn samples match nearby headings,
  but do not pin the exact scanout frame. They do not establish a rotation, distance, or update-order bug.
- The separate red centre marker differs from the white/grey line. The original playtest did not
  specify a reproducible position or indicate which marker was mistaken for the white arrow.
