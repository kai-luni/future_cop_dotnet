## Problem

The split screen's two view passes draw each player's own yaw from that pass's chase-camera
record, but the elevation (pitch) and boom distance of the drawn view are still the caller's
orbit `LevelCamera` values with static retail preset deltas applied, not the record's own eased
pitch and `gComputeBoomDistance` boom that retail `gUpdateChaseCamera` computes every frame. The
chase record already holds the retail values (`ChaseCameraState.CameraPitch`, `Eye`); the drawn
view matrix simply does not use them for elevation and distance. Carved out of
`docs/todo/156-second-player-view-missing.md` Open at base `4a190bb`; the residual sits in the
shared `RenderPassBody`/`DrawnView` path, so solo passes draw from the same approximation.

## Evidence

- Retail `gUpdateChaseCamera` (func_800569EC, `src/game/gpu-2d-hud/gUpdateChaseCamera.c:200-570`
  in the read-only evidence repo) eases the record's own pitch every frame: the `:440-445` block
  with `pitch = gEaseAngleShortest(camera->pitch, offset->pitch, speed);` at `:444`, rate-limited
  by `(elapsed << 9) >> 8` at `:446-458`. The boom is `distance = gComputeBoomDistance(pitch);` at
  `:491`; the eye is `gComputeCameraEye(&local.position, heading, yaw, pitch, distance,
  &info->offset, &local.out, info->zoom, info->distance);` at `:510-511`;
  `gSetCameraRotation(yaw, pitch, 0);` at `:512` stores the pitched rotation; the zoom term
  `gVectorMulAdd(&local.out, &gCamera->axis70, info->zoom << 7, &local.out);` at `:513`.
- Retail `gComputeBoomDistance` (func_800564A8, `src/game/gpu-2d-hud/gComputeBoomDistance.c:38-59`):
  `value = 0x10000 - (((arg0 - 0x14A) << 16) / 600);` at `:45`, the quadratic 16.16 product at
  `:46-53`, `+ 0xD800` at `:54`, results `<= 0x8FFF` raised to `0x9000` at `:55-57`.
- The port already computes these retail values inside the chase record:
  `src/FutureCop.Game/ChaseCameraState.cs` `StepTransform` eases `CameraPitch` (`:386`, rate limit
  `:388-397`), computes the boom `ComputeBoomDistance(pitch)` at `:419` (port of
  gComputeBoomDistance at `:513-519`), the eye `ComputeCameraEye(...)` at `:438-439`, the zoom
  along axis70 at `:441`, and stores `CameraPitch` at `:460` (`SetCameraRotation` `:455-462`) and
  `Eye` at `:451`.
- What the port draws instead: `src/FutureCop.View/LevelScene.cs` `RenderPassBody` (`:4534`) calls
  `camera.ResolvePreset()` at `:4542` and `DrawnView(resolved, chase)` at `:4543`. `DrawnView`
  (`:4300-4318`) builds the view matrix with `ViewTransform.Turn(DrawnViewYawDegrees(resolved,
  chase), resolved.Elevation, _mechCx, _mechCy, _mechCz, resolved.Distance)` at `:4302-4303` —
  elevation and distance from the caller's camera, and `RenderPassBody` back-computes the eye from
  that matrix at `:4552-4569`. Only the yaw comes from the record (`DrawnViewYawDegrees`
  `:4286-4287`, `chase.CameraYaw`); `ChaseCameraState.CameraPitch` is read nowhere outside
  `ChaseCameraState.cs` and the record's `Eye` is not what the drawn view is built from.
- `LevelCamera.ResolvePreset` (`src/FutureCop.View/LevelScene.cs:21-30`) applies static preset
  deltas on top of the orbit defaults (`LevelCamera` `:15`: Yaw 30.0, Elevation 35.0, Distance
  0x1C00): yaw `:26`, elevation `Math.Clamp(Elevation + preset.ElevationOffsetDegrees, 5.0, 85.0)`
  at `:27`, distance `Math.Max(0x400, Distance + preset.DistanceOffsetModelUnits)` at `:28`, from
  the `D_8009AEC4`/`D_8009AD08` tables via `ChaseCameraState.GetPreset`
  (`src/FutureCop.Game/ChaseCameraState.cs:246-250`, preset table `:58-67`). Retail instead eases
  the pitch toward the selected `D_8009AD08` entry's own pitch and derives the boom from that
  eased pitch every frame (citations above), so the drawn elevation/boom lag and curve differ from
  retail whenever the preset pitch is not the orbit default.
