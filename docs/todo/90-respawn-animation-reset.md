## Problem

After respawning, the mech keeps stale animation and motion state: the body can stay on
the death clip or in an airborne bit until the first movement input re-selects a clip.
Retail resets both animation tracks and the motion state before the unit re-enters play.

## Evidence

- Retail: `gRespawnPlayerEntity.c:138-176` calls `gResetCompoundEntityAnimation`
  (`func_80051AF8`) at `:176`, which restarts both tracks at clip 0, zeroes the motion and
  clears the flags - the same state `gInitPlayerUnit.c:173` produces at spawn.
- Port: `src/FutureCop.View/LevelScene.cs:1271-1276` copies only the checkpoint position on
  `Respawned`. `git grep -n "MechAnimation.Play" -- src/FutureCop.View` is empty, so no
  track reset happens in the view, and `MechBody.Bits`/`State` keep their death values.

## Task

1. On the respawn hook, restart both walker tracks at clip 0 and clear motion, state and
   flags to the spawn values.
2. Assert the reset in a kill-then-respawn test through the production frame path.

## Acceptance

- After respawn the walker starts on clip 0 with the spawn motion state at the checkpoint
  position, and the first movement input continues from there.
- Regression test fails when the reset is removed; full retail suite green.
