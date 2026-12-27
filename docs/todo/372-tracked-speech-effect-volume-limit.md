## Problem

Starting a nonzero tracked voice sets `HalfVolumeLimit`, but the effect mixer still computes gains from the full level. Simply halving the master output would also attenuate voices the original deliberately leaves alone on entry.

## Evidence

- PS1 `b0b3084d`: `src/game/platform/gComputeTrackedVoiceVolume.c:32-45` enables the limit for nonzero volume. Under `src/game/boot-frontend/`, `gEnableHalfVolumeForSoundVoices.c:30-35` refreshes the normal and class-2 lists; `gClearVolumeLimitAndRefreshVoices.c:32-40` clears first and also walks the priority list. `gUpdateSoundVoiceListMix.c:4-10,35-43` skips byte +5 equal to -1. That byte is the saved base in `gSetSoundVoiceMixParameters.c:4-10,36-45`, not the already reduced +4. `gPlayNextBankSample.c:56-64` submits the adopted mix; `gUpdateSoundVoiceAssignments.c:301-302,321-330` refreshes and starts positional voices.
- `tests/host/leaf_flow_harness.c`: `test_voice_volume` (`@leaf 80045050`, 360-378), `test_half_volume` (`@leaf 800452D4`, 501-532), `test_list_mix` (`@leaf 8004530C`, 535-568), `test_clear_limit` (`@leaf 80045370`, 571-600) and `test_voice_mix` (`@leaf 80047800`, 928-955; `src/game/platform/gUpdateSoundVoiceMix.c:38-42`). Pair the recorded calls with `tests/host/leaf_a2_harness.c:448-464` (`t_sound`, `@leaf 800477D8`): 100 becomes 50, base stays 100.
- Port `53e9b96e`: `src/FutureCop.View/LevelScene.cs:488-489,512-517` starts speech and updates voices. `src/FutureCop.Audio/SoundMixer.cs:1722-1731,1771,1839-1845` toggles the selector; `:1062-1076,1285-1299` uses unreduced volumes for new samples and existing positional voices. `:2148-2159,2215` consumes the resulting gains.
- `git grep -nE 'gSetSoundVoiceMixParameters|800477D8|gUpdateSoundVoiceListMix|8004530C|gEnableHalfVolumeForSoundVoices|gClearVolumeLimitAndRefreshVoices' -- tests` exits 1. `git grep -n 'HalfVolumeLimit' -- tests` finds five selector assertions in `PortraitPlaybackResidualTests.cs:125`, `RetailSoundTests.cs:124,132` and `SoundInitStateTests.cs:85,90`, not the overlapping effect gains.

## Task

Port the selector-driven effect voice refresh and base/effective volume split. Preserve priority, pan, cursor and playback position. Keep the VAGM channel-setting path and portrait delivery timing out of scope.

## Acceptance

- Use a real bank, a live positional channel (`tests/FutureCop.Assets.Tests/SoundVoicePoolTests.cs:404-415`) and a separate class-1 one-shot. Follow `RetailSoundTests.cs:117-132` with stream 39, flag 18 clear and the SPU base present. Check the deadline itself and one tick later while the effects are still playing. Observe the actual gains (`src/FutureCop.Audio/SoundMixer.cs:2289-2295`) and non-silent mixed samples, not only `LastPlay` or the selector.
- On entry refresh the eligible class-0 voice, not an already playing priority voice. A newly mixed effect under the limit uses `base >> 1`. Repeated refresh must not halve twice. Clearing restores saved levels, including a priority voice started under the limit. Check zero voice volume and unset +5 as negative controls; distinguish unmodeled hardware voices from live samples.
- Replay the C cases and demonstrate failure with the limit ignored and with restoration disabled. Restore byte-for-byte, rebuild and rerun green.
