## Problem

Scene nodes that the original spins or sweeps are drawn with their static rotation, because the frame
clock never reaches the drawn basis.

## Evidence

- Original: `src/game/renderer-scene/gDrawCellWindowModels.c:184-223` recomputes each node's rotation
  every frame from `gFrameTime`, `o->unk56` (rate), `o->unk52` (sweep half-width) and `o->unk50` (base
  angle), writing the sine/cosine triple used by `gSubmitModelInstance`.
- Port: `src/FutureCop.View/LevelScene.cs:3198` composes the model with the node's static basis; the spin
  formula exists only for sound positions in `MapObjectRegistry.cs`.
- Data: CONFT 12 nodes, JOKE and SLIM 28 each (13 of them sweep), M4A1 3, OV 4.

## Task

Derive the drawn rotation from the frame clock exactly as the C does, including the negative-rate
complement, the sweep fold and the zero-angle branch, and expose the rotation used per node.

## Acceptance

- At two distinct clock values the drawn rotation of CONFT nodes 218 and 374 equals the C-derived
  sine/cosine triple.
- The zero-angle branch yields the identity triple and a rate of 0 leaves the static basis.
- Removing the clock term turns the regression RED.
- No golden digest changes; a change there is a finding for the reviewer, not a fixture to update.

## Status

DONE: delivered by commit `9afd374`; the acceptance is proven by
`tests/FutureCop.Assets.Tests/SceneNodeSpinTests.cs`.
