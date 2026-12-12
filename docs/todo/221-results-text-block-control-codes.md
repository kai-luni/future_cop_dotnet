## Problem

The results menu formats three stat lines directly. It does not interpret the retail column stream that interleaves labels, spacing commands, decimal values and rounded times. This is distinct from selecting the session words (#155) or the round label (#199).

## Evidence

- C: `src/game/gpu-2d-hud/gDrawPlayerResultsScreen.c:49-54,164-174` supplies six streams to `gDrawResultsTextBlock.c:67-106` (func_80027F80). Codes below 0x40 select labels except 0x19/0x1A/0x1B. Higher codes fetch or reuse raw stat words. `src/game/gameplay-ai/gGetPlayerResultsStat.c:41` is the stat reader.
- Retail SLUS_007.39: the middle stat stream at 0x8009AC2C includes 0x53,0x4F,0x50,0x51,0x52,0x1B; 0x80010DCC is `%02ld:%02ld`. The host verifies format arguments, not the final glyphs.
- `tests/host/leaf_entity_test.sh`, `leaf_entity_harness.c:679-713` (@leaf 80027F80) covers initial draw and cached redraw.
- Port: `src/FutureCop.View/LevelSceneMatchResults.cs:50-61` supplies the two columns; `tools/FcMainMenu/MenuFlow.cs:405-414` formats stats 12-14. `git grep -nE '80027F80|gDrawResultsTextBlock|ResultsTextTable' -- tests` finds only the comment at `PlayerResultsStatsTests.cs:116`, not a decoder regression.

## Task

Decode the retail streams on the results path using the retail label table and live player/session stats. Preserve scratch cursor/reset semantics, raw-value caching, signed width division and low-halfword colour. Keep the existing round label.

## Acceptance

- Transfer the host stream with x=100, widths 40/8/8 and colour 0x12340008. Draw only at (90,33), (98,56), (98,65), colour 8. Blank and tightened rows consume 9 and 5 pixels respectively; 0x1B stops immediately.
- Query stats 0 and 15 once, cache 27 and 18450 at indices 3 and 4, advance to 5. For ids >=15 use `(ticks + 150) / 300` before splitting time: 18450 renders `01:02`. Reset the cursor to 3 with reuse enabled and words 71 and 18000; render 71 and `01:00` without querying the player.
- Exercise a real results column, not just the decoder. Replacing the quarter-width offset with half-width or truncating time before rounding must fail.
