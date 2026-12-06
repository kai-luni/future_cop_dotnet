## Problem

Queued player command `0x5F` is left in the queue and does not clear the active lock target. The port's player command pass only recognizes the objective-label command `0x61`.

## Evidence

- C: `src/game/gameplay-ai/gDispatchQueuedPlayerCommands.c:76-105` (`func_800585B8`) clears only the player control's current target pointer (`+0x6C`) on `0x5F`, then removes that queue entry without advancing the cursor. `gUpdatePlayerEntity.c:213` runs that pass. `gAcquirePlayerLockOnTarget.c:51-68` distinguishes the current pointer, identity and exclusion state. `tests/host/leaf_fewmore_b_harness.c:554` (`@leaf 800585B8`) covers clearing the pointer and dispatch/compaction.
- Port: `src/FutureCop.View/LevelScene.cs:693-712,1915` runs the live pass but skips every opcode other than `0x61`. `src/FutureCop.Game/PlayerAim.cs:14-19` holds the active lock. The scene acquisition/cycling tests and Todo 144 do not drive a queued clear; Todo 96 is about the label path.

## Task

Wire `0x5F` to the live lock in the existing player command pass. Clear the mapped pointer rather than resetting all aim state, and consume only the handled entry. Leave `0x60`/`0x62` and their separate field mappings out of scope.

## Acceptance

- Acquire a target normally, enqueue `0x5F` through the player command queue, and advance the production dispatch with reacquisition disabled for the assertion. The lock is gone and the command consumed; a following handled entry is still executed in the same pass, while an unhandled entry remains.
- Cite `func_800585B8`. The regression fails if the clear or dequeue is removed. Do not claim a shipped script uses `0x5F` without locating it.
