## Problem

The player gauge is copied before its health fields are initialized. A shortened copy or an initializer that clears the last three bytes can leave the fill state correct while losing part of the retail record. This is a test gap, not a reported HUD defect.

## Evidence

- PS1 `b0b3084dbdc67f316ce746b6da90429d120397e7`: `tests/host/leaf_century_a_harness.c:790-803` (`test_8005A070`, `@leaf 8005A070` → `gInitEntityGauge`) uses bytes `0x30..0x43` and checks both guards. `src/game/gameplay-ai/gResetActorAndPlaceView.c:263` calls `src/game/gameplay-ai/gInitEntityGauge.c:33-36`, copying `0x14` bytes to state `+0x54`.
- `src/game/gameplay-ai/gInitPlayerUnit.c:249` then calls `src/game/gpu-2d-hud/gInitHudGauge.c:39-58` (`@leaf 8005A0C4`, `tests/host/leaf_extra_harness.c:1109-1125`, `test_func_8005A0C4`). The last store is to the byte at `+0x10`, not the trailing array (`src/game/gpu-2d-hud/gInitHudGauge.c:4-11`). Retail `SLUS_007.39` (589824 bytes), file offset `0x8B7A0` (`D_8009AFA0`), ends the template with word `0x0E140002`.
- Port `5dcd5de9b63355626f956ba55cbe8dfc70848211`: `src/FutureCop.Game/GaugeEdgeState.cs:74-86` decodes the record; `src/FutureCop.Game/GaugeEdgeState.cs:93-102` initializes health. `src/FutureCop.View/LevelScene.cs:3456-3459` and `src/FutureCop.View/LevelScene.cs:3509-3512` do both per player; `tools/FcMainMenu/MenuFlow.cs:1137` enables P2.
- `git grep -nE '8005A070|gInitEntityGauge|\.Pad11|\.Pad12' -- tests` exits 1. `tests/FutureCop.Assets.Tests/GaugeEdgeCueTests.cs:115-125` compares the raw template and decoded sound, not the decoded tail as a unit. `tests/FutureCop.Assets.Tests/MenuFlowTests.cs:1802-1815` already distinguishes threshold equality.

## Task

Pin the full copy and preservation of `Pad11`, `Pad12` and `Sound` through player initialization. Use the existing managed fields, not a second gauge or a fabricated PS1 memory layout. Exclude drone setup and cue routing.

## Acceptance

- Transfer the patterned C input to `CopyFrom` on a previously used gauge. Verify four little-endian words, state and all three distinct tail bytes; leave the input unchanged. Apply the C initialization sequence `(200,300)`, `(100,300)`, `(-50,300)` and check states 2, 1, 0, negative clamp, scale and unchanged `41 42 43` hex tail. Report raw destination guard bytes as C-only.
- Use the existing split-scene fixture to inspect each real player gauge after setup, before any cue override. Check the tail against disc bytes `00 14 0E`, each player's own health and independent records. Do not claim partial health at spawn.
- Run both C cases and the managed tests. Swap the two pad reads to prove the new regression fails; restore byte-for-byte, rebuild and pass.
