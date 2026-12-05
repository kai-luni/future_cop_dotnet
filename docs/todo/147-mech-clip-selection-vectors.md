## Problem

The port selects animation clips, but its tests do not isolate the selector's direction-2 time retention, descending interval reversal or null-table no-op.

## Evidence

- C: `src/game/gpu-2d-hud/gSelectAnimationClip.c:63-91` (`func_800448D8`) records the selected clip, target, step, frame and merged flags, preserving elapsed time only for direction 2.
- C host: `tests/host/leaf_more_harness.c:783-803` (`@leaf 800448D8`) checks a null table, ascending forward and reverse, and a descending clip with direction 2 and a nonzero elapsed value.
- Port: `src/FutureCop.Game/Mech/MechAnimation.cs:13-25` (`Play`) implements the selector used by `src/FutureCop.Game/Mech/MechPlayer.cs:52-61`. `git grep -n 'MechAnimation.Play(' -- tests` finds two setup calls in `PlayerLifecycleDeathTests.cs:202-203`. The `ANIM` golden rows call `MechAnimation.Advance` (`MechWalkVectorTests.cs:385-391`); the host harness invokes `func_80044B34` (`tests/host/mech/mech_harness.c:678-682`). Keep that existing indirect coverage; add only the unpinned selector cases.

## Task

Port the host selector vectors into a focused test against `MechAnimation.Play`. Do not change the animation loop or its assets.

## Acceptance

- Match the original false/no-change result for a missing clip table and the selected index, frame, target, step, flags and elapsed fields for the forward, reverse and descending direction-2 cases. Cite `func_800448D8`.
- The new test catches unconditional elapsed reset or removal of the descending-direction inversion. Existing mech golden tests continue to pass.
