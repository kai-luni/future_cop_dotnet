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

## Open

- Device playtest needed: Tizen level audio (world SFX, voice decay and steal timing) is audible
  only on the TV device; no host test stands in for it.
