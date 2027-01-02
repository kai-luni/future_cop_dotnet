## Problem

A successful spawn with flag `0x20` should start a separate distance-dependent screen flash for each player. The factory proceeds from construction to radial contact without this step. This is not the neighboring `0x2010` camera shake or the team-retirement transition.

## Evidence

- PS1 `b0b3084d`: `src/game/gameplay-ai/gInitSpawnMotionState.c:118` copies definition +0x32 to object +0x1A. `src/game/gameplay-ai/gSpawnObjectFromTable.c:296-297,383-414` passes the resolved position after successful message 0 and before damage. `src/game/boot-frontend/gSetPlayerFadeTimersByDistance.c:36-57` writes `D_8009FA44` using each entity's +0x50 XYZ, not its camera. `tests/host/leaf_hw_free_a_harness.c:1718-1755` (`test_80025D6C`, `@leaf 80025D6C`) substitutes distances; use the real `src/game/utilities/gApproximateDistance3.c:40-63` for integration.
- `src/game/gameplay-ai/gRunSoloSessionFrame.c:190-198` calls the fade before the HUD; `src/game/boot-frontend/gRunSessionFrame.c:251-255,289-292` calls it per split view. `src/game/gpu-2d-hud/gTickPlayerTransitionFade.c:37-60` and `src/game/gpu-2d-hud/gEmitScreenFadeBar.c:44-74` feed the additive tile. `tests/host/leaf_fifty_a_harness.c:556-600` (`test_prim_emitters`, `@leaf 80026E9C`, `@leaf 80026F68`) checks packet and timer behavior.
- Disc `build/disc/files/CW/M3B.MIS` (5,554,176 bytes): Cact SHOC at `0x1DC5FC`, request 424, tACT at `0x1DC64C`. In the record starting at tACT +8, kind +4 is `0x5A`, column +0x14 is `0x41`, flags +0x32 are `0x0070`. This proves the bit exists, not that a particular encounter reaches it. See `src/FutureCop.Game/EnemySpawnTable.cs:75-116` and `src/game/gameplay-ai/gCreateMeshFractureEntity.c:95-113`.
- Port `53e9b96e`: `src/FutureCop.Game/SpawnTableFactory.cs:587-647` resolves placement and handles failures, then invokes radial contact. `src/FutureCop.View/LevelScene.cs:199-215,2119-2145` owns the factory and frame entry points; `tools/FcMainMenu/MenuFlow.cs:1956-1985` composes views and HUD. `git grep -nE 'gSetPlayerFadeTimersByDistance|80025D6C|D_8009FA44|80026F68|gTickPlayerTransitionFade|80026E9C|gEmitScreenFadeBar|gPlayerFadeTimers' -- tests` exits 1. `tests/FutureCop.Assets.Tests/Kind59GlowActorTests.cs:197-249` checks initialization versus radial order with `0x0004`, not this flag.

## Task

Connect successful flagged spawns to per-player timers and the real frame compositor. Reuse `ShotMotion.OctagonalDistance` (`src/FutureCop.Game/ShotMotion.cs:65-85`), not the spawn gate's view distance. Preserve the team-timer guard without changing round progression. The shipped record has +0x34/+0x35 zero and +0x4A = 2. Supply an anchor node with a suitable holder model and free fragment budget (`src/FutureCop.Game/MeshFractureEntity.cs:149,225-260`); prove actual initialization, not a record-only fallback. A controlled placement is not evidence of natural mission playback.

## Acceptance

- Replay the C distance cases in solo/split pairs: `0x5FFF`, `0x6000`, `0x6580`, `0x20000` yield 360, 360, 355, 0. Exercise vertical separation and distinct player positions. Keep the spawn in range of a valid anchor. No write for failed construction, flag clear or zero players; a later qualifying spawn replaces the timer.
- From spawn through frame and render, verify one decrement per view, not per simulation substep. Transfer 300 with delta 10 to stored 285 and RGB 255, 100 with delta 4 to 94, and 10 with delta 8 to zero with no tile. Check height `0xF0`, solo width `0x140`, split width `0xA0` and no spill into the other view. Do not seed the timer in place of its producer.
- Removing the flag dispatch or sharing the timers must fail the regression. Restore exactly, rebuild and rerun. Record the visible trigger for Kai separately from automated frame evidence.
