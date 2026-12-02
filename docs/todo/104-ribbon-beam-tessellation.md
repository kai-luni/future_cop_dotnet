## Problem

The ribbon beam (0x0B) is drawn as straight quads between the two position nodes. Retail tessellates the
strip and offsets each ring with the Prng (`func_80070E48` from `gCreateRibbonBeam`), which is why the beam
wobbles and has a round cross-section; the port's version is a flat, straight ribbon.

## Evidence

- `src/game/renderer-scene/gCreateRibbonBeam.c` (`func_8007377C`) calls the strip tessellator `func_80070E48`
  per segment, with `gAdvancePrimaryPrng` / `gNormalizeGetLength` / `gComputeEffectEndPoint`.
- `src/game/utilities/gAdvancePrimaryPrng.c`, `gNormalizeGetLength.c`, `gComputeEffectEndPoint.c` — the
  helpers the tessellator uses.
- Port: `src/FutureCop.View/BeamGeometry.cs:174` (`Ribbon`) returns start/end plus a straight-segment count;
  `LevelScene.QueueRibbon` emits those straight quads. The port's own comment at
  `src/FutureCop.View/BeamGeometry.cs:95` calls them quads from Start to End.

## Task

Port `func_80070E48`: per-ring Prng offset, length normalisation and end-point computation, so a 0x0B beam
produces the same ring positions as retail for a given seed. Feed the rings into the existing beam-quad
queue.

## Parity audit

- **.NET vs PS1 — confirmed geometry difference.** `BeamGeometry.cs:174` constructs start/end/parameters, and `LevelScene.cs:3056-3076` queues straight beam/arc strips. `gCreateRibbonBeam.c:187` calls `gBuildRibbonBeamStrip`; its endpoint calls (`:213-239`), fixed-point subdivision (`:241-265`) and perpendicular basis (`:280` onward) are part of the retail geometry. The machine-gun particle ribbon is a separate path.
- **Resolution.** Port that strip's endpoint, perpendicular-basis and PRNG ordering into the beam/chain-arc path; feed the resulting vertices to the existing renderer. Keep lifecycle and hit callbacks separate from rasterisation, and do not replace the particle ribbon renderer.
- **Reuse.** `BeamRibbonTracerTests.Type0x0BEmitsOneRibbonWithTheShippedS1Record` and `TheRibbonGradientMatchesTheCreateRibbonBeamStep` cover dispatch and colour. `muzzle-draw/ribbon.c` is for the particle ribbon, not a tessellation vector for `80070E48`.
- **New tests.** Export `80070E48` vertex strips and PRNG state for two fixed seeds and short/long endpoints. Check full vertex order, noncollinearity, repeatability and different-seed variation. Fire a shipped 0x0B beam through the scene and verify the submitted packet differs from the straight-strip mutation.
- **Unmerged candidate.** Local `task/104-116-117-muzzle` (`513f052`) already supplies `tests/host/ribbon-beam`, `ribbon-beam.vectors` and `BeamRibbonTessellationTests`. Its focused .NET suite passed in a scratch copy; reuse it before writing another tessellator. Verify integration on top of current `todo/integration` and the real draw submission separately.

## Acceptance

- A port test pins ring positions for a fixed seed against values derived from the C (cite the lines), and a
  second test shows the rings are not collinear.
- The same seed reproduces the same geometry twice (determinism), and a different seed changes the offsets.
- Replacing the tessellator with the straight Start-to-End quads makes the test fail; the 0x0B dispatch and
  colour tests stay green.
