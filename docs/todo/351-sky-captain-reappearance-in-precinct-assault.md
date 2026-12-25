## Problem

Kai (playtest, 2026-12-24): does the Sky Captain ever come back in Precinct Assault? He saw the
captain destroyed once and then no second one; retail behaviour is not established yet.

## Evidence

- Port: `src/FutureCop.View/LevelSceneSkyCaptain.cs:720-793` — after death the dead body runs
  `StepDeadDrone` (message 4 of the corpse: subtract the frame delta from +0x100), then calls
  `RearmDrone()` -> `StrategicDroneHandler.RearmDroneWander`, whose comment says it restores
  health to the spawn maximum and the AI state. `:233` notes the dead state 5 hides the drone;
  `:1276` puts the grounded corpse out of the pair pass until rearm.
- Retail: `src/game/gameplay-ai/gHandleStrategicDroneMessage.c:100-101,109` — message 4 acts
  only while `unkFA == 5` and re-arms wandering when the +0x100 timer expires; message 2
  (`gInitStrategicDrone`, `func_800331CC`) is the spawn path; `gRearmDroneWander.c:128-161` is
  the rearm. Entity type 37 (0x25) is dispatched from the table at `func_8002AE54`.
- Not yet pinned: whether the rearm condition (`unkFA == 5`) is reached on shipped Precinct
  Assault maps, how long the corpse timer is in the port (it is derived from `func_80019668()`
  in `gInitStrategicDrone.c:198`), and whether retail visibly re-spawns the captain within a
  normal Precinct Assault match.

## Task

Settle the question by measurement, not opinion: trace the death -> corpse timer -> rearm path on
a shipped Precinct Assault map through the production session, and compare the port's timer and
`unkFA` gate with the C. If the captain is meant to return and the port skips it, port the missing
arm with C citations; if retail also leaves it away for good, record the negative with the cited
lines and the measured state.

## Acceptance

- A measured answer naming `file:line` for the gate and timer in both trees, plus the observed
  state in the production path (captain returns / stays dead) with the numbers.
- If a fix is needed: a production-path regression test with mutation proof (arm disabled -> RED,
  restored byte-identically -> GREEN, rebuilt).
- Kai's gameplay check: state clearly whether the captain returns in a normal Precinct Assault
  match, matching retail.
