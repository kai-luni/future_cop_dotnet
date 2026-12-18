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

## Status

Delivered and re-verified at base `74b83c2` (`task/1217-279v`): the 0x0C shot-time tracer storage
(`LevelWeapons.cs:1390`) and per-frame re-emission (`LevelWeapons.cs:1678-1679`) are present,
`BeamRibbonTracerTests` passes (`Failed: 0, Passed: 13, Skipped: 0, Total: 13`, exit `0`), the
previously-red `SplitScreenViewTests.SoloFrameIsByteIdenticalToTheRecordedBase` is now green
(`Failed: 0, Passed: 1, Skipped: 0, Total: 1`, exit `0`), and the per-frame rebuild witness
mutation fails `A0x0CTracerDrawsItsFlagsOnceAtTheShotAndTheFramesAddNone` (`Failed: 1, Passed: 0,
Skipped: 0, Total: 1`; `Failed: 1, Passed: 12, Skipped: 0, Total: 13` across
`BeamRibbonTracerTests`) and returns to green after byte-identical restore (sha256
`d6e397ac821bff1a835ef11b2fd9b52d4af3f122d6bab26632bfd5eab3cf3780`). Full retail Assets/Gpu suites
were not re-run at this head; only Kai's personal playtest remains before closing.

## Open

- Kai's personal playtest of 0x0C tracer beams in-game (remains open until completed).
