Status: OPEN — pkg 1225 delivered (pkg/1225; task/1225-184); the Open items below stay open.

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
  `LevelScene.Render` (`src/FutureCop.View/LevelScene.cs:5177-5248`).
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
  (`src/FutureCop.Game/MapObjectRegistry.cs:665-684`): `MechWalker.RotationMatrix(Yaw, Pitch, Roll)`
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
- `ShowPadMarkers`/`PadMarkers` (`LevelScene.cs:2946,5759,5786-5813`) are viewer-only wireframe outlines, not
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

## Status (2026-12-21, base 66313b18f12501835207e6d3e6cbfebdc4ce93ff, task/1225-184)

Still open. Re-verification base: `66313b18f12501835207e6d3e6cbfebdc4ce93ff` (pkg 1225 head); this
round changed no production or test file (the only mutation was the witness below, restored
byte-identically; `src/`, `tests/`, `tools/` are byte-identical to the base). The dated Status and
Findings blocks below carry pins that were current at their own bases; where they drifted, this
block's re-pin table supersedes them. With `FC_REQUIRE_RETAIL=1`,
`FC_RETAIL_DISC=$PWD/build/disc/files` and `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, the
forced Assets project build
(`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental -v q`)
succeeded (exit 0, 27 warnings, 0 errors). Each class below was run separately, unpiped, using
`dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~<class>"`:

| Class | Exit | Failed | Passed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| `PurchasePadSignFacingTests` | 0 | 0 | 2 | 0 |
| `DeferredScenePropTests` | 0 | 0 | 18 | 0 |
| `LinkedPropPlacementTests` | 0 | 0 | 22 | 0 |

These are the exact classes the 2026-12-20 Status names, and the totals reproduce that round
exactly. The census test `NoShippedType11RecordTakesTheSlopeAlignedBranch` also passed standalone
(exit 0, failed 0, passed 1, skipped 0); it asserts 15 archives, 85 Csac templates and 1085 Cact
actors with `+0x25 == 0` (`tests/FutureCop.Assets.Tests/DeferredScenePropTests.cs:1028-1071`). This
is shipped **data** coverage, not execution of the omitted slope arm: the default-set slope-aligned
branch (`gInitType11Entity.c:163-169`) is settled unreachable on the disc, no witness mutation
exists for it and none was invented this round — the passing census is the evidence for that arm.

Witness: replace the `_type11Basis` copy in `FillBasis` with `ModelPartPose.Identity`
(`src/FutureCop.Game/CsacUnitSpawner.cs:1029-1036`, the copy at `:1034`) — the same arm the
2026-12-20 round used at its then-current `:965`. The forced non-incremental build succeeded
(exit 0, 27 warnings, 0 errors). The `PurchasePadSignFacingTests` filter then gave exit 1, failed 2,
passed 0, skipped 0, both tests failing at `Assert.Contains` ("Item not found in collection") on the
submitted-face projection assertions; the `DeferredScenePropTests` filter gave exit 1, failed 3,
passed 15, skipped 0 — the three type-11 sign tests
(`ConftHomeBaseSigns_SpawnThroughTheCfunGateWithTheirAuthoredYaw`,
`ConftOutpostSigns_FaceTheirAuthoredYawOnceTheOutpostIsCaptured`,
`OvmpType11Sign_SnapsToTheQueriedSurfaceHeightInsteadOfTheRecordY`) red, while the census and the
non-pad/model-62 regressions stayed green. The SHA-256 of `CsacUnitSpawner.cs` before mutation and
after restore was, respectively,
`78042af7a1c3add8a4ac0d50bedd7b92d22213d3c0359a678ee6f2be79e524c3` and
`78042af7a1c3add8a4ac0d50bedd7b92d22213d3c0359a678ee6f2be79e524c3`; the mutant was
`d2788542e51fb3079b62587f0c0f4c75e1fc8cab764c509b349c1138027d1197`, and
`git show HEAD:src/FutureCop.Game/CsacUnitSpawner.cs | cmp -` confirmed the restore byte-identical.
After restoration and another forced non-incremental build (exit 0, 27 warnings, 0 errors) all three
class filters gave exit 0 again (failed/passed/skipped 0/2/0, 0/18/0, 0/22/0). This proves this one
witness, not every historical mutation.

Citation re-pin at this base (`4a190bb1` -> `66313b1`): six cited files changed —
`src/FutureCop.View/LevelScene.cs` (+932/-170 lines), `src/FutureCop.Game/CsacUnitSpawner.cs`
(+164/-9), `src/FutureCop.Game/PurchasePadSystem.cs` (+21/-18), `src/FutureCop.View/LevelWeapons.cs`,
`tests/FutureCop.Assets.Tests/DeferredScenePropTests.cs` (+16 lines: the record-driven-camera
attribution switch added in three tests and the `SubmittedSignGeometry` helper) and
`tools/FcMainMenu/Program.cs` (the todo cites no line numbers in the last two). `## Evidence` is
re-pinned in place. Current pins, old -> new, with the symbol quoted so the next drift is findable
without the line number:

| Symbol | `4a190bb1` pin | `66313b1` pin |
| --- | --- | --- |
| `LevelScene` SceneProps pass | `LevelScene.cs:4648-4695` (approximate; pass comment actually `:4662`) | `:5177-5248` (comment `:5177-5182`, draw loop `:5187-5245`, counters `:5246-5248`) |
| prop draw composition `new Gte.Mat(propBasis, …)` -> `ScriptRender.Compose` | claimed `:4690-4694`; actual `:4714-4718` | `:5229-5233` (`Compose` call `:5233`) |
| Csac unit draw loop | `:4989-5030` | `:5545-5588` (`SpawnedUnitPrimitives = spawnedUnits` `:5588`) |
| `ShowPadMarkers` / `PadMarkers` | `:5186` / `:5211-5237` | property `:2946`, call site `:5759`, method `:5786-5813` |
| `CsacUnitSpawner` type-11 ctor init | `:238-266` | `:254-282` (`else if (EntityType == Type11EntityType)` `:254`) |
| `CsacUnitSpawner.FillBasis` | `:933-968` | `:1002-1038` |
| witness arm (`_type11Basis` copy in `FillBasis`) | `:960-966` (copy `:965`) | `:1029-1036` (copy `:1034`) |
| `PurchasePadSystem._timerBytecode` | `:369,407` | `:388,426` |
| tEXT sub-chunk slice (`missionBytes[text + 12 .. text + tsize]`) | `:666` | `:685-687` |
| timer entries (`tFUN + 12 + i*20`) | `:667-700` | `:688-722` |
| `DeferredScenePropTests` census test | `:1012-1054` | `:1028-1071` |
| `ConftModel62Nodes_MatchRetailComposedCameraSpaceAndProjectedRender` | `:453` | `:453` (holds) |
| `HkNonPadType96Nodes_MatchRetailBasisAndComposedCameraSpace` | `:543` | `:547` |
| `M2cType12PlacedProp_MatchesRetailComposedCameraSpaceAndRender` | `:590` | `:599` |
| `ConftHomeBaseSigns_SpawnThroughTheCfunGateWithTheirAuthoredYaw` | `:667` | `:679` |
| `ConftOutpostSigns_FaceTheirAuthoredYawOnceTheOutpostIsCaptured` | `:928` | `:944` |
| `OvmpType11Sign_SnapsToTheQueriedSurfaceHeightInsteadOfTheRecordY` | `:973` | `:989` |

