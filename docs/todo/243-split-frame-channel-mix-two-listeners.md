## Problem

The per-frame positional channel pass recomputes every tracked channel's volume and pan from player 1
listener only: `SoundMixer.UpdateVoiceAssignments` takes one `(listenerX, listenerZ, listenerAngle)`
triple and calls the single-listener `SpatialSound.ComputeAttenuation`. Retail's
`gUpdateSoundVoiceAssignments` (func_800462D0) calls `gComputeSpatialSoundAttenuation`, which in a
split session measures both listener records, keeps the louder attenuation and stores both XZ delta
pairs for the pan. A channel that is loud for player 2 and out of range for player 1 is therefore
dropped by the port after the first frame, and a channel audible for both is underplayed.

## Evidence

- Original: `gUpdateSoundVoiceAssignments.c:247-252` walks the channel queue tail to head and calls
  `gComputeSpatialSoundAttenuation(channel->unk0C, channel->unk10, &channel->unk14, 0)` for every
  channel, then derives `channel->priority = channel->unk14 + (banks[channel->slot].unk13 << 4)` (or 0
  when inaudible). `:300` (already voiced) and `:328` (voice just started) call
  `gComputeSpatialSoundPan(&channel->unk14)` before `gUpdateSoundVoiceMix`/`gPlayNextBankSample`.
- Both listeners come from `gComputeSpatialSoundAttenuation.c:125-160`, case 2 of
  `gSoundSpatialMode` (D_8009F734): `gPositionAngleTable[0]`/`[1]` (D_800A1920) supply the two
  listener XZ pairs, the cut is `d0 > 0x1FFFF && d1 > 0x1FFFF`, and the volume is the greater of the
  two attenuated values (`value1 - (((value1 - value0) >> 31) & (value1 - value0))`). Case 1
  (`:93-120`) measures `gPositionAngleTable[0]` only, which is what the port implements.
- The emission path already does this: `SoundMixer.PlayPositionalCore`
  (`src/FutureCop.Audio/SoundMixer.cs:541-570`) branches on `SoundSpatialMode == 2` and both listener
  arguments, calling the two-listener `SpatialSound.ComputeAttenuation`
  (`src/FutureCop.Audio/SpatialSound.cs:121-144`) and `ComputePan` with both angles.
  `LevelScene.PlayWorldSound` (`src/FutureCop.View/LevelScene.cs:262-276`) supplies
  `SoundListener`/`SecondSoundListener` in a two-player session.
- The per-frame pass does not: `LevelScene.UpdateSoundVoiceAssignments`
  (`src/FutureCop.View/LevelScene.cs:349-356`) passes one listener, and
  `SoundMixer.UpdateVoiceAssignments` (`src/FutureCop.Audio/SoundMixer.cs:957-1020`) uses the
  single-listener overload at `:975` and `:1005`.
- Pre-existing, not a PR #67 regression: the channel allocation/position path is player 1 only too -
  `ObjectRegistry.AllocPositionalSoundChannel`/`SetSoundChannelPosition`
  (`src/FutureCop.View/LevelScene.cs:304-319`) and `UpdatePositionalChannelMixLocked`
  (`src/FutureCop.Audio/SoundMixer.cs:597-610`) take one listener, while retail reaches the same
  case-2 function from `gAllocPositionalSoundChannel` and the position setter. This todo fixes the
  per-frame pass; the alloc/position pair is the same defect on another call site.

## Task

Give the per-frame positional channel pass both listener records in a split session: thread the
second listener (X/Z and view yaw) through `LevelScene.UpdateSoundVoiceAssignments` into
`SoundMixer.UpdateVoiceAssignments`, and use the two-listener `ComputeAttenuation`/`ComputePan` when
`SoundSpatialMode == 2` and a second listener exists, exactly as `PlayPositionalCore` already does.
Keep the case-1 single-listener path for solo frames, keep the volume/priority arithmetic of
`gUpdateSoundVoiceAssignments.c:250-262` (greater volume, `priority = volume + slotTimes16`), the
tail-to-head rebuild and the 8-active-channel cap unchanged.

## Acceptance

- A production-path test in a two-player session tracks a positional channel whose source is beyond
  `0x1FFFF` of player 1's listener and within range of player 2's: the channel keeps a non-zero
  priority and a non-zero attenuated volume after the per-frame pass, and is red when the second
  listener is dropped.
- A channel audible for both listeners gets the greater of the two attenuations and a pan computed
  from both delta pairs (`gComputeSpatialSoundAttenuation.c:150-158`, `gComputeSpatialSoundPan`).
- A solo frame keeps the single-listener result bit for bit: the existing `SoundVoicePoolTests`
  assertions stay unchanged and green.
- Mutation: passing only the first listener (or the first listener's angle for the pan) turns the new
  regression red.
- Full retail Assets and Gpu suites green, 0 failed, 0 skipped.
