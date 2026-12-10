## Problem

A two-player simulation already has both player records, but a positional one-shot still uses a single listener. A source near player 2 can be culled or made too quiet because only player 1 is measured. This concerns volume and audibility, not rendering a second view.

## Evidence

- C: `src/game/boot-frontend/gRunGameFrameLoop.c:143-172` fills up to two position/angle records and publishes the count. `src/game/boot-frontend/gSetPositionAngleEntry.c:32-40` copies the selected world position. In mode 2, `src/game/platform/gComputeSpatialSoundAttenuation.c:125-160` (`func_800458E8`) compares both distances, rejects only when both are outside `0x1FFFF` and uses the greater attenuated volume.
- `tests/host/leaf_runtime_harness.c:1993-2025` (`@leaf 800458E8` at `:1902`, `tests/host/leaf_runtime_test.sh`) supplies controlled distance returns. With master volume 100, `(0x10000,0)` and the reverse produce 100; `(0x1FFFF,0x20000)` produces 1; two out-of-range distances are silent.
- Port: `src/FutureCop.View/LevelScene.cs:210-235,1239-1245` starts world SFX with one listener even though the split frame requires a second player. `src/FutureCop.Audio/SoundMixer.cs:269-271` and `src/FutureCop.Audio/SpatialSound.cs:72-100` accept one listener. `git grep -nE 'SoundSpatialMode|800458E8|two.listen|dual.listen' -- tests` finds initialization and one-listener coverage, not mode-2 attenuation. `tests/FutureCop.Assets.Tests/ArmyFireSoundTests.cs:70-106` supplies a real CONFT positional one-shot producer and reads mixer playback records.

## Task

Wire the existing two-player simulation's two live position records into mode-2 distance attenuation for non-origin positional one-shots. Keep solo mixing unchanged. Do not implement split pan, tracked loops, origin special cases or the second viewport (todo 156) as part of this task. Todo 85's existing single-listener producers and tests remain in place.

## Acceptance

- Transfer the C volume and silence vectors, either at the distance-to-volume seam or with axial coordinate deltas independently checked by the production distance helper; do not treat stubbed distances as coordinates.
- In a CONFT split-frame regression, adapt the army-fire fixture at `tests/FutureCop.Assets.Tests/ArmyFireSoundTests.cs:140-178`. Preserve its engagement target and place the live second player within audible range and the first player more than `0x1FFFF` away from the source. Assert that the real producer's identified positional one-shot reaches the mixer and starts. Obtain listener positions from the actual split session, not a test-only mixer injection. Test the both-outside boundary separately so absence of a fire event cannot pass as audio rejection.
- Mutating the mix to ignore listener 2 or to prefer the quieter result breaks coverage. Cite `func_800458E8`; retain the solo positional audio regressions.
