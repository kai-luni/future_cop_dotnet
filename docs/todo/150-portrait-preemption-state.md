## Problem

The script event ring can request a portrait stop, but its production path has no implementation of the guarded stop's state changes. A priority event can be queued without resetting the previous portrait's deadline and latch through the original transition.

## Evidence

- C: `src/game/boot-frontend/gQueueScriptEvent.c:58-78` calls `gStopPortraitStreamAndVoice` (`func_80029DD8`) before priority insertion on the non-loading branch. `src/game/platform/gStopPortraitStreamAndVoice.c:35-46` latches the guard, releases the tracked voice, clears deadline/latch and updates the flags after the release. `src/game/boot-frontend/gServiceStreamRequestQueue.c:121` clears that guard when starting the next request.
- C host: `tests/host/leaf_vsound_r5_harness.c:269` (`@leaf 80029DD8`) tests the cleared/set guard and the post-release flag transformation.
- Port: `src/FutureCop.Game/ScriptEventRing.cs:72-75,139-153` exposes an optional callback, but `git grep -n 'StopPortraitStreamAndVoice' -- src tools tests` finds no production binding; `ScriptEventRingTests.cs:74` binds a test delegate. `src/FutureCop.View/LevelScene.cs:1062-1086` has a deadline-only stand-in. PR #51 adds the entity-request caller of the same stop hook and tests its invocation, not the stop state transition itself.

## Task

Implement the guarded state transition for a queued priority event on the production ring. Keep a hook for releasing a tracked voice, but do not require platform portrait playback, loading or SPU emulation in order to test the transition. Reconcile the shared hook with PR #51 if merging over that change.

## Acceptance

- Through the actual event-queue producer, verify non-loading preemption updates the guard, deadline, latch and flags in the original order; no test-only callback may perform the ring state changes. Match both `@leaf 80029DD8` branches and show starting a new event re-arms the stop.
- The loading branch must still set its latch without requesting a stop. Do not claim audible or visible parity from the state regression alone.
