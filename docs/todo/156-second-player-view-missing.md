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
- `src/FutureCop.View/LevelScene.cs:4925-4941`, `RenderSplit` (doc `:4903-4924`), runs both region passes with `gPlayerCount` 2, the OFX 0x50 projection, and sub-screen 1's draw offset +0xA0 into the draw area [0xA0, 0x140), without advancing simulation; `AdvanceSplitFrame` / `AdvanceFrame` (`:1915-1922`, `:1924`) run the shared frame's entity tick.
- `tools/FcMainMenu/MenuFlow.cs:1844-1851`, `RenderLevelViews`, renders both sub-screens when `SecondPlayer` is set; `MenuFlow.cs:1858-1882`, `PaintLevelHud`, paints slot 0 into the left and slot 1 into the right half (`HudViewport.For(side)`).
- `tests/FutureCop.Assets.Tests/SplitScreenViewTests.cs` covers player 2's own view and HUD (`SplitPassesProjectEachPlayersOwnViewWithTheTwoPlayerGte` `:173`, `EachPassStaysInsideItsOwnSubScreen` `:243`, `RightSubScreenIsTheSecondPassShiftedByTheDrawOffset` `:291`, `SecondPlayersHudIsTranslatedIntoTheRightSubScreen` `:331`), the solo frame unchanged (`SoloFrameIsByteIdenticalToTheRecordedBase` `:465`), both mechs in both passes (`:1140`, `:1192`), the other-player hide flag (`:1250`) and the sink path (`:1406`); `SplitSinkTests.cs:80-104` covers a recording sink; `SplitScreenFrameDriverTests.cs:35-57,63-77` drives the real menu session.

## Task

Render player 2's camera view and HUD alongside player 1's in the existing two-player host, following the retail viewport layout. Render both views from the same simulation frame without stepping either player twice.

## Acceptance

- A retail CONFT two-player session renders two visible views through the production renderer. With the players at different positions and headings, the two views follow their own players and show the corresponding HUD data.
- A regression fails if the second view is absent or reuses player 1's camera or HUD, and a solo session still renders one unchanged view. Verify the split layout in the running window.

## Status

PARTIAL. Re-verified on branch `task/1219-156` at base
`7bcba6b137c1bcf2be8a763082ce01bca64359d2`; the filtered evidence below supports the
production split path but does not replace Kai's window playtest, a retail split-frame oracle,
or the remaining camera fidelity work in Open (the record-driven camera). The production and test files cited in
the prior re-verification did not change between `b4207f1a` and this base; current citations are
re-pinned below and in Evidence/Open. In particular, the old comment at
`src/FutureCop.View/LevelScene.cs:1705-1706` says the port draws P1 only, but is stale:
`RenderSplit` at `:4421-4436` and its host caller at `tools/FcMainMenu/MenuFlow.cs:1465-1471`
render both views. This docs-only pass leaves that production comment unchanged. That paragraph and the
`7bcba6b` blocks below are historical: their pins were current at `7bcba6b` and are superseded at
`b0779b5` by the `## Status (2026-12-21, base b0779b5, task/1225-156)` block near the end of this section.

### Re-measured filtered test classes (`7bcba6b`)

Build: `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1`,
exit 0 (27 warnings). Each class was run separately using `dotnet test` on that project with
`--no-build -m:1 --filter "FullyQualifiedName~ClassName"` after exporting
`PATH=/home/kai-luni/.dotnet:$PATH`, `FC_REQUIRE_RETAIL=1`,
`FC_RETAIL_DISC=$PWD/build/disc/files` and `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`.
All seven named classes were found:

| Class | Exit | Failed | Passed | Skipped |
|---|---:|---:|---:|---:|
| `SplitScreenViewTests` | 0 | 0 | 20 | 0 |
| `SplitSinkTests` | 0 | 0 | 3 | 0 |
| `SplitScreenFrameDriverTests` | 0 | 0 | 4 | 0 |
| `SplitWorldSoundTests` | 0 | 0 | 14 | 0 |
| `OwnerCueSplitPanTests` | 0 | 0 | 12 | 0 |
| `TrackedChannelSplitMixTests` | 0 | 0 | 3 | 0 |
| `WeaponOwnerCueSplitPanTests` | 0 | 0 | 6 | 0 |

Six split/HUD classes total 56 passed; all seven total 62 passed, 0 failed, 0 skipped.
The weapon class concerns sound pan, not this delivery. The full Retail and asset-free CI
suites were not run in this pass; the orchestrator owns integrated-head verification.

