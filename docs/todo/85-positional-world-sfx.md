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

Status (2026-12-20, base `408f4a3`, task/1223-85): re-verified delivery at package base
`408f4a35b098e9dec046a80763ac8a29359723c0` (pkg/1223); docs-only re-verification, no src/, tests/
or tools/ change. Re-pinned port citations at this head: `tools/FcMainMenu/Program.cs:65` assigns
the level audio mixer (was :61); the two-listener `SoundMixer.PlayPositionalEffect` overload is
`src/FutureCop.Audio/SoundMixer.cs:571-576` (was recorded :571-575; the single-listener overload
:555-557 survives); `RetirementHorn` const at `LevelScene.cs:3176` (was :3172);
`OnFirstTeamRetirement` at `LevelScene.cs:3262-3275` with the horn `PlayWorldSound` call at :3274
(was :3258-3271 / :3270); `ApplyPlayerShake` at `LevelScene.cs:3156-3160`, halving at :3158 (was
:3152-3156 / :3154), bound for P1 and P2 at :3065,3122 (was :3060,3118); the `EnemyEntities`
`PlaySound` dispatch is `EnemyEntities.cs:378-385` with `SoundsPlayed.Add` at :383 (was :378-384;
the `SoundsPlayed` property :318 survives); `ChaseCameraShakeRoutingTests.cs:100-135,138-169`
cover the split half and P2 routing (was recorded :99-135,137-171). `PlaySpawnCreationSound`
(`LevelScene.cs:364-370`) survives, its `SpawnCreationSound.Emit` call at :368-369. Surviving pins
re-read at this head: `SpatialSound.cs:5-11`; `LevelScene.PlayWorldSound`
(`LevelScene.cs:339-352`); hooks at `LevelScene.cs:166,167,565,830`, `LevelSceneArmy.cs:101`
(`ArmySounds` :48-49) and `LevelEnemyFire.cs:184`; `SpawnCreationSound.cs:66`,
`LevelWeapons.cs:1807`, `LevelSceneDeferredSpawns.cs:30-31`; `MoverObject.cs:394` bound by
`LevelScene.BindMoverSounds` (`LevelScene.cs:380-396`); `Elevator.cs:286` bound by
`LevelScene.BindElevatorSounds` (`LevelScene.cs:401-405`); `EnemyWeaponFire.cs:272,276`;
`session.Split` at `LevelScene.cs:596`; `PlayerUnit.cs:221`; haptics residuals `MechWorld.cs:150`
and `MechPlayer.cs:107,109` (both now under `src/FutureCop.Game/Mech/`),
`MechHoverFormPlatformTests.cs:315`, `LinuxEvdevInterop.cs:102,222` (`tools/FcMainMenu.Tizen/`);
`ChaseCameraShakeStreamTests.cs:28,88`. Retail C citations spot-checked read-only and unchanged:
`gFireEntityWeapon.c:451-452` (call at :452), `gStepElevator.c:255`, `gStepMoverObject.c:222`,
`gSignalFirstTeamRetirement.c:45`, `gSpawnObjectFromTable.c:451-475` (:451, :453, :468
non-positional; :473, :475 positional), `gApplyPlayerHealthDamage.c:126-130`,
`gApplyPlayerSurfaceEffect.c:178`, `gUpdatePlayerFormAndMotion.c:242,244`,
`gSetEntitySmallRumble.c:47-50`, `gUpdateChaseCamera.c:558,560`, `gSetEntityLargeRumble.c:33-36`,
`leaf_runtime_harness.c:1902`, `leaf_flow_harness.c:684`.

With `FC_REQUIRE_RETAIL=1`, the retail disc and SLUS paths set, the test-project build
(`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental -v q`)
exited 0 (26 warnings, 0 errors). Individual `dotnet test` runs with `--no-build -m:1` and
`FullyQualifiedName~<class>` filters all exited 0; failed / passed / skipped: `ElevatorTests`
0 / 14 / 0; `PositionalWorldSoundTests` 0 / 16 / 0; `SpawnCreationSoundTests` 0 / 13 / 0;
`PlayerFireCreationSoundTests` 0 / 3 / 0; `MoverEndSoundTests` 0 / 1 / 0; `RetirementHornTests`
0 / 4 / 0; `ArmyFireSoundTests` 0 / 8 / 0; `ChaseCameraShakeUnitTests` 0 / 8 / 0;
`ChaseCameraShakeRoutingTests` 0 / 4 / 0; `ChaseCameraShakeStreamTests` 0 / 4 / 0. No named class
was missing. The unfiltered full suite was not run here (the orchestrator runs it at the
integrated head); the full-suite numbers below are historical.

