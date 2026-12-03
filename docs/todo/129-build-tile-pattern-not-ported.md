## Problem

The 16×16 minimap/terrain shading ramp `D_800A2630` is a placeholder in the port. Retail
fills it with `gBuildTilePattern` (`func_800654F8`) every time the tileset id of a region
changes; the port hard-codes a neutral table, so the `k == 6` and `k == 7` cell packet
variants are drawn with flat modulation instead of retail's animated sine moire.

## Evidence

- Port: `src/FutureCop.View/LevelScene.cs:2196-2200` — `Ramp` is documented as a viewer
  placeholder ("`gBuildTilePattern func_800654F8` … is not ported, so every entry is the
  neutral modulation 0x80") and built as `Enumerable.Repeat((byte)0x80, 256)`.
- Port consumer: `src/FutureCop.View/LevelScene.cs:2379` passes that table into
  `TerrainRender.EmitContext(_texpages, Ramp, 0)`.
- Retail: `src/game/gpu-2d-hud/gBuildTilePattern.c` — mode 0 (top nibble 0) builds a moving
  sine moire: `n = bits 16..19`, `step = 0x100 << n`, a `(step * 15 + 1)` square grid,
  `shift = bits 20..23 + 8`, `phase = bits 8..15`, `base = gFrameTime * bits 0..7`,
  `mask = (0x1000 << n) - 1`; each cell samples `gSineLookup((base + x + row) & mask) >> shift`
  when the masked angle is below `0x1000`, adds the phase and clamps to `0..255`. Mode 1
  (top nibble 1) blends four bytes at a time from `D_800A2730`.
- Retail callers: `src/game/gpu-2d-hud/gDrawRegionTiles.c:31` — `obj[0x36F]` is the tileset
  id and `func_800654F8` runs on change.
- Retail consumer of the result: `src/game/renderer-scene/gEmitCellPolygon.c:36,73` — the
  `k == 6` branch indexes the ramp by the `arg3` nibbles and the low three bits of the
  descriptor ("16x16 shading ramp"), then returns early.
- C host coverage exists and is green: `tests/host/leaf_scene_harness.c:1139` (`@leaf 800654F8`,
  "mode 0 sine-grid clamp/flatten/mask and mode 1 mirrored 4-byte blend"), listed in
  `tests/host/leaf_scene_test.sh:28`.
- Port-side absence proof: `rg -n 'gBuildTilePattern|800654F8' --glob '*.cs' src` matches only
  the placeholder comment in `LevelScene.cs`; `rg -n 'Ramp' --glob '*.cs' src` matches only
  the declaration and the `EmitContext` argument. There is no port symbol to test.

## Task

1. Port `func_800654F8` into `FutureCop.Game` (or `FutureCop.View`) as a pure function
   `BuildTilePattern(uint input, byte[] destination, byte[] source, int frameTime)` that
   reproduces both modes bit-exactly, including the sine-lookup clamp, the
   `(0x1000 << n) - 1` mask, the `>> shift` and the `0..255` clamp. Keep the original function
   boundary and the symbol/address in the doc comment.
2. Fill `LevelScene.Ramp` from it on tileset change instead of a constant, following
   `gDrawRegionTiles` (tileset id from the region record, rebuild only on change).
3. Add a regression test that feeds the same command words the C host suite uses and compares
   the whole 256-byte table against independently computed expectations (mode 0 for several
   `n`/`shift`/`phase` combinations, mode 1 for the blend) — not against a golden blob copied
   from the port's own output.
4. Assert the production path: the scene's `Ramp` is no longer all `0x80` after a real mission
   load, and a tileset change rebuilds it.

## Acceptance

- `Ramp` is produced by the ported function; the placeholder comment is gone.
- Mode 0 and mode 1 tables match the C host vectors byte for byte.
- A regression test fails if the sine sample, the mask or the clamp is altered.
- Full `.NET` retail suite green, no assertion weakened.
