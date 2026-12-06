## Problem

Two HUD pieces that retail shows are never emitted: the partner bearing line on the
radar in split screen, and the objective/capture label that tells the player what just
happened for 900 frames.

## Evidence

- Retail: partner line in `gDrawRadarMarkers.c:114-123` (only when two players are active
  and the session word `unk5C` is zero, with the dead zone from
  `gCheckRadarTargetBearing.c:41-59`); objective label in `gDrawInGameHud.c:217-223`,
  drawn from `D_8009F348[player + 0xA4]` while `player + 0xAE > 0`, written by player
  command `0x61` with `unkAE = 900` (`gDispatchQueuedPlayerCommands.c:89-95`).
- Port: the drawing of the partner line exists (`RadarMarkers.cs:647-654`) but
  `InGameHud.Markers` (`InGameHud.cs:196-201`) never passes `otherPlayer`, so only a pure
  test (`RadarMarkerTests.cs:282-283`) exercises it.
- The label path is dead end to end: `HudDraw.DrawLabel` (`HudDraw.cs:247-256`) needs
  `ValueA4`/`ValueAe`, and `git grep -n "ValueA4\|ValueAe" -- tools src` outside the
  drawing code is empty - nothing writes them, and player command `0x61` has no handler.

## Task

1. Pass the second player's entity into `Markers(...)` from the live host.
2. Implement player command `0x61`: write the label index to `+0xA4` and start the 900
   frame timer at `+0xAE`.

## Parity audit

- **.NET vs PS1 — label delivered, partner feed delivered for an attached body only.** `MenuFlow.cs:570-588` reads both feeds; `LevelScene.cs:666-704` owns timer/partner state. Retail draws the label at `gDrawInGameHud.c:203-208` and the partner line at `gDrawRadarMarkers.c:114-123`. The 900 duration is retail clock ticks, not rendered frames.
- **Resolution.** Keep the solo label path; finish real two-player creation and per-side HUD state with Todo 100. Check the `unk5C` gate and dead zone for both viewports; do not declare split screen playable based on manual attachment.
- **Reuse.** The `8005A9C4` cases in `leaf_scene_harness.c` and `hud-radar.vectors` give line/side packets. Keep `HudLiveFeedTests.PlayerCommandArmsLabelThroughMenuHudAndExpires` and `AttachedPartnerReachesMenuHudAndHonoursDeadZone`.
- **New tests.** After selecting split screen in the host, step both players across the dead zone and inspect each viewport. Route `0x61` to only one player and check that player's raster label and expiry without borrowing P1 state.

## Acceptance

- With two players active the partner bearing line appears and disappears inside the
  dead zone; the objective label renders for 900 frames after the command.
- Regression test fails when either feed is removed; full retail suite green.

## Open

- Viewport gap: the port has one view. `MenuFlow.BuildHud(side)` now assembles the HUD block of
  player slot 1 as well (radar reference and +0xC1 of the second player, partner = the first
  player, the second player's label words), and the tests paint it through `InGameHud.Paint`
  into a scratch buffer. No second viewport, chase camera or window blit draws that block yet
  (todo 100); `RenderScene` still paints player 0's HUD only.
- Mode gap: retail draws the partner line only while `gGameSession->unk5C == 0`
  (`gDrawRadarMarkers.c:114`). The port's only two-player entry is Precinct Assault, whose
  frontend stores `split = 1` at +0x5C (`gSelectPrecinctAssault2P.c:52`; the port's
  `PrecinctAssaultFrontEnd` does the same and `LevelScene.ScoreSession` reports `Mode = 1`), so
  the live two-player frame hides the line exactly like retail. The retail session that shows it
  is Crime War 2P (`gSelectCrimeWar2P.c:53-54`: `players = 2`, `split = 0`), a mode the port's
  menu does not offer. Until that entry exists, "appears with two players active" is proven at
  the HUD-assembly and raster level with the +0x5C word set to 0, not in a live host session.
- The second player's HUD block has no weapon slots and no gauge state (P2 has no ported weapon
  slots, todo 100); those words keep the base block's values.
- `PlayerCommandArmsLabelThroughMenuHudAndExpires` checks live command routing,
  raster output, and expiry after 900 retail clock ticks (+0xAE is decremented by the
  elapsed delta in `gUpdateChaseCamera`). Removing the timer feed makes it fail.
- `AttachedPartnerReachesMenuHudAndHonoursDeadZone` reaches the HUD through the menu
  with a second body registered in the scene and fails if the partner feed is cut.
- Command `0x61` also writes `+0xA7 = 1`, `+0xA6 = 1` and `+0xAA = 0` (`800585B8.c:91-93`).
  The port writes only `+0xA4` and `+0xAE`; no reader of those three words was found in the
  matched C for the player control block, so their meaning is unknown and they are not ported.
- The retail countdown truncates to 16 bits (`(u16)cooldown - elapsed`,
  `gUpdateChaseCamera.c:341-350`); the port keeps a plain `int`. When one delta overshoots the
  remaining timer, retail stores the wrapped value and the HUD reads the word as `s16`
  (`gDrawInGameHud.c:12,204`), so both hide the label; the stored words differ only in that case.

## Status (task/1205c-96)

IN_PROGRESS - both task items are delivered for both player slots and verified through the
production two-player entry (todo 100); the first acceptance line stays open on the viewport
and mode gaps above.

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
  Full retail suite: 4245 passed, 0 failed, 0 skipped.
