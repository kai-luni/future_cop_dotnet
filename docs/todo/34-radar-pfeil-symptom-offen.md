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
  the heading and side through `MenuFlow.BuildHud` (`tools/FcMainMenu/MenuFlow.cs:1331-1403`) into
  `InGameHud.Markers` (`src/FutureCop.View/InGameHud.cs:319-340`); retail selects the radar origin and
  emits the white heading line in `gDrawRadarMarkers.c:109-112` (the historical `8005A9C4.c:109-112`
  cite, same lines under the renamed file), reached via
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

Status (2026-12-20, base `408f4a3`, task/1223-34): docs-only re-verification at base
`408f4a35b098e9dec046a80763ac8a29359723c0`; no src/tests/tools change. Filtered runs only (the
full suite was NOT run here; the orchestrator runs it at the integrated head), with
`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"`,
`FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`: `dotnet build
tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental -v q` (0 errors)
then `dotnet test ... --no-build -m:1 --filter "FullyQualifiedName~<Class>"`:
- `RadarHeadingIndicatorTests`: exit 0, Failed 0 / Passed 2 / Skipped 0 (Total 2)
- `RadarMarkerTests`: exit 0, Failed 0 / Passed 27 / Skipped 0 (Total 27)
- `SplitScreenFrameDriverTests`: exit 0, Failed 0 / Passed 4 / Skipped 0 (Total 4)

Mutation witness re-produced at this base: dropping the `-(int)heading` sign flip in
`RadarMarkers.HeadingLineAngle` (`src/FutureCop.View/RadarMarkers.cs:550`, changing `-(int)heading`
to `(int)heading`) and rebuilding `--no-incremental` (0 errors) turned `RadarHeadingIndicatorTests`
RED with exit 1, Failed 2 / Passed 0 / Skipped 0 (Total 2), both
`ReportedFramesPinTheHeadingLineThroughMenuHudAndPainter` and
`SecondPlayersHeadingTickPaintsIntoTheRightSubScreenAtNonCardinalHeadings` failing with
`Expected: -2112, Actual: -1984` at heading 64. Restoring with
`git checkout -- src/FutureCop.View/RadarMarkers.cs` gave byte-identical sha256
`314bf46e4c88cf56f0d408cc62396dba07536724706768f337e011d8bd55e3e6` before and after the mutation
(mutated file: `299112f9eb9ea5638aa9899e5d373b1c4543f7121c3e0092e452240cb2b9cef1`); rebuilding
`--no-incremental` (0 errors) and re-running the same filters returned GREEN (counts above).

Port citations re-read at this base. Survived: `src/FutureCop.View/RadarMarkers.cs:517`
(`HeadingLineAngleOffset`), `:550` (`HeadingLineAngle`), `:565` (`EmitAngledLine`), `:818-888`
(`DrawRadarMarkers`); `src/FutureCop.View/InGameHud.cs:21-26` (`HudViewport.For`), `:586`
(`Put` offset); `tests/FutureCop.Assets.Tests/RadarHeadingIndicatorTests.cs:54,127`,
`RadarMarkerTests.cs:283`, `SplitScreenFrameDriverTests.cs:36`. Re-pinned by content (symbol
beside the new number): `tools/FcMainMenu/MenuFlow.cs` `BuildHud` 1326-1399 -> 1331-1403,
`RenderScene` :1413 -> :1418, `PaintLevelHud` :1486-1503 -> :1484/:1491-1508;
`tools/FcMainMenu/Program.cs` `flow.Advance` :101 -> :105, `window.DrawScene(flow)` :112 -> :116,
`flow.RenderScene` :722 -> :726 (inside `DrawScene` at :717); `src/FutureCop.View/InGameHud.cs`
`Markers` :319-339 -> :319-340, `Put` :583-603 -> :583-605 (offset still :586), `Paint`
overloads :144-164 -> :144-163 (the old range ran one line past the last overload). The live
Parity-audit/Implementation/Open cites were re-pinned in place; the historical Status blocks
below keep their own-base pins.