Witness for the quoted mover mutation, reproduced at this head: at `MoverObject.cs:394`, gate the
end-sound invoke off with `EndSound != 0 && EndSound == 0`. After a `--no-incremental` test-project
rebuild (exit 0), `MoverEndSoundTests` returned 1 failed / 0 passed / 0 skipped, exit 1, failing
`ScriptedMoverStartsItsLoopChannelAndPlaysTheEndSoundOnceWhenItStops`. Restored with
`git checkout --`; SHA-256 before and after was
`387aa9a38e23abb58bf51c52cdccd7c336ce49c56e2f32604082a124d66bc72b` in both cases, and the mutated
SHA-256 was `7193a8e2531a69aef884333eef731bbc35fd5fe02a7507e57962be87d8cc5c3d` - both identical to
the 7bcba6b record below. After the forced rebuild (exit 0) the filtered run returned 0 / 1 / 0,
exit 0. The other historical mutation arms were not re-run here.

Still open at this base: the audible `tools/FcMainMenu` playtest (checklist below) and the full
retail suite at the integrated head. The `MechWorld.Rumble` production-binding residual is a
decision record (Open), not an open port task.

Decision record at package base `80d974194737fe251f2778e1af804f1bf99079d3`, branch
`task/1221-267` (pkg/1221, 2026-12-20); docs-only, no src/, tests/ or tools/ change. Kai's
decision of 2026-12-20: the rumble/haptics port is out of scope (`MechWorld.Rumble` has no
production binding). The retail actuator paths stay documented in Open as reference, not as an
open port task, and the audible `tools/FcMainMenu` listening check (Kai's playtest criterion)
remains open. No build, filtered test run or mutation witness was performed for this docs-only
decision record; the test numbers in the blocks below are historical records at their own bases.

Re-verified delivery at package base `7bcba6b137c1bcf2be8a763082ce01bca64359d2`, branch
`task/1219-85` (pkg/1219, 2026-12-19); docs-only re-verification, no src/, tests/ or tools/
change. Re-pinned port citations at this head: `SpatialSound`
(`src/FutureCop.Audio/SpatialSound.cs:5-11`, func citations at :5-9) ports
func_8001A074/func_8001A578/func_800458E8/func_800460D4; `SoundMixer.PlayPositionalEffect`
drifted from the previously recorded :541-571 to :555-557 (single-listener overload) and
:571-575 (two-listener overload) in `src/FutureCop.Audio/SoundMixer.cs`, porting func_80047284.
`LevelScene.PlayWorldSound` (`src/FutureCop.View/LevelScene.cs:339-352`) uses the active
listener(s); fallback, army and Sky Captain hooks bind at `LevelScene.cs:166,830` and
`LevelSceneArmy.cs:101`, with the fallback forwarded at `LevelEnemyFire.cs:184`;
`tools/FcMainMenu/Program.cs:61` assigns the level audio mixer. Spawn emission is
`SpawnCreationSound.cs:66`, called at `LevelScene.cs:364-370`, bound at `LevelScene.cs:167,565`,
raised by `src/FutureCop.View/LevelWeapons.cs:1807` and drained at
`LevelSceneDeferredSpawns.cs:30-31`. Mover end is `MoverObject.cs:394`, bound by
`LevelScene.BindMoverSounds` (`LevelScene.cs:380-396`); elevator end is `Elevator.cs:286`, bound
by `LevelScene.BindElevatorSounds` (`LevelScene.cs:401-405`). Retirement horn is
`LevelScene.cs:3270` under `OnFirstTeamRetirement` (:3258-3271), const `RetirementHorn` at :3172.
Enemy fire is `EnemyWeaponFire.cs:272,276`, recorded and dispatched at `EnemyEntities.cs:378-384`
(`SoundsPlayed` at :318); `ArmySounds` at `LevelSceneArmy.cs:48-49`. Shake: `ApplyPlayerShake`
(`LevelScene.cs:3152-3156`, halving at :3154, set from `session.Split` at :596) bound at
:3060,3118; `PlayerUnit.cs:221` invokes the hook. Residual haptics pins survive:
`MechWorld.cs:150`, `MechPlayer.cs:107,109`, test-only assignment
`MechHoverFormPlatformTests.cs:315`, `LinuxEvdevInterop.cs:222` (read-only open) and :102
(EVIOCGRAB). Retail C citations spot-checked read-only and unchanged: `gFireEntityWeapon.c:451-452`,
`gStepElevator.c:255`, `gStepMoverObject.c:222`, `gSignalFirstTeamRetirement.c:45`,
`gSpawnObjectFromTable.c:451-475` (:451, :453, :468 non-positional; :473, :475 positional),
`gApplyPlayerHealthDamage.c:126-130`, `gApplyPlayerSurfaceEffect.c:178`,
`gUpdatePlayerFormAndMotion.c:242,244`, `leaf_runtime_harness.c:1902`, `leaf_flow_harness.c:684`.

With `FC_REQUIRE_RETAIL=1`, the retail disc and SLUS paths set, the test-project build
(`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1`) exited 0
(27 warnings, 0 errors). Individual `dotnet test` runs with `--no-build -m:1` and
`FullyQualifiedName~<class>` filters all exited 0; failed / passed / skipped: `ElevatorTests`
0 / 14 / 0; `PositionalWorldSoundTests` 0 / 16 / 0; `SpawnCreationSoundTests` 0 / 13 / 0;
`PlayerFireCreationSoundTests` 0 / 3 / 0; `MoverEndSoundTests` 0 / 1 / 0; `RetirementHornTests`
0 / 4 / 0; `ArmyFireSoundTests` 0 / 8 / 0; `ChaseCameraShakeUnitTests` 0 / 8 / 0;
`ChaseCameraShakeRoutingTests` 0 / 4 / 0; `ChaseCameraShakeStreamTests` 0 / 4 / 0. No named class
was missing. The unfiltered full suite was not run here (the orchestrator runs it at the
integrated head); the full-suite numbers below are historical.

Witness for the quoted mover mutation, reproduced at this head: at `MoverObject.cs:394`, gate the
end-sound invoke off with `EndSound != 0 && EndSound == 0`. After a `--no-incremental` test-project
rebuild (exit 0), `MoverEndSoundTests` returned 1 failed / 0 passed / 0 skipped, exit 1, failing
`ScriptedMoverStartsItsLoopChannelAndPlaysTheEndSoundOnceWhenItStops`. Restored with
`git checkout --`; SHA-256 before and after was
`387aa9a38e23abb58bf51c52cdccd7c336ce49c56e2f32604082a124d66bc72b` in both cases, and the mutated
SHA-256 was `7193a8e2531a69aef884333eef731bbc35fd5fe02a7507e57962be87d8cc5c3d` - both identical to
the b4207f1a record below. After the forced rebuild (exit 0) the filtered run returned 0 / 1 / 0,
exit 0. The other historical mutation arms were not re-run here.

Still open at this base: the audible `tools/FcMainMenu` playtest (checklist below), the full
retail suite at the integrated head, and the `MechWorld.Rumble` production-binding residual (Open).

History - the blocks below are earlier re-verifications kept as recorded at their own bases;
where their pins have drifted at 7bcba6b, the pins in the block above supersede them.

Re-verified delivery at package base `b4207f1a9496e15ad40f157aca92b670111e00ef`: `SpatialSound`
(`src/FutureCop.Audio/SpatialSound.cs:5-11`) ports func_8001A074/func_8001A578/func_800458E8/
func_800460D4; `SoundMixer.PlayPositionalEffect` (`src/FutureCop.Audio/SoundMixer.cs:541-571`)
ports func_80047284. `LevelScene.PlayWorldSound` (`src/FutureCop.View/LevelScene.cs:339-350`)
uses the active listener(s); fallback, army and Sky Captain sound hooks bind to it at
`LevelScene.cs:166,830` and `LevelSceneArmy.cs:101`, with the fallback forwarded at
`LevelEnemyFire.cs:184`. `tools/FcMainMenu/Program.cs:61` assigns the level audio mixer. Producer
records `SoundsPlayed`/`ArmySounds` remain observable test records (`EnemyEntities.cs:318,378-384`,
`LevelSceneArmy.cs:48-49,93-94`); live sound is dispatched through the delegate rather than by
draining those lists. Audible acceptance remains unverified, and the full-suite acceptance has not
been re-run at this base.

Re-pinned citations: spawn emission is `SpawnCreationSound.cs:66`, called at `LevelScene.cs:364-369`,
bound at `LevelScene.cs:167,565`, raised by `LevelWeapons.cs:1807`, and drained at
`LevelSceneDeferredSpawns.cs:30`. Mover end is still `MoverObject.cs:394` and its scene binding is
`LevelScene.cs:380-395`; elevator end moved from `Elevator.cs:271` to :286, bound at
`LevelScene.cs:401-404`. Retirement horn moved from `LevelScene.cs:2729` to :3270, under
`OnFirstTeamRetirement` at :3258-3270. Enemy fire is `EnemyWeaponFire.cs:272,276`, recorded and
dispatched at `EnemyEntities.cs:378-384`. The old no-op/test-only port Evidence and the partial
Parity audit describe the pre-delivery state, not this base. The old `LevelScene.cs:161-189`, :287,
:303-318, :434, :2717-2730, `LevelWeapons.cs:1482`, and `LevelSceneArmy.cs:97` citations no longer
point to the cited implementations; use the locations above. Retail fire (`gFireEntityWeapon.c:452`),
elevator (`gStepElevator.c:255`), mover (`gStepMoverObject.c:222`) and horn
(`gSignalFirstTeamRetirement.c:45`) citations survive. The Evidence's claim that all
`gSpawnObjectFromTable.c:451-475` calls are positional is stale: :451, :453 and :468 are
non-positional; :473 and :475 are positional. The player-relative branch in `SpawnCreationSound.Emit`
reflects this distinction. The cited C harness anchors `leaf_runtime_harness.c:1902` and
`leaf_flow_harness.c:684` survive, but were not run here.

With `FC_REQUIRE_RETAIL=1`, the retail disc and SLUS paths set, the test-project build
(`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1`) exited 0
(27 warnings, 0 errors).
Individual `dotnet test` runs with `--no-build -m:1` and `FullyQualifiedName~<class>` filters all
exited 0; failed / passed / skipped: `ElevatorTests` 0 / 14 / 0;
`PositionalWorldSoundTests` 0 / 16 / 0; `SpawnCreationSoundTests` 0 / 13 / 0;
`PlayerFireCreationSoundTests` 0 / 3 / 0; `MoverEndSoundTests` 0 / 1 / 0;
`RetirementHornTests` 0 / 4 / 0; `ArmyFireSoundTests` 0 / 8 / 0;
`ChaseCameraShakeUnitTests` 0 / 8 / 0. The earlier full-suite numbers below are historical, not a
run at this base; the other three historical mutation arms were not re-run here.

Witness for the quoted mover mutation: at `MoverObject.cs:394`, gate the end-sound invoke off with
`EndSound != 0 && EndSound == 0`. After a `--no-incremental` test-project rebuild (exit 0),
`MoverEndSoundTests` returned 1 failed / 0 passed / 0 skipped, exit 1, matching the historical red
count. After restoring and touching the source, the same forced rebuild exited 0 and the filtered run
returned 0 / 1 / 0, exit 0. Source SHA-256 before and after was
`387aa9a38e23abb58bf51c52cdccd7c336ce49c56e2f32604082a124d66bc72b` in both cases. This witness's
mutated SHA-256 was `7193a8e2531a69aef884333eef731bbc35fd5fe02a7507e57962be87d8cc5c3d`;
the different historical mutated hash below refers to an earlier gate-off edit, not this edit.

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
4. Report the map, mode and exactly what you heard. Silence with mixer tests green still requires
   diagnosis; those tests do not establish speaker output or its failure cause.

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

- The audible check in `tools/FcMainMenu` (Acceptance 1) has not been performed: the scene tests
  assert mixer state and started voices, not speaker output. Use the checklist above; do not infer
  audibility, panning or a successful personal playtest from those assertions. The full retail suite
  on the eventual delivery SHA is also pending; the 408f4a3 re-verification ran only the filtered
  classes named in Status (all green).
- Haptics are out of scope by Kai's decision of 2026-12-20: the rumble/haptics port is skipped
  (`MechWorld.Rumble` has no production binding), so this is a decision record, not an open port
  task. The retail actuator paths stay documented here as reference, re-checked read-only at
  408f4a3: `MechWorld.Rumble` is unbound in production (`src/FutureCop.Game/Mech/MechWorld.cs:150`,
  `MechPlayer.cs:107,109`; only test assignment is
  `tests/FutureCop.Assets.Tests/MechHoverFormPlatformTests.cs:315`). Retail's small-motor producer
  is `gUpdatePlayerFormAndMotion.c:242,244` -> `gSetEntitySmallRumble.c:47-50` -> `gSetSmallMotor.c`;
  the large-motor calls are `gUpdateChaseCamera.c:558,560` -> `gSetEntityLargeRumble.c:33-36` ->
  `gSetLargeMotor.c`. These are actuator paths, not audio producers. The Tizen evdev device is
  opened read-only (`tools/FcMainMenu.Tizen/LinuxEvdevInterop.cs:222`); it also has `EVIOCGRAB`
  (`:102`), so the earlier claim that it declares only read requests is stale. No force-feedback
  binding was verified here.
- The earlier claims that P2 has no `Shake` binding and that session-mode halving is unported are
  stale at this base. P1 and P2 both bind `ApplyPlayerShake` (`LevelScene.cs:3065,3122`), which
  selects the damaged player's camera and halves when `_sharedResupplyGaugesBlocked` is set
  (`LevelScene.cs:3156-3160`, halving at :3158; set from `session.Split` at :596). Retail's
  corresponding half and shake call remain at `gApplyPlayerHealthDamage.c:126-130`; `PlayerUnit.cs:221`
  invokes the hook. `ChaseCameraShakeRoutingTests.cs:100-135,138-169` covers the split half and P2
  routing in code and was run at 408f4a3: 0 failed / 4 passed / 0 skipped, exit 0.
  `ChaseCameraShakeStreamTests` still specifies an unhalved solo charge (`Charge = 0x40` at :28,
  asserted at :88) and was run at 408f4a3: 0 / 4 / 0, exit 0.
