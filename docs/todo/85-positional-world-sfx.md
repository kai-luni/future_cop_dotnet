## Problem

Everything in a mission except the player's own gun is silent. Enemy and turret fire,
explosions and prop end sounds are produced in the port and then thrown away, and the
mixer has no way to play a sound at a world position.

## Evidence

- Retail: `gFireEntityWeapon.c:451-452` plays the attack def `+0x1C` sound on every shot
  through the positional bank (`func_80047284`); explosions call the same family in
  `gSpawnObjectFromTable.c:451-475`; `gStepElevator.c:255` and `gStepMoverObject.c:222`
  play their end sounds; `gSignalFirstTeamRetirement.c:45` plays horn `0x18`.
- Port producers exist: `EnemyWeaponFire.cs:269,273` calls `env.PlaySound`
  (`EnemyEntities.cs:297-303` records `SoundsPlayed`), `Elevator.cs:271` invokes
  `PlaySound`.
- Port bindings are no-ops or test-only: `LevelSceneArmy.cs:79` and
  `LevelEnemyFire.cs:91` assign no-op delegates, `Elevator.PlaySound` is assigned only in
  `tests/.../ElevatorTests.cs:39`, and `git grep -n "ArmySounds" -- tools` is empty.
- Mixer: `src/FutureCop.Audio/SoundMixer.cs` exposes only non-positional entry points
  (`PlayEffect`, `PlayHigh`, `RefreshWeaponLoop`); `pan`/`volume` are caller-supplied
  constants (defaults `0x40`/`0x7F`), there is no world-position input and no distance
  attenuation. `grep -n "ProjectReference" src/*/*.csproj` shows neither
  `FutureCop.Game` nor `FutureCop.View` references `FutureCop.Audio`.

## Task

1. Port `gComputeSpatialSoundPan` / `gComputeSpatialSoundAttenuation` and add a
   position-aware play entry to the mixer (listener position from the active view).
2. Wire the existing producers in the live host: `LevelSceneArmy` and `LevelEnemyFire`
   `OnPlaySound`, and `Elevator`/`Mover` end sounds.
3. Reference the audio project from the view layer.

## Acceptance

- Firing a turret or enemy weapon and spawning an explosion is audible and panned by the
  shooter's position in `tools/FcMainMenu`.
- `SoundsPlayed`/`ArmySounds` are drained by the production host rather than only by tests.
- Regression test for pan/attenuation boundaries; full retail suite green.

## Open

- Haptics (`world.Rumble`, `PlayerUnitHooks.Shake`) are unwired as well but the host has
  no rumble device; shake is covered by entry `89`.