### Mutation witness (`7bcba6b`)

At `tools/FcMainMenu/MenuFlow.cs:1465`, replaced `SplitView ? SecondCamera : null` with
`SplitView ? Camera : null`, sending P1's camera to both split passes. After a successful
`--no-incremental -m:1` test-project rebuild, `SplitScreenViewTests` failed 1 / passed 19 /
skipped 0, exit 1: `HostFrameDrawsEachPlayersOwnViewAndHud` at
`tests/FutureCop.Assets.Tests/SplitScreenViewTests.cs:473-492` reported "player 1's camera
reached the right sub-screen". `git checkout -- tools/FcMainMenu/MenuFlow.cs` restored it;
the pre- and post-restore SHA-256 are both
`6e5a87baf76d693aba36572ac30850d8badb0d7f3dffd51ed414144857b4a0eb` (mutant:
`e4459dbc995c8134821c06391986affee16818923b15cb2b77e463eb2b714315`). A second
`--no-incremental -m:1` rebuild succeeded and the same filter returned failed 0 / passed 20 /
skipped 0, exit 0. The other historical HUD mutations were not repeated at this base.

### Port citation pins (`7bcba6b`, superseded at `b0779b5` — see the 2026-12-21 Status block)

- `src/FutureCop.View/LevelScene.cs:21-30` preset resolution, `:1708-1717,1772-1774`
  split-frame entry/tick, `:1795-1835` frame-close HUD, `:4305-4306` drawn yaw,
  `:4319-4337` view/shake projection, `:4421-4436` split passes,
  `:4524-4535` sink draw areas, `:4553-4569` camera and listener,
  `:4583-4587` eye focus override. `src/FutureCop.Game/ChaseCameraState.cs:230-240`
  exposes the two shake displacements.
- `tools/FcMainMenu/MenuFlow.cs:1413-1422` host render, `:1459-1471` view dispatch,
  `:1486-1501` per-player HUD. `tests/FutureCop.Assets.Tests/SplitScreenViewTests.cs:25-30`
  starts the real CONFT menu session and settles it; `:43,53,165,235,271,311,413,473,689,904,994,1046,1104,1229,1260`
  are the named test methods recorded in Evidence and the historical pin list.
- `tests/FutureCop.Assets.Tests/SplitScreenFrameDriverTests.cs:35-57,63-76` proves the
  two-player menu entry attaches P2; `SplitSinkTests.cs:80-103` checks a recording sink,
  not an actual window/GPU playtest.

### Previous status (`b4207f1a`, historical)

