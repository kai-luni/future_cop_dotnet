## Problem

Changing the VAGM volume on an already primed mixer updates the setting but leaves both channel mixes at their initialization values. The original updates those records even before it checks for a live hardware voice.

## Evidence

- PS1 `b0b3084d`: `src/game/platform/gSetVagmVolumeSetting.c:42-54` clamps and forwards the stored value. `src/game/platform/gSetVagmAudioStreamVolume.c:31-42` gates on command state and selects stereo or mono pans. `src/game/boot-frontend/gApplyStreamChannelMix.c:68-96` stores before the active/voice checks via `src/game/platform/gStoreStreamChannelMix.c:60-101`.
- C cases: `tests/host/leaf_flow_harness.c:479-498` (`test_vagm_volume`, `@leaf 80045238`), `tests/host/leaf_vsound_r5_harness.c:321-360` (`test_set_vagm_volume`, `@leaf 80024730`), `tests/host/leaf_entity_harness.c:462-500` (`test_stream_mix`, `@leaf 8002283C`) and `tests/host/leaf_more_harness.c:499-510` (`test_audio_records`, `@leaf 800227BC`). The raw forwarding probes are below the public setter's clamp.
- Port `53e9b96e`: `tools/FcMainMenu/MenuFlow.cs:301-314` calls `SetVagmVolumeSetting` for row 2. `src/FutureCop.Audio/SoundMixer.cs:313-316` only stores the scalar; `:1572-1599,1612-1626` sets command state and both mix tuples during priming. `src/FutureCop.View/PortraitPlayback.cs:443-459` drives stream start and block delivery. These are separate callers, not proof that the menu and a mission share a mixer.
- `git grep -nE 'gSetVagmAudioStreamVolume|80024730|gStoreStreamChannelMix|800227BC|gApplyStreamChannelMix|8002283C' -- tests` exits 1. `git grep -n 'VagmChannelMix' -- tests` finds only `tests/FutureCop.Assets.Tests/RetailSoundTests.cs:222-223,232-233`: initial stereo and mono tuples. The setter at 199-201 uses a different mixer from `priming` at 206.

## Task

Implement the missing setter-to-channel update on the same `SoundMixer`. Preserve the original function boundaries, channel order and current stereo selector. Limit this to the modeled VAGM channel state, not SPU emulation, movie audio or portrait I/O scheduling.

## Acceptance

- In command state zero a setter changes the clamped setting only. With volume `0x40`, start via `StartVagmAudioStream(1, true, true, false)` and two successful `QueueVagmBlock` calls; prove `VagmCommandState == 1` before setting again. Do not initialize a second mixer or write the state by hand.
- Check both channels after each update: stereo pans 0 then `0x7F`, mono `0x40` twice. Transfer setter inputs -1, `0x40`, `0x80` and `0x7F`. Switch to mono between the last two requests: both clamp to `0x7F`, but the second must still refresh the pans. Do not reset the ring, call gate or running stream.
- Show the stale tuples on the base, green after the fix and red when the live refresh is removed. Restore exactly and rebuild. Report hardware-only submissions separately; no audible playback claim from tuple assertions.
