## Problem

The port redraws a 0x0C tracer beam with a fresh random value every frame, while retail spawns the
tracer node once from `gBeamPartUpdate`'s 0x0C arm. Carried from todo 260 `## Open`.

## Evidence

- C: `src/game/renderer-scene/gBeamPartUpdate.c:409-416` — `else if (s3->type == 0x0C)` calls
  `gSpawnTracerBeam(0x300, 0x30, 0x60000 | (func_80019668() & 0x1F000), gTracerRedCoreColour, ...)`
  under `flag`, else `gSpawnTracerBeam(0x200, 0x30, 0x30000 + (func_80019668() & 0x1F000),
  gTracerGreenCoreColour, ...)`. The random draw happens once per `gBeamPartUpdate` call.
- Port: `src/FutureCop.View/LevelWeapons.cs:1639-1642` (`UpdateBeamFrame`, called per frame from
  `:1599`) adds `BeamGeometry.Tracer(beam, Random())` on every frame of the beam's life. The 0x0B arm
  above it (`:1625-1637`) was already moved to the stored-at-shot model by todo 260.
- Unpinned: how often retail calls `gBeamPartUpdate` for a live 0x0C slot (`gWeaponSlotUpdate`
  dispatch noted at `LevelWeapons.cs:1305`) and the tracer node's own lifetime in `gSpawnTracerBeam`;
  the worker must read both before changing the RNG call count.

## Task

Store the tracer primitive the shot's `gBeamPartUpdate` call creates (as done for the 0x0B strip) and
re-emit it, so the per-frame path consumes no extra RNG draws and no extra geometry.

## Implementation

- Call count pinned: `gWeaponSlotUpdate.c:178` returns while the `+0x78` reload timer is positive,
  so a live beam slot reaches `gBeamPartUpdate` once per firing cycle, not every frame. The 0x0C
  arm (gBeamPartUpdate.c:409-416) calls `gSpawnTracerBeam` once per call with one
  `func_80019668` draw; `gSpawnTracerBeam.c:46-51` takes a node from pool `D_800A3538` and calls
  `gInitFlightSegmentNode` (`gInitFlightSegmentNode.c:59-90`), and the created node lives in its
  own effect list.
- Port: `LevelWeapons.cs` now stores the `TracerBeam` the shot's `gBeamPartUpdate` call creates
  (`_beamTracers[beam]` in `FireBeam`, action 0x0C, using the already-clipped far end of the
  shot's trace as in gBeamPartUpdate.c:346-350 before :411) and `UpdateBeamFrame` re-emits it
  without calling `Random()`. Entry is removed when the beam expires.
- Regression: `BeamRibbonTracerTests.A0x0CTracerDrawsItsFlagsOnceAtTheShotAndTheFramesAddNone`
  fires shipped CONFT weapon id 0x01 (type 0x0C) via `LevelWeapons.TryFireSlot` on the scene's
  primary stream, asserts 1 draw at the shot and 0 draws on each of the 4 frames, and the same
  single tracer primitive every frame.
- Measured red/green: unfixed code failed (`Failed: 1, Passed: 0, Skipped: 0`; draws at shot 0 vs
  expected 1). Fix green: BeamRibbonTracerTests `Failed: 0, Passed: 11, Skipped: 0`. Mutation
  restoring the per-frame rebuild and removing the stored shot tracer: `Failed: 1, Passed: 0,
  Skipped: 0`; restored file sha256 `59f631cafe568bb931b1c9483e24bc5af7f7fa79916e47cde3026671a1027a2b` (identical before/after), rebuilt and green.
- Full retail suites: Assets `Failed: 1, Passed: 5295, Skipped: 0, Total: 5296`; Gpu
  `Failed: 0, Passed: 144, Skipped: 0, Total: 144`. The single Assets failure is
  `SplitScreenViewTests.SoloFrameIsByteIdenticalToTheRecordedBase` (`SplitScreenViewTests.cs:413`,
  RGB digest `A0DB0E94…` vs recorded `1584B417…`), reproduced identically on base `0619b55` with
  the fix reverted (same actual digest), i.e. the pre-existing golden re-pin tracked in the
  registry for task 96; its file is outside this task's allowed paths.

## Acceptance

- A retail-disc regression fires a shipped 0x0C weapon through the production fire path and asserts
  the number of RNG draws / tracer primitives across frames matches the C call count; red under the
  current per-frame rebuild (or a mutation restoring it), green after restore and rebuild.
- `BeamRibbonTracerTests` and the full retail Assets and Gpu suites green, no skips.

## Status

Open: code change, regression and mutation proof delivered; Gpu suite green and Assets has only
one pre-existing baseline failure (task 96 golden re-pin in `SplitScreenViewTests.cs`, outside the
allowed paths).

## Open

- `SplitScreenViewTests.SoloFrameIsByteIdenticalToTheRecordedBase` golden re-pin (pre-existing on
  base `0619b55`, task 96 follow-up) blocks a literal 0-failed full Assets run; no change in this
  task affects it (same failure digest with the change reverted).
