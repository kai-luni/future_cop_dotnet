## Problem

Two HUD pieces that retail shows are never emitted: the partner bearing line on the
radar in split screen, and the objective/capture label that tells the player what just
happened for 900 frames.

## Evidence

- Retail: partner line in `gDrawRadarMarkers.c:114-123` (only when two players are active
  and the session word `unk5C` is zero, with the dead zone from
  `gCheckRadarTargetBearing.c:41-59`); objective label in `gDrawInGameHud.c:204-208`,
  drawn from `D_8009F348[player + 0xA4]` while `player + 0xAE > 0`, written by player
  command `0x61` with `unkAE = 900` (`gDispatchQueuedPlayerCommands.c:89-95`).
- Port (delivered, 812a204 + 6040d5a): the partner feed is `LevelScene.HudPartner(side)`
  (`LevelScene.cs:1047-1051`, `D_8009FA58[1 - side]`) stored by `MenuFlow.BuildHud(side)`
  (`MenuFlow.cs:720`) and handed to `RadarMarkers.DrawRadarMarkers` by `InGameHud.Markers`
  (`InGameHud.cs:283-294`), gated by `playerCount >= 2 && sessionMode == 0`
  (`RadarMarkers.cs:842-845`, `gDrawRadarMarkers.c:114`).
- Port (delivered, 812a204 + 6040d5a): RPNS op 56 routes command `0x61` to the player unit
  carrying the addressed record id (`RpnsScriptVm.cs:403-407`, `LevelScene.cs:794-798`,
  `gSendCommandByTag` 8004DC64.c:46-62); `LevelScene.UpdateHudLabel`
  (`LevelScene.cs:994-1045`) keeps one (+0xA4, +0xAE) pair per player, stores the argument
  and 900, and subtracts the frame's elapsed retail ticks; `BuildHud(side)` writes
  `ValueA4`/`ValueAe` (`MenuFlow.cs:700-704`) and `HudDraw.Draw` paints the label while
  `ValueAe > 0` (`HudDraw.cs:229,261-268`), before the session-mode gate like
  `gDrawInGameHud.c:203-209`.

## Task

1. Pass the second player's entity into `Markers(...)` from the live host.
2. Implement player command `0x61`: write the label index to `+0xA4` and start the 900
   frame timer at `+0xAE`.

## Parity audit

- **.NET vs PS1 — label delivered, partner feed delivered for both player slots.**
  `MenuFlow.BuildHud(side)` reads both feeds; `LevelScene.UpdateHudLabel`/`HudPartner`
  own timer/partner state per slot. Retail draws the label at `gDrawInGameHud.c:203-208`
  and the partner line at `gDrawRadarMarkers.c:114-123`. The 900 duration is retail clock
  ticks (300/s, `RetailClock.TicksPerSecond`), not rendered frames: ~3 s, 180 frames at 60 Hz.
- **Resolution.** Real two-player creation and per-side HUD state landed with Todo 100
  (db4f2b1: production 2 PLAYER COMPETITIVE entry, `AdvanceSplitFrame`) and the split
  viewport with PR #67 (1873c7a, todos 214/224/236: `RenderSplit`, per-side
  `HudViewport.For(side)` painting). The `unk5C` gate and dead zone are checked for both
  viewports by `TwoPlayerEntryShowsThePartnerBearingLineOnBothHudSidesOutsideTheDeadZone`;
  split screen is not declared playable from manual attachment.
- **Reuse.** The `8005A9C4` cases in `leaf_scene_harness.c` and `hud-radar.vectors` give line/side packets. Keep `HudLiveFeedTests.PlayerCommandArmsLabelThroughMenuHudAndExpires` and `AttachedPartnerReachesMenuHudAndHonoursDeadZone`.
- **New tests (delivered, 6040d5a).** `TwoPlayerEntryShowsThePartnerBearingLineOnBothHudSidesOutsideTheDeadZone`
  steps both players across the dead zone after the production split-screen entry and inspects
  each side's raster; `TwoPlayerEntryArmsAndExpiresTheObjectiveLabelOfBothPlayers` routes `0x61`
  to one player's record id and checks that player's label and expiry without borrowing P1 state.

