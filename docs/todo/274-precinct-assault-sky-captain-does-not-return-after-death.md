## Status

Settled against the C on `task/1217-274` (base `dd437d7`): **no divergence found, no production
change needed**. The port re-arms the Captain on the production frame path on all five Precinct
Assault maps (three deaths in a row each), and the corpse timer, the message-4 delivery gate and the
re-arm words match the C word for word (`gHandleStrategicDroneMessage.c:141-161`,
`gProcessDeferredEntityUpdates.c:54-63`, `gUpdateHoverEnemy.c:249-274`,
`gRearmDroneWander.c:128-161`). The trace, the C mapping, the measured dwell time and the mutation
proof are in `## Implementation`; what is still open is the report itself (which weapon, how long
Kai waited, where he was standing) - see `## Open`.

## Problem

After the Sky Captain is destroyed it does not come back in Precinct Assault. Kai's playtest of
package 1216 (PR #72), 2026-12-15: "sky captain doesnt come back after death".

Retail brings the strategic drone back: death sets the body state `+0xFA` to 5, each frame's
negative health sends message 4, the corpse timer `+0x100` counts down by the frame delta and
`gRearmDroneWander` (func_80035698) restores health, home position and heading and puts `+0xFA`
back to the spawn's initial state (`+0x134->+0x1D`, `:156`; transient 4 at `:136`). The port has
that path, so the report points at the delivery or the timer running dry.

## Evidence

- Report above. Which weapon/model killed the drone, how long Kai waited for its return and where he
  was standing are not recorded; the flight recorder below shows what the port does in every one of
  those cases.
- C chain: the drone body is a HoverEnemy of type 0x25 (`gInitStrategicDrone.c`); message 4 of a
  live body reaches `gHandleTumblingFlyer` (80032F3C.c:74-99), a dead body (`+0xFA == 5`) is counted
  by `func_800357C0` case 4 (`gHandleStrategicDroneMessage.c:148-161`): `+0x100 -= gFrameDelta`,
  and when the s16 result is not positive `gRearmDroneWander` (`gRearmDroneWander.c:128-161`)
  re-arms the drone: health `+0x1C = +0x1E`, state `+0xFA` back to the spawn's initial state
  (`+0x134->+0x1D`, `:156`; transient 4 at `:136`), home `+0xD0` to `+0x50`, new random heading,
  `D_8009FA94->unkE0 = 9`. The per-frame message 4 driver is `gProcessDeferredEntityUpdates`
  (`gProcessDeferredEntityUpdates.c:54-63`) for every active table entry with runtime id > 0 and
  health < 0.
- Port: `SkyCaptainSystem.AdvanceCore` (`LevelSceneSkyCaptain.cs:608-632`) pulls `Target.Health`
  into the body, ticks the drone only while `FA != 5`, writes the tick result back to
  `Target.Health` (`:620`) and then calls `world.ProcessDeferredUpdate(deferred)` (`:626-630`) -
  the dead body's message 4 only arrives through that deferred call because the drone is not in
  `EntityWorld.Units`. `HandleDroneMessage` case 4 when `body.FA == 5` calls
  `StepDeadDrone(Drone!, _frameDelta)` (`:666-669`, `:711-718`), which subtracts `_frameDelta` from
  `Body.F100` and calls `RearmDrone` (`:726-735`) -> `StrategicDroneHandler.RearmDroneWander`
  (`StrategicDrone.cs:181-194`). `FA = 5` is set in `HoverEnemyTick.cs:184`; `Visible` is
  `FA != 5` (`LevelSceneSkyCaptain.cs:227`).

## Implementation

### Frame-by-frame trace (CONFT.MIS, record 287, `scene.AdvanceSoloFrame(RetailClock.TicksPerFrame,
0, 0, default)`, lethal `DirectHit` through `SkyCaptainTarget.HandleMessage`, scratch probe deleted)

Record 287: `u38 = 1` (spawn `+0xFA`), `u39 = 0` (no placement bits), `u4C = 7680`, `u4E = 1280`,
health 1000, difficulty 4 -> `+0x1E = 750`, `+0x100 = +0xFE = (1280 * 75) >> 6 = 1500`.

| frame | `+0xFA` | `+0x100` | `Target.Health` | what the port did (C) |
| --- | --- | --- | --- | --- |
| spawn | 1 | 1500 | 750 | `gInitHoverEnemy` (`+0x100 = +0xFE`, `+0xFC/+0xFE` from `+0x4C/+0x4E`, gInitHoverEnemy.c:214-216) + `gInitStrategicDrone` (`ai+0x1D = +0xFA`, gInitStrategicDrone.c:200) |
| 0 (hit) | 1 | 1500 | -1 | lethal hit through `gApplyEntityBaseDamage` (gApplyEntityBaseDamage.c:101-103), `+0x1C = -1` |
| 1 | 3 | 1500 | -1 | deferred arm: `+0x1C < 0` -> message 4 (8004CE04.c:59-60) -> `gHandleStrategicDroneMessage` case 4 falls to `gHandleTumblingFlyer` case 4: `+0xFA = 3`, `+0xDC = +0x78` scaled by `+0xF4` (gHandleTumblingFlyer.c:84-90) |
| 2-45 | 3 | 1500 | -1 | `case 3` dive, `+0x100` untouched (gUpdateHoverEnemy.c:278-291) |
| 46 (impact) | 5 | 1495 | -1 | ground impact: `+0x1C = +0x1E` then `= -1`, `+0x24 \|= 0x35`, `+0x100 = (10-4)*150+600 = 1500`, then that same frame's message 4 subtracts `gFrameDelta = 5` (gUpdateHoverEnemy.c:249-274 + gHandleStrategicDroneMessage.c:148-158) |
| 47-344 | 5 | -5 per frame | -1 | one deferred message 4 per frame, no tick (`FA == 5` returns 0 at 800357C0.c:141-144) |
| 345 | 1 | 0 | 750 | s16 timer not positive -> `gRearmDroneWander`: `+0x1C = +0x1E`, `+0x50 = +0xD0`, `+0xFA = ai+0x1D = 1`, `unkE0 = 9` (80035698.c:128-161) |
| 346+ | 1 | 0 | 750 | message 6 ticks again, the body flies off its home cell |

Three deaths per map, measured relative to each hit: CONFT impact 46/45/45, re-arm 345/344/344;
JOKE (spawns `+0xFA = 4` because `u39 = 12` has bit 2) impact 53/49/54, re-arm 352/348/353; OVMP
impact 58/59/41, re-arm 357/358/340; SLIM impact 53/49/50, re-arm 352/348/349. `Visible` is true
and `Target.Health` back at 750 after every re-arm; JOKE/OVMP/SLIM re-arm into state 4 (descent)
and land into 0. HK is not measurable in the port: `EnableMechMovement` throws
`Actor 12 has no supported WALK spawn record` (pre-existing, unrelated to this todo).

### What bounds "does it come back", with the C lines

1. **Delivery needs a negative health word at the deferred pass** (`gProcessDeferredEntityUpdates.c:59`).
   The port's `AdvanceCore` writes `Target.Health = +0x1C` right before that call, so the corpse is
   always counted down while `+0xFA == 5`; the `+0x100` decrement is 5 ticks per frame
   (`_frameDelta` = the frame's `gFrameDelta`), never stale.
2. **The corpse timer is `(10 - difficulty) * 150 + 600`** (`gUpdateHoverEnemy.c:252-255`,
   `k = gGameSession[0x13]`), i.e. 600..2100 ticks = 2..7 s at 300 ticks/s - 300 frames at
   difficulty 4 - plus the 40..60 frames of dive, roughly 6 s of game time before the Captain is
   back.
3. **The re-armed body returns to its home cell, not to the fight**: `gRearmDroneWander.c:154`
   `self->unk50 = self->unkD0`, i.e. the spawn position of the record (CONFT record 287:
   `1470974, 15344, 853502`). A player who killed it at the other end of the map sees it reappear
   out of sight at its own base about six seconds later - the same in retail.
4. **A lethal hit inside the approach radius is healed away before the deferred pass**:
   `gUpdateStrategicDrone.c:143-168` runs `gResetDroneApproach` when `+0x1C < limit` (the halved
   `ai+0x1E`) and the planar octagonal distance to the strategic node is below `0x4000`, and
   `gResetDroneApproach.c:64-75` restores `+0x1C = +0x1E` and `+0xFA = 0`. Measured in the port
   (scratch probe): a lethal hit inside that radius leaves `Target.Health = -1` for exactly one
   frame, then the message-6 tick restores it to 750 and `+0xFA` stays 1 for 4000 frames - the drone
   does not die. This is retail's own rule, not a port deviation; it is the only state in which the
   port keeps a killed Captain alive.
5. The retail active table cannot drop the drone: CONFT/HK/JOKE/OVMP/SLIM type-0x25 records all
   carry flag word `0x92348`, bit 3 = `0x8` (`node->flags & 8`, gCullActiveEntitiesSolo.c:142), so
   `gProcessDeferredEntityUpdates` reaches it at any distance - the port's unconditional deferred
   arm matches.

### Mutation proof (production-path regressions, restored byte-identically)

`sha256 d966066c…` (`LevelSceneSkyCaptain.cs`) and `4186afdf…` (`StrategicDrone.cs`) before and after
every mutation, each rebuilt without `--no-build`:

- `StepDeadDrone`: drop the `RearmDrone()` call -> `SkyCaptainRearmSceneTests` 0/2, both red.
- `StepDeadDrone`: `if ((short)diff > 0)` -> `>= 0` (one frame early) -> 1/2 red,
  `Assert.Equal` expected 299, actual 300.
- `RearmDroneWander`: `o.FA = ai.InitialFA` -> `o.FA = 5` (the reported symptom: the re-arm runs but
  the body stays dead) -> the 34-test filter is 7 failed / 27 passed:
  `SkyCaptainRearmSceneTests` 2/2 red, `UnitHitAndDeathAnimationTests.APlayerBeamHitsTheSkyCaptain…`
  red, 4 `SkyCaptainDroneTests` red. Restored: 34/34 green.
- `if ((short)diff > 4)` is an equivalent mutation for this data (the timer lands on the same
  frame): no test change, reported for completeness.

## Task

1. Reproduce in the port with a retail PA/CONFT run (or the existing drone tests plus a scratch
   probe through the real frame path): kill the Sky Captain and step the frames until the corpse
   timer would expire in retail; record `FA`, `F100`, `Target.Health`, the deferred deliveries and
   whether `RearmDrone` runs. - done, see `## Implementation`.
