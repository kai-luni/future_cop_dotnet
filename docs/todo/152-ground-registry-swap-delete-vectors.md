## Problem

The ground registry's existing removal test covers a single lift, not the swap-delete order of three entries. A stable deletion could pass the single-lift test and change which overlapping surface a ground query returns.

## Evidence

- C: `src/game/gameplay-ai/gRemoveGroundKeyEntry.c:47-61` (`func_80063194`) fills the removed slot with the last active entry; `gHandleElevatorEntityMessages.c:49` calls it on message 5. `tests/host/leaf_a2_harness.c:670-684` (`@leaf 80063194`) pins the moved key/value pair, missing-key no-op and removal of the final slot.
- Port: `src/FutureCop.Game/MapObjectRegistry.cs:781-792,809-818` implements swap-delete and returns the first successful probe. `git grep -n 'RemoveGroundObject' -- tests` is empty; `tests/FutureCop.Assets.Tests/ElevatorTests.cs:142-160` covers retirement through the real path but only with one lift. PR #51 broadens the registered object types and tests prop retirement; it does not assert the three-entry swap order.

## Task

Pin the observable order after a non-tail removal using the actual registry and ground probe. Do not change which entity types register or how the ground height is computed.

## Acceptance

- Register three distinct qualifying surfaces that overlap the probe; remove the first and assert the former third surface wins with its own probe data. A stable `RemoveAt(i)` mutation must fail.
- Verify a missing key leaves that result unchanged and a tail/last deletion leaves no stale match. Cite `func_80063194` and keep the existing scene retirement tests green.
