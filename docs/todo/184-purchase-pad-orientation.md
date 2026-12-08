## Problem

In Precinct Assault, the purchase pads at a captured base — the tiles you stand on to buy tanks
and aircraft — are drawn facing the wrong direction. Kai reported it during the playtest of the
eight-todo package (PR #58): with a base owned, the pad tiles are visibly rotated away from the
orientation the original gives them.

## Evidence

- Report: Kai, Precinct Assault playtest, PR #58 head `3567521`. Map, base and exact pad ids were
  not recorded; the observation is the base purchase pads in general.
- The pads are **not** drawn from a dedicated pad renderer. They are ordinary `Cact` type-0x60
  scene nodes: `gLoadActorChunk.c:109-110` (`case 0x60: gLoadDeferredSceneAsset`) →
  `gSpawnSceneNode` (`func_80083A10`). The port reaches them through
  `MapObjectRegistry.PlaceDeferredSceneAssets` and draws them in the `SceneProps` pass of
  `LevelScene.Render` (`src/FutureCop.View/LevelScene.cs:3078-3106`).
- Census over the five shipped Precinct Assault missions (fresh probe, `PA/*.MIS`, `FC_RETAIL_DISC`):
  model 62 is the pad tile. Type-0x60 node counts and the model-62 tiles per map, with their authored
  yaws: CONFT 89 nodes / 47 tiles (yaw 0×8, 0x400×14, 0x600×3, 0x800×8, 0xC00×11, 0xE00×3), HK 151 /
  22, JOKE 75 / 8 (all 0x400), SLIM 75 / 3, OVMP 0 / 0. The tiles are explicitly directional and
  several distinct headings ship in one map.
- The main-base pads themselves (type-95 map zones, `800319D4.c`): CONFT P1 pads `106` (heli, cost 1)
  and `107` (tank, cost 1) sit at `(562944, 871936)` and `(570368, 897024)`; the nearest model-62
  tiles are `196` at yaw `0x400` for both (`13562` and `19974` manhattan units), with `197` next for
  pad `107`. The P2 pair `108`/`109` sits against yaw-`0xC00` tiles (`352`/`353`). So the pad's facing
  is carried entirely by the tile record's `+0x14` yaw.
- The port's orientation for such a node is `SceneProp.Basis`
  (`src/FutureCop.Game/MapObjectRegistry.cs:589-608`): `MechWalker.RotationMatrix(Yaw, Pitch, Roll)`
  with `Yaw = +0x14`, `Pitch = +0x18`, `Roll = +0x16` (gated to 0 when flags bit `0x40` is set),
  then the three Q6 row scales from `+0x1F..+0x21`, then the upright correction when `+0x22` is
  non-zero.
- That mapping is the first thing to question: the C calls
  `gBuildRotationMatrix(px, py, pz, &node->mat[0][0])` at `gSpawnSceneNode.c:326` with
  `px = req->unk14`, `py = req->unk18`, `pz = req->unk16` — that is `x = +0x14`, `y = +0x18`,
  `z = +0x16`, exactly the port's order. `gBuildRotationMatrix` itself (`func_800188D0`) is ported
  verbatim in `MechWalker.RotationMatrix` and is already pinned by the HK/JOKE/SLIM bucket census
  tests. So the angle plumbing matches the C as far as the record bytes go, and the divergence must
  be either in how the basis is *composed* into the render matrix, or in what the original
  substitutes for a pad tile specifically.
- The render side is the second suspect. `LevelScene` builds
  `new Gte.Mat(propBasis, ((X - MechWorld.X) >> 4) << 4, …)` and composes it with the view through
  `ScriptRender.Compose`, which transposes the *parent* and negates the middle row
  (`src/FutureCop.Render/ScriptRender.cs:74-99`). `MechWalker.RotationMatrix` fills a row-major 3×3;
  whether that array is the layout `Gte.Load` expects for a *local* matrix is not asserted anywhere
  by a pad-specific test — only indirectly through other model draws.
- `ShowPadMarkers`/`PadMarkers` (`LevelScene.cs:3373-3405`) are viewer-only wireframe outlines, not
  the pad graphics, and are off in normal play. They cannot be used as evidence either way.
- A type-12 `PlacedProp` builds its basis from `+0x24`/`+0x26` (`gHandlePlacedPropMsg.c:80`) and a
  type-0x60 `SceneProp` from `+0x14`/`+0x18` (`gSpawnSceneNode.c:326`); pad tiles are the latter, so
  a fix must not move them onto the type-12 path.

## Task

1. Establish from the original what a pad tile's orientation actually is, without assuming the port's
   basis path is right: re-derive `gSpawnSceneNode.c:301-357` (angle source, Q6 scaling, the upright
   correction, and the `+0x1D` bit-0x40 sound form) and compare it against `SceneProp.Basis` line by
   line. Cite file and line for every step.
2. Determine where the port's *rendered* orientation diverges. Render the CONFT P1 base pads through
   the real scene renderer with retail data and compare against the original's orientation. A draw
   count or a debug outline does not answer this; the comparison must be of the actual pad graphics.
   If the original's visual cannot be reproduced in this environment, say what evidence is missing
   instead of inferring a sign.
3. Fix the cause, not the symptom: if the fault is in the composed matrix layout, correct it where
   the layout is built and check every other caller of that path for the same flaw. Do not special-case
   pad records or add a per-model yaw correction table.
4. Add regressions that fail without the fix. At minimum: a test asserting the pad tile's composed
   orientation (recorded as the exact basis or the projected corner positions for a named ship-ped
   tile) and, if the fix touches composition, a test that pins the orientation of a non-pad scene node
   as well so a global change cannot silently rotate unrelated props.

## Acceptance

- The CONFT main-base purchase pads and at least one outpost pad render with the orientation the
  original gives them, demonstrated through `LevelScene.Render` with retail data.
- The fix cites the C file and line it restores, and the same substituted value is shown to be wrong
  for the previously passing case.
- Each new assertion is proven by a mutation that turns it red, restored byte-identically afterwards.
- Full `FutureCop.Assets.Tests` with `FC_REQUIRE_RETAIL=1` reports zero failures and zero skips; no
  assertion weakened, no golden re-pinned without per-pixel attribution, no skip added.
- No unrelated scene prop changes orientation: the non-pad node regression stays green.

## Open

- Kai's exact base and pad ids are unrecorded. The CONFT P1 pair (`106`/`107` against tiles `196`/
  `197`) is the candidate named here, not necessarily the pad he saw.
