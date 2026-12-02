# Precinct Assault: some gun turrets are not built

## Goal

Make Precinct Assault playable in 1-player mode with the Sky Captain. This task is checked in exactly that mode.

## Problem

Some gun turrets are not standing; only grey remains are visible. The grey remains may be correct (e.g. destroyed or not yet erected state). The turrets must however exist at the start of the game and be reliably (re)built after some time.

## Evidence

Observation by Kai during the playtest of PR #22 (Precinct Assault, 1 player, Sky Captain). Affected turrets and positions have not been recorded yet; neither the cause nor the deviation from the PS1 original is proven. Related: Todo 24 (turrets too low).

Playtest after PR #45 (2026-12-01, head `6e2ab3d`, Precinct Assault, 1 player): "es gibt noch andere
geschuetze auf der map (precinct assault), die sehen irgendwie komisch aus und koennen nicht
aktiviert werden". So the grey/odd-looking turrets still exist after the early-spawn fix of Todo 112
(the first type-8 turret now appears on the retail tick) and they additionally cannot be activated at
all. Not yet recorded: which map, which turret positions, whether "activate" means the purchase /
arm action or the built state, and whether these turrets are the same family as the ones Todo 112
made appear early. The activation half of that report is tracked separately as Todo 120.

## Task

Compare the initial state and the build/rebuild logic of the turrets in the port with the PS1 original; clarify what the grey remains represent. Fix only proven deviations.

## Parity audit

- **.NET vs PS1 — destroyed-state deviation; unidentified startup report.** `gHandleLinkedPropEntity.c` message 4 keeps the separate type-11 base and sets its bit 8. `gRecordSpawnedUnitRetirement.c:120-126` releases the slot; `gUpdateRegisteredSpawners.c:62-75` evaluates the next spawn. The port also decrements the spawn count (`CsacUnitSpawner.cs:1030-1042`), so “no rebuild machinery” is too broad. It stops drawing the base with the gun (`LevelScene.cs:2590-2601`). The presence and cause of the originally reported grey positions at startup are not established by this difference.
- **Resolution.** Map each reported location to a retail record and compare the first spawn tick, base variant/flags and slot timer through death and replacement. Model the base lifecycle separately from the gun where retail does, and reuse the real slot/script timing rather than adding an unconditional rebuild timer. Share the destroyed-state work with Todo 68; leave activation diagnosis to Todo 120.
- **Reuse.** `leaf_scene_harness.c` (`80061020`) for retirement counters, `spawner_path_harness.c` and `csac-spawner.vectors` for slot timing, and `TurretDamageTests.PlayerProjectileHittingStandingTurretBaseDamagesTheTurret` as the entry point.
- **New tests.** Start a real CONFT frame sequence, damage the gun below zero, then assert deferred death, retained flagged base, released slot, no early spawn and exactly one replacement on the retail tick. Compare rendered frames of the same location in the standing and destroyed states; a draw counter alone cannot explain the reported grey geometry.

## Acceptance

- At the start of the game all turrets that stand in the original are standing.
- A turret in the grey state is rebuilt after the time proven in the original.
- A regression test covers initial state and rebuild and fails without the fix.
