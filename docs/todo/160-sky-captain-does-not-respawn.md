## Problem

In Precinct Assault the Sky Captain apparently does not come back after the player destroys him.
In retail his drone respawns after a countdown and continues the match.

## Evidence

- Playtest by Kai, 2026-12-06, at PR #53 head `a79339b811e1ca3f8bd1e118754683cb9d93f4d2`
  (merged as `e7bfee7`). Mode: Precinct Assault, map not recorded. Kai's wording is tentative
  ("I think"), and how long he waited after the kill was not recorded.
- Retail: `gHandleStrategicDroneMessage` (`func_800357C0`,
  `future-cop-lapd-ps1/src/game/gameplay-ai/gHandleStrategicDroneMessage.c:142-160`). Message 4
  while `unkFA == 5` subtracts the frame delta from `unk100`; once the s16 result is no longer
  positive it calls `gRearmDroneWander` (`func_80035698`), which restores health and home position
  and sets session `+0xE0 = 9`.
- Port: `SkyCaptainSystem.HandleDroneMessage` / `StepDeadDrone` / `RearmDrone`
  (`src/FutureCop.View/LevelSceneSkyCaptain.cs:612-705`). Message 4 comes from
  `EntityWorld.ProcessDeferredUpdate` (`src/FutureCop.Game/EntityLifecycle.cs:629`) only while
  `Health < 0` (`8004CE04.c:59-60`), called from `AdvanceCore` (`LevelSceneSkyCaptain.cs:581-585`).
- Unit tests cover the handler in isolation: `SkyCaptainDroneTests.Handler_Message4WhileState5_*`
  and `Rearm_RestoresBlockAndHeading_ExactCOrder`. They set `FA = 5` and the timer themselves.
  No scene test destroys the live Sky Captain with player fire and waits for the respawn.
  The death chain from damage to tumble to `FA == 5` to the countdown is therefore unproven on the
  production path (cause unverified).
- Leads (unverified): PR #53 unified hover health with `+0x1C` (`CsacUnitSpawner.cs:241-249`;
  review note on the dive-impact restore at `HoverEnemyTick.cs:175`). Also check whether the
  tumble ever reaches `FA == 5`, whether health stays negative until the countdown expires, and
  whether the timer `+0x100` is set when the drone goes down.

## Task

1. Reproduce on the production path: load a PA mission, damage the live Sky Captain to death
   through the scene's weapon or damage path, then advance frames. Record `FA`, `F100`, health
   and whether message 4 reaches `HandleDroneMessage` each frame.
2. Map the break to the C (`gHandleStrategicDroneMessage.c`, `gHandleTumblingFlyer` / the hover
   death tumble, `gProcessDeferredEntityUpdates`) and fix it at that site.

## Acceptance

- A scene regression test destroys the live Sky Captain through the production damage path.
  After the retail countdown it asserts that he is re-armed (health = max, home position,
  `SessionE0 == 9`) and targetable/drawn again. The test fails when the fix is reverted.
- If the respawn already works in the port, the test proves it and the todo closes with that
  evidence and a note on what Kai saw.
- Full retail suite green; a playtest confirms the Sky Captain returns.

Related: 106 (Sky Captain P2 credits, not a defect).
