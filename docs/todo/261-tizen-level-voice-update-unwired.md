## Problem

Todo 240 (delivered by 48f0cfb, closed by cb39052) runs the front-end func_800462D0
(gUpdateSoundVoiceAssignments) once per menu frame and keeps a finished voice allocated until a
decayed-priority steal, as retail does. The Tizen level path never received that update: the Tizen
host hands `LevelScene` no `SfxMixer`, so the scene's per-frame func_800462D0 pass never runs there,
and the desktop host's `LevelAudio.StepTicks` has had no caller since todo 234 moved the level
update into `LevelScene`. Since 240 also removed the port's release of a voice at sample end, a
Tizen level can now hold a finished voice in its bank-cap slot while only a partial,
locomotion-clocked decay runs.

## Evidence

- `tools/FcMainMenu.Tizen/Program.cs:120-126` (`StartLevelAudio`) creates the level `MenuAudio` from
  the mission bank but never assigns `flow.Level.SfxMixer`; the desktop host does
  (`tools/FcMainMenu/Program.cs:40`). `LevelScene.SfxMixer` (`LevelScene.cs:219`) stays null, so
  `UpdateSoundVoiceAssignments` (`LevelScene.cs:427-443`, called once per frame at `:1832-1833`,
  func_800462D0 of `gRunGameFrameLoop.c:172`) returns at `:429`, and the positional/session
  world-sound producers are dropped silently (`LevelScene.cs:214-218`).
- The Tizen level mixer is stepped only through
  `flow.LevelTicksAdvanced += ticks => audio?.StepTicks(ticks)`
  (`tools/FcMainMenu.Tizen/Program.cs:78`). `MenuFlow.cs:629` raises that event with
  `steps * RetailClock.LocomotionTicks` — locomotion ticks, not the frame delta — and
  `SoundMixer.StepTicks` (`src/FutureCop.Audio/SoundMixer.cs:1038-1044`) is only the timer/decay part
  of func_800462D0 (`gUpdateSoundVoiceAssignments.c:130-226`). The positional-channel pass is
  `UpdateVoiceAssignments` (`SoundMixer.cs:1061`), which nothing calls on the Tizen level.
- `LevelAudio.StepTicks` (`tools/FcMainMenu/Program.cs:245`) has no caller (recorded in cb39052).
- 48f0cfb removed the PCM-end release: a finished voice stays allocated and silent
  (`src/FutureCop.Audio/SoundMixer.cs:1150-1154`, `:1184-1188`) until a decayed-priority steal
  (`gAllocPrioritySoundVoice.c:70-86`), matching retail, which reads no SPU ENDX. Before 240 the
  port's sample-end release masked the missing update; on Tizen the decay now runs on locomotion
  ticks only and the full func_800462D0 pass never runs.
- The host-wiring test `EveryHostRunsTheLevelVoiceUpdateExactlyOncePerFrame`
  (`tests/FutureCop.Assets.Tests/SoundVoicePoolTests.cs:624-638`) pins exactly one level voice
  update per frame per host: the scene-owned update (a `.SfxMixer =` assignment) plus any
  `LevelTicksAdvanced -> StepTicks` subscription must sum to one. Tizen currently passes as
  host-step-only; handing it the mixer must remove that subscription or the update runs twice.

## Task

Hand the Tizen level an `SfxMixer` (assign the level `MenuAudio` mixer to `flow.Level.SfxMixer` on
scene entry, as the desktop host does) so the scene runs func_800462D0 once per frame with the
frame delta and both split listeners, and remove the then-duplicate
`LevelTicksAdvanced -> StepTicks` subscription; or prove the Tizen level-audio path is dead and
delete the dead API (`LevelAudio.StepTicks`, and the Tizen step if unused).

## Acceptance

- A Tizen-path or host test shows the func_800462D0 voice update runs once per level frame on the
  Tizen wiring (frame delta, not locomotion ticks); mutation proof: the test fails with the update
  removed or doubled.
- `EveryHostRunsTheLevelVoiceUpdateExactlyOncePerFrame` stays green for both hosts; no existing
  assertion is weakened.
- Full retail suite green on the delivery SHA.

## Status (2026-12-21, base cd239d69c22711c6c4d7119d9b3da73d3b042e10, task/1225-261)

