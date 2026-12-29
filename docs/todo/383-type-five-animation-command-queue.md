## Problem

A pause sent to an animated type-5 Cact can remain in its four command slots while the model keeps moving. The animation step reads a private empty buffer instead of the actor's queue. During activation the opposite rule matters: remove those commands without interrupting the activation clip.

## Evidence

- PS1 `b0b3084d`: `src/game/gameplay-ai/gHandleType5Entity.c:255-289` (`func_800382B4`) checks the model, strips `0x32..0x34` only for type 5 in substate 1, then passes the actor to `gAdvanceAnimTrack`. `src/game/gpu-2d-hud/gAdvanceAnimTrack.c:110-120` processes the queue before checking pause. `src/game/gpu-2d-hud/gProcessAnimScriptCommands.c:58-92` (`func_800449F8`) consumes matching pairs in place.
- `tests/host/leaf_gameplay_harness.c:855-914`, `test_anim_script`, `@leaf 800449F8`: play, skip an unknown pair, pause, compact; resume takes an unsigned frame. The harness records clip selection, not model playback.
- Port `53e9b96e`: `src/FutureCop.Game/PurchasePadSystem.cs:1455-1481` binds the real queue. `src/FutureCop.Game/CactClassFiveEntity.cs:363,595-600,705-714` calls `src/FutureCop.Game/UnitAnimation.cs:31-32,56-58` with no queue. `src/FutureCop.Game/Mech/MechAnimation.cs:49-55,153-174` already interprets these operations. `src/FutureCop.View/LevelScene.cs:2202-2215,6195-6202` orders the entry pass before message 6 and draws the resulting frame.
- `git grep -nE 'gProcessAnimScriptCommands|800449F8' -- tests` finds only `tests/host/mech/{mech-walk.cases:1433,mech_harness.c:10,mech_test.sh:46}`. `tests/FutureCop.Assets.Tests/CactClassFiveMessageActivationTests.cs:25-94` reaches activation, not queued pause. Disc `CW/M3B.MIS`, tACT `0x1E2454`: source at +8 has ID 189, type 5 and +0x4A = `0x40`.

## Task

Use the bound entity slots for type-5 animation and compact the same queue the scheduler sees. Preserve the activation filter, model gate and existing event handling. Do not change clip speed, type-26 commands or the walker's buffer.

## Acceptance

- Load M3B with objectives enabled, keep 189 in the active set and prove positive-delta message 6 runs. Send `0x34,0` through `SendEntityCommand` before a frame: pause on frame zero, consume the pair and keep the pose on the next tick. Resume through `0x33`. Check the model frame as well as the queue.
- Transfer the mixed play/unknown/pause case with a valid clip table: select before pause, preserve `0x99,1`, remove both handled pairs. Check `0xC8` becomes 200 and zero terminates the scan at the command boundary, not by requiring frame 200 on the shipped model.
- Trigger substate 1 via the actual deferred message 4. The same animation commands now drain without selecting or pausing; the activation end event still retires the piece. Reverting to the private buffer or removing the filter must fail separate checks. Restore byte-for-byte, rebuild and rerun.