Holds at this base (files byte-identical to `4a190bb1`, re-read line by line):
`MapObjectRegistry.cs:500-510` (negative-angle draw with the `0x40` sound gate) and `:665-684`
(`SceneProp.Basis`); `ScriptRender.cs:74-99` (`Compose` `:74-84`); `RpnsScriptVm.cs` immediate push
`:325`, operand pop order `:329-338`, op 16 `GameSession` load `:407`, op 35 compare `:448`, op 56
`gSendCommandByTag` `:464-468`, op 60 `gApplySpawnerCommandById` `:473`;
`LinkedTurretPlacement.cs:143-158` (`LinkedBasePoses`); `LevelSceneTerrainSigns.cs:19-34`;
`Mech/MechWalker.cs:368-448` (`RotationMatrix`); `PurchasePadSignFacingTests.cs:35,60,105`.
Evidence repo (read-only, HEAD `76bbd14`): `gInitType11Entity.c:146-152,153-161,162,163-169,171-180`,
`gLoadActorChunk.c:109-110`, `gSpawnSceneNode.c:301-326` and `gHandlePlacedPropMsg.c:80-82` all hold.

Dated blocks keep their own historical pins, stale where the table above moves them: the 2026-12-09
Findings `MapObjectRegistry.cs:599-619` (`SceneProp.Basis`, now `:665-684`), `:484,491,497,505,515`,
`:602,603-609,610-618`; the 2026-12-14 Findings `RpnsScriptVm.cs:286-289,292-308,416,424` (current
`:325,329-338,407,448,464-468,473`), `PurchasePadSystem.cs:369,407,666,667-700` and
`LevelScene.cs:4385-4406` (Csac unit draw loop, now `:5545-5588`); the 2026-12-09 Implementation
`CsacUnitSpawner.cs:206-235,705-712,678-714,183-195,195-204,1211-1245`; and the 2026-12-15/17/18/20
Status pins superseded by the table.

The earlier Findings claim that negative-angle randomisation is absent remains stale: at this base
the port draws negative yaw, pitch and roll in `MapObjectRegistry.cs:500-510`, with the sound gate.
The initial Evidence identification of model 62 as the purchase tile remains superseded by the
historical spotlight finding below, which was not independently re-measured here; the delivered fix
concerns type-11 signs. Historical full-suite, QEMU and other mutation results below were not re-run
here. The filtered projection tests share renderer composition and do not substitute for an original
retail frame or Kai's playtest. The full retail and asset-free suites remain lead-owned checks on
the delivery SHA.

## Status (2026-12-20)

Still open. Re-verification base: `4a190bb1b1a9cc3c43110d746c24c04f0d130178`; this round changed no
production or test file (the only mutation was the witness below, restored byte-identically).
With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files` and
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, the forced Assets project build
(`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental`)
succeeded (exit 0, 27 warnings, 0 errors). Each class below was run separately using
`dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~<class>"`:

| Class | Exit | Failed | Passed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| `PurchasePadSignFacingTests` | 0 | 0 | 2 | 0 |
| `DeferredScenePropTests` | 0 | 0 | 18 | 0 |
| `LinkedPropPlacementTests` | 0 | 0 | 22 | 0 |

The totals reproduce the 2026-12-18 round exactly. The census test
`NoShippedType11RecordTakesTheSlopeAlignedBranch` also passed standalone (exit 0, failed 0,
passed 1, skipped 0); it asserts 15 archives, 85 Csac templates and 1085 Cact actors with
`+0x25 == 0` (`tests/FutureCop.Assets.Tests/DeferredScenePropTests.cs:1012-1054`). This is shipped
**data** coverage, not execution of the omitted slope arm: the default-set slope-aligned branch
(`gInitType11Entity.c:163-169`) is settled unreachable on the disc, no witness mutation exists for
it and none was invented this round — the passing census is the evidence for that arm.

Witness: replace the `_type11Basis` copy in `FillBasis` with `ModelPartPose.Identity`
(`src/FutureCop.Game/CsacUnitSpawner.cs:960-966`, the copy at `:965`). Forced
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental`
succeeded (exit 0, 27 warnings, 0 errors). The `PurchasePadSignFacingTests` filter then gave
exit 1, failed 2, passed 0, skipped 0, both tests failing at `Assert.Contains`
("Item not found in collection") on the submitted-face projection assertions. The SHA-256 of
`CsacUnitSpawner.cs` before mutation and after restore was, respectively,
`e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76` and
`e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76`; the mutant was
`508946c86fcc977ec82d27d2aad755ecaa1a9fc7988a027566285b26711796b0`, byte-identical to the mutant
quoted in the 2026-12-18 round, and `git show HEAD:src/FutureCop.Game/CsacUnitSpawner.cs | cmp -`
confirmed the restore byte-identical. After restoration and another forced non-incremental build
(exit 0, 27 warnings, 0 errors) all three class filters gave exit 0 again (failed/passed/skipped
0/2/0, 0/18/0, 0/22/0). This proves this one witness, not every historical mutation.

Citation re-pin at this base: between `57aec567` and `4a190bb1` the only cited file whose line
numbers moved is `src/FutureCop.View/LevelScene.cs` (commit `861a0e9`, net +5 lines at `:1703`), so
every LevelScene citation past that point shifted +5; `## Evidence` is re-pinned in place and the
current statement lines are: SceneProps pass `LevelScene.cs:4648-4695` (was `:4667-4714`), prop draw
composition `new Gte.Mat(propBasis, …)` → `ScriptRender.Compose` at `:4690-4694` within
`:4664-4695` (was `:4683-4714`), Csac unit draw loop `:4989-5030` (was `:5008-5049`; the
2026-12-14 Findings citation `:4385-4406` stays as stale history), `ShowPadMarkers`/`PadMarkers`
`:5186` / `:5211-5237` (was `:5205,5230-5256`). `src/FutureCop.Game/RpnsScriptVm.cs` changed only
inside line 246 (no line shift); its 2026-12-14 Findings citations (`:286-289`, `:292-308`, `:416`,
`:424`) were already stale at `57aec567` — current pins: immediate push `:325`, operand pop order
`:329-338`, op 16 `GameSession` load `:407`, op 35 compare `:448`, op 56 `gSendCommandByTag`
`:464-468`, op 60 `gApplySpawnerCommandById` `:473`. `tools/FcMainMenu/Program.cs`,
`src/FutureCop.View/LevelWeapons.cs` and `src/FutureCop.View/LevelEnemyFire.cs` also changed between
the bases, but the todo cites no line numbers in them. Every other citation was re-read at this base
and holds: `CsacUnitSpawner.cs:238-266` (type-11 init), `:933-968` (`FillBasis`), `:960-966`
(witness arm); `MapObjectRegistry.cs:500-510` (negative-angle draw with the `0x40` sound gate) and
`:665-684` (`SceneProp.Basis`); `ScriptRender.cs:74-99` (`Compose`);
`PurchasePadSignFacingTests.cs:35,60,105`; `DeferredScenePropTests.cs:453,543,590,667,928,973,1012-1054`;
evidence-repo `gInitType11Entity.c:146-152,153-161,162,163-169,171-180` and `gLoadActorChunk.c:109-110`.

The earlier Findings claim that negative-angle randomisation is absent remains stale: at this base
the port draws negative yaw, pitch and roll in `MapObjectRegistry.cs:500-510`, with the sound gate.
The initial Evidence identification of model 62 as the purchase tile remains superseded by the
historical spotlight finding below, which was not independently re-measured here; the delivered fix
concerns type-11 signs. Historical full-suite, QEMU and other mutation results below were not re-run
here. The filtered projection tests share renderer composition and do not substitute for an original
retail frame or Kai's playtest. The full retail and asset-free suites remain lead-owned checks on
the delivery SHA.

## Status (2026-12-18)

Still open. Re-verification base: `57aec567601781c6632155bc98def38c4e918e5c`.
With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files` and
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, the Assets project build succeeded
(exit 0, 27 warnings, 0 errors). Each class below was run separately using
`dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~<class>"`:

| Class | Exit | Failed | Passed | Skipped |
| --- | ---: | ---: | ---: | ---: |
| `PurchasePadSignFacingTests` | 0 | 0 | 2 | 0 |
| `DeferredScenePropTests` | 0 | 0 | 18 | 0 |
| `LinkedPropPlacementTests` | 0 | 0 | 22 | 0 |

The first two totals reproduce the earlier combined 20; the linked-prop class is the separately
cited alternate-field-set coverage, not the sign regression. The census test passed as part of
`DeferredScenePropTests`; it asserts 15 archives, 85 Csac templates and 1085 Cact actors with
`+0x25 == 0` (`tests/FutureCop.Assets.Tests/DeferredScenePropTests.cs:1012-1054`). This is shipped
**data** coverage, not execution of the omitted slope arm.

Witness: replace the `_type11Basis` copy in `FillBasis` with `ModelPartPose.Identity`
(`src/FutureCop.Game/CsacUnitSpawner.cs:960-966`), as quoted below. Forced
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental`
succeeded (exit 0, 27 warnings, 0 errors). The `PurchasePadSignFacingTests` class filter then gave
exit 1, failed 2, passed 0, skipped 0, with both tests failing their submitted-face projection
assertions. The historical filter
`FullyQualifiedName~PurchasePadSignFacingTests|FullyQualifiedName~ConftHomeBaseSigns|FullyQualifiedName~ConftOutpostSigns`
gave exit 1, failed 4, passed 0, skipped 0, reproducing the quoted four failures. The SHA-256 of
`CsacUnitSpawner.cs` before mutation and after restore was, respectively,
`e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76` and
`e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76`; the mutant was
`508946c86fcc977ec82d27d2aad755ecaa1a9fc7988a027566285b26711796b0`. A byte comparison also
succeeded. After restoration, touch and another forced non-incremental build (exit 0, 27 warnings,
0 errors), the class filter gave exit 0, failed 0, passed 2, skipped 0; the historical filter gave
exit 0, failed 0, passed 4, skipped 0. This proves this one witness, not every historical mutation.

The type-11 init citation in older status (`CsacUnitSpawner.cs:210-237, 795-802`) is stale: the
init is now `:238-266` and `FillBasis` is `:933-968`. C's default field set, height query, slope
gate and yaw matrix remain `src/game/gameplay-ai/gInitType11Entity.c:146-180` in the evidence
repo. The production sign tests remain at `PurchasePadSignFacingTests.cs:35,60,105` and
`DeferredScenePropTests.cs:667,928`; the non-pad and model-62 regressions are at `:453,543,590`.
`SceneProp.Basis` remains at `MapObjectRegistry.cs:665-684`, and its draw composition remains at
`LevelScene.cs:4683-4714` / `ScriptRender.cs:74-83`. The older sign-loop citation
`LevelScene.cs:4385-4406` is stale; the Csac unit draw loop is `:5008-5049`.

The earlier Findings claim that negative-angle randomisation is absent is stale: at this base the
port draws negative yaw, pitch and roll in `MapObjectRegistry.cs:500-510`, with the sound gate.
The initial Evidence identification of model 62 as the purchase tile is superseded by the
historical spotlight finding below, which was not independently re-measured here; the delivered fix
concerns type-11 signs. Historical full-suite, QEMU and other mutation results below were not re-run
here. The filtered projection tests share renderer composition and do not substitute for an original
retail frame or Kai's playtest. The full retail and asset-free suites remain lead-owned checks on the
delivery SHA.

## Status (2026-12-17)

Still open for two visual items: Kai's visual check of the CONFT main-base signs `50`/`52`/`54`/`56`
and outpost pair `146`/`49`, and a captured retail frame for comparison. Neither has been performed
in this verification. At base `cc9e925d357e36d07237e97454bd7be632620585`, the Assets test project
built (exit 0; 27 warnings, 0 errors). With `FC_REQUIRE_RETAIL=1` and the retail disc and executable,
`PurchasePadSignFacingTests|DeferredScenePropTests` passed 20, failed 0, skipped 0 (exit 0), both
before and after the mutation. Those tests reach `LevelScene.Render` and pin the six signs' submitted
faces against the C-derived yaw projection; the slope-branch census below is present and passes.

As a witness, replacing the type-11 `FillBasis` copy with `ModelPartPose.Identity` produced 4 failed,
0 passed, 0 skipped (exit 1) for `PurchasePadSignFacingTests|ConftHomeBaseSigns|ConftOutpostSigns`;
after byte-identical restoration and a forced rebuild the same filter produced 0 failed, 4 passed,
0 skipped (exit 0). `CsacUnitSpawner.cs` SHA-256 before and after was
`e84662bd7263e7719ddd6cf26ebed614aef5616f8ffd1e2004ed03f14574da76`; the mutant was
`508946c86fcc977ec82d27d2aad755ecaa1a9fc7988a027566285b26711796b0`. The first ordinary rebuild
following restoration retained the mutant assembly because the restored file kept its old timestamp;
the forced `--no-incremental` rebuild eliminated it before the green runs.

The full retail Assets suite was not run in this verification (filtered classes only); its acceptance
on the delivery SHA remains to be checked. Earlier full-suite and other mutation results below are
historical, not re-measured here. The sign test shares composition with the renderer and does not
replace the retail capture.

## Status (2026-12-15, historical)

Still open, for the two visual items only; no production file changed in either round of this date.
Two things closed on the code side. The unported slope-aligned arm of `gInitType11Entity` is settled by
measuring the shipped record bytes instead of assuming them: no record on the disc takes that arm, so
the port already takes the branch retail takes on every record the disc ships (`## Findings (settled
2026-12-15)` carries the census and the mutation proofs). And the code-side half of bullet 1 is now
pinned where it was missing: the faces `LevelScene.Render` submits for all six signs are the projection
of each sign's own model through the C's yaw matrix, and no other quarter turn of that model explains a
single submitted face (`## Implementation (facing evidence, 2026-12-15)`). The blocks below keep the
history of the second attempt and of the 2026-12-14 spawn finding.

- **Bullet 1 - code side met, retail capture still missing.** The CONFT main-base signs `50`/`52` (P1)
  and `54`/`56` (P2) and the outpost pair `146`/`49` reach the drawn basis and the frame
  `LevelScene.Render` submits with the orientation the C gives them - pinned through
  `LevelScene.AdvanceSoloFrame` and the renderer's own sink output by
  `ConftHomeBaseSigns_SpawnThroughTheCfunGateWithTheirAuthoredYaw` and
  `ConftOutpostSigns_FaceTheirAuthoredYawOnceTheOutpostIsCaptured` (re-run green this round, 18 passed
  in `DeferredScenePropTests`). This round adds the missing link between the C and those pixels:
  `PurchasePadSignFacingTests` transcribes `gInitType11Entity.c:171-180` over `RetailAngles.SinCos` of
  tACT `+0x26`, composes it against the view matrix the frame publishes and projects the sign's own
  model vertices, then requires every submitted corner to be one of those projections and no other
  quarter turn to explain a single submitted face. No pixel comparison against a captured retail frame
  exists; that is the remaining half of this bullet and it needs the playtest.
- **Bullet 2 - met.** The fix restores `gInitType11Entity.c:171-180` on the spawn path
  (`CsacUnitSpawner.cs:210-237, 795-802`), and the substituted value that was wrong for the earlier
  passing case is the `ModelPartPose.Identity` fallback the pad signs used before the arm existed.
  The 2026-12-15 census shows that arm is the only one any shipped type-11 record can take.
- **Bullet 3 - met.** Five mutations, each with `sha256sum` before/after and a rebuild between mutant
  and restore: `_type11Basis` arm removed from `FillBasis`, the `op 60` arm removed from
  `RpnsScriptVm`, the two reader mutations on `MissionEntities.cs` (`a99d2d26…`, `43bd19c5…`,
  `d9e42e7a…`), and this round's two facing mutations on `CsacUnitSpawner.cs` / `LevelScene.cs`
  (`c1f82042…`, `2956828c…`); every file was restored byte-identically and the suites re-run green.
