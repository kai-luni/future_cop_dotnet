## Problem

When the Sky Captain has no attack target, the port parks the two AI mirrors but not the actual body attack slot. The refresh gate reads a separate mode field, so it can also miss mode changes made by the attack scheduler.

## Evidence

- C: `src/game/gameplay-ai/gInitStrategicDrone.c:204-206` sets body mode `+0xA6` and both mirror modes to 4, with values from the same AI record. `src/game/gameplay-ai/gSetDroneAttackTarget.c:91-105` (`func_80033608`) copies the live owner word `+0xB4` into `+0xB6` and both mirrors on a null target; the live `+0xA6` decides whether to restore mode and value. The existing target pointer is retained.
- C host: `tests/host/leaf_fewmore_b_harness.c:267`, `@leaf 80033608`, tests both the transition to mode 4 and a second null call when already parked.
- Port: `src/FutureCop.View/LevelSceneSkyCaptain.cs:379,461-482,848-889` initializes the owner from a descriptor, parks the two mirrors, and writes the owner only on the non-null branch. `src/FutureCop.Game/EnemyAttackScheduler.cs:127-128` can change the live slot mode. `git grep -n 'BodySlot' -- tests` finds target-pointer assertions but no parking assertion; `DroneTargetTests.cs:35-66` tests the shadow model. Todo 113 delivered targeting, not the null-slot contract.

## Task

Make `BodySlot` authoritative for the owner mode and reload value at initialization and null-target reset. Mirror the C writes into the two AI slots, without changing non-null target behavior.

## Acceptance

- Through the production Sky Captain setup and reset path, assert owner and mirror class/value at spawn, a null call after a live slot mode change, and a second null call in mode 4. In the last case only the retry values refresh; restored values and the existing target pointer are preserved.
- Cite `func_80033608` in the regression. Do not claim visible gameplay impact without a verified retail scene that reaches the differing state.
