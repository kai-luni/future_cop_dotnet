## Problem

The chase camera's boom length comes from `gComputeBoomDistance` (`func_800564A8`), a quadratic
ease with a hard floor. The port implements it, but no port test pins a value: the curve is also
evaluated at static-initialisation time for the nine `D_8009AD08` preset entries
(`FutureCop.Game/ChaseCameraState.cs:81-89`), so a wrong curve silently moves every camera distance
in the game while the existing camera tests stay green — they compare against the same port
function they exercise.

## Evidence

- C: `src/game/gpu-2d-hud/gComputeBoomDistance.c:38-59`:
  `value = 0x10000 - ((pitch - 0x14A) << 16) / 600`, then
  `r = FMUL(0x20000, 0x10000 - FMUL(value, value)) + 0xD800`, and `r <= 0x8FFF` raises to `0x9000`.
- C host: `tests/host/leaf_more_harness.c:86-93`, marker `@leaf 800564A8`, run by
  `tests/host/leaf_more_test.sh` (its unit list contains `800564A8`). It pins
  `330 -> 0xD800`, `630 -> 0x25800`, `930 -> 0x2D800` (vertex), `1230 -> 0x25800`,
  `2130 -> 0x9000` (floor).
- Port: `src/FutureCop.Game/ChaseCameraState.cs:405-411` (`public static int ComputeBoomDistance`).
  Production call sites: the preset table at `:81-89` and `StepTransform` at `:335`.
- Gap: `git grep -nE '800564A8|ComputeBoomDistance' -- tests` prints nothing and exits 1. No port
  test names the address or the member.

## Task

Add one port test file (suggested `tests/FutureCop.Assets.Tests/CameraBoomDistanceTests.cs`) that
transfers the five harness vectors to `ChaseCameraState.ComputeBoomDistance`, citing
`@leaf 800564A8`, `tests/host/leaf_more_test.sh` and `gComputeBoomDistance.c:38-59`.

## Acceptance

- Assert the five harness values `0xD800`, `0x25800`, `0x2D800`, `0x25800`, `0x9000` for pitches
  330, 630, 930, 1230 and 2130. These pin the vertex, symmetric half-steps and the floor.
- The regression fails if the divisor changes to `601`, the bias changes or the floor is removed.
- The test needs no retail assets, and it references the member as `ComputeBoomDistance` so the
  parity link to `func_800564A8` stays greppable.