- **Bullet 4 - met.** Full Assets suite at `FC_REQUIRE_RETAIL=1` -> `Passed: 5280, Failed: 0,
  Skipped: 0`, exit 0; the GPU suite -> `Passed: 144, Failed: 0, Skipped: 0`, exit 0. No skips added.
- **Bullet 5 - met.** `ConftModel62Nodes_MatchRetailComposedCameraSpaceAndProjectedRender` and
  `HkNonPadType96Nodes_*` stay green; no production file of the type-0x60 or type-12 path was
  touched.

## Status (2026-12-14)

Open, and it stays open: every code bullet below is met, but the todo's own visual acceptance needs
a playtest, and it is still the second attempt's code (`## Implementation`) that carries it - the
2026-12-14 work settled the spawn question and re-pinned it, it changed no production file except by
the mutation runs.

- **Bullet 1 — partially met.** The CONFT main-base signs `50`/`52` (P1) and `54`/`56` (P2) reach the
  drawn basis and the frame `LevelScene.Render` submits with the orientation the C gives them -
  pinned through `LevelScene.AdvanceSoloFrame` and the renderer's own sink output by
  `ConftHomeBaseSigns_SpawnThroughTheCfunGateWithTheirAuthoredYaw`, and the outpost pair `146`/`49`
  by `ConftOutpostSigns_FaceTheirAuthoredYawOnceTheOutpostIsCaptured`. No pixel comparison against a
  captured retail frame exists; that is the remaining half of this bullet and it needs the playtest.
- **Bullet 2 — met.** The fix restores `gInitType11Entity.c:171-180` on the spawn path
  (`CsacUnitSpawner.cs:210-237, 795-802`), and the substituted value that was wrong for the earlier
  passing case is the `ModelPartPose.Identity` fallback the pad signs used before the arm existed.
- **Bullet 3 — met.** Two mutations, each with `sha256sum` before/after and a rebuild between mutant
  and restore: `_type11Basis` arm removed from `FillBasis` and the `op 60` arm removed from
  `RpnsScriptVm`; both turned the new regression red at the expected assertion and both files were
  restored byte-identically (`a99d2d26…`, `43bd19c5…`).
- **Bullet 4 — met.** `FC_REQUIRE_RETAIL=1 FC_RETAIL_DISC=build/disc/files
  FUTURECOP_SLUS=build/disc/files/SLUS_007.39 dotnet test tests/FutureCop.Assets.Tests` ->
  `Passed: 4947, Failed: 0, Skipped: 0`, exit 0; the GPU suite -> `Passed: 144, Failed: 0,
  Skipped: 0`, exit 0; `dotnet build tools/FcMainMenu` -> 0 warnings, 0 errors. No skips added.
- **Bullet 5 — met.** `ConftModel62Nodes_MatchRetailComposedCameraSpaceAndProjectedRender` and
  `HkNonPadType96Nodes_*` stay green; no production file of the type-0x60 or type-12 path was
  touched.

## Findings (Settled 2026-12-09)