C citations re-read read-only in `/home/kai-luni/git/future-cop-lapd-ps1` (head `76bbd14`).
Survived: `gEmitAngledLine.c:41-58` (function :41, code `0x40808080` :53, endpoints :54-57),
`gDrawInGameHud.c:201-202`, `gDrawTargetMarkers.c:60`, `gInitPlayerUnit.c:176-190`
(`func_800579D4` = `gInitPlayerUnit`, defined :148), `gRunSoloSessionFrame.c:183,198,206`,
`gFrameCallback.c:61-68`. The Evidence section's old file names map at the same line numbers:
`8005A9C4.c:24,111` -> `gDrawRadarMarkers.c:24,111`, `8005A9C4.c:109` -> `gDrawRadarMarkers.c:109`,
`800579D4.c:176-190` -> `gInitPlayerUnit.c:176-190`. Contradiction found and corrected: the entry
and the previous Status block cited the heading-line emission as `gDrawRadarMarkers.c:107-110`
(the previous block claimed the rename moved the historical `:24,109-112` cites "2 lines earlier"
to `:23,107-110`); measured at this evidence head, `unkB0` is declared at :24 and the
origin/angle/emit block sits at :109 (origin from `unkC1`), :111
(`angle = -(s32)object->unkB0 - 0x800`), :112 (`gEmitAngledLine(colour, angle, 0xF8F8F8)`) — the
historical line numbers — so the live cites are re-pinned to `gDrawRadarMarkers.c:109-112` and
the "2 lines earlier" claim does not hold at `76bbd14`. Also re-pinned: the `gSubmitRenderFrame.c`
split block :251-289 -> :251-290 (closing brace at :290).

What stays open: only Kai's personal live-window playtest (`tools/FcMainMenu`, retail disc,
1 PLAYER CONFT), the identification of the reported white mark in the live picture, and the live
PCSX-ReARMed retail capture of the same frame (not reproducible in this workspace; earlier
captures carried over in Open).

Code acceptance met and re-verified at base `7bcba6b137c1bcf2be8a763082ce01bca64359d2`
(branch `task/1219-34`). The delivered tests
`RadarHeadingIndicatorTests.ReportedFramesPinTheHeadingLineThroughMenuHudAndPainter` and
`RadarHeadingIndicatorTests.SecondPlayersHeadingTickPaintsIntoTheRightSubScreenAtNonCardinalHeadings`
exist at `tests/FutureCop.Assets.Tests/RadarHeadingIndicatorTests.cs:54,127` and pass at this
head. Build and filtered runs re-measured at `7bcba6b137c1bcf2be8a763082ce01bca64359d2`
(`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1`, 0 errors, then
`dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~<ClassName>"`
with `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"`,
`FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`):
- `RadarHeadingIndicatorTests`: exit 0, Failed 0 / Passed 2 / Skipped 0 (Total 2)
- `RadarMarkerTests`: exit 0, Failed 0 / Passed 27 / Skipped 0 (Total 27; includes
  `RadarMarkerTests.DrawRadarMarkers_SelectsOriginHeadingAndTwoPlayerPartnerBearing` at
  `tests/FutureCop.Assets.Tests/RadarMarkerTests.cs:283`)
- `SplitScreenFrameDriverTests`: exit 0, Failed 0 / Passed 4 / Skipped 0 (Total 4; includes
  `SplitScreenFrameDriverTests.StartConftLevel` at
  `tests/FutureCop.Assets.Tests/SplitScreenFrameDriverTests.cs:36`)

Unfiltered full-suite runs were NOT executed here (the orchestrator runs the full suite at the
integrated head). Mutation witness reproduced at `7bcba6b137c1bcf2be8a763082ce01bca64359d2`:
dropping the `-(int)heading` sign flip in `RadarMarkers.HeadingLineAngle`
(`src/FutureCop.View/RadarMarkers.cs:550`, changing `-(int)heading` to `(int)heading`) and
rebuilding with `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-incremental -m:1`
(0 errors) turned `RadarHeadingIndicatorTests` RED with exit 1, Failed 2 / Passed 0 / Skipped 0
(Total 2), failing both `FutureCop.Assets.Tests.RadarHeadingIndicatorTests.ReportedFramesPinTheHeadingLineThroughMenuHudAndPainter`
and `FutureCop.Assets.Tests.RadarHeadingIndicatorTests.SecondPlayersHeadingTickPaintsIntoTheRightSubScreenAtNonCardinalHeadings`
with `Expected: -2112, Actual: -1984` at heading 64. Restoring `src/FutureCop.View/RadarMarkers.cs`
with `git checkout -- src/FutureCop.View/RadarMarkers.cs` gave byte-identical sha256
`314bf46e4c88cf56f0d408cc62396dba07536724706768f337e011d8bd55e3e6` (before and after);
rebuilding `--no-incremental` (0 errors) and re-running each filtered class returned GREEN:
`RadarHeadingIndicatorTests` 0/2/0 (exit 0), `RadarMarkerTests` 0/27/0 (exit 0),
`SplitScreenFrameDriverTests` 0/4/0 (exit 0).