## Acceptance

- With two players active the partner bearing line appears and disappears inside the
  dead zone; the objective label renders for 900 frames after the command.
- Regression test fails when either feed is removed; full retail suite green.

## Status

PARTIAL (`task/1220-96`) — every code acceptance bullet is closed on the production path with C
`file:line` citations, regression proofs and byte-identical mutation checks: labels and partner
feeds (`812a204`), both-slot production-entry proofs (`6040d5a`), split viewport (`PR #67/1873c7a`),
16-bit countdown wrap (`468e7e8`), P2 gauge `+0x64` and command-0x61 camera words `+0xA6/+0xA7/+0xAA`
(`task/1218-96`), live Crime War 2P partner session and `+0xA4` preset alias (`task/1219-96`), and
on `task/1220-96` the `+0xAE` timer alias to `ChaseCameraState.Cooldown` (spawn/Select/0x61 ->
countdown -> HUD label gate, see Implementation). Proving tests on `task/1220-96`:
`HudLiveFeedTests` 11 passed / 0 failed / 0 skipped with `FC_REQUIRE_RETAIL=1`; Gpu 144 / 0 / 0.
Assets full suite (after re-pinning `SplitScreenViewTests.SoloFrameIsByteIdenticalToTheRecordedBase`
in `tests/FutureCop.Assets.Tests/SplitScreenViewTests.cs` for the spawn `+0xAE` label):
5293 passed / 0 failed / 0 skipped (`FC_REQUIRE_RETAIL=1`, exit 0).
Still open: Kai's two-player window playtest below.

In-game checklist (`tools/FcMainMenu`):

- Precinct Assault -> 2 PLAYER COMPETITIVE (main menu entry 4), CONFT map (`+0x5C = 1`): both
  sub-screens render with their own radar, HUD and portrait half; retail hides the partner bearing
  line (`gDrawRadarMarkers.c:114`).
- Objective label: capture an objective or cycle the camera preset so command `0x61` (RPNS op 56)
  runs. The addressed player's own sub-screen shows the label at row 74 (left side x 12, right
  side centred on 148) for 900 retail clock ticks (~3 s, 180 frames at 60 Hz) and moves that
  player's chase-camera preset to `+0xA4` (`gDispatchQueuedPlayerCommands.c:90`,
  `gUpdateChaseCamera.c:249`), then the label disappears; the other player's sub-screen must not
  show it.
- Partner bearing line: Crime War -> 2 PLAYER COOPERATIVE (main menu entry 1), `CW/M2C.MIS`
  (`+0x5C = 0`, `gSelectCrimeWar2P.c:53-54`): both radars draw the bearing line pointing toward the
  other player outside the `0x2000` dead zone (`gDrawRadarMarkers.c:114-123`,
  `gCheckRadarTargetBearing.c:41-59`), hide it inside the dead zone, and omit the Precinct Assault
  score block (`gDrawInGameHud.c:213`). Verified at raster level through `MenuFlow.RenderScene` by
  `CrimeWarTwoPlayerEntryDrawsThePartnerBearingLineOnBothHudSidesThroughRenderScene`.

## Open

- Closed on `task/1219-96` (stale blocking reason resolved): the old note that `MenuFlow` had no
  `+0x5C == 0` entry went stale when todo 270 (`4d92dcf`) landed `2 PLAYER COOPERATIVE`
  (`gSelectCrimeWar2P.c:53-54`, `players = 2`, `split = 0`). On that base, `LevelScene.ScoreSession`
  still hardcoded `Mode = 1` whenever `_objectives` existed, hiding the partner line even in Crime
  War 2P. `LevelScene.EnableFiring(session)` now records `_sessionMode = session.Split` and
  `ScoreSession` emits `Mode = _sessionMode`, so a live `CW/M2C.MIS` session started from the main
  menu paints the partner bearing line on both sub-screens through `MenuFlow.RenderScene` and omits
  the PA score block (`CrimeWarTwoPlayerEntryDrawsThePartnerBearingLineOnBothHudSidesThroughRenderScene`).
