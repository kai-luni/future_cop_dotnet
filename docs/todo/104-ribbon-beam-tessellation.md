## Problem

The ribbon beam (0x0B) is drawn as straight quads between the two position nodes. Retail tessellates the
strip and offsets each ring with the Prng (`func_80070E48` from `gCreateRibbonBeam`), which is why the beam
wobbles and has a round cross-section; the port's version is a flat, straight ribbon.

## Status

Done (task/1205c-104b): the submitted 0x0B draw packets are verified through live fire
(`BeamRibbonTessellationTests.LiveFire0x0BSubmitsTheTessellatedRingsNotTheStraightQuads`);
no production change was needed. One unexplained residual on the shared Prng stream (see Open).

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

- Unexplained residual, no behaviour change: the port draws one seed per shot from the mission
  stream and tessellates from a private generator seeded with it, where retail's
  `gCreateRibbonBeam` draws `3 * (segments - 1)` words straight from the global primary Prng
  (`gBuildRibbonBeamStrip.c:354-376`) per node. The strip itself is static for the node's life
  in retail: every caller passes flagsArg 1, so the node flags are 0x2001
  (`gCreateRibbonBeam.c:123-131`) and bit 0x8000 stays clear, which is the only condition under
  which `gStepBeamEntryTimers` re-tessellates (`gStepBeamEntryTimers.c:121-133`). The port's
  per-frame rebuild from the stored seed therefore submits the same rings retail's node keeps;
  the difference is only how far the shared stream advances per shot, which is not observable
  without a replay of the whole global stream (the port's generator holds only its own share).
- The wobble seed is live: `LevelScene` injects its mission `RetailRandom` into `LevelWeapons.Random`,
  and `Ribbon`/`Arcs` share one stream per frame instead of replaying the same sequence from a fresh
  generator each. `TwoShotsOfTheSame0x0BDefinitionDrawDifferentRingSets` pins that two shots of one
  definition differ in seed and interior rings while both node positions stay fixed; dropping the
  injection fails it.