Docs-only re-verification at base `cd239d69c22711c6c4d7119d9b3da73d3b042e10` (pkg 1225 head,
branch `task/1225-261`). No production or test file was changed; the delivery below is confirmed
present at this base. This block supersedes the line pins of the 2026-12-20 block where they
moved (re-pin table below); every number quoted here was measured at this base.

- Tizen buildability, measured here (the 2026-12-20 round had not re-checked it). Command (the
  repo's documented Tizen build, `docs/level2-slim-fix.md`, plus `-m:1`, unpiped, retail env
  exported): `dotnet build tools/FcMainMenu.Tizen/FcMainMenu.Tizen.csproj -c Release -m:1` ->
  exit 1, build summary `18 Error(s)`, all CS0246 (unique error set: `Program.cs` 10,
  `FpsHud.cs` 5, `GpuLevelView.cs` 3; by missing type name: `Tizen` 8, `Window` 5, `View` 2,
  `NUIApplication` 1, `ImageView` 1, `GLView` 1), plus 9 warnings of which 5 are MSB3245
  "Could not resolve this reference" for `Tizen.NUI`, `Tizen.Applications.Common`, `Tizen`,
  `Tizen.Tracer`, `Tizen.System`. Root cause: the csproj's default `$(TizenFrameworkDir)` is
  `<repo>/tizen/framework`, and `tizen/framework/*.dll` is not present in this worktree, so a
  clean Tizen build is not reproducible here. Delta vs the delivering round's recorded 18
  CS0246 (identical before and after its change): zero - same count, same code, same
  missing-fixture cause. The todo's Status names no `FcLevelGl.Tizen`, so only
  `FcMainMenu.Tizen` was built.
- Filtered classes re-measured with the retail env (`FC_REQUIRE_RETAIL=1`,
  `FC_RETAIL_DISC=$PWD/build/disc/files`, `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`).
  Class list compiled from the newest Status: all three named tests
  (`EveryHostRunsTheLevelVoiceUpdateExactlyOncePerFrame`,
  `DesktopHostLevelFrameDecaysAOneShotByTheFrameTicksOnce`,
  `TizenHostLevelFrameDecaysAOneShotByTheFrameTicksOnce`) live in the one class
  `SoundVoicePoolTests` (`tests/FutureCop.Assets.Tests/SoundVoicePoolTests.cs`), so the filter
  is `FullyQualifiedName~SoundVoicePoolTests`. `dotnet build
  tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental -v q` exit 0,
  0 errors; then `dotnet test ... --no-build -m:1 --filter
  "FullyQualifiedName~SoundVoicePoolTests"` unpiped: exit 0, Failed 0 / Passed 28 / Skipped 0 /
  Total 28 (class `SoundVoicePoolTests`: rc 0, Failed 0 / Passed 28 / Skipped 0).
- Re-pin table at this base (2026-12-20 pin -> current line; unchanged pins marked):

  | Citation | 2026-12-20 pin | This base (cd239d6) |
  |---|---|---|
  | Tizen `flow.Level.SfxMixer = audio?.Mixer;` | `tools/FcMainMenu.Tizen/Program.cs:130` | `:130` (unchanged) |
  | Tizen `StartLevelAudio` | `:122-132` | `:122-132` (unchanged) |
  | Tizen no-`LevelTicksAdvanced`-step comment | `:78-80` | `:78-80` (unchanged) |
  | Desktop `flow.Level.SfxMixer = levelAudio?.Mixer;` | `tools/FcMainMenu/Program.cs:65` | `:93` |
  | Desktop no-step comment | `:81-82` | `:109-110` |
  | Desktop `flow.Advance` / `AdvanceFrontEnd` calls | `:105` / `:109` | `:133` / `:137` |
  | Desktop boot-movie block | `:20-48` | `:34-60` |
  | Desktop `StepMenuVoices` | `:269` | `:302` |
  | Desktop `LevelAudio` class | `:320` | `:362` |
  | `LevelScene.SfxMixer` property | `src/FutureCop.View/LevelScene.cs:220` | `:225` |
  | `LevelScene.UpdateSoundVoiceAssignments` (null-mixer return) | `:428-444` (`:430`) | `:479-498` (`:481`) |
  | per-frame call (comment above it) | `:1845` (`:1844`) | `:2060` (`:2059`) |
  | `SoundMixer.StepTicks` | `src/FutureCop.Audio/SoundMixer.cs:1106` | `:1166` |
  | `SoundMixer.UpdateVoiceAssignments` | `:1129` | `:1189` |
  | `MenuFlow` raises `LevelTicksAdvanced` | `tools/FcMainMenu/MenuFlow.cs:1272` | `:1643` (event declared `:311`) |
  | `AdvanceSplitFrame` / `AdvanceSoloFrame` call sites | `:1230` / `:1237` | `:1601` / `:1608` |
  | `EveryHostRunsTheLevelVoiceUpdateExactlyOncePerFrame` (assert message) | `tests/FutureCop.Assets.Tests/SoundVoicePoolTests.cs:625` (`:635`) | `:662` (`:672`) |
  | `DesktopHostLevelFrameDecaysAOneShotByTheFrameTicksOnce` | `:640` | `:677` |
  | `TizenHostLevelFrameDecaysAOneShotByTheFrameTicksOnce` (failure message) | `:690` (`:700`) | `:727` (`:737`) |

