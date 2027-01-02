## Problem

The first team retirement in Crime War starts a timer, not just a one-shot horn. The port stores a byte latch. It cannot reach the original threshold or request screen state 6 on the following tick.

## Evidence

- PS1 `b0b3084d`: `src/game/gameplay-ai/gRetirePlayerUnit.c:8,104-134` takes the signal path when session +0x5C is not 1 and screen state is not 5. `src/game/gameplay-ai/gSignalFirstTeamRetirement.c:36-48` (`func_80025CFC`) sets the indexed halfword to 1 even when +0xDE suppresses sound. `tests/host/leaf_hw_free_a_harness.c:1345-1384`, `test_80025CFC`, `@leaf 80025CFC`, checks both slots and repeat suppression.
- `src/game/gameplay-ai/gRunSoloSessionFrame.c:186-198` and `src/game/boot-frontend/gRunSessionFrame.c:236-255,277-292` call `src/game/gpu-2d-hud/gTickPlayerTransitionFade.c:37-47` (`func_80026F68`). A nonzero team timer wins over the flash branch. `tests/host/leaf_fifty_a_harness.c:531,575-583`, `test_prim_emitters`, `@leaf 80026F68`, checks the pre-increment threshold. `src/game/boot-frontend/gInitializePanelInputActions.c:66-67` clears both timers.
- Port `53e9b96e`: `src/FutureCop.Game/PlayerUnit.cs:295-307` calls the retirement hook. `src/FutureCop.View/LevelScene.cs:3887-3888,3962-3974` latches `_teamRetired`; `:2229-2241` has no corresponding transition tick. `git grep -nE 'gTickPlayerTransitionFade|80026F68|_teamRetired' -- tests` exits 1. `tests/FutureCop.Assets.Tests/RetirementHornTests.cs:48-86` checks sound, not threshold timing.
- `tools/FcMainMenu/MenuFlow.cs:1222-1225,1700-1708` starts firing and steps the session. At this base `src/FutureCop.View/LevelScene.cs:1125,3964` uses a spawner initialized to 1. PR 97 head `2d6d24d9` changes the producer gate to `IsSessionActive` (`LevelScene.cs:4005-4006,4030-4035`) but still stores a byte. Reuse that gate if present; do not duplicate the retirement rework.

## Task

Advance the two signed team halfwords at the original frame calls and publish state 6 through the live screen-state field. Use the actual mode word, not spawner presence. Share the transition call with TODO 373 if present; its distance flash, horn production and subsequent menu routing are not this task.

## Acceptance

- Start a real Crime War session, verify +0x5C is zero, retire a player through the normal damage/deferred path and trace the first value 1 into the timer tick. Repeat signals must not restart it. Cover muted +0xDE, loading state 5 and a mode-1 Precinct Assault control. Do not substitute a bare no-spawner scene for the positive case.
- Transfer `0x380 + 4`: store `0x384` without changing the screen, then write 6 on the next eligible call. Reach the threshold from the producer too. Advance once per applicable slot, not per movement substep or redraw; preserve the solo map bypass, the split call positions and independent slot reset.
- Prove the screen-state write on the frame path. Comparing after addition or narrowing the counter to a byte must fail; restore exactly, rebuild and rerun. No claim about the destination screen beyond this handoff.
