## Problem

The match result records victory or defeat, but does not expose the three stats that retail resolves directly from session words. Implementing those does not require inventing writers for the other player stat fields.

## Evidence

- C: `src/game/gameplay-ai/gGetPlayerResultsStat.c:41-62` (`func_80059E9C`) resolves IDs 12–14 from session indices `0x21`, `0x19` and `0x1F` plus the signed player index; with no player it uses `0x22`, `0x1A` and `0x20` respectively. `src/game/gpu-2d-hud/gDrawResultsTextBlock.c:80` calls the dispatcher. `tests/host/leaf_hw_free_a_harness.c:812,847-854` (`@leaf 80059E9C`) supplies distinguishable session values and both player/null cases.
- Port: `src/FutureCop.Game/RpnsScriptVm.cs:118,339` owns the session words and has a production script write path. `src/FutureCop.View/LevelSceneMatchResults.cs:42-43` stores only the outcome, and `tools/FcMainMenu/MenuFlow.cs:383-384` builds the panel without stat data. `git grep -nE 'gGetPlayerResultsStat|80059E9C' -- src tools tests` locates a scene comment, not a results dispatcher.

## Task

Add a results reader for IDs 12–14 and wire it into the data supplied for the production results panel. Read the actual session words and player-slot state. Leave the other ID families, PS1 text-block rendering and layout fidelity for separate work.

## Acceptance

- Reproduce the C host vectors, including player 0 versus player 1 and the no-player selection, with distinct values in adjacent words. Cite `func_80059E9C`.
- Drive distinct session values through the normal VM write path and finish a match through the production results path. Assert the resulting menu data reads those values from the correct side, not from hard-coded defaults or a synthetic player block.
