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

- **.NET vs PS1 — destroyed-state deviation; unidentified startup report.** `gHandleLinkedPropEntity.c` message 4 keeps the separate type-11 base and sets its bit 8. `gRecordSpawnedUnitRetirement.c:120-126` releases the slot; `gUpdateRegisteredSpawners.c:62-75` evaluates the next spawn. The port also decrements the spawn count (`CsacUnitSpawner.cs:1389-1404`), so “no rebuild machinery” is too broad. It stops drawing the base with the gun (`LevelScene.cs:3953-3966`). The presence and cause of the originally reported grey positions at startup are not established by this difference.
- **Resolution.** Map each reported location to a retail record and compare the first spawn tick, base variant/flags and slot timer through death and replacement. Model the base lifecycle separately from the gun where retail does, and reuse the real slot/script timing rather than adding an unconditional rebuild timer. Share the destroyed-state work with Todo 68; leave activation diagnosis to Todo 120.
- **Reuse.** `leaf_scene_harness.c` (`80061020`) for retirement counters, `spawner_path_harness.c` and `csac-spawner.vectors` for slot timing, and `TurretDamageTests.PlayerProjectileHittingStandingTurretBaseDamagesTheTurret` as the entry point.
- **New tests.** Start a real CONFT frame sequence, damage the gun below zero, then assert deferred death, retained flagged base, released slot, no early spawn and exactly one replacement on the retail tick. Compare rendered frames of the same location in the standing and destroyed states; a draw counter alone cannot explain the reported grey geometry.

## Acceptance

- At the start of the game all turrets that stand in the original are standing.
- A turret in the grey state is rebuilt after the time proven in the original.
- A regression test covers initial state and rebuild and fails without the fix.

## Status

Code acceptance met (`InitialSceneSpawnsTheSixteenRetailGunRecords`, `860bd6f`, pins the sixteen
retail gun records and the two positions the earlier count of 14 omitted;
`LethalPlayerFireRetiresGunAndShellAndRebuildsAfterThePausedTimer` and
`PurchaseTurretStaysGoneUntilTheRetailEnableCommandThenRebuilds` pin the retirement, the slot
release and the replacement on the timer wrap of `gUpdateRegisteredSpawners.c:70-75`; the first goes
red when record 14 is suppressed in the production `TrySpawn`, the latter two when the retirement
decrement of `gRecordSpawnedUnitRetirement` is removed); only Kai's personal playtest remains.

In the running game (`tools/FcMainMenu`, Precinct Assault, 1 player, Sky Captain):

- At mission start, drive past every turret emplacement of the base: each turret that stands in the
  PS1 original must stand here, base plus gun. A bare grey base is the destroyed state and must not
  be the initial state.
- Check `(605680, 761904)` and `(605680, 721456)` (CSAC records 14 and 23): both must carry a gun,
  not a base alone.
- Shoot one turret until base and gun disappear, then wait its authored respawn delay: it must come
  back standing at the same pose.
- For every grey or odd-looking object that stays inert, note map, position and whether it accepts
  fire: the two objects inspected near spawn so far are type-`0x24` outposts with their linked
  parts, not this todo's type-8 guns.

## Open

- `TurretLifecycleTests` covers CONFT record 21 from the real load actions and player fire to
  removal of the gun and base, release of the slot, and replacement at the authored pose. The
  record 85 test checks the paused slot and timer after explicit enable, not the purchase input.
- After a lethal hit the original synchronizes health to the linked base, so the deferred pass
  retires both. This path does not explain the grey objects reported at game start. Their map,
  positions, and matching original frame are still needed; do not infer a persistent base.
- A replay from the original CONFT loadout shows 16 standing guns at the first sampled live tick
  (8371), matching records 14, 18–23, 25–31, 36 and 38 in the port's first scene frame with guns.
  The original frame 8623 also contains all 16; the earlier count of 14 omitted retail gun IDs 81
  and 83 at `(605680, 761904)` and `(605680, 721456)` respectively (records 14 and 23).
  `InitialSceneSpawnsTheSixteenRetailGunRecords` pins the set and the two positions; suppressing
  record 14 in the production `TrySpawn` path in a scratch export fails the record-set assertion.
- The two inspected objects near spawn are Type `0x24` outposts and their linked parts, not Type 8
  turrets. Their positions do not identify the grey objects from the playtest. Rebuild timing is
  currently evidenced by the C lifecycle comparison and the port test, not by an emulator replay.
