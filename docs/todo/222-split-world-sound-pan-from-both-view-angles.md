## Problem

A split-screen world sound can be audible because of P2 yet be panned entirely from P1's viewpoint. The previous attenuation work (#197) explicitly excluded stereo pan. This task covers audible non-origin one-shots only.

## Evidence

- C: `src/game/boot-frontend/gRunGameFrameLoop.c:150-164` records each listener's angle. `src/game/platform/gComputeSpatialSoundAttenuation.c:125-159` retains both relative vectors; `gComputeSpatialSoundPan.c:40-54` (func_800460D4) rotates each by its own angle, clamps each contribution and then clamps the sum.
- `tests/host/leaf_flow_test.sh`, `leaf_flow_harness.c:684-740` (@leaf 800460D4) checks the rotation calls, shifts, clamps and computed flag. Its rotation is stubbed; the arithmetic examples use post-rotation X values.
- Port: `src/FutureCop.View/LevelScene.cs:237-241` passes only P2 X/Z. `src/FutureCop.Audio/SpatialSound.cs:121-137,163-166` discards P2's delta after attenuation and implements single-view pan. `SoundMixer.cs:429-443` uses only the first angle.
- `git grep -nE 'ComputeSplitPan|secondListenerAngle' -- tests` is empty. `SplitWorldSoundTests.cs:231,265` explicitly expect P1-only pan; `PositionalWorldSoundTests.cs:148-156` covers solo math.

## Task

Carry both live view angles and deltas through the split stereo one-shot path. For each rotated X use `clamp((x >> 11) + 32, 0, 64)` and cap the sum at 127. Preserve the louder-listener volume, existing range gates and mono centre. Do not change tracked loops or owner-based origin cues.

## Acceptance

- Transfer the host cases: 0x2000 and 0x4000 give 76; -0x20000 and 0x100000 give 64 after separate clamps. Two saturated positive halves give 127. An already computed mix stays unchanged. Keep single-listener shift 10 and its clamp cases.
- Drive a split scene with a fixed non-origin source and distinct view yaws. Change only P2 yaw and verify the recorded pan against independent retail arithmetic with unchanged volume. Replace only the obsolete P1-only expectations, retaining their attenuation assertions. Ignoring P2 or reusing P1 yaw must fail.
