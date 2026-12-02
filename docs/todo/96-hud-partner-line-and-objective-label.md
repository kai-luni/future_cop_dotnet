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

- The two players requirement makes this dependent on the split-screen frame
  (entry `100`); the label half works in solo once command `0x61` is handled.
- `PlayerCommandArmsLabelThroughMenuHudAndExpires` checks live command routing,
  raster output, and expiry after 900 retail clock ticks (+0xAE is decremented by the
  elapsed delta in `gUpdateChaseCamera`). Removing the timer feed makes it fail.
- `AttachedPartnerReachesMenuHudAndHonoursDeadZone` reaches the HUD through the menu
  with a second body registered in the scene and fails if the partner feed is cut.
  It does not prove “with two players active” through the production split-screen
  frame; that part of the first acceptance line still requires todo `100`.