PARTIAL (code acceptance met; Kai's personal window playtest remains open). Re-verified at base
`b4207f1a9496e15ad40f157aca92b670111e00ef` (2026-12-18) with no production or test edits:
`LevelScene.RenderSplit` / `MenuFlow.RenderLevelViews` + `PaintLevelHud` and `SplitScreenViewTests`
(including `HostFrameDrawsEachPlayersOwnViewAndHud`) + `SplitSinkTests` remain green.

### Re-measured filtered test classes (`b4207f1a`)

Built `tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj` with `-m:1`, then ran each class
named in this file with `--no-build -m:1 --filter FullyQualifiedName~ClassName` under
`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`, and
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`:

| Class | Passed / Failed / Skipped | Total | Exit | Notes |
|---|---|---|---|---|
| `SplitScreenViewTests` | 20 / 0 / 0 | 20 | 0 | |
| `SplitSinkTests` | 3 / 0 / 0 | 3 | 0 | |
| `SplitScreenFrameDriverTests` | 4 / 0 / 0 | 4 | 0 | |
| `SplitWorldSoundTests` | 14 / 0 / 0 | 14 | 0 | |
| `OwnerCueSplitPanTests` | 12 / 0 / 0 | 12 | 0 | Stale claims of 11 (`2274245`) and 6 (`9508d38`) superseded |
| `TrackedChannelSplitMixTests` | 3 / 0 / 0 | 3 | 0 | |
| `WeaponOwnerCueSplitPanTests` | 6 / 0 / 0 | 6 | 0 | Sound pan, not this delivery |

- Six split/HUD classes sum at `b4207f1a`: **56 passed / 0 failed / 0 skipped** (seven-class sum: **62 / 0 / 0**).
- The full `FutureCop.Assets.Tests` suite (older `2274245` claim `4972 / 0 / 0`) and `FutureCop.Gpu.Tests`
  suite (older `2274245` claim `144 / 0 / 0`) were not re-run in this pass and are stale for this base.

### Mutation witness (`b4207f1a`)

Reproduced the quoted `RenderSplit(Camera, Camera)` mutation in `tools/FcMainMenu/MenuFlow.cs:1465`
(`RenderLevelViews` passing `SplitView ? Camera : null` instead of `SplitView ? SecondCamera : null`),
forcing `--no-incremental` rebuilds of `tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj`:

| State | `tools/FcMainMenu/MenuFlow.cs` sha256 | `SplitScreenViewTests` P/F/S | Exit |
|---|---|---|---|
| Pre-mutation (`b4207f1a`) | `6e5a87baf76d693aba36572ac30850d8badb0d7f3dffd51ed414144857b4a0eb` | 20 / 0 / 0 | 0 |
| Mutant (`RenderSplit(Camera, Camera)`) | `e4459dbc995c8134821c06391986affee16818923b15cb2b77e463eb2b714315` | 19 / 1 / 0 (failed `HostFrameDrawsEachPlayersOwnViewAndHud`) | 1 |
| Post-restore (`git checkout` + `touch`) | `6e5a87baf76d693aba36572ac30850d8badb0d7f3dffd51ed414144857b4a0eb` | 20 / 0 / 0 | 0 |

- Pre- and post-restore sha256 digests match byte-for-byte. Older `MenuFlow.cs` hashes (`982527f9…` at
  `2274245`, `20507861…` at `9508d38`) are stale after subsequent commits (`f274d5f`).
- The other two quoted `MenuFlow.cs` arms (`BuildHud(0)` and `HudViewport.For(0)` in `PaintLevelHud`)
  were not re-run in this pass.

### Surviving and re-pinned citations (`b4207f1a`)

The earlier Evidence line numbers cited by this historical block were superseded in the current Evidence
section; at `b4207f1a` the symbols lived at:
- `src/FutureCop.View/LevelScene.cs`: `LevelCamera.ResolvePreset` `:21` (clamp `:27`), `AdvanceFrame`
  `:1717` (frame-close portrait/HUD hook `:1795-1835`, earlier `:1571-1581`), `DrawnViewYawDegrees`
  `:4305` (earlier `:3707`), `DrawnView` `:4319-4337`, `RenderSplit` `:4421` (earlier `:3811`),
  `RenderPassBody` `:4553`.
- `tools/FcMainMenu/MenuFlow.cs`: `RenderLevelViews` `:1465` / `:1468` (earlier `:803` / `:1433`),
  `PaintLevelHud` `:1479` / `:1486` (earlier `:814` / `:1444`).
- `tests/FutureCop.Assets.Tests/SplitScreenViewTests.cs`: `OrbitPresetSuppliesYawBeforeTheFirstCameraRecord`
  `:43`, `SoloAndSplitDrawTheListenerYawOfEachLiveRecord` `:53`,
  `SplitPassesProjectEachPlayersOwnViewWithTheTwoPlayerGte` `:165`,
  `EachPassStaysInsideItsOwnSubScreen` `:235`,
  `RightSubScreenIsTheSecondPassShiftedByTheDrawOffset` `:271`,
  `SecondPlayersHudIsTranslatedIntoTheRightSubScreen` `:311`,
  `SoloFrameIsByteIdenticalToTheRecordedBase` `:413` (earlier `:390`),
  `HostFrameDrawsEachPlayersOwnViewAndHud` `:473` (earlier `:450`),
  `SplitPassPointTilesMatchShiftedPassAndClipToDrawArea` `:689` (earlier `:666`),
  `SceneNodeOfPlayerTwosWindowIsDrawnOnlyInTheRightSubScreen` `:904` (earlier `:881`),
  `BothMechsAreQueuedInBothSplitPassesAtTheirOwnPose` `:994` (earlier `:971`),
  `BothMechsReachBothSubScreens` `:1046` (earlier `:1023`),
  `TheMechAPassDoesNotViewIsHiddenWhileItsInfo324IsPositive` `:1104` (earlier `:1081`),
  `SecondPlayerResupplyTimerPickupHidesItsMechFromPlayerOnesPass` `:1229` and
  `SplitRenderingNeedsTheSecondPlayerAndAcceptsASink` `:1260` (earlier `:1237`).

Playtest checklist:
- Start `tools/FcMainMenu` on the disc fixture, press Down three times and Enter (menu entry 4, 2 PLAYER COMPETITIVE); ready both players with Enter and H at setup and loadout, advancing to the scene (`SplitScreenFrameDriverTests.cs:35-57`).
- Must see two sub-screens: player 1's view in x 0..0xA0 and player 2's in x 0xA0..0x140, both drawn (no blank half), each with its own HUD block, radar and armour gauge, and the portrait halves forming one panel across x 0x80..0xBF.
- Drive player 1 with the arrows: only the left half's view and HUD move. Drive player 2 with W/A/S/D (G = L1, G+H changes form): only the right half moves.
- Damage one player (walk into fire) and check that only that player's half shows the shorter armour gauge.
- Leave the scene (Escape), enter 1 PLAYER (entry 3): the solo frame must be one full-width view with one HUD, unchanged.

### Stale comment fixed (`80d9741`, 2026-12-20)

The stale claim at `src/FutureCop.View/LevelScene.cs:1705-1706` ("the port draws P1's view only")
is fixed by this base's delivery commit on branch `task/1221-156`: the comment now at
`src/FutureCop.View/LevelScene.cs:1705-1710` states that `AdvanceSplitFrame` only simulates the
frame and that drawing runs afterwards in `RenderSplit` (`LevelScene.cs:4421-4436`, both
sub-screens from the same frame) through the host's `MenuFlow.RenderLevelViews`, with each
sub-screen's own HUD painted by `MenuFlow.PaintLevelHud` (`MenuFlow.cs:1465-1472,1479-1501`).
This supersedes the prior pass's note that the production comment was left unchanged. Gates at
this base: `check_comment_only.py` (base `80d9741`, pathspec `src/`) printed
`OK comment-only src/FutureCop.View/LevelScene.cs`, `files=1 code_changed=0`, exit 0;
`verify_matching_subset.py` on the five retail units the edited block cites (`func_80027510`,
`func_80028618`, `func_8004E248`, `func_800588D4`, `func_800576A8`) printed 5/5 PASS,
`failures=0`, exit 0. Filtered re-run: `SplitScreenViewTests` 20 passed / 0 failed / 0 skipped,
exit 0; test-project build 0 errors, 27 pre-existing warnings. No mutation witness was run: the
change is comment-only (gate-proven) and the allowed paths forbid code edits. Open is unchanged
(elevation/boom residual and Kai's playtest item untouched).

### Docs-only carve (`4a190bb`, this pass)

The split-camera elevation/boom residual (the caller's `LevelCamera` elevation/distance with static
preset deltas instead of the record's eased pitch and `gComputeBoomDistance` boom) is carved out of
Open into the split-screen camera elevation/boom work; Open now carries a
one-line pointer, and the playtest item and the retail-parts lists are unchanged. No production or
test file was edited. Filtered re-run at this base: `dotnet build
tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` exit 0 (0 errors, 27 warnings);
`dotnet test ... --no-build -m:1 --filter "FullyQualifiedName~SplitScreenViewTests"` exit 0,
Failed 0 / Passed 20 / Skipped 0 (total 20). The unfiltered suite was not run.

## Status (2026-12-21, base b0779b5, task/1225-156)

Docs-only re-verification at base `b0779b5ad6e2a8275ba3c07bfaad3d35d57106ce` on branch
`task/1225-156`. No production or test file was edited for the delivery; `src/`, `tests/` and
`tools/` are byte-identical to the base (the mutation witness below restored
`tools/FcMainMenu/MenuFlow.cs` byte-identically; sha256 pair recorded). Build:
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental -v q`,
exit 0 (0 errors, 27 pre-existing warnings). Each class was run unpiped with
`dotnet test --no-build -m:1 --filter "FullyQualifiedName~ClassName"` after exporting
`PATH=/home/kai-luni/.dotnet:$PATH`, `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`
and `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`.

### Re-measured filtered test classes (`b0779b5`)

| Class | Exit | Failed | Passed | Skipped |
|---|---:|---:|---:|---:|
| `SplitScreenViewTests` | 0 | 0 | 20 | 0 |
| `SplitScreenFrameDriverTests` | 0 | 0 | 4 | 0 |

Only these two classes were re-run (task scope). The other split classes named in the historical
blocks and the full Retail / asset-free CI suites were not run in this pass; the orchestrator owns
integrated-head verification.

### Re-pinned citations (`7bcba6b` -> `b0779b5`)

`src/FutureCop.View/LevelScene.cs` unless noted; the symbol is quoted next to each pin so the next
drift is findable without the line number.

| Symbol | `7bcba6b` pin | `b0779b5` pin |
|---|---|---|
| `LevelCamera.ResolvePreset` | `:21-30` | `:22-31` (clamp `:28`) |
| `AdvanceSplitFrame` / `AdvanceFrame` | `:1708-1717` / `:1772-1774` | `:1915-1922` / `:1924` |
| frame-close HUD hook in `AdvanceFrame` | `:1795-1835` | `:2006-2043` |
| `_panelShown` assignment | `:1825` | `:2027` and `:2041` (field `:2270`) |
| `UseOrbitYawForTests` | `:4272` | `:4710` (`UseOrbitElevationAndBoomForTests` `:4718`, `UseBoomApproximationForTests` `:4727`, `SuppressDrawnShakeForTests` `:4730`) |
| `DrawnViewYawDegrees` | `:4286-4287` (Open) / `:4305-4306` (Status) | `:4748-4749` |
| `DrawnView` | `:4300-4318` / `:4319-4337` | `:4799-4841` (record path `:4801-4823`, Turn + shake fallback `:4825-4841`) |
| `RenderSplit` | `:4402-4417` / `:4421-4436` | `:4925-4941` (doc `:4903-4924`) |
| sink draw areas | `:4524-4535` | `RenderPass` `:5028` (`Sink.SetDrawArea` `:5036`) |
| camera and listener (`RenderPassBody`) | `:4553-4569` | `:5057` (listener yaw `:5074-5076`) |
| eye focus override (`CameraOverrideFocus`) | `:4564-4568` / `:4583-4587` | `:5082-5086` and `:5102-5104` |
| `ChaseCameraState` shake displacements | `ChaseCameraState.cs:230-240` | `ChaseCameraState.cs:253-264` |
| `MenuFlow.RenderScene` (host render) | `MenuFlow.cs:1413-1422` | `MenuFlow.cs:1792-1822` |
| `MenuFlow.RenderLevelViews` (view dispatch) | `MenuFlow.cs:1459-1471` / `:1465` / `:1470-1477` | `MenuFlow.cs:1844` (static overload `:1847-1851`) |
| `MenuFlow.PaintLevelHud` (per-player HUD) | `MenuFlow.cs:1486-1501` / `:1491-1506` | `MenuFlow.cs:1858` / `:1865-1882` (`BuildHud` `:1705`) |
| `SplitScreenViewTests` method pins | `:165,235,271,311,413,473,689,904,994,1046,1104,1229,1260` | `:173,243,291,331,465,564,802,1030,1140,1192,1250,1375,1406` (`:43`, `:53` unchanged; `SplitSession` `:25-32`) |
| solo RGB/BGRX digest pins | `SplitScreenViewTests.cs:413-432` | `:473-498` (in `SoloFrameIsByteIdenticalToTheRecordedBase` `:465`) |
| `SplitScreenFrameDriverTests` | `:35-57,63-76` | `:35-57,63-77` (`StartConftLevel` `:36`; now 4 tests at `:64,80,118,136`) |
| `SplitSinkTests` recording sink | `:80-103` | `:80-104` |

`SplitScreenViewTests` methods added since `7bcba6b` and not cited in Evidence:
`PortraitHalvesOfBothSubScreensAreContiguous` `:369`, `RenderingTheSplitFrameStepsNothing` `:531`,
`PointTilesAreDrawnInBothSplitPasses` `:652`,
`SplitPointTilePastTheSubScreenColumnIsQueuedAndLeftToTheDrawArea` `:941`,
`ResupplyTimerPickupHidesTheCollectingMechFromTheOtherPass` `:1321`.

### Mutation witness (`b0779b5`)

All three arms mutate `tools/FcMainMenu/MenuFlow.cs` in the production host path, rebuild with
`--no-incremental -m:1` (exit 0 each time) and run `SplitScreenViewTests` unpiped. Pre-mutation
sha256 `26a7ebed4ef1082777612689fb3545df428a8feaf3a295a5b6be4008e2136ed2`; each arm was restored
with `git checkout -- tools/FcMainMenu/MenuFlow.cs` and the post-restore sha256 is byte-identical
to the pre-mutation digest. Final rebuild exit 0 (0 errors, 27 warnings) and both filtered classes
green (table above).

| Arm | Mutation | Mutant sha256 | `SplitScreenViewTests` F/P/S | Exit |
|---|---|---|---|---|
| A: reuse P1's caller camera (historical witness arm) | `:1844` `SplitView ? SecondCamera : null` -> `SplitView ? Camera : null` | `e875ab6f51124953d5bde2e662840f99a41044431eddba2f3a1e293524c149fb` | 0 / 20 / 0 | 0 |
| B: second view absent (witness) | `:1844` `SplitView ? SecondCamera : null` -> `null` | `c422a61c457c8cbe7543882524b9905d29fc3ad60d0808b96829059bad810245` | 3 / 17 / 0 | 1 |
| C: reuse P1's HUD | `:1878` `BuildHud(side)` -> `BuildHud(0)` | `caa3c8c8820af0aed612bf820bfb6eaa15bdc04a9cfcd739af4a930f702cdb88` | 1 / 19 / 0 | 1 |

- Arm A is inert at this base: the class stays green. Since the record-driven camera landed, the
  caller's `LevelCamera` is only the pre-record fallback (`RenderPassBody` `:5066-5068`; `DrawnView`
  `:4801-4823` reads `chase.Rotation` / `chase.Eye`), so handing P1's caller camera to pass 1 changes
  no pixel once both passes have records. The historical claim that `RenderSplit(Camera, Camera)`
  turns this class red is stale at `b0779b5`; the camera-reuse regression net now lives at the record
  level (`HostFrameDrawsEachPlayersOwnViewAndHud` `:564` tilts each player's own record and fails if
  the other half moves).
