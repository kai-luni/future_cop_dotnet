## Problem

The host quantises the frame delta to whole retail ticks and drops the remainder, so any clock
accumulated from `dt` drifts, and at very high refresh rates it stops entirely.

`tools/FcMainMenu/MenuFlow.cs:474`:

```csharp
int frameTicks = (int)Math.Min(seconds * RetailClock.TicksPerSecond, 0x3C);
```

`seconds * 300` is truncated to `int` every frame with no carry of the fractional part, and the
`0x3C` cap discards anything above 12 VSyncs. Retail's own loop never delivers less than 5
(`gFrameCallback.c:44-47`: `gFrameTickCounter` grows by 5 per VSync, and
`gStepGameplayFrameTime.c:67-107` waits until the accumulated difference reaches 5 before producing
a delta at all).

## Evidence

Measured consequence per host rate, from the formula above:

| Host rate | `seconds * 300` | `frameTicks` | Effect over a `0xBB8` = 3000-tick hold |
|---|---|---|---|
| 60 Hz | 5.0 | 5 | correct |
| 144 Hz | 2.08 | 2 | ~10.4 s instead of 10 s |
| 165 Hz | 1.81 | 1 | ~18 s instead of 10 s |
| 300 Hz+ | 1.0 or less | 0 | **clock never advances, deadline never expires** |

The 136 delivery accumulates its stream-deadline clock from this `dt`
(`LevelScene.ServiceScriptEvents`, `_scriptEventTick += dt`), so it inherits the truncation. The
previous `_frameIndex * 5` clock was wrong for different reasons (it assumed 60 Hz); this is the
remaining error under it.

The second, separate discrepancy: `gFrameDelta` is derived from `gGameClock` (`D_8009FA60`), which
`gFrameCallback.c:44-47` increments **only in screen states 4 and 13**, while `gFrameTickCounter`
(`D_8009FA2C`) is incremented unconditionally. `LevelScene.cs:1067` documents the two as "that same
clock", which is too strong. During uninterrupted gameplay both grow 5 per VSync, so the
substitution holds; outside state 4, or while the host is not delivering frames (pause, map screen
early return at `MenuFlow.cs:468-472`), they diverge and the port's hold becomes longer than retail's.

## Task

Carry the fractional remainder between frames instead of truncating, so the accumulated tick count
matches wall-clock time at any host refresh rate:

- keep the remainder (e.g. accumulate in a higher-precision unit and hand out whole ticks), or
- derive the frame's tick delta from a monotonic clock difference rather than from the nominal
  frame duration, still capped at `0x3C` as retail does.
- `dt == 0` must not be a permanent state: at refresh rates above 300 Hz the clock must still
  advance, even if only every few frames.

Correct the `LevelScene.cs:1067` doc comment to say `gFrameDelta` derives from `gGameClock` and that
`gFrameTickCounter` is its free-running sibling, rather than "the same clock".

Do not change the `0x3C` cap itself: `gStepGameplayFrameTime.c` really does cap the step, and a
hitch above 12 VSyncs losing time is retail behaviour.

## Acceptance

- A unit test feeds 144 Hz frames (`seconds = 1/144`) for 10 s of simulated time and asserts the
  accumulated tick delta equals 3000 ± 1, where today it yields ~2880.
- A test at 300 Hz for one second yields a non-zero accumulated delta (today: 0).
- The existing `ScriptEventRingTests` hold assertions still pass unchanged.
- The doc comment names `gGameClock` / `D_8009FA60` and states the screen-state 4/13 restriction.

## Open

- The `unk11D` delta override and demo playback (`gStepGameplayFrameTime.c`) also replace the delta
  with something not derived from the frame clock; the port does not model either. Out of scope
  here, worth its own todo if demo playback is ever ported.
- Not verified in a running window at a non-60 Hz refresh rate: the table above is arithmetic from
  `MenuFlow.cs:474`, not a measurement.
- Found during the Opus review of PR #50 as a non-blocking follow-up; 136's production code is
  approved as delivered.
