## Problem

A pickup-axis delta of `0x80000000` makes `Math.Abs(int)` throw during the field update. The PS1 folds the delta in one word and performs a signed comparison. This is an arithmetic boundary, not a claim that a shipped walker can travel that far.

## Evidence

- PS1 `b0b3084d`: message 11 in `src/game/gameplay-ai/gHandleRotatingPropMsg.c:95-99` calls `gApplyRotatingPropProximityEffect` (`func_8002FF6C`). `src/game/gameplay-ai/gApplyRotatingPropProximityEffect.c:4,64-81` filters the target, folds each difference and applies the payload before optional retirement.
- `tests/host/leaf_entity_r8_harness.c:350-401`, `test_8002FF6C`, `@leaf 8002FF6C` checks the strict box, proxy, type gate and retirement, not signed overflow. Retail `SLUS_007.39` (589,824 bytes), `0x8002FFB8..0x80030008`: `subu`, then `sra`/`addu`/`xor` and signed `slt` on each axis. The minimum word folds back to itself, below a positive extent. Use those instructions rather than host C signed-overflow assumptions.
- Port `53e9b96e`: `src/FutureCop.View/LevelScene.cs:4325-4333` calls `src/FutureCop.View/PickupItems.cs:113-127`, then `src/FutureCop.Game/WeaponPickups.cs:661-667,678-725`. All three comparisons use `Math.Abs` on the signed difference.
- `git grep -nEi 'MinValue|80000000|2147483648' -- 'tests/*/*Pickup*.cs' 'tests/*/*Resupply*.cs'` exits 1. `git grep -n 8002FF6C -- tests/FutureCop.Assets.Tests/WeaponPickupTests.cs` does find the ordinary cases: see `tests/FutureCop.Assets.Tests/WeaponPickupTests.cs:424-485` for equality, proxy and payout checks.

## Task

Match the unchecked 32-bit subtraction and sign fold in `WeaponPickups.Overlaps` without widening or saturating. Keep the strict comparison, axis order, type filter, payload and retirement logic intact. Do not change the separate type-32 resupply radius.

## Acceptance

- Replay the host box with half extents `(10,20,30)`: `(9,-19,29)` is inside; equality on any axis misses. Retain the proxy and non-player controls. The original harness records the resupply call; verify actual payout separately in the port.
- Use the origin field from `tests/FutureCop.Assets.Tests/WeaponPickupTests.cs:96-113` with positive extents, depleted slot 0, an instant slot-0 refill and self-retirement. Drive `PickupItems.Update(x,y,z)` with `int.MinValue` on one axis at a time and zero elsewhere, using a fresh field per case. Require one payout, one retirement and no second payout. With either adjacent delta word (`0x7FFFFFFF` or `0x80000001`) require no payout or retirement. A minimum X cannot override a failing Y.
- Demonstrate the exception before the fix and reject a widened absolute-value mutation that merely avoids it. Restore exactly, rebuild and rerun. Keep this synthetic coordinate case distinct from a retail map playtest.