- Arm B (the restored witness) fails `RenderingTheSplitFrameStepsNothing` (`:545`, `Assert.NotNull`
  — no split passes recorded), `HostFrameDrawsEachPlayersOwnViewAndHud` (`:600`, "player 1's record
  pitch reached the right sub-screen") and `SplitPassesProjectEachPlayersOwnViewWithTheTwoPlayerGte`
  (`:207`, `Assert.NotNull`).
- Arm C fails `HostFrameDrawsEachPlayersOwnViewAndHud` (`:600`, "player 1's record pitch reached the
  right sub-screen"): with `BuildHud(0)` painted into both halves, the right half carries slot 0's
  HUD, which follows P1's own state, so P1's record tilt moves right-half pixels.

### In-source doc-comment drift (left unchanged)

The `AdvanceSplitFrame` doc comment (fixed in `80d9741`) still cites its own old pins — `RenderSplit`
`LevelScene.cs:4421-4436` at `:1909` and `MenuFlow.cs:1465-1472,1479-1501` at `:1913` — which drifted
again at this base (actual: `RenderSplit` `:4925-4941`, `RenderLevelViews` `MenuFlow.cs:1844`,
`PaintLevelHud` `MenuFlow.cs:1858-1882`).
`src/` must stay byte-identical for this docs-only task, so the comment was not touched; re-pin it
in a future code-touching pass.

## Open

- **Human window playtest has not been run (untested claim).** The visual/interactive acceptance criteria
  (two visible sub-screens in the running desktop window, independent P1/P2 steering and HUD/damage updates,
  and returning to an unchanged 1-player view) have not been observed in a live window; only Kai's personal
  playtest can close this todo.
- **What of the split camera is retail (rechecked at `b0779b5`).**
  Retail, per view: the pass's own record is selected (`gRunSessionFrame.c:244` for sub-screen 0, `:283` for
  sub-screen 1, player 1 re-selected afterwards at `:315`), the drawn matrix is that record's `+0x28`
  (`gDrawViewLayers.c:63-64`) built by `gSetCameraRotation.c:49-53` from its `+0x20` yaw, and the listener
  of the same slot reads the same word (`gRunGameFrameLoop.c:156-158`/`:160-163`). The port takes the yaw of
  each pass from that pass's own record (`DrawnViewYawDegrees`, `src/FutureCop.View/LevelScene.cs:4748-4749`,
  theta = -A; todo 239 task 1). Once the pass has a record, `DrawnView` (`:4799-4841`) builds the view
  directly from that record's rotation and retail eye (`chase.Rotation` / `chase.Eye`, `:4801-4823`);
  the `ViewTransform.Turn` fallback (`:4825-4841`) projects `ChaseCameraState.ShakeAxis64Displacement`
  and `ShakeAxis58Displacement` (`+0x64` / `+0x58` along `_rotation[3..5]` and `_rotation[0..2]`,
  `src/FutureCop.Game/ChaseCameraState.cs:253-264`) into `Tx`/`Ty`/`Tz` only before a record exists or
  under the test-only attribution switches (`UseOrbitYawForTests` `:4710`,
  `UseOrbitElevationAndBoomForTests` `:4718`, `UseBoomApproximationForTests` `:4727`) — the earlier
  statement that `DrawnView` always projects the shake displacements is stale at this base.
  `LevelScene.CameraOverrideFocus` / `RenderPassBody` (`:5057`, eye override `:5082-5086` and
  `:5102-5104`) also models the `gFocusPositions[0]` (`D_8009F9A0`) eye X/Z override from
  `gRunGameFrameLoop.c:152-158`, though todo 239 established no shipped mission contains a type-80
  `tACT` record that sets it.
