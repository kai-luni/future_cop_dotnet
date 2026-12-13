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

## Parity audit

- **.NET vs PS1 — partial delivery.** The current port plays positional requests through `LevelScene.cs:161-189` and `SoundMixer.PlayPositionalEffect`; turret fire and elevator end sounds have scene tests. Separate retail producers remain unaccounted for: `gSpawnObjectFromTable.c:451-475`, `gStepMoverObject.c:222` and `gSignalFirstTeamRetirement.c:45`. A weapon's fire sound does not prove that its impact plays the intended sound.
- **Resolution.** Wire each missing producer at the original event, using the existing mixer and the retail source position or session sound lane as appropriate. Confirm shipped record IDs and type-25 mover reachability before expanding the port's mover scope.
- **Reuse.** `leaf_runtime_harness.c:1902` and `leaf_flow_harness.c:684` pin attenuation and pan; keep `PositionalWorldSoundTests.TurretFirePlaysTheFireSoundPositionallyAtTheShooter` and `ElevatorStopChangePlaysTheEndSoundPositionallyThroughTheScene`.
- **New tests.** Trigger a retail impact/explosion without a coincident fire event and assert its own sound ID, position and start count. Add a type-25 end-transition and first-retirement test when a real producer is available. Verify the audible result in the menu host separately from PCM/event assertions.

## Acceptance

- Firing a turret or enemy weapon and spawning an explosion is audible and panned by the
  shooter's position in `tools/FcMainMenu`.
- `SoundsPlayed`/`ArmySounds` are drained by the production host rather than only by tests.
- Regression test for pan/attenuation boundaries; full retail suite green.

## Status

Code acceptance met (`SpatialSound` ports func_8001A074/func_8001A578/func_800458E8/
func_800460D4 and `SoundMixer.PlayPositionalEffect` ports func_80047284; every `OnPlaySound`
producer is bound to `LevelScene.PlayWorldSound`, which `FcMainMenu` feeds the live
`LevelAudio.Mixer`; proven by `PositionalWorldSoundTests` (16 passed),
`ArmyFireSoundTests`/`SpawnCreationSoundTests`/`PlayerFireCreationSoundTests`/
`MoverEndSoundTests`/`RetirementHornTests`/`EnemyWeaponFireTests`/`ElevatorTests` (68 passed),
all with `FC_REQUIRE_RETAIL=1`); only Kai's personal playtest remains.

In-game checklist (Kai, `tools/FcMainMenu`; needs X11 plus PipeWire `pw-play` - without an audio
device the host prints `Level SFX unavailable: ...` and nothing can be judged):

1. `dotnet run --project tools/FcMainMenu -- build/disc/files/CW/FE.MIS`, then Precinct Assault ->
   Single Player -> zone `CONFT` (`PA/CONFT.MIS`) -> accept the loadout.
2. Enemy fire: drive toward a hostile compound until a turret or a Csac unit shoots at you. The fire
   SE (`0x4E` tanks and flyers, `0x50` heavy tanks, `0x51` lob units in CONFT) must come from the
   shooter's side: louder in the ear on that side, quieter as you drive away, and silent past
   `0x1FFFF` world units.
3. Explosion: destroy a unit or let a spawn-table blast fire. Its creation SE must come from the
   blast position (same panning rule), not from the screen centre and not at full volume.
4. Report the map, mode and exactly what you heard. Silence with the mixer tests green is a host or
   device problem, not a positional-mix regression.

## Implementation

The three remaining producers were delivered by PR #53 (todo 132, merge `e7bfee7`), already an
ancestor of `todo/integration` and of this branch. Re-verified at `f18bc58` with the full retail
suite and one RED mutation per producer (2026-12-08):

- `gSpawnObjectFromTable.c:424-478` creation sound: `SpawnCreationSound.Emit`
  (`src/FutureCop.Game/SpawnCreationSound.cs:66`), wired at `LevelScene.PlaySpawnCreationSound`
  (`LevelScene.cs:287`, bound as `OnSpawnCreated` at :167/:414, drained by
  `LevelSceneDeferredSpawns.cs:29-30`). `SpawnCreationSoundTests` and
  `PlayerFireCreationSoundTests` assert the shipped ids, positions and counts from retail scenes
  without a coincident fire event for the debris cases; mutating the `Emit` call in
  `LevelScene.cs` turns 4 of their tests RED.
- `gStepMoverObject.c:217-224` type-25 mover end sound: `MoverObject.cs:394`
  (`PlaySound?.Invoke(EndSound, X, Z, -1)`), bound by `LevelScene.BindMoverSounds`
  (`LevelScene.cs:303-318`) to `PlayWorldSound`. Reachability: type 25 appears 0 times in the
  five Precinct Assault archives (todo 123 evidence); the shipped record is `CW/UN.MIS` id 348
  (mode 4, loop 0x5E, end 0x5F), exercised by `MoverEndSoundTests` on that retail scene.
  Mutating `MoverObject.cs:394` turns it RED.
- `gSignalFirstTeamRetirement.c:45` horn `0x18`: `LevelScene.OnFirstTeamRetirement`
  (`LevelScene.cs:2527-2540`, `PlayWorldSound(RetirementHorn, 0, 0, -1)` at :2539), gated on the
  non-session retire path and `info+0xDE` (`MechBody.Grab`, written by `MechWalker.cs:208` for
  surface attribute 1, `gApplyPlayerSurfaceEffect.c:178`). `RetirementHornTests` asserts id `0x18`
  at (0, 0), played once, plus both suppression arms; mutating the `PlayWorldSound` call turns it
  RED.

Full suite at `1873c7a` with `FC_REQUIRE_RETAIL=1`: 4885 passed, 0 failed, 0 skipped, exit 0
(re-verified 2026-12-13 on `task/1213-85`); the producers' mutation proofs above are from the
`f18bc58` run.

## Open

- The audible check in `tools/FcMainMenu` (Acceptance 1): the scene tests assert mixer state and
  started voices only, never speaker output. Checklist above.
- Haptics (`world.Rumble`, `PlayerUnitHooks.Shake`) are unwired as well but the host has
  no rumble device; shake is covered by entry `89`.