- Closed in part on `task/1219-96`, cooldown half still open: command `0x61` writes `+0xA4 = arg`
  and `+0xAE = 900` (`gDispatchQueuedPlayerCommands.c:90,94`), aliasing the chase camera's preset
  byte (`state = info->state`, `gUpdateChaseCamera.c:249`) and preset cooldown
  (`gUpdateChaseCamera.c:339-351`; spawn stores `0` and `900` at `gResetActorAndPlaceView.c:243,247`,
  corrected from the earlier `:244,252` citation, and Select cycling updates both at
  `gUpdateChaseCamera.c:232-238`).
  - Closed (`+0xA4`): `LevelScene.UpdateHudLabel` case `0x61` now writes `camera.State = value`
    before `ChaseCamera.Step`/`StepTransform` (`gUpdatePlayerEntity.c:213` before `:292`), and
    `LevelScene.HudLabel(side)` reads `camera.State`, so `0x61` moves the addressed player's chase
    camera preset and inherits `gUpdateChaseCamera.c:240-245`'s `0x40` zone fallback on the same
    tick (`Command061UpdatesTheAddressedPlayersChaseCameraPresetAndZoneFallback`).
  - Closed on `task/1220-96` (`+0xAE` from `ChaseCameraState._cooldown`): `ChaseCameraState`
    now exposes the `+0xAE` s16 word as `Cooldown` (spawn `Reset`/`PlaceAtSpawn` 900,
    `gResetActorAndPlaceView.c:243,247`; Select `Step` preset cycling 900,
    `gUpdateChaseCamera.c:232-238`; countdown in `StepTransform` `gUpdateChaseCamera.c:339-351`).
    `LevelScene.HudLabel(side)` returns `(camera.State, camera.Cooldown)` (the old duplicate
    `HudLabelState.Ticks` copy is removed), the 0x61 case writes `camera.Cooldown = 900`
    (`gDispatchQueuedPlayerCommands.c:94`) before the same frame's camera step, and
    `HudDraw.Draw` gates on it (`gDrawInGameHud.c:204-208`). `HudLiveFeedTests` assertions that
    asserted `ValueAe == 0` were corrected to the retail spawn `900` minus elapsed ticks
    (`gResetActorAndPlaceView.c:247`, `gUpdateChaseCamera.c:339-351`).
- Still open: Kai's personal two-player window playtest of the in-game checklist above (`tools/FcMainMenu`).

Previously closed / verified items retained in Implementation below: viewport split (`PR #67`,
`1873c7a`), P2 weapon slots (`2b1e716`), P2 gauge `+0x64` (`task/1218-96`), `0x61` camera words
`+0xA6/+0xA7/+0xAA` (`task/1218-96`), 16-bit `+0xAE` wrap (`468e7e8`), and label/partner feeds
(`812a204`, `6040d5a`).

## Implementation

Delivered on task/1205c-96 (812a204 feeds, 6040d5a both-slot proofs), verified through the
production two-player entry (todo 100, db4f2b1):

- Partner feed: `LevelScene.HudPartner(side)` returns the other registered player body
  (`D_8009FA58[1 - idx]`, `gDrawRadarMarkers.c:119`). `MenuFlow.BuildHud(side)` stores it in
  `HudGameBlock.Partner` for slot 0 and slot 1, and `InGameHud.Markers` hands it to
  `RadarMarkers.DrawRadarMarkers`, gated by `playerCount >= 2 && sessionMode == 0`
  (`RadarMarkers.cs`, `gDrawRadarMarkers.c:114`).
