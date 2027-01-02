## Problem

A spawned type-27 Csac unit can accept `0x55` and `0x56` without changing mode or consuming either pair. This can leave its four command slots occupied. The type-26 state queue handles different opcodes.

## Evidence

- PS1 `b0b3084d`: `src/game/memory-resources/gRegisterUnitSpawner.c:157` selects the handler; `src/game/gameplay-ai/gTrySpawnRegisteredUnit.c:75-76` creates the target before the post-spawn script. `src/game/gameplay-ai/gHandleType27EntityMessages.c:66-75` (`func_8002ED7C`) routes setup and message 6 to `src/game/gameplay-ai/gSetupType27Entity.c:162-182,200-212` and `src/game/boot-frontend/gTickActor.c:186-205`. Outside state 4 the queue runs before the timer test.
- `src/game/gameplay-ai/gProcessActorCommandQueue.c:45-87` and `src/game/gameplay-ai/gSetActorMode.c:85-134` define consumption and transition effects. C suites: `tests/host/leaf_fewmore_b_harness.c:184-225` (`test_model_and_actor_queues`, `@leaf 8002E528`), `tests/host/leaf_ai_r4_harness.c:50-142` (`test_actor_mode`, `@leaf 8002E2BC`), `tests/host/leaf_render_harness.c:461-553` (`test_8002DFC4`, `@leaf 8002DFC4`).
- Port `53e9b96e`: `src/FutureCop.Game/MapObjectRegistry.cs:216` resolves `Type27`. `src/FutureCop.Game/CsacUnitSpawner.cs:417-418,829,869-981,1909-1947,2024-2029` gives the unit a queue and a frame callback but no type-27 mode step. `src/FutureCop.Game/PurchasePadSystem.cs:1455-1481,1672-1676` stores the pairs and skips them in the generic pass. `src/FutureCop.View/LevelScene.cs:2050,2202-2215,2558-2579` exposes the spawner and delivers the tick.
- `git grep -nE 'gProcessActorCommandQueue|8002E528|gSetActorMode|8002E2BC|8002DFC4|8002ED7C' -- tests` exits 1. `tests/FutureCop.Assets.Tests/PlayerContactCandidateCensusTests.cs:149` counts records, not commands. `CW/M1A1.MIS` (4,841,472 bytes), Csac `0x1C816C`, tACT `0x1C81BC`, ID 200: source +0x34 is `0x0E`, +0x40 is `0x0199`, +0x42/+0x44 are both 16.

## Task

Initialize the mode inputs from the registered record and consume the actor's own queue on message 6. Implement the mode-1/3 transitions used by commands, not the autonomous movement, attack or destruction state machines. Keep the helper boundary distinct from the timer decrement.

## Acceptance

- Use the scene setup in `tests/FutureCop.Assets.Tests/Type26StateCommandTests.cs:205-216`, but load M1A1 and request a burst for record 200. Verify the registered scripts run (both start at zero-valued bytes, header +0x38/+0x39; `src/FutureCop.View/LevelScene.cs:1176-1183,1329-1340`). Check mode 0, speed 21 and timer 301 at spawn.
- Send `0x55,1` and `0x56,222` via `SendEntityCommand`. Advance a positive-delta solo frame and verify exactly one queue pass on this unit. At queue exit require mode 1, the +0x10D clip when bound, +0x84 = 21 and +0xE6 = 222. Both pairs drain. Distinguish the `0x4650` transition store from the later frame decrement. A state-4 control bypasses the queue.
- Replay the host's no-clip case with `0x77,0xE1` preceding the pair: retain it, preserve unsigned 222 and copy speed 12345. Disable from 1 or 2 into 3, clamp negative speed to zero, restore +0x78..80 on the masked mode-2 exit, and select +0x10E only with playback. A second disable drains without restarting the timer. Stop at zero or four slots.
- Removing the message-6 call or advancing past a compacted slot must turn the regression red. Restore byte-for-byte, rebuild and rerun. Report the unrelated autonomous-mode vectors separately; do not claim a shipped script issues the fixture commands.
