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

Code acceptance met on every path the port reaches: labels and partner feeds (812a204),
both-slot production-entry proofs (6040d5a), split viewport (PR #67/1873c7a), the 16-bit
countdown wrap (468e7e8), and on task/1218-96 the player-2 gauge word +0x64 and the
command-0x61 chase-camera words +0xA6/+0xA7/+0xAA wired into the camera step (see
Implementation). Proving tests on task/1218-96: `HudLiveFeedTests` 8 passed / 0 failed /
0 skipped with FC_REQUIRE_RETAIL=1; full retail suites Assets 5202 / 0 / 0 and Gpu
144 / 0 / 0, exit 0. Open: the Crime War 2P partner-line session (a mode the port's menu
does not offer), the +0xA4/+0xAE alias of the same command, and Kai's two-player window
playtest below.

In-game checklist (`tools/FcMainMenu`):

- Precinct Assault -> 2 PLAYER COMPETITIVE (main menu entry 4), CONFT map: both
  sub-screens render with their own radar, HUD and portrait half.
- Objective label: capture an objective so the mission script sends command `0x61`
  (RPNS op 56). The capturing player's own sub-screen shows the objective label at
  row 74 (left side x 12, right side centred on 148) for 900 retail clock ticks
  (~3 s, 180 frames at 60 Hz), then it disappears; the other player's sub-screen must
  not show it.
- Partner bearing line: in this Precinct Assault session (+0x5C = 1) no partner line
  appears on either radar — retail hides it too (`gDrawRadarMarkers.c:114`). It is only
  visible in a split = 0 session (Crime War 2P), an entry the menu does not offer yet;
  its appearance and dead-zone behaviour on both sides are proven at raster level by
  `TwoPlayerEntryShowsThePartnerBearingLineOnBothHudSidesOutsideTheDeadZone`.

## Open

- Viewport gap closed (PR #67, 1873c7a): `MenuFlow.PaintLevelHud` paints both slots
  through `HudViewport.For(side)` (`MenuFlow.cs:786-802`, `InGameHud.cs:21-25`) and
  `LevelScene.RenderSplit` renders both views (`LevelScene.cs:3456`);
  `SplitScreenViewTests.SecondPlayersHudIsTranslatedIntoTheRightSubScreen` pins slot 1's
  HUD into the right sub-screen. `RenderScene` no longer paints player 0's HUD only.
- Mode gap: retail draws the partner line only while `gGameSession->unk5C == 0`
  (`gDrawRadarMarkers.c:114`). The port's only two-player entry is Precinct Assault, whose
  frontend stores `split = 1` at +0x5C (`gSelectPrecinctAssault2P.c:52`; the port's
  `PrecinctAssaultFrontEnd` does the same and `LevelScene.ScoreSession` reports `Mode = 1`),
  so the live two-player frame hides the line exactly like retail. The retail session that shows it
  is Crime War 2P (`gSelectCrimeWar2P.c:53-54`: `players = 2`, `split = 0`), a mode the port's
  menu does not offer (`MenuFlow.cs:183-186` implements only entries 3/4). Until that entry exists,
  "appears with two players active" is proven at the HUD-assembly and raster level with the
  +0x5C word set to 0, not in a live host session.
- The second player's weapon slots are ported (todo 130, 2b1e716: `BuildHud` reads
  `Pickups.Players[1].Slots`, `MenuFlow.cs:687,705-713`;
  `SplitLevelStartsWithEachPlayersSelectedLoadoutAndCounterScale`), and so is P2's gauge
  animation word +0x64: `BuildHud(side)` reads `SecondPlayerGaugeState` for slot 1
  (`gDrawInGameHud.c:195,199`; delivered on task/1218-96, see Implementation).
- `PlayerCommandArmsLabelThroughMenuHudAndExpires` checks live command routing,
  raster output, and expiry after 900 retail clock ticks (+0xAE is decremented by the
  elapsed delta in `gUpdateChaseCamera`). Removing the timer feed makes it fail.
- `AttachedPartnerReachesMenuHudAndHonoursDeadZone` reaches the HUD through the menu
  with a second body registered in the scene and fails if the partner feed is cut.
- Command `0x61` also writes `+0xA7 = 1`, `+0xA6 = 1` and `+0xAA = 0`
  (`gDispatchQueuedPlayerCommands.c:91-93`, func_800585B8). Readers exist — the earlier
  negative result missed the alias views of the same control block: `gUpdateChaseCamera`
  reads them as `current`/`next`/`timer` of `Info569EC`
  (`gUpdateChaseCamera.c:365,374-375,385,387,407-408,412,420,433`), whose `info` is the same
  +0xAC block (`Obj569EC.info` and `Obj58.unkAC` both sit at +0xAC;
  `gUpdatePlayerEntity.c:292` passes the player entity). `gPlacePlayerViews.c:116-119`
  (flagA6/flagA7/valAA) and `gResetActorAndPlaceView.c:272-274` (fieldA6/fieldA7/fieldAA)
  write the same 1/1/0 pattern. The writes are ported (468e7e8, retargeted on task/1218-96):
  `UpdateHudLabel` case 0x61 calls `ChaseCameraState.ArmCommandWords()` on the addressed
  player's own camera, which now owns the three words
  (`CurrentSlot`/`NextSlot`/`BlockedTimer`), and `LevelScene.HudCameraWords(side)` reads that
  camera record instead of a second copy;
  `OvershootingFrameDeltaStoresTheRetailLabelWordAndHidesTheLabel` asserts (1, 1, 0) through
  the production command path. Search: struct-offset scan of every local struct in
  `src/**/*.c` with a field at +0xA4 (15 views), name greps `unkA6|unkA7|unkAA` and
  raw-offset greps over `src/`; the other views (idle actor, type-35, trigger/emitter
  blocks) are different entities, and `gDrawInGameHud.c`'s Player pads +0xA5..+0xAD.
  Proven by `CameraWordsOfCommand061RestartTheAddressedPlayersBlockedViewCount` (see
  Implementation).
- Not wired, recorded: the same command also writes `+0xA4 = arg` and `+0xAE = 900`
  (`gDispatchQueuedPlayerCommands.c:90,94`), and those two bytes are the chase camera's preset
  byte (`state = info->state`, `gUpdateChaseCamera.c:249`, which selects `D_8009AEC4[state]`) and
  its preset cooldown (`gUpdateChaseCamera.c:340-351`; spawn stores 0 and 900,
  `gResetActorAndPlaceView.c:244,252`). The port keeps the label index and the 900-tick label
  timer in `LevelScene.HudLabelState` and leaves the camera preset and cooldown alone, so a
  capture does not move the camera preset through the aliased byte. Out of this round's brief
  (current/next/timer only); the visible effect needs the playtest below.
- Resolved (468e7e8): the countdown stores the retail word `s16((u16)ticks - elapsed)`
  (`LevelScene.UpdateHudLabel`; `gUpdateChaseCamera.c:341-350`: s16 gate, (u16) minuend,
  16-bit store), and the HUD keeps the s16 read (`gDrawInGameHud.c:12,204`;
  `HudDraw.ValueAe > 0` on the s16-range word).
  `HudLiveFeedTests.OvershootingFrameDeltaStoresTheRetailLabelWordAndHidesTheLabel` drives
  one 70000-tick delta over the remaining 900 through `AdvanceSoloFrame` and asserts the
  stored word 0xF214 (s16 -3564), the hidden label raster and the closed gate; it fails
  with the plain-int line restored byte-identically (Expected -3564 / Actual -69100;
  sha256-verified restore, rebuilt between mutant and restore).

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