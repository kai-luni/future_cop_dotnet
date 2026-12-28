## Problem

A spinning, animated prop can move its sound source when its model frame changes. The port rotates the first frame's centre even when it draws another frame. JOKE has different centres on consecutive frames; the audible impact is not established.

## Evidence

- PS1 `b0b3084d`: `src/game/renderer-scene/gDrawCellWindowModels.c:149-184,224-238` (`func_80084398`) sets the frame before transforming the sound point at `model->unk34 + (unk48 << 4) + 8` when spin and voice are nonzero. `src/game/boot-frontend/gAssignSceneSoundVoice.c:66-99` (`func_8008363C`) passes the resulting X/Z to both allocation and spinning refresh.
- `tests/host/leaf_core_harness.c:245-282,308-326`, `test_scene_voice`, `@leaf 8008363C` pins coordinate forwarding, the slot and the refresh gate, not which frame supplied the point.
- Disc `build/disc/files/PA/JOKE.MIS` (5136384 bytes): Cact 134 at `tACT+8 = 0x1A987C` has flags `0x40`, rate 15, spin 1, voice `0x55` and Cobj 60. Its `3DBB` chunk at `0x193EC0` has signed centres `(0,846,9)` and `(-36,846,9)` at chunk +16 and +32. See `src/FutureCop.Assets/MisFile.cs:267-276` for the managed layout.
- Port `53e9b96e`: `src/FutureCop.View/LevelScene.cs:5748-5761` selects the frame but passes only the prop to `AssignSceneSoundVoice`. `src/FutureCop.View/LevelSceneSoundVoices.cs:198-202,236-244` supplies only time; `src/FutureCop.Game/MapObjectRegistry.cs:694-700,748-751` reads `frames[0]`.
- `git grep -nE 'SoundPosition.*(CurrentFrame|FrameBounds)|[Ss]pin.*[Vv]oice.*[Ff]rame|[Vv]oice.*[Ff]rameBounds' -- tests` exits 1. `tests/FutureCop.Assets.Tests/SceneNodeAnimationTests.cs:94-103` counts JOKE animations; `tests/FutureCop.Assets.Tests/SceneSoundVoiceTests.cs:346-407` changes the listener on CONFT, not the animated source frame.

## Task

Use the selected frame's first-part bound centre and the drawn node rotation for the spinning voice position. Keep the spawn position for non-spinning nodes. Do not change the static cell bounds, timer cadence or mixer allocation policy.

## Acceptance

- Attach a walker near JOKE 134, bind a working level sound bank and listener, and render through `LevelScene.Render`. Prove band admission, actual model submission and successful channel allocation. At clocks 19 and 20 assert frames 0 and 1 (delay `300 / 15`), then compare source X/Z against an independent PS1 transform of the disc centres at each clock. At 20 explicitly distinguish frame 0 transformed with the **same** rotation.
- Verify the existing slot refreshes to 900 without reallocation and the channel receives the new point. In a fresh scene first drawn at 20, verify the allocation itself uses frame 1. Retain the zero-spin no-position-update control from the leaf.
- Forcing frame zero only in the sound calculation must turn the coordinate check red; restore exactly, rebuild and rerun green. Keep any listening verdict separate.
