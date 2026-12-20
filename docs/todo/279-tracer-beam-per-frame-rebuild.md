## Problem

The port redraws a 0x0C tracer beam with a fresh random value every frame, while retail spawns the
tracer node once from `gBeamPartUpdate`'s 0x0C arm. Carried from todo 260 `## Open`.

## Evidence

- C: `src/game/renderer-scene/gBeamPartUpdate.c:409-416` — `else if (s3->type == 0x0C)` calls
  `gSpawnTracerBeam(0x300, 0x30, 0x60000 | (func_80019668() & 0x1F000), gTracerRedCoreColour, ...)`
  under `flag`, else `gSpawnTracerBeam(0x200, 0x30, 0x30000 + (func_80019668() & 0x1F000),
  gTracerGreenCoreColour, ...)`. The random draw happens once per `gBeamPartUpdate` call.
- Port: `src/FutureCop.View/LevelWeapons.cs:1672-1680` (`UpdateBeamFrame` at `:1650`, called per
  frame from `:1631`) previously added `BeamGeometry.Tracer(beam, Random())` on every frame of the
  beam's life; the 0x0B arm above it (`:1658-1671`) had already been moved to the stored-at-shot
  model by todo 260.
- Unpinned at problem creation: how often retail calls `gBeamPartUpdate` for a live 0x0C slot
  (`gWeaponSlotUpdate` dispatch noted at `LevelWeapons.cs:1319-1322`) and the tracer node's own
  lifetime in `gSpawnTracerBeam`; both were pinned before changing the RNG call count.

## Task

Store the tracer primitive the shot's `gBeamPartUpdate` call creates (as done for the 0x0B strip) and
re-emit it, so the per-frame path consumes no extra RNG draws and no extra geometry.

## Implementation

- Call count pinned: `gWeaponSlotUpdate.c:173-175` returns while the `+0x78` reload timer is
  positive, so a live beam slot reaches `gBeamPartUpdate` (`:191-192`) once per firing cycle, not
  every frame. The 0x0C arm (`gBeamPartUpdate.c:409-416`) calls `gSpawnTracerBeam` once per call
  with one `func_80019668` draw; `gSpawnTracerBeam.c:46-51` takes a node from pool `gTracerPool`
  and calls `gInitFlightSegmentNode` (`gInitFlightSegmentNode.c:59-90`), and the created node lives
  in its own effect list.
- Port: `src/FutureCop.View/LevelWeapons.cs` stores the `TracerBeam` the shot's `gBeamPartUpdate`
  call creates (`_beamTracers[beam] = BeamGeometry.Tracer(beam, Random());` in `FireBeam` at
  `:1390`, using the already-clipped far end of the shot's trace as in `gBeamPartUpdate.c:346-350`
  before `:411`) and `UpdateBeamFrame` (`:1678-1679`) re-emits it without calling `Random()`.
  Entry is removed when the beam expires (`:1639`).
- Regression: `BeamRibbonTracerTests.A0x0CTracerDrawsItsFlagsOnceAtTheShotAndTheFramesAddNone`
  (`tests/FutureCop.Assets.Tests/BeamRibbonTracerTests.cs:164`) fires shipped CONFT weapon id
  `0x01` (type `0x0C`) via `LevelWeapons.TryFireSlot` on the scene's primary stream, asserts 1 draw
  at the shot and 0 draws on each of the 4 frames, and the same single tracer primitive every
  frame.
