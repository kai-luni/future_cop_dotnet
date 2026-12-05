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
- Command `0x61` also writes `+0xA7 = 1`, `+0xA6 = 1` and `+0xAA = 0` (`800585B8.c:91-93`).
  The port writes only `+0xA4` and `+0xAE`; no reader of those three words was found in the
  matched C for the player control block, so their meaning is unknown and they are not ported.
- The retail countdown truncates to 16 bits (`(u16)cooldown - elapsed`,
  `gUpdateChaseCamera.c:341-350`); the port keeps a plain `int`. The two differ only when one
  elapsed delta exceeds the remaining timer by more than 0x8000, which a frame delta does not.

## Status (task/1205b-96)

IN_PROGRESS — both task items were already delivered at `812a204` and were verified again on
`task/1205b-96` without code changes; the “two players active” half of the first acceptance
line is still open on todo `100`.

- Partner feed: `LevelScene.HudPartner(side)` returns the other registered player body
  (`_secondPlayer` for side 0, `_walker` for side 1; the `D_8009FA58[1 - idx]` pick of
  `gDrawRadarMarkers.c:119`), `MenuFlow.BuildHud` stores it in `HudGameBlock.Partner`, and
  `InGameHud.Markers` hands it to `RadarMarkers.DrawRadarMarkers`, gated by
  `playerCount >= 2 && sessionMode == 0` (`RadarMarkers.cs:845`, `gDrawRadarMarkers.c:114`).
- Label feed: RPNS op 56 routes command `0x61` addressed to the player's record id into the
  player's four command slots (`LevelScene.cs:563`; dispatch type 1 accepts every kind).
  `LevelScene.UpdateHudLabel` stores the argument as the label index and 900 as the timer,
  then subtracts the frame's elapsed ticks while the timer is positive
  (`LevelScene.cs:694-715`; `gDispatchQueuedPlayerCommands.c:89-95`,
  `gUpdateChaseCamera.c:341-350`). The draw is at `gDrawInGameHud.c:203-209`.
- Mutation check on `task/1205b-96`: passing `null` instead of `game.Partner` fails
  `AttachedPartnerReachesMenuHudAndHonoursDeadZone`; skipping kind `0x61`, or dropping the
  timer subtraction, each fails `PlayerCommandArmsLabelThroughMenuHudAndExpires`.
