## Problem

The portrait playback regression checks the automatic layout transition, but not how the HUD layout state machine accepts or suppresses an explicit cycle request. The port exposes this input in the helper; no host input is wired to it yet.

## Evidence

- C: `src/game/gpu-2d-hud/gUpdateHudLayoutMode.c:34-62` (`func_800487CC`) suppresses a nonzero low-byte request in screen state 5, otherwise cycles modulo 3 unless a newly active overlay takes precedence. `tests/host/leaf_engage_harness.c:617-655` (`@leaf 800487CC`, `tests/host/leaf_engage_test.sh`) checks these branches. That suite stubs the advance probe; the real probe's zero-timer behavior is pinned by `tests/host/leaf_follow_a_harness.c:151-163` (`@leaf 80048790`, `tests/host/leaf_follow_a_test.sh`).
- Port: `src/FutureCop.View/HudLayoutMode.cs:27-51` implements the probe and update. The frame-close call at `src/FutureCop.View/LevelScene.cs:1311-1320` passes input 0.
- `git grep -nE '800487CC|gUpdateHudLayoutMode|HudLayoutMode' -- tests` finds three comments in `PortraitPlaybackTests.cs`. Actual assertions at `tests/FutureCop.Assets.Tests/PortraitPlaybackTests.cs:138-146,176-189` cover only the portrait-driven rise and expiry, already delivered in todo 167.

## Task

Add direct vectors for explicit cycle requests through `HudLayoutMode.Update`, using its real `NeedsAdvance` predicate. Do not bind a new controller input or duplicate the portrait playback regression.

## Acceptance

- Starting at mode 0, `Update(1, 0, 4)` reaches mode 1; from there `Update(1, 0, 5)` leaves mode 1 unchanged. An input of `0x100` outside state 5 does not request a cycle.
- From mode 1, a cycle request with a changed nonzero frame switch enters mode 2, caches the switch and does not cycle again. With that same switch still active, the next request can wrap mode 2 to 0.
- Removing the state-5 guard, testing the whole input word instead of the low byte, or failing to cancel the request on the overlay edge breaks the regression. Cite `func_800487CC` and keep the existing retail portrait test intact.
