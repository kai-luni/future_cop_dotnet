## Problem

`SoundMixer.SetStereoSoundMode` stores the stereo flag but does not immediately refresh the VAGM channel mixes. Retail reapplies the current music volume after changing the mode, so a running stream's pans change without another volume request.

## Evidence

- PS1 `b0b3084dbdc67f316ce746b6da90429d120397e7`: `src/game/platform/gSetStereoSoundMode.c:34-37` (`func_800451B4`) stores `enable != 0`, then calls `func_80024730(gMusicVolumeSetting)`. `gSetVagmAudioStreamVolume.c:31-42` applies the current volume to channels 0/1 with stereo pans 0/0x7F or mono pans 0x40/0x40 when the stream is active.
- Port `0794abc1f8c83e5d48c7287c9925a05f5574fa1f`: `src/FutureCop.Audio/SoundMixer.cs:322-323` only stores the flag. TODO 371 wired `SetVagmVolumeSetting` at `:331-339` to `SetVagmAudioStreamVolume`, the port of `func_80024730` at `:1555-1573`.
- `tests/FutureCop.Assets.Tests/RetailSoundTests.cs:291-298` toggles mono and then re-submits `0x7F` to prove `SetVagmVolumeSetting` refreshes an unchanged clamped value; it does not assert the immediate refresh on the toggle.

## Task

After the stereo flag store, call the existing `SetVagmAudioStreamVolume` with the current `VagmVolumeSetting`, matching `func_800451B4`. Keep the stream gate, volume and existing stereo-switch behavior unchanged.

## Acceptance

- With an active VAGM stream and a nonzero current `VagmVolumeSetting`, toggle mono and stereo through `SetStereoSoundMode` without re-submitting the volume. Assert both channel mixes immediately use the current volume and the C-derived pans in both directions. Preserve the existing `RetailSoundTests` unchanged-clamped-volume refresh check.
- Removing the refresh call must fail the new regression. Restore byte-identically, rebuild and rerun green. The stereo-switch acceptance in TODO 391 must keep passing.
