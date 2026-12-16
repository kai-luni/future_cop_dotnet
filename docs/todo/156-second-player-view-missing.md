## Problem

A two-player session updates both players but renders only player 1's view. Player 2 can move and buy units, but cannot see the level from their own camera. The two-player simulation from todo 100 is accepted separately; the second view is deferred to this todo.

## Evidence

- Retail `gRunSessionFrame.c:236-251,274-289` selects each player's view and draws its region pass and HUD separately.
- The selection (`gRunSessionFrame.c:244` for sub-screen 0, `:283` for sub-screen 1) also picks the record the
  drawn view is built from: `gDrawViewLayers.c:63-64` loads that record's `+0x28` matrix and
  `gSetCameraRotation.c:49-53` builds it from the yaw stored at `+0x20`, the word
  `gRunGameFrameLoop.c:156-158`/`:160-163` hands the listener. Ported in todo 239 task 1
  (`LevelScene.DrawnViewYawDegrees`, theta = -A); the caller's orbit `LevelCamera` yaw is only the fallback
  before that pass has a record.
- `src/FutureCop.View/LevelScene.cs:3811`, `RenderSplit`, runs both region passes with `gPlayerCount` 2, the OFX 0x50 projection, and sub-screen 1's draw offset +0xA0 into the draw area [0xA0, 0x140), from one simulation frame (`AdvanceSplitFrame` steps both players once).
- `tools/FcMainMenu/MenuFlow.cs:803`, `RenderLevelViews`, renders both sub-screens when `SecondPlayer` is set; `MenuFlow.cs:814`, `PaintLevelHud`, paints slot 0 into the left and slot 1 into the right half (`HudViewport.For(side)`).
- `tests/FutureCop.Assets.Tests/SplitScreenViewTests.cs` covers player 2's own view and HUD (`SplitPassesProjectEachPlayersOwnViewWithTheTwoPlayerGte` `:165`, `EachPassStaysInsideItsOwnSubScreen` `:235`, `RightSubScreenIsTheSecondPassShiftedByTheDrawOffset` `:271`, `SecondPlayersHudIsTranslatedIntoTheRightSubScreen` `:311`), the solo frame unchanged (`SoloFrameIsByteIdenticalToTheRecordedBase` `:390`), both mechs in both passes (`:971`, `:1023`), the other-player hide flag (`:1081`) and the sink path (`:1237`); `SplitSinkTests.cs` covers the GPU sink; `SplitScreenFrameDriverTests` drives the real menu session.

## Task

Render player 2's camera view and HUD alongside player 1's in the existing two-player host, following the retail viewport layout. Render both views from the same simulation frame without stepping either player twice.

## Acceptance

- A retail CONFT two-player session renders two visible views through the production renderer. With the players at different positions and headings, the two views follow their own players and show the corresponding HUD data.
- A regression fails if the second view is absent or reuses player 1's camera or HUD, and a solo session still renders one unchanged view. Verify the split layout in the running window.

## Status

Code acceptance met (`LevelScene.RenderSplit` / `MenuFlow.RenderLevelViews` + `PaintLevelHud`; `SplitScreenViewTests`
including `HostFrameDrawsEachPlayersOwnViewAndHud`, `SplitSinkTests`); only Kai's personal playtest remains.

Measured at base `2274245`, i.e. after todo 239 task 1 (`dcb3729`) moved the drawn yaw of each pass onto
that pass's own chase-camera record. The delivery survives that change unchanged: no production file of
this todo needed an edit, and nothing was re-pinned here — the re-pinning happened in `dcb3729` (see the
row table below).

| Check | Result |
|---|---|
| Six split/HUD classes: `SplitScreenViewTests` 20, `SplitSinkTests` 3, `SplitScreenFrameDriverTests` 4, `SplitWorldSoundTests` 14, `OwnerCueSplitPanTests` 11, `TrackedChannelSplitMixTests` 3 | 55 passed / 0 failed / 0 skipped, exit 0 |
| Seventh split class `WeaponOwnerCueSplitPanTests` (sound pan, not this delivery) | 6 / 0 / 0, exit 0 |
| Assets suite, `FC_REQUIRE_RETAIL=1` | 4972 / 0 / 0, exit 0 |
| Gpu suite | 144 / 0 / 0, exit 0 |

The three invariants are still load-bearing at this base. Each mutation was applied to
`tools/FcMainMenu/MenuFlow.cs` (sha256 `982527f9fdce367038408fb2ea8f8e584f1225ceb84ef62f1844670b0dda560a`
before and after every arm), rebuilt, run against the six classes, restored byte-identically and rebuilt:

