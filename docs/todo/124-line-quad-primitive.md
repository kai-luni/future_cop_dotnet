## Problem

Model part type 7 never becomes a quad in the port. `gBuildLineQuad` (`func_80015830`) projects the
two endpoints of a tapered line, offsets them along the edge normal by the per-end half width and
writes the mean depth; the port's part walk queues only the 3/4/5/6 face primitives, so a type-7 part
is drawn - if at all - as a flat one-pixel overlay line (`DrawEnemyShotLines`) instead of the retail
tapered quad. Bolts that consist only of type-7 parts (CONFT Cobj 12/14/54) and any rail/cable model
therefore do not get their retail width.

## Evidence

- PS1: `src/game/renderer-scene/gBuildLineQuad.c:67` (`__asm__("func_80015830")`), reached from
  `gPrepareModelPart` case 7 (`src/game/renderer-scene/gPrepareModelPart.c:193`). Both endpoints are
  rejected when the clip flag byte has bit 0 set; half width is `width[index + 2] * 0x200 / z`; the
  edge normal `(qy - py, px - qx)` is rescaled with the octagonal length approximation
  (`a + (b >> 2) - (b >> 6)` plus the `0x7F`/`0x20` correction); the four corners are
  `p +/- n * scale1`, `q +/- n * scale2` shifted right by 10 with a zero-length edge producing no
  offset; `out+0x10` is the mean of both endpoint depths.
- C suite: `tests/host/leaf_render_harness.c:254`, marker `@leaf 80015830`. Cases: horizontal edge
  with widths 16/16 at z `0x200`/`0x400` -> offsets 16 and 8 and depth `0x300`; vertical edge;
  3-4-5 diagonal checked for perpendicularity and length; zero-length edge; clipped endpoints
  returning 0. The harness deliberately checks the diagonal against the Euclidean length within 4%,
  not against the exact octagonal approximation.
- Port: `src/FutureCop.View/LevelSceneEnemyVisuals.cs:94-100` documents that the part walk only
  queues 3/4/5/6 and `DrawEnemyShotLines` (`:100`) overlays type-7 parts as plain lines between the
  projected endpoints, using the constant `BoltLineColour`.
- Missing-implementation proof, from the port root: `git grep -n 'BuildLineQuad' -- src tests`
  returns only the comment at `src/FutureCop.View/LevelSceneEnemyVisuals.cs:94`; a `-w` search
  (`git grep -n -w 'BuildLineQuad' -- src tests`) exits 1.

## Task

Port `gBuildLineQuad` as a part-geometry step in the model part pipeline (type 7 next to the existing
3/4/5/6 cases), producing four corners plus the mean depth, and keep the original symbol and address
in the comment. Reuse the port's existing projection and clip-flag handling. The overlay line may
stay only as a fallback for parts whose endpoints are clipped.

## Acceptance

- A `LineQuadGeometryTests` transfers the `leaf_render` fixture: horizontal and vertical edges with
  16/8 half widths, both ends offset to the same side, depth mean, zero-length edge without offset,
  and a clipped endpoint returning 0.
- The 3-4-5 diagonal is perpendicular to the edge and its offset length is within 4% of the half
  width, as in the C fixture.
- A scene draw record (or the existing golden draw rows) shows a type-7 part emitted with four
  corners and the per-end width; the raster goldens are only regenerated after the quad is confirmed
  against the C formula, and the regeneration is named in the test comment.