- SHA-256 at this base: `tools/FcMainMenu.Tizen/Program.cs`
  `08b74f298a283efd3cb87d0ae6e780e8a2a43daba71c1318a657a5c5ca5cb409` ->
  `002ac7bc04455c49197d68d907deddfb3f74f66ccca2327e0ec7267a02141cc9` (the only change since the
  pkg 1222 base is one comment line, "Todo 85/86" -> "Todo 86 and the positional world sfx";
  the wiring line itself is still at `:130`); `src/FutureCop.View/LevelScene.cs`
  `ea008e5c2017157a5e65b1ecc71744e929330402103de5c5cf4b8245b483b76b` ->
  `5eaf0fa0cf49bea18dbc26952652cff120fca22e2e38aa77a2c12033f01359c1`;
  `tools/FcMainMenu/Program.cs` `082e081583569985ff56a57e589f4a597dac86fb2dd418df7d18ed67016864fa`;
  `src/FutureCop.Audio/SoundMixer.cs`
  `e63ab9a92a27204eeea58d5b56e37543b3d3fa038f5d2b0f91c9f089ea93cbd3`;
  `tools/FcMainMenu/MenuFlow.cs`
  `26a7ebed4ef1082777612689fb3545df428a8feaf3a295a5b6be4008e2136ed2`;
  `tests/FutureCop.Assets.Tests/SoundVoicePoolTests.cs`
  `60b075b90b742370252fc02ae702d068bdfbe4cb34fd0b3f38db053e4de484fe`.
- C citations re-checked in the read-only evidence repo, unchanged at their recorded lines:
  `gRunGameFrameLoop.c:126` `frame:`, `:140` `gUpdateSoundSlotTimers`, `:170`
  `gSetSoundSpatialMode`, `:172` `gUpdateSoundVoiceAssignments()`;
  `gUpdateSoundVoiceAssignments.c:130` entry, `:150-153` tick delta, `:216-225` priority decay.
- Witness mutation (Mutation A exactly as the 2026-12-20 round ran it): deleted
  `flow.Level.SfxMixer = audio?.Mixer;` (line 130) from `tools/FcMainMenu.Tizen/Program.cs`,
  forced `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1
  --no-incremental -v q` (exit 0, 0 errors), reran the same filter unpiped: exit 1, Failed 2 /
  Passed 26 / Skipped 0 / Total 28 - `TizenHostLevelFrameDecaysAOneShotByTheFrameTicksOnce`
  ("the Tizen host no longer hands LevelScene its mixer", now at `SoundVoicePoolTests.cs:737`)
  and `EveryHostRunsTheLevelVoiceUpdateExactlyOncePerFrame`
  ("tools/FcMainMenu.Tizen/Program.cs: scene update False, host StepTicks False", `:672`).
  Restored with `git checkout --`; SHA-256
  `002ac7bc04455c49197d68d907deddfb3f74f66ccca2327e0ec7267a02141cc9` before and after (equal),
  forced the same `--no-incremental` rebuild (exit 0), rerun exit 0, Failed 0 / Passed 28 /
  Skipped 0. Mutation B (re-adding the `LevelTicksAdvanced -> StepTicks` subscription) was not
  re-run here; its quoted red count is from the delivering round. The full retail suite was not
  run by this worker (filtered runs only; the lead runs the full retail Assets and Gpu suites at
  the integrated head).
- Contradicting evidence: none. The delivery is intact at this base; only line pointers moved
  (re-pinned above), and the Tizen project still does not build on this Linux machine for the
  same missing-fixture reason the delivering round recorded. No audible or visual claim is made
  here: the host tests are source-wiring plus frame-path replays, not device execution, and
  Kai's TV playtest below remains unrun.

