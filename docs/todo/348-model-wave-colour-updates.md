## Problem

3DAL model waves never update the three colour bytes of their target polygon. This is a separate animation list from the 3DTA texture flipbooks. Its output can be checked in the live part record before rendering.

## Evidence

- PS1 `b0b3084`, `src/game/memory-resources/gIndexModelChunks.c:72-79` recognizes 0x3344414C. `src/game/memory-resources/gRelocateModelResource.c:138-145` prepends the wave node with data pointing past the 3DQL count. `tests/host/leaf_res_r4_harness.c:107-114,154-156`, `test_800131A0`, `@leaf 800131A0`, verifies the binding.
- `src/game/boot-frontend/gStepGameplayFrameTime.c:110-113` reaches `src/game/gpu-2d-hud/gStepAnimations.c:79-84`. Before the texture loop, `gUpdateModelWaveBytes` (`func_800135C0`), `src/game/gpu-2d-hud/gUpdateModelWaveBytes.c:51-94`, uses absolute frame time. `tests/host/leaf_follow_a_harness.c:365-390`, `test_model_wave`, `@leaf 800135C0`, pins linked nodes, fold, wrap and write bounds.
- PA/CONFT.MIS (5,013,504 bytes), Cobj 51/52 at 0x16EDC4/0x16F214: both carry `04 10 80 80 80 FF 00 FF` in 3DAL. Part 4 is type 8. `src/game/renderer-scene/gPrepareModelPart.c:195-200` forwards its +4 word as the disc centre colour.
- Port `5dcd5de`, `src/FutureCop.Assets/MisFile.cs:193-217,281-292` stores 3DQL and reads 3DTA but skips 3DAL. `src/FutureCop.Assets/Model.cs:11-14` represents +5..+7 as V1..V3. `src/FutureCop.View/LevelScene.cs:2005-2009,4721,6349` steps the texture set and passes model polygons to the walk. `git grep -inE '3DAL|800135C0|gUpdateModelWaveBytes|AnimWaveList' -- tests` returns no matches.

## Task

Load and bind 3DAL, then update the live polygon bytes once per gameplay frame before 3DTA. Preserve the 12-bit fold, `start + ((end - (start - 1)) * phase) / 2048` with signed division toward zero, and the original inner loop's unchanged entry pointer. Do not implement disc submission here.

## Acceptance

- Transfer the host time-1024 triples `(20,25,120)` and `(40,92,99)`, time-4096 wrap, zero count and canaries. Cover an absent list and a repeated frame time.
- Load both CONFT models via the mission reader. From the scene clock, verify part 4 bytes +5..+7 at times 0, 64, 128 and 256: `(128,128,128)`, `(192,65,192)`, `(255,2,255)`, `(128,128,128)`. Compare different delta partitions ending at the same time. Observe the records supplied to the model walk; preserve vertex 34, the rim word and neighbouring parts. A pixel check needs the separate type-8 submission path.
- Run both C suites and managed regressions. Substituting frame delta for time must break the partition check; restore byte-identically, rebuild and pass.

## Status

Open — pkg 1228 (2026-12-24): 3DAL load + per-frame polygon colour update in `472e5a7`; gameplay
producer and clock sampling closed in `41d652e` (15-mission census: 14 MIS carry 3DAL, 34 wave
models, all attributed to weapon 0x22 +0x44/+0x50 projectile words or live type-30/11 placements;
firing weapon 0x22 queues CONFT Cobj 51 through production `Render`; retail `gFrameTime` is the raw
clock, cap/smoothing touch only `gFrameDelta`). Three mutations red, each restored
byte-identically; full retail at `41d652e`: Assets 5787/0/0, Gpu 179/0/0. Remaining: the pixel
check belongs to todo 347's type-8 path; the host-side 0x3C frame cap still drops hitch excess
above 60 ticks (`tools/`, outside the worker scope); the demo-playback `gFrameTime` writer is
unported (no demo driver).

Integration follow-up (2026-12-25): merging PR #94 rebound `dt` through
`ApplyFocusFrameDelta`; independent delta review `deleg_007c3928` found that the wave clock at
`LevelScene.cs:2087` consequently followed the overridden delta instead of raw `gFrameTime`.
Fixed in `ee6e495` by accumulating `clockDelta`; `CameraOverrideReaderTests`
`FocusDeltaLeavesTheModelWavesOnTheRawClock` compares live production wave bytes with a no-focus
scene at the same raw clock. The test was red on the unfixed base (1 failed/0 passed/0 skipped,
rc 1; wave time 85 instead of 25) and green after the fix (both relevant classes 23/0/0, rc 0).
The trigger is latent in shipped data because the census found no type-80 record.
