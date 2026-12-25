## Problem

When the listener crosses the audible boundary on the tick a scene sound timer goes negative, the port decides whether to keep the slot using a fresh mix. Retail reads the channel priority already stored before that frame's voice assignment. This can change whether the slot is renewed for 300 ticks or freed immediately.

## Evidence

- PS1 `b0b3084dbdc67f316ce746b6da90429d120397e7`: `tests/host/leaf_more_harness.c:606-615` (`test_sound_channels`, `@leaf 80045768` → `gIsSoundChannelActive`) checks assignment and nonzero priority. `src/game/boot-frontend/gIsSoundChannelActive.c:42-60` reads the table without recomputing attenuation or changing voices.
- `tests/host/leaf_hw_free_a_harness.c:1235-1296` (`test_8008352C`, `@leaf 8008352C` → `gUpdateSoundSlotTimers`) pins expiry using a stubbed query. `src/game/boot-frontend/gUpdateSoundSlotTimers.c:58-79` renews or stops. `src/game/boot-frontend/gRunGameFrameLoop.c:140-172` runs this **before** `src/game/boot-frontend/gUpdateSoundVoiceAssignments.c:243-257` recalculates priorities.
- Port `5dcd5de9b63355626f956ba55cbe8dfc70848211`: `tools/FcMainMenu/MenuFlow.cs:1608` drives the solo frame. `src/FutureCop.View/LevelScene.cs:2112-2115` preserves that order, but `src/FutureCop.View/LevelSceneSoundVoices.cs:145-161` calls the binding at `src/FutureCop.View/LevelSceneSoundVoices.cs:229-235`. `src/FutureCop.Audio/SoundMixer.cs:734-745` calls `UpdatePositionalChannelMixLocked` first, which can even release a voice (`src/FutureCop.Audio/SoundMixer.cs:839-848`). The later assignment already recalculates priority at `src/FutureCop.Audio/SoundMixer.cs:1225-1248`.
- `git grep -nE '80045768|gIsSoundChannelActive' -- tests` exits 1. `tests/FutureCop.Assets.Tests/SceneSoundVoiceTests.cs:410-465` moves away well before expiry; `tests/FutureCop.Assets.Tests/SceneSoundVoiceTests.cs:469-492` stays near. Neither changes listener range only on the expiry tick.

## Task

Make the production timer callback read assigned status and stored priority under the mixer lock without a mix update. Keep attenuation in the assignment pass. Do not change channel reuse order or the scene-slot mask allocator.

## Acceptance

- Use the existing CONFT prop 143 fixture and real mixer. Render once to acquire the slot; advance solo frames without refreshing it until its timer is exactly zero. Establish nonzero priority on the preceding assignment. Move the listener out of range only for the next one-tick frame. The same owner keeps the slot at 300, even though the later assignment silences the channel.
- Conversely, establish zero priority while the slot is held, then move back in range just for expiry. The slot is freed, the owner index becomes -1 and the stopped channel is not revived. Verify by slot and channel identity, not aggregate voice count. Do not set priority or timer by hand.
- Run both C cases and the managed frame tests. Show the current eager remix fails the crossing regression and the corrected path passes after rebuild. Retain the steady-range and exact-zero controls.
