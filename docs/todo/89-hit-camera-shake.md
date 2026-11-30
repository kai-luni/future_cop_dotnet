## Problem

Getting hit produces no camera kick. Retail adds a shake on every positive damage event;
the port calls a hook that has no listener.

## Evidence

- Retail: `gApplyPlayerHealthDamage.c:116-130` calls `gAddCameraShake(object, max)`
  (`func_80057358`) on every hit that removes health.
- Port: `src/FutureCop.Game/PlayerUnit.cs:179` invokes `hooks.Shake`, and
  `git grep -n "Shake\s*=" -- src tools` shows no assignment (only the unrelated
  `NativeHooks` hit in `tools`).
- The chase camera in the port consumes a view record but no shake input, so the value has
  nowhere to go yet.

## Task

1. Assign `PlayerUnitHooks.Shake` in the walker wiring and clamp the amount the way
  `func_80057358` does.
2. Feed the shake into the chase camera (offset/roll over its duration) so a hit is felt.

## Acceptance

- A hit test asserts the shake callback receives the clamped maximum and that the camera
  output differs while the shake decays.
- Regression test fails when the callback assignment is removed; full retail suite green.

## Open

- Controller rumble is a separate path (`func_8001E930` via
  `gUpdatePlayerFormAndMotion.c:68`) and has no output device in the host; do not fold it
  into this entry.
