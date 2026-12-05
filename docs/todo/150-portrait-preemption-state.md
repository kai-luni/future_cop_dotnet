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

## Implementation

- `src/FutureCop.Game/ScriptEventRing.cs`: `RegisterGuard` (`D_8009F69C`) and the public method `StopPortraitStreamAndVoice()` port `func_80029DD8` in the original order: guard set, `ReleaseTrackedVoice` hook (`func_80023E84`), deadline and latch cleared, then `Flags = (flags read after the release & 0xDF) | 0x08`; a nonzero guard skips the body. `gQueueScriptEvent` (`Queue`) calls it on the non-`0x40` branch and keeps the latch-only `0x40` branch. The former optional `Action StopPortraitStreamAndVoice` callback is renamed to `ReleaseTrackedVoice`; it only stands for the inner voice release and never changes ring state.
- `src/FutureCop.View/LevelScene.cs` (`ServiceScriptEvents`): the stream start clears `RegisterGuard` after `OnScriptEvent` (`gServiceStreamRequestQueue.c:121`), re-arming the stop. The scene binds no `ReleaseTrackedVoice` (no tracked voice port); the transition does not depend on it.
- `tests/FutureCop.Assets.Tests/PortraitPreemptionTests.cs`: op 13 on the VM ring for the guard-0 branch (release sees guard 1, old flags/latch/deadline, unwritten ring), the set-guard branch (guard 1 after a real stop and the harness's guard 2; entry still inserted), the flag vectors, the `0x40`/`0x70` latch branch, and the CONFT scene path (preemption, suppressed second preemption, re-arm on the first stream start, latch during the load, second release after the drain).
- `ScriptEventRingTests.Queue_FollowsLeafUiR4CaseTable`: the C harness stubs `func_80029DD8`, so its "latch/flags untouched" expectations now hold only for the non-stop paths; the stop path asserts the real transition.
- Mutation proof (each single mutation run against `PortraitPreemptionTests|ScriptEventRingTests`, 26 tests): guard check removed (2 fail), guard set after release (2), deadline not cleared (6), latch not cleared (9), `0x08` not set (10), re-arm removed (1), re-arm before the stream start (1), loading branch taking the stop path (7).

## Open

- PR #51 (`gQueueEntityStreamRequest`, `func_80029A60`) calls `StopPortraitStreamAndVoice?.Invoke()` at its `:79` on the pre-merge hook name. Over this change that line no longer compiles; it must call `StopPortraitStreamAndVoice()` so the entity producer gets the same guarded transition. Its hook-invocation test binds `ReleaseTrackedVoice`.
- `gInitModuleStream.c:144` (guard reset on module stream init) and the other retail callers of `func_80029DD8` are not ported.
- Audible or visible parity is not claimed: the tracked voice release (`func_80023E84`) is unbound and the state regression alone does not show it.
