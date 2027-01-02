## Problem

The Crime War archive contains a placed type-31 force field, but the actor load pass has no type-31 receiver for command `0x6E`. The command changes the enable bit before the force check and clears only two components of each player's stored force.

## Evidence

- PS1 `b0b3084d`: `src/game/memory-resources/gLoadActorChunk.c:105-163` uses the ordinary spawn path. `src/game/boot-frontend/gGetEntityHandlerForType.c:94-95` selects `gHandleForceFieldEntityMsg` (`func_8003A844`), `src/game/gameplay-ai/gHandleForceFieldEntityMsg.c:45-55`. `src/game/gameplay-ai/gInitForceFieldEntity.c:117-142` initializes the timers, flags and two vectors. `src/game/gameplay-ai/gUpdateForceField.c:7-10,147-166,255-276` consumes commands before phase and eligibility checks.
- `src/game/gameplay-ai/gProcessForceFieldCommands.c:9-25,52-83` writes X/Y at each 12-byte stride, not Z. `tests/host/leaf_century_d_harness.c:423-425,496-544`, `test_entity_command_queues`, `@leaf 8003A09C`: the harness alias `gStepType35Commands` here binds to **8003A09C**, not the radar marker routine.
- Port `53e9b96e`: `src/FutureCop.Game/MapObjectRegistry.cs:219` and `src/FutureCop.Game/RetailEntityHandler.cs:51` identify the handler. `src/FutureCop.View/LevelScene.cs:1385-1456` does not place this class. `src/FutureCop.Game/PurchasePadSystem.cs:1455-1481,1672-1676` can queue the pair but leaves it for the receiver. `git grep -nE 'gProcessForceFieldCommands|8003A09C|gHandleForceFieldEntityMsg|8003A844' -- tests` exits 1. `tests/FutureCop.Assets.Tests/PlayerContactCandidateCensusTests.cs:152` counts a flag subset, not field updates.
- `CW/M3A.MIS` (5,210,112 bytes): Cact `0x1B8724`, tACT `0x1B8774`, ID 284, source +0x38 = `0x1266`, +0x3E = 0, +0x40..42 = `04 01 00`. Its inline script starts with zero; see `src/FutureCop.Game/CactLinkedPropLoader.cs:541-556` and `src/FutureCop.Game/RpnsScriptVm.cs:305-306`.

## Task

Place the Cact receiver through the archive walk and bind its real four-slot queue. Run the command, phase and active-field gate in message 6 (`src/FutureCop.View/LevelScene.cs:2202-2215,2558-2567`). Scope the consumer to the enabled branch's sound-type publication and force eligibility. Do not invent player impulses or claim full field physics, moving rails or audio playback.

## Acceptance

- Enable mech movement and objectives in M3A. Find the live field by source ID and verify initial +0x140 = `0x80`, +0x141 = `0x5B`, +0x21 = 0 (source +0x21 copied by `src/game/boot-frontend/gInitEntityBase.c:128` before field setup). Bring the player within the active range and verify the field survives `src/FutureCop.Game/EntityLifecycle.cs:967` without forcing membership. Send `0x6E,1` through `SendEntityCommand`; on the next positive `AdvanceSoloFrame` consume it, enter the `0x81` branch and publish `0x5B` at +0x21. Disable on the next frame and verify the gate closes. Respect the separate sound-stop flag; do not assume disabling always clears +0x21.
- Transfer the leaf's `03 -> 02` and `02 -> 03` cases, foreign `0x12,7` before a handled pair, terminator, full and all-foreign queues. At the production command routine test distinct nonzero X/Y/Z inputs on both vectors: X/Y clear even on a repeated command; Z survives. Contrast the timer's off-to-on reset of all six words. Keep the harness's out-of-bounds canary separate from live entity state.
- Bypassing the tick binding or clearing all three components in the command must fail separate checks. Restore exactly, rebuild and rerun. Distinguish the test send from any natural mission trigger.