Port and decomp citations verified at `7bcba6b137c1bcf2be8a763082ce01bca64359d2`:
- `tools/FcMainMenu/MenuFlow.cs:1326-1399` (`BuildHud`), `:1413` (`RenderScene`), `:1486-1503` (`PaintLevelHud`)
- `src/FutureCop.View/InGameHud.cs:21-26` (`HudViewport.For`), `:144-164` (`Paint`),
  `:319-339` (`Markers(HudGameBlock, HudSession, HudGlobals)`), `:583-603` (`Put`, offset at `:586`)
- `src/FutureCop.View/RadarMarkers.cs:517` (`HeadingLineAngleOffset`), `:550` (`HeadingLineAngle`),
  `:565` (`EmitAngledLine`), `:818-888` (`DrawRadarMarkers`)
- `tools/FcMainMenu/Program.cs:101,112` (`flow.Advance`, `window.DrawScene(flow)`, calling `flow.RenderScene` at `:722`)
- `tests/FutureCop.Assets.Tests/RadarHeadingIndicatorTests.cs:54,127`,
  `tests/FutureCop.Assets.Tests/RadarMarkerTests.cs:283`,
  `tests/FutureCop.Assets.Tests/SplitScreenFrameDriverTests.cs:36`
- Decomp C files spot-checked read-only in `/home/kai-luni/git/future-cop-lapd-ps1`:
  `src/game/gpu-2d-hud/gDrawRadarMarkers.c:23,107-110` (renamed from `8005A9C4.c`, 2 lines
  earlier than the historical `:24,109-112` cites), `src/game/gpu-2d-hud/gEmitAngledLine.c:41-58`,
  `src/game/gpu-2d-hud/gDrawInGameHud.c:201-202`, `src/game/renderer-scene/gDrawTargetMarkers.c:60`,
  `src/game/gpu-2d-hud/gSubmitRenderFrame.c:251-289`, `src/game/gameplay-ai/gInitPlayerUnit.c:176-190`
  (`func_800579D4`), `src/game/gameplay-ai/gRunSoloSessionFrame.c:183,198,206`,
  `src/game/boot-frontend/gFrameCallback.c:61-68`.

What stays open: Kai's personal live-window playtest (`tools/FcMainMenu`, retail disc, 1 PLAYER CONFT),
identification of the reported white mark in the live picture, and the live PCSX-ReARMed retail capture
of the same frame (the emulator run is not reproducible in this workspace; earlier captures are carried
over in Open).