- Whether the defect is a global composition error (affecting all `SceneProps`) or specific to the
  pad tiles is exactly what step 2 has to settle; if it is global, other `SceneProps` are already
  drawn wrong today and the census tests would not have caught it.

## Implementation

Status: **cause not established**. No divergence exists in the node-orientation path this todo
names, and the pad graphics the report describes are not drawn by that path. Everything below is a
retail-data result from `build/disc/files/PA/CONFT.MIS`; no production file was changed.

### The original's node orientation, step by step

- `gLoadActorChunk.c:109-110` (`case 0x60: gLoadDeferredSceneAsset`) resolves the record's first
  `aRSL` Cobj and calls `gSpawnSceneNode(record - 4, model, -1, 0)` (`gLoadDeferredSceneAsset.c:58-59`,
  `gSpawnSceneNode.c:246`): request pointer = the `tACT` payload, `arg3` null, so the transform is
  built from the record, never from a passed matrix.
- Position: `node +0x28/+0x2C/+0x30 = req +0x08/+0x0C/+0x10`, y replaced by
  `gQuerySurfaceHeight(pos, sel) + (req+0x1A << 4)` unless the alignment code `+0x1C` is -99
  (`gSpawnSceneNode.c:292-299`).
- Angles: `px = req+0x14`, `py = req+0x18`, `pz = req+0x16`, each replaced by
  `func_80019668() & 0xFFF` when negative, `pz` forced to 0 and `+0x16` taken as the positional-sound
  id when flag bit 0x40 of `+0x1D` is set (`:301-325`), then
  `gBuildRotationMatrix(px, py, pz, &node->mat[0][0])` (`:326`).
- `gBuildRotationMatrix` (func_800188D0): `x` is the Y turn, `y` the X turn, `z` the Z turn. For the
  pad records only `x = 0x400` or `0xC00` is non-zero, so the `z == 0 && y == 0` arm applies
  (`gBuildRotationMatrix.c:64-73`): `m[0] = cx`, `m[8] = m[0]`, `m[6] = sx`, `m[2] = -sx`, `m[4] =
  0x10000`, `m[1] = m[3] = m[5] = m[7] = 0`, with `(sx, cx)` from `gSinCos` (func_8001846C,
  `gSinCos.c:26-46`: 4096-step table, quadrants 0..3 = `(s, c)`, `(c, -s)`, `(-s, -c)`, `(-c, s)`).
  The 9 words are row-major, i.e. rows are the images of the local axes in the engine's row-vector
  convention: `gGteLoadRotation` (func_80010820) packs `R11 = m[0]`, `R12 = m[3]`, `R13 = -m[1]`,
  `R21 = m[6]`, `R22 = -m[4]`, `R23 = -m[7]`, `R31 = m[2]`, `R32 = m[5]`, `R33 = m[8]` (register
  pairs `$0..$4`, first component in the low half), i.e. `R = F*M^T` with `F = diag(1,-1,1)`, and
  `mvmva` then computes `MAC = R*V = F*(v^T M)^T`.
