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

## Acceptance

- A port test pins ring positions for a fixed seed against values derived from the C (cite the lines), and a
  second test shows the rings are not collinear.
- The same seed reproduces the same geometry twice (determinism), and a different seed changes the offsets.
- Replacing the tessellator with the straight Start-to-End quads makes the test fail; the 0x0B dispatch and
  colour tests stay green.

## Open

- The recovered `513f052` candidate supplies the tessellator and 67 reproducible C ring vectors.
  The combined Retail suite passes. Verify the submitted 0x0B draw packets through live fire against
  a straight-strip mutation; the direct tessellator vectors do not cover the submission stage.
- The wobble seed is live: `LevelScene` injects its mission `RetailRandom` into `LevelWeapons.Random`,
  and `Ribbon`/`Arcs` share one stream per frame instead of replaying the same sequence from a fresh
  generator each. `TwoShotsOfTheSame0x0BDefinitionDrawDifferentRingSets` pins that two shots of one
  definition differ in seed and interior rings while both node positions stay fixed; dropping the
  injection fails it. Still open: each frame rebuilds the strip from the seed stored on the beam, where
  retail draws continuously from the global generator - a faithful continuous stream would need the
  tessellator to carry generator state across frames and is not done here.