## Status (2026-12-20)

Re-verified at base `4a190bb1b1a9cc3c43110d746c24c04f0d130178` (branch `task/1222-261`, package
pkg/1222). Docs-only re-verification: no production or test file was changed; the delivery below is
confirmed present at this base. The previous round (2026-12-18, base `57aec567`, branch
`task/1222-261v`) measured the same counts and the same mutation red arm; this block supersedes its
record.

- Tizen wiring intact and byte-identical to the previous round (SHA-256
  `08b74f298a283efd3cb87d0ae6e780e8a2a43daba71c1318a657a5c5ca5cb409`):
  `tools/FcMainMenu.Tizen/Program.cs:130` still assigns `flow.Level.SfxMixer = audio?.Mixer;` in
  `StartLevelAudio` (`:122-132`), and the file contains no `LevelTicksAdvanced +=` subscription
  (the removal is documented in the comment at `:78-80`).
- Desktop parity intact, citations re-pinned after this base's boot-movie rework of
  `tools/FcMainMenu/Program.cs` (boot block now at `:20-48`): `flow.Level.SfxMixer =
  levelAudio?.Mixer;` moved `:61` -> `:65`, the no-`LevelTicksAdvanced`-step comment `:77-78` ->
  `:81-82`, and `StepMenuVoices` `:265` -> `:269`; the unused `LevelAudio.StepTicks` wrapper is
  still gone (`LevelAudio` class now at `:320`, no step method). `flow.Advance` is now called at
  `:105` (`AdvanceFrontEnd` at `:109`).
- Per-frame path, re-pinned at this base (`src/FutureCop.View/LevelScene.cs` gained 5 lines near
  `:1703`, SHA-256 `ea008e5c2017157a5e65b1ecc71744e929330402103de5c5cf4b8245b483b76b`):
  `LevelScene.SfxMixer` at `:220`; `UpdateSoundVoiceAssignments` at `:428-444` (null-mixer return
  `:430`), called once per frame at `:1845` (comment `:1844`; old `:1840` stale).
  `SoundMixer.StepTicks` at `src/FutureCop.Audio/SoundMixer.cs:1106` and `UpdateVoiceAssignments`
  at `:1129` (unchanged). `tools/FcMainMenu/MenuFlow.cs` raises `LevelTicksAdvanced` at `:1272`
  with `steps * RetailClock.LocomotionTicks`; `AdvanceSplitFrame` / `AdvanceSoloFrame` at `:1230` /
  `:1237` (unchanged).
- Tests, re-pinned in `tests/FutureCop.Assets.Tests/SoundVoicePoolTests.cs`:
  `EveryHostRunsTheLevelVoiceUpdateExactlyOncePerFrame` at `:625` (its assert message moved
  `:634` -> `:635`), `DesktopHostLevelFrameDecaysAOneShotByTheFrameTicksOnce` at `:640`,
  `TizenHostLevelFrameDecaysAOneShotByTheFrameTicksOnce` at `:690` (failure message `:700`).
  All three live in this one class in this one test project. `LevelWeapons.cs` and
  `LevelEnemyFire.cs` also changed at this base but are not cited by this todo.
- C citations re-checked in the read-only evidence repo: `gRunGameFrameLoop.c:126` `frame:`,
  `:140` `gUpdateSoundSlotTimers`, `:170` `gSetSoundSpatialMode`, `:172`
  `gUpdateSoundVoiceAssignments()`; `gUpdateSoundVoiceAssignments.c:130` entry, `:150-153` tick
  delta, `:216-225` priority decay.

Measured at this base (`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39` exported; `dotnet build
tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` exit 0, 0 errors; then `dotnet
test ... --no-build -m:1 --filter "FullyQualifiedName~SoundVoicePoolTests"`): exit 0, Failed 0 /
Passed 28 / Skipped 0 / Total 28.

