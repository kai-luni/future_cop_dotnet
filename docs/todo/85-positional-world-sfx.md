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

Code acceptance met and re-verified at `a5971b4` (`task/1215-85`, 2026-12-14): `SpatialSound`
ports func_8001A074/func_8001A578/func_800458E8/func_800460D4 and
`SoundMixer.PlayPositionalEffect` ports func_80047284; every `OnPlaySound` producer is bound to
`LevelScene.PlayWorldSound`, which `FcMainMenu` feeds the live `LevelAudio.Mixer`; the four producer
mutation proofs still bite (§ Mutation re-verification). Full retail suite at this base with
`FC_REQUIRE_RETAIL=1`: `FutureCop.Assets.Tests` 4947 passed / 0 failed / 0 skipped, exit 0;
`FutureCop.Gpu.Tests` 144 / 0 / 0, exit 0; `dotnet build tools/FcMainMenu/FcMainMenu.csproj`
0 warnings, 0 errors. Only Kai's personal playtest remains - the entry stays open until it is done -
plus the haptics facts below.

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
  (`LevelScene.cs:287`, bound as `OnSpawnCreated` at :167/:434 and by the player fire path at
  `LevelWeapons.cs:1482`, drained by `LevelSceneDeferredSpawns.cs:29-30`). `SpawnCreationSoundTests`
  and `PlayerFireCreationSoundTests` assert the shipped ids, positions and counts from retail scenes
  without a coincident fire event for the debris cases; mutating the `Emit` call in
  `LevelScene.cs` turns 4 of their tests RED.
- `gStepMoverObject.c:217-224` type-25 mover end sound: `MoverObject.cs:394`
  (`PlaySound?.Invoke(EndSound, X, Z, -1)`), bound by `LevelScene.BindMoverSounds`
  (`LevelScene.cs:303-318`) to `PlayWorldSound`. Reachability: type 25 appears 0 times in the
  five Precinct Assault archives (todo 123 evidence); the shipped record is `CW/UN.MIS` id 348
  (mode 4, loop 0x5E, end 0x5F), exercised by `MoverEndSoundTests` on that retail scene.
  Mutating `MoverObject.cs:394` turns it RED.
- `gSignalFirstTeamRetirement.c:45` horn `0x18`: `LevelScene.OnFirstTeamRetirement`
  (`LevelScene.cs:2717-2730`, `PlayWorldSound(RetirementHorn, 0, 0, -1)` at :2729), gated on the
  non-session retire path and `info+0xDE` (`MechBody.Grab`, written by `MechWalker.cs:208` for
  surface attribute 1, `gApplyPlayerSurfaceEffect.c:178`). `RetirementHornTests` asserts id `0x18`
  at (0, 0), played once, plus both suppression arms; mutating the `PlayWorldSound` call turns it
  RED.

Full suite at `1873c7a` with `FC_REQUIRE_RETAIL=1`: 4885 passed, 0 failed, 0 skipped, exit 0
(re-verified 2026-12-13 on `task/1213-85`); the producers' mutation proofs above are from the
`f18bc58` run.

### Mutation re-verification at `a5971b4` (2026-12-14)

One mutation per producer, applied alone, rebuilt, the named suite run, the file restored with
`git checkout`, `sha256sum` compared, rebuilt and run again. All four still bite; no assertion
needed strengthening.

