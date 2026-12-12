## Problem

Retail allocates sound voices from a 24-voice pool with per-sample-bank caps and a priority steal. The
port's mixer caps at 16 voices and evicts the first one-shot it finds. When many sounds overlap, the
port drops or keeps different sounds than retail.

## Evidence

- Original:
  - `gInitSoundPools.c:74,81` links 0x18 voices.
  - `gAllocPrioritySoundVoice.c:59-107` (func_80046B04): priority = arg0 + (arg1 << 4).
    - For slot 0xFF or a bank below its cap (`bank->voices < bank->unk14`, `:70`), it pops a free
      voice; when none is free it steals the head of D_8009F744 only if `node->time < value` (`:74`).
    - Otherwise it steals the bank head only when lower and (pan == 1 or it has a successor) (`:81`).
    - A voice with pan 1 gets +0x64 priority.
  - C host: `leaf_runtime_harness.c:1321` (`@leaf 80046B04`), `leaf_century_b_harness.c:823`
    (`@leaf 80046870`), `leaf_a2_harness.c:253` (`@leaf 8004665C`).
- Port: `SoundMixer.MaxVoices = 16` (`src/FutureCop.Audio/SoundMixer.cs:16`).
  `PlayOneShotEntryLocked` (`:526-540`) evicts `_voices.FindIndex(v => v.IsOneShot)` with no priority
  or bank cap. The same pattern is at `:595-597` and `:647-649`.
- Todo 128 recorded the 24-vs-16 difference as an observation only (`128-…md:78-80`).

## Task

Port the voice pool of func_8004665C/80046698/80046870/80046B04: 24 voices, priority value and pan-1
bonus, per-bank cap from the bank entry, and the two steal rules. Keep the port's weapon loops and
entity loops on the class lists retail uses.

## Acceptance

- The transferred `@leaf 80046B04` vectors pass through `SoundMixer` (free pop, bank cap, global
  steal lower/higher, bank-head steal with pan 1 / successor, generation wrap).
- A scene test that starts more than 16 overlapping one-shots through `LevelScene.PlayWorldSound`
  keeps the retail set.
- Mutation: restoring 16 / first-one-shot eviction turns it red.
- `ArmyFireSoundTests` is updated without weakening (its `MaxVoices` loop at `:180-187`).
- Full retail suite green, 0 failed, 0 skipped.

## Open

- Four existing test assertions in forbidden files contradict retail `func_80046B04` + `func_800462D0`
  (see `## Blocked`); decision needed from lead on updating those four test sequences/expectations.
- Full retail Assets suite green (0 failed, 0 skipped) once those four test expectations match retail.

## Status

BLOCKED: four existing test assertions contradict retail (task/1212b-234r).

Ported the remaining voice-release and per-frame priority-decay paths of `func_800462D0`
(`gUpdateSoundVoiceAssignments.c:134-351`) and `func_80047690` (`gSetAudioPlaybackEnabled.c:31-39`),
and wired `LevelScene.AdvanceFrame` at the original frame point (`gRunGameFrameLoop.c:172`):

- Retail PS1 has no SPU hardware voice-end polling (`SpuGetAllKeysStatus` / `ENDX`) or automatic
  one-shot expiry (`asm/us/main.s` only has the 9 `jal func_80046698` sites in `func_800457B8`,
  `func_800462D0` x2, `func_80046A34`, `func_80046B04`, `func_80046E88`, `func_80046F9C`, and
  `func_80047554` x2).
- `func_800462D0` decays `D_8009F744` (`gVoicePriorityList`, class != 0 && != 2) priorities by
  clamped `delta` (0..0x12C) while `Priority > 0` (`gUpdateSoundVoiceAssignments.c:216-225`), expires
  player weapon-loop slots after grace + 30 ticks (`:180-211`), and caps tracked positional channels
  at `active < 8` (`:228-351`) while re-bucketing changed bank priorities (`:304-308`).
- `tests/FutureCop.Assets.Tests/SoundVoicePoolTests.cs` now has 20/20 green (15 from attempt 1 +
  5 new regressions for priority decay, frame-loop weapon-loop expiry, and the 8-channel positional cap),
  and `ArmyFireSoundTests.cs:87` (`recordId: 7`) now passes because the 3 earlier bank-0x89 voices
  decay below `175` over the 401 frames (3216 ticks) before record 7 fires.

## Blocked

Four existing test assertions remain red because their exact call sequences drop the extra/blocked
plays in retail (where no SPU auto-expiry exists and `D_8009F744` only decays across frames):

- `tests/FutureCop.Assets.Tests/OriginPanTests.cs:118-135` (fails at `:121`):
  `MixerPlayEffectForOwnerAppliesTheOriginPanOnlyInStereoTwoListenerFrames` calls
  `PlayEffectForOwner(0x41, ...)` 6 times back-to-back with 0 ticks elapsed. In `CONFT.MIS`, id `0x41`
  is bank `0x8C` (`unk13 = 7, unk14 = 2`). Calls 1-2 fill `bank->voices = 2` with `time = 0x40 + 0x70 + 0x64 = 276`;
  call 3 arrives with `value = 176`, `276 < 176` is false (`gAllocPrioritySoundVoice.c:70,81`), so retail drops calls 3-6.
- `tests/FutureCop.Assets.Tests/SplitWorldSoundTests.cs:210`:
  `MixerPlayPositionalEffectUsesSplitPanOnlyInSpatialMode2AndKeepsOriginAtCenter` calls
  `PlayPositionalEffect(0x2F, ...)` 4 times back-to-back with 0 ticks elapsed. In `CONFT.MIS`, `0x2F`
  (`Effect` table) is bank `0x4B` (`unk13 = 7, unk14 = 3`). Calls 1-3 fill `bank->voices = 3` (`time = 271, 271, 276`);
  call 4 arrives with `value = 59 + 112 = 171`, `271 < 171` is false (`:70,81`), so retail drops call 4.
- `tests/FutureCop.Assets.Tests/WeaponSoundTests.cs:234` (invoked from `:248`):
  `MenuAndWeaponEventsReachMixersAcrossSceneTransitions` calls `MenuFlow.HandleKey` synchronously with
  0 ticks elapsed, triggering `MenuSoundMove` (`0x47`) 5 times on `FE.MIS`. In `FE.MIS`, `0x47` is
  bank `0x02` (`unk13 = 7, unk14 = 4`). Calls 1-4 fill `bank->voices = 4` (`time = 276`); call 5
  arrives with `value = 176`, `276 < 176` is false (`:70,81`), so retail drops the 5th play.
- `tests/FutureCop.Assets.Tests/ArmyFireSoundTests.cs:196-197`:
  `FreeStandingUnitFireStillStartsAVoiceWithThePlayerWeaponLoopsActive` fills 3 weapon loops + 21
  class-1 fillers (`vol = 1, unk13 = 7`, `time = 1 + 112 + 100 = 213`) and steps `LevelScene` for
  record 77 (`0x4E`, `unk13 = 7`). Record 77 fires at frame 0 (`BroadcastMessage6`, before `func_800462D0`
  at `gRunGameFrameLoop.c:172` runs, and even after 1 frame `213 - 8 = 205 >= 175`) with `vol = 63`
  (`value = 63 + 112 = 175`). At `D_8009F744` head `213 < 175` is false (`gAllocPrioritySoundVoice.c:74`),
  so retail drops `0x4E` on frame 0.