Witness mutation (Mutation A exactly as quoted in `## Implementation`): deleted
`flow.Level.SfxMixer = audio?.Mixer;` (line 130) from `tools/FcMainMenu.Tizen/Program.cs`, forced
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental`
(exit 0), reran the same filter: exit 1, Failed 2 / Passed 26 / Skipped 0 -
`TizenHostLevelFrameDecaysAOneShotByTheFrameTicksOnce` ("the Tizen host no longer hands LevelScene
its mixer", SoundVoicePoolTests.cs:700) and `EveryHostRunsTheLevelVoiceUpdateExactlyOncePerFrame`
("tools/FcMainMenu.Tizen/Program.cs: scene update False, host StepTicks False", `:635`), matching
the quoted red arm and count. Restored with `git checkout --`; SHA-256
`08b74f298a283efd3cb87d0ae6e780e8a2a43daba71c1318a657a5c5ca5cb409` before and after (equal),
forced the same `--no-incremental` rebuild (exit 0), rerun exit 0, Failed 0 / Passed 28 /
Skipped 0. Mutation B (re-adding the `LevelTicksAdvanced -> StepTicks` subscription)
was not re-run here; its quoted red count is from the delivering round. The full retail suite was
not run by this worker (filtered runs only; the orchestrator runs it); the full-suite counts quoted
below are from base `736bd3c`, not this base. The delivering round's claim that the Tizen project
does not build on this Linux machine was not re-checked here.

Contradicting evidence: none. Every re-measured number agrees with the claims quoted below; only
line pointers moved (re-pinned above). No audible or visual claim is made here: the host tests are
source-wiring plus frame-path replays, not device execution, and Kai's TV playtest below remains
unrun.

## Status

Code acceptance met: the Tizen host hands the level mixer to `flow.Level.SfxMixer` on scene entry
(`tools/FcMainMenu.Tizen/Program.cs:130`) and no longer steps the level mixer from
`LevelTicksAdvanced` (`:78-80`), proven by
`SoundVoicePoolTests.TizenHostLevelFrameDecaysAOneShotByTheFrameTicksOnce` (red under both mutations)
and by `SoundVoicePoolTests.EveryHostRunsTheLevelVoiceUpdateExactlyOncePerFrame` staying green for
both hosts. The desktop level already runs the update through `LevelScene`; its unused
`LevelAudio.StepTicks` wrapper has been removed, with desktop host-wiring and frame-path mutation
proof below. Only Kai's personal playtest remains. Re-verified unchanged at base
`736bd3c` by package 1220 on 2026-12-15 with measured filtered/mutation/full-suite counts in
`### Package 1220 re-verification`; no code change was needed and the todo stays open for the
device playtest.

In-game checklist: TV device, Precinct Assault, any map; enter the level and fire until enemy fire
and the elevator/lift stop sounds play - the world SFX must be panned by the player's view and must
not stutter or repeat; then fire a weapon continuously for more than a minute and let the one-shot
voices finish - a finished voice must stay silent without cutting a newer sound short, and after a
pending rain of requests the oldest (most decayed) voice must be the one stolen, so voice steal
timing must not lag the frame clock the way locomotion-clocked decay did.

## Open

- Device playtest needed (still open at `cd239d6`): Tizen level audio (world SFX panning, voice
  decay and steal timing) is audible only on the TV device; no host test stands in for it. The
  in-game checklist in `## Status` is Kai's to run; nothing in this re-verification observes
  audio output.
- Full retail suite green at this exact base was not re-run by this worker (filtered runs only);
  the full-suite counts quoted in `## Status` are from base `736bd3c`. The lead runs the full
  retail Assets and Gpu suites at the integrated head.
- Tizen project buildability, now measured at this base (was "not re-checked" in the previous
  round): `dotnet build tools/FcMainMenu.Tizen/FcMainMenu.Tizen.csproj -c Release -m:1` exits 1
  with 18 CS0246 errors - identical count to the delivering round, delta zero - because
  `tizen/framework/*.dll` (Tizen.NUI, Tizen.Applications.Common, Tizen, Tizen.Tracer,
  Tizen.System) is not present in this worktree (5 MSB3245 unresolved-reference warnings). A
  clean Tizen build is not reproducible on this Linux machine here; the changed wiring is
  covered by the source-structure plus host-path tests instead.

## Implementation

- Desktop: `tools/FcMainMenu/Program.cs:23-32` attaches the level mixer to the scene. The host
  frame calls `MenuFlow.Advance` (`Program.cs:63-72`), which reaches `Level.AdvanceSoloFrame` or
  `AdvanceSplitFrame` (`MenuFlow.cs:1190-1202`); `LevelScene.cs:1832-1833` calls its full voice
  update after the scene sound-slot pass. `gRunGameFrameLoop.c:126-172` invokes
  `gUpdateSoundVoiceAssignments` once per game frame, and `gUpdateSoundVoiceAssignments.c:153-173,
  216-225` applies the clamped elapsed tick delta to positive priorities. Since there was no caller
  for the separate `LevelAudio.StepTicks` wrapper and calling it would add only the timer/decay
  portion a second time, it was removed, without changing mixer semantics or the front-end update.
