## Problem

Todo 126 wired the script-event ring gates and the drain, but the drain is not what
`gServiceStreamRequestQueue` does: it empties the whole ring every frame, ignores the `0x70` gate
and never sets the "stream busy" state. The ring is therefore always empty before the next producer
runs, so the queue's own head-1 insert path can never happen in production, and several events come
out in the same frame.

## Evidence

- `gServiceStreamRequestQueue.c:78-84` returns at once when `gBitFieldState & 0x70`, and returns
  early when the ring count is 0. It takes **at most one** entry per call — there is no loop. After
  starting a stream it sets `gBitFieldState = 0x40` (`:121`), so later entries wait until that
  stream ends. Only then does it advance `index = (index + 1) & 7` and decrement the count
  (`:127-128`).
- `gQueueScriptEvent.c:63` shows the delete-and-insert path this ordering enables: when the ring is
  empty **and** `(gBitFieldState & 0x70) == 0` the event is applied directly and nothing is queued;
  otherwise it removes the previous tail entry and re-inserts at `index - 1`
  (`gQueueScriptEvent.c:72-78`). With a drain that empties everything each frame, the ring is
  always empty, so that branch is dead in the port.
- Port: `src/FutureCop.View/LevelScene.cs:1043-1049` `DrainScriptEvents()` runs
  `while (ring.TakeNext() is { } value)` — full drain, no gate, and `ScriptEventRing.Flags` is
  never set. It is called at `:1023` in `AdvanceSoloFrame`.
- The commit message and the doc comment present this as `gServiceStreamRequestQueue`'s index/count
  step. Latent today: nothing in production assigns `OnScriptEvent` (only the declaration at
  `:1037`), so no consumer observes the difference yet.
- Minor, same file: `ScriptEventRingTests.LevelScene_DrainsScriptEventsAtFrameClose` starts with
  `if (path == null) return;`, a silent pass when the disc is missing, even under `FC_REQUIRE_RETAIL`.
- The gate wiring itself is correct and must stay: screen state and the voice volume `0x40` from
  `gInitSoundState.c:50`.

## Task

1. Replace the full drain with the real step: return when `Flags & 0x70`; take **one** entry per
   frame; set the busy state after starting one; clear it when that stream ends.
2. With that in place, prove the queue's head-1 insert path actually runs in production: a second
   event arriving while the first is still busy must be merged the way `gQueueScriptEvent.c:72-78`
   merges it, not applied immediately.
3. Fix the silent pass: make the disc-dependent test fail, not return, when retail data is required
   but absent.
4. Correct the doc comment and commit message if they still describe this as the index/count step.

## Acceptance

- The ring can hold more than one event across frames, the busy gate is observable, and a test
  fails when the drain empties the whole ring again.
- The disc-dependent test no longer passes silently without data.
- Full `.NET` retail suite green.
