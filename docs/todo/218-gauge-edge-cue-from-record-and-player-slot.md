## Problem

A health gauge crossing its threshold can play a cue for P1, but P2 has no gauge callback. The scene uses one state and a fixed cue instead of forwarding the gauge byte and its owner. This is separate from the pickup refresh in #212 and from how the mixer pans a cue.

## Evidence

- C: `src/game/gameplay-ai/gUpdatePlayerEntity.c:210` updates gauge 0. `src/game/gpu-2d-hud/gSetEntityGaugeValue.c:54-64` (func_8005A190) changes state; `src/game/platform/gPlayGaugeEdgeSound.c:46` (func_8005A154) forwards the unsigned byte at gauge +0x13 and `gPlayerEntities[object->side]`, not the side number. The retail SLUS_007.39 template at 0x8009AFA0 + 0x13 contains 0x0E; 47 below is a synthetic discriminator.
- C host: `tests/host/leaf_fewmore_b_test.sh`, `leaf_fewmore_b_harness.c:597-625` (@leaf 8005A190); `tests/host/leaf_ui_r4_test.sh`, `leaf_ui_r4_harness.c:252-314` (@leaf 8005A154).
- Port: `src/FutureCop.Game/PlayerUnit.cs:158,218` invokes the optional hook. `src/FutureCop.View/LevelScene.cs:2119-2120,2162-2172` binds it only for P1; lines 2351-2381 keep one state and send 0x0E without an owner.
- `git grep -nE '8005A190|8005A154' -- tests` returns only `PlayerHitFeedbackSceneTests.cs:133`. Its tests at 111 and 139 check the default P1 cue, not independent P2 transitions or owner identity.

## Task

Bind both players to independent gauge state initialized from their own health and record. Carry the selected cue and owner to the effect boundary. Preserve the existing solo and resupply paths; do not implement stereo mixing here.

## Acceptance

- Through the split player update, move only P2 from full to below the limit, then to zero. Observe exactly two P2 cues and no change to P1. Swap players and verify the corresponding owner, not a constant slot.
- Transfer both host suites' gauge cases. At limit 80, inputs 80, 25, 5, 0, -7 produce cumulative counts 0, 1, 1, 2, 2. With side 1, words 19/27 and cue 47, both calls carry (47, 27); preserve the unrelated word and clamp negative health to zero. A fixed cue or shared state must fail.
