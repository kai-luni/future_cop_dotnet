## Problem

Retail draws every base-handler entity with a model UV offset taken from its +0x92/+0x93 bytes. A
captured Precinct Assault outpost shifts those bytes, so its texture changes with the owner. The port
computes the bytes but never applies an offset, so captured outposts (and every entity whose record
seeds a non-zero offset) draw with the default texture coordinates.

## Evidence

- Original:
  - `gEntityBaseHandler.c:83-87`: message 3 draws via `gSubmitModelWithUvOffset(object, 1)`.
  - `gSubmitModelWithUvOffset.c:54-72` (`:63`, `:67`): if the +0x90 word's high half is non-zero, call
    `gSetModelUvOffset(+0x92, +0x93)`, submit, then reset to (0, 0).
  - `gSetModelUvOffset.c:39`: `gModelUvOffset = (high << 8) | low`.
  - The offset is added to the packed u/v halfwords of each textured primitive:
    `gEmitFlatShadedPoly.c:86` (`base = gModelUvOffset`) and its additions at `:133-137,168-170`, and
    `gDrawModelInstanceParts.c:71`.
  - Seeds: `gInitEntityBase.c:116-117` (+0x92/+0x93 from tACT +0x22/+0x23).
  - Capture: `gTryCaptureObjective.c:208-211` (`+= unkFA/unkFB * mode`, mirrored to the child).
  - Other callers: `gHandleType5Entity.c:311`, `gHandleType26Entity.c:132`,
    `gHandleType27EntityMessages.c:77`.
  - C host: `leaf_hundred_a_harness.c:65` (`@leaf 80013AA0`).
- Port: `CaptureObjective` updates `Value92`/`Value93` (`src/FutureCop.Game/CaptureObjective.cs:347-356`),
  but `git grep -n '8009F580\|ModelUvOffset' -- src` is empty and no draw path reads them.
- Shipped: all 32 CONFT and all 35 HK type-0x24 records carry non-zero step bytes (tACT +0x4C/+0x4D),
  so every PA outpost capture changes the offset. 89 CONFT records carry non-zero tACT +0x22/+0x23.

## Task

Port `gSetModelUvOffset`/`gSubmitModelWithUvOffset` into the model draw. Apply the packed 16-bit add
to the u/v halfwords exactly as the retail primitive emitters do (including the carry from u into v),
for every entity draw that retail routes through func_8002ACB4. Cover the software raster and the GPU
sink. Reset to 0 after each entity.

## Acceptance

- After a CONFT outpost capture through `AdvanceSoloFrame`, the outpost's textured primitives carry the
  retail-shifted UVs. Before the capture they are unchanged.
- An entity with a zero high half draws byte-identical to today.
- Mutation: ignoring the offset turns the capture test red.
- Any golden that changes is re-pinned only with per-pixel attribution to entities carrying a
  non-zero offset.
- Assets and Gpu suites green, 0 failed, 0 skipped.

## Open

- Enumerate which port draw paths correspond to func_8002ACB4 callers (base handler, types 5/26/27)
  before wiring; do not apply the offset to scene nodes or terrain.