- **Split camera elevation/boom: moved to
  the split-screen camera elevation/boom work (delivered in pkg 1223).** Retail parts of the same
  view: view selection, projection (OFX 0x50, `gRunScreenModule.c:80`), draw offset and draw area
  (`gSubmitRenderFrame.c:251-289`), the hide flag
  (`gRunSessionFrame.c:239-243,278-282`, `gEntityBaseHandler.c:83-87`), the per-half HUD
  (`gRunSessionFrame.c:251,289`, `gDrawInGameHud`), the portrait panel of each sub-screen
  (`:274`, `:307`, `gEmitHudPanelSprite`), and the once-per-frame frame-close hook
  (`gUpdateFrameCloseHud.c:42-51`, run by `gRefreshSoloFrameHud.c:33` for one player and
  `gRunSessionFrame.c:308` for slot 1 of the split frame; the port runs it once per frame in
  `AdvanceFrame` (`:1924`) at `src/FutureCop.View/LevelScene.cs:2006-2043`, suppressing the solo panel in split mode
  via `_panelShown = _hudLayout.Mode == 2 && _secondPlayer is null` at `:2027` and `:2041`).
- **No retail oracle for a split frame.** `tests/golden` holds no retail capture of a two-player frame;
  the solo RGB/BGRX pins in `SplitScreenViewTests.cs:473-498` (in `SoloFrameIsByteIdenticalToTheRecordedBase`
  `:465`) are port regression digests, not a retail screenshot. The elevation/boom camera gap (the record-driven camera work) therefore cannot be closed by per-pixel
  attribution from this worktree.
