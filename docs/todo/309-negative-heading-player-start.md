## Problem

Two-player Crime War cannot enter four shipped missions from the menu: M3A, OV,
M1A1 and M4A1. The first player has a negative spawn heading, and the port
rejects it before the second player is created. Two-player Precinct Assault HK
fails at the same first-player gate. This is a load-time port divergence, not a
claim that the complete missions or a retail playthrough have been verified.

## Evidence

- At package base `80d974194737fe251f2778e1af804f1bf99079d3`, a temporary
  Retail-required probe selected each row via `MenuFlow`, unlocked all through
  `FrontEndListFlag`, confirmed both setup and loadout players, and inspected
  `Scene`/`Level` or the actual error writer. Crime War starts: M2C, M3B, UN,
  LAX1. It stays in Loadout with `Level == null` and `Cannot load mission ...:
  Actor <id> has no supported WALK spawn record` for M3A (18), OV (19), M1A1
  (1), M4A1 (288); PA/HK likewise fails for actor 12. The four Crime War
  successes now have a persistent `MenuFlowTests` production-path test with
  both player bodies; the temporary diagnostic probe was removed. HK is a
  Precinct Assault comparison, not a ninth Crime War row.
- The disc's class-1 `TCAt` records followed by matching `LSRa` records have
  signed little-endian headings at file offsets below. Offsets are archive byte
  offsets; both IDs and values were read from the actual extracted disc, not
  constructed fixtures:

  | Mission | actor ID: heading offset = signed value (player 1; player 2) |
  | --- | --- |
  | CW/M2C.MIS | 11: 0x1d255c = 3072; 432: 0x1d67f8 = 3072 |
  | CW/M3A.MIS | 18: 0x1ae950 = -4096; 346: 0x1b4368 = -4096 |
  | CW/M3B.MIS | 18: 0x1e1100 = 2048; 211: 0x1e7454 = 2048 |
  | CW/OV.MIS | 19: 0x1e43a0 = -1024; 52: 0x1e4464 = -1024 |
  | CW/M1A1.MIS | 1: 0x1c760c = -3072; 303: 0x1ca6fc = -3072 |
  | CW/UN.MIS | 2: 0x1bc248 = 1536; 53: 0x1bc308 = 1536 |
  | CW/LAX1.MIS | 28: 0x1c0d9c = 0; 154: 0x1c0f00 = 0 |
  | CW/M4A1.MIS | 288: 0x1e4b04 = -2048; 1: 0x1e6aa8 = -2048 |
  | PA/HK.MIS | 12: 0x1ab360 = -3072; 16: 0x1ab448 = -1024 |

- Port `MisFile.cs:43-77` reads the signed halfword at record +0x24;
  `MenuFlow.cs:818-861` calls `EnableMechMovement` before
  `EnableSecondPlayer`, catches the error and remains in Loadout.
  `LevelScene.cs:447-456,3103-3144` calls `MechSpawn.CreateWalker` for each
  player, and `MechSpawn.cs:13-16` rejects all negative headings.
- Retail `gLoadActorChunk.c:88-167` resolves actor data and dispatches creation;
  `gHandlePlayerEntityMsg.c:70-127` message 2 calls `gInitPlayerUnit`.
  `gInitPlayerUnit.c:148-251` registers the player, calls
  `gResetActorAndPlaceView` and later resets compound animation.
  `gResetActorAndPlaceView.c:209-219` negates negative heading and sets state
  +0xAD/+0x2FD to 1 instead of rejecting it; nonnegative values select 0.
  `gResetCompoundEntityAnimation.c:127-142` chooses clip 0xD and morph state
  0x10000 for state +0xAD == 1, versus clip 0 and 0 for 0. The C supports
  this negative-heading initialization; no retail device execution was done.
  Retail `gRunScreenModule.c:65-92` and `gRunGameFrameLoop.c:126-134` cover
  player-count geometry and frame dispatch, not menu handoff resets.

## Task