- Label feed: RPNS op 56 routes command `0x61` to the player unit carrying the addressed record
  id, player 1 or player 2 (`LevelScene.cs`, `gSendCommandByTag` 8004DC64.c:46-62).
  `LevelScene.UpdateHudLabel` keeps one (+0xA4, +0xAE) pair per player: it consumes the unit's
  queued 0x61, stores the argument and 900, and subtracts the frame's elapsed ticks while the
  timer is positive (`gDispatchQueuedPlayerCommands.c:89-95`, `gUpdateChaseCamera.c:341-350`).
  `LevelScene.HudLabel(side)` exposes the pair; `BuildHud(side)` writes it to `ValueA4`/`ValueAe`.
- `TwoPlayerEntryShowsThePartnerBearingLineOnBothHudSidesOutsideTheDeadZone`: 2 PLAYER
  COMPETITIVE entry, five host frames, then for both slots the block carries the other player,
  the bearing line packet exists at +0x5C == 0 outside the 0x2000 dead zone and is a visible run
  of pixels, is absent inside the dead zone, and at the live session's +0x5C == 1 the partner
  feed leaves the raster unchanged on both sides.
- `TwoPlayerEntryArmsAndExpiresTheObjectiveLabelOfBothPlayers`: 0x61 addressed to player 2's
  record id 16 arms player 2's own words during a host frame (index 3, 900 minus the frame's
  ticks) while player 1 keeps its own index; the label of each side is painted (x 12 for slot 0,
  centred on 148 for slot 1) up to the last frame below 900 ticks and gone on the first frame
  at or above 900 ticks.
- Mutations on `task/1205c-96`: dropping the partner feed for slot 1 fails the partner test;
  routing 0x61 to player 1 only, or not decrementing player 2's timer, each fails the label test.
  Full retail suite at delivery: 4245 passed, 0 failed, 0 skipped. Baseline at 1873c7a
  (package brief): retail Assets 4885 / 0 / 0, Gpu 144 / 0 / 0, exit 0. This board-only update
  ran the named proving tests (7 passed / 0 failed / 0 skipped, FC_REQUIRE_RETAIL=1), not the
  full suite.

### task/1218-96: P2 gauge word and the command-0x61 camera words

- Gauge word: `MenuFlow.BuildHud(side)` now reads `SecondPlayerGaugeState` for slot 1 instead of
  the base block's value (`MenuFlow.cs`, `LevelScene.PlayerGaugeState`/`SecondPlayerGaugeState`
  are the +0x10 state byte of the per-slot gauge record at control block +0x54, i.e. +0x64;
  `gDrawInGameHud.c:195,199`, `gSetEntityGaugeValue.c`).
- Camera words: command 0x61 writes `+0xA6 = 1`, `+0xA7 = 1`, `+0xAA = 0`
  (`gDispatchQueuedPlayerCommands.c:91-93`). `ChaseCameraState` exposes those words
  (`CurrentSlot`/`NextSlot`/`BlockedTimer`, read at `gUpdateChaseCamera.c:365,374-375,385-387,
  402-408,412,420,422,427,433`) and `ArmCommandWords()` stores the retail 1/1/0
  (`gResetActorAndPlaceView.c:272-274`, `gPlacePlayerViews.c:116-119`). `LevelScene`'s 0x61 case
  applies it to the addressed player's own camera before the camera step of the same frame
  (`gUpdatePlayerEntity.c:213` dispatch, `:292` camera), and `HudCameraWords(side)` reads that
  camera record instead of a second copy.
- `CameraWordsOfCommand061RestartTheAddressedPlayersBlockedViewCount`: production 2 PLAYER
  COMPETITIVE entry, five host frames; player 1's words are the spawn 1/1/0 while player 2's
  chase camera sits in the blocked-view branch (`+0xAA` > 0, its sight line fails in the live
  CONFT session). 0x61 addressed to player 2's record id then leaves exactly the frame's own
  ticks in +0xAA (the command zeroed it before the camera step re-counted one frame) and keeps
  player 1's words and label untouched.
