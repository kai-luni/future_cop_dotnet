## Problem

`gSpringFollowHeight` (`func_80056530`) is the vertical smoother of the chase camera: the camera's
follow height at `info+0xD4` is spring-eased toward the followed object's `+0x54` y, using a velocity
accumulator at `info+0xD8`. The port has the arithmetic inline (`ChaseCameraState.SpringFollowHeight`,
`src/FutureCop.Game/ChaseCameraState.cs:377-400`) but no test pins it; the only assertions
(`CameraGroundAnchorTests.cs:362-364`, `DeferredSpawnStreamingTests.cs:495-497`) wait until
`FollowHeight == Walker.Y`, which any monotone law satisfies — including a linear one.

## Evidence

- C: `src/game/gpu-2d-hud/gSpringFollowHeight.c:44-89`: `value = (y - state[0xD4]) << 3`,
  cubed in 16.16 with `rounded = value + 7` for negatives and `>> 3`, accumulator reset on a sign
  change, then `count` additions of the impulse, `step = (accum >> 14) * scale`, zero below
  magnitude 256, clamped to the error magnitude; a zero error only clears the accumulator.
- C host: `tests/host/leaf_follow_a_harness.c:277-306`, marker `@leaf 80056530`, run by
  `tests/host/leaf_follow_a_test.sh` (unit list contains `80056530`). Pinned cases:
  target `0x10000`, height 0, accum `-0x10000`, `scale 8`, `count 2` → returns `4096`, height
  `4096`, accum `8388608`; target `0x8000`, scale 1, count 1 → returns 0 (sub-threshold step),
  accum `524288`; target `0x10000`, scale 1024, count 1 → returns `0x10000` (clamp); an ensuing
  zero-error step retains that height and clears the accumulator.
- Port gap: `git grep -nE '80056530|SpringFollowHeight' -- tests` prints nothing and exits 1.
  `StepTransform` invokes the private method at `src/FutureCop.Game/ChaseCameraState.cs:230`;
  its `elapsed` and `speed` parameters are the original `scale` and `count`, respectively.

## Task

Transfer the harness cases to `tests/FutureCop.Assets.Tests`, using an internal seam if needed to
seed and observe the two state words without reimplementing the spring. Cite `@leaf 80056530`,
`tests/host/leaf_follow_a_test.sh` and `gSpringFollowHeight.c:44-89`.

## Acceptance

- Assert returned and stored height `4096` and accumulated velocity `8388608` after integrating
  from the opposing `-65536` velocity. A mutation that retains the opposing velocity fails.
- The dead-zone case leaves height at zero but stores velocity `524288`. The overshoot case
  clamps at `65536`; call again at the same target and assert the stored velocity is now zero.
- Keep velocity per camera and `StepTransform` on the tested path. `PlaceAtSpawn` still seeds
  height and clears velocity without applying a spring step.