2. Compare against the C chain above and fix the proven divergence on the production path. - no
   divergence; nothing to fix.
3. Add a production-path regression that kills the drone through the real damage path and drives it
   back to visible with the tick running; mutation-proof it. - already delivered by todo 160/182:
   `SkyCaptainRearmSceneTests.LethalHit_RetailCountdown_RearmsAtHome_And_TheDroneFliesAgain` and
   `UnitHitAndDeathAnimationTests.APlayerBeamHitsTheSkyCaptainAndItsDeathScriptRuns` (beam kill ->
   impact -> countdown -> re-arm -> visible -> damaged again); the mutation proof above shows both
   are live on the re-arm words.

## Acceptance

- The frame-by-frame trace of the kill and the rearm is recorded with the C lines it matches. -
  `## Implementation`.
- A proven divergence is fixed on the production path; removing the fix turns the new regression
  red. - no divergence exists; the existing production-path regressions are red under the
  re-arm mutations above and green on the delivered code.
- The full retail Assets and Gpu suites pass. - measured on this delivery head: Assets 5163/0/0
  (exit 0), Gpu 144/0/0 (exit 0), see the package report.

## Open

- The report itself: which weapon killed the Captain, how long Kai waited for its return and where
  he stood. On the delivered head the Captain is invisible for the dive plus
  `ceil(((10 - difficulty) * 150 + 600) / gFrameDelta)` frames (300 frames = 5 s at difficulty 4)
  and re-arms at its spawn cell (`gRearmDroneWander.c:154`). If his "doesn't come back" means it
  never reappeared at all, the run needs a flight recorder of `+0xFA`, `+0x100`,
  `Target.Health` and `MatchResult` (`AdvanceFrame` stops the level once the match result is set) to
  pin it.
- The port spawns exactly one type-0x25 body while every shipped PA map carries two to four records
  (CONFT 287/295/296/297, HK 64/31/46/66, JOKE 164/292, OVMP 98/116/117/120, SLIM 164/347/348/349),
  which retail builds as separate entities at load (`gLoadActorChunk`, func_8004D6D4). A single
  `SkyCaptainSystem` is outside this todo, but it does change how many Captains a player can meet.
- HK's own mission cannot be stepped in the port (`EnableMechMovement` throws
  `Actor 12 has no supported WALK spawn record`), so HK's Captain could not be exercised end to end.