- Q6 row scales: row `i` (words `+0x4`, `+0x10`, `+0x1C`) times `(s8)(req+0x1F+i) >> 6`, skipped
  when the three bytes are `0x40` (`gSpawnSceneNode.c:328-349`; the guard compares the byte and the
  `u16` at `+0x20` against `0x4040`).
- Upright correction: `req+0x22 != 0` sets flat 1, 3, 5, 7 to 0 and flat 4 to `0x10000`
  (`:351-357`) — five writes, all present.
- Draw: `gDrawCellWindowModels.c:243` submits the node; `gProjectModelInstance` (func_80013F08) hands
  the node block (`+0x4` matrix, `+0x28` position) to `gTransformToViewSpace` (func_800178DC:
  position -= eye, `gGteLoadRotation(camera->matrix)`, `gGteTransformWords(block, dest, 4)`) and
  loads the result with `gGteLoadMatrix` (func_80010750) before `func_8001047C` projects the model
  vertices. `func_8001006C` masks each word to `s16` after `>> 4` and stores `(IR1 << 4, -IR2 << 4,
  IR3 << 4)`.

`SceneProp.Basis` (`MapObjectRegistry.cs:589-608`), `MechWalker.RotationMatrix`
(`MechWalker.cs:368-448`), `RetailAngles.SinCos`, `Gte.Load`/`Gte.Mvmva`/`Gte.Rtps` and
`ScriptRender.Compose` reproduce every step above; the composed matrix equals `L * P` in row-major
storage, which is exactly what `gTransformToViewSpace` + `func_8001006C` produce. Verified by
arithmetic against the retail register packing (`tests/golden/render.vectors` `ml_pack` agrees) and
by the C-derived constants now pinned in `tests/FutureCop.Assets.Tests/PurchasePadOrientationTests.cs`.

### What the pads actually are

Rendering CONFT through `LevelScene.Render` at the P1 base (`(562944, 871936)`) with retail data
separates the layers:

- The black floor plate with the yellow unit glyph at pads `106`/`107` is **map terrain**, not a
  prop: disabling the type-0x60 pass (`ScenePropsDisabled`) and, separately, the type-11 sign pass
  (`TerrainSignsDisabled`) leaves it byte-identical. No scene node of any kind sits at the pad
  centre; the nearest model-62 tile (`196`) is 13562 manhattan units away.