- `SoundVoicePoolTests.DesktopHostLevelFrameDecaysAOneShotByTheFrameTicksOnce` reads the desktop
  host's wiring and replays it on the real `MenuFlow`/`LevelScene` level frame with a retail mission
  bank. This is a source-wiring plus frame-path test, not execution of the desktop X11/pw-play host.
  Six 60 Hz frames carry 30 frame ticks and nonzero locomotion ticks; the voice decays by exactly
  those frame ticks. The test now asserts both facts rather than allowing a vacuous second step.
  Filtered `FullyQualifiedName~SoundVoicePoolTests`: removal of the desktop scene mixer assignment
  failed 2/passed 26/skipped 0 (wiring and desktop frame tests); adding
  `LevelTicksAdvanced -> levelAudio.Mixer.StepTicks` failed 2/passed 26/skipped 0 (desktop voice
  priority expected 246, actual 222). After each mutation the desktop source was restored
  byte-identically (SHA-256 `ca360083c84bbb3ce4258c266a48d47202babb9091d41a627fc08327c4e607c6`),
  rebuilt and the same filter passed 28/failed 0/skipped 0.

- `tools/FcMainMenu.Tizen/Program.cs:130` (func_800462D0 wiring, `gRunGameFrameLoop.c:172`):
  `StartLevelAudio` assigns `flow.Level.SfxMixer = audio?.Mixer` right after creating the level
  `MenuAudio`, in the same place and order as the desktop host (`tools/FcMainMenu/Program.cs:40`).
  `LevelScene.UpdateSoundVoiceAssignments` (`src/FutureCop.View/LevelScene.cs:427-443`, called once
  per frame at `:1832-1833`) therefore runs the whole pass - the timer/decay part of
  `gUpdateSoundVoiceAssignments.c:130-226` plus the positional channel pass - with the frame delta
  and both split listeners, instead of returning at `:429`.
- `tools/FcMainMenu.Tizen/Program.cs:78-80`: the `LevelTicksAdvanced -> audio.StepTicks` subscription
  is removed, so the locomotion-clocked `MenuFlow.cs:629` delta no longer steps the level mixer on
  top of the scene's own per-frame pass (a doubled update decayed a 276-priority one-shot to 222
  instead of 246 over six frames, see the mutation proof below).
- `tests/FutureCop.Assets.Tests/SoundVoicePoolTests.cs:689-745`:
  `TizenHostLevelFrameDecaysAOneShotByTheFrameTicksOnce` reads the Tizen host source through the
  existing `HostVoiceUpdates` helper and replays that wiring on the production
  `MenuFlow`/`LevelScene` path, driven by `TvLevelControl.Tick` (the NUI timer). Six 16 ms timer
  frames decay a priority-276 one-shot by exactly the 30 frame ticks while the frames also carry 24
  locomotion ticks, which a `LevelTicksAdvanced` step would have added.
