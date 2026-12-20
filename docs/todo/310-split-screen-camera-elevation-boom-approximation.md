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
