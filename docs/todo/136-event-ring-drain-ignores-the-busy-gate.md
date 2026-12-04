## Status

Done. `LevelScene.ServiceScriptEvents` (renamed from `DrainScriptEvents`, the frame-close call at
`:1023` is the only other line touched) is now the `gServiceStreamRequestQueue` step: it ends an
expired stream first, returns while `Flags & 0x70`, takes at most one entry, then latches
`Flags = 0x40`, `Latch = 0` and `StreamDeadline = frameTick + 0xBB8` before the sink runs.
`ScriptEventRing.StreamDeadline` ports `gPortraitStreamDeadline` (`D_8009F6C4`). The stream end is
the retail one, `gUpdatePortraitStream.c:44-50` (deadline nonzero and below the frame tick counter);
`gFrameTickCounter` advances by exactly 5 per main-loop frame (`func_8001EF8C`, `main.s:18181-18187`),
so the scene frame counter is used in those units. The gate wiring (screen state, voice volume
`0x40`) is untouched.

Proof: `ScriptEventRingTests.LevelScene_ServicesOneScriptEventPerFrame_BehindTheBusyGate` replaces
`LevelScene_DrainsScriptEventsAtFrameClose`. On the production CONFT scene it takes `0x11` (op 12)
in frame 1, observes `Flags == 0x40`, then op 13 with `0x22` while busy takes the
`gQueueScriptEvent.c:72-78` path (`Latch == 1`, inserted at head - 1, not applied: the sink still
holds only `0x11`). Frame closes 2-601 stay gated (`0x40` and `0x10` alike); frame 602 clears the
bit and services `0x22` in the same close, latching busy again. Mutation checks: restoring the full
`while (ring.TakeNext())` drain, or only dropping the busy latch, both turn the test red (busy bit
0 after frame 1). CONFT's own scripts append to the ring during the hold (event `0x4D`, op 12, around
frame 169), so the hold asserts the gated sink and the queued entry's place, not the count.

Disc-missing pass removed: the test now fails with `retail mission PA/CONFT.MIS is absent
(FC_REQUIRE_RETAIL=1)` when the disc is required and absent, and still skips when it is not
required. Suite: 4191 passed / 0 failed / 0 skipped.

Assumptions: the retail frame order of `gUpdatePortraitStream` against `gServiceStreamRequestQueue`
is unknown (the latter has no listed caller); the port ends the stream before servicing in the same
frame close. Not ported: the same-stream shortcut (`gOutStreamId`), `gCallGateFlag`, the readiness
probe and the audio start itself (`OnScriptEvent` stands in for `func_80029520`).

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