- `TwoPlayerEntryFeedsEachSubScreensGaugeWordFromItsOwnGaugeRecord`: both records start full
  (+0x64 = 2) after `gInitHudGauge`; hurting only player 2 across its `maxHealth / 3` limit
  through the live split frame puts its word at 1 while player 1's stays 2, and on a frame-stamp
  blink bit the painted bar of side 1 differs from the same block carrying the full-gauge word
  (`80047BE8.c:18,78-79` halves the colours).
- Mutations on task/1218-96 (sha256-verified restore, rebuilt between runs):
  dropping the `camera.ArmCommandWords()` call gives HudLiveFeedTests 1 failed / 7 passed
  (`Values differ` on the +0xAA word); restoring `Player.Value64` for slot 1 gives
  1 failed / 7 passed (Expected 1 / Actual 2 on side 1's +0x64). Restored: 8 passed / 0 failed /
  0 skipped; full retail Assets 5202 / 0 / 0, Gpu 144 / 0 / 0, exit 0, FC_REQUIRE_RETAIL=1.

### task/1219-96: Live Crime War 2P partner line (`+0x5C == 0`) and command-0x61 preset alias (`+0xA4`)

- Mode propagation (`src/FutureCop.View/LevelScene.cs`): `LevelScene._sessionMode` defaults to `1`
  for direct `EnableObjectives()` / `EnableFiring()` callers, is set from `session.Split` inside
  `EnableFiring(PrecinctAssaultSession? session)` (`gSelectCrimeWar2P.c:54` `split = 0`,
  `gSelectPrecinctAssault2P.c:52` `split = 1`), and is read by `ScoreSession(HudSession)` instead
  of hardcoding `Mode = 1` (`gDrawRadarMarkers.c:114`, `gDrawInGameHud.c:213`).
- Command-0x61 preset alias (`src/FutureCop.View/LevelScene.cs`): `UpdateHudLabel` case `0x61` sets
  `camera.State = value` (`gDispatchQueuedPlayerCommands.c:90` `+0xA4 = arg`,
  `gUpdateChaseCamera.c:249` `state = info->state`) before `ChaseCamera.Step`/`StepTransform`
  (`gUpdatePlayerEntity.c:213` before `:292`), and `HudLabel(side)` reads `camera.State` so
  `gUpdateChaseCamera.c:240-245`'s `0x40` zone fallback reaches `gDrawInGameHud.c:205`.
- `CrimeWarTwoPlayerEntryDrawsThePartnerBearingLineOnBothHudSidesThroughRenderScene`
  (`tests/FutureCop.Assets.Tests/HudLiveFeedTests.cs`, `[RetailFact]`): drives `MenuFlow` from
  the main menu (`2 PLAYER COOPERATIVE` -> `CW/M2C.MIS`), verifies `Players == 2`, `Split == 0`,
  and `ScoreSession.Mode == 0`, then renders via `MenuFlow.RenderScene` (`RenderSplit` +
  `PaintLevelHud` + `HudViewport.For(0/1)`) to confirm `(0x80, 0x80, 0x80)` partner bearing line
  pixels on both sub-screens outside the `0x2000` dead zone, their disappearance inside it, and
  no Precinct Assault score/counter text at `Mode == 0`.
- `Command061UpdatesTheAddressedPlayersChaseCameraPresetAndZoneFallback`
  (`tests/FutureCop.Assets.Tests/HudLiveFeedTests.cs`, `[ConftFact]`): sends `0x61, 3` to P2 in
  2P `CONFT.MIS`, confirming `SecondChaseCamera.State == 3`, `SecondCamera.PresetState == 3`, and
  `BuildHud(1).Player.ValueA4 == 3` with P1 untouched; then strips `0x40` from MapZones and
  sends `0x61, 5` to P1, confirming the same-frame fallback resets both `ChaseCamera.State` and
  `BuildHud(0).Player.ValueA4` to `0` while `ValueAe == 900 - elapsed`.
- Mutations on `task/1219-96` (each restored byte-identically to `LevelScene.cs` sha256
  `97d46dc5e7364597cb9caa06f583a7085357adecce19f9e8fc437e51ec368588`, rebuilt without
  `--no-build`, and re-run green at `10 passed / 0 failed / 0 skipped`):
  - `_sessionMode = session.Split;` commented out -> `1 failed / 9 passed` (`Expected: 0 / Actual: 1`
    on `CrimeWarTwoPlayerEntryDrawsThePartnerBearingLineOnBothHudSidesThroughRenderScene`).
  - `camera.State = value;` commented out -> `5 failed / 5 passed` (`Expected: 3 / Actual: 0`).
  - `HudLabel` returning `(state.Index, state.Ticks)` instead of `(camera!.State, state.Ticks)` ->
    `1 failed / 9 passed` (`Expected: 0 / Actual: 5` on zone fallback).
- Full suites on the final tree (`FC_REQUIRE_RETAIL=1`): `FutureCop.Assets.Tests` 5267 passed /
  0 failed / 0 skipped (exit 0); `FutureCop.Gpu.Tests` 144 passed / 0 failed / 0 skipped (exit 0).

### task/1220-96: `+0xAE` label timer is the chase camera's cooldown word

- `src/FutureCop.Game/ChaseCameraState.cs`: the private `_cooldown` is exposed as
  `public int Cooldown` (get/set through the stored s16 word). Its values are the retail +0xAE
  ones: `Reset`/`PlaceAtSpawn` store 900 (`gResetActorAndPlaceView.c:243,247`), `Step`'s Select
  preset cycle stores 900 (`gUpdateChaseCamera.c:232-238`), `StepTransform` counts it down
  (`gUpdateChaseCamera.c:339-351`).
- `src/FutureCop.View/LevelScene.cs`: `HudLabel(side)` now returns `(camera.State, camera.Cooldown)`
  (the duplicate `HudLabelState` tick copy is removed) and the 0x61 handler writes
  `camera.Cooldown = 900` (`gDispatchQueuedPlayerCommands.c:94`) before the same frame's camera
  step. `HudDraw.Draw` gates the painted label on `ValueAe > 0` (`gDrawInGameHud.c:204-208`), so
  spawn and Select now arm the label as retail does.
- `tests/FutureCop.Assets.Tests/HudLiveFeedTests.cs`: new
  `SpawnSelectAndCommandDriveTheSharedHudLabelTimerWord` follows spawn 900 -> countdown to 0 ->
  Select reset to 900 -> countdown to 0 -> 0x61 reset to 900 minus the frame's ticks, checking the
  painted label rows at each step. Stale `ValueAe == 0` assertions corrected to retail:
  spawn = 900 / `900 - elapsed` (`gResetActorAndPlaceView.c:247`, `gUpdateChaseCamera.c:339-351`);
  the Crime War 2P packet check now expects the one spawn label text at row 74 and no score text
  (`gDrawInGameHud.c:204-208` before the `:213` mode gate).
- Mutations on `task/1220-96` (LevelScene.cs sha256
  `019af7a9d57d10706199d3b041fe0b378d622fa9341e6b9aa32e4a2006b8d1bc`, restored byte-identically,
  rebuilt each time): dropping `camera.Cooldown = 900;` -> HudLiveFeedTests 4 failed / 7 passed;
  `HudLabel` returning ticks `0` -> 7 failed / 4 passed. Restored: 11 passed / 0 failed / 0 skipped.
  Full run after re-pinning `SplitScreenViewTests.SoloFrameIsByteIdenticalToTheRecordedBase`
  (`gResetActorAndPlaceView.c:243,247` -> `gUpdateChaseCamera.c:339-351` ->
  `gDrawInGameHud.c:204-208`; 161 differing pixels in `x 13..83, y 76..82`, inside `y 73..84`,
  mutation with `Cooldown = 0` fails 1 / passes 19 with old digest `1584B417...`):
  Assets 5293 passed / 0 failed / 0 skipped (exit 0); Gpu 144 passed / 0 failed / 0 skipped (exit 0).
