# Precinct Assault: element for capturing the bases is missing

## Goal

Make Precinct Assault playable in 1-player mode with the Sky Captain. This task is checked in exactly that mode.

## Problem

In the capturable bases an element is presumably missing that the player triggers to capture the base.

## Evidence

Assessment by Kai during the playtest of PR #22 (Precinct Assault, 1 player, Sky Captain). Not yet proven whether such an object exists in the original and which one it is.

Confirmed again in Kai's playtest report during the review of batch PR #27 (Precinct Assault, 1 player, build before that batch): a base still cannot be captured, and the activating element is still not visible.

The visible retail markers are type-11 Cact meshes, not the trigger-volume outlines. In CONFT, records 10/11 (Cobj 40/41) mark the home-base aircraft/tank purchases, and records 147/168/190/212 (Cobj 29) mark the neutral outpost claims. PS1 `gLoadActorChunk.c:145-164` creates the Cact actors immediately; `gInitType11Entity.c:148-180` positions them on the selected ground surface. The port now renders these static signs; this does not verify the capture mechanic.

### Player input and retail CONFT records

- The free combat-objective capture is separate from the paid pad. The Cact type-11 sign (147, Cobj 29) marks the paid claim trigger: Cact 152 is a type-0x0E attachment with RPNS slot 0 at offset 327. In solo frames it still charges 30 points without L1, advances the P1 helipad total once, and enables the tank/aircraft pads 150/151.
- The combat objective is a Csac type-0x24 entity. CONFT records 113 and 119 have Cobj 31/32, initial team 0, claimant teams 1/2, reach word `0x400`, flags `0x00110148`, and slot-2 script offset 1595. Record 41 shares these parameters. CONFT's P1 is Cact record 12, type 1, team 1.
- In the solo loop, `gRunSoloSessionFrame.c:177-194` updates the player before the collision pass. A pair query dispatches message 10 (`gProcessCellCollisionPairs.c:48-52`); the type-0x24 handler calls `gTryCaptureObjective` (`gHandleLinkedPropEntity.c:141-144`). Its lines 137-152 first require an open objective and matching team. A player (type 1), or the player linked by a type-0x12 carrier, must match a player-table ID with control word `+0x40 == 0`. Types 5 and 0x25 do not use this input gate. Distance is tested separately, using the player model radius (`gTryCaptureObjective.c:153-195`).
- `gResetActorAndPlaceView.c:237,261-262` initializes the special action mask at `+0x3C` to translated L1 (`0x02000000`) and its `+0x40` phase to idle (2). `gUpdatePlayerEntity.c:256-259,289-292` translates and updates the player before `gWeaponSlotInput.c:55-65` decodes the masked word, unless controls are locked. `gDecodeButtonEdge.c:43-55` makes a down frame from idle a press (0); any further down frame is held (3). Up from held gives released (1), so pressing again immediately from released is **not** a new press. The up frame after released restores idle. Sampling is per player frame, even with no locomotion substep.
- Capture latches ownership before scoring and conditionally running the objective's RPNS (`gTryCaptureObjective.c:197-239`). CONFT 113's script at 1595 (`BF 83 1E 00`) stores 63 in pointer-bank word 3. The solo-frame regression observes score 1 and script value 63 on the one callback for claimant 12; idle proximity and held-before-entry leave the objective neutral.

## Task

Determine from the PS1 original and the retail map data how a base is captured and which object is provided for it. If it is missing in the port, add loading, rendering and triggering faithful to the original.

## Acceptance

- Mechanic and object are documented with a C reference (`file.c:line`) and retail data.
- In the port the object is visible in the bases and capture works as in the original.
- A test on the real game path covers the capture and fails without the change.
