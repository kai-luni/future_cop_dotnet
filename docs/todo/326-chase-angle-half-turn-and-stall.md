## Problem

A chase camera can eventually reach the right heading even if its first step takes the wrong direction at exactly half a turn or stalls for small differences. The signed result before the camera's rate limit distinguishes these cases.

## Evidence

- PS1 `76bbd148`: `tests/host/leaf_extra_harness.c:295-306` (`@leaf 8005605C`, `gEaseAngleShortest` / `func_8005605C`) covers wrap, repeated steps, zero steps and the stall fallback. `src/game/gpu-2d-hud/gEaseAngleShortest.c:49-83` shifts the current angle when the absolute signed gap is **at least** `0x800`, divides by 32 on each iteration and returns without masking. `gUpdateChaseCamera.c:438-450` uses it before applying rate limits.
- Port `b0779b5a`: `src/FutureCop.View/LevelScene.cs:4016,4033` calls `src/FutureCop.Game/ChaseCameraState.cs:343-357,457-485,514`. `EaseAngleShortest` is private at lines 660-686. The later fold and clamp can conceal a wrong raw return.
- `git grep -nE '8005605C|EaseAngleShortest' -- tests` returns no matches. `tests/FutureCop.Assets.Tests/MenuFlowCameraPresetTests.cs:144-155` checks changed and restored yaw; `RecordDrivenDrawnViewTests.cs:154-177` covers pitch convergence and projection. Neither assertion specifies the raw half-turn result.

## Task

Pin the existing smoother with C vectors and a normal `StepTransform` witness. If necessary, expose the existing method internally to the friend test assembly (`src/FutureCop.Game/FutureCop.Game.csproj:9`); do not copy it or change preset selection, visibility or camera placement.

## Acceptance

- Replay the leaf cases, including `(0,320,2) -> 19`, `(0,10,20) -> 10`, `(0xF00,0x100,1) -> -240` and the zero-step control. Add the exact ties verified with the original C: `(0,0x800,1) -> -4032` and `(0x800,0,1) -> 1984`. Assert signed words, not angles modulo 4096.
- Start `PlaceAtSpawn` at heading zero, keep state 0, slot 1 (zero yaw offset, lines 81,105,310-324), no locks or map override. With target heading 10, two successive one-tick updates must leave `CameraYaw` at 0 then 1: the saved half tick permits one easing step on the second call.
- Run `leaf_extra_test.sh` and replay the extra ties against `gEaseAngleShortest`. Changing `>= 0x800` to `>` in the smoother or removing the stall fallback must turn the respective tests red. Restore byte-for-byte, rebuild and pass.
