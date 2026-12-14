## Problem

In the playtest the white radar arrow points in the wrong direction and sits too
far away from the player's own mech. The cause is explained: the mark is the
retail HUD-relative heading tick on the radar ring, never an arrow on the mech
(Implementation, delivered by 090ec57); only Kai's live-window confirmation
remains (Status).

## Evidence

- Todo 22 checked the heading wiring against retail: `walker.Angle` corresponds to
  the angle `unkB0` that retail reads for the arrow (`8005A9C4.c:24,111`).
- The side selection is correct as well: `unkC1` corresponds to the player slot that
  retail sets on spawn and uses for the radar origin (`800579D4.c:176-190`,
  `8005A9C4.c:109`).
- The comparisons against the C vectors confirm both inputs. The rendered-HUD
  deviation is explained as retail placement: every stage of the chain walk
  (origin, endpoints, viewport offset, pixels) matches retail (Implementation,
  090ec57; `RadarHeadingIndicatorTests`).

## Task

Reproduce the symptom in the game and capture, for the same frame, the walker angle,
the player slot and a screenshot showing arrow and mech. Then follow radar rotation and
HUD transformation up to the drawn arrow position and compare with retail.

## Parity audit

- **.NET vs PS1 — symptom reproduced and explained as retail behaviour.** The CONFT
  spawn pose is the reported frame 8386 (Open, `c5f4fd3`); the chain walk matches at
  every stage and the regression pins it (`090ec57`). The integration branch feeds
  the heading and side through `MenuFlow.BuildHud` (`MenuFlow.cs:672-697`) into
  `InGameHud.Markers` (`InGameHud.cs:283-297`); retail selects the radar origin and
  emits the white heading line in `gDrawRadarMarkers.c:109-112`, reached via
  `gDrawInGameHud.c:202` and `gDrawTargetMarkers.c:60`. The background pass on the
  preceding line is separate. The line is a HUD-relative heading indicator, not a
  world-space marker expected to sit on the model.
- **Resolution.** Capture the same CONFT location, heading and side in both builds. Identify whether the reported white mark is the heading `LINE_F2` or a different primitive. Compare radar origin, vector endpoints, viewport offset and final pixels in that order. Change only the first differing stage; if the matched outputs agree, document the HUD-relative placement as retail behaviour.
- **Reuse.** `leaf_scene_harness.c` (`8005A9C4`) and `hud-radar.vectors`/`radar-markers.vectors` cover packet arithmetic and side selection. Keep the existing `RadarMarkerTests.DrawRadarMarkers_SelectsOriginHeadingAndTwoPlayerPartnerBearing` baseline.
- **New tests.** Delivered in two parts. `ReportedFramesPinTheHeadingLineThroughMenuHudAndPainter`
  pins the reported frame through `MenuFlow.BuildHud` and the real HUD painter, checking the
  origin and the line endpoints/raster at the non-cardinal headings 64 and 341.
  `SecondPlayersHeadingTickPaintsIntoTheRightSubScreenAtNonCardinalHeadings` adds the offset
  stage at the same non-cardinal headings (sub-screen 1, draw offset `0xA0`), because a solo
  frame has offset 0 and cannot see a dropped offset at all. Both are mutation-proven against a
  wrong rotation and a wrong offset. Still open: the matching retail capture of the same frame,
  which needs the game window and is not reproducible here.

## Acceptance

- The reproduction documents walker angle, player slot and screenshot of the same frame.
- The comparison attributes the deviations in direction and distance to a concrete step
  of the draw chain, or proves which of the checked steps match retail.

## Status

Code acceptance met and re-proven at base `2274245` (reproduction documented in Open via
`c5f4fd3`: retail PCSX-ReARMed CONFT frames 8386/8623 with walker angle, player slot and
line pixels; chain walk delivered by `090ec57`, the split-frame viewport-offset arm added by
this task): `RadarHeadingIndicatorTests.ReportedFramesPinTheHeadingLineThroughMenuHudAndPainter`
pins both reported frames plus heading 341 through `MenuFlow.BuildHud` and the real painter,
and `RadarHeadingIndicatorTests.SecondPlayersHeadingTickPaintsIntoTheRightSubScreenAtNonCardinalHeadings`
pins the offset stage through `MenuFlow.BuildHud(1)` and the same painter. Counts at this base:
`RadarHeadingIndicatorTests` 2/2, `RadarMarkerTests` 27/27 (including
`RadarMarkerTests.DrawRadarMarkers_SelectsOriginHeadingAndTwoPlayerPartnerBearing`), full
Assets 4973/0/0, Gpu 144/0/0, all exit 0. Only Kai's personal playtest remains; the retail
capture of the same frame is the one part of the resolution this workspace cannot produce.

In-game checklist (`tools/FcMainMenu`, retail disc, 1 PLAYER CONFT):

- Start CONFT (Down, Down, Enter x5) and look at the left radar ring at the
  spawn pose: the grey/white heading tick sits ON the ring, 24..30 px from the
  radar centre (pixels x=10..16, y=44 at 320x240) — not on the mech model.
- Turn with Left/Right: the tick rotates around the radar centre with the
  heading and never attaches to the mech; "too far from the mech" is the
  retail HUD-relative placement.
- The red centre marker is a separate primitive; do not mistake it for the
  white/grey heading tick.
- Confirm the live window shows the same retail placement (tick on the ring,
  rotating with the heading). If it does, this todo can be closed.