- Re-verified at `74b83c2` (retail env `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
  `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`):
  - Filtered `BeamRibbonTracerTests`: `Passed! - Failed: 0, Passed: 13, Skipped: 0, Total: 13` (exit `0`).
  - Filtered `SplitScreenViewTests.SoloFrameIsByteIdenticalToTheRecordedBase` (`SplitScreenViewTests.cs:413`,
    which had failed on the old `0619b55` base): `Passed! - Failed: 0, Passed: 1, Skipped: 0, Total: 1` (exit `0`).
  - Witness mutation (replacing `UpdateBeamFrame`'s 0x0C stored-tracer lookup at `:1678-1679` with
    `BeamPrimitives.Add(BeamGeometry.Tracer(beam, Random()));`):
    `A0x0CTracerDrawsItsFlagsOnceAtTheShotAndTheFramesAddNone` went red at `BeamRibbonTracerTests.cs:194`
    (`Expected: 1, Actual: 2`) — filtered single test `Failed: 1, Passed: 0, Skipped: 0, Total: 1` (exit `1`),
    filtered `BeamRibbonTracerTests` `Failed: 1, Passed: 12, Skipped: 0, Total: 13` (exit `1`).
  - Restored `src/FutureCop.View/LevelWeapons.cs` byte-identically (sha256 before/after:
    `d6e397ac821bff1a835ef11b2fd9b52d4af3f122d6bab26632bfd5eab3cf3780`), rebuilt, and confirmed
    `BeamRibbonTracerTests` green again (`Failed: 0, Passed: 13, Skipped: 0, Total: 13`, exit `0`).

## Acceptance

- A retail-disc regression fires a shipped 0x0C weapon through the production fire path and asserts
  the number of RNG draws / tracer primitives across frames matches the C call count; red under the
  current per-frame rebuild (or a mutation restoring it), green after restore and rebuild.
- `BeamRibbonTracerTests` and the full retail Assets and Gpu suites green, no skips.

## Status (2026-12-20)

Re-verified at base `87727b4efbb3f2eccd36a5d46d38321bb657c2e1` (`task/1220-279`), with the
retail environment specified in Implementation. Every citation re-pinned at this head and
unchanged: port storage at `src/FutureCop.View/LevelWeapons.cs:1390`, per-frame call at `:1631`,
removal at `:1639`, `UpdateBeamFrame` at `:1650` with the 0x0B arm at `:1658-1671` and the 0x0C
re-emission at `:1678-1679` inside the arm `:1672-1680`, dispatch note at `:1319-1322`; the
regression at `tests/FutureCop.Assets.Tests/BeamRibbonTracerTests.cs:164-204` (four frames:
`Beam.cs:28`) and `SplitScreenViewTests.SoloFrameIsByteIdenticalToTheRecordedBase` at
`SplitScreenViewTests.cs:413`. The cited C lines also remain at
`src/game/renderer-scene/gBeamPartUpdate.c:346-350,409-416`,
`src/game/gameplay-ai/gWeaponSlotUpdate.c:173-175,191-192`,
`src/game/renderer-scene/gSpawnTracerBeam.c:46-51`, and
`src/game/gameplay-ai/gInitFlightSegmentNode.c:59-90` in the evidence repository.

The Assets test project build exited `0` (27 warnings, 0 errors). With `--no-build -m:1` and
`FullyQualifiedName~` filters in that project:

- `BeamRibbonTracerTests`: exit `0`, Failed `0`, Passed `13`, Skipped `0`.
- `SplitScreenViewTests`: exit `0`, Failed `0`, Passed `20`, Skipped `0`; its cited
  `SoloFrameIsByteIdenticalToTheRecordedBase` separately exited `0`, Failed `0`, Passed `1`,
  Skipped `0`.

Witness mutation: replaced the `UpdateBeamFrame` 0x0C stored-tracer lookup at `:1678-1679` with
`BeamPrimitives.Add(BeamGeometry.Tracer(beam, Random()));` and rebuilt with `--no-incremental`
(exit `0`). `BeamRibbonTracerTests` then exited `1`, Failed `1`, Passed `12`, Skipped `0`; its
cited regression separately exited `1`, Failed `1`, Passed `0`, Skipped `0`, at
`BeamRibbonTracerTests.cs:194` (expected `1`, actual `2` draws). After restoring the source with
`git checkout --`, the SHA-256 pair was equal: before
`d6e397ac821bff1a835ef11b2fd9b52d4af3f122d6bab26632bfd5eab3cf3780`, after
`d6e397ac821bff1a835ef11b2fd9b52d4af3f122d6bab26632bfd5eab3cf3780`. After a `--no-incremental`
rebuild (exit `0`, 27 warnings), the class exited `0`, Failed `0`, Passed `13`, Skipped `0`; the
single regression exited `0`, Failed `0`, Passed `1`, Skipped `0`.

Per package instructions the unfiltered full retail Assets and Gpu suites were not run at this
base, so their required green/no-skips result is not established here; only the classes named
above were run, filtered. No in-game, visual, audible, or device behavior was observed in this
re-verification.

## Status (2026-12-18)

Re-verified at base `57aec567601781c6632155bc98def38c4e918e5c` (`task/1222-279v`), with the
retail environment specified in Implementation. The cited port storage and re-emission remain at
`src/FutureCop.View/LevelWeapons.cs:1390,1678-1679`, removal at `:1639`, and the regression at
`tests/FutureCop.Assets.Tests/BeamRibbonTracerTests.cs:164-203` (four frames: `Beam.cs:28`).
The cited C lines also remain at `src/game/renderer-scene/gBeamPartUpdate.c:346-350,409-416`,
`src/game/gameplay-ai/gWeaponSlotUpdate.c:173-175,191-192`,
`src/game/renderer-scene/gSpawnTracerBeam.c:46-51`, and
`src/game/gameplay-ai/gInitFlightSegmentNode.c:59-90` in the evidence repository.

The Assets test project build exited `0` (27 warnings, 0 errors). With `--no-build -m:1` and
`FullyQualifiedName~` filters in that project:

- `BeamRibbonTracerTests`: exit `0`, Failed `0`, Passed `13`, Skipped `0`.
- `SplitScreenViewTests`: exit `0`, Failed `0`, Passed `20`, Skipped `0`; its cited
  `SoloFrameIsByteIdenticalToTheRecordedBase` at `SplitScreenViewTests.cs:413` separately exited
  `0`, Failed `0`, Passed `1`, Skipped `0`.

Witness mutation: replaced the `UpdateBeamFrame` 0x0C stored-tracer lookup with
`BeamPrimitives.Add(BeamGeometry.Tracer(beam, Random()));` and rebuilt with `--no-incremental`
(exit `0`). `BeamRibbonTracerTests` then exited `1`, Failed `1`, Passed `12`, Skipped `0`;
its cited regression separately exited `1`, Failed `1`, Passed `0`, Skipped `0`, at
`BeamRibbonTracerTests.cs:194` (expected `1`, actual `2` draws). After restoring the source, the
SHA-256 pair was equal: before
`d6e397ac821bff1a835ef11b2fd9b52d4af3f122d6bab26632bfd5eab3cf3780`, after
`d6e397ac821bff1a835ef11b2fd9b52d4af3f122d6bab26632bfd5eab3cf3780`. After touch and a
`--no-incremental` rebuild (exit `0`), the class exited `0`, Failed `0`, Passed `13`, Skipped `0`;
the single regression exited `0`, Failed `0`, Passed `1`, Skipped `0`.

The prior claim that only Kai's playtest remained is stale: the full retail Assets and Gpu suites
were not run at this base, so their required green/no-skips result is not established here. No
in-game, visual, audible, or device behavior was observed in this re-verification.

## Open

- Run the full retail Assets and Gpu suites on the exact delivery head and verify green with no
  skips. Not run in the 2026-12-20 re-verification at `87727b4` (package instructions reserve the
  unfiltered suite for the lead at the integrated head); only the named classes above were run,
  filtered and green.
- Kai's personal playtest of 0x0C tracer beams in-game remains open. Device behavior was not checked;
  any required device-only checks remain unverified.
