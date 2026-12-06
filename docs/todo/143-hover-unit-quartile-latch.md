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

## Status

`Latent` — the first delivery was reverted; the hook must copy `+0x1C` after the tick, not before.

## Open

The reverted delivery (`476d51b`, revert `d345934`) added the pre-hit health parameter, forwarded
both worlds to `EntityLifecycle.FlagQuartileChange` and deferred the slot refresh. Two defects:

1. **Wrong branch pinned.** `CsacUnitSpawner.FlagQuartileChange` copies `unit.Health = o.F1C` at
   latch time, before `HoverEnemyTick.cs:180` sets `o.F1C = -1`. Retail keeps `-1` in the block, so
   `gProcessDeferredEntityUpdates` takes the `unk1C < 0` message-4 arm and never reaches the
   quartile branch. The port refreshes the slot spawns instead and leaves the unit at full health;
   `HoverQuartileLatchTests` pinned that as "refreshes exactly once". Copy `F1C` into the unit after
   the tick (or read it live) and expect the message-4 branch in the impact test. The Sky Captain
   hook is correct because `AdvanceCore` copies `+0x1C` every frame.
2. **No shipped reachability**, as before: no type-0x25 Csac flyer reaches the impact branch, and
   the approach-reset path needs a drone with non-zero `+0x20` and a `D_800A0C70` descriptor that
   was not identified.
