## Problem

In split stereo, a player's death cue loses the emitting player's identity and defaults to centre. Retail uses the owner's mode for non-positional effects. This is the origin branch, not distance attenuation (#197) or world-source pan.

## Evidence

- C: `src/game/gameplay-ai/gRetirePlayerUnit.c:100` passes (0x41, o). In `src/game/platform/`, `gPlayNonpositionalSoundEffect.c:42-46` (func_80046C84) supplies zero coordinates and the owner; `gPlaySpatialSoundBankSlot.c:79-85` passes that owner to attenuation. `gComputeSpatialSoundAttenuation.c:25-32,69-86` (func_800458E8) reads the signed byte at **data** +0xC1 through the entity's +0xAC pointer, only for mode 2, stereo enabled and a non-null owner.
- `tests/host/leaf_runtime_test.sh`, `leaf_runtime_harness.c:1902,1965-1991` (@leaf 800458E8) pins the origin cases.
- Port: `src/FutureCop.Game/PlayerUnit.cs:131,216` exposes SlotC1 and passes the unit to Sound. `src/FutureCop.View/LevelScene.cs:2123,2168,2354` discards it. `src/FutureCop.Audio/SoundMixer.cs:230` defaults PlayEffect to 64; `SpatialSound.cs:118-119` also centres origin coordinates.
- `git grep -nE 'OriginPan|PlayEffectForPlayer' -- tests` is empty. `PlayerHitFeedbackSceneTests.cs:111-135` checks cue identity, while `SplitWorldSoundTests.cs:18-19` explicitly excludes the origin mix.

## Task

Forward the real player mode on the death-effect path and apply the retail origin rule before sample start. Keep anonymous effects centred. Do not infer ownership from coordinates or use the world-source pan formula.

## Acceptance

- Trigger first retirement in an active split session separately for each side. The recorded 0x41 effect must pan to 0 for mode 0 and 127 for mode 1. Removing owner forwarding must fail the scene test.
- Transfer the host origin vectors: other modes of the owner, absent owner, stereo disabled or solo give 64. Use full master volume, no distance calculation and no subsequent pan recomputation. Preserve the existing death gate and non-origin attenuation.
