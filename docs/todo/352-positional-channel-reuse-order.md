## Problem

After two positional sounds stop, the next sound can get a different channel index from retail. The port picks the lowest vacant index; retail reuses the most recently released channel. A single vacant slot hides the difference.

## Evidence

- PS1 `b0b3084dbdc67f316ce746b6da90429d120397e7`: `tests/host/leaf_thirty_harness.c:144-167` (`test_sound_lists`, `@leaf 8004582C` → `gInitSoundChannelList`) and `src/game/boot-frontend/gInitSoundChannelList.c:43-60` establish the ascending 30-entry chain. `tests/host/leaf_fifty_b_harness.c:576-599` (`test_sound_units`, `@leaf 80045548` → `gReleaseSoundChannel`) and `src/game/boot-frontend/gReleaseSoundChannel.c:46-65` unlink and prepend; the reset branch tests the count **before** decrement.
- `src/game/platform/gAllocPositionalSoundChannel.c:49-74` pops the head only after lookup and capacity checks; `src/game/platform/gStopSoundChannelByIndex.c:48-64` guards repeated stops. See `tests/host/leaf_hw_free_b_harness.c:1670-1724` (`test_80045678`, `@leaf 80045678`) and `tests/host/leaf_hw_free_b_harness.c:1732-1772` (`test_800457B8`, `@leaf 800457B8`).
- Port `5dcd5de9b63355626f956ba55cbe8dfc70848211`: `src/FutureCop.Game/MapObjectRegistry.cs:1429-1445` stores and stops mover channels through `src/FutureCop.View/LevelScene.cs:403-411`. `src/FutureCop.Audio/SoundMixer.cs:675-702` scans from zero; `src/FutureCop.Audio/SoundMixer.cs:768-780` removes the queue entry without preserving release order.
- `git grep -nE '80045548|gReleaseSoundChannel|8004582C|gInitSoundChannelList' -- tests` exits 1. `tests/FutureCop.Assets.Tests/PositionalChannelTableTests.cs:88-126` reuses index 1 while 0 remains occupied. The lowest free **scene slot** in `tests/FutureCop.Assets.Tests/SceneSoundVoiceTests.cs:457-465` is a different allocator.

## Task

Preserve channel free-list order across allocation, stop and pool resets (`src/FutureCop.Audio/SoundMixer.cs:345-360` and `src/FutureCop.Audio/SoundMixer.cs:1343-1366`). Leave the scene mask, voice stealing and activity queries alone.

## Acceptance

- With a valid tracked sound and distinct owners, drive the wired registry allocation/stop callbacks. Obtain 0, 1, 2; stop 0 then 1, repeat the stop of 1, and verify the next indices are 1 then 0, with 2 still owned. Reverse the release order as a control. Check actual owner associations and that stopping the reused channel leaves its neighbour intact.
- Check initial and reset order through 29, rejection at capacity and no consumption on failed lookup. Keep the harness's inconsistent zero-count release separate from normal gameplay.
- Run the cited C cases and managed regressions. Demonstrate red with the current lowest-index scan and green after the fix and rebuild.
