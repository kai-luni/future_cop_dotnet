## Problem

Every beam weapon renders as a single one-pixel pale-blue screen-space line, and the
beam type makes no difference. Retail draws a multi-segment ribbon, a chain arc, a
coloured tracer or an attached sprite, depending on the beam type.

## Evidence

- Retail dispatch by beam type in `gBeamPartUpdate` (`func_8006B23C`,
  `src/game/renderer-scene/gBeamPartUpdate.c:389-422`):
  - `0x0B`: two position nodes (`gAllocPositionNode`, `func_80073500`), ribbon
    (`gCreateRibbonBeam`, `func_8007377C`) plus chain arcs (`gSpawnChainBeamArcs`,
    `func_8006A524`).
  - `0x0C`: `gSpawnTracerBeam` (`func_8006F0E8`) with randomised parameters and
    `gTracerRedCoreColour` / `gTracerGreenCoreColour`.
  - `0x0E`: `gAttachNearPlayerEffect` (`func_8005BDE4`) attaches a modelled sprite to the
    arm instance.
  - `0x0A`: sets `self->unkAC->unk2FC = s7` only, no beam geometry.
- Port: `src/FutureCop.View/LevelScene.cs:2359-2369` (`BeamLines`) draws every `Beam`
  with one colour `{ 0xB0, 0xD8, 0xFF }`; `src/FutureCop.View/Beam.cs:23-27` documents
  that the ribbon/tracer builders are not ported.
- Shipped data: 4 beam defs per PA mission (ids `0x00`, `0x01`, `0x02`, `0x03`), and id
  `0x00` is player slot 0 of the boot loadout, so this is the most frequently fired
  weapon family in the game.

## Task

1. Port `gCreateRibbonBeam`, `gSpawnChainBeamArcs`, `gSpawnTracerBeam` and
   `gAttachNearPlayerEffect` for `0x0B`, `0x0C` and `0x0E`.
2. Stop drawing a visible line for `0x0A` if retail emits no geometry for it.
3. Feed the new geometry into the scene draw queue instead of the post-sort line pass.

## Acceptance

- Types `0x0B` and `0x0C` emit ribbon/tracer geometry (not a 1px line) in the draw queue.
- Type `0x0E` attaches its sprite effect to the firing arm.
- Regression test asserts the primitives per beam type; full retail suite green.