## Implementation

- **The white mark is the HUD-relative heading tick, not an arrow on the mech.** Retail
  `func_80047F30` (`gDrawInGameHud.c:201-202`) reaches `func_8004EDC8`
  (`gDrawTargetMarkers.c:60`) and `func_8005A9C4` (`gDrawRadarMarkers.c:109-112`), which
  emit a `LINE_F2` via `func_8005A740` (`gEmitAngledLine.c:41-58`): code `0x40808080`
  (opcode `0x40`, grey `0x808080`; the `0xF8F8F8`/`0xF800` call-site arguments are ignored),
  a 6 px segment at radius 24..30 px around the radar origin (`0x280000` = 40 px on side 0,
  y bias `0x2C0000` = 44 px), rotated by `-(heading) - 0x800`. The tick sits on the radar
  ring and rotates with the mech; it never attaches to the mech model, so "too far from the
  mech" is the retail placement.
- **Chain walk (origin -> endpoints -> viewport offset -> pixels): every stage matches.**
  Endpoints derived independently from `gEmitAngledLine.c:54-57` with the retail sine table
  `D_8009A234` (cross-checked against the `LINE` cases of `radar-markers.vectors`):
  heading 0 -> `(16,44)->(10,44)`, heading 64 -> `(16,46)->(10,46)`, heading 341 ->
  `(19,55)->(14,58)`. The port emits identical packets and the production painter
  rasterises them identically; both builds carry absolute screen coordinates in the packet,
  so no further viewport offset exists in either.
- **Reproduction.** The CONFT spawn pose is exactly the reported frame 8386 (slot 0,
  heading 0, X/Z `(581632, 739062)`). Rendering the retail level through `MenuFlow` and
  `InGameHud.Paint` at headings 0/64/341 lights exactly the predicted grey pixels and
  nothing else: at heading 0 the only exact `0x808080` pixels of the whole frame are
  `x=10..16, y=44` (the retail capture), at heading 64 `x=10..16, y=46`, at heading 341 the
  diagonal `(19,55),(17-18,56),(15-16,57),(14,58)`.
- **Regression.** `RadarHeadingIndicatorTests.ReportedFramesPinTheHeadingLineThroughMenuHudAndPainter`
  pins both reported frames and the strongly non-cardinal heading 341 through
  `MenuFlow.BuildHud` and the real painter: wiring (heading/side), origin `0x280000`, angle
  `-(heading)-0x800`, code word `0x40808080`, endpoints, and the exact full-frame `0x808080`
  raster. Mutation-proven RED then GREEN: dropping the sign flip fails at heading 64 (angle
  -1984 vs -2112), a one-pixel y-bias offset fails at heading 0 (endpoints y 45 vs 44), and
  a painter-only one-pixel x shift fails the raster assertion while the endpoints still
  pass. Heading 0 alone cannot catch the sign flip (cardinal), which is why 64 and 341 are
  pinned as well.
- **Second regression (split frame, offset stage).**
  `RadarHeadingIndicatorTests.SecondPlayersHeadingTickPaintsIntoTheRightSubScreenAtNonCardinalHeadings`
  drives the 2 PLAYER COMPETITIVE CONFT entry (`SplitScreenFrameDriverTests.StartConftLevel`),
  `MenuFlow.BuildHud(1)` and the real `InGameHud` into sub-screen 1 (`HudViewport.For(1)`,
  gSubmitRenderFrame.c:251-289) at headings 64 and 341: origin `0x780000`, angle
  `-(heading)-0x800`, code word `0x40808080`, endpoints `(96,46)->(90,46)` and
  `(99,55)->(94,58)`, and every `0x808080` pixel of both the marker pass and the whole HUD
  paint, once at the local x and once moved by `0xA0`. At heading 64 the point-marker triangle
  `0x200000f8` of player 2's live target has its vertex exactly on the line's `(95,46)` and
  fills that pixel with its own red, so the grey run there is the six remaining pixels.
  Mutation-proven at base `2274245`, each mutant restored byte-identically and rebuilt before
  the next run: dropping the `-(heading)` sign is RED 0/2 (both tests); dropping
  `x += _viewport.OffsetX` in `InGameHud.Put` was GREEN 28/28 before this test existed and is
  now RED 1/2 (the right half stays empty); taking the side from player 1
  (`slot = walker?.Port`) is RED 1/2 at the `ValueC1` wiring assertion; pinning the origin to
  `0x280000` is RED 1/2 (origin 2621440 against 7864320).
- **What Kai should look at.** In the game window (`tools/FcMainMenu`, CONFT), the grey tick
  on the left radar ring is the heading indicator: it sits 24..30 px from the radar centre
  (the centre marks the mech), rotates with Left/Right, and by design never touches the
  mech. The renders above go through the same `MenuFlow.RenderScene` paint call the window
  uses, but a fixture or render does not replace the live-window comparison.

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
- **What this workspace can and cannot prove.** Satisfiable here, and proven: origin, endpoints,
  viewport offset and final pixels of the heading line for the reported poses (solo) and for the
  split-frame offset (side 1), plus that the regressions catch a wrong rotation, a wrong offset
  and a wrong side. Not satisfiable here: the live retail capture of the same frame (emulator
  window, RAM read and screenshot pipeline) and the identification of the white mark in the live
  picture. Those two stay Kai's window comparison, which is why this todo stays open.
