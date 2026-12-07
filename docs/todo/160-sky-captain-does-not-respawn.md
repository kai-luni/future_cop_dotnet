## Problem

In Precinct Assault the Sky Captain apparently does not come back properly after the player
destroys him. In retail his drone re-arms after a countdown and continues the match.

## Evidence

- Playtest by Kai, 2026-12-06, at PR #53 head `a79339b811e1ca3f8bd1e118754683cb9d93f4d2`
  (merged as `e7bfee7`). Mode: Precinct Assault, map not recorded. Kai's wording is tentative
  ("I think"), and how long he waited after the kill was not recorded.
- Retail: `gHandleStrategicDroneMessage` (`func_800357C0`, `gHandleStrategicDroneMessage.c:142-160`).
  Message 4 while `unkFA == 5` counts `unk100` down. When the countdown finishes, it calls
  `gRearmDroneWander` (`func_80035698`).
- The death chain works in the port. In round 2026-12-07, AGY (`~/git/fc-160-agy`, untracked
  diagnostic `tests/FutureCop.Assets.Tests/SkyCaptainRespawnSceneTests.cs`, run timed out at
  900 s, nothing committed) killed the live drone on CONFT through the scene path:
  - f=1: tumble starts, `FA 1→3`.
  - f=54: ground impact, `FA 3→5`, `F1C = -1`, `F100 = 1500`, hidden.
  - Countdown: `F100` drops by 5 per frame.
  - f=353: re-arm, `FA 5→4`, `F1C = 750`, visible, home position.

  The wait is about 300 frames (about 10 s). If Kai did not wait that long, that alone could
  explain the report.
- One real divergence remains in the production re-arm. C `gRearmDroneWander.c:139` calls
  `gSetDroneAttackTarget(self, 0)` (`func_80033608`). Lines `:142-143` set `ai+0x1A = 0`, then call
  `gUpdateDroneStrategicPosition(self)` (`func_800330E8`). Production
  `SkyCaptainSystem.RearmDrone` (`src/FutureCop.View/LevelSceneSkyCaptain.cs:679-705`) sets
  `ai.Mode = 0` (`:692`) but makes neither call. As a result, the re-armed drone keeps its
  pre-death attack target (`B8Ref`, written at `:878`) and its stale strategic position `+0xDC`.
  AGY's trace notes that the next strategy tick re-evaluates that stale target.
- A correct copy, `StrategicDroneHandler.RearmDroneWander`
  (`src/FutureCop.Game/StrategicDrone.cs:181-197`, calls at `:195/:197`), is test-only:
  `git grep 'StrategicDroneHandler\.' -- src tools` is empty, and all 21 references are in
  `SkyCaptainDroneTests.cs`. `Rearm_RestoresBlockAndHeading_ExactCOrder` therefore covers the
  dead copy, not the production re-arm.

## Task

1. Make the production re-arm follow `gRearmDroneWander.c:121-161` in C order, through one
   implementation. Prefer the existing handler; do not leave a second copy. Implement the two
   missing calls with the scene world's `SetDroneAttackTarget` and `UpdateStrategicPosition`
   (`LevelSceneSkyCaptain.cs:731,863`).
2. Build the scene regression from AGY's diagnostic. Kill the drone through the production damage
   path and run past the countdown.

## Acceptance

- In a scene test on a PA mission, after the retail countdown:
  - The drone is re-armed: health = max, home position, `FA` = `ai+0x1D`, and `SessionE0 == 9`.
  - `B8Ref` is cleared.
  - `+0xDC` equals `DroneStrategicPosition.Update` for mode 0.
  - Within the next N frames he leaves home and engages again.

  The test fails if either restored call is removed.
- The handler tests cover the production path, or no dead duplicate remains.
- Full retail suite is green. In a playtest, Kai waits at least about 10 s after the kill and
  sees the Sky Captain return and fight.

Related: 106 (Sky Captain P2 credits, not a defect), 159 (shared `D_8009FA94` store).