- Named tests: `tests/FutureCop.Assets.Tests/SplitScreenViewTests.cs` —
  `SplitPassesProjectEachPlayersOwnViewWithTheTwoPlayerGte` `:165` and
  `HostFrameDrawsEachPlayersOwnViewAndHud` `:473-500` (mutates each camera's `Elevation` by +15 at
  `:486`/`:495` and requires only that player's half to change) pin the current orbit-elevation
  behaviour; `OrbitPresetSuppliesYawBeforeTheFirstCameraRecord` `:43-50` and
  `SoloAndSplitDrawTheListenerYawOfEachLiveRecord` `:53-70` pin the yaw side. Filtered re-run at
  base `4a190bb` (this docs-only pass): `dotnet build
  tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` exit 0 (0 errors, 27 warnings);
  `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter
  "FullyQualifiedName~SplitScreenViewTests"` exit 0, Failed 0 / Passed 20 / Skipped 0 (total 20),
  under `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
  `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`. The unfiltered suite was not run.

## Task

Make the drawn view's elevation and boom distance come from each pass's own chase-camera record —
the eased `CameraPitch` and the `gComputeBoomDistance(pitch)` boom with the `:513` zoom term along
`axis70` — instead of the caller's `LevelCamera` elevation/distance with static preset deltas, for
both split passes and the solo pass through the shared `RenderPassBody`/`DrawnView` path. Keep C
function boundaries, rounding, overflow behaviour, and state order; keep the record selection, yaw,
shake, hide-flag, HUD and draw-area behaviour that todo 156 documents as retail.

## Acceptance

- With both players at different positions, headings and preset states, each split pass's drawn
  view matrix uses that pass's record eased pitch and boom distance; a regression fails if a pass
  falls back to the caller's orbit elevation/distance once its record exists.
- The `SplitScreenViewTests` expectations that pin orbit elevation
  (`HostFrameDrawsEachPlayersOwnViewAndHud` `:486,495`) are updated to the record-driven values
  with a meaningful targeted mutation witness (for example forcing the orbit elevation back)
  proven red, and the solo frame regression pins are re-recorded honestly.
- Kai's window playtest and a retail split-frame oracle remain separate evidence; no retail
  per-pixel attribution is claimed (`tests/golden` holds no retail two-player capture).

## Status (2026-12-20, base be29658b79a5d89b89848e7e0257dc01fc1d5e00, task/1223-310)

Implemented in `src/FutureCop.View/LevelScene.cs`: the shared `RenderPassBody`/`DrawnView` path now
takes each pass's elevation and boom from that pass's own chase-camera record once it exists, for
the solo pass and both split passes. `DrawnViewElevationDegrees` (:4404) is `CameraPitch * 360/4096`
- the eased pitch word `gUpdateChaseCamera.c:440-458` stores through `gSetCameraRotation` (:512);
`ViewTransform.Turn`'s rows match `gBuildRotationMatrix`'s rows at that elevation (row 2 is axis70,
`(cosP*sinA, -sinP, cosP*cosA)`, the eye-to-pivot axis `gComputeCameraEye.c:169-181` places the eye
on), so the sign is the pitch word's own. `DrawnViewBoomDistance` (:4421) is
`(ComputeBoomDistance(CameraPitch) - (Zoom << 7)) / 16` model units: the :491 boom (world units)
with the :513 zoom term along axis70 - axis70 is Turn's row 2, so the zoom shortens the drawn boom
by `(zoom << 7) / 16` model units, the same negative shift `D_8009AEC4` carries as
`DistanceOffsetModelUnits`; the /16 world-to-model conversion truncates (port convention, no C
counterpart). The caller's resolved yaw/elevation/distance remain the pre-record fallback only;
yaw, shake, hide-flag, HUD, draw-area and record-selection behaviour are unchanged. Citation
re-pins after the edit: `LevelCamera` :16, `ResolvePreset` :22, `UseOrbitYawForTests` :4360,
`UseOrbitElevationAndBoomForTests` :4368 (new), `DrawnViewYawDegrees` :4389, `DrawnView` :4437,
`RenderPassBody` :4671 (the Evidence's :4286-4287/:4300-4318/:4534/:4542-4543 are stale).

Attribution switch: `LevelScene.UseOrbitElevationAndBoomForTests` (:4368, internal, test-only)
restores the caller's elevation and boom with the record yaw kept - the pre-310 drawn view - and
reproduces every pre-310 digest byte for byte in the same replay (verified for every re-pinned
configuration below). `UseOrbitYawForTests` now restores all three caller sources: before this todo
elevation/distance were always the caller's, so restoring the yaw alone reproduced the pre-239
frames; it still does (every orbit=true digest in `LevelSceneRasterGoldenTests` is unchanged).

Mutation witness (force the orbit elevation/boom back): both helpers reduced to
`=> resolved.Elevation;` / `=> resolved.Distance;`, mutant sha256
`fe72f6cf821bd4ff207a141c3e7c520bd4ad78d20df9e008882cd9253c17b31a`, rebuilt with
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental`
(exit 0): `RecordDrivenDrawnViewTests` Failed/Passed/Skipped 2/1/0
(`SoloDrawnViewTakesEasedPitchAndBoomFromTheRecord`, `EachSplitPassDrawsItsOwnRecordPitchAndBoom`
red; the pre-record fallback test stays green as it must), `SplitScreenViewTests` 3/17/0
(`SoloFrameIsByteIdenticalToTheRecordedBase`, `HostFrameDrawsEachPlayersOwnViewAndHud`,
`SplitPassesProjectEachPlayersOwnViewWithTheTwoPlayerGte` red), `LevelSceneRasterGoldenTests`
22/27/0 (every chase row plus the attribution theory red). Restored from a saved copy (a
`git checkout --` would restore HEAD and wipe the uncommitted feature); sha256 before/after
identical: `847235b9a4e30563219afa3332e0ddc86df91b9cd788f90b21db3cd9efa76efe` /
`847235b9a4e30563219afa3332e0ddc86df91b9cd788f90b21db3cd9efa76efe`; rebuilt (exit 0), all filters
green again.

Counts (env `FC_REQUIRE_RETAIL=1 FC_RETAIL_DISC=$PWD/build/disc/files
FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`; build exit 0, 0 errors, 26 warnings; each row
`dotnet test ... --no-build -m:1 --filter FullyQualifiedName~<name>`, Failed/Passed/Skipped;
baseline column measured at be29658 before the edit):

| Filter | base | head |
|---|---|---|
| SplitScreenViewTests | 0/20/0 | 0/20/0 |
| LevelSceneRasterGoldenTests | 0/47/0 | 0/49/0 (2 new attribution cases) |
| PeriodicParticleEmitterTests | 0/71/0 | 0/71/0 |
| MenuFlowTests | 0/76/0 | 0/76/0 |
| SkyCaptainSpawnCensusTests | 0/3/0 | 0/3/0 |
| MuzzleEffectGeometryTests | 0/8/0 | 0/8/0 |
| HeavyUnitPurchaseP2Tests | 0/3/0 | 0/3/0 |
| CactArchiveOrderTests | 0/6/0 | 0/6/0 |
| ResupplyShippedPlacementTests | 1/2/0 | 1/2/0 (same pre-existing `Lax1CactPadsAreInitializedInArchiveIdOrder` failure, byte-identical message at both heads) |
| RecordDrivenDrawnViewTests (new) | n/a | 0/3/0 |
| CameraGroundAnchorTests | 0/31/0 | 0/31/0 |
| ChaseCameraShakeStreamTests | 0/4/0 | 0/4/0 |
| ChaseCameraShakeRoutingTests | 0/4/0 | 0/4/0 |
| CameraOverrideFocusTests | 0/3/0 | 0/3/0 |
| CameraOverrideRetailCensusTests | 0/2/0 | 0/2/0 |
| MenuFlowCameraPresetTests | 0/5/0 | 0/5/0 |
| DeferredScenePropTests | 0/18/0 | 0/18/0 |
| CsacUnitHeadingTests | 0/4/0 | 0/4/0 |

Changed digests (all re-pinned in `tests/FutureCop.Assets.Tests/LevelSceneRasterGoldenTests.cs`
and `tests/FutureCop.Assets.Tests/PeriodicParticleEmitterTests.cs`; no `tests/golden/` file
changed - the digests live as literals in those two files. Every old value below is reproduced
byte-for-byte with `UseOrbitElevationAndBoomForTests = true` in the same replay - measured for
every configuration - and the committed theory
`TheRecordDrivenPitchAndBoomAloneMoveTheChaseDigests` pins the default-configuration pairs. Each
change comes from the new record-driven pitch/boom: the frame is the same replay, menu session and
feature masks, and only the drawn-view elevation/boom source differs):

- CONFT chase frame 0 (default view): `DCA443D1…` -> `46B09705…` (baseline theory, no-animations
  theory, PPE whole-feature-disable row).
- CONFT chase frame 120 default: `FD33AD08…` -> `1E50EF31…` (baseline, round-word live row,
  kind-5D retired row, pre-todo-180 default drawn row, PPE delta final literal).
- OVMP chase frame 0: `C17A83F9…` -> `8A1DE518…` (baseline, no-animations, UV-seed in-test
  literal, PPE whole-feature-disable row).
- OVMP chase frame 120 default: `CFBC843B…` -> `D755431F…` (baseline, round-word live row,
  kind-5D retired row, no-animations row, UV-seed in-test literal).
- CONFT chase frame 120 no-animations: `BEFFD986…` -> `C66F55EF…` (two rows).
- CONFT chase frame 120 no-semi-blend: `7CF3887F…` -> `5319EEA7…` (two rows).
- CONFT chase frame 120 no-props animated, blend off/on: `C74958F2…`/`C767B34D…` ->
  `E255054C…`/`621E0A89…` (theory rows and pre-todo-180 drawn rows).
- CONFT chase frame 120 no-props frozen, blend off/on: `0CC9ED7F…`/`E7E0A219…` ->
  `61E46CC2…`/`F9A2D941…` (theory rows and pre-todo-180 drawn rows).
- CONFT chase frame 120 tile-suppressed, per configuration: default `31690486…`->`12F88FC0…`,
  no-animations `63F7A057…`->`E131D951…`, no-semi-blend `98AE4EFA…`->`8E2F8BBD…`,
  no-props-animated `6DCAB3BF…`->`7EC1BAAA…`, no-props-animated-blend-on `CDACD141…`->`5B256579…`,
  no-props-frozen `247F5312…`->`48355164…`, no-props-frozen-blend-on `7166BBA6…`->`AAA506AB…`
  (pre-todo-180 theory rows; `31690486…`->`12F88FC0…` also in the PPE whole-feature-disable CONFT
  row and the PPE delta suppressed literal).
- Round-word theory chase rows: CONFT level-4 `7655A6B8…`->`2285929B…`; OVMP level-4
  `C56469DD…`->`D755431F…` (the OVMP chase frame no longer shows the strategy-level difference -
  forced level 4 and the live round word now give one digest; the theory doc says so).
- Kind-5D theory chase rows: CONFT with-crosses `6AA96169…`->`0C74B1CA…`, changed pixels 174->216;
  OVMP with-crosses `AFCBA34D…`->`00B8F0B0…`, changed pixels 208->214.
- Semi-blend theory chase frame 0: CONFT `B178063A…`->`2DF13FC9…`; OVMP `37802197…`->`8A1DE518…`
  and frame 120 `61F20079…`->`D755431F…` (the OVMP chase frames no longer change with the blend
  pass off - the theory doc says so).
- No-props theory in-test chase frame-0 literal (2 occurrences): `4BFA3573…`->`20A2CE72…`.
- UV-seed theory in-test chase literals: unseeded frame 120 `10BE3677…`->`A683D173…`, whole delta
  2721->1198 pixels.
- PPE whole-feature-disable OVMP chase frame 120: `406EA05F…`->`D755431F…` (the chase projection
  no longer exposes any OVMP tile pixel - the doc says so).
- PPE delta theory: suppressed `31690486…`->`12F88FC0…`, drawn `FD33AD08…`->`1E50EF31…`, tiles
  66->65 chase (orbit still 66), changed 54->50 chase (orbit still 52).
- PPE opaque-tile census (default chase view): tiles 66->65, distinct keys 65->62, tie groups one
  pair -> three pairs of two; the per-tie distinct-pixel assertion still holds.
- Pre-todo-180 theory trailing counts: tiles 66->65 chase (orbit-conditional `orbit ? 66 : 65`),
  changed 54->50 chase (`orbit ? 52 : 50`).
- `SplitScreenViewTests.SoloFrameIsByteIdenticalToTheRecordedBase`: live arm `620B3788…`/
  `29758818…` counts (262,187,4) -> `4E073AFB…`/`86CF60D0…` counts (153,158,5); the old pins are
  kept as the two attribution arms (elev/boom switch -> pre-310 frame; both switches -> pre-239
  frame `1D961187…`/`4217B2C2…` counts (265,162,4)), each reproduced byte-for-byte.

Test-file changes beyond digests: `SplitScreenViewTests` T1 replays each pass's own record words
(yaw, eased pitch, boom) through the orbit path; T2a and T6b re-place both records at spawn state
first (PlaceAtSpawn is a pure function of the pose, so turn/restore is exact - the settled record
carries sight-line-probe state a spawn placement cannot reproduce, and the record-driven view now
shows it); T6b's camera arms now assert caller-elevation/distance inertness once records exist and
tilt each player's own record through `StepTransform` (map null, probe arm skipped) with
byte-exact restore; T7b/T7c and the QEMU-oracle tests in `DeferredScenePropTests` and
`CsacUnitHeadingTests` pin controlled-camera fixtures and restore the caller elevation/boom through
the attribution switch (their oracle pins are unchanged). New file
`tests/FutureCop.Assets.Tests/RecordDrivenDrawnViewTests.cs` reads the elevation back from the
submitted rows (atan2) and the boom back from the submitted translation (exact integer readback
against the recovered mech pivot) for the solo pass, both split passes with deliberately divergent
records, and the pre-record caller fallback.

## Open

- Kai's window playtest is still separate evidence and has not been run; no visual claim is made
  from the port-only digests.
- A retail split-frame oracle remains absent (`tests/golden` holds no retail two-player capture);
  no retail per-pixel attribution is claimed. The re-pinned digests are port regression pins, and
  every old value is reproduced through the committed attribution switch, not through a retail
  capture.
- The boom unit conversion (/16 world->model, truncating) and the Turn-parameterization anchoring
  at the mech pivot (rather than the record's eye) are port conventions without a C counterpart;
  the record's own `Eye` is still not what the drawn view is built from.

## Status addendum (2026-12-20, head 7efdc58, task/1223-310b)

Follow-up to d3ec154: the full retail Assets suite at 7efdc58 showed 9 further failures (plus the
separately assigned `ResupplyShippedPlacementTests.Lax1CactPadsAreInitializedInArchiveIdOrder`,
untouched) in four classes the filtered delivery run had missed. All 9 are the same cause:
`AttachWalker` calls `ChaseCamera.PlaceAtSpawn` (`HasCamera = true`, spawn preset `D_8009AD08[0]`:
yaw 0, pitch `0x14A` = 29.004 degrees, boom `ComputeBoomDistance(0x14A)/16` = `0xD80` model
units), so after todo 310 each of these fixtures draws from the record camera instead of its
explicit `LevelCamera` (elevation 20 / boom `0x1200`, or 70 / `0x6000`). No defect in the d3ec154
camera change was found; `src/FutureCop.View/LevelScene.cs` is unchanged.

Route per test: fixture pin, not re-record. None of the 9 pins the drawn camera itself - each
pins a C-cited mechanism under an explicitly constructed controlled caller camera, and before
todo 310 the caller elevation/boom was the only source, so the reliance was accidental. Each test
now sets `LevelScene.UseOrbitElevationAndBoomForTests = true` (the attribution switch above, same
route as `DeferredScenePropTests`/`CsacUnitHeadingTests`) with a Todo 310 comment; every old
expectation is kept unchanged. Attribution proven per test: with the switch true the old
expectation reproduces exactly (all four classes green), with it false (production default) the
new value below appears; no assertion was camera-independent. Re-recording was rejected because
the measured pins are facts about the fixture camera and the scenario does not survive under the
spawn-record camera (re-recording would mean inventing a new scenario). Old -> new with the
switch false, per test:

- `SceneNodeBandTests.VisibleAndDrawnCountersAreSeparate`: `DrawnSceneProps` 16 -> 7
  (`VisibleSceneProps` 17 unchanged) - the cell window is sampled from the eye back-computed from
  the drawn view (`RenderPassBody`), so the record elevation/boom move band membership; the
  single-band-miss structure (node 194) does not survive (10 props undrawn).
- `SceneNodeBandTests.BandMissIsNotDrawnWhileItsNeighbourIs`: node 194 `CellMask` `0x0771` ->
  `0x0330` (band `0x0800` still misses it; `gDrawCellWindowModels.c:141-153`).
- `SceneNodeBandTests.HkBandMissIsNotDrawnEither`: node 126 leaves `SceneNodePasses` entirely
  (`Single` throws) - the miss scenario is gone under the record camera.
- `SceneNodeBandTests.OvBandWordsFollowTheModelExtents`: node 656 `CellMask` `0x1100` -> `0x1000`
  (band words are camera-independent and unchanged; node 33's mask `0x001F` unchanged).
- `PurchasePathTests.PadMarkersCullAtTheHorizontalDistanceLimit`: `PadMarkerLines` 6 -> 0 at the
  `0x37FFF` inside-boundary offset - the `0x38000` box cull itself is walker-relative
  (`Pass.Origin`) and camera-independent, but `ProjectWorld` returns null once the pad clips under
  the record elevation/boom, so the boundary scenario is unreachable; the steep fixture elevation
  (70 degrees) is load-bearing and kept.
- `PurchasePathTests.RaisedPadMarkerDrawsAtThePlatformHeight`: yellow outline rows (124,178) ->
  (113,213) (`PadMarkerLines` 6 unchanged) - raster evidence measured "with this camera" per the
  test's own comment.
- `PlacedPropEntityDrawTests.ShippedM2CPlacedProp_IsCulledWhenTheCoveredCellDoesNotCoverItsOwnSubcell`:
  `CellMask` `0xF300` -> `0x7100` (`InWindow` unchanged; `gBuildSingleViewObjectGrid.c:128-190`).
- `PlacedPropEntityDrawTests.ShippedM2CPlacedProp_DrawsOnlyWhenTheViewConeCoversItsOwnSubcell`:
  `CellMask` `0xFFF1` -> `0xEF00`.
- `CactClassFiveResidualTests.ShippedCactClassFiveActors_AreDrawnAndRespectTheMessageThreeGate`:
  the test's own `QueueModel` replica sums to 0 ("no class-5 actor queued geometry") - the
  projection culls every class-5 face under the record view, which would make the message-3 gate
  comparison (`8002AD58.c:83-87`) vacuous.

Counts (env `FC_REQUIRE_RETAIL=1 FC_RETAIL_DISC=$PWD/build/disc/files`
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`; build exit 0, 0 errors; each row
`dotnet test ... --no-build -m:1 --filter FullyQualifiedName~<name>`, Failed/Passed/Skipped):
SceneNodeBandTests 0/5/0, PurchasePathTests 0/44/0, PlacedPropEntityDrawTests 0/3/0,
CactClassFiveResidualTests 0/4/0; neighbours unchanged and green: LevelSceneRasterGoldenTests
0/49/0, PeriodicParticleEmitterTests 0/71/0, SplitScreenViewTests 0/20/0,
RecordDrivenDrawnViewTests 0/3/0, DeferredScenePropTests 0/18/0, CsacUnitHeadingTests 0/4/0.

Mutation witness (flip the switch in `VisibleAndDrawnCountersAreSeparate` to false): rebuilt,
SceneNodeBandTests 1/4/0 - exactly that test red with the pre-fix failure (Expected 16, Actual 7),
the other four green. Restored via `git checkout --` plus a saved copy (a bare checkout would have
wiped the uncommitted fixture pins), sha256 before/after identical
(`60b6f429a6786957efde3dc0526f7b8b325a39c81d89d212e07975014f8b107e`), rebuilt, all ten filters
green again.
