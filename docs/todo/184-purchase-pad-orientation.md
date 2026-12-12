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
