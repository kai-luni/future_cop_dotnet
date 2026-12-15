## Problem

After the Sky Captain is destroyed it does not come back in Precinct Assault. Kai's playtest of
package 1216 (PR #72), 2026-12-15: "sky captain doesnt come back after death".

Retail brings the strategic drone back: death sets the body state `+0xFA` to 5, each frame's
negative health sends message 4, the corpse timer `+0x100` counts down by the frame delta and
`gRearmDroneWander` (func_80035698) restores health, home position and heading and puts `+0xFA`
back to the spawn's initial state (`+0x134->+0x1D`, `:156`; transient 4 at `:136`). The port has
that path, so the report points at the delivery or the timer running dry.

## Evidence

- Report above. Which weapon/model killed the drone, how the drone died (tumble then ground impact
  or a direct retire), how long Kai waited for its return and whether the HUD still showed the
  Captain are not recorded yet.
- C chain: the drone body is a HoverEnemy of type 0x25 (`gInitStrategicDrone.c`); message 4 of
  a live body reaches `gHandleTumblingFlyer` (80032F3C.c:74-99), a dead body (`+0xFA == 5`) is
  counted by `func_800357C0` case 4 (`800357C0.c:148-161`): `+0x100 -= gFrameDelta`, and when the
  s16 result is not positive `gRearmDroneWander` (`gRearmDroneWander.c:128-161`) re-arms the
  drone: health `+0x1C = +0x1E`, state `+0xFA` back to the spawn's initial state (`+0x134->+0x1D`,
  `:156`; transient 4 at `:136`), home `+0xD0` to `+0x50`, new random heading,
  `D_8009FA94->unkE0 = 9`. The per-frame message 4 driver is `gProcessDeferredEntityUpdates`
  (`8004CE04.c:49-66`) for every active table entry with runtime id > 0 and health < 0.
- Port: `SkyCaptainSystem.AdvanceCore` (`LevelSceneSkyCaptain.cs:608-632`) pulls `Target.Health`
  into the body, ticks the drone only while `FA != 5`, writes the tick result back to `Target.Health`
  (`:620`) and then calls `world.ProcessDeferredUpdate(deferred)` (`:626-630`) - the dead body's
  message 4 only arrives through that deferred call because the drone is not in
  `EntityWorld.Units`. `HandleDroneMessage` case 4 when `body.FA == 5` calls
  `StepDeadDrone(Drone!, _frameDelta)` (`:666-669`, `:711-718`), which subtracts `_frameDelta` from
  `Body.F100` and calls `RearmDrone` (`:726-735`) -> `StrategicDroneHandler.RearmDroneWander`
  (`StrategicDrone.cs:181-194`). `FA = 5` is set in `HoverEnemyTick.cs:184`; `Visible` is
  `FA != 5` (`LevelSceneSkyCaptain.cs:227`).
- Leads, none proven: whether the deferred call reaches the dead target every frame with a
  non-zero `_frameDelta`; whether `Target.Health` stays negative after the death frame (the
  deferred call at `:629` reads the value written at `:620`; the death tick sets `+0x1C` to -1 in
  `HoverEnemyTick.cs`); whether the rearm is reached at all and, once re-armed, the drone is
  visible/active again and the tick runs; whether the capture/hover path (`field.Touch` of a
  type-0x25 candidate, `LevelSceneSkyCaptain.cs:574-586`) or the 2P path removes the target.

## Task

1. Reproduce in the port with a retail PA/CONFT run (or the existing drone tests plus a scratch
   probe through the real frame path): kill the Sky Captain and step the frames until the corpse
   timer would expire in retail; record `FA`, `F100`, `Target.Health`, the deferred deliveries and
   whether `RearmDrone` runs.
2. Compare against the C chain above (message 4 delivery, countdown sign, rearm state and
   visibility) and fix the proven divergence on the production path.
3. Add a production-path regression that kills the drone through the real damage path and drives
   it back to visible with the tick running; mutation-proof it.

## Acceptance

- The frame-by-frame trace of the kill and the rearm is recorded with the C lines it matches.
- A proven divergence is fixed on the production path; removing the fix turns the new regression
  red and restoring the file byte-identically and rebuilding returns the full retail suite green.
- If the port already matches retail (the drone does return in a default run and the report came
  from a run where a second condition kept it dead), that condition is named with C evidence.
- The full retail Assets and Gpu suites pass.