- **Step 1 (`gSpawnSceneNode.c:301-357` vs `SceneProp.Basis` `MapObjectRegistry.cs:599-619`)**:
  Line-by-line parity holds for every step of the basis construction:
  1. Angle sources: `px = req->unk14` (`+0x14`, `gSpawnSceneNode.c:301-307`) -> `SceneProp.Yaw`
     (`MapObjectRegistry.cs:491`); `py = req->unk18` (`+0x18`, `gSpawnSceneNode.c:308-315`) ->
     `SceneProp.Pitch` (`MapObjectRegistry.cs:497`); `pz` & flags bit `0x40` sound gate
     (`gSpawnSceneNode.c:316-325`): when `(node->flags4C & 0x40) != 0`, `pz = 0` and
     `node->unk57 = (u8)req->unk16`, else `pz = req->unk16` and `node->unk57 = 0` ->
     `SceneProp.Flags`/`Roll`/`Voice` (`MapObjectRegistry.cs:484,505,515`). Negative-angle
     randomisation (`:304-306,312-314,321-323`) is absent by design (CONFT carries zero negative
     angles; HK's 44 negative yaws are masked `& 0xFFF` inside `MechWalker.RotationMatrix`).
  2. Matrix build: `gBuildRotationMatrix(px, py, pz, &node->mat[0][0])` (`func_800188D0`,
     `gSpawnSceneNode.c:326`) -> `MechWalker.RotationMatrix(Yaw, Pitch, Roll, matrix)`
     (`MapObjectRegistry.cs:602`, `MechWalker.cs:368-448`), matching QEMU `ROT` golden vectors.
  3. Q6 row scaling (`gSpawnSceneNode.c:327-349`): gate `req->unk1F != 0x40 || req->unk20 != 0x4040`,
     signed byte scale per row `i` at `req[0x1F + i]`, `(val * scale) >> 6` -> `ScaleX != 0x40 ||
     ScaleY != 0x40 || ScaleZ != 0x40` (`MapObjectRegistry.cs:603-609`). Negative-scale jitter
     (`:332-337`) is unreachable on shipped PA missions.
  4. Upright correction (`gSpawnSceneNode.c:351-357`): when `node->unk56 != 0` (`req->unk22`),
     `mat[1][1] = 0x10000` (`[4]`), `mat[2][1] = 0` (`[7]`), `mat[1][2] = 0` (`[5]`),
     `mat[1][0] = 0` (`[3]`), `mat[0][1] = 0` (`[1]`) -> `Spin != 0` (`MapObjectRegistry.cs:610-618`).
  5. Note `gDrawCellWindowModels.c:184-234` overwrites yaw per-frame when `Spin != 0`, while all
     47 CONFT `Cobj 62` nodes carry `Spin = 0`, `AnimateRate = 0`, `Flags = 0x02`, `Scale = 0x40`.

- **Step 2 (Numeric oracle — QEMU retail C vs `LevelScene.Render`)**:
  Executed unmodified retail C + GTE asm (`func_800188D0`, `func_80017860` `gSetCameraRotation.c:47-54`,
  `func_80018860` `gBuildViewMatrix.c:50-62`, `func_800178DC` `gTransformToViewSpace.c:50-63`,
  `func_80010750` `gGteLoadMatrix.c`, `func_80010820` `gGteLoadRotation.c`, `func_8001006C`
  `gGteTransformWords.c`, `func_80010234`) under `qemu-mipsel` against `LevelScene.Render`'s real
  composition path (`SceneProp.Basis` / `PlacedProp` -> `ScriptRender.Compose(local, view)` ->
  `Gte.Load` -> `Gte.TransformWorld` / `IPrimitiveSink`). Zero divergence across every tested case:
  - CONFT `196` (`Cobj 62`, yaw `0x400`): basis `[0,0,-65536, 0,65536,0, 65536,0,0]`; `v[16]`
    `(380,-642,1046)` -> `(16736,-10272,-6080)` at `cam 0°` and `(-6080,-10272,-16736)` at `cam 90°`;
    `v[19]` `(-381,-393,1300)` -> `(20800,-6288,6096)`.
  - CONFT `197` (`Cobj 62`, yaw `0x400`): `FrameBounds[0]` max `(380,205,1300)` -> `(20800,3280,-6080)`.
  - CONFT `352`, `353` (`Cobj 62`, yaw `0xC00`): basis `[0,0,65536, 0,65536,0, -65536,0,0]`;
    `v[16]` -> `(-16736,-10272,6080)` and `v[19]` -> `(-20800,-6288,-6096)`.
  - Non-pad type-0x60 `HK 131` (Q6 scale `0x40/0x33/0x40`, flags `0x42`): `(100,200,300)` -> `(1600,2560,4800)`.
  - Non-pad type-0x60 `HK 163` (yaw `-1`, pitch `0x18`, scale `0x17`): `(100,200,300)` -> `(560,1088,1760)`.
  - Type-12 `PlacedProp` `M2C 284` (yaw `0x400`): `(100,200,300)` -> `(4800,3200,-1600)`.
  - Pinned in `tests/FutureCop.Assets.Tests/DeferredScenePropTests.cs` (`ConftModel62Nodes_*`,
    `HkNonPadType96Nodes_*`, `M2cType12PlacedProp_*`).

- **Narrowed root cause (why owned-base purchase pads appear rotated)**:
  1. `Cobj 62` is not the purchase-pad tile: geometry/texture/height inspection (`4DVL` `v[0..11]`
     pedestal `y=0..206`, `v[16..19]` additive beam `tpage=0xbe, clut=0x7f58` at `y=-642..-393,
     z=1046..1300`) and rendered frames show `Cobj 62` is a wall-mounted spotlight sitting at
     `y=12288` on the perimeter parapet and shining outward onto the `y=0` courtyard/pads. Its
     shipped orientation is already identical to retail C.
  2. The purchase-pad signs spawned **when a base or outpost is owned** (`CONFT` `Csac 50`/`52` at
     P1 base `t14 47`/`51` with `Cobj 35`/`36` at yaw `0x800`/`0x400`; `Csac 54`/`56` at P2 base
     with yaw `0`/`0xC00`; `Csac 146`/`49` at outpost `t14 150`/`151` with `Cobj 27`/`33` at yaw
     `0x400`) are **`Csac` type-11 entities** (`gHandleType11EntityMessages` -> `gInitType11Entity`
     `func_8002DC94`, `gInitType11Entity.c:119-189`).
  3. `SpawnedCsacUnit` (`src/FutureCop.Game/CsacUnitSpawner.cs`) had no type-11 init handler, so
     `FillBasis` fell through to `ModelPartPose.Identity` and `Y` stayed at `record.Y` - the pad
     signs therefore rendered facing `+Z`. Fixed in `## Implementation` below.

## Implementation (second attempt, 2026-12-09)

The fix is the type-11 init arm `gInitType11Entity` (`func_8002DC94`) on the `Csac` spawn path.

- **C walk** (`src/game/gameplay-ai/gInitType11Entity.c`):
  1. `:134-138` `w = arg1->weapon` (the tACT source block) and `mode = w->mode` at source `+0x04`,
     which is the dispatch type byte `MissionEntities.EntityRecord.Type`; `0x18` is remapped to `0xB`.
  2. `:139-145` modes `8/0x21/0x24` take the alternate field set (`+0x34` selector, `+0x44` flag,
     `+0x3A << 4` lift, `+0x46` angle) and write `flags = (flags | 0x11) & 0xFFEFDEF7`. A type-11
     record carries `mode == 11`, so it never enters this branch - the flag-word write does not apply
     to it. The same alternate set is what `LinkedTurretPlacement.LinkedBasePoses`
     (`src/FutureCop.Game/LinkedTurretPlacement.cs:143-158`) already uses for the type-8/33/36 base,
     which corroborates the offset mapping.
  3. `:146-152` the default set a type-11 record uses: `+0x24` selector, `+0x28` lift, `+0x25` flag,
     `+0x26` yaw; `gEntityBaseHandler(2, ...)` (`:147`) is the port's `LiveEntity` base init.
  4. `:153-161` selector mapping `0 -> -1`, `1 -> -2`, else `mode - 2` (the rank of
     `LevelGround.PlacementHeight`).
  5. `:162` `pos.y = gQuerySurfaceHeight(&pos, sel) + base` - the surface snap.
  6. `:163-169` `flag & 1` refines the height with `gGetGroundHeight` (`func_80066F78`, its second
     argument is the surface normal) and builds `rows[0] = normal x dir`, `rows[1] = normal`,
     `rows[2] = rows[0] x normal` through `gBuildBasisFromPair` (`func_800192AC`).
  7. `:171-180` otherwise the explicit yaw matrix `[cos, 0, -sin; 0, 0x10000, 0; sin, 0, cos]` from
     `gSinCos` (`func_8001846C`) of `+0x26`.
  8. `:182-184` starts the model's animation track when `model->anim != 0`. No shipped sign model
     carries a clip table - the `Csac` type-11 models of the five PA missions are 27, 31, 33, 34, 35,
     36, 38 and 39, all with zero clips - so retail skips the track start too.
  9. `:185-187` loads the basis, transforms one frame vertex into `+0x5C` and clears the child at
     `+0xB4`; the port computes `+0x5C` through `CollisionCoordOf` and a `Csac` type-11 record spawns
     no child (`gHandleType11EntityMessages.c:84-90` forwards to a child only when `+0xB4 != 0`).
- **Port (before)**: `CsacUnitSpawner.cs` dispatched per type in the `SpawnedCsacUnit` ctor - type 9
  hover (`:183-195`), type 5/28 rail mover (`:195-204`), type 6 linked prop and types 8/33/36 linked
  turret in `TrySpawn` (`:1211-1245`) - and `FillBasis` (`:678-714`) held the linked-turret,
  linked-prop, hover, ground-mover and identity arms. Type 11 matched none of them, hence the identity fallback.
- **Port (after)**: a `Type11EntityType` arm in the ctor (`CsacUnitSpawner.cs:206-235`) reads the
  default field set, sets `Y` from `QuerySurfaceHeight(X, Z, rank) + lift` and stores the `+0x26`
  yaw matrix; `FillBasis` gained the `_type11Basis` arm just before the identity fallback
  (`:705-712`). It is the twin of the already-ported Cact type-11 sign placement
  (`src/FutureCop.View/LevelSceneTerrainSigns.cs:19-34`), same offsets and same matrix.
- **Slope branch left out, not guessed**: it needs the `func_80066F78` surface normal, which the
  spawn path does not carry, and it is unreachable on the shipped data - all twelve `CONFT` `Csac`
  type-11 records and every `Csac` type-11 record of the five PA missions carry `+0x25 = 0`
  (fresh census, `FC_RETAIL_DISC`). The comment in the arm records that.
- **Spawn path evidence**: the four outpost sign pairs spawn through a real capture - the slot-0
  RPNS script of the outpost trigger bursts them (command `0x47`; e.g. trigger 152 bursts
  `Csac 146`/`49`, 169 bursts `74`/`43`, 191 bursts `186`/`48`, 213 bursts `208`/`60`). Before this
  arm those units spawned with `ModelPartPose.Identity`. **Corrected 2026-12-14**: this bullet
  originally said the home-base pairs `50`/`52`/`54`/`56` "are not addressed by any op-60 spawner
  command in `CONFT`'s RPNS pool" and that the base triggers `47`/`51`/`53`/`55` "(`flags 0x22`)
  never capture in the port". Both halves are wrong on the shipped data: the action scripts do
  address them (`tEXT 0x342`: spawners `50`/`52`; `tEXT 0x358`: spawners `54`/`56`), the pads
  carry `tACT +0x28 = 0x16` (not `0x22`), and they open and spawn once the score word passes 49 -
  see `## Findings (settled 2026-12-14)`.
- **Tests** (all in `tests/FutureCop.Assets.Tests/DeferredScenePropTests.cs`, all through
  `LevelScene.AdvanceSoloFrame` and the production `LevelScene.UnitBasisOf` draw basis):
  `ConftBaseSigns_KeepTheirAuthoredYawThroughTheSpawner` (`Csac 50` yaw `0x800`, `52` yaw `0x400`;
  replaced 2026-12-14 by `ConftHomeBaseSigns_SpawnThroughTheCfunGateWithTheirAuthoredYaw`, which
  reaches the same signs through the real score gate instead of `GatePredicate` +
  `ApplyCommandById`, and extends the pin to the P2 pair),
  `ConftOutpostSigns_FaceTheirAuthoredYawOnceTheOutpostIsCaptured` (capture of trigger 152 spawns
  `146`/`49`, both yaw `0x400`), `OvmpType11Sign_SnapsToTheQueriedSurfaceHeightInsteadOfTheRecordY`
  (`OVMP 50`: `record.Y = 0`, surface `-8192`). Mutation: deleting the ctor arm turns all three red,
  deleting only the `FillBasis` arm turns the basis assertions red and leaves the `Y` assertion
  green; both files restored byte-identically. Full retail suite afterwards: 4654 passed, 0 failed,
  0 skipped.

## Findings (settled 2026-12-14): the home-base signs are reachable, `## Open` was stale

The open question of the second attempt was whether `CONFT`'s four main-base signs spawn at all.
They do. Nothing in the spawn path was changed for this finding; the work is the evidence below plus
the regression that pins it.

- **The live `Cfun` payload, decoded as `PurchasePadSystem.LoadFromMission` reads it.**
  `_timerBytecode` (`PurchasePadSystem.cs:369,407`) is `missionBytes[text + 12 .. text + tsize]` of
  the `Cfun` request's `tEXT` sub-chunk (`:666`); on `PA/CONFT.MIS` that is 1968 (`0x7B0`) bytes
  and the timer entries at `tFUN + 12 + i*20` carry the trigger/action offsets unchanged
  (`:667-700`, `80019C38.c:60`). `T30` is `count 1, period 1500, trigger 0x33D, action 0x342`; `T31` is
  `count 1, period 1525, trigger 0x353, action 0x358`.
  - `T30` trigger `0x33D`: `99 10 B1 23 00` = push `0x19` (25 = `gGameSession[25]`, P1 score,
    `RpnsScriptVm.cs:286-289`), op `0x10` load, push `0x31` (49), op `0x23` (35: `a < b`, i.e.
    `49 < score`), op `0x00` end.
  - `T30` action `0x342`: `AF FA 81 38` = push `0x2F` (47), push `0x7A`, push `1`, op `0x38` (56:
    `gSendCommandByTag(c, b, a)`, `RpnsScriptVm.cs:416`, `gInterpretEntityScript.c:379-384`); `B3 FA 81 38` = the same for
    tag `0x33` (51); `B2 C7 80 3C` = push `0x32` (50), push `0x47`, push `0`, op `0x3C` (60:
    `gApplySpawnerCommandById(c, b, a)`, `RpnsScriptVm.cs:424`, `gInterpretEntityScript.c:395-397`); `B4 C7 80 3C` = the
    same for spawner `0x34` (52); `00` end. Operands are pushed in the order `c, b, a`
    (`RpnsScriptVm.cs:292-308`), so `B2 C7 80` is exactly `spawner 50, cmd 0x47, arg 0`.
  - `T31` trigger `0x353`: `9A 10 B1 23 00` = `49 < gGameSession[26]` (26 = P2 score). Its action
    `0x358`: `B5 FA 81 38` (tag 53), `B7 FA 81 38` (tag 55), `B6 C7 80 3C` (spawner 54),
    `B8 C7 80 3C` (spawner 56), `00`. So the P2 pair has the same gate and the same spawn commands.
  - Arg `0` of command `0x47` is the `else` branch of `gApplyRegisteredSpawnerCommand.c:57-91`: it
    adds `0x1000` to the slot's flags, and the next `gUpdateRegisteredSpawners` drains bits 12..15
    with `spawnMode 0` (`gUpdateRegisteredSpawners.c:65-67`). `MaxConcurrent`/`RemainingCount` gate
    the burst to one unit (`gApplyRegisteredSpawnerCommand.c:58-63`).
- **Observed on the production frame, no test hook.** `LevelScene.AdvanceSoloFrame` with the score
  words pinned at 49 for one whole timer period spawns none of `50`/`52`/`54`/`56`, leaves
  `Timers[30].Count = 1` and `Timers[31].Count = 1`, and keeps pads `47`/`51`/`53`/`55` closed
  (`Flags 0x16`). Pinned at 50 both counts go to 0, all four `op 60` calls arrive
  (`(50, 0x47, 0)`, `(52, 0x47, 0)`, `(54, 0x47, 0)`, `(56, 0x47, 0)`), and each sign spawns exactly
  once with its record position:
  | sign | record | type | model | position | `+0x26` | draw basis |
  | --- | --- | --- | --- | --- | --- | --- |
  | 50 | P1 pad 47 | `0x0B` | 35 | `(594560, 0, 897926)` | `0x800` | `[-65536,0,0, 0,65536,0, 0,0,-65536]` |
  | 52 | P1 pad 51 | `0x0B` | 36 | `(560640, 0, 854916)` | `0x400` | `[0,0,-65536, 0,65536,0, 65536,0,0]` |
  | 54 | P2 pad 53 | `0x0B` | 35 | `(1371520, 0, 806390)` | `0x0` | identity |
  | 56 | P2 pad 55 | `0x0B` | 36 | `(1405696, 0, 848646)` | `0xC00` | `[0,0,65536, 0,65536,0, -65536,0,0]` |
  All four pass the `gInitType11Entity.c:153-161` rank `-1` surface query to `y = 0` (the record `y`
  is 0 as well) and each stands inside the pad box that spawned it (extent `6544`; sign 50 is
  `(896, 640)` from pad 47's centre, 52 is `(-3072, -1666)` from 51's, 54/56 likewise in 53/55).
  The P2 yaws match the census in `## Evidence` (P2 `54` = `0`, `56` = `0xC00`).
- **Submitted, not re-derived.** The orientation proof is the frame the renderer publishes, not a
  matrix the test rebuilds. `SubmittedSignGeometry` (`DeferredScenePropTests.cs`) draws the frame
  twice through `LevelScene.Render` under the same camera - once with the sign in the Csac unit loop
  (`LevelScene.cs:4385-4406`), once with its runtime id cleared, which is the state retirement
  leaves (`8004D958.c:59`) and the loop skips (`:4390`) - and keeps the triangles only the first
  frame emitted through its `IPrimitiveSink`, so the pinned values are the renderer's own screen
  pixels. Home base, camera 2500 units off the sign's `-z` side (`LevelCamera(0, 20, 0x1200)`):
  sign `50` 8 faces / 9 corners `(143,90) (176,90) (143,119) (160,119) (177,119) (144,135)
  (143,149) (160,149) (177,149)`, `52` 9 / 9, `54` 2 / 4, `56` 9 / 9 (`HomeSignCorners` per yaw).
  The two signs that share a model pin the yaw end to end: model 35 submits 8 faces at `0x800` and
  2 at `0x000`, model 36 9 faces at `0x400` and 9 other pixels at `0xC00` - the `+-16 x` vertex
  permutation the QEMU oracle pins for `Cobj 62` and for `352`/`353` seen from the chase camera. Outpost: `146` (Cobj 27) and `49` (Cobj 33) each submit 12 faces on the same 11
  corners (`OutpostSignCorners`) at yaw `0x400`. The basis rows (`LevelScene.UnitBasisOf`,
  `SpawnedCsacUnit.FillBasis`) stay asserted beside them, so a `FillBasis` regression and a
  suppressed type-11 draw both fail.
- **The P2 pair behaves differently from the P1 pair, and the difference is the C's own culling.**
  `op 60` runs on every frame for every registered spawner whatever the player position
  (`gUpdateRegisteredSpawners.c:49-78`), so `54`/`56` spawn even while the player stands at the P1
  base. Their pads `53`/`55` stay closed there: the `0x7A` pair is only applied by the pad's
  message 6 (`gDispatchTriggerAttachmentEntity.c:123-126` -> `gProcessTriggerEntityCommands.c:65-78`),
  and the solo frame broadcasts message 6 over the culled table (`gCullActiveEntitiesSolo.c:101`
  threshold `0x38000`, `gRunSoloSessionFrame.c:228`); `pad 47 -> pad 53` is `(780032, 89358)`. Move
  the player to the P2 base and the queued command lands on the next frame and both pads open - the
  regression asserts both halves. No retail enable path was invented and none is missing.
- **Regression** `ConftHomeBaseSigns_SpawnThroughTheCfunGateWithTheirAuthoredYaw`
  (`DeferredScenePropTests.cs`) replaces the `GatePredicate`/`ApplyCommandById` driven
  `ConftBaseSigns_KeepTheirAuthoredYawThroughTheSpawner`: it asserts the record bytes, the pads'
  `0x16` start state, the two timer entries, the 49-credit arm (no unit, no `op 60`, one-shots
  unspent), the 50-credit arm (both counts 0, the four commands, one unit each with type `0x0B`,
  model and record position, inside its own pad box, the draw basis and the submitted screen pixels
  above), and the P2 pad cull behaviour. `ConftOutpostSigns_FaceTheirAuthoredYawOnceTheOutpostIsCaptured`
  goes through the same render path - it used to assert only `LevelScene.UnitBasisOf` and never call
  `Render`. RED proofs, each restored byte-identically (`sha256sum`):
  `CsacUnitSpawner.cs` without the `_type11Basis` arm of `FillBasis`
  (`a99d2d26…` -> `adf58e9d…` -> `a99d2d26…`) fails at the basis assertion
  (`[-65536,0,0,…]` vs `[65536,0,0,…]`, identity fallback); `RpnsScriptVm.cs` without the op-60 arm
  (`43bd19c5…` -> `ef8a5c88…` -> `43bd19c5…`) fails at the `op 60` list (expected four, got none);
  `LevelScene.cs` with `if (unit.EntityType == 11) continue;` before `UnitMatrix` in the Csac loop
  (`31af46f7…` -> `81357542…` -> `31af46f7…`) empties the submitted geometry and fails both sign
  tests (`DeferredScenePropTests` 13 passed / 2 failed, `Collections differ … Actual: []`). That
  third mutation is the one the review used to show the earlier proof was vacuous: the recomputed
  `PlacedMatrix`/`ComposedUnitCorner` corners stayed green under it, the submitted pixels do not.
  Rebuilt and green after each restore (`DeferredScenePropTests` 15 passed / 0 failed).

## Findings (settled 2026-12-15): the slope-aligned arm is unreachable on the disc

`## Open` carried "the slope-aligned branch (`+0x25 & 1`) stays unported and unexercised: no shipped
`Csac` type-11 record takes it" as a claim without a measurement, and only for the `Csac` container.
This round measured both containers on every archive. No production file changed: the port already
takes the branch the retail C takes for every record the disc ships.

- **The C.** The default field set a type-11 record uses is `gInitType11Entity.c:146-152`:
  `mode = w->unk24` (`s8`), `base = w->unk28` (`s32`), `flag = w->unk25` (`u8`), `angle = w->unk26`
  (`s16`; types from the struct at `gInitType11Entity.c:51-61`). `:163` gates on `flag & 1`. Set:
  `:164` re-derives `pos.y = gGetGroundHeight(&pos, &out, 0, 0) + base` (`func_80066F78`,
  `gGetGroundHeight.c:105`, the surface normal lands in `out`), `:165-169` builds
  `vec = (cos, 0, sin)` from `gSinCos(angle)` (`func_8001846C`) and the basis from the pair with
  `gBuildBasisFromPair(&out, &vec, &basis)` (`func_800192AC`, `gBuildBasisFromPair.c:49-55`:
  `rows[0] = normalize(first x second)`, `rows[2] = rows[0] x first`, `rows[1] = first`). Clear:
  `:171-180` writes the explicit yaw matrix `[cos, 0, -sin; 0, 0x10000, 0; sin, 0, cos]`, which is what
  `SpawnedCsacUnit`'s `_type11Basis` arm and `CactType11Entity` build.
- **The census.** All 15 shipped mission archives (5 `PA`, 10 `CW`) walked through
  `MissionEntities.Load(new MisFile(path))` hold 1170 type-11 records: 85 `Csac` templates - 12 each in
  CONFT/HK/JOKE/OVMP/SLIM and 25 across CW (`LAX1` 9, `LAX2` 1, `M3B` 8, `M4A1` 5, `UN` 2; none in
  `FE`, `M1A1`, `M2C`, `M3A`, `OV`) - and 1085 `Cact` actors. Every one of the 1170 carries `0x00` at
  tACT `+0x25`, so `flag & 1` is clear on every record the disc ships and every type-11 spawn init
  takes the `:171-180` yaw branch.
  For the 85 templates: the selector at `+0x24` is `0x00` on all of them (rank `-1`), and the `s32`
  lift at `+0x28` is 0 on 84 and `0x0CCD` on one (`CW`/`LAX1` id 21) - the arm adds it to the queried
  surface height (`:162`), which `SpawnedCsacUnit` does with the same little-endian `int32` read.
- **Nothing to fix, and no dead code added.** The unported arm cannot change a shipped frame, and
  porting it would need the `func_80066F78` normal on the `Csac` spawn path (`SpawnedCsacUnit` carries
  only `querySurfaceHeight`), with no record able to exercise it. The alternate field set of `:139-145`
  reads its own flag byte at `+0x44`; that slope bit does ship - 27 `Cact` records of types 8/33/36 -
  and it is ported and pinned through `LinkedTurretPlacement.LinkedBasePoses` and
  `LinkedPropPlacementTests` (todo 231).
- **Regression** `DeferredScenePropTests.NoShippedType11RecordTakesTheSlopeAlignedBranch` pins the
  census (15 archives, 85 templates, 1085 actors, `+0x25 == 0` per record, PA selector 0 and lift 0)
  through the production reader. Data coverage, not executed behaviour: the assertion is about the
  shipped bytes.
- **RED proofs**, each restored byte-identically (`sha256sum`) with a rebuild between mutant and
  restore: `MissionEntities.cs` `if (tag != Cact && tag != Csac) continue;` ->
  `if (tag != Cact) continue;` (`d9e42e7a…` -> `28b4b15f…` -> `d9e42e7a…`) fails at
  `Expected: 85, Actual: 0`; `Type: source[4]` -> `Type: source[5]` (`d9e42e7a…` -> `c5f25f7c…` ->
  `d9e42e7a…`) fails at the same assertion. `DeferredScenePropTests` after the restore: 18 passed /
  0 failed. Full Assets suite afterwards: `Passed: 5201, Failed: 0, Skipped: 0`, exit 0.
- **What the census does not settle.** Every shipped yaw word at `+0x26` is a multiple of `0x200`, so
  the byte after `+0x25` is `0x00` on all 1170 records too: the census proves the *value* at `+0x25` is
  clear, it cannot discriminate the offset by itself. The offsets are pinned on the behaviour side
  instead - the four home-base yaw words land on four distinct submitted pixel sets
  (`HomeSignCorners`), and the rank `-1` surface snap is pinned on OVMP.

## Implementation (facing evidence, 2026-12-15)

The code-side half of bullet 1 was "the basis reaches the drawn frame". This round pins the frame
itself: the pixels `LevelScene.Render` submits for the signs are the C's yaw. No production file
changed - the port already submits the C's facing for all six signs - and the two existing sign tests
were re-run green at this base before anything was touched.

- **The C, re-verified at this base.** `gInitType11Entity.c:146-152` is the default field set every
  type-11 record takes (`mode = w->unk24`, `base = w->unk28`, `flag = w->unk25`, `angle = w->unk26`),
  `:153-161` maps the selector to the surface rank, `:162` snaps `pos.y` with `gQuerySurfaceHeight`,
  and `:171-180` writes the yaw matrix `rows[0] = (cos, 0, -sin)`, `rows[1] = (0, 0x10000, 0)`,
  `rows[2] = (sin, 0, cos)` from `gSinCos` (`func_8001846C`) of `+0x26`; `:185-186` loads it and
  transforms one frame vertex into `+0x5C`. The only branch that reads a surface normal is the
  slope-aligned arm of `:163-169`: `:164` calls `gGetGroundHeight(&pos, &out, 0, 0)`, i.e.
  `func_80066F78` (`gGetGroundHeight.c:105`), whose second argument is the reported normal
  (`gGetGroundHeight.c:99-101` builds it from `gTileCornerIndices` and normalises it with
  `func_8001A180`), and `:169` feeds it to `gBuildBasisFromPair` (`func_800192AC`). That arm's gate
  byte `+0x25` is `0` on all 1170 shipped type-11 records (`## Findings (settled 2026-12-15)`), so the
  `:171-180` matrix is the one retail draws for every sign the disc ships.
- **What was missing.** Both sign tests pinned the *basis* (`LevelScene.UnitBasisOf` against a
  hand-written matrix) and a *recorded* pixel set (`HomeSignCorners` / `OutpostSignCorners`). Nothing
  tied the submitted pixels to the C, so only the missing retail capture could have caught a facing
  divergence.
- **The new pin.** `tests/FutureCop.Assets.Tests/PurchasePadSignFacingTests.cs`
  (`ConftHomeBaseSigns_SubmitTheProjectionOfTheirAuthoredYawBasis`,
  `ConftOutpostSigns_SubmitTheProjectionOfTheirAuthoredYawBasis`) spawns the signs on the production
  paths (the `Cfun` timer walk for the home pair, the outpost capture script for `146`/`49`), isolates
  each unit's triangles from the renderer's own sink output, and then projects that sign's own model
  vertices through the C basis transcribed from `:171-180` over `RetailAngles.SinCos` of the record's
  `+0x26`, at the unit's own placement, against the view matrix the frame publishes
  (`LevelScene.LastView`), with the frame's `Focal`/OFX/OFY. Every corner of every submitted face has
  to be one of those projections, and the projections of the three other quarter turns of the same
  model may not reproduce a single submitted face. Measured on `PA/CONFT.MIS` (10 model vertices each,
  10 distinct projected screen points; the columns count how many of a sign's submitted corners a
  yaw reproduces):

  | sign | model | `+0x26` | submitted faces / corners | own yaw | 0x000 | 0x400 | 0x800 | 0xC00 |
  | --- | --- | --- | --- | --- | --- | --- | --- | --- |
  | 50 (P1 tank) | 35 | 0x800 | 8 / 9 | 9 | 0 | 1 | own | 1 |
  | 52 (P1 heli) | 36 | 0x400 | 9 / 9 | 9 | 1 | own | 1 | 0 |
  | 54 (P2 tank) | 35 | 0x000 | 2 / 4 | 4 | own | 1 | 0 | 1 |
  | 56 (P2 heli) | 36 | 0xC00 | 9 / 9 | 9 | 1 | 0 | 1 | own |
  | 146 (outpost) | 27 | 0x400 | 12 / 11 | 11 | no face | own | no face | no face |
  | 49 (outpost) | 33 | 0x400 | 12 / 11 | 11 | no face | own | no face | no face |

  The single-corner coincidences are shared model vertices (for example `(142, 100)` at both 0x000 and
  0x400 on model 36); no face survives under a foreign yaw. The two signs that share a model make the
  heading the only free variable: model 35 submits 8 faces at 0x800 and 2 at 0x000, model 36 9 faces at
  0x400 and 9 other pixels at 0xC00. The pin is a projection of the C's arithmetic, not a re-recorded
  golden, so an identity basis, a mirrored heading or a suppressed type-11 draw all fail it.
- **What it does not prove.** The matrix composition (`ScriptRender.Compose` -> `Gte.Load`) is shared
  by both sides of the assertion, so this test cannot catch a composition defect by itself; that path
  is anchored by the qemu C oracle on the scene nodes that carry the same `±0x10000` yaw matrices
  (`ConftModel62Nodes_MatchRetailComposedCameraSpaceAndProjectedRender`, `352`/`353`). A per-pixel
  comparison against a captured retail frame is still missing and stays open below.
- **RED proofs**, each restored byte-identically (`sha256sum` before/after) with a rebuild between
  mutant and restore, filter `PurchasePadSignFacingTests|ConftHomeBaseSigns|ConftOutpostSigns`:
  `CsacUnitSpawner.cs` with the `_type11Basis` arm copying `ModelPartPose.Identity`
  (`c1f82042…` -> mutant -> `c1f82042…`) -> 0 passed / 4 failed, both new tests at
  `Assert.Contains` (`Item not found in collection`); `LevelScene.cs` with
  `if (unit.EntityType == 11) continue;` before `UnitMatrix` in the Csac unit loop
  (`2956828c…` -> `ed20eebb…` -> `2956828c…`) -> 0 passed / 4 failed, new tests at `Assert.NotEmpty`
  (`Collection was empty`); `CsacUnitSpawner.cs` with the type-11 arm mirrored
  (`basis[2]`/`basis[6]` sign-flipped, i.e. the heading turning the other way)
  (`c1f82042…` -> `239caf22…` -> `c1f82042…`) -> 0 passed / 4 failed at `Assert.Contains`, so the
  assertion discriminates the heading direction and not only "some basis". After the restore
  `PurchasePadSignFacingTests|DeferredScenePropTests` -> 20 passed / 0 failed.

## Open

- **Visual acceptance:** Kai's `tools/FcMainMenu` playtest of the CONFT main-base signs
  `50`/`52`/`54`/`56` and captured-outpost signs `146`/`49` remains open. No playtest or visual
  verdict was observed in this re-verification (base `66313b1`).
- **Original comparison:** obtain a captured retail frame of the signs and compare the actual pad
  graphics, including facing, against the port. The projected submitted faces are not a retail
  screenshot; the sign projection and renderer share matrix composition. Historical QEMU evidence
  for scene nodes was not re-run here. The per-pixel comparison and acceptance bullet 1 remain
  unverified.
- **Labelled deviation:** the default-set slope-aligned type-11 branch in
  `gInitType11Entity.c:163-169` is not implemented on the `SpawnedCsacUnit` path. The shipped-record
  census (`DeferredScenePropTests.NoShippedType11RecordTakesTheSlopeAlignedBranch`,
  `DeferredScenePropTests.cs:1028-1071`, re-run green at `66313b1`: 15 archives, 85 Csac templates,
  1085 Cact actors, `+0x25 == 0` on every record) constrains its reachability on this disc, not
  behavior on other records; no witness mutation exists for this arm and none was invented. The
  unported normal-dependent branch and any non-shipped inputs remain unverified.
- **Delivery checks (lead-owned):** the full `FutureCop.Assets.Tests` retail suite, asset-free CI,
  and the other historical mutation proofs were not re-run at this base (`66313b1`); only the
  filtered classes in the 2026-12-21 Status were re-measured. The lead runs the full retail suite on
  the exact delivery SHA:

  ```sh
  export PATH="$HOME/.dotnet:$PATH"
  FC_REQUIRE_RETAIL=1 FC_RETAIL_DISC="$PWD/build/disc/files" FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39" dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1
  ```

  Verify asset-free CI separately using `.github/workflows/dotnet-ci.yml`. The witness in the
  2026-12-21 Status is not proof that every individual new assertion has been independently
  mutation-tested on this base.
