## Problem

The solo Precinct Assault results panel shows victory or defeat and three stats, but not the round just played. The original snapshots the round on the first results draw and advances its session counter only for a win.

## Evidence

- C: `src/game/gpu-2d-hud/gDrawPlayerResultsScreen.c:108-118,157-162` (`func_80028164`) formats `session + 0x4C` plus one only on solo results entry; it increments that session field only when the two result words differ. Later draws render the already formatted round text. `tests/host/leaf_entity_harness.c:743-756,770-817` (`@leaf 80028164`, `tests/host/leaf_entity_test.sh`) seeds round counter 5, observes formatting argument 6 and a counter of 6 on the first winning solo draw, and verifies a cached results draw skips initialization.
- Port: `src/FutureCop.View/LevelSceneMatchResults.cs:49-65` latches the outcome, and `tools/FcMainMenu/MenuFlow.cs:398-410,608-614` enters and exposes the results panel without a round label. `git grep -nE '80028164|ResultRound|RoundNumber|RoundFormat|RoundCounter' -- tests/FutureCop.Assets.Tests` finds a stat-reading comment, not round assertions; `tests/FutureCop.Assets.Tests/PrecinctAssaultMatchEndTests.cs:80-113` reaches and renders the real CONFT result for both outcomes but checks only the outcome heading and scene freeze.

## Task

Latch and show the solo round number in the existing results flow. Use a named progression value and a stable display snapshot; check the port's session-word mappings before mapping the C offset to shared VM storage. Leave game progression, difficulty changes, split results and other results graphics outside this task.

## Acceptance

- Starting from a completed-round count of 5, solo victory presents round 6 and updates the count to 6 once. Solo defeat also presents round 6 but leaves the count at 5. Rebuilding the panel must neither change the label nor increment the counter again. Cover the two entry cases at the state seam.
- Extend the existing CONFT match-end fixture to verify that the real results panel presents the first round and keeps it unchanged across repeated panel reads for both outcomes. Removing the label or updating the counter on redraw fails a regression. Cite `func_80028164`.
