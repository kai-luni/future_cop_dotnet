## Problem

The port plays every sound effect at the raw mixer maximum `0x7F` and attenuates positional
sounds against `0x7F`, while retail initialises all three volume words to `0x40` and attenuates
against that word. Every SFX voice in a mission therefore starts twice as loud as on the
console, and the positional falloff is measured against the wrong ceiling.

## Evidence

- C: `src/game/platform/gInitSoundState.c:48-50` (`func_80044F8C`) calls
  `gSetSfxVolume(0x40)`, `gSetVagmVolumeSetting(0x40)` and `gSetVoiceVolume(0x40)`; `:52-54` then
  sets `gVolumeLevels[0] = -1`, the stream flag to 0 and the processing flag to 1.
  `src/game/platform/gSetSfxVolume.c:31-40` clamps to `0..0x7F` and stores the word in
  `D_8009F330` (`gMusicVolume`), which `src/game/platform/gComputeSpatialSoundAttenuation.c:11-19`
  multiplies into every attenuation branch.
- C host: `tests/host/leaf_spu_r3_harness.c:383`, marker `@leaf 80044F8C`, pins the exact
  six-call sequence `(1, 0, 0x40, 0x40, 0x40, no arg)` plus the slot head -1 and both flags.
- Port: `src/FutureCop.Audio/SoundMixer.cs:156,167,430,482` default `volume = 0x7F`, and
  `:191,201,247,266` default `masterVolume = 0x7F` for every positional entry;
  `src/FutureCop.Audio/SpatialSound.cs:72` takes that value as the attenuation bound. The only
  place the retail `0x40` appears is `src/FutureCop.View/LevelScene.cs:1251`
  (`ScriptVoiceVolume`), a constant for the script-event ring gate, not the mixer.
  `git grep -n 'func_80044F8C' -- src tools tests` and
  `git grep -n 'gInitSoundState' -- src tools tests` on the base return only two comments in
  `LevelScene.cs`; there is no port of the initialiser.

## Task

Port `func_80044F8C` as the mixer's initial state: the three clamped volume words with `0x40`,
`gVolumeLevels[0] = -1`, the stream flag clear and the processing flag set. Route the SFX and
positional entries through the `D_8009F330` word instead of the `0x7F` default, leaving the
volume setters (`func_800451F8`, `func_80045238`, `func_80045294`) callable so an options screen
can change them later. Do not add an options UI.

## Acceptance

- Reproduce the `@leaf 80044F8C` call sequence and the three clamps (negative to 0, `0x80` and
  above to `0x7F`) against `func_800451F8`, `func_80045238` and `func_80045294`.
- Drive one nonpositional and one positional play through the production scene entry after the
  initialiser ran and assert the recorded `SoundPlay.Volume` is the `0x40`-based value, not
  `0x7F`; a positional play at the far end of the range must reach 0 exactly at the C cut-off.
- The old code fails both assertions, because the mixer defaults and the attenuation bound stay
  at `0x7F` without the initialiser.