- Regression proof (filtered `FullyQualifiedName~SoundVoicePoolTests`, rebuilt per mutation): remove
  the `SfxMixer` assignment -> `TizenHostLevelFrameDecaysAOneShotByTheFrameTicksOnce` fails
  ("the Tizen host no longer hands LevelScene its mixer") and
  `EveryHostRunsTheLevelVoiceUpdateExactlyOncePerFrame` fails ("scene update False, host StepTicks
  False"); re-add the `LevelTicksAdvanced -> StepTicks` subscription -> the same two tests fail
  ("Expected: 246 Actual: 222" and "scene update True, host StepTicks True"). Restored
  byte-identically (`sha256 f09365d...`), rebuilt, 28/28 green.
- The Tizen project does not build on this Linux machine (no Tizen.NUI reference: 18
  `CS0246 'Window' ...` errors before and after the change, identical error set); the desktop
  `tools/FcMainMenu/FcMainMenu.csproj` builds clean, and the changed wiring is covered by the
  source-structure plus host-path test above.

### Package 1220 re-verification (2026-12-15, base `736bd3c`)

Re-verified at `git rev-parse HEAD` = `736bd3c1f3f0ac1b48f9fce0d3e62c9c0f9ef6dc` (short `736bd3c`).
The brief named `736bd3c63f5a8d0ea3f3d1f6e0d3c0d5e2bd7f28` as the base; that object does not exist in
this repository (`git cat-file` -> "could not get object info"), so everything below was measured at
the HEAD above. No production or test file was changed for this entry: it records a re-run plus the
stale line pointers that moved since the delivering round.

- Wiring, still present: `tools/FcMainMenu.Tizen/Program.cs:122-133` (`StartLevelAudio`) assigns
  `flow.Level.SfxMixer = audio?.Mixer` at `:130`, and the file contains no
  `LevelTicksAdvanced +=` subscription (the removal is documented in the comment at `:78-80`).
  Desktop parity: `tools/FcMainMenu/Program.cs:40`.
- Per-frame path: NUI `Tizen.NUI.Timer(16)` at `:96-98` -> `Tick` `:183` -> `control.Tick()`
  (`TvLevelControl`) -> `MenuFlow.Advance` -> solo/split level frame ->
  `LevelScene.cs:1832-1833` -> `UpdateSoundVoiceAssignments` (`LevelScene.cs:427-443`) ->
  `SoundMixer.UpdateVoiceAssignments` (`src/FutureCop.Audio/SoundMixer.cs:1061`), which runs the
  timer/decay part `StepTicks` (`SoundMixer.cs:1038-1044`). A null mixer returns at
  `LevelScene.cs:429`.
- C citations checked at the named lines: `gRunGameFrameLoop.c:126` `frame:` -> `:140`
  `gUpdateSoundSlotTimers(gFrameDelta)` -> `:170` `gSetSoundSpatialMode(work)` -> `:172`
  `gUpdateSoundVoiceAssignments()`, once per game frame; `gUpdateSoundVoiceAssignments.c:130` entry,
  `:150-173` tick delta (`gFrameTickCounter` minus `gLastSoundUpdateTick`, clamped to 0..0x12C),
  `:216-225` `f744->unk08 -= delta` for every positive priority; `gRunInteractiveScreenLoop.c:54-62`
  runs the same pass once per front-end frame (`:59`), which both hosts keep on
  `FrontEndTicksAdvanced`.
- Measured at this head (`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC`/`FUTURECOP_SLUS` exported, rebuilt
  then `--filter "FullyQualifiedName~SoundVoicePoolTests"`): `Passed 28, Failed 0, Skipped 0,
  Total 28`. `tools/FcMainMenu.Tizen/Program.cs` SHA-256
  `f09365dfcb3a719fe3f88cba042fa746efcb0ad572292673690540312d1bb669` before the mutations.
- Mutation A (delete `flow.Level.SfxMixer = audio?.Mixer;`, rebuild): `Failed 2, Passed 26,
  Skipped 0` - `TizenHostLevelFrameDecaysAOneShotByTheFrameTicksOnce` ("the Tizen host no longer
  hands LevelScene its mixer") and `EveryHostRunsTheLevelVoiceUpdateExactlyOncePerFrame` (Tizen:
  "scene update False, host StepTicks False").
- Mutation B (re-add `flow.LevelTicksAdvanced += ticks => audio?.StepTicks(ticks);`, rebuild):
  `Failed 2, Passed 26, Skipped 0` - the same two tests ("Expected: 246", Tizen "scene update True,
  host StepTicks True").
- Restored with `git checkout -- tools/FcMainMenu.Tizen/Program.cs`; SHA-256
  `f09365dfcb3a719fe3f88cba042fa746efcb0ad572292673690540312d1bb669` before and after, rebuilt,
  filtered rerun `Passed 28, Failed 0, Skipped 0`.
- Full retail suites at this head (same exports): Assets `Passed 5305, Failed 0, Skipped 0, Total 5305` (5 m 1 s); Gpu `Passed 144, Failed 0, Skipped 0, Total 144` (32 s).
- Line pointers corrected here because they moved: `LevelScene.cs` 351-367 -> 427-443, `:1508` ->
  `:1832-1833`, `:353` -> `:429`, `:1820-1823` -> `:1832-1833`; `SoundVoicePoolTests.cs` 681-737 ->
  689-745; `SoundMixer.cs` 941-947 -> 1038-1044, `:964` -> `:1061`; desktop `Program.cs:28` -> `:40`.