| Mutation | Mutant sha256 | RED exit · P/F/S | GREEN after restore |
|---|---|---|---|
| `RenderSplit(Camera, Camera)` in `RenderLevelViews` | `267e92be7da2299388e0a1dbaf3e6c54bfb67d3397034053d18676f333479d08` | 1 · 54/1/0 | 0 · 55/0/0 |
| `BuildHud(0)` for both halves in `PaintLevelHud` | `66e88a1585a7abaca7bc9147dcbd9e3384cba40d10d2ad9669bce79269ac88b2` | 1 · 54/1/0 | 0 · 55/0/0 |
| `HudViewport.For(0)` for both passes | `e1981539c2bc0244608b43dde0227d06fa6d5727551352a3b54e9b5c8846b1d6` | 1 · 54/1/0 | 0 · 55/0/0 |

All three RED arms fail exactly `HostFrameDrawsEachPlayersOwnViewAndHud` (`SplitScreenViewTests` 19/1/0,
exit 1); no other test of the six classes notices. Since `dcb3729` the caller-camera mutation no longer
changes the drawn yaw of a pass (that comes from the pass's own record), so it is caught through the
elevation and distance the halves would then share. The yaw itself is held by
`SoloAndSplitDrawTheListenerYawOfEachLiveRecord` (`:53`: both halves byte-identical when only the callers'
yaw changes, each pass equal to its own record's A); its source mutation is recorded in todo 239.

`dcb3729` changed six existing rows of `SplitScreenViewTests` and added two tests
(`OrbitPresetSuppliesYawBeforeTheFirstCameraRecord` `:43`, `SoloAndSplitDrawTheListenerYawOfEachLiveRecord`
`:53`), so the class went 18 → 20 rows, all green here:

| Row | What the per-record yaw changed |
|---|---|
| `SoloFrameIsByteIdenticalToTheRecordedBase` (`:390`) | the only re-pinned digest pair: RGB `092611B7F7F74AF9…`, BGRX `3CD0AA759B060EBD…` and `(259, 187, 4)` packets/faces/cells replace the pre-239 `C547679F5715B49F…` / `1BB6BE2053FFD783…` / `(265, 162, 4)`, because the solo frame now draws record yaw 0 instead of the orbit 30°; the old values stay as the `UseOrbitYawForTests` control |
| `SplitPassesProjectEachPlayersOwnViewWithTheTwoPlayerGte` (`:165`) | the independent geometry reference replays each record's `-A` through the solo orbit path instead of the caller's yaw |
| `EachPassStaysInsideItsOwnSubScreen` (`:235`) | a pass is turned by `PlaceAtSpawn(yaw + 0x400)` on its own record; a caller-yaw turn would no longer move it |
| `HostFrameDrawsEachPlayersOwnViewAndHud` (`:450`) | isolates the halves by tilting the caller's elevation (+15°) instead of its yaw |
| `SceneNodeOfPlayerTwosWindowIsDrawnOnlyInTheRightSubScreen` (`:881`) | drops its yaw 180 turn; the live record already looks along -Z |
| `SplitPassPointTilesMatchShiftedPassAndClipToDrawArea` (`:666`) | pins P2's record at yaw 0 so both clip probes share one basis |

Playtest checklist:
- Start `tools/FcMainMenu` on the disc fixture, press Down three times and Enter (menu entry 4, 2 PLAYER COMPETITIVE), then Enter through the loadout screen.
- Must see two sub-screens: player 1's view in x 0..0xA0 and player 2's in x 0xA0..0x140, both drawn (no blank half), each with its own HUD block, radar and armour gauge, and the portrait halves forming one panel across x 0x80..0xBF.
- Drive player 1 with the arrows: only the left half's view and HUD move. Drive player 2 with W/A/S/D (G = L1, G+H changes form): only the right half moves.
- Damage one player (walk into fire) and check that only that player's half shows the shorter armour gauge.
- Leave the scene (Escape), enter 1 PLAYER (entry 3): the solo frame must be one full-width view with one HUD, unchanged.

Re-verified at base `9508d38` (2026-12-16), no production change: code acceptance still holds, only
Kai's personal playtest remains. The seven classes are green here - `SplitScreenViewTests` 20,
`SplitSinkTests` 3, `SplitScreenFrameDriverTests` 4, `SplitWorldSoundTests` 14, `OwnerCueSplitPanTests`
6, `TrackedChannelSplitMixTests` 3, `WeaponOwnerCueSplitPanTests` 6, each exit 0, 0 failed, 0 skipped.
The row table above reads `OwnerCueSplitPanTests` 11, which does not reproduce: the class holds 6 cases
at this base, so the six-class row is 50/0/0, not 55/0/0 (the seven-class sum is 56). Two arms were
re-mutated on `tools/FcMainMenu/MenuFlow.cs` (base sha256
`205078618ea40ed3210dd2dd630523858d29c274b69a16a078853b390f874389`, restored to that same hash and
rebuilt green after each arm; `RenderLevelViews` now at `:1433`, `PaintLevelHud` at `:1444`):
`RenderSplit(Camera, Camera)` (mutant `18e886dc5c470ba1945bb1aa1141ce91ba677cd88864ba49d99bd0ad92b2f2bd`)
and `BuildHud(0)` for both halves (mutant `e00f5a885b8fde6cc12f7ee23a2103b8b0f3d8e399c771e7e64216ff5c0d05ee`)
each give exit 1 at 49/1/0 over the six classes, failing exactly `HostFrameDrawsEachPlayersOwnViewAndHud`
(`SplitScreenViewTests` 19/1/0), and both restore to 50/0/0, exit 0. The mutant hashes differ from the
table above only because `MenuFlow.cs` has moved on between the two bases. The full Assets and Gpu
suites were not re-run in this pass.

## Open

- **What of the split camera is retail and what is still the port's approximation.** Retail, per view: the
  pass's own record is selected (`gRunSessionFrame.c:244` for sub-screen 0, `:283` for sub-screen 1, player 1
  re-selected afterwards at `:315`), the drawn matrix is that record's `+0x28` (`gDrawViewLayers.c:63-64`)
  built by `gSetCameraRotation.c:49-53` from its `+0x20` yaw, and the listener of the same slot reads the
  same word (`gRunGameFrameLoop.c:156-158`/`:160-163`). The port takes the yaw of each pass from the pass's
  own record (`LevelScene.cs:3707`, `DrawnViewYawDegrees`, theta = -A; todo 239 task 1), so the two halves
  do not share the caller's orbit angle any more. One detail of that retail path is still missing here: the
  `gFocusPositions[0]` position variant of `gRunGameFrameLoop.c:152-158` (todo 239 task 2 has the
  `LevelScene` seam and `RenderPassBody` applies it to the eye, but no shipped mission sets the global
  because the type-80 handler that would is not run in the port).
- **Still the port's approximation, in the same view:** the **elevation and distance** are the caller's
  `LevelCamera` values with the retail preset deltas applied (`LevelScene.cs:21`, `LevelCamera.ResolvePreset`,
  tables `D_8009AEC4`/`D_8009AD08` via `ChaseCameraState.GetPreset`), not the record's own eased pitch
  (`gUpdateChaseCamera.c:444` eases `gCamera+0x1C` toward `offset->pitch`) and its boom (`:491`
  `gComputeBoomDistance(pitch)`, `:513` the zoom term along `axis70`); and the `+0x64` vertical shake word
  raises the viewer elevation, clamped to 5..85°, instead of translating the eye along `gCamera->axis64`
  (`gUpdateChaseCamera.c:527`, `LevelScene.cs:3716-3728`, clamp at `:3723`; the named deviation of todo 239,
  which owns it). Retail parts of the same view: view selection, projection (OFX 0x50,
  `gRunScreenModule.c:80`), draw offset and draw area (`gSubmitRenderFrame.c:251-289`), the hide flag
  (`gRunSessionFrame.c:239-243,278-282`, `gEntityBaseHandler.c:83-87`), the per-half HUD
  (`gRunSessionFrame.c:251,289`, `gDrawInGameHud`), the portrait panel of each sub-screen
  (`:274`, `:307`, `gEmitHudPanelSprite`) and the once-per-frame frame-close hook
  (`gUpdateFrameCloseHud.c:42-51`, run by `gRefreshSoloFrameHud.c:33` for one player and
  `gRunSessionFrame.c:308` for slot 1 of the split frame; the port runs it once per frame, `LevelScene.cs:1571-1581`).
- **No retail oracle for a split frame.** `tests/golden` holds no retail capture of a two-player frame and
  none of the pins of these classes is a retail screenshot; they are port RGB/BGRX regression digests. The
  camera gap above therefore cannot be closed by per-pixel attribution from this worktree.
- The split layout has not been verified in the running window (window playtest pending).

## Implementation

`LevelScene.RenderSplit` renders pass 0 (`ViewPass.Player` 0, origin `MechWorld`, OFX `SplitOfx`, clip [0, 0xA0)) and pass 1 (origin player 2's position, draw offset +0xA0, clip [0xA0, 0x140)) in one frame, restores player 1's view record afterwards (`gRunSessionFrame.c:315`), hides the mech a pass does not view while that player's info +0x324 is positive (`:239-243,278-282`, `gEntityBaseHandler.c:83-87`) and opens each pass's draw area in the sink (`gSubmitRenderFrame.c:251-264`). `MenuFlow` renders and paints both halves. `HostFrameDrawsEachPlayersOwnViewAndHud` drives `MenuFlow.RenderScene` and fails if either half takes player 1's camera or player 1's HUD (re-proved at base `2274245`: the mutations `RenderSplit(Camera, Camera)`, `BuildHud(0)` and `HudViewport.For(0)` in the host loop are red at 54/1/0, exit 1, see Status).
