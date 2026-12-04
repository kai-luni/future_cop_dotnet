## Problem

The CSAC and Sky Captain hover worlds discard the health-quartile update. In the original this update schedules a deferred slot-spawn refresh, not a HUD effect.

## Evidence

- C: `src/game/gameplay-ai/gResetDroneApproach.c:60-68` gives the previous health to `gFlagQuartileChange` (`func_8003BA50`); `src/game/gameplay-ai/gUpdateHoverEnemy.c:252-259` gives it zero on the type-`0x25` impact path when the guard permits it. `src/game/gameplay-ai/gProcessDeferredEntityUpdates.c:58-64` clears `0x4000` and refreshes the slot spawns.
- C host: `tests/host/leaf_fifty_b_harness.c:319-336`, `@leaf 8003BA50`, pins negative health, missing descriptor, same quarter, a crossing and the zero-health boundary.
- Port: `src/FutureCop.Game/EntityLifecycle.cs:282-289,610-615` has the latch and deferred refresh for `LiveEntity`. For hover units, `src/FutureCop.Game/HoverEnemyTick.cs:179` calls a hook with no comparison value; both production implementations are empty (`src/FutureCop.Game/CsacUnitSpawner.cs:528`, `src/FutureCop.View/LevelSceneSkyCaptain.cs:990`). The approach reset omits the call at `LevelSceneSkyCaptain.cs:808`. Existing hover test stubs count calls without updating the latch.

## Task

Pass the original comparison value through the hover hook, reuse the existing quartile rule, and route eligible hover units through the deferred refresh without applying it twice. Preserve the two original call-site guards.

## Acceptance

- Exercise approach reset and the impact hook through the production hover worlds with an authored slot descriptor. A crossing sets `0x4000`; the deferred tick clears it and refreshes the footprint once. Match the no-op cases in `@leaf 8003BA50`.
- Distinguish the descriptor-backed regression from retail reachability; report a visible effect only if a shipped unit with the required descriptor is identified.