- The unit/cost glyphs are Cact **type-0x0B** actors (models 40 and 41) at `(560512, 872700)`,
  `(568832, 897792)`, `(1405824, 830852)`, `(1397632, 806146)` with `+0x26` yaws 0x400, 0x800, 0xC00
  and 0x000; they go through `LoadTerrainSigns` -> `gInitType11Entity.c:172-183` (the plain yaw
  matrix `[c,0,-s; 0,0x10000,0; s,0,c]`, byte-identical to `MechWalker.RotationMatrix`'s yaw arm).
- Model 62 is a wedge-shaped prop (vertices 0..23, 3DBB `0 -218 625 380 423 675 883 775`, apron at
  local +z 1046..1300) drawn near, not on, the pads.

So the todo's premise - purchase pads = model-62 type-0x60 nodes - does not hold on the shipped
data, and the pad plate's painted arrow is a tile graphic, not a node transform.

### Candidates eliminated

1. Angle plumbing: `+0x14` is the yaw (`py = +0x18`, `pz = +0x16`), and `unk50.half.low = req+0x14`
   in the spin path (`gSpawnSceneNode.c:270`) confirms it. Port matches.
2. Yaw sense inside `RotationMatrix`: byte-for-byte the retail C for all four fast-path arms,
   including `m[2] = -sx`, `m[6] = sx` and the `sy/cy/sx/cx >> 2` three-axis arm. `SinCos` matches
   `gSinCos` quadrants exactly.
3. The `Gte.Mat` row/column question: `Gte.Load` reproduces the func_80010750/80010820 packing and
   `render.vectors`'s `ml_pack` matches it; `Compose` is `gTransformToViewSpace` + `func_8001006C`,
   and the composition of a node basis with an inverse view lands exactly on the identity
   (`PurchasePadOrientationTests`).
4. Q6 scaling and the upright correction: row order, guard and the five flat indices match.
5. `ShowPadMarkers` is viewer-only and off in play.
6. The pad plate and the glyphs come from paths (terrain tiles, type-11 actors) whose orientation
   math is also C-faithful; no per-model yaw table or pad special case was added, and none is
   justified by the data.

### Tests added

`tests/FutureCop.Assets.Tests/PurchasePadOrientationTests.cs`:

- `PadTile196KeepsTheAuthoredQuarterTurnThroughTheComposition` - basis, composed 9 words, composed
  translation and the loaded `R`/`TR` of tile `196` (yaw 0x400), constants derived from the C by
  hand (not read off the port).
- `PadTiles352And353KeepTheAuthoredThreeQuarterTurnThroughTheComposition` - the same for `352`/`353`
  (yaw 0xC00), whose front is the mirror of tile 196's.
- `NonPadProp83StaysUnrotatedThroughTheSameComposition` - model-55 node `83` (yaw 0, no tilt, no
  spin): identity basis and a composed matrix equal to the view, so a global composition change
  cannot silently rotate unrelated props.

Mutation evidence (each mutation reverted with `git checkout`, `git diff --stat` empty afterwards):

| mutation | result |
| --- | --- |
| `RotationMatrix` yaw arm `m[6] = -sx; m[2] = sx` | 2 failed (both pad tests), guard green |
| `ScriptRender.Compose` load `pw[i*3+j]` instead of `pw[j*3+i]` | 3 failed (all) |

Full suite with `FC_REQUIRE_RETAIL=1` (`dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj`):
4569 passed, 0 failed, 0 skipped, exit 0 (was 4566 before the three new tests).

### Open

- The reported defect is not reproducible from the data: the pad plate is terrain and every
  orientation path involved is C-faithful, so the tests above pin the retail orientation rather than
  a fix. To close this, the playtest needs the base, the pad id and a screenshot of the original next
  to the port's render for that same view.
- If the arrow on the pad plate really is mirrored against the original, the remaining suspect is the
  tile packet's UV-to-corner pairing in `TerrainRender.EmitPolygon` (func_800648E8), which is outside
  this todo's scope and has no per-pixel reference in this worktree.

## Second attempt

Status: **layer established, no C-vs-port divergence found, no production behaviour changed.**
The first attempt's derivation of the node-orientation path stands; its conclusion about *which
layer draws the pad* does not.

### The pad is a type-11 model, not terrain

Method: the pad is rendered from `build/disc/files/PA/CONFT.MIS` through `LevelScene.Render` with
the walker parked on pad 106 `(562944, 871936)` (`AttachWalker`, `DrawMech = false`) and the camera
straight down (`LevelCamera(0, 89, 0x900)`; screen right = world +x, screen down = world +z), then
the frame is captured and diffed against the two diagnostic passes. Counts, not source reading:

| comparison | changed pixels | bbox |
| --- | --- | --- |
| both passes vs `TerrainSignsDisabled` | 5623 | (87,85)-(167,158) = the whole plate |
| both passes vs `ScenePropsDisabled` | 35 | (310,0)-(319,5) = a screen corner |
| both passes vs both disabled | - | the pad is empty terrain, plate and icon gone |

The same split appears from the base overview (`LevelCamera(0, 55, 0x2C00)`): the sign pass owns 693
pixels at the two icon plates, the prop pass 2662 pixels on four translucent wedges and the shaft
over the walker. So the black plate with the unit icon and the cost digit - what a player stands on
and reads as "the pad" - is `Cact` type `0x0B` record `10` (model 40, aircraft) and `11` (model 41)
of the P1 base, `17`/`32` of the P2 base, drawn by the `QueueTerrainSigns` pass. It is not a map
tile, and the first attempt's "the pad graphic is pure map terrain" is wrong: toggling
`TerrainSignsDisabled` alone removes the plate.

Two further corrections to the first attempt's census: type-0x60 node `196` (model 62) sits at
`(562432, 884986)`, manhattan 4730 from the pad centre - 296 model units, well inside the pad's
6544 half-extent - not 13562 units away. Model 40 and 41 are the same twelve-vertex, nine-polygon
wedge (bounds `x -154..153`, `y -1..451`, `z -156..188`, front at local -z); they differ only in
texture, so the icon of a pad is its record's model and the facing of a pad is its record's yaw.

### The type-11 orientation path is C-faithful at every step

| step | C | port |
| --- | --- | --- |
| record gate | `gLoadActorChunk.c:157-163` spawns the Cact actor at load (`gGetEntityHandlerForType` -> `gSpawnQueuedEntityAndGetId`) | `LevelSceneTerrainSigns.cs:19-25` |
| fields | `gInitType11Entity.c:148-151`: `mode = +0x24`, `base = +0x28`, `flag = +0x25`, `angle = +0x26` | same offsets at `:28-32` |
| surface rank | `gInitType11Entity.c:153-162` (`mode 0 -> -1`, `1 -> -2`, else `mode - 2`), height `gQuerySurfaceHeight(...) + base` | `:29-31` |
| angle range | `gInitType11Entity.c:171` `gSinCos`, 12-bit (`gSinCos.c:36-58`) | `RetailAngles.SinCos`, same quadrants |
| basis | `gInitType11Entity.c:172-183` nine words, `row0 = (cos,0,-sin)`, `row1 = (0,0x10000,0)`, `row2 = (sin,0,cos)` | `:33-34`, byte-identical |
| draw | `gHandleType11EntityMessages.c:68-69` message 2 -> `gProjectModelInstance` -> `gTransformToViewSpace` | `QueueTerrainSigns` `:48-58`, same `Compose` as the scene props |

Behavioural check that the yaw is read, applied and signed as the C says: record 11 (`+0x26 = 0x800`)
and record 17 (`+0x26 = 0x000`) are the same model, and their plates render exactly half a turn
apart - the cost digit jumps from below the icon to above it while the icon flips - which neither a
dropped yaw nor a masked angle can produce.

### Terrain eliminated with the retail harness, not by reading

`tests/golden/level.vectors` carries 73 `TILE` cases whose expectations were emitted by the
*unmodified* retail units (`gcc 2.7.2` + `maspsx`, qemu, GTE cop2 traps): `fnv1a32` of the whole
packet pool plus all thirteen words of packet 0. `LevelTerrainTests` runs them every suite, so
`func_800648BC`/`func_800648E8`/`func_80065134` in `TerrainRender` - including the UV-to-corner
pairing, the `v3,v2` fan reorder of the `k == 1` and `k == 3/5/7` layouts and the `0x800`
`gTileUvOffset` shift - are byte-identical to retail. The last suspect of the first attempt, a wrong
UV-to-corner pairing in `EmitPolygon`, cannot be the cause: the emitted packets are the retail ones.

### Regression pinning the layer

`tests/FutureCop.Assets.Tests/PurchasePadOrientationTests.cs`, next to the first attempt's three
tests (which stay green):

- `Pad106PlateIsDrawnByTheTerrainSignPass` - the reference-count method above as an assertion: the
  sign pass must own more than 2000 pixels of the pad close-up with a bbox over the plate, the prop
  pass fewer than 500. Mutation: `QueueTerrainSigns` returning early -> red ("only changed 0
  pixels").
- `PadPlateSignsKeepTheAuthoredHeadingsOfTheType11Basis` - the nine basis words of records
  10/11/17/32, hand-derived from `gInitType11Entity.c:172-183`, plus the half-turn relation between
  the two bases. Mutation: `-sin` -> `sin` in the basis -> red.

Read through the new `LevelScene.TerrainSignPlacement` probe (`LevelSceneTerrainSigns.cs:41-46`), the
read-only counterpart of the existing `TerrainSignsDisabled` switch.

### Open

- The absolute heading still has no reference in this worktree: the port applies the C's formula to
  the C's field with the C's sign, but nothing here proves what the original *looks* like, so a
  global sign error that the C itself carried cannot be excluded. What settles it: one screenshot of
  the original at CONFT pads 106/107 (or 108/109) from any fixed camera, compared against
  `LevelScene` at the same camera - the plate's icon and digit make the heading readable.
- Seventeen type-0x0B records of model 28 (the helipad markers, six vertex chunks and one animation
  clip) are not drawn at all, because `LevelSceneTerrainSigns.cs:25` skips animated models. That
  is a missing graphic at the outposts, not a rotated one, and it needs the type-11 animation tick
  (`gHandleType11EntityMessages.c:91-94`) rather than a static frame.
