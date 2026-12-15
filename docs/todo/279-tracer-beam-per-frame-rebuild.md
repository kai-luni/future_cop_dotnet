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

## Acceptance

- A retail-disc regression fires a shipped 0x0C weapon through the production fire path and asserts
  the number of RNG draws / tracer primitives across frames matches the C call count; red under the
  current per-frame rebuild (or a mutation restoring it), green after restore and rebuild.
- `BeamRibbonTracerTests` and the full retail Assets and Gpu suites green, no skips.
