## Problem

The chase camera shifts its eye for zoom and shake through a private fixed-point vector multiply-add. The camera tests do not pin that helper's signed products or the zero-scale case. The separate enemy-vector and weapon-recoil tests do not reach this camera helper.

## Evidence

- C: `src/game/utilities/gVectorMulAdd.c:41-76` (`func_8001AC28`) adds the middle 32 bits of each signed 64-bit product to the base component. `tests/host/leaf_more_harness.c:66-74` (`@leaf 8001AC28`, `tests/host/leaf_more_test.sh`) pins a half-scale vector with mixed signs and the zero-scale identity. The real camera uses the helper for zoom and both shake axes in `src/game/gpu-2d-hud/gUpdateChaseCamera.c:510-533`.
- Port: `src/FutureCop.Game/ChaseCameraState.cs:354-364,491-494` calls the tuple helper for the same adjustments. `git grep -nE '8001AC28|gVectorMulAdd|VectorMulAdd' -- tests/FutureCop.Assets.Tests` finds only the separate recoil case at `tests/FutureCop.Assets.Tests/WeaponRecoilTests.cs:56`. The analogous tests at `tests/FutureCop.Assets.Tests/EnemyMathTests.cs:9-38` call `EnemyMath.AddScaled` (`func_8001ACA4`), not the camera copy. The shake tests at `tests/FutureCop.Assets.Tests/ChaseCameraShakeUnitTests.cs:55-68` verify jitter generation, not applying it to the eye.

## Task

Expose the camera's existing helper through an internal test seam, without changing its callers or consolidating the unrelated mover/weapon helpers. Transfer the C mixed-sign and zero-scale vectors, plus a sub-unit signed product that distinguishes an arithmetic shift from division toward zero.

## Acceptance

- For the C base `(0x20000, -0x30000, 0x40000)` and direction `(-0x10000, 0x50000, 0x20000)`, scale `0x8000` yields `(98304, -32768, 327680)` and zero scale preserves the base. The signed-fraction case `(5, -6, 7) + (-3, 3, 1) * 0x8000` in Q16 yields `(3, -5, 7)` after shifting each product separately.
- Truncating negative fractional products toward zero or swapping two axes fails the new vectors. Cite `func_8001AC28` and keep the existing chase-camera regressions unchanged.