Earlier status history (`b4207f1a9496e15ad40f157aca92b670111e00ef`, branch `task/1218-34v`; previous
Status cited base `2274245`):
Code acceptance met and re-proven at base `b4207f1a9496e15ad40f157aca92b670111e00ef`
(branch `task/1218-34v`; the previous Status cited base `2274245`). The delivered tests
`RadarHeadingIndicatorTests.ReportedFramesPinTheHeadingLineThroughMenuHudAndPainter` and
`RadarHeadingIndicatorTests.SecondPlayersHeadingTickPaintsIntoTheRightSubScreenAtNonCardinalHeadings`
still exist at `tests/FutureCop.Assets.Tests/RadarHeadingIndicatorTests.cs:54,127` and pass at this
base. Filtered runs re-measured at this base (`dotnet build
tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1`, 0 errors, then
`dotnet test ... --no-build -m:1 --filter FullyQualifiedName~<class>` with
`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=build/disc/files`,
`FUTURECOP_SLUS=build/disc/files/SLUS_007.39`): `RadarHeadingIndicatorTests` 2 passed / 0 failed /
0 skipped (exit 0), `RadarMarkerTests` 27/0/0 (exit 0, including
`RadarMarkerTests.DrawRadarMarkers_SelectsOriginHeadingAndTwoPlayerPartnerBearing`),
`SplitScreenFrameDriverTests` 4/0/0 (exit 0). The full Assets 4973/0/0 and Gpu 144/0/0 counts
quoted from base `2274245` were NOT re-run at this base (full-suite runs are out of scope for this
re-verification) and remain unverified here. Mutation witness re-produced at this base: dropping
the `-(heading)` sign flip in `RadarMarkers.HeadingLineAngle`
(`src/FutureCop.View/RadarMarkers.cs:550`) and rebuilding with `--no-incremental` turns
`RadarHeadingIndicatorTests` RED 0 passed / 2 failed (exit 1), both tests failing with
`Expected: -2112, Actual: -1984` at heading 64 — exactly the arm and red count the Implementation
section quotes. The file was restored byte-identically (sha256
`314bf46e4c88cf56f0d408cc62396dba07536724706768f337e011d8bd55e3e6` before and after the mutation),
then touched, rebuilt `--no-incremental` and re-run GREEN (2/2, 27/27, 4/4, all exit 0).
Citation re-pin at this base: `MenuFlow.BuildHud` lives at `tools/FcMainMenu/MenuFlow.cs:1326` and
the `InGameHud.Markers(HudGameBlock, ...)` overload at `src/FutureCop.View/InGameHud.cs:319-333`;
the Parity-audit cites `MenuFlow.cs:672-697` and `InGameHud.cs:283-297` are stale at this base
(those lines now hold unrelated code) — the older line numbers were stale, the symbols survive at
the re-pinned locations. Only Kai's personal playtest remains; the retail capture of the same
frame is the one part of the resolution this workspace cannot produce.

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
  gSubmitRenderFrame.c:251-290) at headings 64 and 341: origin `0x780000`, angle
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
  **Carried over, not re-measured at `408f4a3`:** these PCSX-ReARMed captures date from the
  earlier verification (base `2274245`, via `c5f4fd3`); no emulator run was made in this
  re-verification session, so they are carried over as-is, not re-measured at
  `408f4a35b098e9dec046a80763ac8a29359723c0`.
- Original `gRunSoloSessionFrame.c:183,198,206` ticks the player before emitting the HUD and
  submitting the frame. The port also advances simulation before rendering
  (`tools/FcMainMenu/Program.cs:105` `flow.Advance(...)` before `window.DrawScene(flow)` at :116,
  which calls `flow.RenderScene` at :726). The original flips its display on VBlank after GPU
  completion (`gFrameCallback.c:61-68`); this can pair a displayed earlier heading with newer RAM.
  Turn samples match nearby headings, but do not pin the exact scanout frame. They do not establish
  a rotation, distance, or update-order bug.
- The separate red centre marker differs from the white/grey line. The original playtest did not
  specify a reproducible position or indicate which marker was mistaken for the white arrow.
- **What this workspace can and cannot prove.** Satisfiable here, and re-verified at base
  `408f4a35b098e9dec046a80763ac8a29359723c0`: origin, endpoints, viewport offset and final pixels
  of the heading line for the reported poses (solo) and for the split-frame offset (side 1), plus
  that the regressions catch a wrong rotation (mutation witness in Status: sign-flip drop in
  `src/FutureCop.View/RadarMarkers.cs:550` RED exit 1, 0/2 passed with
  `Expected: -2112, Actual: -1984`, restored byte-identically with sha256
  `314bf46e4c88cf56f0d408cc62396dba07536724706768f337e011d8bd55e3e6` before/after, re-run green).
  The wrong-offset (`InGameHud.Put` at `src/FutureCop.View/InGameHud.cs:586`), wrong-side, and
  wrong-origin mutation arms quoted in Implementation were proven at base `2274245` and were NOT
  re-run at `408f4a3`. Not satisfiable here: the live retail capture of the same frame (emulator
  window, RAM read and screenshot pipeline), the identification of the white mark in the live
  picture, and Kai's live-window confirmation (`tools/FcMainMenu`, retail disc, 1 PLAYER CONFT).
  Those stay Kai's window comparison, which is why this todo stays open.
