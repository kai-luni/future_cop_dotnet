## Problem

`ScriptEventRingTests.LevelScene_StreamDeadlineFollowsAccumulatedTicks_NotFrameCount` claims to
distinguish an accumulated clock from a frame-count clock, but it only proves the delta is scaled by
`dt` rather than fixed at 5. A non-accumulating implementation passes all 17 tests.

## Evidence

The test (as delivered in 136) runs two scenes with a **constant** `dt`: one at 1, one at 5, and
asserts the 3000-tick hold ends after 3001 vs 601 frames. With a constant dt per run, these two
expressions are numerically identical:

```csharp
frameTick = _scriptEventTick;              // accumulated  (production)
frameTick = (int)(_frameIndex * dt);       // not accumulated, but scaled
```

The Opus review proved it by mutation: replacing the accumulation with `_frameIndex * dt` left all
17 `ScriptEventRingTests` green (mutant M2 survived). The other two mutants were caught:

- M1 `_frameIndex * 5` (the old fixed clock) → 2 failed.
- M3 accumulation moved after the `Flags & 0x70` gate return → 2 failed.

So the production code is correct and the placement is pinned; only the *test* cannot tell
"accumulated" from "scaled". Its name and doc comment say `NotFrameCount` and "accumulated", which
overstates what it asserts.

## Task

Make the contrast test able to fail a non-accumulating clock: vary `dt` **within** the hold instead
of holding it constant.

- Queue an event so a stream starts, then advance with one `dt` until some point, then switch to a
  different `dt` (e.g. 1 then 7, or alternate 1/9), and assert the release tick equals the **sum** of
  the deltas rather than `frames × dt`.
- Keep the existing constant-dt assertions; add the varying case alongside them.

Do not weaken the constant-dt cases and do not touch the production clock.

## Acceptance

- Replacing `_scriptEventTick += dt` with `frameTick = _frameIndex * dt` makes the new case fail.
- Replacing it with `_frameIndex * 5` still fails (no regression of the current coverage).
- The test passes unchanged against the delivered production code.
- Name and doc comment describe exactly what is proven: the clock accumulates per-frame deltas,
  including when they change.

## Open

- Found during the Opus approval of the 136 rework; deliberately recorded as a follow-up rather than
  blocking the PR, because the production clock was verified correct by three mutants and both
  data-scenario runs.
- No gameplay consequence either way: the ring has no production `OnScriptEvent` subscriber today,
  so this is test-strength only.