| Producer | mutation | sha256 before = after | sha256 with the mutation | RED | GREEN |
| --- | --- | --- | --- | --- | --- |
| creation sound `gSpawnObjectFromTable.c:424-478` | `LevelScene.cs:287` returns before `SpawnCreationSound.Emit` | `c18dbe6a7f080b4e2cc7fe4856fd7b8cf686633e14ff5952bccbd72a28f540dd` | `65cf305fbe5405c96777fb67b6d2615b5cf26be0ab654f543c4aefceed330580` | `SpawnCreationSoundTests`+`PlayerFireCreationSoundTests` 4 failed / 12 passed / 16 | 0 / 16 / 16 |
| mover end sound `gStepMoverObject.c:222` | `MoverObject.cs:394` invoke gated off | `387aa9a38e23abb58bf51c52cdccd7c336ce49c56e2f32604082a124d66bc72b` | `42281c8a9c18fd66b87aec1e362bb245170adb0d1016b6ac29d4380309fea6cd` | `MoverEndSoundTests` 1 / 0 / 1 | 0 / 1 / 1 |
| retirement horn `gSignalFirstTeamRetirement.c:45` | `LevelScene.cs:2729` returns before the `PlayWorldSound` call | `c18dbe6a7f080b4e2cc7fe4856fd7b8cf686633e14ff5952bccbd72a28f540dd` | `ff91923bb1baba649c9bb5423317c0ceaf7d9c02463aef042731eb601113808e` | `RetirementHornTests` 2 / 2 / 4 (both horn arms; the two suppression arms stay green by design) | 0 / 4 / 4 |
| `OnPlaySound` binding `gFireEntityWeapon.c:451-452` | `LevelSceneArmy.cs:97` bound to a no-op | `1e4411072e1f7d4b8556977c1fbec68c31e8204e87541bdfa7c2dfd033ce0815` | `b3e95d5c1d561018219f5ef609cde347ad1e59063cc69f1dc76b206d2484e595` | `ArmyFireSoundTests`+`PositionalWorldSoundTests` 7 / 17 / 24 | 0 / 24 / 24 |

## Open

- The audible check in `tools/FcMainMenu` (Acceptance 1): the scene tests assert mixer state and
  started voices only, never speaker output. Checklist above. Never performed, so this entry stays
  open.
- Haptics, settled at this base without touching the sound path - no retail haptics producer drops
  audio or gameplay state, and there is no device in the port to bind to:
  - `PlayerUnitHooks.Shake` is **wired** in production: `LevelScene.cs:2545`
    (`Shake = (_, amount) => ChaseCamera.AddShake(amount)`), reached from
    `gApplyPlayerHealthDamage.c:130` through `PlayerUnit.cs:199`; `ChaseCameraShakeUnitTests` and
    `ChaseCameraShakeStreamTests` cover the func_80057358 clamp, the decay and the jitter. The
    earlier "unwired" note was wrong.
  - `world.Rumble` (`MechWorld.cs:130`) is unbound: `git grep -n Rumble -- src tools` returns exactly
    `MechWorld.cs:130` and `MechPlayer.cs:107/109`, and the only assignment in the tree is the
    Game-layer test `MechHoverFormPlatformTests.cs:315` (`git grep -n Rumble -- tests` has no other
    hit). Its producer is real - `func_8001E930` (gSetEntitySmallRumble) from
    `gUpdatePlayerFormAndMotion.c:242/244`, ported as `MechPlayer.cs:107/109`.
  - Negative result: retail's haptics sinks end in the pad actuators, not in audio or gameplay
    state. `func_8001E930` forwards the entity's `+0xC1` port byte to `func_8001E9AC`
    (`gSetEntitySmallRumble.c:47-51`); the large `func_8001EA20` does the same for `func_8001EA5C`
    (`gSetEntityLargeRumble.c:33-37`, called from `gUpdateChaseCamera.c:558/560`), and both configure
    `D_800A6FF8[port]` (`gSetSmallMotor.c`, `gSetLargeMotor.c`). The port models no actuator:
    `tools/FcMainMenu` is an X11 keyboard host, and `tools/FcMainMenu.Tizen/LinuxEvdevInterop.cs:86-100`
    declares read requests only (`EVIOCG` version/id/name/key/bit/abs - no `EVIOCSFF`, no effect
    upload, no write ioctl). Binding `Rumble` would therefore have no consumer; a device layer is a
    separate entry, not this one.
  - Residuals found while settling it, both in other entries and unchanged here: P2's
    `PlayerUnitHooks` (`LevelScene.cs:2592-2604`) has no `Shake` binding, so a second player's damage
    shakes no camera (2P view, todo 156); and `gApplyPlayerHealthDamage.c:126-128` halves the charge
    when `gGameSession+0x5C != 0` (`CsacSpawner.SessionActive`, `LevelScene.cs:760`) - unported, so a
    P1 damage shake in Precinct Assault charges twice retail's value (camera shake, todo 89; no
    `docs/todo/89-*.md` exists at this base). `ChaseCameraShakeStreamTests` (todo 247) pins the
    unhalved `0x40` charge in a firing-enabled scene today, so that residual belongs to a change that
    fixes both together.
