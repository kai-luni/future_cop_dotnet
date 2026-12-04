## Problem

Player lock-on is implemented, but the original acquisition boundaries are not pinned by the port's existing scene tests. A change to tie ordering, the cone threshold or exclusion on a failed cycle can pass the basic acquire-and-cycle cases.

## Evidence

- C: `src/game/gameplay-ai/gFindNearestOpposingEntity.c:54` (`func_8006C224`) scans eligible opponents with a strict distance cap. `src/game/gameplay-ai/gAcquirePlayerLockOnTarget.c:51-68` (`func_8006C34C`) manages exclusion and retains the target on a failed replacement.
- C host: `tests/host/leaf_lock_on_harness.c:161,210`, `@leaf 8006C224` and `@leaf 8006C34C`, covers eligibility flags and IDs, exclusion and tie ordering, failed replacement, and the exact cone boundary versus one LSB outside.
- Port: `src/FutureCop.Game/PlayerAim.cs:19-41,85-98` implements acquisition, used by `src/FutureCop.View/LevelScene.cs:728`. `git grep -nE '8006C224|8006C34C|gFindNearestOpposingEntity|gAcquirePlayerLockOnTarget' -- tests` is empty. The renamed production path is already exercised end to end by `tests/FutureCop.Assets.Tests/PlayerLockAndWeaponActionTests.cs:89,137` for normal acquisition, target retirement and a two-target cycle. This follows the delivered acquisition work; it does not reopen Todo 98 or the weapon paths that consume its result.

## Task

Port the acquisition boundary vectors to tests against `PlayerAim.Acquire`. Keep normal aiming behavior and the range/cone implementation unchanged unless an exact C-backed vector exposes a divergence.

## Acceptance

- Test positive and negative eligibility, strict nearest/tie ordering, failed cycle retention and exclusion, and the two adjacent cone boundary cases with original fixed-point inputs. Cite both PS1 addresses in the new tests.
- Show a regression fails if the strict tie check becomes non-strict or a failed cycle drops the exclusion. Keep the existing scene tests passing.