- **Acceptance wording vs the record-driven camera (found at `b0779b5`).** The acceptance criterion
  "a regression fails if the second view ... reuses player 1's camera" no longer bites literally:
  reusing player 1's *caller* `LevelCamera` is inert once a pass has its chase record (mutation arm A
  in the 2026-12-21 Status stays green), because the drawn view is built from the record, not the
  caller camera. The regression net for view reuse now fails on *record* reuse
  (`HostFrameDrawsEachPlayersOwnViewAndHud` `:564` tilts each player's record); the
  second-view-absent and P1-HUD-reuse arms still fail (arms B and C). Whether the acceptance wording
  should say "record" instead of "camera" is lead-owned.

## Implementation

`LevelScene.RenderSplit` renders pass 0 (`ViewPass.Player` 0, origin `MechWorld`, OFX `SplitOfx`, clip [0, 0xA0)) and pass 1 (origin player 2's position, draw offset +0xA0, clip [0xA0, 0x140)) in one frame, restores player 1's view record afterwards (`gRunSessionFrame.c:315`), hides the mech a pass does not view while that player's info +0x324 is positive (`:239-243,278-282`, `gEntityBaseHandler.c:83-87`) and opens each pass's draw area in the sink (`gSubmitRenderFrame.c:251-264`). `MenuFlow` renders and paints both halves. `HostFrameDrawsEachPlayersOwnViewAndHud` (`SplitScreenViewTests.cs:564`) drives `MenuFlow.RenderScene` and fails if either half takes the other player's record view or HUD; at `b0779b5` the second-view-absent and P1-HUD-reuse host mutations are red (2026-12-21 Status, arms B and C), while reusing P1's caller `LevelCamera` is inert by design (arm A) — the historical re-proof at base `2274245` (the mutations `RenderSplit(Camera, Camera)`, `BuildHud(0)` and `HudViewport.For(0)` red at 54/1/0, exit 1) predates the record-driven camera.
