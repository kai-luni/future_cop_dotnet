# Todo 58: Track assigned targets with linked gun turrets

## Problem

After the placement fix in PR #30, a spawned type-8 linked turret is rendered at its attachment vertex but still keeps its spawn heading. The PS1 linked-prop tick turns enabled turrets towards a valid assigned target. This is separate from placement (Todo 24) and rebuild timing (Todo 36).

## Evidence

- Retail `PA/CONFT.MIS`: type-8 definitions 18 and 21 have `tACT` source byte `+0x40 = 0x07` and rotation-speed word `+0x3C = 2457`. The placement test added by `0a08294` already uses both records.
- PS1 `27d24db`: `src/game/boot-frontend/gInitObjectFromDef.c:357-378` enables linked targeting and pitch and initializes speed. `src/game/gameplay-ai/gHandleLinkedPropEntity.c:136-140` dispatches the linked-prop tick; `gUpdatePropTick.c:181-214,249-291` validates the target id, computes desired angles, steps towards them, and rebuilds the transform. An absent or stale target falls back to the authored heading.
- Port `740e7f1`: `src/FutureCop.Game/LinkedTurretPlacement.cs` builds a spawn-only turret transform; `src/FutureCop.View/LevelScene.cs:2273-2278` copies that same basis each time the turret is drawn.

## Task

Port the linked-prop tracking state and tick for the retail type-8 path on top of Todo 24. Use the original target assignment, target-id validation, angle step and attachment transform; do not rotate the base mesh with the turret.

## Acceptance

- A production scene using a shipped CONFT turret turns towards a valid assigned target over multiple ticks; the per-tick turret basis agrees with the PS1 result for the same input, with an unchanged base transform.
- An absent or stale target returns the turret towards its authored heading as on PS1. Freezing the turret at the spawn basis makes the tracking regression fail.
