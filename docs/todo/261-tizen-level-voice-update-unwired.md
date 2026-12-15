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
  (`tools/FcMainMenu/Program.cs:28`). `LevelScene.SfxMixer` (`LevelScene.cs:219`) stays null, so
  `UpdateSoundVoiceAssignments` (`LevelScene.cs:351-367`, called once per frame at `:1508`,
  func_800462D0 of `gRunGameFrameLoop.c:172`) returns at `:353`, and the positional/session
  world-sound producers are dropped silently (`LevelScene.cs:214-218`).
- The Tizen level mixer is stepped only through
  `flow.LevelTicksAdvanced += ticks => audio?.StepTicks(ticks)`
  (`tools/FcMainMenu.Tizen/Program.cs:78`). `MenuFlow.cs:629` raises that event with
  `steps * RetailClock.LocomotionTicks` — locomotion ticks, not the frame delta — and
  `SoundMixer.StepTicks` (`src/FutureCop.Audio/SoundMixer.cs:941-947`) is only the timer/decay part
  of func_800462D0 (`gUpdateSoundVoiceAssignments.c:134-225`). The positional-channel pass is
  `UpdateVoiceAssignments` (`SoundMixer.cs:964`), which nothing calls on the Tizen level.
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

## Status

Code acceptance met: the Tizen host hands the level mixer to `flow.Level.SfxMixer` on scene entry
(`tools/FcMainMenu.Tizen/Program.cs:130`) and no longer steps the level mixer from
`LevelTicksAdvanced` (`:78-80`), proven by
`SoundVoicePoolTests.TizenHostLevelFrameDecaysAOneShotByTheFrameTicksOnce` (red under both mutations)
and by `SoundVoicePoolTests.EveryHostRunsTheLevelVoiceUpdateExactlyOncePerFrame` staying green for
both hosts. The desktop level already runs the update through `LevelScene`; its unused
`LevelAudio.StepTicks` wrapper has been removed, with desktop host-wiring and frame-path mutation
proof below. Only Kai's personal playtest remains.

In-game checklist: TV device, Precinct Assault, any map; enter the level and fire until enemy fire
and the elevator/lift stop sounds play - the world SFX must be panned by the player's view and must
not stutter or repeat; then fire a weapon continuously for more than a minute and let the one-shot
voices finish - a finished voice must stay silent without cutting a newer sound short, and after a
pending rain of requests the oldest (most decayed) voice must be the one stolen, so voice steal
timing must not lag the frame clock the way locomotion-clocked decay did.

## Open

- Device playtest needed: Tizen level audio (world SFX, voice decay and steal timing) is audible
  only on the TV device; no host test stands in for it.

## Implementation

- Desktop: `tools/FcMainMenu/Program.cs:23-32` attaches the level mixer to the scene. The host
  frame calls `MenuFlow.Advance` (`Program.cs:63-72`), which reaches `Level.AdvanceSoloFrame` or
  `AdvanceSplitFrame` (`MenuFlow.cs:1190-1202`); `LevelScene.cs:1820-1823` calls its full voice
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
  `MenuAudio`, in the same place and order as the desktop host (`tools/FcMainMenu/Program.cs:28`).
  `LevelScene.UpdateSoundVoiceAssignments` (`src/FutureCop.View/LevelScene.cs:351-367`, called once
  per frame at `:1508`) therefore runs the whole pass - the timer/decay part of
  `gUpdateSoundVoiceAssignments.c:134-225` plus the positional channel pass - with the frame delta
  and both split listeners, instead of returning at `:353`.
- `tools/FcMainMenu.Tizen/Program.cs:78-80`: the `LevelTicksAdvanced -> audio.StepTicks` subscription
  is removed, so the locomotion-clocked `MenuFlow.cs:629` delta no longer steps the level mixer on
  top of the scene's own per-frame pass (a doubled update decayed a 276-priority one-shot to 222
  instead of 246 over six frames, see the mutation proof below).
- `tests/FutureCop.Assets.Tests/SoundVoicePoolTests.cs:681-737`:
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
