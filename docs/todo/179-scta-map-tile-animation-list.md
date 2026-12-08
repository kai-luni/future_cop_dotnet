## Problem

A `Ctil` section that carries an `ScTA` chunk holds animated map tiles. The port records only the
section id and an explicit "not ported" comment, so every animated terrain tile in the shipped
missions renders with its static first frame, and `TilePattern.StepMapTileAnimations` deliberately
stops before the entry-list half of the retail stepper.

## Evidence

- C: `src/game/memory-resources/gParseMapSectionChunks.c:84-89` (`func_800639D4`) prepends the
  chunk to `gMapTileAnimList` (`D_8009FA04`) and relocates each entry's `p`/`q` pointers
  (`:95-105`). `src/game/gpu-2d-hud/gStepMapTileAnimations.c:65` walks that list, `:73` dispatches
  entries with `type < 16` to the timer/wrap modes, `:123-131` handles the trig types via
  `gSinCos` with the `+0x10000` bias and the `max - 1` clamp, and `:139` copies the new source
  frame into the destination.
- C host: `tests/host/leaf_scene_harness.c:993`, marker `@leaf 800639D4`, covers the `ScTA` list
  link and entry relocation; `tests/host/leaf_render_harness.c:872` (`@leaf 80063568`) covers the
  `D_800A2730` counter half only.
- Shipped data (this checkout's disc, `build/disc/files`): 38 `ScTA` chunks in 7 archives —
  `LAX2.MIS` 12, `LAX1.MIS` 10, `HK.MIS` 8, `OVMP.MIS` 4, `M3A.MIS` 2, `M3B.MIS` 1, `OV.MIS` 1.
- Port: `src/FutureCop.Assets/LevelMap.cs:197` exposes `SectionsWithAnimations` and `:263-266`
  records the id with the comment "Texture animation records (relocation + D_8009FA04 chain) are
  not ported"; `git grep -n 'SectionsWithAnimations' -- src tools tests` shows the property has no
  consumer and no test. `src/FutureCop.Render/TilePattern.cs:100-103` states that the entry-list
  half of `func_80063568` is not ported.
- Not a duplicate: todo 145 covers the model texture-animation step modes
  (`func_800136C8`, `TextureAnimationState`), todo 137 covers the `D_800A2730` counter/source table,
  todo 129 covers `gBuildTilePattern`. None covers the `ScTA` entry list.

## Task

Parse the `ScTA` entries (source and destination relocation, kind, timer, rate, max) into a typed
list per section, keep the retail list order, and add the entry-list half of the stepper so that
the per-type modes advance the destination frame. Wire it into the production frame step next to
the existing counter half. Leave the draw-side effects for the covered k==6/k==7 packet path only
if they are already reachable with the rebuilt ramp.

## Acceptance

- Reproduce the `@leaf 800639D4` relocation case and the `@leaf 80063568` entry-list cases for
  `type < 16` and the `type == 0x11` trig branch, including the `max - 1` clamp and the identical
  frame when the computed value does not change.
- Parse a shipped archive (`LAX2.MIS` has 12 chunks) and assert the entries' relocated pointers
  land inside their own section and that the total entry count is non-zero; the base exposes zero
  entries because the chunk is skipped.
- Step the production scene for two frame deltas and assert a changed destination word, driven by
  the real mission data rather than a synthetic table.