Trace the complete original negative-heading spawn/form initialization and
implement it for both player slots through the existing shared player spawn
and frame transport, without forcing WALK or changing the shipped records.
The later HK/Precinct Assault sibling must reuse that same shared player
initialization and two-player frame transport rather than a separate HK fix.
Trace animation, transform bounds, placement and initial controls from retail;
this census does not prescribe an incomplete implementation.

## Acceptance

- Through the actual two-player Crime War menu/loadout path, M3A, OV, M1A1 and
  M4A1 each reach Scene with both player records and C-matching initial form,
  heading, animation and placement. Also exercise HK through the actual
  two-player Precinct Assault path with both of its negative-heading records.
- Preserve M2C, M3B, UN and LAX1 start and existing WALK behavior; cover both
  slots and one subsequent real frame. Compare original C and disc fields,
  use a meaningful targeted regression mutation, and do not manufacture
  player state or accept a throw as a success.
- Kai's actual two-player playtest, full Retail suite and asset-free CI remain
  separate evidence; no such results are claimed here.

## Status

- **Producing symbols:**
  - `FutureCop.Game.Mech.MechSpawn.CreateWalker` and
    `FutureCop.Game.Mech.MechSpawn.ResetCompoundState`
    (`src/FutureCop.Game/Mech/MechSpawn.cs`): accepts negative spawn
    headings (`spawn.Heading < 0`), negates the stored 12-bit heading, sets
    `Form = 1` (`+0xAD`), `Request = 1` (`+0x2FD`), `Progress = 0x10000`
    (`+0xBC`), `LiftHeight = 0x1000` (`+0xF2`), starts clip `0xD` on
    `MechBody.Track` and clip `1` on `MechBody.CompanionTrack`, builds the
    basis via `MechWalker.BuildBasis`, and computes footprint/bounds/contact
    radius via `MechPlayer.MorphBounds(body, body.Progress)` while keeping
    nonnegative headings in WALK (`Form = 0`, clip `0`, `Progress = 0`,
    `LiftHeight = 0`).
  - `FutureCop.View.LevelScene.ResetWalkerForRespawn`
    (`src/FutureCop.View/LevelScene.cs`): delegates player 1 and player 2
    respawn resets to `MechSpawn.ResetCompoundState` with the actor's
    `Spawn.Heading` (matching `gRespawnPlayerEntity.c:146-176`).
  - `FutureCop.Assets.Tests.MenuFlowTests.CooperativeShippedMissionsWithSupportedSpawnsReachBothPlayers`
    and `FutureCop.Assets.Tests.MenuFlowTests.NegativeHeadingShippedMissionsStartBothPlayersInRetailHoverState`
    (`tests/FutureCop.Assets.Tests/MenuFlowTests.cs`): exercise `M2C`, `M3B`,
    `UN`, `LAX1`, `M3A`, `OV`, `M1A1`, `M4A1` through 2P Crime War and `HK`
    through 2P Precinct Assault, checking both player slots against disc
    `MisFile` records, initial form/heading/clips/lift/bounds, one split
    frame (`MenuFlow.Advance`), split rendering, and `PA/HK.MIS` respawn.
- **Measured filtered checks:**
  - `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~MenuFlowTests"` after `--no-incremental` build: `Failed: 0, Passed: 76, Skipped: 0, Total: 76` (`rc=0`).
  - Mutation reverting `MechSpawn.CreateWalker` to reject `spawn.Heading < 0`: `Failed: 1, Passed: 75, Skipped: 0, Total: 76` (`rc=1`, `NegativeHeadingShippedMissionsStartBothPlayersInRetailHoverState` stayed in `Loadout`).
  - `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~PlayerLifecycleDeathTests"`: `Failed: 0, Passed: 4, Skipped: 0, Total: 4` (`rc=0`).
- **Remaining open items / unverified scope:**
  - Full unfiltered Retail test suite (left to the integration lead), asset-free CI run, and Kai's two-player live playtest of `M3A`, `OV`, `M1A1`, `M4A1` and `PA/HK.MIS`.
  - `MisFile.ReadPlayerActors` does not read the preferred-slot byte (`tACT +0x27`), so `CW/M4A1.MIS` assigns player slots in archive order (`288`, `1`) rather than preferred slot (`1`, `0`), both carrying heading `-2048`.
